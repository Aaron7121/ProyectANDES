using System.IO;
using ANDES.Climb;
using ANDES.Colossus;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ANDES.Sandbox
{
    /// <summary>
    /// S2 · S2-1 (issue #54). Menú ANDES › Banco de red › Crear superficie móvil: genera el ajuste MotionTuning, el prefab
    /// de la plataforma móvil de producción (sustituye al spike C3, ADR-012) y la escena Sandbox_Moving, copia del banco
    /// con suelo de 200 m (en el spike un jugador cayó al vacío) y la plataforma. No sobrescribe nada que ya exista y no
    /// toca la escena abierta.
    /// <para>La raíz es el NetworkObject y lleva <see cref="MovingBody"/>; la losa y la pared de práctica cuelgan de ella
    /// con su Climbable. La pared se desempaqueta y pierde su propio NetworkObject: NGO no admite NetworkObjects
    /// anidados en un prefab.</para>
    /// </summary>
    static class MovingPlatformBuilder
    {
        const string TuningPath = "Assets/_Project/Tuning/MotionTuning.asset";
        public const string PrefabPath = "Assets/_Project/Prefabs/Level/MovingPlatform.prefab";
        const string BenchScenePath = "Assets/_Project/Sandbox/Scenes/Sandbox_Bench.unity";
        public const string ScenePath = "Assets/_Project/Sandbox/Scenes/Sandbox_Moving.unity";

        // Losa bajo la pared, con 3 m por delante de la cara para estar de pie sobre ella (S2-3, #50).
        static readonly Vector3 SlabSize = new(18f, 0.5f, 10f);
        static readonly Vector3 SlabCenter = new(0f, 0.25f, 2f);

        // Lejos de la pared estática del banco, y suelo de 200 × 200 m.
        static readonly Vector3 PlatformPosition = new(0f, 0f, 25f);
        static readonly Vector3 GroundScale = new(20f, 1f, 20f);

        [MenuItem("ANDES/Banco de red/Crear superficie móvil")]
        static void Create()
        {
            MotionTuning tuning = LoadOrCreateTuning();
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) ?? CreatePrefab(tuning);
            if (prefab == null) return;

            if (File.Exists(ScenePath))
            {
                Debug.Log($"[Banco] Ya existe {ScenePath}; no se toca.");
                EditorGUIUtility.PingObject(prefab);
                return;
            }
            CreateScene(prefab);
        }

        static MotionTuning LoadOrCreateTuning()
        {
            var tuning = AssetDatabase.LoadAssetAtPath<MotionTuning>(TuningPath);
            if (tuning != null) return tuning;
            tuning = ScriptableObject.CreateInstance<MotionTuning>();
            AssetDatabase.CreateAsset(tuning, TuningPath);
            AssetDatabase.SaveAssets();
            Debug.Log($"[Banco] Ajuste creado en {TuningPath} con los valores iniciales del hito del S2.");
            return tuning;
        }

        static GameObject CreatePrefab(MotionTuning tuning)
        {
            var wall = AssetDatabase.LoadAssetAtPath<GameObject>(PracticeWallBuilder.PrefabPath);
            if (wall == null)
            {
                EditorUtility.DisplayDialog("Superficie móvil",
                    "Falta la pared de práctica. Créala antes con ANDES › Banco de red › Crear pared de práctica.", "Vale");
                return null;
            }

            Scene stage = EditorSceneManager.NewPreviewScene();
            try
            {
                var root = new GameObject("MovingPlatform");
                SceneManager.MoveGameObjectToScene(root, stage);
                root.AddComponent<NetworkObject>();
                var body = root.AddComponent<MovingBody>();
                var so = new SerializedObject(body);
                so.FindProperty("tuning").objectReferenceValue = tuning;
                so.ApplyModifiedPropertiesWithoutUndo();

                var slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
                slab.name = "Losa";
                slab.transform.SetParent(root.transform, worldPositionStays: false);
                slab.transform.localPosition = SlabCenter;
                slab.transform.localScale = SlabSize;
                slab.AddComponent<Climbable>(); // base para estar de pie sobre ella (S2-3) y escalable por sus caras

                var wallInstance = (GameObject)PrefabUtility.InstantiatePrefab(wall, stage);
                PrefabUtility.UnpackPrefabInstance(wallInstance, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
                foreach (var nested in wallInstance.GetComponentsInChildren<NetworkObject>(true))
                    Object.DestroyImmediate(nested);
                wallInstance.name = "PracticeWall";
                wallInstance.transform.SetParent(root.transform, worldPositionStays: false);
                wallInstance.transform.localPosition = new Vector3(0f, SlabSize.y, 0f);

                Directory.CreateDirectory(Path.GetDirectoryName(PrefabPath));
                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                Debug.Log($"[Banco] Plataforma móvil creada en {PrefabPath}.");
                return prefab;
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(stage);
            }
        }

        static void CreateScene(GameObject prefab)
        {
            if (!File.Exists(BenchScenePath))
            {
                EditorUtility.DisplayDialog("Superficie móvil", $"No existe {BenchScenePath}. Créala con ANDES › Banco de " +
                                                               "red › Crear escena.", "Vale");
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            string previous = SceneManager.GetActiveScene().path;

            AssetDatabase.CopyAsset(BenchScenePath, ScenePath);
            Scene scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            foreach (GameObject go in scene.GetRootGameObjects())
                if (go.name == "Suelo") go.transform.localScale = GroundScale;

            var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
            instance.transform.position = PlatformPosition;

            EditorSceneManager.SaveScene(scene);
            Debug.Log($"[Banco] Escena creada en {ScenePath}: banco + plataforma móvil en {PlatformPosition}.");
            if (!string.IsNullOrEmpty(previous)) EditorSceneManager.OpenScene(previous, OpenSceneMode.Single);
        }
    }
}
