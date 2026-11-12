using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace ANDES.Bench.Editor
{
    /// <summary>
    /// Menús del banco de medición (S2-2, issue #55): la build de desarrollo que lanza <c>Tools/bench.ps1</c> y la carpeta
    /// de las corridas. La build tiene que ser de desarrollo: solo así el transporte incluye el Network Simulator
    /// (<c>UnityTransport</c> lo compila con <c>DEBUG</c>).
    /// </summary>
    static class BenchMenu
    {
        public const string ScenePath = "Assets/_Project/Sandbox/Scenes/Sandbox_Moving.unity";
        public const string BuildPath = "Builds/Bench/ANDES-Bench.exe";

        [MenuItem("ANDES/Banco de red/Build del banco (desarrollo)")]
        static void Build()
        {
            if (!File.Exists(ScenePath))
            {
                EditorUtility.DisplayDialog("Banco de medición", $"No existe {ScenePath}.", "Vale");
                return;
            }

            var options = new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = BuildPath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.Development,
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary summary = report.summary;
            if (summary.result == BuildResult.Succeeded)
                Debug.Log($"[Banco] Build de desarrollo lista en {BuildPath} ({summary.totalTime.TotalSeconds:0} s). " +
                          "Lánzala con Tools/bench.ps1.");
            else
                Debug.LogError($"[Banco] La build falló: {summary.result}, {summary.totalErrors} errores.");
        }

        [MenuItem("ANDES/Banco de red/Abrir carpeta de corridas")]
        static void OpenRuns()
        {
            string runs = Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "BenchRuns");
            Directory.CreateDirectory(runs);
            EditorUtility.RevealInFinder(runs);
        }
    }
}
