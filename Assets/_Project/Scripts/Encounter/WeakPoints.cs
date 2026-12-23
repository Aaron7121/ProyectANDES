using System;
using System.Text;
using ANDES.Colossus;
using ANDES.Core;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Encounter
{
    /// <summary>
    /// Puntos débiles en red (S4 · B1, issue #82; ADR-002 y ADR-021). Va en el prefab del coloso, junto a
    /// <see cref="ColossusBody"/>. El anfitrión es dueño del estado de cada punto y lo publica en una lista de red; cada
    /// cliente solo pide cargar el punto que tiene al alcance y deja de pedirlo al soltar el botón.
    /// <para>Anfitrión: <see cref="WeakPointHost"/> valida cada frame a quien carga con las reglas del D1
    /// (<see cref="WeakPointRules"/>): Caos, sin estar en plena Sacudida, agarrado al hueso del punto, a no más del radio de
    /// activación y no incapacitado. El agarre de un cliente sale de su última pose replicada en el espacio local del hueso
    /// (<see cref="IClimberView"/>), así que la distancia no depende del retraso de red.</para>
    /// <para>Cliente: avisa en texto de por qué no puede cargar antes de pedir, y al completarse o cortarse la carga apaga
    /// la activación en modo alternar (en mantener, espera a que se suelte el botón).</para>
    /// <para>Todas las máquinas: cada punto se revela a menos del radio de revelado del escalador local, con forma, pulso
    /// y anillo de progreso (<see cref="WeakPointVisual"/>), y su estado va en texto en el rótulo de
    /// <see cref="ColossusDebugKeys"/>.</para>
    /// <para>Victoria y enganche (B2, issue #83): el coloso cae en el instante en que todos los puntos están activos a la
    /// vez; el anfitrión pide entonces la Resolución (<see cref="ColossusBody.RequestResolution"/>) y publica la hora de
    /// la victoria. Con menos escaladores que puntos, el primer punto que se activa con un enganche libre dura el lapso
    /// del enganche (<see cref="WeakPointHost"/>). Los escaladores se cuentan en <see cref="ClimberRegistry"/>: uno por
    /// jugador conectado.</para>
    /// <para>Fuera de alcance aquí: la máquina de estados del encuentro (B3, #84) y el HUD (B4, #85).</para>
    /// </summary>
    [RequireComponent(typeof(ColossusBody))]
    [DisallowMultipleComponent]
    public class WeakPoints : NetworkBehaviour
    {
        [SerializeField, Tooltip("Asset EncounterTuning (Assets/_Project/Tuning): radios, segundos y los puntos de este " +
                                 "coloso. Mismo asset en todas las máquinas. Sin asignar, los valores iniciales.")]
        EncounterTuning tuning;

        [SerializeField, Tooltip("Material de las piezas (opcional). Sin asignar, el de las primitivas.")]
        Material pieceMaterial;

        [SerializeField, Tooltip("Material del anillo de progreso (opcional, que use el color de los vértices). Sin " +
                                 "asignar, uno sin luz creado al arrancar.")]
        Material ringMaterial;

        [SerializeField, Tooltip("Material del signo tallado (shader ANDES/SignoPuntoDebil). Con él, cada punto es el signo " +
                                 "de Joel sobre la piedra, que brilla al revelarse, en vez de la pieza greybox. Lo pone el " +
                                 "montador del gólem.")]
        Material signMaterial;

        [SerializeField, Tooltip("En el anfitrión, escribe en la consola cada carga, corte, activación y apagado, con la " +
                                 "hora del servidor (datos para el playtest).")]
        bool logEvents = true;

        [SerializeField, Tooltip("En el anfitrión, al salir de Caos añade una fila a BenchRuns/encuentros.csv: escaladores, " +
                                 "puntos, victoria y en cuánto, activaciones, enganches y ventanas fallidas (GDD 4.4).")]
        bool writeCsv = true;

        NetworkList<WeakPointState> states;
        readonly NetworkVariable<double> victoryAt = new(-1.0); // hora del servidor de la victoria; negativa sin victoria
        ColossusBody body;
        WeakPointHost host;
        bool wasChaos;
        double chaosStartedAt;
        int mostClimbers;
        Func<ulong, int, WeakPointBlock> checkClimber;
        WeakPointVisual[] visuals = Array.Empty<WeakPointVisual>();
        bool ownsTuning;
        readonly StringBuilder text = new();

        // Cliente local: qué punto pide y qué tiene al alcance.
        int requested = -1;
        double requestedAt;
        bool chargeSeen;
        bool waitRelease;
        int nearest = -1;
        WeakPointBlock nearestBlock = WeakPointBlock.NothingNear;
        string outcome;
        double outcomeAt;

        public EncounterTuning Tuning => tuning;

        /// <summary>Puntos publicados por el anfitrión (0 hasta que llega la lista).</summary>
        public int Count => states?.Count ?? 0;

        /// <summary>Estado del punto tal como lo publicó el anfitrión.</summary>
        public WeakPointState this[int index] => states[index];

        /// <summary>
        /// Todos los puntos estuvieron activos a la vez en este encuentro (B2, issue #83). Sigue así durante la Resolución
        /// y se borra al volver a Caos.
        /// </summary>
        public bool Won => IsSpawned && victoryAt.Value >= 0.0;

        /// <summary>Hora del servidor de la victoria (solo si <see cref="Won"/>).</summary>
        public double WonAt => victoryAt.Value;

        public string PointName(int index) =>
            index >= 0 && index < tuning.PointCount ? tuning.points[index].name : $"Punto {index + 1}";

        /// <summary>Centro del punto en mundo, con la pose del coloso de este frame.</summary>
        public Vector3 PointPosition(int index)
        {
            Transform bone = body.Bone(tuning.points[index].bone);
            return bone != null ? bone.TransformPoint(LocalCenter(index)) : transform.position;
        }

        /// <summary>
        /// Centro del punto en el espacio local de su hueso, con el tamaño del coloso (<see cref="ColossusBody.Size"/>):
        /// el asset guarda el del coloso a tamaño 1.
        /// </summary>
        public Vector3 LocalCenter(int index) => tuning.points[index].center * (body != null ? body.Size : 1f);

        void Awake()
        {
            body = GetComponent<ColossusBody>();
            if (tuning == null)
            {
                tuning = ScriptableObject.CreateInstance<EncounterTuning>(); // valores iniciales
                ownsTuning = true;
            }
            states = new NetworkList<WeakPointState>(); // antes del spawn, como pide NGO
            checkClimber = CheckClimber;
        }

        public override void OnNetworkSpawn()
        {
            if (IsServer)
            {
                host = new WeakPointHost(tuning.PointCount);
                wasChaos = false;
                victoryAt.Value = -1.0;
                states.Clear();
                for (int i = 0; i < tuning.PointCount; i++) states.Add(default);
                NetworkManager.OnClientDisconnectCallback += OnClientDisconnect;
            }
            BuildVisuals();
        }

        public override void OnNetworkDespawn()
        {
            if (NetworkManager != null) NetworkManager.OnClientDisconnectCallback -= OnClientDisconnect;
            if (host != null && wasChaos) EndEncounter(body.SampleTime); // se cerró la partida en pleno Caos
            wasChaos = false;
            host = null;
            requested = -1;
            waitRelease = false;
            DestroyVisuals();
        }

        public override void OnDestroy()
        {
            DestroyVisuals();
            if (ownsTuning) Destroy(tuning);
            base.OnDestroy();
        }

        // Después de ColossusBody (orden -1000): la pose, la hora y la Sacudida ya son las de este frame.
        void Update()
        {
            if (!IsSpawned) return;
            double now = body.SampleTime;
            if (IsServer) StepHost(now);
            StepLocal();
            ShowVisuals(now);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Anfitrión

        void StepHost(double now)
        {
            bool chaos = ColossusStates.PhaseAt(body.State, now) == ColossusPhase.Chaos;
            if (chaos && !wasChaos)
            {
                // Encuentro nuevo.
                victoryAt.Value = -1.0;
                chaosStartedAt = now;
                mostClimbers = 0;
            }
            if (chaos) mostClimbers = Math.Max(mostClimbers, ClimberRegistry.All.Count);
            if (!chaos && wasChaos) EndEncounter(now); // antes de que el Tick ponga los datos a cero
            wasChaos = chaos;

            bool wasWon = host.Won;
            bool changed = host.Tick(now, chaos, tuning.Times, ClimberRegistry.All.Count, checkClimber);
            if (host.Won && !wasWon) Win();
            if (!changed) return;

            for (int i = 0; i < host.Count && i < states.Count; i++)
            {
                WeakPointState next = host[i];
                WeakPointState previous = states[i];
                if (previous.Equals(next)) continue;
                if (logEvents) Log(i, previous, next, host.WasCut(i), host.CutReason(i), now);
                states[i] = next;
            }
        }

        // Todos los puntos activos a la vez: el coloso cae (GDD 4.4). La Resolución empieza en cuanto la caminata lo permite.
        void Win()
        {
            victoryAt.Value = host.WonAt;
            bool resolving = body.RequestResolution();
            if (!logEvents) return;
            Debug.Log($"[{nameof(WeakPoints)}] t={host.WonAt:0.00} · ¡Victoria! Los {host.Count} puntos activos a la vez " +
                      $"con {ClimberRegistry.All.Count} escaladores ({host.Activations} activaciones, {host.Engages} " +
                      $"enganchadas, {host.FailedWindows} ventanas fallidas)." +
                      (resolving ? "" : " El coloso no pudo pasar a Resolución."), this);
        }

        // Fin de Caos (victoria, F6 o fin de la partida): datos del encuentro en la consola y en el CSV. Un Caos sin ninguna
        // activación no se apunta.
        void EndEncounter(double now)
        {
            if (host.Activations == 0 && !host.Won) return;
            var record = new EncounterRecord
            {
                Climbers = mostClimbers, Points = host.Count, Won = host.Won,
                Seconds = (host.Won ? host.WonAt : now) - chaosStartedAt, Activations = host.Activations,
                Engages = host.Engages, FailedWindows = host.FailedWindows, EngageHeldSeconds = host.EngageHeldSeconds,
            };
            string path = writeCsv ? EncounterLog.Append(record) : null;
            if (!logEvents) return;
            Debug.Log($"[{nameof(WeakPoints)}] t={now:0.00} · Fin de Caos " +
                      (record.Won ? $"con victoria a los {record.Seconds:0.0} s" : $"sin victoria tras {record.Seconds:0.0} s") +
                      $": {record.Climbers} escaladores, {record.Activations} activaciones, {record.Engages} enganchadas, " +
                      $"{record.FailedWindows} ventanas fallidas." + (path != null ? $" Apuntado en {path}." : ""), this);
        }

        /// <summary>
        /// Solo el anfitrión, al reiniciar el encuentro (S4 · B3, issue #84): apunta el encuentro si estaba en Caos y deja
        /// los puntos en reposo, sin peticiones ni victoria.
        /// </summary>
        public void ServerRestart(double now)
        {
            if (!IsServer || host == null) return;
            if (wasChaos) EndEncounter(now);
            wasChaos = false;
            host.Reset();
            victoryAt.Value = -1.0;
            for (int i = 0; i < states.Count; i++) states[i] = default;
        }

        /// <summary>
        /// Solo el anfitrión: el escalador pide cargar el punto, lo mismo que llega por red cuando lo pide su cliente. Las
        /// reglas se comprueban igual. Para las pruebas PlayMode (y futuros bots).
        /// </summary>
        public void ServerRequestCharge(ulong climber, int index)
        {
            if (IsServer) host?.Request(climber, index);
        }

        /// <summary>Solo el anfitrión: el escalador deja de pedir (ver <see cref="ServerRequestCharge"/>).</summary>
        public void ServerStopCharge(ulong climber)
        {
            if (IsServer) host?.Release(climber);
        }

        /// <summary>
        /// Solo el anfitrión: un esbirro del cuerpo empuja al escalador y le corta la carga que tuviera (GDD 4.4). La
        /// carga no vuelve a empezar sola: la petición del cliente se retira.
        /// </summary>
        public void ServerInterruptCharge(ulong climber)
        {
            if (!IsServer || host == null) return;
            double now = body.SampleTime;
            for (int i = 0; i < host.Count && i < states.Count; i++)
            {
                WeakPointState previous = host[i];
                if (previous.Stage != WeakPointStage.Charging || previous.Climber != climber) continue;
                host.Interrupt(climber);
                WeakPointState next = host[i];
                if (logEvents) Log(i, previous, next, true, WeakPointBlock.Pushed, now);
                states[i] = next;
                return;
            }
            host.Release(climber);
        }

        WeakPointBlock CheckClimber(ulong climber, int index) =>
            Evaluate(ClimberRegistry.Find(climber), index);

        // Las reglas del D1 para ese escalador y ese punto, con lo que sabe esta máquina.
        WeakPointBlock Evaluate(IClimberView climber, int index)
        {
            if (climber == null || index < 0 || index >= tuning.PointCount) return WeakPointBlock.NotGripping;

            WeakPointDefinition point = tuning.points[index];
            bool gripping = climber.TryGetGrip(out Transform frame, out Vector3 localCenter);
            Transform bone = body.Bone(point.bone);
            bool onPart = gripping && bone != null && frame == bone;
            // Misma esfera en dueño y anfitrión. La pose local viaja con el hueso, sin usar la copia interpolada.
            float distance = onPart ? Vector3.Distance(localCenter, LocalCenter(index)) : float.PositiveInfinity;

            ColossusPhase phase = ColossusStates.PhaseAt(body.State, body.SampleTime);
            return WeakPointRules.Check(phase, body.CurrentShake.Stage, climber.IsIncapacitated, gripping, onPart,
                distance, tuning.activationRadius);
        }

        [Rpc(SendTo.Server)]
        void StartChargeRpc(int index, RpcParams rpcParams = default) =>
            host?.Request(rpcParams.Receive.SenderClientId, index);

        [Rpc(SendTo.Server)]
        void StopChargeRpc(RpcParams rpcParams = default) => host?.Release(rpcParams.Receive.SenderClientId);

        void OnClientDisconnect(ulong clientId) => host?.Release(clientId);

        void Log(int index, in WeakPointState previous, in WeakPointState next, bool cut, WeakPointBlock reason,
                 double now)
        {
            string name = PointName(index);
            string what = next.Stage switch
            {
                WeakPointStage.Charging => $"el cliente {next.Climber} empieza a cargarlo",
                WeakPointStage.Active => $"activado por el cliente {next.Climber}, hasta {next.Until:0.00}" +
                                         (next.Engaged ? " (enganchado)" : ""),
                _ when cut => $"carga del cliente {previous.Climber} cortada: " +
                              (reason == WeakPointBlock.None ? "dejó de pedirla" : WeakPointRules.Describe(reason)),
                _ => previous.Stage == WeakPointStage.Active ? "se apaga" : "en reposo",
            };
            Debug.Log($"[{nameof(WeakPoints)}] t={now:0.00} · {name}: {what}.", this);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Cliente local (también el jugador del anfitrión)

        void StepLocal()
        {
            IClimberView me = ClimberRegistry.Local;
            FindNearest(me);
            if (me == null)
            {
                if (requested >= 0) StopRequest();
                return;
            }

            bool wanted = me.ActivateWanted;
            if (requested >= 0)
            {
                FollowRequest(me, wanted);
                return;
            }
            if (waitRelease)
            {
                if (!wanted) waitRelease = false;
                return;
            }
            // Encendido sin nada al alcance, espera (en alternar sigue encendido hasta llegar o hasta otro toque).
            if (!wanted || nearest < 0 || nearestBlock != WeakPointBlock.None) return;

            requested = nearest;
            requestedAt = Time.timeAsDouble;
            chargeSeen = false;
            StartChargeRpc(requested);
        }

        void FollowRequest(IClimberView me, bool wanted)
        {
            if (!wanted)
            {
                StopRequest();
                return;
            }
            if (requested >= states.Count)
            {
                Finish(me, "Activar: el anfitrión no tiene ese punto");
                return;
            }

            WeakPointState s = states[requested];
            bool mine = s.Climber == me.OwnerClientId;
            if (s.Stage == WeakPointStage.Charging && mine)
            {
                chargeSeen = true;
                return;
            }
            if (s.Stage == WeakPointStage.Active && mine)
            {
                Finish(me, $"¡{PointName(requested)} activado!");
                return;
            }

            if (chargeSeen) Finish(me, $"Carga cortada: {Reason(me, requested)}");
            else if (Time.timeAsDouble - requestedAt > tuning.requestTimeout)
                Finish(me, $"No empezó la carga: {Reason(me, requested)}");
        }

        WeakPointBlock LocalBlock(IClimberView me, int index)
        {
            WeakPointBlock block = Evaluate(me, index);
            if (block == WeakPointBlock.None && index < states.Count)
            {
                WeakPointState s = states[index];
                if (s.Stage == WeakPointStage.Charging && s.Climber != me.OwnerClientId) block = WeakPointBlock.Taken;
                else if (s.Stage == WeakPointStage.Active) block = WeakPointBlock.AlreadyActive;
            }
            return block;
        }

        string Reason(IClimberView me, int index)
        {
            WeakPointBlock block = LocalBlock(me, index);
            return block == WeakPointBlock.None ? "el anfitrión no la aceptó" : WeakPointRules.Describe(block);
        }

        // La carga terminó (completa, cortada o rechazada): se retira la petición y se apaga la activación.
        void Finish(IClimberView me, string message)
        {
            StopRequest();
            me.CancelActivate();
            waitRelease = true;
            outcome = message;
            outcomeAt = Time.timeAsDouble;
        }

        void StopRequest()
        {
            if (IsSpawned) StopChargeRpc();
            requested = -1;
        }

        // Un signo ocupado, activo o de otra parte nunca oculta uno que sí se puede cargar.
        float RevealRadius => Mathf.Max(tuning.activationRadius, tuning.revealRadius);

        static Vector3 CenterNow(IClimberView me) =>
            me.TryGetGrip(out Transform frame, out Vector3 local) && frame != null
                ? frame.TransformPoint(local) : me.BodyCenter;

        void FindNearest(IClimberView me)
        {
            nearest = -1;
            nearestBlock = WeakPointBlock.NothingNear;
            if (me == null) return;

            Vector3 center = CenterNow(me);
            float reveal = RevealRadius * RevealRadius;
            float best = float.PositiveInfinity;
            int count = Mathf.Min(tuning.PointCount, states.Count);
            for (int i = 0; i < count; i++)
            {
                float d = (PointPosition(i) - center).sqrMagnitude;
                if (d > reveal) continue;
                WeakPointBlock block = LocalBlock(me, i);
                if (!WeakPointRules.PreferCandidate(block, d, nearestBlock, best)) continue;
                best = d;
                nearest = i;
                nearestBlock = block;
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // Presentación local

        void BuildVisuals()
        {
            DestroyVisuals();
            visuals = new WeakPointVisual[tuning.PointCount];
            for (int i = 0; i < visuals.Length; i++)
            {
                Transform bone = body.Bone(tuning.points[i].bone);
                if (bone == null)
                {
                    Debug.LogError($"[{nameof(WeakPoints)}] {PointName(i)}: el coloso no tiene el hueso " +
                                   $"{tuning.points[i].bone}.", this);
                    continue;
                }
                visuals[i] = new WeakPointVisual(bone, tuning.points[i], LocalCenter(i), pieceMaterial, ringMaterial,
                    signMaterial, body != null ? body.Size : 1f, tuning);
            }
        }

        void DestroyVisuals()
        {
            foreach (WeakPointVisual visual in visuals) visual?.Destroy();
            visuals = Array.Empty<WeakPointVisual>();
        }

        void ShowVisuals(double now)
        {
            IClimberView me = ClimberRegistry.Local;
            Camera view = Camera.main;
            float reveal = RevealRadius * RevealRadius;
            Vector3 center = me != null ? CenterNow(me) : default;
            for (int i = 0; i < visuals.Length; i++)
            {
                if (visuals[i] == null) continue;
                WeakPointState s = i < states.Count ? states[i] : default;
                bool revealed = me != null && (PointPosition(i) - center).sqrMagnitude <= reveal;
                visuals[i].Show(s, now, revealed, tuning, view);
            }
        }

        /// <summary>
        /// Estado de los puntos en texto, para el rótulo de depuración (GDD 8: nada esencial solo por color). Lista todos
        /// los puntos, también los no revelados: es una herramienta de prueba, no el HUD (B4).
        /// </summary>
        public string DebugText(double time)
        {
            text.Clear();
            text.Append("Puntos débiles:");
            ulong me = NetworkManager != null ? NetworkManager.LocalClientId : ulong.MaxValue;
            for (int i = 0; i < states.Count; i++)
            {
                WeakPointState s = states[i];
                text.Append("\n· ").Append(PointName(i)).Append(": ");
                string who = s.Climber == me ? "tú" : $"jugador {s.Climber}";
                switch (s.Stage)
                {
                    case WeakPointStage.Charging:
                        text.Append($"cargando ({who}) · faltan {s.Remaining(time):0.0} s");
                        break;
                    case WeakPointStage.Active:
                        text.Append(s.Engaged ? "ENGANCHADO" : "ACTIVO").Append($" ({who}) · {s.Remaining(time):0.0} s");
                        break;
                    default:
                        text.Append("en reposo");
                        break;
                }
            }
            if (Won) text.Append($"\n¡VICTORIA! Los {states.Count} puntos activos a la vez");

            if (ClimberRegistry.Local != null && !Won)
            {
                if (requested >= 0)
                    text.Append($"\nActivando {PointName(requested)}…");
                else if (nearest >= 0)
                    text.Append($"\nCerca: {PointName(nearest)} · {WeakPointRules.Describe(nearestBlock)}")
                        .Append(nearestBlock == WeakPointBlock.None ? " · F / B para activar" : "");
                if (outcome != null && Time.timeAsDouble - outcomeAt < 3.0) text.Append('\n').Append(outcome);
            }
            return text.ToString();
        }
    }
}
