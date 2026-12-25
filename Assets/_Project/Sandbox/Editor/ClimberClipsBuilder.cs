using System.Collections.Generic;
using System.Linq;
using ANDES.Player;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace ANDES.Sandbox
{
    /// <summary>
    /// Menú ANDES › Animación › Conectar clips de suelo: importa los <c>Escalador@*.fbx</c> hechos en Blender con el Avatar
    /// del escalador nuevo, crea <c>Escalador.controller</c> a partir del del cuy cambiando solo suelo, salto y aterrizaje,
    /// y se lo pone a <c>ClimberNuevo.prefab</c>. Escalar, cuerda y golpes siguen con los clips de Mixamo. El cuy no cambia.
    /// <para>Se puede repetir al reexportar el modelo o un clip: el controlador y los ajustes ya creados se conservan. Para rehacer el
    /// controlador desde cero, bórralo antes.</para>
    /// </summary>
    static class ClimberClipsBuilder
    {
        const string Folder = "Assets/_Project/Art/Escalador";
        const string ModelPath = Folder + "/Escalador.fbx";
        const string ControllerPath = Folder + "/Escalador.controller";
        const string BaseControllerPath = "Assets/_Project/Art/Climber/Climber.controller";
        const string TuningPath = "Assets/_Project/Tuning/AnimationTuning_Nuevo.asset";
        const string BaseTuningPath = "Assets/_Project/Tuning/AnimationTuning.asset";
        const string MovementPath = "Assets/_Project/Tuning/MovementTuning_Nuevo.asset";
        const string BaseMovementPath = "Assets/_Project/Tuning/MovementTuning.asset";
        const string CapePath = "Assets/_Project/Tuning/ClimberCapeTuning_Nuevo.asset";
        const string ShapedCapePath = "Assets/_Project/Tuning/ClimberCapeTuning_NuevoForma.asset";
        const string VisualTuningPath = "Assets/_Project/Tuning/ClimberVisualTuning_Nuevo.asset";

        // Velocidad a la que cada clip pisa sin resbalar: la de Escalador_Clips.blend.
        const float WalkClip = 1.6f, RunClip = 3.11f, SprintClip = 5.25f;

        // m/s a partir de los cuales el salto y el aterrizaje son los de carrera.
        const float RunningSpeed = 2f;

        static readonly string[] Loops = { "Idle", "Walk", "Run", "Sprint", "Apex", "Descend", "Fall" };
        static readonly string[] OneShots = { "Stop", "JumpIdle", "JumpRun", "LandSoft", "LandRun", "LandHard" };

        [MenuItem("ANDES/Animación/Conectar clips de suelo")]
        static void Build()
        {
            if (ClimberModelBuilder.ReimportModel()) ImportAndConnect();
        }

        static void ImportAndConnect()
        {
            Avatar avatar = AssetDatabase.LoadAllAssetsAtPath(ModelPath).OfType<Avatar>().FirstOrDefault();
            if (avatar == null || !avatar.isHuman || AssetDatabase.LoadAssetAtPath<GameObject>(ClimberModelBuilder.VariantPath) == null)
            {
                Debug.LogError("[Animación] Falta el escalador nuevo: ejecuta antes ANDES › Animación › Montar escalador nuevo.");
                return;
            }

            var clips = new Dictionary<string, AnimationClip>();
            foreach (string name in Loops.Concat(OneShots))
            {
                AnimationClip clip = Import(name, avatar, Loops.Contains(name));
                if (clip == null) return;
                clips[name] = clip;
            }

            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            if (controller == null)
            {
                controller = BuildController(clips);
                if (controller == null) return;
            }
            Retime(controller);
            Connect(controller, LoadOrCreateTuning(), LoadOrCreateMovement(), LoadOrCreateShapedCape());
            Debug.Log($"[Animación] {clips.Count} clips de suelo conectados en {ClimberModelBuilder.VariantPath}.");
        }

        /// <summary>Si los clips ya estaban conectados, se los devuelve a la variante recién montada.</summary>
        public static void Reconnect()
        {
            if (AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath) != null) ImportAndConnect();
        }

        static AnimationClip Import(string name, Avatar avatar, bool loop)
        {
            string path = $"{Folder}/Animations/Escalador@{name}.fbx";
            if (AssetImporter.GetAtPath(path) is not ModelImporter importer)
            {
                Debug.LogError($"[Animación] Falta {path}. Si pesa menos de 1 KB, ejecuta git lfs pull.");
                return null;
            }
            importer.globalScale = 1f;
            importer.bakeAxisConversion = false;   // igual que el modelo
            importer.preserveHierarchy = true;   // sin malla, Unity quitaría el nodo «Esqueleto» y el Avatar no encajaría
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.importCameras = importer.importLights = false;
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CopyFromOther;
            importer.sourceAvatar = avatar;
            importer.importAnimation = true;
            importer.animationCompression = ModelImporterAnimationCompression.KeyframeReduction;
            importer.animationRotationError = importer.animationPositionError = 0.1f;

            ModelImporterClipAnimation[] takes = importer.defaultClipAnimations;
            if (takes.Length == 0)
            {
                Debug.LogError($"[Animación] {path} no trae animación.");
                return null;
            }
            ModelImporterClipAnimation take = takes[0];
            take.name = name;
            take.loopTime = loop;
            take.loopPose = false;   // el ciclo ya cierra: igualar la pose lo movería
            // Todo el movimiento se queda en la pose: a la raíz la mueve el motor.
            take.lockRootRotation = take.lockRootHeightY = take.lockRootPositionXZ = true;
            take.keepOriginalOrientation = take.keepOriginalPositionY = take.keepOriginalPositionXZ = true;
            take.heightFromFeet = false;
            importer.clipAnimations = new[] { take };
            importer.SaveAndReimport();

            AnimationClip clip = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>()
                .FirstOrDefault(c => !c.name.StartsWith("__preview"));
            if (clip != null && clip.isHumanMotion) return ClimberModelBuilder.FacesForward(path) ? clip : null;
            Debug.LogError($"[Animación] {path} no se importó como Humanoid: mira el aviso de su pestaña Rig.");
            return null;
        }

        static AnimatorController BuildController(IReadOnlyDictionary<string, AnimationClip> clips)
        {
            if (!AssetDatabase.CopyAsset(BaseControllerPath, ControllerPath))
            {
                Debug.LogError($"[Animación] No se pudo copiar {BaseControllerPath}.");
                return null;
            }
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath);
            controller.AddParameter("Stopping", AnimatorControllerParameterType.Bool);
            controller.AddParameter("MirrorStep", AnimatorControllerParameterType.Bool);

            AnimatorStateMachine machine = controller.layers[0].stateMachine;
            AnimatorState Find(string name) => machine.states.Select(s => s.state).FirstOrDefault(s => s.name == name);
            AnimatorState locomotion = Find("Locomotion"), air = Find("Air"), fall = Find("Fall"), land = Find("Land"),
                hardLand = Find("HardLand");
            if (locomotion == null || air == null || fall == null || land == null || hardLand == null)
            {
                Debug.LogError($"[Animación] {BaseControllerPath} ya no tiene los estados de suelo esperados.");
                AssetDatabase.DeleteAsset(ControllerPath);
                return null;
            }

            // La caída larga pasa a ser un extremo de la mezcla de «Air»: el estado aparte sobra.
            foreach (ChildAnimatorState child in machine.states)
                foreach (AnimatorStateTransition t in child.state.transitions)
                    if (t.destinationState == fall)
                        child.state.RemoveTransition(t);
            machine.RemoveState(fall);

            SetMotion(locomotion, Tree(controller, "Locomotion", "Speed", (clips["Idle"], 0f), (clips["Walk"], WalkClip),
                                       (clips["Run"], RunClip), (clips["Sprint"], SprintClip)));
            // En el aire manda la velocidad vertical, así la pose coincide con el arco aunque se corte el salto.
            SetMotion(air, Tree(controller, "Air", "VerticalSpeed", (clips["Fall"], -12f), (clips["Descend"], -6f),
                                (clips["Apex"], 0f)));
            SetMotion(land, clips["LandSoft"]);
            SetMotion(hardLand, clips["LandHard"]);

            AnimatorState jump = State(machine, "Jump", new Vector3(600f, -60f), locomotion,
                                       Tree(controller, "Jump", "Speed", (clips["JumpIdle"], 0.5f), (clips["JumpRun"], RunningSpeed)));
            jump.iKOnFeet = false;
            jump.mirrorParameterActive = true;
            jump.mirrorParameter = "MirrorStep";
            AnimatorState landRun = State(machine, "LandRun", new Vector3(450f, 320f), locomotion, clips["LandRun"]);
            AnimatorState stop = State(machine, "Stop", new Vector3(300f, -240f), locomotion, clips["Stop"]);

            // Despegar: subiendo es un salto; si no, se cae de un borde.
            foreach (AnimatorState from in new[] { locomotion, land, hardLand, landRun, stop })
            {
                foreach (AnimatorStateTransition t in from.transitions)
                    if (t.destinationState == air)
                        from.RemoveTransition(t);
                Add(from, jump, 0.06f, If("Grounded", false), If("Climbing", false), Above("VerticalSpeed", 0.1f));
                Add(from, air, 0.15f, If("Grounded", false), If("Climbing", false));
            }

            // Tocar suelo, desde el salto o desde el aire.
            foreach (AnimatorState from in new[] { jump, air })
            {
                foreach (AnimatorStateTransition t in from.transitions) from.RemoveTransition(t);
                Add(from, hardLand, 0.05f, If("Grounded", true), If("HardLanding", true));
                Add(from, landRun, 0.06f, If("Grounded", true), Above("Speed", RunningSpeed));
                Add(from, land, 0.06f, If("Grounded", true));
            }
            Add(jump, air, 0.18f, Below("VerticalSpeed", 1.5f));
            Add(jump, air, 0.18f, 0.95f);

            // Aterrizar corriendo es un ciclo de carrera: se entrega a «Run» en el mismo punto del paso.
            Add(landRun, locomotion, 0.2f, 0.45f).offset = 0.45f;
            Add(landRun, locomotion, 0.2f, Below("Speed", 1f));

            Add(locomotion, stop, StopIn, If("Stopping", true));
            Add(stop, locomotion, StopOut, If("Stopping", false));

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssetIfDirty(controller);
            return controller;
        }

        // Segundos de mezcla al entrar y salir de la frenada.
        const float StopIn = 0.15f, StopOut = 0.3f;

        // Pone al día un controlador ya creado: la velocidad de cada clip de suelo y las mezclas de la frenada.
        static void Retime(AnimatorController controller)
        {
            AnimatorState[] states = controller.layers[0].stateMachine.states.Select(s => s.state).ToArray();
            AnimatorState locomotion = states.FirstOrDefault(s => s.name == "Locomotion");
            AnimatorState stop = states.FirstOrDefault(s => s.name == "Stop");
            if (locomotion != null && locomotion.motion is BlendTree tree && tree.children.Length == 4)
            {
                ChildMotion[] children = tree.children;
                float[] speeds = { 0f, WalkClip, RunClip, SprintClip };
                for (int i = 0; i < children.Length; i++) children[i].threshold = speeds[i];
                tree.children = children;
                EditorUtility.SetDirty(tree);
            }
            if (locomotion != null && stop != null)
            {
                foreach (AnimatorStateTransition t in locomotion.transitions)
                    if (t.destinationState == stop) t.duration = StopIn;
                foreach (AnimatorStateTransition t in stop.transitions)
                    if (t.destinationState == locomotion) t.duration = StopOut;
            }
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssetIfDirty(controller);
        }

        static AnimatorCondition If(string parameter, bool value) => new()
            { parameter = parameter, mode = value ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot };

        static AnimatorCondition Above(string parameter, float value) => new()
            { parameter = parameter, mode = AnimatorConditionMode.Greater, threshold = value };

        static AnimatorCondition Below(string parameter, float value) => new()
            { parameter = parameter, mode = AnimatorConditionMode.Less, threshold = value };

        static AnimatorStateTransition Add(AnimatorState from, AnimatorState to, float seconds, params AnimatorCondition[] conditions)
        {
            AnimatorStateTransition t = from.AddTransition(to, false);
            t.hasFixedDuration = true;
            t.duration = seconds;
            foreach (AnimatorCondition c in conditions) t.AddCondition(c.mode, c.threshold, c.parameter);
            return t;
        }

        // Al llegar a ese punto del clip, sin más condición.
        static AnimatorStateTransition Add(AnimatorState from, AnimatorState to, float seconds, float exitTime)
        {
            AnimatorStateTransition t = Add(from, to, seconds);
            t.hasExitTime = true;
            t.exitTime = exitTime;
            return t;
        }

        static AnimatorState State(AnimatorStateMachine machine, string name, Vector3 position, AnimatorState like, Motion motion)
        {
            AnimatorState state = machine.AddState(name, position);
            state.writeDefaultValues = like.writeDefaultValues;
            state.iKOnFeet = true;
            state.motion = motion;
            return state;
        }

        // Cambia el movimiento de un estado y borra la mezcla que deja sin uso dentro del controlador.
        static void SetMotion(AnimatorState state, Motion motion)
        {
            Motion old = state.motion;
            state.motion = motion;
            if (old is BlendTree) Object.DestroyImmediate(old, true);
        }

        static BlendTree Tree(AnimatorController controller, string name, string parameter,
                              params (AnimationClip clip, float threshold)[] children)
        {
            var tree = new BlendTree
            {
                name = name, blendType = BlendTreeType.Simple1D, blendParameter = parameter,
                useAutomaticThresholds = false, hideFlags = HideFlags.HideInHierarchy,
            };
            AssetDatabase.AddObjectToAsset(tree, controller);
            foreach ((AnimationClip clip, float threshold) in children) tree.AddChild(clip, threshold);
            return tree;
        }

        static AnimationTuning LoadOrCreateTuning()
        {
            var tuning = AssetDatabase.LoadAssetAtPath<AnimationTuning>(TuningPath);
            if (tuning != null)
            {
                // Los números del primer montaje pasan a los nuevos; lo que se haya ajustado a mano no se pisa.
                if (Mathf.Approximately(tuning.runClipSpeed, 7f)) tuning.runClipSpeed = SprintClip;
                if (Mathf.Approximately(tuning.stopMinSpeed, 1.7f)) tuning.stopMinSpeed = StopMinSpeed;
                if (Mathf.Approximately(tuning.stopSignalSeconds, 0.4f)) tuning.stopSignalSeconds = 0.75f;
                EditorUtility.SetDirty(tuning);
                AssetDatabase.SaveAssetIfDirty(tuning);
                return tuning;
            }
            AssetDatabase.CopyAsset(BaseTuningPath, TuningPath);
            tuning = AssetDatabase.LoadAssetAtPath<AnimationTuning>(TuningPath);
            tuning.stopMinSpeed = StopMinSpeed;
            tuning.runClipSpeed = SprintClip;   // hay un clip por velocidad: solo se acelera por encima de esprintar
            EditorUtility.SetDirty(tuning);
            AssetDatabase.SaveAssetIfDirty(tuning);

            // Los clips nuevos ya se agachan al caer: el hundimiento añadido por código baja a la mitad.
            var visual = AssetDatabase.LoadAssetAtPath<ClimberVisualTuning>(VisualTuningPath);
            if (visual != null)
            {
                visual.landingDipPerSpeed *= 0.5f;
                visual.maxLandingDip *= 0.5f;
                EditorUtility.SetDirty(visual);
                AssetDatabase.SaveAssetIfDirty(visual);
            }
            return tuning;
        }

        // Entre caminar y esprintar: solo se frena tras esprintar.
        const float StopMinSpeed = 4f;

        // Movimiento propio del escalador nuevo: más lento, para que se lean los pasos. El del juego no cambia.
        static MovementTuning LoadOrCreateMovement()
        {
            var movement = AssetDatabase.LoadAssetAtPath<MovementTuning>(MovementPath);
            if (movement != null) return movement;
            AssetDatabase.CopyAsset(BaseMovementPath, MovementPath);
            movement = AssetDatabase.LoadAssetAtPath<MovementTuning>(MovementPath);
            movement.walkSpeed = 3.1f;
            movement.sprintSpeed = SprintClip;
            movement.groundAcceleration = 26f;   // para en 0,2 s esprintando en vez de en seco
            EditorUtility.SetDirty(movement);
            AssetDatabase.SaveAssetIfDirty(movement);
            return movement;
        }

        /// <summary>El poncho del escalador nuevo: una sola tela que descansa en los brazos y conserva su volumen.</summary>
        public static ClimberCapeTuning LoadOrCreateShapedCape()
        {
            var shaped = AssetDatabase.LoadAssetAtPath<ClimberCapeTuning>(ShapedCapePath);
            if (shaped != null && shaped.wholeCloth) return shaped;     // ya ajustado a mano: no se pisa
            if (shaped == null)
            {
                AssetDatabase.CopyAsset(CapePath, ShapedCapePath);
                shaped = AssetDatabase.LoadAssetAtPath<ClimberCapeTuning>(ShapedCapePath);
            }
            // Conserva el viento. La tela levanta los brazos por su cuenta, así que ya no choca con ellos como cápsulas.
            shaped.wholeCloth = true;
            shaped.cloth = CapeClothSettings.Default;
            for (int i = 0; i < shaped.joints.Length; i++) shaped.joints[i].radius = 0.03f;
            shaped.movementInertia = 0.35f;
            shaped.rotationInertia = 0.3f;
            shaped.inertiaSmoothingSeconds = 0.12f;
            shaped.capsules = new CapeCapsule[]
            {
                new(HumanBodyBones.Hips, HumanBodyBones.Neck, 0.13f),
                new(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, 0.1f),
                new(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, 0.1f),
                new(HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot, 0.08f),
                new(HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot, 0.08f),
            };
            EditorUtility.SetDirty(shaped);
            AssetDatabase.SaveAssetIfDirty(shaped);
            return shaped;
        }

        /// <summary>
        /// Pone las cadenas sueltas en la variante, o devuelve el poncho de una sola tela. Solo para compararlos: volver a conectar los
        /// clips o a montar el modelo deja siempre el de una sola tela.
        /// </summary>
        [MenuItem("ANDES/Animación/Poncho: comparar con la tela")]
        static void ToggleCape()
        {
            var cloth = AssetDatabase.LoadAssetAtPath<ClimberCapeTuning>(CapePath);
            if (cloth == null || AssetDatabase.LoadAssetAtPath<GameObject>(ClimberModelBuilder.VariantPath) == null)
            {
                Debug.LogError("[Animación] Falta el escalador nuevo: ejecuta antes ANDES › Animación › Montar escalador nuevo.");
                return;
            }
            ClimberCapeTuning shaped = LoadOrCreateShapedCape();
            GameObject root = PrefabUtility.LoadPrefabContents(ClimberModelBuilder.VariantPath);
            try
            {
                var so = new SerializedObject(root.GetComponentInChildren<ClimberCape>(true));
                SerializedProperty current = so.FindProperty("tuning");
                current.objectReferenceValue = current.objectReferenceValue == shaped ? cloth : shaped;
                so.ApplyModifiedPropertiesWithoutUndo();
                PrefabUtility.SaveAsPrefabAsset(root, ClimberModelBuilder.VariantPath);
                string mode = current.objectReferenceValue == shaped ? "una sola tela" : "cadenas sueltas";
                Debug.Log($"[Animación] Poncho: {mode}.");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        static void Connect(RuntimeAnimatorController controller, AnimationTuning tuning, MovementTuning movement,
                            ClimberCapeTuning cape)
        {
            GameObject root = PrefabUtility.LoadPrefabContents(ClimberModelBuilder.VariantPath);
            try
            {
                root.GetComponentInChildren<Animator>(true).runtimeAnimatorController = controller;
                var so = new SerializedObject(root.GetComponentInChildren<ClimberAnimator>(true));
                so.FindProperty("tuning").objectReferenceValue = tuning;
                so.ApplyModifiedPropertiesWithoutUndo();
                so = new SerializedObject(root.GetComponentInChildren<ClimberCape>(true));
                so.FindProperty("tuning").objectReferenceValue = cape;
                so.ApplyModifiedPropertiesWithoutUndo();
                Replace(root, movement);
                PrefabUtility.SaveAsPrefabAsset(root, ClimberModelBuilder.VariantPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        // Todos los componentes que usan el movimiento (motor, cámara, animación…) pasan al mismo asset.
        static void Replace(GameObject root, MovementTuning movement)
        {
            foreach (MonoBehaviour component in root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (component == null) continue;
                var so = new SerializedObject(component);
                SerializedProperty property = so.GetIterator();
                bool changed = false;
                while (property.NextVisible(true))
                    if (property.propertyType == SerializedPropertyType.ObjectReference &&
                        property.objectReferenceValue is MovementTuning && property.objectReferenceValue != movement)
                    {
                        property.objectReferenceValue = movement;
                        changed = true;
                    }
                if (changed) so.ApplyModifiedPropertiesWithoutUndo();
            }
        }
    }
}
