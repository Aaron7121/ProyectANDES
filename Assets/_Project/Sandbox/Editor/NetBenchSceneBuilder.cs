using System.IO;
using System.Linq;
using Unity.Multiplayer.Tools.NetworkSimulator.Runtime;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ANDES.Sandbox
{
    /// <summary>
    /// S1 · C1 (issue #27). Menú ANDES › Banco de red › Crear escena: deja montada la escena del banco de red y su preset
    /// de latencia, para que cualquiera la reproduzca igual. No sobrescribe nada que ya exista.
    /// </summary>
    static class NetBenchSceneBuilder
    {
        const string ScenePath = "Assets/_Project/Sandbox/Scenes/Sandbox_Bench.unity";
        const string PresetPath = "Assets/_Project/Sandbox/Settings/Latencia100ms.asset";
        // Desde B2 (issue #28) el banco usa el escalador real; la cápsula de Sandbox/Prefabs queda solo para el S0.
        const string PlayerPrefabPath = "Assets/_Project/Prefabs/Player/Climber.prefab";
        const string PrefabListPath = "Assets/DefaultNetworkPrefabs.asset";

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
