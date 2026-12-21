using System.Collections.Generic;
using System.IO;
using ANDES.Climb;
using ANDES.Colossus;
using ANDES.Encounter;
using UnityEditor;
using UnityEngine;

namespace ANDES.Sandbox
{
    /// <summary>
    /// Menú ANDES › Coloso › Montar gólem en el prefab: cambia el greybox de <c>Colossus.prefab</c> por el modelo del
    /// gólem (Art/Titans/Golem) sin tocar su comportamiento. Se puede repetir: cada vez rehace el modelo desde los FBX que
    /// escribe <c>scripts_animacion/exportar_a_unity.py</c>.
    /// <list type="bullet">
    /// <item>Lo que se ve es la malla con pesos entera (SkinnedMeshRenderer, material de dos caras): al animar se dobla en
    /// las uniones en vez de abrirse. <see cref="ColossusBody"/> la agranda con el tamaño del asset mediante
    /// <see cref="ColossusSkin"/>, sin escalar los huesos (ADR-017).</item>
    /// <item>Capa de agarre (GDD 5.2, ADR-029), de <c>GolemAgarre.fbx</c>: la malla de agarre se parte por hueso y por
    /// zona pintada en Blender. Cada hueso lleva un «Agarre» (AG_Escalable, AG_Ancla y AG_Peso) y un «Liso» (AG_Liso, con
    /// <see cref="SmoothSurface"/>: se pisa pero no se agarra), con MeshCollider en su espacio local, que ColossusBody
    /// agranda como hacía con las cajas; el agarre sigue en el espacio local del hueso (ADR-002). Sin ese FBX, el choque
    /// sale de la malla visible, como antes, y todo es escalable. Cada pieza se solapa con sus vecinas (faldones del
    /// ancho que se abre cada costura en los clips) para que al animar no queden huecos entre huesos.</item>
    /// <item>Las plataformas de descanso («Descanso_*», emparentadas a un hueso en Blender) llegan dentro de Golem.fbx:
    /// llevan la piedra de ANDES/DescansoPiedra (copia del material procedural de Blender, que el FBX no lleva) y
    /// MeshCollider, se pisan y se mueven con su hueso.</item>
    /// <item>Los 15 huesos llevan <see cref="Climbable"/>; los 13 de <see cref="ColossusBone"/> van a ColossusBody.</item>
    /// <item><see cref="ColossusClips"/> reproduce Caminar, Sacudida, Ataque1 y Despertar con un Animator sin
    /// controlador en «Esqueleto» (las rutas de los clips empiezan en Pelvis), y apoya el modelo en el suelo cada frame con
    /// los puntos extremos de la malla de cada hueso.</item>
    /// <item>Los puntos débiles de EncounterTuning toman hueso y centro de los empties «PD_*» de Blender (el exportador los
    /// manda como «PuntoDebil_&lt;nombre&gt;» bajo su hueso), llevados a la superficie escalable con su normal, y llevan el
    /// signo de Joel (material ANDES/SignoPuntoDebil en WeakPoints). Si falta alguno, se coloca como antes: cabeza y lomo
    /// en el punto más alto de su pieza; una pata, en el punto más exterior a media altura.</item>
    /// <item>El material del gólem usa el shader ANDES/ColosoPiedra, que lee las zonas del color de vértice que escribe el
    /// exportador.</item>
    /// </list>
    /// </summary>
    public static class ColossusGolemBuilder
    {
        const string PrefabPath = "Assets/_Project/Prefabs/Colossus/Colossus.prefab";
        const string TuningPath = "Assets/_Project/Tuning/EncounterTuning.asset";
        const string Folder = "Assets/_Project/Art/Titans/Golem";
        const string PartsFolder = Folder + "/Partes";
        const string GripModelPath = Folder + "/GolemAgarre.fbx";
        const string WeakPointPrefix = "PuntoDebil_";
        const string PlatformPrefix = "Descanso_";
        const string SmoothMaterial = "AG_Liso";
        const string StoneShader = "ANDES/ColosoPiedra";
        const string SignShader = "ANDES/SignoPuntoDebil";
        const string FloraShader = "ANDES/ColosoFlora";
        const string GrassShader = "ANDES/ColosoPasto";
        const string PlatformShader = "ANDES/DescansoPiedra";
        const string SignMaskPath = Folder + "/Textures/SignoPuntoDebil_Mascara.png";
        const string SignReliefPath = Folder + "/Textures/SignoPuntoDebil_Relieve.png";
        const float StrideMeters = 3f; // zancada de Caminar en Blender, a tamaño 1

        static readonly string[] FrontCenter = { "FrontCenterUpper", "FrontCenterLower" };

        // Direcciones en las que se busca el punto extremo de la malla de cada hueso (caras y diagonales de un cubo).
        static readonly Vector3[] GroundDirections = BuildGroundDirections();

        [MenuItem("ANDES/Coloso/Montar gólem en el prefab")]
        public static void Build() =>
            BuildInto(PrefabPath, AssetDatabase.LoadAssetAtPath<EncounterTuning>(TuningPath));

