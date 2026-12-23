using System.Collections.Generic;
using ANDES.Core;
using ANDES.Player;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Rope
{
    /// <summary>
    /// Anclas con cuerda en red (S4 · B5, issue #88; GDD 4.2, 4.5 y 4.6; ADR-002 y ADR-023). El anfitrión es dueño de las
    /// anclas: lleva el contador por encuentro, quién está atado a cuál, valida clavar y atarse con lo que sabe del
    /// escalador (<see cref="IClimberView"/>) y las agota (<see cref="PitonHost"/>). Cada cliente es dueño de su movimiento
    /// y su aliento: ve en la lista a qué ancla está atado y se lo dice a su motor (<see cref="ClimberMotor.SetTether(IClimbSurface, Vector3, float)"/>),
    /// que cumple la cuerda, y paga el aliento de atarse. De la cuerda solo viajan los extremos (el ancla y quién está
    /// atado) y el evento de tensión; cada máquina la dibuja (<see cref="RopeLine"/>; CLAUDE.md).
    /// <para>La acción del ancla (Q, o Y / Triángulo en el mando): agarrado, se ata al ancla más cercana a menos de
    /// <see cref="PitonTuning.tetherRadius"/>, aunque ya tenga atados, o, si no hay, clava una nueva en la pared, a la altura
    /// del pecho; atado, se suelta (colgado, con impulso hacia donde apunta). Los rechazos se avisan en pantalla
    /// (<see cref="Notice"/>).</para>
    /// <para>Cordada (GDD 4.2): con 2 o más atados a la misma ancla, el que cae solo queda colgando si otro de los atados
    /// sigue agarrado; si no, sigue cayendo y queda desatado. Lo decide el dueño de cada escalador con lo que ve de los
    /// demás (<see cref="ClimberMotor.RopeBears"/>), como el resto de su movimiento (ADR-002).</para>
    /// <para>La misma acción, sin cuerda, junto a un compañero con un extremo libre lo ata a él: la cordada entre
    /// compañeros, en línea y de hasta 4 (<c>Pitons.Partners.cs</c>). Quien va atado a un ancla no se ata a compañeros, ni
    /// al revés.</para>
    /// </summary>
    [DisallowMultipleComponent]
    public partial class Pitons : NetworkBehaviour
    {
        [SerializeField, Tooltip("Asset PitonTuning con el contador, la duración y la cuerda. Sin él, los valores iniciales.")]
        PitonTuning tuning;

        [SerializeField, Tooltip("Depuración: escribe en la consola cada ancla clavada, atado, suelta y agotada.")]
        bool logEvents = true;

        NetworkList<PitonState> list;
        NetworkList<RopeTie> ties;
        readonly NetworkVariable<byte> placed = new();
        readonly Dictionary<ushort, PitonVisual> visuals = new();
        readonly Dictionary<ulong, RopeLine> ropes = new();

        // Object Pooling (ADR-027): las anclas y las cuerdas dibujadas se reutilizan en vez de crearse y destruirse.
        Pool<PitonVisual> visualPool;
        Pool<RopeLine> ropePool;
        readonly List<ushort> staleVisuals = new();
        readonly List<ulong> staleRopes = new();
        PitonHost host;
        bool ownsTuning;

        // Dueño local.
        ClimberMotor localMotor;
        ClimberInput localInput;
        IClimberView localView;
        ushort applied;     // ancla que su motor tiene puesta
        string notice = "";
        float noticeUntil;

        /// <summary>Las anclas spawneadas en esta máquina, o null. Lo lee la interfaz.</summary>
        public static Pitons Current { get; private set; }

        public PitonTuning Tuning => tuning;

        public int Count => list?.Count ?? 0;

        public PitonState this[int index] => list[index];

        /// <summary>Anclas que quedan por clavar en este encuentro.</summary>
        public int Left => Mathf.Max(0, tuning.maxPerEncounter - placed.Value);

        /// <summary>Hora del servidor de este frame.</summary>
        public double Now => NetworkManager != null && NetworkManager.IsListening ? NetworkManager.ServerTime.Time : 0.0;

        /// <summary>El aviso que se ve ahora (rechazos), o vacío.</summary>
        public string Notice => Time.time < noticeUntil ? notice : "";

        /// <summary>Índice del ancla a la que está atado ese cliente, o -1.</summary>
        public int IndexTetheredTo(ulong clientId)
        {
            int t = TieOf(clientId);
            return t >= 0 ? IndexOf(ties[t].Piton) : -1;
        }

        /// <summary>Cuántos están atados a esa ancla.</summary>
        public int TiesOn(ushort id)
        {
            int n = 0;
            if (ties == null) return n;
            for (int t = 0; t < ties.Count; t++)
                if (ties[t].Piton == id)
                    n++;
            return n;
        }

        /// <summary>El ancla más cercana a <paramref name="chest"/> a menos del radio para atarse, o -1.</summary>
        public int IndexInReach(Vector3 chest)
        {
            int near = -1;
            float best = tuning.tetherRadius;
            for (int i = 0; i < Count; i++)
            {
                float d = Vector3.Distance(WorldPosition(list[i]), chest);
                if (d > best) continue;
                best = d;
                near = i;
            }
            return near;
        }

        /// <summary>
        /// Ese cliente sostiene la cordada: está agarrado y otro atado a su ancla cuelga de ella (GDD 4.2; se marca en
        /// pantalla y sobre él, GDD 8).
        /// </summary>
        public bool IsHolding(ulong clientId)
        {
            if (IsHoldingPartner(clientId)) return true;
            int t = TieOf(clientId);
            if (t < 0) return false;
            IClimberView climber = ClimberRegistry.Find(clientId);
            if (climber == null || !climber.TryGetGrip(out _, out _)) return false;
            ushort id = ties[t].Piton;
            for (int k = 0; k < ties.Count; k++)
            {
                RopeTie other = ties[k];
                if (other.Piton == id && other.Climber != clientId && StateOf(other.Climber) == ClimberState.Hang)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// La cuerda de esa ancla sostiene a <paramref name="clientId"/> si cae: sola sostiene a uno; con 2 o más atados,
        /// solo si otro de ellos sigue agarrado (GDD 4.2).
        /// </summary>
        public bool Bears(ushort id, ulong clientId)
        {
            if (TiesOn(id) <= 1) return true;
            for (int k = 0; k < ties.Count; k++)
            {
                RopeTie other = ties[k];
                if (other.Piton != id || other.Climber == clientId) continue;
                IClimberView climber = ClimberRegistry.Find(other.Climber);
                if (climber != null && climber.TryGetGrip(out _, out _)) return true;
            }
            return false;
        }

        /// <summary>El ancla en mundo con la pose de este frame (la parte en que se clavó puede moverse).</summary>
        public Vector3 WorldPosition(in PitonState p)
        {
            IClimbSurface surface = Resolve(p.Surface);
            return surface != null ? surface.Frame.TransformPoint(p.LocalPosition) : p.LocalPosition;
        }

        void Awake()
        {
            if (tuning == null)
            {
                tuning = ScriptableObject.CreateInstance<PitonTuning>(); // valores iniciales
                ownsTuning = true;
            }
            list = new NetworkList<PitonState>(); // antes del spawn, como pide NGO
            ties = new NetworkList<RopeTie>();
            partners = new NetworkList<PartnerTie>();
        }

        public override void OnNetworkSpawn()
        {
            Current = this;
            visualPool ??= new Pool<PitonVisual>(() => new PitonVisual(tuning), v => v.SetActive(true),
                v => v.SetActive(false), v => v.Destroy(), tuning.maxPooled);
            ropePool ??= new Pool<RopeLine>(() => new RopeLine(tuning), r => r.Acquire(), r => r.Release(),
                r => r.Destroy(), tuning.maxPooled);
            visualPool.Prewarm(tuning.prewarmPitons);
            ropePool.Prewarm(tuning.prewarmRopes);
            if (!IsServer) return;
            host = new PitonHost(tuning.maxPerEncounter);
            Publish();
            EventBus.Subscribe<EncounterRestarted>(OnRestarted);
            EventBus.Subscribe<ClimberRespawned>(OnClimberRespawned);
            NetworkManager.OnClientDisconnectCallback += OnRespawned;
        }

        public override void OnNetworkDespawn()
        {
            if (Current == this) Current = null;
            EventBus.Unsubscribe<EncounterRestarted>(OnRestarted);
            EventBus.Unsubscribe<ClimberRespawned>(OnClimberRespawned);
            if (NetworkManager != null) NetworkManager.OnClientDisconnectCallback -= OnRespawned;
            ForgetLocal();
            foreach (PitonVisual v in visuals.Values) visualPool?.Release(v);
            visuals.Clear();
            foreach (RopeLine r in ropes.Values) ropePool?.Release(r);
            ropes.Clear();
            ReleasePartnerVisuals();
            visualPool?.Clear(); // al despawnear sí se destruye todo
            ropePool?.Clear();
            host = null;
        }

        public override void OnDestroy()
        {
            if (ownsTuning && tuning != null) Destroy(tuning);
            base.OnDestroy();
        }

        void Update()
        {
            if (!IsSpawned) return;
            double now = Now;
            if (IsServer && host != null)
            {
                host.Max = tuning.maxPerEncounter; // se relee por si cambia en juego
                if (host.Tick(now))
                {
                    if (logEvents) Debug.Log($"[{nameof(Pitons)}] t={now:0.00} · un ancla se agotó.", this);
                    Publish();
                }
                TickPartnersHost(now);
            }
            UpdateLocal();
        }

        // Tras mover el coloso y los escaladores en Update: el ancla y la cuerda sin un frame de retraso.
        void LateUpdate()
        {
            if (IsSpawned) UpdateVisuals(Now);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Dueño local: aplica su atado, la regla de la cordada y lee la acción del ancla.

        void UpdateLocal()
        {
            if (!FindLocal()) return;
            ulong me = NetworkManager.LocalClientId;
            int tie = TieOf(me);
            int mine = tie >= 0 ? IndexOf(ties[tie].Piton) : -1;
            ushort id = mine >= 0 ? list[mine].Id : (ushort)0;
            int pair = PartnerTieOf(me);

            // Una sola cuerda a la vez: primero se quita la que ya no está y luego se pone la nueva.
            if (applied != 0 && id != applied)
            {
                localMotor.ClearTether();
                applied = 0;
            }
            DropPartnerRopes(me);
            if (id != 0 && applied == 0)
            {
                PitonState p = list[mine];
                IClimbSurface surface = Resolve(p.Surface);
                if (surface != null) // si la parte aún no está aquí, se espera
                {
                    localMotor.SetTether(surface, p.LocalPosition, tuning.ropeLength);
                    if (!ties[tie].ByPlacing) localMotor.Breath.TrySpend(tuning.tetherCost); // atarse cuesta (GDD 4.6)
                    applied = id;
                }
            }
            UpdatePartnerRopes(me, Time.deltaTime);
            if (applied != 0) localMotor.RopeBears = Bears(applied, me);
            if (localInput.AnchorPressedThisFrame) OnAnchorPressed(me, mine, pair);
        }

        void OnAnchorPressed(ulong me, int mine, int pair)
        {
            if (mine >= 0 || pair >= 0)
            {
                localMotor.ReleaseRope(); // colgado, sale con el vaivén y el impulso hacia donde apunta el stick
                if (pair >= 0) ReleasePartnerRopes();
                UntetherRpc(); // soltarse es una acción deliberada; desata todos sus tramos de cordada
                return;
            }

            // Un compañero libre más cerca que cualquier ancla al alcance: atarse a él (agarrado o de pie).
            Vector3 chest = localMotor.RopeChest;
            bool gripping = localMotor.State == ClimberState.Climb && localMotor.Anchor.IsValid;
            int near = gripping ? IndexInReach(chest) : -1;
            if (TryTiePartner(me, chest, near)) return;
            if (!gripping)
            {
                Notify(PitonHost.Describe(PitonResult.NotGripping));
                return;
            }

            // Un ancla cerca, tenga o no atados: atarse a ella antes que gastar otra (la cordada, GDD 4.2).
            if (near >= 0)
            {
                if (!localMotor.Breath.CanPay(tuning.tetherCost))
                {
                    Notify($"Sin aliento para atarte ({tuning.tetherCost:0})");
                    return;
                }
                TetherRpc(list[near].Id);
                return;
            }
            if (Left <= 0)
            {
                Notify(PitonHost.Describe(PitonResult.NoneLeft));
                return;
            }

            // Clavar una nueva en la pared agarrada, a la altura del pecho y un poco fuera de ella: la cuerda sale del
            // aire, no de dentro de la pared, y así puede rodear lo que tenga delante.
            ClimbAnchor grip = localMotor.Anchor;
            if (grip.Surface is not NetworkBehaviour held || !held.IsSpawned)
            {
                Notify(PitonHost.Describe(PitonResult.NotGripping));
                return;
            }
            Vector3 normal = grip.WorldRotation * Vector3.back; // la cara agarrada mira hacia el escalador
            float depth = Mathf.Max(0f, localMotor.ClimbTuning.surfaceOffset - tuning.anchorStandOff);
            Vector3 point = chest - normal * depth;
            PlaceRpc(new NetworkBehaviourReference(held), grip.Surface.Frame.InverseTransformPoint(point));
        }

        bool FindLocal()
        {
            IClimberView view = ClimberRegistry.Local;
            if (view == localView && localMotor != null) return localInput != null;
            ForgetLocal();
            if (view is not Component component) return false;
            localView = view;
            localMotor = component.GetComponent<ClimberMotor>();
            localInput = component.GetComponent<ClimberInput>();
            if (localMotor != null)
            {
                localMotor.RopeCaught += OnRopeCaught;
                localMotor.RopeLost += OnRopeLost;
                localMotor.LeashLost += OnLeashLost;
            }
            return localMotor != null && localInput != null;
        }

        void ForgetLocal()
        {
            if (localMotor != null)
            {
                localMotor.RopeCaught -= OnRopeCaught;
                localMotor.RopeLost -= OnRopeLost;
                localMotor.LeashLost -= OnLeashLost;
                if (applied != 0 || appliedPartner != PitonHost.Nobody) localMotor.ClearTether();
            }
            ForgetLocalPartner();
            localMotor = null;
            localInput = null;
            localView = null;
            applied = 0;
        }

        void Notify(string text)
        {
            notice = text;
            noticeUntil = Time.time + tuning.noticeSeconds;
        }

        // Su cuerda se tensó al caer: los demás lo ven en su cuerda (CLAUDE.md: se replica el evento de tensión).
        void OnRopeCaught()
        {
            if (applied != 0 || appliedPartner != PitonHost.Nobody) TensionRpc();
        }

        // En cordada de un ancla nadie lo sostuvo: el motor ya lo soltó; el anfitrión lo desata. En cordada entre
        // compañeros, se separó demasiado de su ancla: solo se desata ese tramo.
        void OnRopeLost()
        {
            if (appliedPartner != PitonHost.Nobody)
            {
                OnPartnerSegmentLost(appliedPartner);
                return;
            }
            UntetherRpc();
            Notify("Nadie sostiene la cordada: caes");
        }

        // -------------------------------------------------------------------------------------------------------------
        // Anfitrión: valida y publica.

        [Rpc(SendTo.Server)]
        void PlaceRpc(NetworkBehaviourReference surface, Vector3 localPosition, RpcParams rpcParams = default)
        {
            if (host == null) return;
            ulong who = rpcParams.Receive.SenderClientId;
            PitonResult result = CheckPlace(ClimberRegistry.Find(who), surface, localPosition);
            if (result == PitonResult.Ok)
                result = host.TryPlace(who, surface, localPosition, Now, tuning.lifetimeSeconds, out _);
            Answer(who, result, $"el cliente {who} clava un ancla ({host.Left} quedan) y queda atado");
        }

        [Rpc(SendTo.Server)]
        void TetherRpc(ushort id, RpcParams rpcParams = default)
        {
            if (host == null) return;
            ulong who = rpcParams.Receive.SenderClientId;
            int i = host.IndexOf(id);
            float distance = i >= 0 ? DistanceTo(ClimberRegistry.Find(who), host.Pitons[i]) : float.PositiveInfinity;
            PitonResult result = host.TryTether(who, id, distance, tuning.tetherRadius + tuning.hostSlack, Now);
            Answer(who, result, $"el cliente {who} se ata al ancla {id} ({host.TiesOn(id)} atados)");
        }

        [Rpc(SendTo.Server)]
        void UntetherRpc(RpcParams rpcParams = default)
        {
            ulong who = rpcParams.Receive.SenderClientId;
            if (host == null || !host.Untether(who, Now)) return;
            Publish();
            if (logEvents) Debug.Log($"[{nameof(Pitons)}] t={Now:0.00} · el cliente {who} se suelta.", this);
        }

        [Rpc(SendTo.SpecifiedInParams)]
        void RejectRpc(PitonResult result, RpcParams rpcParams = default) => Notify(PitonHost.Describe(result));

        [Rpc(SendTo.Server)]
        void TensionRpc(RpcParams rpcParams = default) => TensionEveryoneRpc(rpcParams.Receive.SenderClientId);

        [Rpc(SendTo.Everyone)]
        void TensionEveryoneRpc(ulong climber)
        {
            if (ropes.TryGetValue(climber, out RopeLine r)) r.Snap();
            OnPartnerTension(climber);
        }

        void Answer(ulong who, PitonResult result, string done)
        {
            if (result == PitonResult.Ok)
            {
                Publish();
                if (logEvents) Debug.Log($"[{nameof(Pitons)}] t={Now:0.00} · {done}.", this);
                return;
            }
            RejectRpc(result, RpcTarget.Single(who, RpcTargetUse.Temp));
            if (logEvents) Debug.Log($"[{nameof(Pitons)}] t={Now:0.00} · rechazado ({result}) al cliente {who}.", this);
        }

        // Clavar: agarrado a esa misma parte y con el punto al alcance del pecho.
        PitonResult CheckPlace(IClimberView climber, NetworkBehaviourReference surface, Vector3 localPosition)
        {
            if (host.IsRoped(climber?.OwnerClientId ?? PitonHost.Nobody)) return PitonResult.AlreadyTethered;
            if (host.Left <= 0) return PitonResult.NoneLeft;
            IClimbSurface part = Resolve(surface);
            if (climber == null || part == null || !climber.TryGetGrip(out Transform frame, out Vector3 localCenter) ||
                frame != part.Frame) return PitonResult.NotGripping;
            return Vector3.Distance(localCenter, localPosition) <= tuning.placeReach ? PitonResult.Ok : PitonResult.TooFar;
        }

        // Del escalador al ancla, con lo que sabe el anfitrión: en el espacio de la parte si está agarrado a ella (exacto,
        // la última pose que envió el dueño); si no, en mundo.
        float DistanceTo(IClimberView climber, in PitonState p)
        {
            if (climber == null) return float.PositiveInfinity;
            IClimbSurface part = Resolve(p.Surface);
            if (part != null && climber.TryGetGrip(out Transform frame, out Vector3 localCenter) && frame == part.Frame)
                return Vector3.Distance(localCenter, p.LocalPosition);
            return Vector3.Distance(climber.BodyCenter, WorldPosition(p));
        }

        void OnRestarted(EncounterRestarted _)
        {
            if (host == null) return;
            host.Reset();
            Publish();
            if (logEvents) Debug.Log($"[{nameof(Pitons)}] Reinicio: {host.Left} anclas.", this);
        }

        void OnClimberRespawned(ClimberRespawned e) => OnRespawned(e.ClientId);

        void OnRespawned(ulong clientId)
        {
            if (host != null && host.Untether(clientId, Now)) Publish();
        }

        void Publish()
        {
            list.Clear();
            foreach (PitonState p in host.Pitons) list.Add(p);
            ties.Clear();
            foreach (RopeTie t in host.Ties) ties.Add(t);
            partners.Clear();
            foreach (PartnerTie t in host.Partners) partners.Add(t);
            placed.Value = (byte)Mathf.Clamp(host.Placed, 0, byte.MaxValue);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Todas las máquinas: el ancla, su tiempo y la cuerda de cada atado.

        void UpdateVisuals(double now)
        {
            Camera view = Camera.main;
            float dt = Time.deltaTime;

            staleVisuals.Clear();
            staleVisuals.AddRange(visuals.Keys);
            for (int i = 0; i < Count; i++)
            {
                PitonState p = list[i];
                staleVisuals.Remove(p.Id);
                if (!visuals.TryGetValue(p.Id, out PitonVisual v))
                {
                    v = visualPool.Get();
                    visuals.Add(p.Id, v);
                }
                v.Show(WorldPosition(p), (float)p.Remaining(now), p.Lifetime, TiesOn(p.Id), view);
            }
            foreach (ushort id in staleVisuals)
            {
                visualPool.Release(visuals[id]); // al pool, no a la basura (ADR-027)
                visuals.Remove(id);
            }

            staleRopes.Clear();
            staleRopes.AddRange(ropes.Keys);
            for (int t = 0; t < ties.Count; t++)
            {
                RopeTie tie = ties[t];
                int i = IndexOf(tie.Piton);
                IClimberView climber = ClimberRegistry.Find(tie.Climber);
                if (i < 0 || climber is not Component body) continue;
                staleRopes.Remove(tie.Climber);
                if (!ropes.TryGetValue(tie.Climber, out RopeLine rope))
                {
                    rope = ropePool.Get();
                    ropes.Add(tie.Climber, rope);
                }
                PitonState p = list[i];
                bool mine = climber == localView && localMotor != null;
                // En el dueño, sus apoyos; en las copias, la cuerda los calcula con lo que ve. Llega a las manos colgado
                // y a la cadera si no (el modelo); sin modelo humanoide, al pecho.
                Vector3 end = HoldOf(body, mine ? localMotor.RopeChest : climber.BodyCenter);
                RopeWrap wrap = mine && localMotor.IsTethered ? localMotor.RopeWrap : null;
                rope.Show(WorldPosition(p), end, wrap, WrapSettingsOf(body), body.transform,
                    SlackOf(body, StateOf(tie.Climber)), (float)p.Remaining(now), IsHolding(tie.Climber), dt, view);
            }
            foreach (ulong climber in staleRopes)
            {
                ropePool.Release(ropes[climber]); // al pool, no a la basura (ADR-027)
                ropes.Remove(climber);
            }
            UpdatePartnerVisuals(now, view, dt);
        }

        int IndexOf(ushort id)
        {
            for (int i = 0; i < Count; i++)
                if (list[i].Id == id)
                    return i;
            return -1;
        }

        int TieOf(ulong clientId)
        {
            if (ties == null) return -1;
            for (int t = 0; t < ties.Count; t++)
                if (ties[t].Climber == clientId)
                    return t;
            return -1;
        }

        // El estado de ese escalador tal como se ve aquí (el del motor en el dueño, el replicado en las copias).
        static ClimberState? StateOf(ulong clientId) =>
            ClimberRegistry.Find(clientId) is Component c && c.TryGetComponent(out ClimberSync sync) ? sync.State : null;

        // Cómo se enrolla la cuerda: el mismo ajuste del escalador en todas las máquinas. Sin él, recta.
        static RopeWrapSettings WrapSettingsOf(Component climber) =>
            climber.TryGetComponent(out ClimberMotor motor) && motor.ClimbTuning != null
                ? motor.ClimbTuning.RopeWrap
                : new RopeWrapSettings(0, 0.1f, 0f);

        // Lo que cuelga la cuerda además de la distancia: colgado va tensa; si no, la holgura que deja el ancla al
        // recogerla sola (la misma con que para una caída).
        static float SlackOf(Component climber, ClimberState? state) =>
            state != ClimberState.Hang && climber.TryGetComponent(out ClimberMotor motor) && motor.ClimbTuning != null
                ? motor.ClimbTuning.ropeCatchSlack
                : 0f;

        // Donde el modelo lleva la cuerda (manos o cadera), o el punto dado si no se puede saber.
        static Vector3 HoldOf(Component climber, Vector3 fallback) =>
            climber.TryGetComponent(out ClimberAnimator animator) && animator.TryGetRopeHold(out Vector3 hold)
                ? hold
                : fallback;

        static IClimbSurface Resolve(NetworkBehaviourReference reference) =>
            reference.TryGet(out NetworkBehaviour behaviour) && behaviour is IClimbSurface surface && surface.IsUsable()
                ? surface
                : null;
    }
}
