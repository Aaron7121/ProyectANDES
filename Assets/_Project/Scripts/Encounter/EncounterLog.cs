using System;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace ANDES.Encounter
{
    /// <summary>Lo que se apunta de un encuentro al salir de Caos (B2, issue #83).</summary>
    public struct EncounterRecord
    {
        /// <summary>Escaladores conectados, el máximo durante Caos.</summary>
        public int Climbers;

        public int Points;
        public bool Won;

        /// <summary>Segundos desde que empezó Caos hasta la victoria, o hasta salir de Caos sin ella.</summary>
        public double Seconds;

        public int Activations;
        public int Engages;
        public int FailedWindows;

        /// <summary>Segundos que llevaba enganchado un punto al ganar; negativo si no hubo enganche en la victoria.</summary>
        public double EngageHeldSeconds;
    }

    /// <summary>
    /// Una fila por encuentro en <c>BenchRuns/encuentros.csv</c>, en la raíz del proyecto (ignorada por git, como las
    /// corridas del banco): cuántos escaladores y puntos hubo, si se ganó y en cuánto, las activaciones, los enganches,
    /// las ventanas fallidas y cuánto del enganche se usó. Son los datos que pide el GDD 4.4 para decidir con playtests
    /// cuántos puntos tiene cada coloso y cuánto duran la ventana y el enganche. Solo escribe el anfitrión.
    /// </summary>
    public static class EncounterLog
    {
        public const string FileName = "encuentros.csv";

        public const string Header = "fecha,escaladores,puntos,victoria,segundos,activaciones,enganchadas," +
                                     "ventanas_fallidas,enganche_usado_s";

        /// <summary>La fila del CSV, con punto decimal sea cual sea el idioma del sistema.</summary>
        public static string Row(in EncounterRecord r, DateTime when)
        {
            CultureInfo c = CultureInfo.InvariantCulture;
            string held = r.EngageHeldSeconds >= 0.0 ? r.EngageHeldSeconds.ToString("0.00", c) : "";
            return string.Join(",", when.ToString("yyyy-MM-dd HH:mm:ss", c), r.Climbers.ToString(c),
                r.Points.ToString(c), r.Won ? "si" : "no", r.Seconds.ToString("0.00", c), r.Activations.ToString(c),
                r.Engages.ToString(c), r.FailedWindows.ToString(c), held);
        }

        /// <summary>Añade la fila (y la cabecera si el archivo es nuevo). Devuelve la ruta, o null si no pudo escribir.</summary>
        public static string Append(in EncounterRecord record)
        {
            try
            {
                string dir = RunsRoot();
                Directory.CreateDirectory(dir);
                string path = Path.Combine(dir, FileName);
                bool fresh = !File.Exists(path);
                var text = new StringBuilder();
                if (fresh) text.AppendLine(Header);
                text.AppendLine(Row(record, DateTime.Now));
                File.AppendAllText(path, text.ToString(), new UTF8Encoding(false));
                return path;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Debug.LogWarning($"[{nameof(EncounterLog)}] No se pudo escribir {FileName}: {e.Message}");
                return null;
            }
        }

        // Como BenchSession: la raíz del proyecto (o junto a la build); un jugador virtual de Multiplayer Play Mode vive en
        // Library/VP y escribe en la del proyecto principal.
        static string RunsRoot()
        {
            string root = Path.GetDirectoryName(Application.dataPath) ?? ".";
            string normalized = root.Replace('\\', '/');
            int clone = normalized.IndexOf("/Library/VP/", StringComparison.OrdinalIgnoreCase);
            if (clone >= 0) root = normalized.Substring(0, clone);
            return Path.Combine(root, "BenchRuns");
        }
    }
}
