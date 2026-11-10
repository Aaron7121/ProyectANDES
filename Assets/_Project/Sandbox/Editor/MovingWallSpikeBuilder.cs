using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ANDES.Sandbox
{
    /// <summary>
    /// S1 · C3 (issue #36), desechable. Menú ANDES › Banco de red › Crear spike de pared móvil: genera un prefab con
    /// una plataforma que se traslada (<see cref="MovingPlatformSpike"/>), la pared de práctica de D1 encima como prefab
    /// anidado y la sonda de tirones (<see cref="PlatformJitterProbe"/>). La raíz no es un NetworkObject: la plataforma
    /// no se replica, cada máquina la mueve con el tiempo del servidor. La pared sí lo es (Climbable), y NGO sincroniza
    /// en espacio local un NetworkObject de escena cuyo padre no lo es. No toca la escena abierta ni sobrescribe nada.
    /// </summary>
    static class MovingWallSpikeBuilder
    {
        const string PrefabPath = "Assets/_Project/Sandbox/Prefabs/MovingWallSpike.prefab";

        // Losa bajo la pared, con 3 m por delante de la cara para poder subirse y ver qué pasa de pie sobre ella.
        static readonly Vector3 SlabSize = new(18f, 0.5f, 10f);
        static readonly Vector3 SlabCenter = new(0f, 0.25f, 2f);

        [MenuItem("ANDES/Banco de red/Crear spike de pared móvil")]
        static void Create()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing != null)
            {
                EditorUtility.DisplayDialog("Spike de pared móvil", $"Ya existe {PrefabPath}.", "Vale");
                EditorGUIUtility.PingObject(existing);
                return;
            }

            var wall = AssetDatabase.LoadAssetAtPath<GameObject>(PracticeWallBuilder.PrefabPath);
            if (wall == null)
            {
                EditorUtility.DisplayDialog("Spike de pared móvil",
                    "Falta la pared de práctica. Créala antes con ANDES › Banco de red › Crear pared de práctica.", "Vale");
                return;
            }

            Scene stage = EditorSceneManager.NewPreviewScene();
            try
            {
                var root = new GameObject("MovingWallSpike");
                SceneManager.MoveGameObjectToScene(root, stage);
                var mover = root.AddComponent<MovingPlatformSpike>();
                var probe = root.AddComponent<PlatformJitterProbe>();
                var so = new SerializedObject(probe);
                so.FindProperty("platform").objectReferenceValue = mover;
                so.ApplyModifiedPropertiesWithoutUndo();

                var slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
                slab.name = "Plataforma";
                slab.transform.SetParent(root.transform, worldPositionStays: false);
                slab.transform.localPosition = SlabCenter;
                slab.transform.localScale = SlabSize;

                var wallInstance = (GameObject)PrefabUtility.InstantiatePrefab(wall, stage);
                wallInstance.transform.SetParent(root.transform, worldPositionStays: false);
                wallInstance.transform.localPosition = new Vector3(0f, SlabSize.y, 0f);

                Directory.CreateDirectory(Path.GetDirectoryName(PrefabPath));
                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                Debug.Log($"[Banco] Spike de pared móvil creado en {PrefabPath}.");
                EditorGUIUtility.PingObject(prefab);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(stage);
            }
        }
    }
}
