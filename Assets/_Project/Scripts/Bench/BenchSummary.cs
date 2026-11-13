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
        public bool platformMoving = true;

        /// <summary>Segundos de la ventana de medición.</summary>
        public float windowSeconds;

        public int frames;
        public float fpsMean, fpsLow1;
        public float rttMeanMs, rttP95Ms;

        /// <summary>Saltos de la superficie en esta máquina (<c>MovingBody.JumpCount</c>) dentro de la ventana.</summary>
        public int surfaceJumps;

        /// <summary>Agarres perdidos sin pedirlo por el escalador propio, y cuántos con la superficie recién saltada.</summary>
        public int ownGripLosses, ownGripLossesNetwork;

        public List<PairSummary> pairs = new();

        public string FileName => role == "host" ? "summary-host.json" : $"summary-client{clientId}.json";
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
