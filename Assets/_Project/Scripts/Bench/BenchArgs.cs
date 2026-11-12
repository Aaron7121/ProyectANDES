using System;
using System.Globalization;
using System.IO;
using UnityEngine;

namespace ANDES.Bench
{
    /// <summary>Patrón de movimiento de un bot del banco (S2-2, issue #55).</summary>
    public enum BotPattern
    {
        /// <summary>Sin bot: el jugador se mueve con el mando o el teclado.</summary>
        None,

        /// <summary>Se agarra, sube a 1,5 m y se queda colgado.</summary>
        Hang,

        /// <summary>Se agarra y recorre un rectángulo por la pared.</summary>
        Climb,

        /// <summary>Se agarra, salta hacia arriba por la pared y vuelve a bajar trepando.</summary>
        Jump,

        /// <summary>Camina de un lado a otro sobre la losa de la plataforma.</summary>
        Walk,

        /// <summary>Uno de cada según el jugador: anfitrión colgado, luego trepar, saltar y caminar.</summary>
        Mix,
    }

    /// <summary>
    /// Configuración de una instancia del banco, leída de la línea de comandos de una build de desarrollo (o del archivo
    /// que deja el script para el Editor como anfitrión). Ejemplo:
    /// <c>ANDES-Bench.exe -andes-bench -andes-role client -andes-latency 150 -andes-bot climb -andes-out D:\runs\x</c>.
    /// </summary>
    [Serializable]
    public class BenchArgs
    {
        public const string Flag = "-andes-bench";

        /// <summary>Hay que medir: la instancia la controla el banco.</summary>
        public bool enabled;

        /// <summary>Anfitrión (true) o cliente.</summary>
        public bool host = true;

        public string address = "127.0.0.1";
        public int port = 7787;

        /// <summary>RTT añadido, en ms: el simulador del cliente retrasa la mitad en cada sentido.</summary>
        public int latencyMs = 100;

        public BotPattern bot = BotPattern.Mix;

        /// <summary>Segundos de medición, después del calentamiento.</summary>
        public float duration = 120f;

        /// <summary>Segundos desde que están todos hasta que empieza la medición (los bots se agarran).</summary>
        public float warmup = 10f;

        /// <summary>Jugadores esperados, anfitrión incluido.</summary>
        public int players = 4;

        /// <summary>Carpeta de la corrida: CSV, resúmenes e informe.</summary>
        public string outDir = "";

        /// <summary>Nombre de la corrida.</summary>
        public string run = "";

        /// <summary>Frames por segundo objetivo, sin sincronía vertical (0 = sin límite).</summary>
        public int fps = 60;

        /// <summary>Corrida de control: la superficie no se mueve.</summary>
        public bool still;

        public static BenchArgs FromCommandLine() => Parse(Environment.GetCommandLineArgs());

        public static BenchArgs Parse(string[] args)
        {
            var result = new BenchArgs();
            if (args == null) return result;
            for (int i = 0; i < args.Length; i++)
            {
                string key = args[i].ToLowerInvariant();
                string value = i + 1 < args.Length ? args[i + 1] : "";
                switch (key)
                {
                    case Flag: result.enabled = true; break;
                    case "-andes-still": result.still = true; break;
                    case "-andes-role": result.host = value.ToLowerInvariant() != "client"; i++; break;
                    case "-andes-address": result.address = value; i++; break;
                    case "-andes-port": result.port = ParseInt(value, result.port); i++; break;
                    case "-andes-latency": result.latencyMs = Mathf.Max(0, ParseInt(value, result.latencyMs)); i++; break;
                    case "-andes-bot": result.bot = ParseBot(value); i++; break;
                    case "-andes-duration": result.duration = Mathf.Max(1f, ParseFloat(value, result.duration)); i++; break;
                    case "-andes-warmup": result.warmup = Mathf.Max(0f, ParseFloat(value, result.warmup)); i++; break;
                    case "-andes-players": result.players = Mathf.Clamp(ParseInt(value, result.players), 1, 4); i++; break;
                    case "-andes-out": result.outDir = value; i++; break;
                    case "-andes-run": result.run = value; i++; break;
                    case "-andes-fps": result.fps = Mathf.Max(0, ParseInt(value, result.fps)); i++; break;
                }
            }
            return result;
        }

        public static BotPattern ParseBot(string value) =>
            Enum.TryParse(value, ignoreCase: true, out BotPattern pattern) ? pattern : BotPattern.Mix;

        /// <summary>
        /// Para el Editor como anfitrión: el script deja en la raíz del proyecto un archivo con un argumento por línea, y
        /// el Editor lo lee (y lo borra) al pulsar Play. Las instancias de Multiplayer Play Mode tienen otra raíz y no lo
        /// ven.
        /// </summary>
        public static string EditorHostFile =>
            Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "BenchRuns", "editor-host.args");

        static int ParseInt(string s, int fallback) =>
            int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;

        static float ParseFloat(string s, float fallback) =>
            float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;
    }
}
