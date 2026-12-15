using UnityEngine;

namespace ANDES.Player
{
    /// <summary>Encuadre local del escalador. La velocidad del motor excluye el arrastre de la base.</summary>
    public struct CameraFraming
    {
        public Vector3 Lead { get; private set; }
        public float Yaw { get; private set; }
        public float Pitch { get; private set; }
        float manualTime;

        public CameraFraming(float yaw, float pitch)
        {
            Yaw = yaw;
            Pitch = pitch;
            Lead = Vector3.zero;
            manualTime = 0f;
        }

        public void Advance(MovementTuning tuning, ClimberState state, Vector3 velocity, Vector3 forward,
            Vector2 lookDegrees, float dt)
        {
            if (dt <= 0f) return;
            if (lookDegrees != Vector2.zero)
            {
                Yaw += lookDegrees.x;
                Pitch += lookDegrees.y;
                manualTime = tuning.cameraLookHold;
            }
            else
                manualTime = Mathf.Max(0f, manualTime - dt);

            bool auto = tuning.automaticFraming && manualTime <= 0f && lookDegrees == Vector2.zero;
            float blend = tuning.cameraHalfLife > 0f ? 1f - Mathf.Pow(0.5f, dt / tuning.cameraHalfLife) : 1f;
            Vector3 lead = Vector3.zero;
            if (auto && state == ClimberState.Walk && tuning.sprintSpeed > 0f)
            {
                velocity.y = 0f;
                lead = Vector3.ClampMagnitude(velocity / tuning.sprintSpeed, 1f) * tuning.cameraLead;
            }
            Lead = Vector3.Lerp(Lead, lead, blend);

            // En suelo el motor interpreta WASD respecto a la vista. Girar hacia la velocidad aquí
            // convertiría un desplazamiento lateral sostenido en una trayectoria circular.
            bool attached = ClimberTransitions.IsAttached(state);
            if (auto && (attached || state == ClimberState.Walk))
            {
                float step = tuning.cameraReturnSpeed * dt;
                float pitch = attached ? tuning.cameraPitch.y : tuning.cameraPitch.x;
                Pitch = Mathf.MoveTowards(Pitch, Mathf.Lerp(Pitch, pitch, blend), step);
                forward.y = 0f;
                if (attached && forward.sqrMagnitude > 1e-4f)
                {
                    float facing = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
                    Yaw += Mathf.Clamp(Mathf.DeltaAngle(Yaw, facing) * blend, -step, step);
                }
            }
            Pitch = Mathf.Clamp(Pitch, tuning.pitchRange.x, tuning.pitchRange.y);
            Yaw = Mathf.DeltaAngle(0f, Yaw);
        }
    }
}
