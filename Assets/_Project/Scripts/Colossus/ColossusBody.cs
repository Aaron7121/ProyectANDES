using System.Collections.Generic;
using ANDES.Core;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Colossus
{
    /// <summary>
    /// Coloso greybox (S3 · B1, B2 y B3, issues #67, #68 y #69; ADR-017): coloca sus huesos cada frame a partir de la hora
    /// del servidor. El anfitrión publica solo <see cref="ColossusState"/> (fase, inicio, semilla y fase anterior; ADR-002)
    /// y cada máquina calcula la pose con <see cref="ColossusPose"/> y <see cref="ColossusStates"/>; no se replican huesos
    /// ni hay NetworkTransform ni Animator. Cada
    /// hueso lleva un <c>Climbable</c> (módulo Climb), así que el escalador guarda su agarre en el espacio local del hueso
    /// y lo sigue, igual que con la superficie móvil del S2 (ADR-006).
    /// <para>En la caminata, la raíz (el NetworkObject) no se mueve: es el marco del circuito, colocado donde se puso el
    /// coloso en la escena. Lo que avanza y gira es la pelvis, de la que cuelga todo el esqueleto. Así NGO nunca
    /// sincroniza ni corrige la posición de la raíz.</para>
    /// <para>Máquina de estados (B3): el anfitrión cambia de fase con <see cref="RequestAwaken"/> y
    /// <see cref="RequestResolution"/> (en el B3, las teclas de depuración de <c>ColossusDebugKeys</c>; en el S4, el
    /// disparador del encuentro y la victoria) y pasa solo del Despertar a Caos.</para>
    /// <para>Sacudida (B4, issue #70; ADR-020): en Caos, a las horas que salen de la semilla, se agacha, tiembla y se
    /// balancea sin dejar de andar (<see cref="ColossusShake"/>). <see cref="CurrentShake"/> dice en qué etapa está este
    /// frame; con eso cada dueño aplica la regla a su escalador (el <c>Climbable</c> de cada hueso se lo pasa).</para>
    /// <para>Se mueve antes que nadie en el frame (orden -1000, como <see cref="MovingBody"/>) y sincroniza la física en el
    /// acto, para que el motor del escalador y ClimberSync vean ya la pose de este frame.</para>
    /// <para>Al colocar la pose avisa por el EventBus de Core de los cambios de fase y de etapa de la Sacudida que ve
    /// (<see cref="ColossusPhaseChanged"/>, <see cref="ColossusShakeStageChanged"/>; ADR-025), en todas las máquinas.</para>
    /// <para>Los hijos con <c>Climbable</c> deben estar activos al spawnear: NGO no registra los NetworkBehaviour de un
    /// hijo inactivo.</para>
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    [DisallowMultipleComponent]
    public partial class ColossusBody : NetworkBehaviour, IMovingBase
    {
        [SerializeField, Tooltip("Ajustes de la pose, la caminata y los topes. Mismo asset en todas las máquinas; se lee " +
                                 "al arrancar, así que para probar otros valores hay que salir del Play y volver a entrar.")]
        ColossusTuning tuning;

        [SerializeField, Tooltip("Un transform por hueso, en el orden de ColossusBone.")]
        Transform[] bones = new Transform[ColossusSkeleton.Count];

        [SerializeField, Tooltip("Llama a Physics.SyncTransforms tras mover, para que los rayos del agarre de este frame " +
                                 "vean la pose nueva.")]
        bool syncPhysics = true;

        readonly NetworkVariable<ColossusState> state = new(
            default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        Quaternion[] rest;
        Vector3[] restPositions;
        Quaternion[] offsets;
        ColossusLevers levers;
        ColossusCircuit circuit;
        ColossusWalkParams walk;
        ColossusPoseParams testPose;
        ColossusStates states;
        ColossusShakeSample shakeNow = ColossusShake.None;
        double shakeSampledAt;
        bool initialized;

        // Lo último publicado por el EventBus (ADR-025), para avisar solo de los cambios.
        ColossusPhase seenPhase;
        ColossusShakeStage seenStage;
        bool seenAny;

        // Pose en función del avance (de 0 a 1) de una transición, para medir en el prefab cuánto recorre cada esquina.
        delegate void PoseAt(float s, Quaternion[] pose, out float drop);

        /// <summary>Estado publicado por el anfitrión (por defecto, reposo).</summary>
        public ColossusState State => IsSpawned ? state.Value : default;

        /// <summary>
        /// Sacudida de la pose de este frame (B4, issue #70), a la hora con que se colocó (<see cref="ApplyPose"/>):
        /// etapa, cuándo empezó su aviso y cuándo empieza la siguiente. Sin Sacudida, <see cref="ColossusShakeStage.None"/>.
        /// </summary>
        public ColossusShakeSample CurrentShake => shakeNow;

        /// <summary>Cuánto está agachado este frame por la Sacudida, de 0 a 1: el retumbo lo usa de volumen.</summary>
        public float ShakeEnvelope => shakeNow.Stage != ColossusShakeStage.None && states != null
            ? ColossusShake.Envelope(states.Shake, shakeSampledAt - shakeNow.Start)
            : 0f;

        /// <summary>Hora del servidor con la que se colocó este frame (0 sin conexión).</summary>
        public double SampleTime { get; private set; }

        /// <summary>Palancas y alcances medidos en el prefab al arrancar.</summary>
        public ColossusLevers Levers
        {
            get
            {
                EnsureInitialized();
                return levers;
            }
        }

        /// <summary>Circuito de la caminata, en el espacio de la raíz.</summary>
        public ColossusCircuit Circuit
        {
            get
            {
                EnsureInitialized();
                return circuit;
            }
        }

        /// <summary>Parámetros de la caminata ya limitados por los topes (velocidad de crucero, arranque, apoyo).</summary>
        public ColossusWalkParams Walk
        {
            get
            {
                EnsureInitialized();
                return walk;
            }
        }

        /// <summary>Máquina de estados del B3, con la pose tumbada y los segundos de cada transición ya limitados.</summary>
        public ColossusStates States
        {
            get
            {
                EnsureInitialized();
                return states;
            }
        }

        /// <summary>Solo en el anfitrión: hay una Resolución pedida que espera a que acabe el Despertar.</summary>
        public bool ResolutionPending { get; private set; }

        public ColossusTuning Tuning => tuning;
        public CombatSettings Combat => tuning != null ? tuning.combat : null;

        public Transform Root => transform;

        public bool IsMoving => State.Phase != ColossusPhase.Rest;

        /// <summary>
        /// El mismo tope para cualquier punto del coloso: <see cref="ColossusWalk.Limit"/> y <see cref="ColossusPose.Limit"/>
        /// ya ajustan la caminata y la pose de prueba para que el punto más lejano de cada hueso lo cumpla. Desde el aviso
        /// de una Sacudida hasta que se endereza, el tope propio de la Sacudida (<see cref="ColossusShake.Limit"/>,
        /// ADR-020).
        /// </summary>
        public float PointSpeedCap(Vector3 worldPoint)
        {
            if (tuning == null) return 0f;
            return shakeNow.Stage != ColossusShakeStage.None && states != null
                ? states.Shake.Limits.MaxLinearSpeed
                : tuning.maxLinearSpeed;
        }

        /// <summary>Transform del hueso.</summary>
        public Transform Bone(ColossusBone bone) => bones[(int)bone];

        void Awake() => EnsureInitialized();

        // Copias de la malla con pesos agrandadas por Resize (ColossusSkin); son de esta instancia.
        readonly List<Mesh> scaledMeshes = new();

        public override void OnDestroy()
        {
            foreach (Mesh m in scaledMeshes)
                if (m != null) Destroy(m);
            scaledMeshes.Clear();
            base.OnDestroy();
        }

        /// <summary>
        /// Guarda la pose de reposo, mide palancas y alcances, construye el circuito y limita la caminata. Lo llama Awake;
        /// es público para las pruebas EditMode, donde Awake no corre. Solo hace algo la primera vez, con los huesos aún en
        /// la pose del prefab.
        /// </summary>
        public void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;

            // Tamaño (28 nov 2026): antes de guardar la pose de reposo y medir nada.
            Resize(tuning != null ? tuning.Size : 1f);

            rest = new Quaternion[ColossusSkeleton.Count];
            restPositions = new Vector3[ColossusSkeleton.Count];
            offsets = new Quaternion[ColossusSkeleton.Count];
            for (int i = 0; i < ColossusSkeleton.Count; i++)
            {
                rest[i] = bones[i] != null ? bones[i].localRotation : Quaternion.identity;
                restPositions[i] = bones[i] != null ? bones[i].localPosition : Vector3.zero;
            }
            levers = MeasureLevers();

            if (tuning == null) return;
            circuit = new ColossusCircuit(tuning.CircuitParams);
            walk = ColossusWalk.Limit(tuning.WalkParams, levers, circuit.MaxCurvature, circuit.MaxCurvatureRate,
                tuning.Limits);
            testPose = ColossusPose.Limit(tuning.TestPoseParams, levers, tuning.Limits);

            // Máquina de estados (B3): pose tumbada y, medido en el prefab, cuánto tardan el aviso, levantarse y tumbarse.
            ColossusLieParams lie = ColossusStates.Limit(tuning.LieParams, levers);
            var draft = new ColossusStates(walk, circuit, lie);
            lie = ColossusStates.LimitSeconds(lie, walk, levers, tuning.Limits,
                MeasureReach(Transition(draft, ColossusTransition.Telegraph)),
                MeasureReach(Transition(draft, ColossusTransition.Rise)),
                MeasureReach(Transition(draft, ColossusTransition.Lie)));
            // El FBX reemplaza la pose procedural. La máquina y el mezclador comparten el mismo reloj.
            if (tuning.awakenPlaybackSpeed > 1f && TryGetComponent(out ColossusClips clips) && clips.enabled)
            {
                lie.TelegraphSeconds = Mathf.Max(CombatSettings.MinWarning,
                    lie.TelegraphSeconds / tuning.awakenPlaybackSpeed);
                lie.RiseSeconds /= tuning.awakenPlaybackSpeed;
            }

            // Sacudida (B4): cuánto recorre cada esquina al agacharse, medido en el prefab, y amplitudes recortadas hasta
            // caber en sus topes con la caminata debajo.
            ColossusShakeParams prepared = ColossusShake.Prepare(tuning.ShakeParams, levers);
            ColossusShakeParams shake = ColossusShake.Limit(prepared, tuning.Limits,
                ColossusWalk.LegTurn(walk, circuit.MaxCurvature), MeasureReach((float s, Quaternion[] pose, out float drop) =>
                    ColossusShake.CrouchPose(prepared, s, pose, out drop)));
            states = new ColossusStates(walk, circuit, lie, shake);
        }

        static PoseAt Transition(ColossusStates draft, ColossusTransition transition) =>
            (float s, Quaternion[] pose, out float drop) => draft.TransitionPose(transition, s, pose, out drop);

        public override void OnNetworkSpawn()
        {
            StartHunt();
            if (!IsServer) return;
            ColossusPhase phase = tuning != null ? tuning.startPhase : ColossusPhase.Rest;
            double now = ServerClock.Now();
            ResolutionPending = false;
            // La fase anterior es la misma: un cliente cuya hora vaya un poco por detrás ya ve la fase inicial.
            state.Value = new ColossusState
            {
                Phase = phase, StartTime = now, Seed = (uint)Random.Range(int.MinValue, int.MaxValue),
                FromPhase = phase, FromStartTime = now, ShakeTime = double.PositiveInfinity,
            };
        }

        void Update()
        {
            SampleTime = ServerClock.Now();
            if (IsServer) StepHost(SampleTime);
            ApplyPose(State, SampleTime);
            if (syncPhysics) Physics.SyncTransforms();
            if (IsSpawned)
            {
                PublishChanges(SampleTime);
                UpdateImpacts();
            }
        }

        // Eventos del coloso (ADR-025): cada máquina avisa, por el EventBus, de los cambios de fase y de etapa de la
        // Sacudida que ve en su propia pose. Nada de esto viaja por la red.
        void PublishChanges(double time)
        {
            ColossusPhase phase = ColossusStates.PhaseAt(State, time);
            ColossusShakeStage stage = shakeNow.Stage;
            if (!seenAny)
            {
                seenAny = true;
                seenPhase = phase;
                seenStage = stage;
                return;
            }
            if (phase != seenPhase)
            {
                EventBus.Publish(new ColossusPhaseChanged { From = seenPhase, To = phase, Time = time });
                seenPhase = phase;
            }
            if (stage != seenStage)
            {
                EventBus.Publish(new ColossusShakeStageChanged
                {
                    From = seenStage, To = stage, Start = shakeNow.Start, Time = time,
                });
                seenStage = stage;
            }
        }

        /// <summary>
        /// Solo el anfitrión: Calma → Despertar. Lo llaman las teclas de depuración del B3; en el S4, el disparador del
        /// encuentro. Devuelve false fuera de la Calma.
        /// </summary>
        public bool RequestAwaken()
        {
            if (!IsServer || States == null) return false;
            if (!states.TryAwaken(state.Value, ServerClock.Now(), out ColossusState next)) return false;
            state.Value = next;
            return true;
        }

        /// <summary>
        /// Solo el anfitrión: pide la Resolución (en el S4, la victoria). Empieza en cuanto la caminata no esté a mitad de
        /// apoyar las patas o levantar la cabeza; pedida durante el Despertar, espera a Caos. Devuelve false si no hay
        /// caminata desde la que resolver.
        /// </summary>
        public bool RequestResolution()
        {
            if (!IsServer || States == null) return false;
            ColossusPhase p = state.Value.Phase;
            if (p != ColossusPhase.Awaken && p != ColossusPhase.Chaos && p != ColossusPhase.Walk) return false;
            ResolutionPending = true;
            StepHost(ServerClock.Now());
            return true;
        }

        /// <summary>
        /// Solo el anfitrión (S4 · B3, issue #84): reinicia el encuentro con el coloso tumbado en Calma y una semilla
        /// nueva, desde cualquier fase del encuentro, y olvida una Resolución pedida. Devuelve false fuera de ellas
        /// (caminata del B2, pose de prueba o reposo).
        /// </summary>
        public bool RequestRestart()
        {
            if (!IsServer || States == null) return false;
            uint seed = (uint)Random.Range(int.MinValue, int.MaxValue);
            if (!states.TryRestart(state.Value, ServerClock.Now(), seed, out ColossusState next)) return false;
            ResolutionPending = false;
            ResetHunt();
            state.Value = next;
            return true;
        }

        /// <summary>
        /// Solo el anfitrión, para depurar (B4, la tecla F7 de <c>ColossusDebugKeys</c>): lanza una Sacudida ya, con su
        /// aviso; la serie de la semilla sigue desde ella. Devuelve false fuera de Caos o si hay una en curso o a punto de
        /// empezar.
        /// </summary>
        public bool RequestShake()
        {
            if (!IsServer || States == null || !ClimberRegistry.HasRider(transform)) return false;
            if (hunting && (LastPlan.Action == HuntAction.Attack && LastPlan.End > SampleTime ||
                Earlier.Action == HuntAction.Attack && Earlier.End > SampleTime)) return false;
            if (!states.TryShake(state.Value, ServerClock.Now(), out ColossusState next)) return false;
            state.Value = next;
            return true;
        }

        // El anfitrión pasa solo del Despertar a Caos al acabar, y empieza la Resolución pendiente en cuanto puede.
        void StepHost(double now)
        {
            if (states == null) return;
            ColossusState current = state.Value;
            if (states.TryAdvance(current, now, out ColossusState next)) current = next;
            if (current.Phase == ColossusPhase.Chaos && states.Shake.Enabled)
                states.UpdateRiders(ref current, now, ClimberRegistry.HasRider(transform), shakeNow.Stage);
            if (!current.Equals(state.Value)) state.Value = current;
            if (ResolutionPending && states.TryResolve(state.Value, now, out next))
            {
                state.Value = next;
                ResolutionPending = false;
            }
        }

        /// <summary>
        /// Coloca los huesos como los vería cualquier máquina con ese estado a esa hora del servidor, y deja en
        /// <see cref="CurrentShake"/> la Sacudida de esa hora. Lo usa Update; es público para las pruebas EditMode.
        /// </summary>
        public void ApplyPose(in ColossusState s, double time)
        {
            EnsureInitialized();
            shakeNow = states != null ? states.ShakeAt(s, time) : ColossusShake.None;
            shakeSampledAt = time;
            GetPoseAt(s, time, offsets, out Vector3 bodyPosition, out float bodyYaw, out float bodyRoll);
            SetBones(offsets, bodyPosition, bodyYaw, bodyRoll);
        }

        void SetBones(Quaternion[] pose, Vector3 bodyPosition, float bodyYaw, float bodyRoll = 0f)
        {
            Quaternion yaw = Quaternion.Euler(0f, bodyYaw, 0f);
            // Vaivén de la Sacudida (B4): alrededor de un eje a ras de suelo, bajo el centro y a lo largo del cuerpo.
            Quaternion roll = bodyRoll != 0f ? Quaternion.AngleAxis(bodyRoll, yaw * Vector3.forward) : Quaternion.identity;
            var pivot = new Vector3(bodyPosition.x, 0f, bodyPosition.z);
            for (int i = 0; i < ColossusSkeleton.Count; i++)
            {
                if (bones[i] == null) continue;
                if (ColossusSkeleton.Parent((ColossusBone)i) < 0)
                {
                    // La pelvis lleva el avance, el giro del circuito, lo que baja al tumbarse o agacharse y el vaivén; el
                    // resto del esqueleto cuelga de ella.
                    bones[i].localPosition = pivot + roll * (bodyPosition + yaw * restPositions[i] - pivot);
                    bones[i].localRotation = roll * yaw * rest[i] * pose[i];
                }
                else
                {
                    bones[i].localRotation = rest[i] * pose[i];
                }
            }
        }

        /// <summary>
        /// Pose a una hora del servidor: giro de cada hueso respecto de su reposo, y posición, rumbo y alabeo (el vaivén de
        /// la Sacudida) del centro del coloso en el espacio de la raíz. En el reposo y la pose de prueba, el centro se queda
        /// en el origen.
        /// </summary>
        public void GetPoseAt(in ColossusState s, double time, Quaternion[] result, out Vector3 bodyPosition,
            out float bodyYaw, out float bodyRoll)
        {
            EnsureInitialized();
            bodyPosition = Vector3.zero;
            bodyYaw = 0f;
            bodyRoll = 0f;
            ColossusPhase phase = ColossusStates.PhaseAt(s, time);
            if (states != null && ColossusStates.Handles(phase))
            {
                states.Evaluate(s, time, result, out bodyPosition, out bodyYaw, out bodyRoll);
                if (hunting && (phase == ColossusPhase.Chaos ||
                    phase == ColossusPhase.Resolution && s.FromPhase == ColossusPhase.Chaos))
                {
                    double at = phase == ColossusPhase.Resolution ? s.StartTime : time;
                    HuntSegment leg = PlanAt(at);
                    Vector3 origin = leg.Position(at);
                    bodyPosition.x = origin.x;
                    bodyPosition.z = origin.z;
                    bodyYaw = leg.Yaw(at);
                }
                return;
            }
            double elapsed = time - s.StartTime;
            if (phase == ColossusPhase.TestPose && tuning != null) ColossusPose.Evaluate(testPose, elapsed, result);
            else ColossusPose.Evaluate(default, elapsed, result);
        }

        // Palanca de cada articulación: distancia del hueso al punto más lejano de las cajas que mueve (las suyas y las de
        // sus hijos). Alcance de cada grupo: distancia horizontal del origen de la raíz a su punto más lejano. En la pose
        // del prefab.
        ColossusLevers MeasureLevers()
        {
            Dictionary<Transform, int> owner = BoneOwners();
            var result = new ColossusLevers();
            var corners = new Vector3[8];
            foreach (Collider c in GetComponentsInChildren<Collider>(true))
            {
                int bone = OwnerOf(c.transform, owner);
                if (bone < 0) continue;
                Corners(c, corners);
                foreach (Vector3 p in corners)
                {
                    for (int joint = bone; joint >= 0; joint = ColossusSkeleton.Parent((ColossusBone)joint))
                    {
                        if (bones[joint] == null) continue;
                        float d = Vector3.Distance(bones[joint].position, p);
                        switch ((ColossusBone)joint)
                        {
                            case ColossusBone.Neck: result.Neck = Mathf.Max(result.Neck, d); break;
                            case ColossusBone.Head: result.Head = Mathf.Max(result.Head, d); break;
                            default:
                                if (IsLeg(joint, out bool upper))
                                {
                                    if (upper) result.Hip = Mathf.Max(result.Hip, d);
                                    else result.Knee = Mathf.Max(result.Knee, d);
                                }
                                break;
                        }
                    }

                    Vector3 local = transform.InverseTransformPoint(p);
                    float horizontal = new Vector2(local.x, local.z).magnitude;
                    result.RollReach = Mathf.Max(result.RollReach, new Vector2(local.x, local.y).magnitude);
                    if (IsLeg(bone, out _)) result.LegReach = Mathf.Max(result.LegReach, horizontal);
                    else if (bone == (int)ColossusBone.Neck || bone == (int)ColossusBone.Head)
                        result.HeadReach = Mathf.Max(result.HeadReach, horizontal);
                    else result.TrunkReach = Mathf.Max(result.TrunkReach, horizontal);
                }
            }

            // Patas (B3): muslo, de la cadera a la rodilla; pierna, de la rodilla a lo más bajo de sus cajas.
            float upperSum = 0f, lowerSum = 0f;
            int legs = 0;
            for (int leg = 0; leg < ColossusSkeleton.LegCount; leg++)
            {
                int lowerBone = (int)ColossusSkeleton.Lower((ColossusLeg)leg);
                Transform upper = bones[(int)ColossusSkeleton.Upper((ColossusLeg)leg)], lower = bones[lowerBone];
                if (upper == null || lower == null) continue;
                float sole = 0f;
                foreach (Collider c in lower.GetComponentsInChildren<Collider>(true))
                {
                    if (OwnerOf(c.transform, owner) != lowerBone) continue;
                    Corners(c, corners);
                    foreach (Vector3 p in corners) sole = Mathf.Max(sole, Vector3.Dot(lower.position - p, lower.up));
                }
                upperSum += Vector3.Distance(upper.position, lower.position);
                lowerSum += sole;
                legs++;
            }
            if (legs > 0)
            {
                result.UpperLeg = upperSum / legs;
                result.LowerLeg = lowerSum / legs;
            }
            return result;
        }

        // Cuánto recorren las esquinas de las cajas por unidad de avance de una transición (las del B3 y agacharse en la
        // Sacudida del B4), en el espacio de la raíz: recorre la transición en pasos pequeños y toma la primera y la segunda
        // diferencia de cada esquina. Deja el esqueleto en reposo. Solo depende del prefab y del asset, así que da lo mismo
        // en todas las máquinas.
        ColossusReach MeasureReach(PoseAt poseAt)
        {
            const int steps = 100;
            Dictionary<Transform, int> owner = BoneOwners();
            var boxes = new List<Collider>();
            var head = new List<bool>();
            foreach (Collider c in GetComponentsInChildren<Collider>(true))
            {
                int bone = OwnerOf(c.transform, owner);
                if (bone < 0) continue;
                boxes.Add(c);
                head.Add(bone == (int)ColossusBone.Neck || bone == (int)ColossusBone.Head);
            }

            var pose = new Quaternion[ColossusSkeleton.Count];
            var corners = new Vector3[8];
            var prev = new Vector3[boxes.Count * 8];
            var prevRate = new Vector3[boxes.Count * 8];
            var reach = new ColossusReach();
            for (int i = 0; i <= steps; i++)
            {
                poseAt(i / (float)steps, pose, out float drop);
                SetBones(pose, new Vector3(0f, -drop, 0f), 0f);
                for (int b = 0; b < boxes.Count; b++)
                {
                    Corners(boxes[b], corners);
                    for (int k = 0; k < 8; k++)
                    {
                        int j = b * 8 + k;
                        Vector3 p = transform.InverseTransformPoint(corners[k]);
                        if (i > 0)
                        {
                            Vector3 rate = (p - prev[j]) * steps;
                            float bend = i > 1 ? (rate - prevRate[j]).magnitude * steps : 0f;
                            if (head[b])
                            {
                                reach.Head = Mathf.Max(reach.Head, rate.magnitude);
                                reach.HeadBend = Mathf.Max(reach.HeadBend, bend);
                            }
                            else
                            {
                                reach.Body = Mathf.Max(reach.Body, rate.magnitude);
                                reach.BodyBend = Mathf.Max(reach.BodyBend, bend);
                            }
                            prevRate[j] = rate;
                        }
                        prev[j] = p;
                    }
                }
            }

            for (int i = 0; i < pose.Length; i++) pose[i] = Quaternion.identity;
            SetBones(pose, Vector3.zero, 0f);
            return reach;
        }

        /// <summary>
        /// Escala del coloso respecto del prefab (<see cref="ColossusTuning.size"/>), aplicada al inicializarse. Lo que se
        /// guarda en el espacio local de un hueso a tamaño 1 (los puntos débiles) se multiplica por esto.
        /// </summary>
        public float Size { get; private set; } = 1f;

        // Aleja los huesos de sus padres y agranda las cajas, todo respecto de la raíz. Los huesos siguen sin escala
        // (ADR-017): el espacio local de un hueso mide en metros, así que la replicación de los escaladores no cambia.
        // Sale del asset, así que es igual en todas las máquinas.
        void Resize(float k)
        {
            if (Mathf.Approximately(k, 1f)) return;
            Size = k;
            var boneSet = new HashSet<Transform>();
            foreach (Transform bone in bones)
            {
                if (bone == null) continue;
                boneSet.Add(bone);
                bone.localPosition *= k;
            }
            foreach (SkinnedMeshRenderer skin in GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                Mesh scaled = ColossusSkin.Resize(skin, k);
                if (scaled != null) scaledMeshes.Add(scaled);
            }
            var shapes = new HashSet<Transform>();
            foreach (Collider c in GetComponentsInChildren<Collider>(true))
            {
                Transform t = c.transform;
                if (t == transform || boneSet.Contains(t) || !shapes.Add(t)) continue;
                t.localPosition *= k;
                t.localScale *= k;
            }
        }

        Dictionary<Transform, int> BoneOwners()
        {
            var owner = new Dictionary<Transform, int>();
            for (int i = 0; i < ColossusSkeleton.Count; i++)
                if (bones[i] != null) owner[bones[i]] = i;
            return owner;
        }

        static int OwnerOf(Transform t, Dictionary<Transform, int> owner)
        {
            for (; t != null; t = t.parent)
                if (owner.TryGetValue(t, out int bone)) return bone;
            return -1;
        }

        static bool IsLeg(int bone, out bool upper)
        {
            upper = false;
            for (int leg = 0; leg < ColossusSkeleton.LegCount; leg++)
            {
                if (bone == (int)ColossusSkeleton.Upper((ColossusLeg)leg)) { upper = true; return true; }
                if (bone == (int)ColossusSkeleton.Lower((ColossusLeg)leg)) return true;
            }
            return false;
        }

        // Esquinas en mundo: las de la caja orientada si es un BoxCollider (no depende de la física, vale en EditMode) y,
        // si no, las de sus límites.
        static void Corners(Collider c, Vector3[] result)
        {
            if (c is BoxCollider box)
            {
                Vector3 half = box.size * 0.5f;
                for (int i = 0; i < 8; i++)
                {
                    var local = new Vector3((i & 1) == 0 ? -half.x : half.x, (i & 2) == 0 ? -half.y : half.y,
                        (i & 4) == 0 ? -half.z : half.z);
                    result[i] = box.transform.TransformPoint(box.center + local);
                }
                return;
            }
            // La física de una escena de previsualización puede conservar bounds del frame anterior.
            // Las mallas del gólem ya tienen sus límites en el espacio local del hueso.
            if (c is MeshCollider mesh && mesh.sharedMesh != null)
            {
                Bounds local = mesh.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                    result[i] = mesh.transform.TransformPoint(new Vector3(
                        (i & 1) == 0 ? local.min.x : local.max.x,
                        (i & 2) == 0 ? local.min.y : local.max.y,
                        (i & 4) == 0 ? local.min.z : local.max.z));
                return;
            }
            Bounds b = c.bounds;
            for (int i = 0; i < 8; i++)
                result[i] = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y,
                    (i & 4) == 0 ? b.min.z : b.max.z);
        }

#if UNITY_EDITOR
        void OnValidate()
        {
            if (bones == null || bones.Length != ColossusSkeleton.Count)
                System.Array.Resize(ref bones, ColossusSkeleton.Count);
            var missing = new List<string>();
            for (int i = 0; i < bones.Length; i++)
                if (bones[i] == null) missing.Add(((ColossusBone)i).ToString());
            if (missing.Count > 0)
                Debug.LogWarning($"[{nameof(ColossusBody)}] {name}: faltan huesos ({string.Join(", ", missing)}).", this);
        }
#endif
    }
}
