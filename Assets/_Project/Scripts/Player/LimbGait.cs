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

        /// <summary>Parte del ciclo que cada pie sale más tarde que la mano contraria. 0: a la vez.</summary>
        public float FootDelay;

        /// <summary>Parte del ciclo en que todo se queda quieto entre brazadas (<see cref="LimbGait.Rhythm"/>).</summary>
        public float Rest;
    }

    /// <summary>
    /// Ritmo de manos y pies al trepar: funciones puras para probarlas en EditMode. La fase (0 a 1) avanza con la
    /// distancia recorrida, no con el tiempo, así que cada máquina la calcula de lo que ya ve sin replicar nada. En la
    /// fase 0 sale la mano derecha y, tras <see cref="LimbGaitSettings.FootDelay"/>, el pie izquierdo; en la 0,5, los otros.
    /// </summary>
    public static class LimbGait
    {
        /// <summary>Fase en la que sale la extremidad (índices de <see cref="ClimberLimbRig"/>).</summary>
        public static float LiftPhase(int limb, float footDelay = 0f) =>
            (limb is ClimberLimbRig.RightHand or ClimberLimbRig.LeftFoot ? 0f : 0.5f) +
            (ClimberLimbRig.IsHand(limb) ? 0f : footDelay);

        // De todo el descanso, cuánto va tras la primera brazada; el resto es el respiro tras la segunda.
        const float ShortRest = 0.3f;

        // Justo antes de la brazada siguiente: mientras descansa, nadie sale todavía.
        const float Before = 1e-4f;

        /// <summary>
        /// El ritmo al trepar: dos brazadas y un respiro. Convierte la fase de la distancia en la fase que se ve, que corre
        /// en las brazadas y se detiene entre ellas. <paramref name="lag"/>: ciclos que el cuerpo visible va por delante (+)
        /// o por detrás (−) de la raíz; su media es cero, así que ni la velocidad ni el aliento cambian. Con
        /// <paramref name="rest"/> 0 devuelve la misma fase.
        /// </summary>
        public static float Rhythm(float phase, float rest, out float lag)
        {
            rest = Mathf.Clamp(rest, 0f, 0.8f);
            lag = 0f;
            if (rest <= 0f) return phase;
            float move = 0.5f * (1f - rest), pause = ShortRest * rest, breath = rest - pause;
            float seen = phase < move ? 0.5f * phase / move
                : phase < move + pause ? 0.5f - Before
                : phase < 1f - breath ? 0.5f + 0.5f * (phase - move - pause) / move
                : 1f - Before;
            lag = seen - phase - (move + 0.5f * pause + breath - 0.5f);
            return seen;
        }

        /// <summary>Fase de la distancia en la que está a punto de salir la siguiente mano: por ahí arranca al moverse.</summary>
        public static float BeforeNextHand(float phase, float rest)
        {
            rest = Mathf.Clamp(rest, 0f, 0.8f);
            float second = 0.5f * (1f - rest) + ShortRest * rest;
            return (phase < second ? second : 1f) - Before;
        }

        /// <summary>Cuánto más rápido que la raíz van las extremidades mientras se mueven, por lo que luego descansan.</summary>
        public static float RhythmRate(float rest) => 1f / (1f - Mathf.Clamp(rest, 0f, 0.8f));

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

        /// <summary>Fase, dentro de cada medio ciclo, en que el tirón va más rápido si no hay pausas.</summary>
        public const float SurgePeak = 0.47f;

        /// <summary>
        /// El tirón al trepar: metros que el cuerpo visible va por delante (+) o por detrás (−) de su avance constante. Va
        /// lento mientras una mano busca y rápido cuando ya agarró; dos veces por ciclo, con media cero, así que no cambia
        /// ni la velocidad ni el aliento. <paramref name="strength"/>: 0 sin tirón, 1 casi se para entre brazadas.
        /// <paramref name="peak"/>: fase en que tira más fuerte.
        /// </summary>
        public static float Surge(float phase, float strideLength, float strength, float peak = SurgePeak)
        {
            float a = 4f * Mathf.PI * (phase - peak);
            return Mathf.Clamp01(strength) * strideLength / (4f * Mathf.PI) * (Mathf.Sin(a) + 0.175f * Mathf.Sin(2f * a));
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
