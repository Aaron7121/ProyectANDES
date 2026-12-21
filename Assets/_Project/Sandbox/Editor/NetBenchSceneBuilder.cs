using System.IO;
using System.Linq;
using Unity.Multiplayer.Tools.NetworkSimulator.Runtime;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ANDES.Sandbox
{
    /// <summary>
    /// S1 · C1 (issue #27). Menú ANDES › Banco de red › Crear escena: deja montada la escena del banco de red y su preset
    /// de latencia, para que cualquiera la reproduzca igual. No sobrescribe nada que ya exista. Para el playtest con
    /// 2 PCs (E1, issue #37) añade Conexión manual (2 PCs), que cambia el arranque automático de Multiplayer Play Mode
    /// por el menú de red local y Relay de <see cref="NetBenchBootstrap"/>, y Compilar build para 2 PCs.
    /// </summary>
    static class NetBenchSceneBuilder
    {
        const string ScenePath = "Assets/_Project/Sandbox/Scenes/Sandbox_Bench.unity";
        const string PresetPath = "Assets/_Project/Sandbox/Settings/Latencia100ms.asset";
        // Desde B2 (issue #28) el banco usa el escalador real; la cápsula de Sandbox/Prefabs queda solo para el S0.
        const string PlayerPrefabPath = "Assets/_Project/Prefabs/Player/Climber.prefab";
        const string PrefabListPath = "Assets/DefaultNetworkPrefabs.asset";
        const string ManualMenu = "ANDES/Banco de red/Conexión manual (2 PCs)";
        const string BuildPath = "Builds/Banco/ANDES-Banco.exe"; // Builds/ está en .gitignore
        const string MovingScenePath = "Assets/_Project/Sandbox/Scenes/Sandbox_Moving.unity";
        const string MovingBuildPath = "Builds/BancoMovil/ANDES-BancoMovil.exe";
        const string ColossusScenePath = "Assets/_Project/Sandbox/Scenes/Sandbox_Colossus.unity";
        const string ColossusBuildPath = "Builds/Coloso/ANDES-Coloso.exe";

        // Valor inicial del preset; el que manda es el del asset. El simulador retrasa lo que el cliente envía y lo que
        // recibe (ApplyMode.AllPackets de UTP), así que 50 ms por paquete dan unos 100 ms de RTT.
        const int InitialPacketDelayMs = 50;

        [MenuItem("ANDES/Banco de red/Crear escena")]
        static void CreateBenchScene()
        {
            if (File.Exists(ScenePath))
            {
                EditorUtility.DisplayDialog("Banco de red", $"Ya existe {ScenePath}. Ábrela directamente.", "Vale");
                return;
            }

            var playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPrefabPath);
            var prefabList = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(PrefabListPath);
            if (playerPrefab == null || prefabList == null)
            {
                Debug.LogError($"[Banco] Falta {PlayerPrefabPath} o {PrefabListPath}.");
                return;
            }

            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            var preset = LoadOrCreatePreset();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);

            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Suelo";
            ground.transform.localScale = new Vector3(2f, 1f, 2f);

            var root = new GameObject("NetworkManager");
            var transport = root.AddComponent<UnityTransport>(); // 127.0.0.1:7777 por defecto
            var nm = root.AddComponent<NetworkManager>();
            nm.NetworkConfig ??= new NetworkConfig();
            nm.NetworkConfig.NetworkTransport = transport;
            nm.NetworkConfig.PlayerPrefab = playerPrefab;
            if (!nm.NetworkConfig.Prefabs.NetworkPrefabsLists.Contains(prefabList))
                nm.NetworkConfig.Prefabs.NetworkPrefabsLists.Add(prefabList);

            var simulator = root.AddComponent<NetworkSimulator>();
            simulator.ConnectionPreset = preset;

            var bootstrap = root.AddComponent<NetBenchBootstrap>();
            var so = new SerializedObject(bootstrap);
            so.FindProperty("clientOnlySimulator").objectReferenceValue = simulator;
            so.ApplyModifiedPropertiesWithoutUndo();

            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            EditorSceneManager.SaveScene(scene, ScenePath);
            AddToBuildScenes();

            Debug.Log($"[Banco] Escena creada en {ScenePath} con el preset {PresetPath}.");
        }

        // Preferencia del Editor, por máquina: no toca la escena ni se versiona. La leen también las instancias
        // adicionales de Multiplayer Play Mode.
        [MenuItem(ManualMenu)]
        static void ToggleManualConnection()
        {
            bool manual = !EditorPrefs.GetBool(NetBenchBootstrap.ManualPrefKey, false);
            EditorPrefs.SetBool(NetBenchBootstrap.ManualPrefKey, manual);
            Debug.Log(manual
                ? "[Banco] Conexión manual activada: al dar a Play sale el menú de red local y Relay."
                : "[Banco] Conexión manual desactivada: vuelve el arranque automático de Multiplayer Play Mode.");
        }

        [MenuItem(ManualMenu, true)]
        static bool ToggleManualConnectionValidate()
        {
            Menu.SetChecked(ManualMenu, EditorPrefs.GetBool(NetBenchBootstrap.ManualPrefKey, false));
            return true;
        }

        // Build de desarrollo solo con la escena del banco, tal como está guardada en disco, sin cambiar la lista de
        // escenas del proyecto. En una build el banco siempre arranca con la conexión manual.
        [MenuItem("ANDES/Banco de red/Compilar build para 2 PCs (Windows)")]
        static void BuildBench() => Build(ScenePath, BuildPath);

        // La del hito del S2 (issue #57): la plataforma móvil, donde la sonda de S2-2 mide sola. Cada PC escribe sus
        // informes en BenchRuns/, junto al .exe.
        [MenuItem("ANDES/Banco de red/Compilar build de plataforma móvil para 2 PCs (Windows)")]
        static void BuildMoving() => Build(MovingScenePath, MovingBuildPath);

        // El encuentro con el coloso para el playtest con 2 PCs. Su escena lleva NetBenchBootstrap, así que la build
        // arranca con el mismo menú de red local y Relay.
        [MenuItem("ANDES/Banco de red/Compilar build del coloso para 2 PCs (Windows)")]
        static void BuildColossus() => Build(ColossusScenePath, ColossusBuildPath);

        static void Build(string scenePath, string buildPath)
        {
            if (!File.Exists(scenePath))
            {
                EditorUtility.DisplayDialog("Banco de red", $"No existe {scenePath}. Créala primero.", "Vale");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            var options = new BuildPlayerOptions
            {
                scenes = new[] { scenePath },
                locationPathName = buildPath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.Development,
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result != BuildResult.Succeeded)
            {
                Debug.LogError($"[Banco] La build falló: {report.summary.result}, {report.summary.totalErrors} errores.");
                return;
            }

            Debug.Log($"[Banco] Build lista en {buildPath}. Copia la carpeta entera al otro PC.");
            EditorUtility.RevealInFinder(buildPath);
        }

        static NetworkSimulatorPresetAsset LoadOrCreatePreset()
        {
            var preset = AssetDatabase.LoadAssetAtPath<NetworkSimulatorPresetAsset>(PresetPath);
            if (preset != null) return preset;

            preset = NetworkSimulatorPresetAsset.Create(
                "Latencia 100 ms",
                "Banco de red (issue #27): unos 100 ms de RTT medidos en el cliente, sin jitter ni pérdida.",
                packetDelayMs: InitialPacketDelayMs);
            Directory.CreateDirectory(Path.GetDirectoryName(PresetPath));
            AssetDatabase.CreateAsset(preset, PresetPath);
            AssetDatabase.SaveAssets();
            return preset;
        }

        // NGO solo sincroniza en los clientes las escenas que están en la lista de build.
        static void AddToBuildScenes()
        {
            var scenes = EditorBuildSettings.scenes.ToList();
            if (scenes.Any(s => s.path == ScenePath)) return;
            scenes.Add(new EditorBuildSettingsScene(ScenePath, true));
            EditorBuildSettings.scenes = scenes.ToArray();
        }
    }
}
