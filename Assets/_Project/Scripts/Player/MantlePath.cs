using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Por dónde va el cuerpo al coronar (<see cref="ClimberState.Mantle"/>), sin Unity más allá de los vectores. En un borde
    /// primero sube y luego pasa por encima, para no atravesar la esquina; levantándose de un lomo, el cuerpo se endereza
    /// mientras los pies van bajo el pecho. Los tiempos son los de los clips <c>Mantle</c> y <c>StandUp</c>: si cambian allí,
    /// cambian aquí.
    /// </summary>
    public static class MantlePath
    {
        /// <summary>Parte del clip que dura el estado. El resto es terminar de erguirse, ya de pie y con el control devuelto.</summary>
        public const float StateEnd = 27f / 39f;

        /// <summary>Metros que sube el cuerpo en el clip <c>Mantle</c>.</summary>
        public const float ClipRise = 1.3f;

        const float RiseStart = 0.14f, RiseEnd = 0.68f, AdvanceStart = 0.48f;
        const float StandTurnStart = 0.12f, StandTurnEnd = 0.92f;
        const float MaxSlope = 2f; // más, y avanzaría casi todo al final

        /// <summary>
        /// En qué fracción del movimiento se empieza a coronar un borde a <paramref name="height"/> metros de los pies: donde al
        /// clip le queda justo eso por subir. Un borde bajo se pasa más deprisa y sin colgarse primero.
        /// </summary>
        public static float StartFor(float height)
        {
            if (height >= ClipRise) return 0f;
            float risen = 1f - Mathf.Max(0f, height) / ClipRise;
            // Inversa de Smooth.
            float t = 0.5f - Mathf.Sin(Mathf.Asin(1f - 2f * risen) / 3f);
            return Mathf.Lerp(RiseStart, RiseEnd, t);
        }

        /// <summary>
        /// Dónde va la raíz en la fracción <paramref name="u"/> (0 a 1) del estado, y en <paramref name="turn"/> cuánto ha girado ya
        /// de la pose inicial a la de pie (0 a 1). <paramref name="lying"/>: empieza tumbado.
        /// <paramref name="exitSpeed"/>: m/s con que termina de avanzar en un borde.
        /// <paramref name="seconds"/>: lo que dura el movimiento entero. <paramref name="start"/>: dónde empezó
        /// (<see cref="StartFor"/>).
        /// </summary>
        public static Vector3 Evaluate(Vector3 from, Vector3 to, float u, bool lying, float exitSpeed, float seconds,
                                       out float turn, float start = 0f)
        {
            u = Mathf.Clamp01(u);
            if (lying)
            {
                turn = Smooth(Mathf.InverseLerp(StandTurnStart, StandTurnEnd, u));
                return Vector3.Lerp(from, to, turn);
            }
            Vector3 travel = to - from, up = Vector3.up * travel.y, along = travel - up;
            float risen = Rise(start);
            turn = Mathf.Clamp01((Rise(u) - risen) / Mathf.Max(1e-4f, 1f - risen));
            float advanceStart = Mathf.Max(AdvanceStart, start), window = 1f - advanceStart;
            // Llega con velocidad, para salir andando sin pararse.
            float slope = Mathf.Min(MaxSlope, exitSpeed * seconds * window / Mathf.Max(0.05f, along.magnitude));
            float t = Mathf.InverseLerp(advanceStart, 1f, u);
            float advance = t * t * (3f - slope + (slope - 2f) * t);
            return from + up * turn + along * advance;
        }

        /// <summary>
        /// Lo que queda de una distancia tras <paramref name="elapsed"/> segundos: sale a la velocidad que llevaba y frena
        /// hasta parar en <paramref name="seconds"/>.
        /// </summary>
        public static float Remaining(float elapsed, float seconds)
        {
            float left = 1f - Mathf.Clamp01(elapsed / Mathf.Max(1e-4f, seconds));
            return left * left;
        }

        /// <summary>
        /// Metros que el cuerpo sigue subiendo o bajando con la velocidad vertical que traía, hasta que las manos lo sujetan
        /// y vuelve a su sitio.
        /// </summary>
        public static float Give(float speed, float elapsed, float seconds) =>
            speed * Mathf.Max(0f, elapsed) * Remaining(elapsed, seconds);

        static float Rise(float u) => Smooth(Mathf.InverseLerp(RiseStart, RiseEnd, u));

        static float Smooth(float t) => t * t * (3f - 2f * t);
    }
}
