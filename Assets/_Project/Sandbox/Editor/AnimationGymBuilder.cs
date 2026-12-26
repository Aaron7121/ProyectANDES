using System.Linq;
using ANDES.Climb;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace ANDES.Sandbox
{
    /// <summary>
    /// Menú ANDES › Animación › Crear escena de pruebas: monta <c>Sandbox_Animacion</c>, el circuito donde se prueba y se
    /// ajusta el movimiento del escalador sin tocar las demás escenas. Si ya existe, la abre y no la cambia.
    /// <para>El escalador aparece en el origen mirando a +Z. Delante, la zona de escalar; a la derecha, rampas y
    /// escalones; a la izquierda, saltos y caídas; detrás, una losa que se balancea y una pared que se mueve.</para>
    /// </summary>
    static class AnimationGymBuilder
    {
        const string ScenePath = "Assets/_Project/Sandbox/Scenes/Sandbox_Animacion.unity";
        const string PlayerPath = "Assets/_Project/Prefabs/Player/Climber.prefab";
        const string PrefabListPath = "Assets/DefaultNetworkPrefabs.asset";
        const string MaterialFolder = "Assets/_Project/Sandbox/Settings";

        // Geometría del banco, no números de ajuste del juego.
        static readonly float[] Ramps = { 15f, 30f, 45f };
        static readonly float[] StepHeights = { 0.1f, 0.2f, 0.3f };
        static readonly float[] Drops = { 1f, 2f, 3f, 4.5f, 6f };
        static readonly float[] Gaps = { 2f, 3f, 4f };

        static Material walkable, climbable;

        [MenuItem("ANDES/Animación/Crear escena de pruebas")]
        static void Create()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath) != null)
            {
                EditorSceneManager.OpenScene(ScenePath);
                Debug.Log($"[Animación] {ScenePath} ya existía: abierta sin cambios.");
                return;
            }

            // Con el escalador nuevo ya montado se prueba ese; si no, el cuy.
            var player = AssetDatabase.LoadAssetAtPath<GameObject>(ClimberModelBuilder.VariantPath);
            if (player == null) player = AssetDatabase.LoadAssetAtPath<GameObject>(PlayerPath);
            var prefabs = AssetDatabase.LoadAssetAtPath<NetworkPrefabsList>(PrefabListPath);
            if (player == null || prefabs == null)
            {
                Debug.LogError($"[Animación] Falta {PlayerPath} o {PrefabListPath}.");
                return;
            }

            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            walkable = LoadOrCreateMaterial("M_GymSuelo", new Color(0.55f, 0.57f, 0.6f));
            climbable = LoadOrCreateMaterial("M_GymEscalable", new Color(0.72f, 0.5f, 0.3f));

            Network(player, prefabs);
            new GameObject("Sonda de resbalón").AddComponent<ContactSlipProbe>();
            Block(null, "Suelo", new Vector3(0f, -0.5f, 0f), new Vector3(80f, 1f, 80f));

            Climbing();
            Slopes();
            Jumps();
            Moving();

            EditorSceneManager.SaveScene(scene, ScenePath);
            // NGO solo sincroniza en los clientes las escenas de la lista de build.
            if (EditorBuildSettings.scenes.All(s => s.path != ScenePath))
                EditorBuildSettings.scenes = EditorBuildSettings.scenes
                    .Append(new EditorBuildSettingsScene(ScenePath, true)).ToArray();
            Debug.Log($"[Animación] Escena creada en {ScenePath}. Dale a Play: arranca sola como anfitrión.");
        }

        const string LashName = "Pared que da tirones";

        /// <summary>Añade a la escena de pruebas abierta la pared que da tirones, con un lomo inclinado. Una sola vez.</summary>
        [MenuItem("ANDES/Animación/Añadir pared que da tirones")]
        static void AddLashWall()
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                Debug.LogError($"[Animación] Abre antes {ScenePath}.");
                return;
            }
            if (scene.GetRootGameObjects().Any(o => o.name == LashName))
            {
                Debug.Log($"[Animación] «{LashName}» ya estaba en la escena.");
                return;
            }
            climbable = LoadOrCreateMaterial("M_GymEscalable", new Color(0.72f, 0.5f, 0.3f));
            Transform wall = Surface(LashName, new Vector3(-18f, 3.2f, -26f));
            Block(wall, "Pared", Vector3.zero, new Vector3(5f, 6f, 1f));
            // Más empinado que lo que se puede pisar: hay que agarrarse, tumbado.
            Transform back = Block(wall, "Lomo", new Vector3(0f, 4.6f, -1.5f), new Vector3(5f, 5f, 1f));
            back.localRotation = Quaternion.Euler(-40f, 0f, 0f);
            wall.gameObject.AddComponent<PlatformLashSpike>();
            EditorSceneManager.MarkSceneDirty(scene);
            Selection.activeTransform = wall;
            Debug.Log($"[Animación] «{LashName}» añadida detrás y a la izquierda. Guarda la escena (Ctrl+S) antes de darle a Play.");
        }

        const string RoofName = "Techos para escalar por debajo";

        /// <summary>Añade a la escena de pruebas abierta tres caras por debajo, a 30°, 60° y 90° de la vertical. Una sola vez.</summary>
        [MenuItem("ANDES/Animación/Añadir techos")]
        static void AddRoofs()
        {
            var scene = EditorSceneManager.GetActiveScene();
            if (scene.path != ScenePath)
            {
                Debug.LogError($"[Animación] Abre antes {ScenePath}.");
                return;
            }
            if (scene.GetRootGameObjects().Any(o => o.name == RoofName))
            {
                Debug.Log($"[Animación] «{RoofName}» ya estaba en la escena.");
                return;
            }
            climbable = LoadOrCreateMaterial("M_GymEscalable", new Color(0.72f, 0.5f, 0.3f));
            Transform roofs = Surface(RoofName, new Vector3(-30f, 0f, -22f));
            // Saltando desde el suelo se llega a las tres. En las inclinadas hay que ponerse debajo, por el lado alto.
            Block(roofs, "30°", new Vector3(-6f, 4.2f, 2.6f), new Vector3(4f, 0.4f, 6f)).localRotation = Quaternion.Euler(-60f, 0f, 0f);
            Block(roofs, "60°", new Vector3(0f, 3.8f, 2.4f), new Vector3(4f, 0.4f, 6f)).localRotation = Quaternion.Euler(-30f, 0f, 0f);
            Block(roofs, "90°", new Vector3(6f, 2.95f, 2.4f), new Vector3(4f, 0.4f, 6f));
            EditorSceneManager.MarkSceneDirty(scene);
            Selection.activeTransform = roofs;
            Debug.Log($"[Animación] «{RoofName}» añadidos al fondo a la izquierda, más allá de las caídas. Guarda la escena (Ctrl+S) antes de darle a Play.");
        }

        static void Network(GameObject player, NetworkPrefabsList prefabs)
        {
            var root = new GameObject("NetworkManager");
            var transport = root.AddComponent<UnityTransport>();
            var manager = root.AddComponent<NetworkManager>();
            manager.NetworkConfig ??= new NetworkConfig();
            manager.NetworkConfig.NetworkTransport = transport;
            manager.NetworkConfig.PlayerPrefab = player;
            if (!manager.NetworkConfig.Prefabs.NetworkPrefabsLists.Contains(prefabs))
                manager.NetworkConfig.Prefabs.NetworkPrefabsLists.Add(prefabs);
            root.AddComponent<NetBenchBootstrap>();
        }

        // Delante: pared lisa de 8 m para manos y pies, esquinas, voladizo de 25° y cornisa pisable no escalable.
        static void Climbing()
        {
            Transform wall = Surface("Pared con esquinas", new Vector3(0f, 0f, 10f));
            Block(wall, "Frente", new Vector3(0f, 4f, 1.5f), new Vector3(6f, 8f, 3f));
            Block(wall, "Esquina interior", new Vector3(4f, 4f, 0.5f), new Vector3(2f, 8f, 5f));

            Transform lean = Surface("Voladizo", new Vector3(12f, 0f, 10f));
            Block(lean, "Base", new Vector3(0f, 1.5f, 1.5f), new Vector3(5f, 3f, 3f));
            Block(lean, "Inclinado", new Vector3(0f, 5f, 0.4f), new Vector3(5f, 5f, 3f))
                .localRotation = Quaternion.Euler(-25f, 0f, 0f);

            // La cima no es escalable: subiendo se corona y se queda de pie.
            Transform ledge = Surface("Cornisa para coronar", new Vector3(-10f, 0f, 10f));
            Block(ledge, "Cara", new Vector3(0f, 1.75f, 1.5f), new Vector3(5f, 3.5f, 3f));
            Block(null, "Cima", new Vector3(-10f, 3.6f, 11.5f), new Vector3(5f, 0.2f, 3f));
        }

        // Derecha: rampas de 6 m de largo y escaleras de 8 peldaños.
        static void Slopes()
        {
            for (int i = 0; i < Ramps.Length; i++)
            {
                float angle = Ramps[i] * Mathf.Deg2Rad;
                const float length = 6f, thickness = 0.5f;
                // El borde de abajo de la cara superior queda en el suelo.
                var up = new Vector3(-Mathf.Sin(angle), Mathf.Cos(angle), 0f);
                var along = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0f);
                Vector3 centre = new Vector3(9f, 0f, -i * 4f) + along * (length / 2f) - up * (thickness / 2f);
                Block(null, $"Rampa {Ramps[i]:0}°", centre, new Vector3(length, thickness, 3f)).rotation =
                    Quaternion.Euler(0f, 0f, Ramps[i]);
            }
            for (int i = 0; i < StepHeights.Length; i++)
                for (int step = 0; step < 8; step++)
                {
                    float height = StepHeights[i] * (step + 1);
                    Block(null, $"Escalón {StepHeights[i] * 100f:0} cm {step + 1}",
                          new Vector3(9f + step * 0.4f, height / 2f, -14f - i * 4f), new Vector3(0.4f, height, 3f));
                }
        }

        // Izquierda: alturas para caer, cada una con su escalera de bloques, y huecos para saltar.
        static void Jumps()
        {
            for (int i = 0; i < Drops.Length; i++)
            {
                float z = -i * 4f;
                Block(null, $"Caída {Drops[i]:0.0} m", new Vector3(-12f, Drops[i] / 2f, z), new Vector3(3f, Drops[i], 3f));
                // Se sube por detrás con saltos de 1 m como mucho.
                for (float height = Drops[i] - 1f, x = -14.25f; height > 0.01f; height -= 1f, x -= 1.5f)
                    Block(null, $"Subida {Drops[i]:0.0} m", new Vector3(x, height / 2f, z), new Vector3(1.5f, height, 3f));
            }
            float along = -4f;
            Block(null, "Salto salida", new Vector3(-4f, 0.5f, along), new Vector3(3f, 1f, 3f));
            foreach (float gap in Gaps)
            {
                along -= 3f + gap;
                Block(null, $"Salto {gap:0} m", new Vector3(-4f, 0.5f, along), new Vector3(3f, 1f, 3f));
            }
        }

        // Detrás: los mismos contactos, sobre algo que se mueve.
        static void Moving()
        {
            Transform slab = Surface("Losa que se balancea", new Vector3(4f, 0.6f, -26f));
            Block(slab, "Losa", Vector3.zero, new Vector3(6f, 0.5f, 6f));
            Rock(slab, new Vector3(1f, 0f, 0f), 1f, 10f, 4f);

            Transform wall = Surface("Pared que se mueve", new Vector3(-8f, 3.2f, -30f));
            Block(wall, "Pared", Vector3.zero, new Vector3(5f, 6f, 1f));
            Rock(wall, new Vector3(1f, 0f, 0f), 1.5f, 12f, 3f);
        }

        static void Rock(Transform target, Vector3 axis, float distance, float angle, float seconds)
        {
            var so = new SerializedObject(target.gameObject.AddComponent<PlatformRockingSpike>());
            so.FindProperty("moveAxis").vector3Value = axis;
            so.FindProperty("distance").floatValue = distance;
            so.FindProperty("angle").floatValue = angle;
            so.FindProperty("cycleSeconds").floatValue = seconds;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // Climbable exige un NetworkObject spawneado (ADR-006). Los bloques van como hijos, sin escala en la raíz.
        static Transform Surface(string name, Vector3 position)
        {
            var root = new GameObject(name);
            root.transform.position = position;
            root.AddComponent<NetworkObject>();
            root.AddComponent<Climbable>();
            return root.transform;
        }

        static Transform Block(Transform parent, string name, Vector3 position, Vector3 size)
        {
            GameObject block = GameObject.CreatePrimitive(PrimitiveType.Cube);
            block.name = name;
            block.transform.SetParent(parent, false);
            block.transform.localPosition = position;
            block.transform.localScale = size;
            block.GetComponent<MeshRenderer>().sharedMaterial = parent != null ? climbable : walkable;
            return block.transform;
        }

        static Material LoadOrCreateMaterial(string name, Color color)
        {
            string path = $"{MaterialFolder}/{name}.mat";
            var material = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (material != null) return material;
            material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = color };
            AssetDatabase.CreateAsset(material, path);
            return material;
        }
    }
}
