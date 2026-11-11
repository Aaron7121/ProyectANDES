using System.IO;
using ANDES.Climb;
using Unity.Netcode;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.ProBuilder;
using UnityEngine.SceneManagement;

namespace ANDES.Sandbox
{
    /// <summary>
    /// S1 · D1 (issue #33). Menú ANDES › Banco de red › Crear pared de práctica: genera la pared greybox de unos 15 m
    /// con bloques de ProBuilder, que luego se retocan a mano con las herramientas de ProBuilder. Es banco de pruebas
    /// del S1 y línea base estática de la H1 (GDD, sección 10), no contenido de la fase de calma. No toca la escena
    /// abierta ni sobrescribe el prefab si ya existe.
    /// <para>Vista desde delante (mirando hacia +Z), la cara escalable está en z = 0 y el pivote en su base, al centro.
    /// De izquierda a derecha:</para>
    /// <list type="bullet">
    /// <item>Tramo vertical: 4 m de ancho y 15 m sin descanso. Con el aliento inicial (100, trepar 10/s, 1,5 m/s)
    /// llega justo arriba sin un solo ajuste: obliga a buscar las repisas (hipótesis del playtest E1, issue #37).</item>
    /// <item>Hueco: 1,5 m sin superficie entre el tramo vertical y las repisas. Se puede entrar en él doblando el
    /// costado (B8, issue #49), pero la otra pared queda a 1,5 m: se cruza con el salto en la pared del S2, de 2 m
    /// (GDD 4.6).</item>
    /// <item>Repisas: tres escalones de 5 m de alto con 2 repisas de 1,5 m de fondo, a 5 y a 10 m.</item>
    /// <item>Voladizo: 4 m verticales, 6 m inclinados 20° hacia fuera y un remate vertical hasta los 15 m.</item>
    /// </list>
    /// Un solo Climbable en la raíz: la pared es rígida y todo el agarre se guarda en su espacio local (ADR-006).
    /// </summary>
    static class PracticeWallBuilder
    {
        public const string PrefabPath = "Assets/_Project/Prefabs/Level/PracticeWall.prefab";

        // Medidas de la pared, en metros. Son geometría del banco de pruebas, no números de ajuste del juego.
        const float Height = 15f;
        const float VerticalWidth = 4f;
        const float GapWidth = 1.5f;
        const float LedgeWidth = 5f;
        const float LedgeStepHeight = 5f;  // 3 escalones: repisas a 5 y 10 m, cima a 15 m
        const float LedgeDepth = 1.5f;
        const float OverhangWidth = 5f;
        const float OverhangBase = 4f;     // tramo vertical bajo el voladizo
        const float OverhangHeight = 6f;   // tramo inclinado
        const float OverhangAngle = 20f;   // grados respecto a la vertical, hacia fuera
        const float Thickness = 2f;        // fondo de los bloques del tramo vertical y del voladizo

        [MenuItem("ANDES/Banco de red/Crear pared de práctica")]
        static void Create()
        {
            var existing = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            if (existing != null)
            {
                EditorUtility.DisplayDialog("Pared de práctica", $"Ya existe {PrefabPath}.", "Vale");
                EditorGUIUtility.PingObject(existing);
                return;
            }

            // Se monta en una escena de vista previa para no ensuciar la escena abierta.
            Scene stage = EditorSceneManager.NewPreviewScene();
            try
            {
                var root = new GameObject("PracticeWall");
                SceneManager.MoveGameObjectToScene(root, stage);
                root.AddComponent<NetworkObject>(); // Climbable exige un NetworkObject spawneado (ADR-006)
                root.AddComponent<Climbable>();

                float totalWidth = VerticalWidth + GapWidth + LedgeWidth + OverhangWidth;
                float x = -totalWidth / 2f;

                // Tramo vertical.
                Block(root, "Tramo vertical", x, x + VerticalWidth, 0f, Height, 0f, Thickness);
                x += VerticalWidth + GapWidth; // el hueco no tiene geometría

                // Repisas: cada escalón arranca del suelo y queda LedgeDepth más atrás que el anterior.
                for (int step = 0; step < 3; step++)
                {
                    float front = step * LedgeDepth;
                    Block(root, $"Repisas {step + 1}", x, x + LedgeWidth, 0f, (step + 1) * LedgeStepHeight,
                          front, front + LedgeDepth);
                }
                x += LedgeWidth;

                // Voladizo: base vertical, tramo inclinado hacia fuera (-Z) y remate vertical.
                float lean = OverhangHeight * Mathf.Tan(OverhangAngle * Mathf.Deg2Rad);
                float top = OverhangBase + OverhangHeight;
                Block(root, "Voladizo base", x, x + OverhangWidth, 0f, OverhangBase, 0f, Thickness);
                Block(root, "Voladizo", x, x + OverhangWidth, OverhangBase, top, 0f, Thickness, topFrontShift: -lean);
                Block(root, "Voladizo remate", x, x + OverhangWidth, top, Height, -lean, Thickness);

                Directory.CreateDirectory(Path.GetDirectoryName(PrefabPath));
                GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
                Debug.Log($"[Banco] Pared de práctica creada en {PrefabPath}. Colócala en el banco de red con la cara " +
                          "a unos 4 m delante del punto de aparición y guarda la escena.");
                EditorGUIUtility.PingObject(prefab);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(stage);
            }
        }

        // Un bloque de ProBuilder entre x0..x1, y0..y1 y zFront..zBack (la cara delantera mira a -Z). Con topFrontShift,
        // la arista superior de la cara delantera se desplaza en Z: negativo = voladizo.
        static void Block(GameObject root, string name, float x0, float x1, float y0, float y1, float zFront,
                          float zBack, float topFrontShift = 0f)
        {
            var size = new Vector3(x1 - x0, y1 - y0, zBack - zFront);
            ProBuilderMesh mesh = ShapeGenerator.GenerateCube(PivotLocation.Center, size);

            if (!Mathf.Approximately(topFrontShift, 0f))
            {
                // Con el pivote en el centro, los vértices de la arista superior delantera tienen y > 0 y z < 0.
                var positions = new Vector3[mesh.positions.Count];
                mesh.positions.CopyTo(positions, 0);
                for (int i = 0; i < positions.Length; i++)
                    if (positions[i].y > 0f && positions[i].z < 0f) positions[i].z += topFrontShift;
                mesh.positions = positions;
            }

            mesh.ToMesh();
            mesh.Refresh();

            GameObject go = mesh.gameObject;
            go.name = name;
            // Material de rejilla de ProBuilder (Shader Graph, sirve en URP): la rejilla de 1 m ayuda a leer la escala.
            go.GetComponent<MeshRenderer>().sharedMaterial = BuiltinMaterials.defaultMaterial;
            go.transform.SetParent(root.transform, worldPositionStays: false);
            go.transform.localPosition = new Vector3((x0 + x1) / 2f, (y0 + y1) / 2f, (zFront + zBack) / 2f);
            go.AddComponent<MeshCollider>(); // toma la malla del MeshFilter; ProBuilder la reasigna al cargar (Awake)
        }
    }
}
