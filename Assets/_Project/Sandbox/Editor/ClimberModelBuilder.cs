using System;
using System.Collections.Generic;
using System.Linq;
using ANDES.Player;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ANDES.Sandbox
{
    /// <summary>
    /// Menú ANDES › Animación › Montar escalador nuevo: importa <c>Escalador.fbx</c> como Humanoid, crea su material, sus
    /// ajustes y <c>ClimberNuevo.prefab</c>, una variante de <c>Climber.prefab</c> con el modelo cambiado. El prefab del
    /// cuy y sus ajustes no se tocan. Se puede repetir después de reexportar: conserva los ajustes ya creados.
    /// </summary>
    static class ClimberModelBuilder
    {
        public const string VariantPath = "Assets/_Project/Prefabs/Player/ClimberNuevo.prefab";
        const string BasePath = "Assets/_Project/Prefabs/Player/Climber.prefab";
        const string Folder = "Assets/_Project/Art/Escalador";
        const string ModelPath = Folder + "/Escalador.fbx";
        const string MaterialPath = Folder + "/M_Escalador.mat";
        const string TuningFolder = "Assets/_Project/Tuning";

        // Hueso Humanoid → hueso del modelo. {0} = .L o .R.
        static readonly (string human, string bone)[] Centre =
        {
            ("Hips", "Hips"), ("Spine", "Spine"), ("Chest", "Chest"), ("Neck", "Neck"), ("Head", "Head"),
        };

        static readonly (string human, string bone)[] Sides =
        {
            ("Shoulder", "Shoulder"), ("UpperArm", "UpperArm"), ("LowerArm", "LowerArm"), ("Hand", "Hand"),
            ("UpperLeg", "UpperLeg"), ("LowerLeg", "LowerLeg"), ("Foot", "Foot"), ("Toes", "Toes"),
            (" Thumb Proximal", "Thumb1"), (" Thumb Intermediate", "Thumb2"),
            (" Middle Proximal", "Fingers1"), (" Middle Intermediate", "Fingers2"),
        };

        [MenuItem("ANDES/Animación/Montar escalador nuevo")]
        static void Build()
        {
            var basePrefab = AssetDatabase.LoadAssetAtPath<GameObject>(BasePath);
            if (basePrefab == null || AssetImporter.GetAtPath(ModelPath) is not ModelImporter importer)
            {
                Debug.LogError($"[Animación] Falta {BasePath} o {ModelPath}. Si el FBX pesa menos de 1 KB, ejecuta git lfs pull.");
                return;
            }

            Material material = BuildMaterial();
            if (!ImportHumanoid(importer, material)) return;

            var visual = Tuning<ClimberVisualTuning>("ClimberVisualTuning", t =>
            {
                // Brazo de 0,41 m (el cuy, 0,47): la mano llega más abajo y la brazada es más corta.
                t.handHeight = 1.27f;
                t.strideLength = 0.6f;
            });
            // La tela libre: base del poncho con forma, que es el que lleva la variante, y con lo que se compara.
            Tuning<ClimberCapeTuning>("ClimberCapeTuning", t =>
            {
                // Radios medidos en el modelo: en reposo ningún hueso del poncho queda dentro. No lleva mochila.
                t.capsules = new CapeCapsule[]
                {
                    new(HumanBodyBones.Hips, HumanBodyBones.Neck, 0.13f),
                    new(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, 0.06f),
                    new(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, 0.06f),
                    new(HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, 0.05f),
                    new(HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, 0.05f),
                    new(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, 0.1f),
                    new(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, 0.1f),
                };
                t.boxes = Array.Empty<CapeBox>();
            });

            if (!BuildVariant(basePrefab, visual, ClimberClipsBuilder.LoadOrCreateShapedCape())) return;
            ClimberClipsBuilder.Reconnect();
            Debug.Log($"[Animación] Escalador nuevo montado en {VariantPath}. La escena de pruebas nueva lo usará.");
        }

        /// <summary>Vuelve a importar el modelo y su Avatar tras reexportarlo, sin tocar la variante ni los ajustes.</summary>
        public static bool ReimportModel()
        {
            if (AssetImporter.GetAtPath(ModelPath) is ModelImporter importer) return ImportHumanoid(importer, BuildMaterial());
            Debug.LogError($"[Animación] Falta {ModelPath}.");
            return false;
        }

        /// <summary>
        /// La punta del pie queda por delante del tobillo (+Z) o, si el pie está apoyado en una pared de detrás, la pierna
        /// izquierda a la izquierda (−X). Si no, el personaje andaría de espaldas.
        /// </summary>
        public static bool FacesForward(string path)
        {
            Transform[] bones = AssetDatabase.LoadAssetAtPath<GameObject>(path).GetComponentsInChildren<Transform>(true);
            Transform foot = bones.FirstOrDefault(t => t.name == "Foot.L"), toes = bones.FirstOrDefault(t => t.name == "Toes.L");
            if (foot != null && toes != null && toes.position.z > foot.position.z) return true;
            Transform left = bones.FirstOrDefault(t => t.name == "UpperLeg.L"), right = bones.FirstOrDefault(t => t.name == "UpperLeg.R");
            if (left != null && right != null && left.position.x < right.position.x) return true;
            Debug.LogError($"[Animación] {path} mira hacia atrás: reexpórtalo sin girar el esqueleto.");
            return false;
        }

        static Material BuildMaterial()
        {
            SetTexture("Escalador_Normal", TextureImporterType.NormalMap, false);
            SetTexture("Escalador_MetallicSmoothness", TextureImporterType.Default, false);
            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (material != null) return material;
            material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            material.SetTexture("_BaseMap", Texture("Escalador_BaseColor"));
            material.SetTexture("_BumpMap", Texture("Escalador_Normal"));
            material.SetTexture("_MetallicGlossMap", Texture("Escalador_MetallicSmoothness"));
            material.SetFloat("_Smoothness", 1f);
            material.EnableKeyword("_NORMALMAP");
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
            // Dos caras: al ondear se ve el poncho por dentro.
            material.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
            material.doubleSidedGI = true;
            AssetDatabase.CreateAsset(material, MaterialPath);
            return material;
        }

        static Texture2D Texture(string name) =>
            AssetDatabase.LoadAssetAtPath<Texture2D>($"{Folder}/Textures/{name}.png");

        static void SetTexture(string name, TextureImporterType type, bool sRGB)
        {
            if (AssetImporter.GetAtPath($"{Folder}/Textures/{name}.png") is not TextureImporter texture) return;
            if (texture.textureType == type && texture.sRGBTexture == sRGB) return;
            texture.textureType = type;
            texture.sRGBTexture = sRGB;
            texture.SaveAndReimport();
        }

        static bool ImportHumanoid(ModelImporter importer, Material material)
        {
            importer.globalScale = 1f;   // el .blend ya está en metros: 1,8 m con gorro
            importer.bakeAxisConversion = false;   // activarlo gira el modelo 180° (el cuy sí lo usa)
            importer.importAnimation = false;
            importer.importCameras = importer.importLights = false;
            importer.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), "M_Escalador"), material);
            // Primero sin Avatar, para leer los huesos con la pose del FBX.
            importer.animationType = ModelImporterAnimationType.Generic;
            importer.SaveAndReimport();

            GameObject model = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath));
            model.hideFlags = HideFlags.HideAndDontSave;
            model.name = System.IO.Path.GetFileNameWithoutExtension(ModelPath);
            try
            {
                HumanDescription description = importer.humanDescription;
                if (!Describe(model, ref description)) return false;
                importer.animationType = ModelImporterAnimationType.Human;
                importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                importer.humanDescription = description;
                importer.SaveAndReimport();
            }
            finally
            {
                Object.DestroyImmediate(model);
            }

            var avatar = AssetDatabase.LoadAllAssetsAtPath(ModelPath).OfType<Avatar>().FirstOrDefault();
            if (avatar != null && avatar.isValid && avatar.isHuman) return FacesForward(ModelPath);
            Debug.LogError("[Animación] El Avatar de Escalador.fbx no es un Humanoid válido: revisa Rig › Configure.");
            return false;
        }

        // El modelo está en reposo con los brazos abajo (así cae el poncho); el Avatar necesita la pose en T.
        static bool Describe(GameObject model, ref HumanDescription description)
        {
            var bones = new Dictionary<string, Transform>();
            foreach (Transform t in model.GetComponentsInChildren<Transform>(true)) bones[t.name] = t;

            var human = new List<HumanBone>();
            bool complete = true;
            void Map(string humanName, string bone)
            {
                if (!bones.ContainsKey(bone))
                {
                    Debug.LogError($"[Animación] Al modelo le falta el hueso {bone}.");
                    complete = false;
                }
                human.Add(new HumanBone
                    { humanName = humanName, boneName = bone, limit = new HumanLimit { useDefaultValues = true } });
            }
            foreach ((string h, string b) in Centre) Map(h, b);
            foreach ((string h, string b) in Sides)
            {
                Map("Left" + h, b + ".L");
                Map("Right" + h, b + ".R");
            }
            if (!complete) return false;

            void Point(string bone, string child, Vector3 direction)
            {
                Transform from = bones[bone];
                from.rotation = Quaternion.FromToRotation(bones[child].position - from.position, direction) * from.rotation;
            }
            foreach (string side in new[] { ".L", ".R" })
            {
                Vector3 outward = Vector3.right * Mathf.Sign(bones["UpperArm" + side].position.x);
                Point("UpperArm" + side, "LowerArm" + side, outward);
                Point("LowerArm" + side, "Hand" + side, outward);
                Point("Hand" + side, "Fingers1" + side, outward);
                Point("Fingers1" + side, "Fingers2" + side, outward);
                Point("UpperLeg" + side, "LowerLeg" + side, Vector3.down);
                Point("LowerLeg" + side, "Foot" + side, Vector3.down);
            }

            description.human = human.ToArray();
            description.skeleton = model.GetComponentsInChildren<Transform>(true).Select(t => new SkeletonBone
                { name = t.name, position = t.localPosition, rotation = t.localRotation, scale = t.localScale }).ToArray();
            description.upperArmTwist = description.lowerArmTwist = 0.5f;
            description.upperLegTwist = description.lowerLegTwist = 0.5f;
            description.armStretch = description.legStretch = 0.05f;
            description.feetSpacing = 0f;
            description.hasTranslationDoF = false;
            return true;
        }

        static T Tuning<T>(string name, Action<T> setup) where T : ScriptableObject
        {
            string path = $"{TuningFolder}/{name}_Nuevo.asset";
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset != null) return asset;   // ya ajustado a mano: no se pisa
            AssetDatabase.CopyAsset($"{TuningFolder}/{name}.asset", path);
            asset = AssetDatabase.LoadAssetAtPath<T>(path);
            setup(asset);
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssetIfDirty(asset);
            return asset;
        }

        static bool BuildVariant(GameObject basePrefab, ClimberVisualTuning visual, ClimberCapeTuning cape)
        {
            var scene = EditorSceneManager.NewPreviewScene();
            try
            {
                var root = (GameObject)PrefabUtility.InstantiatePrefab(basePrefab, scene);
                Animator old = root.GetComponentInChildren<Animator>(true);
                if (old == null)
                {
                    Debug.LogError($"[Animación] {BasePath} no tiene Animator.");
                    return false;
                }

                var model = (GameObject)PrefabUtility.InstantiatePrefab(
                    AssetDatabase.LoadAssetAtPath<GameObject>(ModelPath), old.transform.parent);
                model.transform.SetLocalPositionAndRotation(old.transform.localPosition, old.transform.localRotation);
                foreach (Transform t in model.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = old.gameObject.layer;
                Animator animator = model.GetComponent<Animator>();
                animator.runtimeAnimatorController = old.runtimeAnimatorController;
                animator.cullingMode = old.cullingMode;
                animator.applyRootMotion = old.applyRootMotion;

                foreach (MonoBehaviour behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
                    if (behaviour != null) Repoint(behaviour, old, animator, visual, cape);
                Object.DestroyImmediate(old.gameObject);

                PrefabUtility.SaveAsPrefabAsset(root, VariantPath, out bool saved);
                if (!saved) Debug.LogError($"[Animación] No se pudo guardar {VariantPath}.");
                return saved;
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        // Cambia las referencias al cuy por las del modelo nuevo y avisa de las que no tengan equivalente.
        static void Repoint(MonoBehaviour behaviour, Animator old, Animator model, ClimberVisualTuning visual,
                            ClimberCapeTuning cape)
        {
            var so = new SerializedObject(behaviour);
            SerializedProperty p = so.GetIterator();
            while (p.NextVisible(true))
            {
                if (p.propertyType != SerializedPropertyType.ObjectReference || p.objectReferenceValue == null) continue;
                switch (p.objectReferenceValue)
                {
                    case ClimberVisualTuning: p.objectReferenceValue = visual; break;
                    case ClimberCapeTuning: p.objectReferenceValue = cape; break;
                    case Animator a when a == old: p.objectReferenceValue = model; break;
                    case Component c when c.transform.IsChildOf(old.transform):
                    case GameObject g when g.transform.IsChildOf(old.transform):
                        Debug.LogWarning($"[Animación] {behaviour.GetType().Name}.{p.propertyPath} apuntaba al modelo " +
                                         "del cuy: asígnalo a mano en ClimberNuevo.");
                        break;
                }
            }
            so.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
