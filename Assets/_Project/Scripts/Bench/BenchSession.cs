using System;
using System.IO;
using ANDES.Colossus;
using Unity.Multiplayer.Tools.NetworkSimulator.Runtime;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ANDES.Bench
{
    /// <summary>
    /// Medición en las pruebas a mano (S2-2, issue #55). Sin bots ni corridas automáticas: decidido por Joel el
    /// 12 nov 2026, porque 4 jugadores en un solo PC agotan la memoria. Aparece sola al dar Play en una escena con una
    /// base móvil (<see cref="IMovingBase"/>: la superficie del S2 o el coloso), en el Editor, en cada instancia de
    /// Multiplayer Play Mode y en las builds. Cuando hay conexión y al menos un compañero, espera unos segundos y empieza a medir con
    /// <see cref="BenchProbe"/>; al parar Play, desconectarse o cerrar, escribe en
    /// <c>BenchRuns/&lt;fecha&gt;-&lt;instancia&gt;/</c> el CSV, el resumen y el <c>report.md</c> de lo que vio esta
    /// instancia. Cada 15 s guarda lo medido hasta entonces.
    /// </summary>
    public class BenchSession : MonoBehaviour
    {
        const float WarmupSeconds = 5f;  // tras ver a un compañero: que termine de aparecer y colocarse
        const float SaveInterval = 15f;

        NetworkManager nm;
        BenchProbe probe;
        float measureAt = -1f;
        float nextSave;
        float started;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            if (!HasMovingBase()) return; // solo donde hay algo que se mueve
            var go = new GameObject("BenchSession");
            DontDestroyOnLoad(go);
            go.AddComponent<BenchSession>();
        }

        static bool HasMovingBase()
        {
            foreach (MonoBehaviour b in FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
                if (b is IMovingBase) return true;
            return false;
        }

        void Awake() => probe = gameObject.AddComponent<BenchProbe>();

        void Update()
        {
            if (nm == null) nm = NetworkManager.Singleton;
            if (nm == null) return;
            float now = Time.unscaledTime;
            bool online = nm.IsListening && (nm.IsServer || nm.IsConnectedClient) && !nm.ShutdownInProgress;

            if (Keyboard.current != null && Keyboard.current.f8Key.wasPressedThisFrame)
                probe.ShowOverlay = !probe.ShowOverlay;

            if (probe.Measuring)
            {
                if (!online)
                {
                    Finish();
                    return;
                }
                probe.Status = $"Midiendo desde hace {now - started:0} s · el informe se escribe al parar Play";
                if (now >= nextSave)
                {
                    nextSave = now + SaveInterval;
                    probe.Save();
                }
                return;
            }

            if (!online || probe.ClimberCount < 2)
            {
                measureAt = -1f;
                probe.Status = online ? "Esperando a un compañero para medir" : "Sin conexión: no se mide";
                return;
            }
            if (measureAt < 0f) measureAt = now + WarmupSeconds;
            probe.Status = $"Empieza a medir en {Mathf.Max(0f, measureAt - now):0} s";
            if (now >= measureAt) Begin(now);
        }

        void Begin(float now)
        {
            string role = nm.IsServer ? "host" : $"client{nm.LocalClientId}";
            string run = $"{DateTime.Now:yyyyMMdd-HHmmss}-{role}";
            probe.Configure(run, AddedLatencyMs(), Path.Combine(RunsRoot(), run));
            probe.BeginWindow();
            started = now;
            nextSave = now + SaveInterval;
            Debug.Log($"[Banco] Midiendo en {probe.OutDir}");
        }

        void Finish()
        {
            if (probe == null || !probe.Measuring) return;
            InstanceSummary summary = probe.EndWindow();
            BenchVerdict verdict = BenchReport.Evaluate(new[] { summary }, 1);
            Debug.Log($"[Banco] {verdict}: informe en {Path.Combine(probe.OutDir, "report.md")}");
        }

        // Parar Play destruye el objeto; cerrar la build llama a los dos.
        void OnApplicationQuit() => Finish();
        void OnDestroy() => Finish();

        // RTT que añade el Network Simulator de esta máquina: la mitad en cada sentido, solo si está activo.
        static int AddedLatencyMs()
        {
            var simulator = FindAnyObjectByType<NetworkSimulator>();
            if (simulator == null || !simulator.isActiveAndEnabled || simulator.ConnectionPreset == null) return 0;
            return simulator.ConnectionPreset.PacketDelayMs * 2;
        }

        /// <summary>
        /// Carpeta BenchRuns en la raíz del proyecto (o junto a la build). Las instancias de Multiplayer Play Mode viven en
        /// Library/VP del proyecto: escriben en la raíz del proyecto principal para que todo quede junto.
        /// </summary>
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
