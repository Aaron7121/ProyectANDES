using System.Collections.Generic;
using System.IO;
using ANDES.Colossus;
using ANDES.Player;
using Unity.Multiplayer.Tools.NetworkSimulator.Runtime;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;

namespace ANDES.Bench
{
    /// <summary>
    /// Dirige una instancia de una corrida del banco (S2-2, issue #55). Aparece solo si la build se lanzó con
    /// <c>-andes-bench</c> (lo hace <c>Tools/bench.ps1</c>) o, en el Editor, si el script dejó
    /// <see cref="BenchArgs.EditorHostFile"/> para que el Editor haga de anfitrión. Configura latencia y conexión, arranca
    /// anfitrión o cliente, pone el bot al escalador propio, espera a todos, calienta, mide durante la ventana y escribe el
    /// resumen. El anfitrión junta los resúmenes y escribe <c>report.md</c> con el veredicto.
    /// </summary>
    public class BenchRunner : MonoBehaviour
    {
        const float JoinTimeout = 120f;    // segundos esperando a todos antes de rendirse
        const float CollectTimeout = 30f;  // segundos esperando los resúmenes de los clientes
        const float ClientRetry = 5f;

        enum Phase { Joining, Warmup, Measuring, Collecting, Leaving, Done }

        BenchArgs args;
        bool editorHost;
        NetworkManager nm;
        BenchProbe probe;
        BenchBot bot;
        Phase phase;
        float phaseEnd;
        float nextClientAttempt;
        float hostStartAt = -1f;

        /// <summary>Hay una corrida del banco en marcha en esta instancia.</summary>
        public static bool Active { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            BenchArgs parsed = BenchArgs.FromCommandLine();
            bool fromEditorFile = false;
#if UNITY_EDITOR
            if (!parsed.enabled && File.Exists(BenchArgs.EditorHostFile))
            {
                if (FindAnyObjectByType<MovingBody>() == null)
                {
                    Debug.LogWarning("[Banco] Hay una corrida pendiente para el Editor, pero esta escena no tiene superficie " +
                                     "móvil: abre Sandbox_Moving y pulsa Play.");
                    return;
                }
                parsed = BenchArgs.Parse(File.ReadAllLines(BenchArgs.EditorHostFile));
                File.Delete(BenchArgs.EditorHostFile); // una sola vez
                parsed.enabled = true;
                parsed.host = true;
                fromEditorFile = true;
            }
#endif
            if (!parsed.enabled) return;

            var go = new GameObject("BenchRunner");
            DontDestroyOnLoad(go);
            go.AddComponent<BenchRunner>().Init(parsed, fromEditorFile);
        }

        void Init(BenchArgs a, bool inEditor)
        {
            args = a;
            editorHost = inEditor;
            Active = true;
            Application.runInBackground = true; // las ventanas sin foco siguen jugando
            if (args.fps > 0)
            {
                QualitySettings.vSyncCount = 0;
                Application.targetFrameRate = args.fps;
            }
            if (string.IsNullOrEmpty(args.run)) args.run = System.DateTime.Now.ToString("yyyyMMdd-HHmmss");
            if (string.IsNullOrEmpty(args.outDir))
                args.outDir = Path.Combine(Path.GetDirectoryName(Application.dataPath) ?? ".", "BenchRuns", args.run);
            Directory.CreateDirectory(args.outDir);
        }

        void Start()
        {
            nm = NetworkManager.Singleton;
            if (nm == null)
            {
                Debug.LogError("[Banco] No hay NetworkManager en la escena.");
                enabled = false;
                return;
            }

            ConfigureSimulator();
            if (args.host && args.still) StopSurface();

            if (!editorHost && nm.NetworkConfig.NetworkTransport is UnityTransport transport)
                transport.SetConnectionData(args.address, (ushort)args.port, args.host ? "0.0.0.0" : null);

            if (args.host)
            {
                // En el Editor, NetBenchBootstrap ya arranca el anfitrión; si no lo hizo (modo manual), se arranca aquí.
                if (editorHost) hostStartAt = Time.unscaledTime + 1f;
                else nm.StartHost();
            }
            else
            {
                nm.StartClient();
                nextClientAttempt = Time.unscaledTime + ClientRetry;
            }

            probe = gameObject.AddComponent<BenchProbe>();
            probe.Configure(args.run, args.latencyMs, args.outDir);
            phase = Phase.Joining;
            phaseEnd = Time.unscaledTime + JoinTimeout;
            Debug.Log($"[Banco] Corrida {args.run}: {(args.host ? "anfitrión" : "cliente")}, {args.latencyMs} ms, " +
                      $"bot {args.bot}, superficie {(args.still ? "quieta" : "en movimiento")}, salida {args.outDir}");
        }

        // Latencia: solo en los clientes, la mitad en cada sentido (igual que el preset de 100 ms del banco).
        void ConfigureSimulator()
        {
            var simulator = FindAnyObjectByType<NetworkSimulator>(FindObjectsInactive.Include);
            if (simulator == null)
            {
                if (!args.host && args.latencyMs > 0)
                    Debug.LogWarning("[Banco] No hay NetworkSimulator en la escena: la latencia no se aplica.");
                return;
            }
            if (args.host)
            {
                simulator.enabled = false;
                return;
            }
            simulator.enabled = true;
            simulator.ConnectionPreset = NetworkSimulatorPreset.Create("Banco", $"{args.latencyMs} ms de RTT añadidos",
                                                                       args.latencyMs / 2);
        }

