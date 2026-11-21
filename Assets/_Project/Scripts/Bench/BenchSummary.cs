using System;
using System.Collections.Generic;

namespace ANDES.Bench
{
    /// <summary>Lo que una instancia vio de un compañero (o de sí misma) durante la ventana de medición.</summary>
    [Serializable]
    public class PairSummary
    {
        /// <summary>Id de cliente NGO del escalador observado (0 = anfitrión).</summary>
        public int target;

        /// <summary>Copia de un compañero (true) o el escalador propio.</summary>
        public bool remote;

        /// <summary>Segundos observados con su base resuelta.</summary>
        public float seconds;

        /// <summary>Frames medidos y frames excluidos (cambio de base, teletransporte, sin base).</summary>
        public int frames, excludedFrames;

        public int jerksNetwork, jerksOwner, jerksOther, jerksOwn;

        /// <summary>Observador: veces que el compañero agarrado se quedó sin base más de
        /// <see cref="BenchCriteria.UnresolvedBaseSeconds"/>.</summary>
        public int gripLossesObserved;

        /// <summary>Peor frame que se puede achacar a la red: desplazamiento dividido por el umbral de tirón (más de 1 =
        /// tirón), sin los frames de causa Dueño u Otra.</summary>
        public float worstRatio;

        public float Minutes => seconds / 60f;
        public float NetworkJerksPerMinute => seconds > 0f ? jerksNetwork / Minutes : 0f;
    }

    /// <summary>
    /// Resumen de una instancia del banco al terminar la ventana de medición (S2-2, issue #55). Se escribe como
    /// <c>summary-host.json</c> o <c>summary-client&lt;id&gt;.json</c> en la carpeta de la corrida.
    /// </summary>
    [Serializable]
    public class InstanceSummary
    {
        public string run = "";
        public string role = "";
        public int clientId;
        public int latencyMs;

        /// <summary>Alguna base móvil se movía al empezar la ventana (false: corrida de control).</summary>
        public bool platformMoving = true;

        /// <summary>Segundos de la ventana de medición.</summary>
        public float windowSeconds;

        public int frames;
        public float fpsMean, fpsLow1;
        public float rttMeanMs, rttP95Ms;

        /// <summary>
        /// Frames de la ventana en que alguna pieza de alguna base móvil saltó en esta máquina: se movió más del doble de
        /// su tope (<see cref="SurfaceMeter.IsJump"/>). Si saltan varias piezas a la vez, cuenta uno.
        /// </summary>
        public int surfaceJumps;

        /// <summary>
        /// Frames de la ventana en que la hora del servidor saltó en esta máquina (<see cref="SurfaceMeter.IsClockJump"/>).
        /// En el anfitrión siempre es 0: su hora no se corrige.
        /// </summary>
        public int clockJumps;

        /// <summary>El mayor de esos saltos: cuánto se separó la hora del reloj de esta máquina en un frame, en ms.</summary>
        public float clockJumpMaxMs;

        /// <summary>Agarres perdidos sin pedirlo por el escalador propio, y cuántos con la superficie recién saltada.</summary>
        public int ownGripLosses, ownGripLossesNetwork;

        public List<PairSummary> pairs = new();

        /// <summary>Cada pieza de cada base móvil (una pared, un hueso del coloso): su tope, su pico y sus saltos.</summary>
        public List<SurfacePartSummary> parts = new();

        public string FileName => role == "host" ? "summary-host.json" : $"summary-client{clientId}.json";
    }

    /// <summary>Lo que una instancia vio de una pieza de una base móvil durante la ventana (S3 · C1, issue #64).</summary>
    [Serializable]
    public class SurfacePartSummary
    {
        /// <summary>Base y pieza, por ejemplo <c>Colossus/LegFrontLeftLower</c>.</summary>
        public string part = "";

        /// <summary>Lo más rápido que los topes de la base dejan ir a su esquina más rápida, en m/s.</summary>
        public float cap;

        /// <summary>La mayor velocidad de su esquina más rápida en un frame, sin contar los frames de salto, en m/s.</summary>
        public float peakSpeed;

        /// <summary>Frames en que se movió más del doble de su tope.</summary>
        public int jumps;
    }

    /// <summary>Medias y percentiles sin depender de Unity.</summary>
    public static class BenchStats
    {
        /// <summary>Percentil <paramref name="p"/> (0 a 1) por el método del rango más cercano. Ordena la lista.</summary>
        public static float Percentile(List<float> values, float p)
        {
            if (values == null || values.Count == 0) return 0f;
            values.Sort();
            int index = (int)Math.Ceiling(Math.Clamp(p, 0f, 1f) * values.Count) - 1;
            return values[Math.Clamp(index, 0, values.Count - 1)];
        }

        public static float Mean(List<float> values)
        {
            if (values == null || values.Count == 0) return 0f;
            double sum = 0;
            foreach (float v in values) sum += v;
            return (float)(sum / values.Count);
        }
    }
}
