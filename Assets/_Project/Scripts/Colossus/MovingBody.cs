using Unity.Netcode;
using UnityEngine;

namespace ANDES.Colossus
{
    /// <summary>
    /// Superficie que se traslada, gira y se inclina de forma determinista (S2 · S2-1, issue #54). Sustituye al spike C3
    /// (#36, ADR-012). Precursor del movimiento del coloso del S3 (ADR-002): el anfitrión publica solo
    /// <see cref="MotionState"/> (parámetros y hora del cambio); cada máquina coloca el objeto a partir de la hora del
    /// servidor, sin NetworkTransform. Lo que cuelga de él (paredes con Climbable, losa) se mueve con él, y el escalador
    /// lo sigue porque guarda su agarre en el espacio local de la superficie (ADR-006).
    /// <para>Se mueve antes que nadie en el frame (orden -1000) y sincroniza la física en el acto, para que el motor del
    /// escalador y ClimberSync vean ya la pose de este frame (hallazgo del spike C3).</para>
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    [DisallowMultipleComponent]
    public class MovingBody : NetworkBehaviour
    {
        [SerializeField, Tooltip("Ajustes del movimiento. Editables en el anfitrión durante el Play.")]
        MotionTuning tuning;

        [SerializeField, Tooltip("Llama a Physics.SyncTransforms tras mover, para que los rayos del agarre de este frame " +
                                 "vean la pose nueva.")]
        bool syncPhysics = true;

        [SerializeField, Tooltip("Avisa en la consola si la superficie salta en un frame (más del doble de su velocidad " +
                                 "máxima): comprueba que la hora del servidor del cliente no da saltos.")]
        bool logJumps = true;

        readonly NetworkVariable<MotionState> state = new(
            default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        Vector3 originPosition;
        Quaternion originRotation;
        Vector3 lastPosition;
        Quaternion lastRotation;
        bool hasLast;

        /// <summary>Saltos detectados desde que se conectó (ver <see cref="logJumps"/>).</summary>
        public int JumpCount { get; private set; }

        /// <summary>Hora del servidor con la que se colocó este frame (0 sin conexión).</summary>
        public double SampleTime { get; private set; }

        /// <summary>Estado publicado (en el anfitrión, el último que escribió).</summary>
        public MotionState State => IsSpawned ? state.Value : default;

        /// <summary>Velocidad lineal máxima de la traslación, en m/s; la sonda la usa para separar saltos de la superficie.</summary>
        public float PeakLinearSpeed
        {
            get
            {
                MotionParams p = State.To;
                return p.Moving ? BodyMotion.PeakSpeed(p.Amplitude, p.Period) : 0f;
            }
        }

        /// <summary>Ajuste del movimiento. El banco de medición lo cambia en el anfitrión antes de conectar (corrida de
        /// control con la superficie quieta, issue #55).</summary>
        public MotionTuning Tuning
        {
            get => tuning;
            set => tuning = value;
        }

        void Awake()
        {
            originPosition = transform.position;
            originRotation = transform.rotation;
        }

        public override void OnNetworkSpawn()
        {
            if (!IsServer) return;
            MotionParams p = tuning != null ? tuning.ToParams() : MotionParams.Still;
            state.Value = new MotionState { From = p, To = p, ChangeTime = ServerTime(), BlendSeconds = 0f };
        }

        void Update()
        {
            SampleTime = ServerTime();
            if (IsServer && IsSpawned) PublishTuningChanges(SampleTime);

            GetPoseAt(SampleTime, out Vector3 position, out Quaternion rotation);
            if (logJumps) CheckJump(position, rotation);
            transform.SetPositionAndRotation(position, rotation);
            if (syncPhysics) Physics.SyncTransforms();
        }

        /// <summary>Pose en mundo en cualquier hora del servidor; sin conexión, la de origen.</summary>
        public void GetPoseAt(double time, out Vector3 position, out Quaternion rotation)
        {
            if (!IsSpawned)
            {
                position = originPosition;
                rotation = originRotation;
                return;
            }

            BodyMotion.Evaluate(state.Value, time, out Vector3 offset, out Quaternion localRotation);
            position = originPosition + offset;
            rotation = originRotation * localRotation;
        }

        /// <summary>
        /// Velocidad en mundo del punto <paramref name="worldPoint"/> que va pegado a la superficie, calculada con la pose
        /// de este frame y la de un instante antes. La usará el S2-3 (#50) para heredar la velocidad de la base al saltar.
        /// </summary>
        public Vector3 PointVelocity(Vector3 worldPoint, float dt = 0.02f)
        {
            GetPoseAt(SampleTime, out Vector3 p1, out Quaternion r1);
            GetPoseAt(SampleTime - dt, out Vector3 p0, out Quaternion r0);
            Vector3 local = Quaternion.Inverse(r1) * (worldPoint - p1);
            Vector3 before = p0 + r0 * local;
            return (worldPoint - before) / dt;
        }

        // Un salto es moverse en un frame más del doble de lo que permiten los topes (más 1 cm y 0,5° de margen).
        void CheckJump(Vector3 position, Quaternion rotation)
        {
            if (!IsSpawned || tuning == null)
            {
                hasLast = false;
                return;
            }
            if (hasLast && Time.deltaTime > 0f)
            {
                float maxStep = 2f * tuning.maxLinearSpeed * Time.deltaTime + 0.01f;
                float maxTurn = 2f * 3f * tuning.maxAngularSpeed * Time.deltaTime + 0.5f; // tres giros a la vez
                float step = Vector3.Distance(position, lastPosition);
                float turn = Quaternion.Angle(rotation, lastRotation);
                if (step > maxStep || turn > maxTurn)
                {
                    JumpCount++;
                    Debug.LogWarning($"[Superficie] {name} saltó {step / Time.deltaTime:F2} m/s y {turn / Time.deltaTime:F1} °/s " +
                                     $"en un frame (hora {SampleTime:F3}, saltos {JumpCount}).", this);
                }
            }
            lastPosition = position;
            lastRotation = rotation;
            hasLast = true;
        }

        // Anfitrión: si el ajuste cambió, lo publica como mezcla desde el movimiento actual. Un cambio que llega durante
        // otra mezcla espera a que termine, para no saltar desde una pose a medio mezclar.
        void PublishTuningChanges(double now)
        {
            if (tuning == null) return;
            MotionState current = state.Value;
            MotionParams next = tuning.ToParams();
            if (next.Equals(current.To) || current.IsBlending(now)) return;

            state.Value = new MotionState
            {
                From = current.To,
                To = next,
                ChangeTime = now,
                BlendSeconds = BodyMotion.SafeBlendSeconds(current.To, next, tuning.Limits, tuning.blendSeconds),
            };
        }

        static double ServerTime()
        {
            NetworkManager nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsListening) return 0.0;
            if (!nm.IsServer && !nm.IsConnectedClient) return 0.0; // el cliente aún no tiene hora del servidor
            return nm.ServerTime.Time;
        }
    }
}