        /// <summary>
        /// Monta el gólem en <paramref name="prefabPath"/> y escribe los puntos débiles en <paramref name="tuning"/>. El
        /// menú usa el prefab y el ajuste reales; una prueba puede pasar una copia de cada uno. Devuelve el informe.
        /// </summary>
        public static string BuildInto(string prefabPath, EncounterTuning tuning)
        {
            SetupImporters();
            Material material = SetupMaterial();
            Material platformMaterial = SetupPlatformMaterial();
            Material signMaterial = SetupSignMaterial();
            Material floraMaterial = SetupFloraMaterial();
            Material grassMaterial = SetupGrassMaterial();
            var model = AssetDatabase.LoadAssetAtPath<GameObject>($"{Folder}/Golem.fbx");
            var gripModel = AssetDatabase.LoadAssetAtPath<GameObject>(GripModelPath);
            AnimationClip walk = Clip("Caminar"), shake = Clip("Sacudida"), attack = Clip("Ataque1"),
                awaken = Clip("Despertar");
            var report = new List<string>();

            GameObject root = PrefabUtility.LoadPrefabContents(prefabPath);
            try
            {
                for (int i = root.transform.childCount - 1; i >= 0; i--)
                {
                    Transform c = root.transform.GetChild(i);
                    if (c.name == "Pelvis" || c.name == "Golem") Object.DestroyImmediate(c.gameObject);
                }

                GameObject golem = Object.Instantiate(model, root.transform);
                golem.name = "Golem";
                golem.transform.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
                golem.transform.localScale = Vector3.one;
                if (golem.TryGetComponent(out Animator modelAnimator)) Object.DestroyImmediate(modelAnimator);

                Transform skeletonRoot = golem.transform.Find("Esqueleto");
                var byName = new Dictionary<string, Transform>();
                foreach (Transform t in skeletonRoot.GetComponentsInChildren<Transform>(true))
                    if (t != skeletonRoot) byName[t.name] = t;

                // Lo que se ve: la malla con pesos, entera.
                SkinnedMeshRenderer skin = golem.GetComponentInChildren<SkinnedMeshRenderer>(true);
                // Submesh 0 es la piedra («Material_0» en Blender); los demás materiales de «Coloso» son detalles que
                // brillan (hoy los ojos, material «Ojos»): llevan GolemOjos.mat.
                int submeshes = Mathf.Max(1, skin.sharedMesh.subMeshCount);
                var skinMaterials = new Material[submeshes];
                skinMaterials[0] = material;
                if (submeshes > 1)
                {
                    Material eyes = SetupEyeMaterial();
                    for (int i = 1; i < submeshes; i++) skinMaterials[i] = eyes;
                    report.Add($"ojos emisivos ({submeshes - 1} material{(submeshes > 2 ? "es" : "")} extra en Golem.fbx)");
                }
                skin.sharedMaterials = skinMaterials;
                // Flora de páramo sobre lo escalable: capas que añade ColossusFlora al arrancar.
                if (!root.TryGetComponent(out ColossusFlora flora)) flora = root.AddComponent<ColossusFlora>();
                var fso = new SerializedObject(flora);
                fso.FindProperty("flora").objectReferenceValue = floraMaterial;
                fso.FindProperty("grass").objectReferenceValue = grassMaterial;
                fso.FindProperty("skin").objectReferenceValue = skin;
                fso.ApplyModifiedPropertiesWithoutUndo();
                report.Add(floraMaterial != null ? "flora de páramo en lo escalable" : "sin shader de flora");
                skin.updateWhenOffscreen = true; // el coloso es enorme y se anima a mano: que no lo recorte la cámara
                skin.quality = SkinQuality.Bone4;

                // Lo que se toca: la capa de agarre, o la malla visible si aún no se ha exportado.
                Dictionary<string, Mesh> climbableByBone = gripModel != null
                    ? BuildGripLayer(gripModel, byName, skeletonRoot, new[] { walk, shake, attack, awaken }, report)
                    : BuildArtColliders(skin, byName, report);

                int platforms = SetupPlatforms(skeletonRoot, platformMaterial, report);
                report.Add($"plataformas: {platforms}");

                // ColossusBody: los 13 huesos en el orden de ColossusBone.
                var body = root.GetComponent<ColossusBody>();
                var so = new SerializedObject(body);
                SerializedProperty bones = so.FindProperty("bones");
                bones.arraySize = ColossusSkeleton.Count;
                for (int i = 0; i < ColossusSkeleton.Count; i++)
                    bones.GetArrayElementAtIndex(i).objectReferenceValue = byName[((ColossusBone)i).ToString()];
                so.ApplyModifiedPropertiesWithoutUndo();

                var skeleton = new List<Transform>();
                for (int i = 0; i < ColossusSkeleton.Count; i++) skeleton.Add(byName[((ColossusBone)i).ToString()]);
                foreach (string n in FrontCenter) skeleton.Add(byName[n]);
                foreach (Transform bone in skeleton)
                    if (!bone.TryGetComponent(out Climbable _)) bone.gameObject.AddComponent<Climbable>();

                GroundPoints(skin, skeleton, out Vector3[] groundPoints, out int[] groundBones);
                report.Add($"puntos de apoyo: {groundPoints.Length}");

                Animator animator = skeletonRoot.gameObject.AddComponent<Animator>();
                animator.applyRootMotion = false;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                if (!root.TryGetComponent(out ColossusClips clips)) clips = root.AddComponent<ColossusClips>();
                clips.Configure(animator, byName[nameof(ColossusBone.Pelvis)], skeleton.ToArray(), walk, shake, attack,
                    awaken, StrideMeters, groundPoints, groundBones);
                EditorUtility.SetDirty(clips);

                PlaceWeakPoints(tuning, root.transform, skeletonRoot, byName, climbableByBone, report);
                if (root.TryGetComponent(out WeakPoints weakPoints))
                {
                    var wso = new SerializedObject(weakPoints);
                    wso.FindProperty("signMaterial").objectReferenceValue = signMaterial;
                    wso.ApplyModifiedPropertiesWithoutUndo();
                    report.Add(signMaterial != null ? "signo en los puntos débiles" : "sin shader del signo: puntos greybox");
                }
                PrefabUtility.SaveAsPrefabAsset(root, prefabPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
            AssetDatabase.SaveAssets();
            string summary = $"Gólem montado en {prefabPath}. " + string.Join(" · ", report);
            Debug.Log($"[{nameof(ColossusGolemBuilder)}] {summary}");
            return summary;
        }

        static void SetupImporters()
        {
            var model = (ModelImporter)AssetImporter.GetAtPath($"{Folder}/Golem.fbx");
            // Normales suaves calculadas por Unity (Joel, 12 dic 2026): sin ellas se notaban las divisiones de la malla en
            // las curvas, y las capas del musgo se abrían en cada arista. Solo quedan duras las aristas de más de 80°.
            if (!model.isReadable || model.materialImportMode != ModelImporterMaterialImportMode.None ||
                model.importNormals != ModelImporterNormals.Calculate || !Mathf.Approximately(model.normalSmoothingAngle, 80f) ||
                model.importTangents != ModelImporterTangents.CalculateMikk)
            {
                model.isReadable = true; // para partir la malla y para los colliders; el FBX no entra en la build
                model.materialImportMode = ModelImporterMaterialImportMode.None;
                model.importNormals = ModelImporterNormals.Calculate;
                model.normalCalculationMode = ModelImporterNormalCalculationMode.AreaAndAngleWeighted;
                model.normalSmoothingAngle = 80f;
                model.importTangents = ModelImporterTangents.CalculateMikk;
                model.SaveAndReimport();
            }
            // La capa de agarre necesita los nombres de sus materiales (las zonas pintadas en Blender).
            if (AssetImporter.GetAtPath(GripModelPath) is ModelImporter grip &&
                (!grip.isReadable || grip.materialImportMode != ModelImporterMaterialImportMode.ImportStandard ||
                 grip.materialLocation != ModelImporterMaterialLocation.InPrefab || grip.importAnimation))
            {
                grip.isReadable = true;
                grip.materialImportMode = ModelImporterMaterialImportMode.ImportStandard;
                grip.materialLocation = ModelImporterMaterialLocation.InPrefab;
                grip.importAnimation = false;
                grip.SaveAndReimport();
            }
            var normal = (TextureImporter)AssetImporter.GetAtPath($"{Folder}/Golem_Normal.jpg");
            if (normal.textureType != TextureImporterType.NormalMap)
            {
                normal.textureType = TextureImporterType.NormalMap;
                normal.SaveAndReimport();
            }
            var ms = (TextureImporter)AssetImporter.GetAtPath($"{Folder}/Golem_MetallicSmoothness.png");
            if (ms.sRGBTexture)
            {
                ms.sRGBTexture = false;
                ms.SaveAndReimport();
            }
        }

        static Material SetupMaterial()
        {
            string path = $"{Folder}/Golem.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            Shader stone = Shader.Find(StoneShader);
            if (mat == null)
            {
                mat = new Material(stone != null ? stone : Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(mat, path);
            }
            // Los números del shader (musgo, ranuras, calidez) se quedan como los deje Joel en el material: aquí solo se
            // cambia el shader y se ponen las texturas.
            if (stone != null && mat.shader != stone) mat.shader = stone;
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{Folder}/Golem_BaseColor.jpg"));
            mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{Folder}/Golem_Normal.jpg"));
            if (stone == null)
            {
                mat.SetColor("_BaseColor", Color.white);
                mat.EnableKeyword("_NORMALMAP");
                mat.SetTexture("_MetallicGlossMap",
                    AssetDatabase.LoadAssetAtPath<Texture2D>($"{Folder}/Golem_MetallicSmoothness.png"));
                mat.EnableKeyword("_METALLICSPECGLOSSMAP");
                mat.SetFloat("_Smoothness", 0.8f);
                mat.SetFloat("_Cull", 0f); // dos caras: el modelo de IA aún tiene caras al revés
            }
            mat.doubleSidedGI = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // Flora de páramo de lo escalable (ANDES/ColosoFlora). Los números se quedan como los deje Joel.
        static Material SetupFloraMaterial()
        {
            Shader shader = Shader.Find(FloraShader);
            if (shader == null) return null;
            string path = $"{Folder}/GolemFlora.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            if (mat.shader != shader) mat.shader = shader;
            mat.enableInstancing = false;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // Pasto de páramo (ANDES/ColosoPasto): hojas a manchas. Los números se quedan como los deje Joel.
        static Material SetupGrassMaterial()
        {
            Shader shader = Shader.Find(GrassShader);
            if (shader == null) return null;
            string path = $"{Folder}/GolemPasto.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            if (mat.shader != shader) mat.shader = shader;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // Signo de Joel para los puntos débiles (GDD 4.4, ADR-019).
        static Material SetupSignMaterial()
        {
            Shader shader = Shader.Find(SignShader);
            if (shader == null) return null;
            foreach (string tex in new[] { SignMaskPath, SignReliefPath })
            {
                if (AssetImporter.GetAtPath(tex) is not TextureImporter ti) return null;
                if (ti.sRGBTexture || ti.wrapMode != TextureWrapMode.Clamp)
                {
                    ti.sRGBTexture = false; // datos, no color
                    ti.wrapMode = TextureWrapMode.Clamp;
                    ti.SaveAndReimport();
                }
            }
            string path = $"{Folder}/SignoPuntoDebil.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            if (mat.shader != shader) mat.shader = shader;
            mat.SetTexture("_MaskMap", AssetDatabase.LoadAssetAtPath<Texture2D>(SignMaskPath));
            mat.SetTexture("_ReliefMap", AssetDatabase.LoadAssetAtPath<Texture2D>(SignReliefPath));
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // Ojos: emisión simple, cian como el material «Ojos» de Blender (Emission, fuerza 0,8), que el FBX no lleva. Por
        // encima de 1 para que lo recoja el Bloom del volumen (umbral 1). Se crea una vez: sus números son de Joel.
        static Material SetupEyeMaterial()
        {
            string path = $"{Folder}/GolemOjos.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat != null) return mat;
            mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            mat.SetColor("_BaseColor", new Color(0.02f, 0.25f, 0.4f));
            mat.SetFloat("_Smoothness", 0.6f);
            mat.EnableKeyword("_EMISSION");
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            mat.SetColor("_EmissionColor", new Color(0.1f, 0.78f, 1f) * 3f);
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        // Piedra de las plataformas: en Blender llevan el material procedural «AG_Piedra_Descanso», que el FBX no
        // transporta (solo lleva texturas de imagen); ANDES/DescansoPiedra lo copia con los mismos números. Solo se
        // pone el shader: los números de Descanso.mat son de Joel y no se tocan.
        static Material SetupPlatformMaterial()
        {
            string path = $"{Folder}/Descanso.mat";
            Shader shader = Shader.Find(PlatformShader) ?? Shader.Find("Universal Render Pipeline/Lit");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (mat.shader != shader)
            {
                mat.shader = shader;
                // Quita los colores del Lit de antes: con ellos el material guardaría números que el shader no usa.
                var fresh = new Material(shader);
                mat.CopyPropertiesFromMaterial(fresh);
                Object.DestroyImmediate(fresh);
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static AnimationClip Clip(string name)
        {
            foreach (Object o in AssetDatabase.LoadAllAssetsAtPath($"{Folder}/Golem@{name}.fbx"))
                if (o is AnimationClip c && !c.name.StartsWith("__preview")) return c;
            throw new FileNotFoundException($"Falta el clip {name} en {Folder}.");
        }

        // Capa de agarre: un «Agarre» y un «Liso» por hueso. Devuelve la malla escalable de cada hueso (por nombre).
        static Dictionary<string, Mesh> BuildGripLayer(GameObject gripModel, Dictionary<string, Transform> byName,
            Transform animRoot, AnimationClip[] clips, List<string> report)
        {
            GameObject temp = Object.Instantiate(gripModel);
            try
            {
                SkinnedMeshRenderer grip = temp.GetComponentInChildren<SkinnedMeshRenderer>(true);
                if (grip == null) throw new FileNotFoundException($"{GripModelPath} no trae la malla de agarre con pesos.");
                Material[] mats = grip.sharedMaterials;
                System.Func<int, int> zoneOf =
                    sub => sub < mats.Length && mats[sub] != null && mats[sub].name.StartsWith(SmoothMaterial) ? 1 : 0;

                // Ancho del faldón de cada costura, según lo que se abre en los clips.
                var seams = new Seams(grip.sharedMesh, zoneOf);
                Dictionary<(int a, int b), float> gaps =
                    MeasureSeamGaps(seams, grip, animRoot, byName, clips, out bool sampled);
                var widths = new Dictionary<(int a, int b), float>();
                float worstLeft = 0f;
                string worstPair = "";
                foreach (KeyValuePair<(int a, int b), float> kv in gaps)
                {
                    float width = sampled ? kv.Value * SkirtFactor + SkirtMargin : 0.6f;
                    widths[kv.Key] = Mathf.Min(width, SkirtMax);
                    float left = kv.Value - widths[kv.Key];
                    if (left > worstLeft)
                    {
                        worstLeft = left;
                        worstPair = $"{grip.bones[kv.Key.a].name}–{grip.bones[kv.Key.b].name}";
                    }
                }
                if (!sampled)
                    Debug.LogWarning($"[{nameof(ColossusGolemBuilder)}] No pude muestrear los clips: faldones de 0,6 m.");
                report.Add(worstLeft > 0f
                    ? $"costuras: la de {worstPair} se abre {worstLeft:0.00} m más que su faldón en algún clip"
                    : "costuras: todas tapadas en los 4 clips");
                Dictionary<(string bone, int zone), Mesh> parts = Split(grip, "Agarre", zoneOf, seams, widths, report);

                var climbable = new Dictionary<string, Mesh>();
                int[] faces = new int[2];
                foreach (KeyValuePair<(string bone, int zone), Mesh> kv in parts)
                {
                    if (!byName.TryGetValue(kv.Key.bone, out Transform bone)) continue;
                    bool smooth = kv.Key.zone == 1;
                    var piece = new GameObject(smooth ? "Liso" : "Agarre");
                    piece.transform.SetParent(bone, false);
                    piece.AddComponent<MeshCollider>().sharedMesh = kv.Value;
                    if (smooth) piece.AddComponent<SmoothSurface>();
                    else climbable[kv.Key.bone] = kv.Value;
                    faces[kv.Key.zone] += kv.Value.triangles.Length / 3;
                }
                report.Add($"capa de agarre: {faces[0]} caras escalables, {faces[1]} lisas");
                return climbable;
            }
            finally
            {
                Object.DestroyImmediate(temp);
            }
        }

        // Sin capa de agarre: choque con la malla visible partida por hueso, todo escalable (como antes de ADR-029).
        static Dictionary<string, Mesh> BuildArtColliders(SkinnedMeshRenderer skin, Dictionary<string, Transform> byName,
            List<string> report)
        {
            var climbable = new Dictionary<string, Mesh>();
            foreach (KeyValuePair<(string bone, int zone), Mesh> kv in Split(skin, "Golem", _ => 0))
            {
                var piece = new GameObject("Choque");
                piece.transform.SetParent(byName[kv.Key.bone], false);
                piece.AddComponent<MeshCollider>().sharedMesh = kv.Value;
                climbable[kv.Key.bone] = kv.Value;
            }
            report.Add($"sin {GripModelPath}: todo el coloso es escalable");
            Debug.LogWarning($"[{nameof(ColossusGolemBuilder)}] Falta {GripModelPath}: exporta la capa de agarre desde " +
                             "Blender para tener zonas lisas.");
            return climbable;
        }

        static int SetupPlatforms(Transform skeletonRoot, Material material, List<string> report)
        {
            int count = 0;
            foreach (Transform t in skeletonRoot.GetComponentsInChildren<Transform>(true))
            {
                if (!t.name.StartsWith(PlatformPrefix) || !t.TryGetComponent(out MeshFilter filter)) continue;
                if (t.TryGetComponent(out MeshRenderer r)) r.sharedMaterial = material;
                if (!t.TryGetComponent(out MeshCollider c)) c = t.gameObject.AddComponent<MeshCollider>();
                c.sharedMesh = filter.sharedMesh;
                count++;
            }
            if (count == 0)
                report.Add("ninguna plataforma «Descanso_*» en Golem.fbx: vuelve a exportar desde Blender");
            return count;
        }

        // Triángulos de una malla con pesos, con su hueso (el que mueve a la mayoría de sus vértices: los pesos son casi
        // rígidos) y su zona (la de su submalla), y las costuras entre huesos con los vértices soldados por posición (el
        // FBX duplica vértices en las costuras de UV).
        sealed class Seams
        {
            public int[] Tris;      // 3 índices de vértice por triángulo
            public int[] Bone;      // hueso de cada triángulo (índice en skin.bones)
            public int[] Zone;      // zona de cada triángulo
            public int[] Weld;      // vértice soldado de cada vértice
            public Vector3[] WeldPos;
            public List<(int to, float len)>[] Edges; // aristas entre vértices soldados
            public Dictionary<(int a, int b), List<int>> ByPair = new(); // costura (a < b) → vértices soldados

            public Seams(Mesh mesh, System.Func<int, int> zoneOfSubmesh)
            {
                Vector3[] v = mesh.vertices;
                BoneWeight[] w = mesh.boneWeights;
                var tris = new List<int>();
                var bone = new List<int>();
                var zone = new List<int>();
                for (int sub = 0; sub < mesh.subMeshCount; sub++)
                {
                    int z = zoneOfSubmesh(sub);
                    int[] t = mesh.GetTriangles(sub);
                    for (int i = 0; i < t.Length; i += 3)
                    {
                        int a = w[t[i]].boneIndex0, b = w[t[i + 1]].boneIndex0, c = w[t[i + 2]].boneIndex0;
                        tris.Add(t[i]);
                        tris.Add(t[i + 1]);
                        tris.Add(t[i + 2]);
                        bone.Add(b == c ? b : a);
                        zone.Add(z);
                    }
                }
                Tris = tris.ToArray();
                Bone = bone.ToArray();
                Zone = zone.ToArray();

                Weld = new int[v.Length];
                var byPos = new Dictionary<Vector3Int, int>();
                var pos = new List<Vector3>();
                for (int i = 0; i < v.Length; i++)
                {
                    var key = Vector3Int.RoundToInt(v[i] * 10000f);
                    if (!byPos.TryGetValue(key, out int id)) { id = byPos[key] = pos.Count; pos.Add(v[i]); }
                    Weld[i] = id;
                }
                WeldPos = pos.ToArray();

                Edges = new List<(int, float)>[WeldPos.Length];
                for (int i = 0; i < Edges.Length; i++) Edges[i] = new List<(int, float)>(6);
                var bonesAt = new HashSet<int>[WeldPos.Length];
                for (int t = 0; t < Bone.Length; t++)
                    for (int k = 0; k < 3; k++)
                    {
                        int p = Weld[Tris[t * 3 + k]], q = Weld[Tris[t * 3 + (k + 1) % 3]];
                        if (!Edges[p].Exists(e => e.to == q))
                        {
                            float len = Vector3.Distance(WeldPos[p], WeldPos[q]);
                            Edges[p].Add((q, len));
                            Edges[q].Add((p, len));
                        }
                        (bonesAt[p] ??= new HashSet<int>()).Add(Bone[t]);
                    }
                for (int p = 0; p < bonesAt.Length; p++)
                {
                    if (bonesAt[p] == null || bonesAt[p].Count < 2) continue;
                    foreach (int a in bonesAt[p])
                    foreach (int b in bonesAt[p])
                        if (a < b)
                        {
                            if (!ByPair.TryGetValue((a, b), out List<int> list)) ByPair[(a, b)] = list = new List<int>();
                            list.Add(p);
                        }
                }
            }

            // Distancia por la superficie desde los vértices dados (Dijkstra), hasta un radio.
            public float[] DistanceFrom(List<int> sources, float radius)
            {
                var d = new float[WeldPos.Length];
                for (int i = 0; i < d.Length; i++) d[i] = float.PositiveInfinity;
                var open = new SortedSet<(float d, int v)>();
                foreach (int s in sources) { d[s] = 0f; open.Add((0f, s)); }
                while (open.Count > 0)
                {
                    (float du, int u) = open.Min;
                    open.Remove(open.Min);
                    if (du > d[u]) continue;
                    foreach ((int to, float len) in Edges[u])
                    {
                        float nd = du + len;
                        if (nd >= d[to] || nd > radius) continue;
                        if (!float.IsPositiveInfinity(d[to])) open.Remove((d[to], to));
                        d[to] = nd;
                        open.Add((nd, to));
                    }
                }
                return d;
            }
        }

        // Faldones (Joel, 12 dic 2026: en lo alto del lomo se caía dentro de la malla). Cada pieza de choque es rígida con
        // su hueso; cuando dos huesos vecinos giran, su costura se abre (entre Chest y Spine, unos 0,56 m de Blender en
        // todos los clips). Cada pieza se alarga por la superficie del vecino lo que se abre esa costura en los clips, más
        // un margen, para que siempre se solapen. El faldón es la superficie de reposo del vecino, así que en reposo
        // coincide con ella y, al girar, queda entre las dos piezas, cerca de la piel visible, que se dobla.
        const float SkirtFactor = 1.25f;     // ancho = apertura máxima × factor + margen (m de Blender, a tamaño 1)
        const float SkirtMargin = 0.08f;
        const float SkirtMax = 1.2f;         // tope: más ancho dejaría superficies fantasma en uniones muy giradas
        const float SkirtSampleStep = 1f / 15f;

        // Apertura máxima de cada costura en los clips: un vértice de la costura, movido por cada uno de sus huesos.
        static Dictionary<(int a, int b), float> MeasureSeamGaps(Seams seams, SkinnedMeshRenderer skin,
            Transform animRoot, Dictionary<string, Transform> byName, AnimationClip[] clips, out bool sampled)
        {
            Matrix4x4[] bind = skin.sharedMesh.bindposes;
            var bones = new Transform[skin.bones.Length];
            for (int i = 0; i < bones.Length; i++) byName.TryGetValue(skin.bones[i].name, out bones[i]);
            var saved = new List<(Transform t, Vector3 p, Quaternion r, Vector3 s)>();
            foreach (Transform t in animRoot.GetComponentsInChildren<Transform>(true))
                saved.Add((t, t.localPosition, t.localRotation, t.localScale));

            var gaps = new Dictionary<(int a, int b), float>();
            foreach ((int a, int b) pair in seams.ByPair.Keys) gaps[pair] = 0f;
            sampled = false;
            try
            {
                var skinMat = new Matrix4x4[bones.Length];
                foreach (AnimationClip clip in clips)
                {
                    if (clip == null) continue;
                    for (float time = 0f; time <= clip.length + 1e-4f; time += SkirtSampleStep)
                    {
                        clip.SampleAnimation(animRoot.gameObject, time);
                        for (int i = 0; i < bones.Length; i++)
                            if (bones[i] != null) skinMat[i] = bones[i].localToWorldMatrix * bind[i];
                        foreach (KeyValuePair<(int a, int b), List<int>> kv in seams.ByPair)
                        {
                            if (bones[kv.Key.a] == null || bones[kv.Key.b] == null) continue;
                            float g = gaps[kv.Key];
                            foreach (int p in kv.Value)
                            {
                                Vector3 v = seams.WeldPos[p];
                                g = Mathf.Max(g, Vector3.Distance(skinMat[kv.Key.a].MultiplyPoint3x4(v),
                                    skinMat[kv.Key.b].MultiplyPoint3x4(v)));
                            }
                            gaps[kv.Key] = g;
                        }
                    }
                }
                foreach (float g in gaps.Values) sampled |= g > 1e-3f;
            }
            finally
            {
                foreach ((Transform t, Vector3 p, Quaternion r, Vector3 s) in saved)
                {
                    t.localPosition = p;
                    t.localRotation = r;
                    t.localScale = s;
                }
            }
            return gaps;
        }

        // Cada triángulo va a su hueso y a su zona; los vértices pasan al espacio local de ese hueso con su bindpose. Con
        // skirtWidth, cada pieza suma los triángulos del vecino que quedan a ese ancho de la costura. Solo para colliders.
        static Dictionary<(string bone, int zone), Mesh> Split(SkinnedMeshRenderer skin, string prefix,
            System.Func<int, int> zoneOfSubmesh, Seams seams = null, Dictionary<(int a, int b), float> skirtWidth = null,
            List<string> report = null)
        {
            Mesh mesh = skin.sharedMesh;
            Vector3[] v = mesh.vertices;
            Matrix4x4[] bind = mesh.bindposes;
            seams ??= new Seams(mesh, zoneOfSubmesh);
            var groups = new Dictionary<(int bone, int zone), List<int>>();
            var members = new Dictionary<(int bone, int zone), HashSet<int>>();
            void Add(int bone, int zone, int tri)
            {
                if (!members.TryGetValue((bone, zone), out HashSet<int> set))
                {
                    members[(bone, zone)] = set = new HashSet<int>();
                    groups[(bone, zone)] = new List<int>();
                }
                if (!set.Add(tri)) return;
                List<int> list = groups[(bone, zone)];
                list.Add(seams.Tris[tri * 3]);
                list.Add(seams.Tris[tri * 3 + 1]);
                list.Add(seams.Tris[tri * 3 + 2]);
            }
            for (int t = 0; t < seams.Bone.Length; t++) Add(seams.Bone[t], seams.Zone[t], t);

            if (skirtWidth != null)
            {
                int extra = 0;
                foreach (KeyValuePair<(int a, int b), List<int>> kv in seams.ByPair)
                {
                    if (!skirtWidth.TryGetValue(kv.Key, out float width) || width <= 0f) continue;
                    float[] d = seams.DistanceFrom(kv.Value, width);
                    for (int t = 0; t < seams.Bone.Length; t++)
                    {
                        int owner = seams.Bone[t];
                        if (owner != kv.Key.a && owner != kv.Key.b) continue;
                        bool near = true;
                        for (int k = 0; k < 3 && near; k++) near = d[seams.Weld[seams.Tris[t * 3 + k]]] <= width;
                        if (!near) continue;
                        int other = owner == kv.Key.a ? kv.Key.b : kv.Key.a;
                        int before = members.TryGetValue((other, seams.Zone[t]), out HashSet<int> s) ? s.Count : 0;
                        Add(other, seams.Zone[t], t);
                        if (members[(other, seams.Zone[t])].Count > before) extra++;
                    }
                }
                report?.Add($"faldones entre piezas: {extra} caras de solape");
            }

            if (!AssetDatabase.IsValidFolder(PartsFolder)) AssetDatabase.CreateFolder(Folder, "Partes");
            var result = new Dictionary<(string bone, int zone), Mesh>();
            foreach (KeyValuePair<(int bone, int zone), List<int>> kv in groups)
            {
                Matrix4x4 m = bind[kv.Key.bone];
                var remap = new Dictionary<int, int>();
                var pv = new List<Vector3>();
                var pi = new List<int>(kv.Value.Count);
                foreach (int i in kv.Value)
                {
                    if (!remap.TryGetValue(i, out int j))
                    {
                        j = remap[i] = pv.Count;
                        pv.Add(m.MultiplyPoint3x4(v[i]));
                    }
                    pi.Add(j);
                }

                string boneName = skin.bones[kv.Key.bone].name;
                var part = new Mesh { name = $"{prefix}_{boneName}" + (kv.Key.zone == 1 ? "_Liso" : "") };
                if (pv.Count > 65535) part.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                part.SetVertices(pv);
                part.SetTriangles(pi, 0);
                part.RecalculateNormals();
                part.RecalculateBounds();

                string path = $"{PartsFolder}/{part.name}.asset";
                var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                if (existing == null) AssetDatabase.CreateAsset(part, path);
                else
                {
                    EditorUtility.CopySerialized(part, existing);
                    part = existing;
                }
                result[(boneName, kv.Key.zone)] = part;
            }
            return result;
        }

        static Vector3[] BuildGroundDirections()
        {
            var dirs = new List<Vector3>();
            for (int x = -1; x <= 1; x++)
            for (int y = -1; y <= 1; y++)
            for (int z = -1; z <= 1; z++)
                if (x != 0 || y != 0 || z != 0) dirs.Add(new Vector3(x, y, z).normalized);
            return dirs.ToArray();
        }

        // Puntos de apoyo: por cada hueso, los vértices de la malla visible más extremos en 26 direcciones de su espacio
        // local, a tamaño 1. Bastan para saber qué toca el suelo en cualquier pose (suelas de pie, vientre tumbado).
        static void GroundPoints(SkinnedMeshRenderer skin, List<Transform> skeleton, out Vector3[] points,
            out int[] boneIndices)
        {
            Mesh mesh = skin.sharedMesh;
            Vector3[] v = mesh.vertices;
            BoneWeight[] w = mesh.boneWeights;
            Matrix4x4[] bind = mesh.bindposes;
            var pointList = new List<Vector3>();
            var boneList = new List<int>();
            for (int b = 0; b < skin.bones.Length; b++)
            {
                int index = skeleton.IndexOf(skin.bones[b]);
                if (index < 0) continue;
                var best = new int[GroundDirections.Length];
                var score = new float[GroundDirections.Length];
                for (int d = 0; d < best.Length; d++)
                {
                    best[d] = -1;
                    score[d] = float.MinValue;
                }
                for (int i = 0; i < v.Length; i++)
                {
                    if (w[i].boneIndex0 != b) continue;
                    Vector3 local = bind[b].MultiplyPoint3x4(v[i]);
                    for (int d = 0; d < best.Length; d++)
                    {
                        float s = Vector3.Dot(local, GroundDirections[d]);
                        if (s > score[d])
                        {
                            score[d] = s;
                            best[d] = i;
                        }
                    }
                }
                var seen = new HashSet<int>();
                foreach (int i in best)
                {
                    if (i < 0 || !seen.Add(i)) continue;
                    pointList.Add(bind[b].MultiplyPoint3x4(v[i]));
                    boneList.Add(index);
                }
            }
            points = pointList.ToArray();
            boneIndices = boneList.ToArray();
        }

        // Centros a tamaño 1 en el espacio del hueso (WeakPoints los multiplica por el tamaño).
        static void PlaceWeakPoints(EncounterTuning tuning, Transform root, Transform skeletonRoot,
            Dictionary<string, Transform> byName, Dictionary<string, Mesh> meshByBone, List<string> report)
        {
            if (tuning == null || tuning.points == null) return;

            // Empties de Blender: «PuntoDebil_<nombre>» bajo su hueso. Se leen y se quitan del prefab.
            var markers = new Dictionary<string, Transform>();
            foreach (Transform t in skeletonRoot.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith(WeakPointPrefix)) markers[t.name.Substring(WeakPointPrefix.Length)] = t;

            for (int p = 0; p < tuning.points.Length; p++)
            {
                if (markers.TryGetValue(tuning.points[p].name, out Transform marker) && OwnerBone(marker, out ColossusBone owner))
                {
                    Transform bone = byName[owner.ToString()];
                    Vector3 local = bone.InverseTransformPoint(marker.position);
                    tuning.points[p].bone = owner;
                    tuning.points[p].center = local;
                    tuning.points[p].normal = Vector3.zero;
                    // Sobre la superficie escalable de su hueso, con su normal: ahí se tumba el signo.
                    if (meshByBone.TryGetValue(owner.ToString(), out Mesh grip) &&
                        ClosestOnMesh(grip, local, out Vector3 onSurface, out Vector3 normal))
                    {
                        tuning.points[p].center = onSurface;
                        tuning.points[p].normal = normal;
                        report.Add($"{tuning.points[p].name}: {owner} (de Blender, a {(local - onSurface).magnitude:0.00} " +
                                   "de la superficie a tamaño 1)");
                    }
                    else report.Add($"{tuning.points[p].name}: {owner} (de Blender, sin superficie para el signo)");
                    continue;
                }
                PlaceFromMesh(root, byName, meshByBone, ref tuning.points[p]);
                report.Add($"{tuning.points[p].name}: {tuning.points[p].bone} (sin empty PD_{tuning.points[p].name})");
            }
            foreach (Transform marker in markers.Values) Object.DestroyImmediate(marker.gameObject);
            EditorUtility.SetDirty(tuning);
        }

        // Primer hueso de ColossusBone por encima del empty (los FrontCenter no son puntos de agarre propios).
        static bool OwnerBone(Transform marker, out ColossusBone bone)
        {
            for (Transform t = marker.parent; t != null; t = t.parent)
                if (System.Enum.TryParse(t.name, out bone))
                    return true;
            bone = default;
            return false;
        }

        // La cara del MeshCollider define el exterior aunque el marcador de Blender esté dentro de la piedra.
        static bool ClosestOnMesh(Mesh mesh, Vector3 p, out Vector3 closest, out Vector3 normal)
        {
            Vector3[] v = mesh.vertices;
            int[] t = mesh.triangles;
            closest = p;
            normal = Vector3.up;
            float best = float.MaxValue;
            for (int i = 0; i < t.Length; i += 3)
            {
                Vector3 a = v[t[i]], b = v[t[i + 1]], c = v[t[i + 2]];
                Vector3 q = ClosestOnTriangle(p, a, b, c);
                float d = (q - p).sqrMagnitude;
                if (d >= best) continue;
                Vector3 n = Vector3.Cross(b - a, c - a);
                if (n.sqrMagnitude < 1e-12f) continue;
                best = d;
                closest = q;
                normal = n.normalized;
            }
            if (best == float.MaxValue) return false;
            return true;
        }

        // Ericson, Real-Time Collision Detection, 5.1.5.
        static Vector3 ClosestOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 ab = b - a, ac = c - a, ap = p - a;
            float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f) return a;
            Vector3 bp = p - b;
            float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3) return b;
            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f) return a + ab * (d1 / (d1 - d3));
            Vector3 cp = p - c;
            float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6) return c;
            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f) return a + ac * (d2 / (d2 - d6));
            float va = d3 * d6 - d5 * d4;
            if (va <= 0f && d4 - d3 >= 0f && d5 - d6 >= 0f) return b + (c - b) * ((d4 - d3) / (d4 - d3 + d5 - d6));
            float denom = 1f / (va + vb + vc);
            return a + ab * (vb * denom) + ac * (vc * denom);
        }

        static void PlaceFromMesh(Transform root, Dictionary<string, Transform> byName, Dictionary<string, Mesh> meshByBone,
            ref WeakPointDefinition point)
        {
            string boneName = point.bone.ToString();
            if (!meshByBone.TryGetValue(boneName, out Mesh mesh)) return;
            Transform bone = byName[boneName];
            Vector3[] local = mesh.vertices;
            var world = new Vector3[local.Length];
            float minY = float.MaxValue, maxY = float.MinValue;
            for (int i = 0; i < local.Length; i++)
            {
                world[i] = root.InverseTransformPoint(bone.TransformPoint(local[i]));
                minY = Mathf.Min(minY, world[i].y);
                maxY = Mathf.Max(maxY, world[i].y);
            }

            bool leg = boneName.Contains("Upper") || boneName.Contains("Lower");
            float side = Mathf.Sign(root.InverseTransformPoint(bone.position).x);
            int best = -1;
            float bestScore = float.MinValue;
            for (int i = 0; i < world.Length; i++)
            {
                float score;
                if (leg)
                {
                    float h = (world[i].y - minY) / Mathf.Max(0.01f, maxY - minY);
                    if (h < 0.35f || h > 0.65f) continue;
                    score = side * world[i].x;
                }
                else score = world[i].y;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = i;
                }
            }
            if (best >= 0) point.center = local[best];
        }
    }
}
