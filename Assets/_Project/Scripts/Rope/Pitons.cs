using System.Collections.Generic;
using ANDES.Core;
using ANDES.Player;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Rope
{
    /// <summary>
    /// Anclas con cuerda en red (S4 · B5, issue #88; GDD 4.2, 4.5 y 4.6; ADR-002 y ADR-023). El anfitrión es dueño de las anclas: lleva
    /// el contador por encuentro, valida clavar y atarse con lo que sabe del escalador (<see cref="IClimberView"/>) y las
    /// agota (<see cref="PitonHost"/>). Cada cliente es dueño de su movimiento y su aliento: ve en la lista a qué ancla está
    /// atado y se lo dice a su motor (<see cref="ClimberMotor.SetTether"/>), que cumple la cuerda, y paga el aliento de
    /// atarse. De la cuerda solo viajan los extremos (el ancla y quien está atado) y el evento de tensión; cada máquina la
    /// dibuja con su simulación (<see cref="PitonVisual"/>; CLAUDE.md).
    /// <para>La acción del ancla (Q, o Y / Triángulo en el mando): agarrado, se ata al ancla libre más cercana a menos de
    /// <see cref="PitonTuning.tetherRadius"/> o, si no hay, clava una nueva en la pared, a la altura del pecho; atado, se
    /// suelta. Los rechazos se avisan en pantalla (<see cref="Notice"/>).</para>
    /// </summary>
    [DisallowMultipleComponent]
    public class Pitons : NetworkBehaviour
    {
        [SerializeField, Tooltip("Asset PitonTuning con el contador, la duración y la cuerda. Sin él, los valores iniciales.")]
        PitonTuning tuning;

        [SerializeField, Tooltip("Depuración: escribe en la consola cada ancla clavada, atado, suelta y agotada.")]
        bool logEvents = true;

        NetworkList<PitonState> list;
        readonly NetworkVariable<byte> placed = new();
        readonly Dictionary<ushort, PitonVisual> visuals = new();
        readonly List<ushort> stale = new();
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
            for (int i = 0; i < Count; i++)
                if (list[i].Tethered == clientId)
                    return i;
            return -1;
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
        }

        public override void OnNetworkSpawn()
        {
            Current = this;
            if (!IsServer) return;
            host = new PitonHost(tuning.maxPerEncounter);
            Publish();
            EncounterSignals.Restarted += OnRestarted;
            EncounterSignals.Respawned += OnRespawned;
            NetworkManager.OnClientDisconnectCallback += OnRespawned;
        }

        public override void OnNetworkDespawn()
        {
            if (Current == this) Current = null;
            EncounterSignals.Restarted -= OnRestarted;
            EncounterSignals.Respawned -= OnRespawned;
            if (NetworkManager != null) NetworkManager.OnClientDisconnectCallback -= OnRespawned;
            ForgetLocal();
            foreach (PitonVisual v in visuals.Values) v.Destroy();
            visuals.Clear();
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
            }
            UpdateLocal();
        }

        // Tras mover el coloso y los escaladores en Update: el ancla y la cuerda sin un frame de retraso.
        void LateUpdate()
        {
            if (IsSpawned) UpdateVisuals(Now);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Dueño local: aplica su atado y lee la acción del ancla.

        void UpdateLocal()
        {
            if (!FindLocal()) return;
            ulong me = NetworkManager.LocalClientId;
            int mine = IndexTetheredTo(me);
            ushort id = mine >= 0 ? list[mine].Id : (ushort)0;
            if (id != applied)
            {
                if (id == 0)
                {
                    localMotor.ClearTether();
                    applied = 0;
                }
                else
                {
                    PitonState p = list[mine];
                    IClimbSurface surface = Resolve(p.Surface);
                    if (surface == null) return; // la parte aún no está aquí: se espera
                    localMotor.SetTether(surface, p.LocalPosition, tuning.ropeLength);
                    if (!p.TetherByPlacing) localMotor.Breath.TrySpend(tuning.tetherCost); // atarse cuesta (GDD 4.6)
                    applied = id;
                }
            }
            if (localInput.AnchorPressedThisFrame) OnAnchorPressed(me, mine);
        }

        void OnAnchorPressed(ulong me, int mine)
        {
            if (mine >= 0)
            {
                UntetherRpc(); // soltarse es una acción deliberada
                return;
            }
            if (localMotor.State != ClimberState.Climb || !localMotor.Anchor.IsValid)
            {
                Notify(PitonHost.Describe(PitonResult.NotGripping));
                return;
            }

            // Un ancla libre cerca: atarse a ella antes que gastar otra.
            Vector3 chest = localMotor.RopeChest;
            int near = -1;
            float best = tuning.tetherRadius;
            for (int i = 0; i < Count; i++)
            {
                if (list[i].HasTether) continue;
                float d = Vector3.Distance(WorldPosition(list[i]), chest);
                if (d > best) continue;
                best = d;
                near = i;
            }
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

            // Clavar una nueva en la pared agarrada, a la altura del pecho.
            ClimbAnchor grip = localMotor.Anchor;
            if (grip.Surface is not NetworkBehaviour held || !held.IsSpawned)
            {
                Notify(PitonHost.Describe(PitonResult.NotGripping));
                return;
            }
            Vector3 normal = grip.WorldRotation * Vector3.back; // la cara agarrada mira hacia el escalador
            Vector3 wall = chest - normal * localMotor.ClimbTuning.surfaceOffset;
            PlaceRpc(new NetworkBehaviourReference(held), grip.Surface.Frame.InverseTransformPoint(wall));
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
            if (localMotor != null) localMotor.RopeCaught += OnRopeCaught;
            return localMotor != null && localInput != null;
        }

        void ForgetLocal()
        {
            if (localMotor != null)
            {
                localMotor.RopeCaught -= OnRopeCaught;
                if (applied != 0) localMotor.ClearTether();
            }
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
            if (applied != 0) TensionRpc(applied);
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
            PitonResult result = host.TryTether(who, id, distance, tuning.tetherRadius + tuning.hostSlack);
            Answer(who, result, $"el cliente {who} se ata al ancla {id}");
        }

        [Rpc(SendTo.Server)]
        void UntetherRpc(RpcParams rpcParams = default)
        {
            ulong who = rpcParams.Receive.SenderClientId;
            if (host == null || !host.Untether(who)) return;
            Publish();
            if (logEvents) Debug.Log($"[{nameof(Pitons)}] t={Now:0.00} · el cliente {who} se suelta.", this);
        }

        [Rpc(SendTo.SpecifiedInParams)]
        void RejectRpc(PitonResult result, RpcParams rpcParams = default) => Notify(PitonHost.Describe(result));

        [Rpc(SendTo.Server)]
        void TensionRpc(ushort id) => TensionEveryoneRpc(id);

        [Rpc(SendTo.Everyone)]
        void TensionEveryoneRpc(ushort id)
        {
            if (visuals.TryGetValue(id, out PitonVisual v)) v.Snap();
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
            if (host.TetheredTo(climber?.OwnerClientId ?? PitonHost.Nobody) >= 0) return PitonResult.AlreadyTethered;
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

        void OnRestarted()
        {
            if (host == null) return;
            host.Reset();
            Publish();
            if (logEvents) Debug.Log($"[{nameof(Pitons)}] Reinicio: {host.Left} anclas.", this);
        }

        void OnRespawned(ulong clientId)
        {
            if (host != null && host.Untether(clientId)) Publish();
        }

        void Publish()
        {
            list.Clear();
            foreach (PitonState p in host.Pitons) list.Add(p);
            placed.Value = (byte)Mathf.Clamp(host.Placed, 0, byte.MaxValue);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Todas las máquinas: el ancla, su tiempo y la cuerda hasta quien está atado.

        void UpdateVisuals(double now)
        {
            stale.Clear();
            foreach (ushort id in visuals.Keys) stale.Add(id);
            Camera view = Camera.main;
            for (int i = 0; i < Count; i++)
            {
                PitonState p = list[i];
                stale.Remove(p.Id);
                if (!visuals.TryGetValue(p.Id, out PitonVisual v))
                {
                    v = new PitonVisual(tuning);
                    visuals.Add(p.Id, v);
                }
                IClimberView climber = p.HasTether ? ClimberRegistry.Find(p.Tethered) : null;
                Vector3? end = climber != null ? ChestOf(climber) : null;
                v.Show(WorldPosition(p), end, (float)p.Remaining(now), (float)(p.ExpiresAt - p.PlacedAt), Time.deltaTime,
                    view);
            }
            foreach (ushort id in stale)
            {
                visuals[id].Destroy();
                visuals.Remove(id);
            }
        }

        // El extremo de la cuerda en el escalador: el pecho del motor en el dueño, el centro del cuerpo en las copias.
        Vector3 ChestOf(IClimberView climber) =>
            climber == localView && localMotor != null ? localMotor.RopeChest : climber.BodyCenter;

        static IClimbSurface Resolve(NetworkBehaviourReference reference) =>
            reference.TryGet(out NetworkBehaviour behaviour) && behaviour is IClimbSurface surface && surface.IsUsable()
                ? surface
                : null;
    }
}