        // Corrida de control: copia del ajuste con la superficie quieta, antes de que el anfitrión la publique.
        static void StopSurface()
        {
            var body = FindAnyObjectByType<MovingBody>();
            if (body == null || body.Tuning == null) return;
            MotionTuning still = Instantiate(body.Tuning);
            still.moving = false;
            body.Tuning = still;
        }

        void Update()
        {
            if (nm == null) return;
            float now = Time.unscaledTime;

            if (hostStartAt >= 0f && now >= hostStartAt)
            {
                hostStartAt = -1f;
                if (!nm.IsListening) nm.StartHost();
            }

            // Cliente sin conexión todavía (el anfitrión tarda en abrir): se reintenta.
            if (!args.host && phase == Phase.Joining && !nm.IsListening && !nm.ShutdownInProgress &&
                now >= nextClientAttempt)
            {
                nextClientAttempt = now + ClientRetry;
                nm.StartClient();
            }

            AttachBot();
            switch (phase)
            {
                case Phase.Joining:
                    probe.Status = $"Esperando jugadores: {probe.ClimberCount} de {args.players}";
                    if (probe.ClimberCount >= args.players) Enter(Phase.Warmup, args.warmup);
                    else if (now >= phaseEnd) Finish("no llegaron todos los jugadores a tiempo");
                    break;

                case Phase.Warmup:
                    probe.Status = $"Calentando: {phaseEnd - now:0} s";
                    if (now >= phaseEnd)
                    {
                        probe.BeginWindow();
                        Enter(Phase.Measuring, args.duration);
                    }
                    break;

                case Phase.Measuring:
                    probe.Status = $"Midiendo: quedan {phaseEnd - now:0} s";
                    if (now >= phaseEnd) Finish(null);
                    break;

                case Phase.Collecting:
                    probe.Status = "Juntando resúmenes";
                    if (Summaries().Count >= args.players || now >= phaseEnd) WriteReport();
                    break;

                case Phase.Leaving:
                    if (now >= phaseEnd) Quit();
                    break;
            }
        }

        void Enter(Phase next, float seconds)
        {
            phase = next;
            phaseEnd = Time.unscaledTime + seconds;
        }

        void Finish(string problem)
        {
            if (problem != null) Debug.LogWarning($"[Banco] Corrida incompleta: {problem}.");
            if (!probe.Measuring) probe.BeginWindow(); // sin medición, el resumen vacío deja constancia
            InstanceSummary mine = probe.EndWindow();
            Debug.Log($"[Banco] Resumen escrito en {Path.Combine(args.outDir, mine.FileName)}");

            if (args.host)
            {
                Enter(Phase.Collecting, CollectTimeout);
                return;
            }
            nm.Shutdown();
            Enter(Phase.Leaving, 2f);
        }

        void WriteReport()
        {
            List<InstanceSummary> all = Summaries();
            string report = BenchReport.ToMarkdown(all, args.players);
            BenchVerdict verdict = BenchReport.Evaluate(all, args.players);
            string path = Path.Combine(args.outDir, "report.md");
            File.WriteAllText(path, report);
            File.WriteAllText(Path.Combine(args.outDir, "verdict.txt"), verdict.ToString());
            Debug.Log($"[Banco] {verdict}: informe en {path}");
            probe.Status = $"Terminado: {verdict}. Informe en {path}";

            if (editorHost)
            {
                phase = Phase.Done;
                return;
            }
            nm.Shutdown();
            Enter(Phase.Leaving, 2f);
        }

        List<InstanceSummary> Summaries()
        {
            var list = new List<InstanceSummary>();
            if (!Directory.Exists(args.outDir)) return list;
            foreach (string file in Directory.GetFiles(args.outDir, "summary-*.json"))
            {
                try
                {
                    list.Add(JsonUtility.FromJson<InstanceSummary>(File.ReadAllText(file)));
                }
                catch (System.Exception e) when (e is IOException or System.ArgumentException)
                {
                    // El cliente aún lo está escribiendo: se lee en el siguiente frame.
                }
            }
            return list;
        }

        void AttachBot()
        {
            if (bot != null || args.bot == BotPattern.None || probe == null || probe.Own == null) return;
            ClimberSync own = probe.Own;
            if (own.GetComponent<ClimberInput>() == null || own.GetComponent<ClimberMotor>() == null) return;
            bot = own.gameObject.AddComponent<BenchBot>();
            int slot = (int)(own.OwnerClientId % 4);
            bot.Configure(args.bot, slot, FindAnyObjectByType<MovingBody>());
            Debug.Log($"[Banco] Bot {bot.Pattern} en el jugador {own.OwnerClientId}.");
        }

        void OnDestroy() => Active = false;

        void Quit()
        {
            phase = Phase.Done;
            Active = false;
#if !UNITY_EDITOR
            Application.Quit();
#endif
        }
    }
}
