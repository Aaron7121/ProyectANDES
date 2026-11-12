using System;
using Unity.Netcode;
using Unity.Netcode.Components;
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
    /// </summary>
    [RequireComponent(typeof(ClimberMotor), typeof(CharacterController))]
    public class ClimberSync : NetworkBehaviour
    {
        // Retraso de red medido: peso de cada snapshot nuevo en la media móvil. Bajo = estable ante picos sueltos.
        const float LagSmoothing = 0.1f;

        readonly NetworkVariable<ClimbSnapshot> pose = new(
            default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Owner);

        readonly NetworkVariable<BreathSnapshot> breath = new(
            BreathSnapshot.From(1f, false), NetworkVariableReadPermission.Everyone,
            NetworkVariableWritePermission.Owner);

        ClimberMotor motor;
        CharacterController body;

        // Observador: lo último aplicado y cómo interpolar hacia lo siguiente.
        readonly BufferedLinearInterpolatorVector3 positionInterpolator = new();
        readonly BufferedLinearInterpolatorQuaternion rotationInterpolator = new();
        ClimbSnapshot applied;
        Transform appliedFrame; // base de «applied»; con appliedOnWorld, sin uso
        bool appliedOnWorld = true;
        bool waitingForBase;    // la base aún no existe aquí, o desapareció
        double lagEstimate = -1; // segundos entre que el dueño produce la pose y llega aquí; < 0 = sin medir

        /// <summary>Estado del escalador: el del motor en el dueño, el último recibido en los demás.</summary>
        public ClimberState State => IsOwner ? motor.State : applied.State;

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
        /// Base en cuyo espacio va la pose de esta copia: la superficie agarrada (en el dueño) o la del último snapshot
        /// aplicado (en los demás). Null = mundo.
        /// </summary>
        public Transform BaseFrame
        {
            get
            {
                if (!IsOwner) return appliedOnWorld ? null : appliedFrame;
                return OwnerBase(out _) is IClimbSurface surface ? surface.Frame : null;
            }
        }

        /// <summary>La base de la pose se encontró en esta máquina (en el dueño, siempre).</summary>
        public bool BaseResolved => IsOwner || (applied.IsSet && !waitingForBase);

        /// <summary>Teletransportes del dueño: al cambiar, la pose salta a propósito.</summary>
        public byte TeleportCount => IsOwner ? motor.TeleportCount : applied.TeleportCount;

        /// <summary>Hora del servidor que se mostró en el último frame (solo en las copias de los demás).</summary>
        public double RenderTimeNow { get; private set; }

        /// <summary>Cada snapshot del dueño que llega a esta copia (no en el dueño).</summary>
        public event Action<ClimbSnapshot> SnapshotReceived;

        void Awake()
        {
            motor = GetComponent<ClimberMotor>();
            body = GetComponent<CharacterController>();
        }

        public override void OnNetworkSpawn()
        {
            if (IsOwner) return;
            pose.OnValueChanged += OnPoseChanged;
            Receive(pose.Value, live: false); // puede ser antiguo (el dueño estaba quieto): no mide retraso
        }

        public override void OnNetworkDespawn()
        {
            pose.OnValueChanged -= OnPoseChanged;
        }

        // Después del motor (Update) y de lo que mueva las superficies.
        void LateUpdate()
        {
            if (!IsSpawned) return;
            if (IsOwner) Publish();
            else Follow();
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
                Time = NetworkManager.ServerTime.Time,
            };
            if (!next.SamePose(pose.Value)) pose.Value = next;

            breath.Value = BreathSnapshot.From(motor.Breath.Normalized, motor.Breath.Exhausted);
        }

        // Base del dueño, si se puede nombrar en red: escalando o en un salto en la pared (B9, issue #44), la superficie
        // agarrada (gripped = true, la pose sale del agarre); de pie, lo escalable que pisa (S2-3, issue #50; ADR-008).
        // Null = mundo (cayendo, o de pie en un suelo sin Climbable).
        NetworkBehaviour OwnerBase(out bool gripped)
        {
            gripped = false;
            if (ClimberTransitions.IsAttached(motor.State))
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

            if (live) MeasureLag(next.Time);
            // Como el dueño: escalando o en un salto en la pared no lleva CharacterController.
            body.enabled = !ClimberTransitions.IsAttached(next.State);

            if (!TryResolveFrame(next.Base, out Transform frame, out bool onWorld))
            {
                // La superficie aún no está spawneada aquí (o ya no): se espera y se salta a ella cuando aparezca.
                applied = next;
                waitingForBase = true;
                return;
            }

            if (waitingForBase) change = SnapshotChange.Teleport;
            waitingForBase = false;

            switch (change)
            {
                case SnapshotChange.Teleport:
                    positionInterpolator.ResetTo(next.Position, next.Time);
                    rotationInterpolator.ResetTo(next.Rotation, next.Time);
                    break;

                case SnapshotChange.Rebase:
                    // La pose que se ve ahora, expresada en la base nueva: se sigue desde ahí sin salto.
                    ClimbSpace.ToLocal(onWorld ? null : frame, transform.position, transform.rotation,
                                       out Vector3 fromPosition, out Quaternion fromRotation);
                    double from = Math.Min(RenderTime(), next.Time - 1e-3);
                    positionInterpolator.ResetTo(fromPosition, from);
                    rotationInterpolator.ResetTo(fromRotation, from);
                    positionInterpolator.AddMeasurement(next.Position, next.Time);
                    rotationInterpolator.AddMeasurement(next.Rotation, next.Time);
                    break;

                default:
                    positionInterpolator.AddMeasurement(next.Position, next.Time);
                    rotationInterpolator.AddMeasurement(next.Rotation, next.Time);
                    break;
            }

            applied = next;
            appliedFrame = frame;
            appliedOnWorld = onWorld;
            if (change == SnapshotChange.Teleport) Place(next.Position, next.Rotation);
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
                positionInterpolator.ResetTo(applied.Position, applied.Time);
                rotationInterpolator.ResetTo(applied.Rotation, applied.Time);
                Place(applied.Position, applied.Rotation);
                return;
            }

            double renderTime = RenderTime();
            RenderTimeNow = renderTime;
            double serverTime = NetworkManager.ServerTime.Time;
            float dt = Time.deltaTime;
            Vector3 localPosition = positionInterpolator.Update(dt, renderTime, serverTime);
            Quaternion localRotation = rotationInterpolator.Update(dt, renderTime, serverTime);

            // Ya se mostró el último snapshot: se coloca exacto. El interpolador de NGO da el objetivo por alcanzado a
            // unos centímetros y se queda ahí (medido el 10 nov 2026: 2,9 cm con el compañero colgado quieto).
            if (renderTime >= applied.Time)
            {
                localPosition = applied.Position;
                localRotation = applied.Rotation;
            }
            Place(localPosition, localRotation);
        }

        // Pose local de la base actual → mundo.
        void Place(Vector3 localPosition, Quaternion localRotation)
        {
            ClimbSpace.ToWorld(appliedOnWorld ? null : appliedFrame, localPosition, localRotation,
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

        // Se muestra la pose de hace «retraso medido + un tick»: siempre hay un snapshot por delante hacia el que
        // interpolar, también en el anfitrión, donde NGO no mide latencia. NetworkTransform.InterpolationBufferTickOffset
        // añade ticks de margen para todo el proyecto (0 por defecto).
        double RenderTime()
        {
            double tick = 1.0 / NetworkManager.NetworkConfig.TickRate;
            double lag = Math.Max(lagEstimate, 0.0);
            double buffer = lag + tick * (1 + Math.Max(NetworkTransform.InterpolationBufferTickOffset, 0));
            return NetworkManager.ServerTime.Time - buffer;
        }

        void MeasureLag(double sentTime)
        {
            double observed = Math.Max(NetworkManager.ServerTime.Time - sentTime, 0.0);
            lagEstimate = lagEstimate < 0 ? observed : lagEstimate + (observed - lagEstimate) * LagSmoothing;
        }
    }
}
