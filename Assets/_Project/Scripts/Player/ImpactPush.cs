using UnityEngine;

namespace ANDES.Player
{
    /// <summary>Empuje horizontal independiente de la entrada y de la gravedad. El golpe más fuerte prevalece.</summary>
    public struct ImpactPush
    {
        Vector3 velocity;
        float remaining;

        public Vector3 Velocity => velocity;

        public void Start(Vector3 speed, float seconds)
        {
            speed.y = 0f;
            if (seconds <= 0f || speed.sqrMagnitude <= velocity.sqrMagnitude) return;
            velocity = speed;
            remaining = seconds;
        }

        // Integración exacta de una rampa de velocidad a cero, incluso cuando el golpe termina a mitad de frame.
        public Vector3 Advance(float dt)
        {
            if (remaining <= 0f || dt <= 0f) return Vector3.zero;
            float step = Mathf.Min(remaining, dt);
            Vector3 previous = velocity;
            velocity *= 1f - step / remaining;
            remaining -= step;
            return (previous + velocity) * (0.5f * step);
        }
    }
}
