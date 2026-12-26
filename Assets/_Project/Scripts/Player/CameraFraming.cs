using UnityEngine;

namespace ANDES.Player
{
    /// <summary>Encuadre local del escalador. La velocidad del motor excluye el arrastre de la base.</summary>
    public struct CameraFraming
    {
        public Vector3 Lead { get; private set; }
        public float ExtraDistance { get; private set; }
        public float Yaw { get; private set; }
        public float Pitch { get; private set; }
        float manualTime, distanceVelocity, yawVelocity, pitchVelocity;
        Vector3 movementLead, leadVelocity;
        Vector2 pendingLook;

        public CameraFraming(float yaw, float pitch) : this()
        {
            Yaw = yaw;
            Pitch = pitch;
        }

        public void Advance(MovementTuning tuning, ClimberState state, Vector3 velocity, Vector3 forward,
            Vector2 lookDegrees, float dt)
        {
            if (dt <= 0f) return;
            bool looking = lookDegrees != Vector2.zero;
            manualTime = looking ? tuning.cameraLookHold : Mathf.Max(0f, manualTime - dt);

            // Conservar los grados pendientes en vez de promediar píxeles de frames de distinta duración.
            pendingLook += lookDegrees;
            float response = tuning.cameraLookSmoothing > 0f ? 1f - Mathf.Exp(-dt / tuning.cameraLookSmoothing) : 1f;
            Vector2 delta = pendingLook * response;
            pendingLook -= delta;
            Yaw += delta.x;
            Pitch += delta.y;
            if (Pitch < tuning.pitchRange.x || Pitch > tuning.pitchRange.y)
                pendingLook.y = 0f;

            bool auto = tuning.automaticFraming && manualTime <= 0f && !looking;
            float blend = tuning.cameraHalfLife > 0f ? 1f - Mathf.Pow(0.5f, dt / tuning.cameraHalfLife) : 1f;
            Vector3 lead = Vector3.zero;
            // Con arranque suave se mantiene en el aire: si no, cada salto a la carrera la quita y la vuelve a poner.
            bool leads = state == ClimberState.Walk || (tuning.cameraLeadTime > 0f && state == ClimberState.Fall);
            if (auto && leads && tuning.sprintSpeed > 0f)
            {
                velocity.y = 0f;
                lead = Vector3.ClampMagnitude(velocity / tuning.sprintSpeed, 1f) * tuning.cameraLead;
            }
            movementLead = tuning.cameraLeadTime > 0f
                ? Vector3.SmoothDamp(movementLead, lead, ref leadVelocity, tuning.cameraLeadTime, Mathf.Infinity, dt)
                : Vector3.Lerp(movementLead, lead, blend);

            // La órbita se abre también con la mirada manual. El salto en pared conserva el agarre.
            bool attached = ClimberTransitions.IsAttached(state);
            float extra = attached ? tuning.cameraClimbExtraDistance : 0f;
            if (tuning.cameraClimbSmoothTime > 0f)
                ExtraDistance = Mathf.SmoothDamp(ExtraDistance, extra, ref distanceVelocity,
                    tuning.cameraClimbSmoothTime, Mathf.Infinity, dt);
            else
            {
                ExtraDistance = extra;
                distanceVelocity = 0f;
            }

            // En suelo el motor interpreta WASD respecto a la vista. Girar hacia la velocidad aquí
            // convertiría un desplazamiento lateral sostenido en una trayectoria circular.
            if (auto && (attached || state == ClimberState.Walk))
            {
                float step = tuning.cameraReturnSpeed * dt;
                float pitch = attached ? tuning.cameraPitch.y : tuning.cameraPitch.x;
                bool eased = tuning.cameraReturnTime > 0f;
                Pitch = eased
                    ? Mathf.SmoothDamp(Pitch, pitch, ref pitchVelocity, tuning.cameraReturnTime, tuning.cameraReturnSpeed, dt)
                    : Mathf.MoveTowards(Pitch, Mathf.Lerp(Pitch, pitch, blend), step);
                forward.y = 0f;
                if (attached && forward.sqrMagnitude > 1e-4f)
                {
                    float facing = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
                    if (eased)
                        Yaw = Mathf.SmoothDampAngle(Yaw, facing, ref yawVelocity, tuning.cameraReturnTime,
                            tuning.cameraReturnSpeed, dt);
                    else
                        Yaw += Mathf.Clamp(Mathf.DeltaAngle(Yaw, facing) * blend, -step, step);
                }
                else yawVelocity = 0f;
            }
            else yawVelocity = pitchVelocity = 0f; // la mirada manual manda al instante
            Pitch = Mathf.Clamp(Pitch, tuning.pitchRange.x, tuning.pitchRange.y);
            Yaw = Mathf.DeltaAngle(0f, Yaw);

            // Anticipar en el plano de la imagen. Un avance hacia el objetivo o la cámara
            // solo cambia la composición vertical, nunca la profundidad de la órbita.
            Vector3 view = Quaternion.Euler(Pitch, Yaw, 0f) * Vector3.forward;
            Lead = Vector3.ProjectOnPlane(movementLead, view);
        }
    }
}
