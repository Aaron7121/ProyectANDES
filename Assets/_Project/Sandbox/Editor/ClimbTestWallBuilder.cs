using System.IO;
using ANDES.Climb;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ANDES.Sandbox
{
    /// <summary>
    /// S1 · B4 (issue #30). Menú ANDES › Banco de red › Crear pared de prueba de agarre: genera un prefab desechable
    /// con cubos para probar el agarre mientras no exista la pared de práctica de D1 (issue #33). No toca la escena
    /// abierta ni sobrescribe el prefab si ya existe; se arrastra a mano al banco de red.
    /// <para>Mirando hacia +Z desde delante: una repisa de 3 m (se trepa su frente y se descansa encima), un tramo
    /// vertical de 7 m detrás (se corona y se descansa encima) y, a la derecha, un voladizo de 20° y 5 m. Para
    /// descansar basta cualquier superficie pisable, sin marca (ADR-008).</para>
    /// </summary>
    static class ClimbTestWallBuilder
    {
        const string PrefabPath = "Assets/_Project/Sandbox/Prefabs/ClimbTestWall.prefab";

        [MenuItem("ANDES/Banco de red/Crear pared de prueba de agarre")]
        static void CreateWallPrefab()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing != null)
            {
                EditorUtility.DisplayDialog("Pared de prueba", $"Ya existe {PrefabPath}.", "Vale");
                EditorGUIUtility.PingObject(existing);
                return;
            }

            // Se monta en una escena de vista previa para no ensuciar la escena abierta.
            Scene stage = EditorSceneManager.NewPreviewScene();
            try
            {
                var root = new GameObject("ClimbTestWall");
                SceneManager.MoveGameObjectToScene(root, stage);
                root.AddComponent<NetworkObject>(); // Climbable exige un NetworkObject spawneado (ADR-006)

                Piece(root, "Repisa", new Vector3(0f, 1.5f, -0.75f), 0f, new Vector3(4f, 3f, 1.5f));
                Piece(root, "Tramo vertical", new Vector3(0f, 3.5f, 0.5f), 0f, new Vector3(4f, 7f, 1f));
                Piece(root, "Voladizo", new Vector3(4.5f, 2.5f, 0.5f), -20f, new Vector3(3f, 5f, 1f));

                Directory.CreateDirectory(Path.GetDirectoryName(PrefabPath));
                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                Debug.Log($"[Banco] Pared de prueba creada en {PrefabPath}. Arrástrala a la escena del banco de red.");
                EditorGUIUtility.PingObject(prefab);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(stage);
            }
        }

        // Un cubo con collider y su propio Climbable, para que cada pieza sea su propio espacio local.
        static void Piece(GameObject root, string name, Vector3 position, float tiltX, Vector3 size)
        {
            var piece = GameObject.CreatePrimitive(PrimitiveType.Cube);
            piece.name = name;
            piece.transform.SetParent(root.transform, worldPositionStays: false);
            piece.transform.SetLocalPositionAndRotation(position, Quaternion.Euler(tiltX, 0f, 0f));
            piece.transform.localScale = size;
            piece.AddComponent<Climbable>();
        }
    }
}
