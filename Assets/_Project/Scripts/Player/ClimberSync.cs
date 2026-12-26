using System;
using ANDES.Core;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Replicación del escalador (S1 · C2, issue #32; ADR-002 y ADR-006, decisión 3). Sustituye al NetworkTransform
    /// provisional de B2. El dueño escribe su pose como <see cref="ClimbSnapshot"/>: al Escalar, relativa a la superficie
    /// agarrada (base + pose local, como el <c>FBasedMovementInfo</c> de Unreal); en otro estado, en espacio de mundo.
    /// Los demás interpolan en el espacio de esa base y luego pasan a mundo con su propia copia de la superficie, así que
    /// el retraso de red no despega al escalador de algo que se mueve. El aliento va en otra variable, también escrita
    /// solo por el dueño (<see cref="BreathSnapshot"/>).
    /// <para>Es también lo que otros módulos leen del escalador (<see cref="IClimberView"/>, ADR-021), en
    /// <c>ClimberSync.View.cs</c>.</para>
    /// </summary>
    [RequireComponent(typeof(ClimberMotor), typeof(CharacterController))]
    public partial class ClimberSync : NetworkBehaviour
    {
        [SerializeField, Tooltip("Asset ReplicationTuning (Assets/_Project/Tuning): búfer de interpolación de los " +
                                 "compañeros (S2-4, issue #56). Sin asignar, los valores iniciales.")]
        ReplicationTuning tuning;

        readonly NetworkVariable<ClimbSnapshot> pose = new(
            default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

        readonly NetworkVariable<BreathSnapshot> breath = new(
            BreathSnapshot.From(1f, false), NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);

        ClimberMotor motor;
        CharacterController body;

        // Observador: lo último recibido y el búfer de poses, cada una con su base y su estado (S2-4, issue #56).
        readonly PoseBuffer buffer = new();
        readonly PlaybackClock clock = new();
        readonly LagEstimator lag = new();
        ClimbSnapshot applied;
        Transform appliedFrame; // base de «applied» (lo más nuevo); con appliedOnWorld, sin uso
        bool appliedOnWorld = true;
        bool waitingForBase;    // la base aún no existe aquí, o desapareció

        // Lo que se muestra este frame: base y estado de la pose que se ve, no de la última recibida.
        Transform shownFrame;
        bool shownOnWorld = true;
        ClimberState shownState;

        /// <summary>
        /// Estado del escalador: el del motor en el dueño; en los demás, el de la pose que se ve (llega con ella, unos
        /// 100 ms después del mensaje).
        /// </summary>
        public ClimberState State => IsOwner ? motor.State : shownState;

        /// <summary>Colgado de la cuerda: +1 sube, −1 baja, 0 no (S4 · B5). En las copias, lo último recibido.</summary>
        public int RopeClimb => IsOwner ? motor.RopeClimb : applied.State == ClimberState.Hang ? applied.RopeClimb : 0;

        /// <summary>Escalando, la mano que se le está soltando: +1 la derecha, −1 la izquierda, 0 ninguna. En las copias, lo
        /// último recibido.</summary>
        public int GripSlip => IsOwner ? motor.GripSlip : applied.State == ClimberState.Climb && Mathf.Abs(applied.RopeClimb) <= 1 ? applied.RopeClimb : 0;

        /// <summary>De espaldas a la pared, preparando un salto hacia atrás. En las copias dura hasta que se ve el salto, que
        /// llega un poco después que el aviso.</summary>
        public bool BackCharging => IsOwner ? motor.ChargingBack : shownState == ClimberState.Climb && chargedBack;
        bool chargedBack; // en el último mensaje en que escalaba

        /// <summary>Hacia dónde va el salto en la pared (x = derecha, y = arriba del cuerpo). Cero si no está saltando. En las
        /// copias, lo último recibido: con la curva, la velocidad no lo dice.</summary>
        public Vector2 WallJumpAim =>
            IsOwner ? (motor.State == ClimberState.WallJump ? motor.WallJumpAim : Vector2.zero)
            : applied.State == ClimberState.WallJump ? ClimbSnapshot.UnpackAim(applied.RopeClimb) : Vector2.zero;

        /// <summary>Coronando, por dónde empezó el movimiento, de 0 a 1: un borde bajo se pasa sin colgarse primero. En las
        /// copias, lo último recibido.</summary>
        public float MantleStart =>
            IsOwner ? motor.MantleStart : applied.State == ClimberState.Mantle ? applied.RopeClimb / 100f : 0f;

        /// <summary>
        /// Solo en las copias: este frame se muestra el paso de una base a otra (el tramo entre la última pose en la base
        /// anterior y la primera en la nueva, un envío). Ahí no hay un espacio común en que medir.
        /// </summary>
        public bool ChangingBase { get; private set; }

        /// <summary>Aliento entre 0 y 1, en cualquier copia (solo lectura para los compañeros).</summary>
        public float BreathNormalized => IsOwner ? motor.Breath.Normalized : breath.Value.Normalized;

        /// <summary>Agotado, en cualquier copia.</summary>
        public bool BreathExhausted => IsOwner ? motor.Breath.Exhausted : breath.Value.Exhausted;

        /// <summary>Fracción del aliento que hay que recuperar tras agotarse (la misma para todos: es del ajuste).</summary>
        public float BreathRecoveryFraction =>
            motor.ClimbTuning != null ? motor.ClimbTuning.exhaustionRecoveryFraction : 1f;

        // -------------------------------------------------------------------------------------------------------------
        // Solo lectura, para el banco de medición del S2 (issue #55): en qué espacio medir esta copia y qué le llega.

        /// <summary>
        /// Base en cuyo espacio va la pose de esta copia: la superficie agarrada (en el dueño) o la de la pose que se ve
        /// (en los demás). Null = mundo.
        /// </summary>
        public Transform BaseFrame
        {
            get
            {
                if (!IsOwner) return shownOnWorld ? null : shownFrame;
                return OwnerBase(out _) is IClimbSurface surface ? surface.Frame : null;
            }
        }

        /// <summary>La base de la pose se encontró en esta máquina (en el dueño, siempre).</summary>
        public bool BaseResolved => IsOwner || (applied.IsSet && !waitingForBase);

        /// <summary>Teletransportes del dueño: al cambiar, la pose salta a propósito.</summary>
        public byte TeleportCount => IsOwner ? motor.TeleportCount : applied.TeleportCount;

        /// <summary>Hora del servidor que se mostró en el último frame (solo en las copias de los demás).</summary>
        public double RenderTimeNow { get; private set; }

        /// <summary>Segundos entre envíos del dueño (un tick de red).</summary>
        public double SendInterval => 1.0 / NetworkManager.NetworkConfig.TickRate;

        /// <summary>Hueco entre dos poses a partir del cual el dueño estuvo quieto (no envía si no cambia).</summary>
        public double IdleGapSeconds => SendInterval * tuning.idleGapSends;

        /// <summary>Cada snapshot del dueño que llega a esta copia (no en el dueño).</summary>
        public event Action<ClimbSnapshot> SnapshotReceived;

        void Awake()
        {
            motor = GetComponent<ClimberMotor>();
            body = GetComponent<CharacterController>();
            AwakeView();
            if (tuning == null) tuning = ScriptableObject.CreateInstance<ReplicationTuning>(); // valores iniciales
        }

        public override void OnNetworkSpawn()
        {
            ClimberRegistry.Add(this);
            if (IsOwner)
            {
                // El escalador propio de un cliente aparece tras el ajuste inicial de la hora (ConnectionApproved): desde
                // aquí la hora del servidor no salta por un mensaje tardío (issue #57). Vale para todo lo que la usa.
                if (!IsServer) tuning.ApplyClock(NetworkManager.NetworkTimeSystem);
                return;
            }
            pose.OnValueChanged += OnPoseChanged;
            Receive(pose.Value, live: false); // puede ser antiguo (el dueño estaba quieto): no mide retraso
        }

        public override void OnNetworkDespawn()
        {
            pose.OnValueChanged -= OnPoseChanged;
            ResetBalance();
            ClimberRegistry.Remove(this);
        }

        // Después del motor (Update) y de lo que mueva las superficies.
        void LateUpdate()
        {
            if (!IsSpawned) return;
            if (IsOwner)
            {
                TickActivate();
                Publish();
            }
            else Follow();
            UpdateBalance();
        }

        // -------------------------------------------------------------------------------------------------------------
        // Dueño: escribe la pose solo cuando cambia (NGO la envía en el siguiente tick).

        void Publish()
        {
            NetworkBehaviour baseBehaviour = OwnerBase(out bool gripped);
            Vector3 position;
            Quaternion rotation;
            if (gripped)
            {
                position = motor.Anchor.LocalPosition;
                rotation = motor.Anchor.LocalRotation;
            }
            else
            {
                Transform frame = baseBehaviour != null ? ((IClimbSurface)baseBehaviour).Frame : null;
                ClimbSpace.ToLocal(frame, transform.position, transform.rotation, out position, out rotation);
            }

            var next = new ClimbSnapshot
            {
                Base = baseBehaviour != null ? new NetworkBehaviourReference(baseBehaviour) : ClimbSnapshot.WorldBase,
                Position = position,
                Rotation = rotation,
                State = motor.State,
                TeleportCount = motor.TeleportCount,
                RopeClimb = (sbyte)(motor.State == ClimberState.Climb ? (motor.ChargingBack ? ClimbSnapshot.BackCharge : motor.GripSlip)
                    : motor.State == ClimberState.Mantle ? Mathf.RoundToInt(100f * motor.MantleStart)
                    : motor.State == ClimberState.WallJump ? ClimbSnapshot.PackAim(motor.WallJumpAim) : motor.RopeClimb),
                Time = NetworkManager.ServerTime.Time,
            };
            if (!next.SamePose(pose.Value)) pose.Value = next;

            breath.Value = BreathSnapshot.From(motor.Breath.Normalized, motor.Breath.Exhausted);
        }

        // Base del dueño, si se puede nombrar en red: escalando, coronando o en un salto en la pared (B9, issue #44), la superficie
        // agarrada (gripped = true, la pose sale del agarre); de pie, lo escalable que pisa (S2-3, issue #50; ADR-008).
        // Null = mundo (cayendo, o de pie en un suelo sin Climbable).
        NetworkBehaviour OwnerBase(out bool gripped)
        {
            gripped = false;
            // Colgado de un ancla (S4 · B5): en el espacio de la parte en que está clavada, para que los demás lo vean ir
            // con ella como lo ve el dueño.
            if (motor.State == ClimberState.Hang)
                return motor.TetherSurface is NetworkBehaviour rope && rope.IsSpawned ? rope : null;
            if (ClimberTransitions.RidesSurface(motor.State))
            {
                ClimbAnchor anchor = motor.Anchor;
                if (!anchor.IsValid || anchor.Surface is not NetworkBehaviour held) return null;
                gripped = true;
                return held;
            }
            return motor.StandingSurface is NetworkBehaviour standing && standing.IsSpawned ? standing : null;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Los demás: reciben, interpolan en el espacio de la base y pasan a mundo.

        void OnPoseChanged(ClimbSnapshot previous, ClimbSnapshot current) => Receive(current, live: true);

        void Receive(in ClimbSnapshot next, bool live)
        {
            SnapshotChange change = ClimbSnapshot.Compare(applied, next);
            if (change == SnapshotChange.Ignore) return;
            SnapshotReceived?.Invoke(next);

            if (live) lag.Observe(NetworkManager.ServerTime.Time - next.Time, tuning.lagSmoothing);

            if (!TryResolveFrame(next.Base, out Transform frame, out bool onWorld))
            {
                // La superficie aún no está spawneada aquí (o ya no): se espera y se salta a ella cuando aparezca.
                applied = next;
                if (next.State == ClimberState.Climb) chargedBack = next.RopeClimb == ClimbSnapshot.BackCharge;
                waitingForBase = true;
                buffer.Clear();
                clock.Stop();
                return;
            }

            if (waitingForBase) change = SnapshotChange.Teleport;
            waitingForBase = false;

            // Un cambio de base no toca lo que ya está en el búfer: cada pose lleva la suya y la copia cambia de base
            // cuando llega a la primera pose en la nueva.
            if (change == SnapshotChange.Teleport)
            {
                buffer.Clear();
                clock.Reset(Math.Min(next.Time, Target())); // antes de la muestra se ve la muestra: sin espera
            }
            AddSample(next, frame, onWorld);

            applied = next;
            if (next.State == ClimberState.Climb) chargedBack = next.RopeClimb == ClimbSnapshot.BackCharge;
            appliedFrame = frame;
            appliedOnWorld = onWorld;
            if (change == SnapshotChange.Teleport) Show(buffer[buffer.Count - 1]);
        }

        void Follow()
        {
            if (!applied.IsSet) return;

            // La base desapareció (despawn) o aún no llegó: quieto hasta poder resolverla.
            if (!appliedOnWorld && appliedFrame == null) waitingForBase = true;
            if (waitingForBase)
            {
                if (!TryResolveFrame(applied.Base, out appliedFrame, out appliedOnWorld)) return;
                waitingForBase = false;
                buffer.Clear();
                AddSample(applied, appliedFrame, appliedOnWorld);
                clock.Reset(Math.Min(applied.Time, Target()));
                Show(buffer[0]);
                return;
            }

            // Hora que se muestra: avanza hacia «ahora − retraso medido − margen» sin pasar nunca de lo recibido. Si falta
            // un envío, la copia espera donde está y luego alcanza al dueño sin saltar (S2-4, issue #56).
            double target = Target();
            clock.SkipTo(buffer.SkipStill(clock.Time, target));
            double renderTime = clock.Advance(Time.deltaTime, target, buffer.NewestTime, tuning.Rates);
            RenderTimeNow = renderTime;

            buffer.Segment(renderTime, out PoseSample from, out PoseSample to, out float t);
            buffer.DropBefore(renderTime);

            // Una base que ya no existe (despawn): de la anterior se pasa a la nueva; si es la nueva, a esperar.
            if (!Alive(to))
            {
                waitingForBase = true;
                return;
            }
            if (!Alive(from))
            {
                from = to;
                t = 0f;
            }

            if (PoseSample.SameBase(from, to))
            {
                ChangingBase = false;
                ShowBase(to, from.State); // el estado de la pose de la que viene; en la siguiente, el suyo
                Place(Vector3.LerpUnclamped(from.Position, to.Position, t),
                      Quaternion.SlerpUnclamped(from.Rotation, to.Rotation, t));
                return;
            }

            // Paso de una base a otra (agarrarse, caer sobre la losa): las dos poses a mundo, cada una con su base tal
            // como está ahora, y se interpola ahí. Ya cuenta como la base nueva; el estado cambia al llegar.
            ChangingBase = true;
            ClimbSpace.ToWorld(Frame(from), from.Position, from.Rotation, out Vector3 a, out Quaternion aRotation);
            ClimbSpace.ToWorld(Frame(to), to.Position, to.Rotation, out Vector3 b, out Quaternion bRotation);
            ShowBase(to, from.State);
            transform.SetPositionAndRotation(Vector3.LerpUnclamped(a, b, t),
                                             Quaternion.SlerpUnclamped(aRotation, bRotation, t));
        }

        // Lo que se debería mostrar ahora: la hora del servidor menos el retraso medido y el margen del búfer.
        double Target() => NetworkManager.ServerTime.Time - Math.Max(lag.Seconds, 0.0) - tuning.interpolationMargin;

        void AddSample(in ClimbSnapshot snapshot, Transform frame, bool onWorld)
        {
            buffer.Add(new PoseSample(snapshot.Time, snapshot.Position, snapshot.Rotation, frame, onWorld, snapshot.State),
                       SendInterval, IdleGapSeconds);
        }

        static bool Alive(in PoseSample sample) => sample.OnWorld || sample.Frame != null;

        static Transform Frame(in PoseSample sample) => sample.OnWorld ? null : sample.Frame;

        // Muestra una pose tal cual (teletransporte, base recién encontrada).
        void Show(in PoseSample sample)
        {
            ChangingBase = false;
            ShowBase(sample, sample.State);
            Place(sample.Position, sample.Rotation);
        }

        void ShowBase(in PoseSample sample, ClimberState state)
        {
            shownFrame = Frame(sample);
            shownOnWorld = sample.OnWorld;
            shownState = state;
            // Como el dueño: escalando, en un salto en la pared o coronando no lleva CharacterController.
            body.enabled = !ClimberTransitions.RidesSurface(state);
        }

        // Pose local de la base que se muestra → mundo.
        void Place(Vector3 localPosition, Quaternion localRotation)
        {
            ClimbSpace.ToWorld(shownOnWorld ? null : shownFrame, localPosition, localRotation,
                               out Vector3 position, out Quaternion rotation);
            transform.SetPositionAndRotation(position, rotation);
        }

        // Base «mundo», o la Climbable spawneada aquí a la que apunta la referencia.
        bool TryResolveFrame(in NetworkBehaviourReference reference, out Transform frame, out bool onWorld)
        {
            frame = null;
            onWorld = reference.Equals(ClimbSnapshot.WorldBase);
            if (onWorld) return true;

            if (!reference.TryGet(out NetworkBehaviour behaviour, NetworkManager)) return false;
            if (behaviour is not IClimbSurface surface || !surface.IsUsable()) return false;
            frame = surface.Frame;
            return true;
        }
    }
}
