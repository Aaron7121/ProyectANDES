using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Escalar por debajo de una cara (Joel, 25 dic 2026): cuánto es techo, cuánto puede caer el cuerpo sin meter la cabeza y
    /// el giro al agarrarse y soltarse. Funciones puras, para probarlas en EditMode.
    /// </summary>
    public static class RoofPose
    {
        /// <summary>
        /// 0 en una pared, 1 bajo un techo. <paramref name="towardSurface"/> es la vertical de la dirección hacia la cara: 0 en
        /// una pared, 1 en un techo plano. Los grados cuentan desde la pared vertical.
        /// </summary>
        public static float Weight(float towardSurface, float fromDegrees, float toDegrees)
        {
            float angle = Mathf.Asin(Mathf.Clamp(towardSurface, -1f, 1f)) * Mathf.Rad2Deg;
            float t = Mathf.Clamp01((angle - fromDegrees) / Mathf.Max(0.01f, toDegrees - fromDegrees));
            return t * t * (3f - 2f * t);
        }

        /// <summary>
        /// Radianes que el cuerpo puede caer alrededor de las manos antes de que la cabeza toque la cara. La cabeza sube al bajar
        /// los pies. <paramref name="ahead"/> y <paramref name="below"/>: metros de las manos al centro de la cabeza, a lo largo
        /// de la cara y separándose de ella. <paramref name="surface"/>: metros de las manos a la cara.
        /// </summary>
        public static float MaxPitch(float ahead, float below, float surface, float radius)
        {
            float reach = Mathf.Sqrt(ahead * ahead + below * below);
            if (reach < 1e-4f) return 0f;
            float least = Mathf.Acos(Mathf.Clamp((radius - surface) / reach, -1f, 1f));
            return Mathf.Max(0f, least - Mathf.Atan2(ahead, below));
        }

        /// <summary>
        /// Parte de un giro, de 0 (ninguno) a 1 (entero), sin elegir el camino corto: con media vuelta, el signo del cuaternión
        /// dice por qué lado se va.
        /// </summary>
        public static Quaternion Partial(Quaternion turn, float part)
        {
            var axis = new Vector3(turn.x, turn.y, turn.z);
            float sine = axis.magnitude;
            if (sine < 1e-6f) return Quaternion.identity;
            float half = Mathf.Atan2(sine, turn.w) * part;
            axis *= Mathf.Sin(half) / sine;
            return new Quaternion(axis.x, axis.y, axis.z, Mathf.Cos(half));
        }

        /// <summary>
        /// El camino corto. Si es casi media vuelta los dos valen: el que inclina la cabeza hacia <paramref name="side"/>
        /// (positivo, la derecha).
        /// </summary>
        public static Quaternion Choose(Quaternion turn, float side)
        {
            var other = new Quaternion(-turn.x, -turn.y, -turn.z, -turn.w);
            if (Mathf.Abs(turn.w) > 0.2f) return turn.w > 0f ? turn : other;
            Quaternion half = Partial(turn, 0.5f);
            float lean = 2f * (half.x * half.y - half.w * half.z); // la x de «arriba» a mitad del giro
            return lean * side >= 0f ? turn : other;
        }

        /// <summary>
        /// Lleva <paramref name="value"/> a cero sin rebotar, en unos <paramref name="seconds"/> (queda el 5 %). Sale con la
        /// velocidad que traía y da lo mismo a cualquier framerate.
        /// </summary>
        public static float Settle(float value, ref float speed, float seconds, float dt)
        {
            float w = SettleRate / Mathf.Max(0.01f, seconds), keep = Mathf.Exp(-w * dt), push = speed + w * value;
            speed = (speed - w * push * dt) * keep;
            return (value + push * dt) * keep;
        }

        /// <inheritdoc cref="Settle(float, ref float, float, float)"/>
        public static Vector3 Settle(Vector3 value, ref Vector3 speed, float seconds, float dt)
        {
            float w = SettleRate / Mathf.Max(0.01f, seconds), keep = Mathf.Exp(-w * dt);
            Vector3 push = speed + w * value;
            speed = (speed - w * dt * push) * keep;
            return (value + push * dt) * keep;
        }

        const float SettleRate = 4.744f; // (1 + x)·e^-x = 0,05
    }
}
