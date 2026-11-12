using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Capa visual del escalador, primer tramo (S2-4, issue #56; ADR-009): cuando la pose replicada da un salto que ya
    /// venía del dueño (agarrarse, doblar una esquina, ponerse de pie al coronar), el hijo <see cref="visual"/> se queda
    /// donde estaba y lo alcanza en <see cref="ReplicationTuning.visualSmoothingSeconds"/>. Solo cosmético y local: la
    /// raíz, la física y lo que se replica no cambian (ADR-009). Funciona igual en el dueño y en las copias.
    /// <para>Un salto es moverse en un frame, en el espacio de la base, más del doble de lo que el dueño puede en ese
    /// estado (el criterio del hito, <see cref="SpeedLimits"/>). Los teletransportes no se suavizan. Se ejecuta después de
    /// <see cref="ClimberSync"/> (que coloca a los compañeros en LateUpdate).</para>
    /// </summary>
    [DefaultExecutionOrder(100)]
    [RequireComponent(typeof(ClimberSync), typeof(ClimberMotor))]
    public class ClimberVisual : MonoBehaviour
    {
        [SerializeField, Tooltip("Hijo con el cuerpo visible (cápsula, nariz). La raíz no se toca.")]
        Transform visual;

        [SerializeField, Tooltip("Asset ReplicationTuning (Assets/_Project/Tuning). Sin asignar, 0,1 s.")]
        ReplicationTuning tuning;

        ClimberSync sync;
        ClimberMotor motor;
        SpeedLimits limits;
        bool hasLimits;

        // Frame anterior, en el espacio de su base.
        bool hasPrevious;
        Transform previousFrame;
        bool previousOnWorld;
        Vector3 previousRoot, previousVisual;
        Quaternion previousVisualRotation;
        ClimberState previousState;
        byte previousTeleport;

        // Desfase actual de lo visible respecto a la raíz, en el espacio de la base actual.
        Vector3 offset;
        Quaternion rotationOffset = Quaternion.identity;

        void Awake()
        {
            sync = GetComponent<ClimberSync>();
            motor = GetComponent<ClimberMotor>();
        }

        void OnDisable()
        {
            hasPrevious = false;
            if (visual != null) visual.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        }

        void LateUpdate()
        {
            if (visual == null || !sync.IsSpawned) return;
            if (!hasLimits && motor.Tuning != null && motor.ClimbTuning != null)
            {
                limits = SpeedLimits.From(motor.Tuning, motor.ClimbTuning);
                hasLimits = true;
            }

            float dt = Time.deltaTime;
            Transform frame = sync.BaseFrame;
            bool onWorld = frame == null;
            ClimbSpace.ToLocal(frame, transform.position, transform.rotation, out Vector3 root, out Quaternion rootRotation);
            ClimberState state = sync.State;
            byte teleport = sync.TeleportCount;

            if (hasPrevious && teleport == previousTeleport && dt > 0f && hasLimits &&
                (previousOnWorld || previousFrame != null))
            {
                // Dónde quedan ahora, en la base actual, la raíz y lo visible del frame anterior (pegados a su base).
                Vector3 previousRootNow = Rebase(previousRoot);
                ClimbSpace.ToWorld(previousOnWorld ? null : previousFrame, previousVisual, previousVisualRotation,
                                   out Vector3 visualWorld, out Quaternion visualWorldRotation);
                ClimbSpace.ToLocal(frame, visualWorld, visualWorldRotation, out Vector3 visualNow,
                                   out Quaternion visualRotationNow);

                float step = (root - previousRootNow).magnitude;
                float limit = 2f * limits.For(previousState, state) * dt;
                if (step > limit)
                {
                    // Salto de pose: lo visible se queda donde estaba y lo alcanza poco a poco.
                    offset = visualNow - root;
                    rotationOffset = Quaternion.Inverse(rootRotation) * visualRotationNow;
                }
                else if (frame != previousFrame)
                {
                    // Cambio de base sin salto: el desfase pendiente pasa al espacio nuevo.
                    offset = visualNow - root;
                }

                float keep = Mathf.Exp(-dt / Mathf.Max(0.01f, tuning != null ? tuning.visualSmoothingSeconds : 0.1f));
                offset *= keep;
                rotationOffset = Quaternion.Slerp(Quaternion.identity, rotationOffset, keep);
            }
            else
            {
                offset = Vector3.zero;
                rotationOffset = Quaternion.identity;
            }

            Vector3 visualLocal = root + offset;
            Quaternion visualRotation = rootRotation * rotationOffset;
            ClimbSpace.ToWorld(frame, visualLocal, visualRotation, out Vector3 position, out Quaternion rotation);
            visual.SetPositionAndRotation(position, rotation);

            hasPrevious = true;
            previousFrame = frame;
            previousOnWorld = onWorld;
            previousRoot = root;
            previousVisual = visualLocal;
            previousVisualRotation = visualRotation;
            previousState = state;
            previousTeleport = teleport;

            Vector3 Rebase(Vector3 local)
            {
                if (frame == previousFrame) return local;
                ClimbSpace.ToWorld(previousOnWorld ? null : previousFrame, local, Quaternion.identity, out Vector3 world,
                                   out _);
                ClimbSpace.ToLocal(frame, world, Quaternion.identity, out Vector3 now, out _);
                return now;
            }
        }
    }
}
