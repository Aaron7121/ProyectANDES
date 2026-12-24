using UnityEngine;

namespace ANDES.Player
{
    /// <summary>Los números del paso al trepar, para <see cref="LimbGait"/>.</summary>
    public struct LimbGaitSettings
    {
        /// <summary>Metros que avanza el cuerpo en un ciclo (las cuatro extremidades se mueven una vez).</summary>
        public float StrideLength;

        /// <summary>Parte del ciclo que una extremidad pasa en el aire. Menos de 0,5: nunca se sueltan las dos manos.</summary>
        public float SwingFraction;

        public float MinSwingSeconds, MaxSwingSeconds;
    }

    /// <summary>
    /// Ritmo de manos y pies al trepar: funciones puras para probarlas en EditMode. La fase (0 a 1) avanza con la
    /// distancia recorrida, no con el tiempo, así que cada máquina la calcula de lo que ya ve sin replicar nada. En la
    /// fase 0 salen la mano derecha y el pie izquierdo; en la 0,5, la mano izquierda y el pie derecho.
    /// </summary>
    public static class LimbGait
    {
        /// <summary>Fase en la que sale la extremidad (índices de <see cref="ClimberLimbRig"/>).</summary>
        public static float LiftPhase(int limb) =>
            limb is ClimberLimbRig.RightHand or ClimberLimbRig.LeftFoot ? 0f : 0.5f;

        public static float Advance(float phase, float distance, float strideLength)
        {
            float next = phase + Mathf.Max(0f, distance) / Mathf.Max(0.01f, strideLength);
            return next - Mathf.Floor(next);
        }

        /// <summary>Si al pasar de una fase a otra (siempre hacia delante) se cruzó <paramref name="at"/>.</summary>
        public static bool Crossed(float previous, float next, float at)
        {
            if (previous == next) return false;
            return next > previous ? at > previous && at <= next : at > previous || at <= next;
        }

        /// <summary>
        /// Metros por delante de su posición cómoda en que se apoya: la mitad de lo que el cuerpo avanzará con ella
        /// clavada, así que queda igual de adelantada al clavarse que atrasada al soltarse.
        /// </summary>
        public static float Lead(in LimbGaitSettings s) => 0.5f * s.StrideLength * (1f - s.SwingFraction);

        /// <summary>Segundos en el aire a <paramref name="speed"/> m/s.</summary>
        public static float SwingSeconds(float speed, in LimbGaitSettings s) =>
            Mathf.Clamp(s.StrideLength * s.SwingFraction / Mathf.Max(0.01f, speed), s.MinSwingSeconds, s.MaxSwingSeconds);

        /// <summary>
        /// Recorrido de un apoyo al siguiente: sale y llega con velocidad cero y se separa <paramref name="height"/> de
        /// la pared a mitad de camino.
        /// </summary>
        public static Vector3 Arc(Vector3 from, Vector3 to, Vector3 normal, float height, float t)
        {
            t = Mathf.Clamp01(t);
            float eased = t * t * (3f - 2f * t);
            return from + (to - from) * eased + normal * (height * 4f * eased * (1f - eased));
        }

        /// <summary>
        /// Muelle con amortiguamiento crítico hacia cero, exacto a cualquier fps: el hundimiento de la cadera al
        /// aterrizar. Un golpe de velocidad <c>v</c> baja como mucho <c>v / (e · frequency)</c>.
        /// </summary>
        public static void Settle(ref float offset, ref float velocity, float frequency, float dt)
        {
            float keep = Mathf.Exp(-frequency * dt);
            float slope = velocity + frequency * offset;
            offset = (offset + slope * dt) * keep;
            velocity = slope * keep - frequency * offset;
        }
    }
}
