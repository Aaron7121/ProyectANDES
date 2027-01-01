using System.Collections.Generic;
using System.Linq;
using ANDES.Player;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace ANDES.Sandbox
{
    /// <summary>
    /// Menú ANDES › Animación › Conectar clips: importa los <c>Escalador@*.fbx</c> hechos en Blender con el Avatar del
    /// escalador nuevo, crea <c>Escalador.controller</c> a partir del del cuy cambiando suelo, salto, aterrizaje y escalada,
    /// y se lo pone a <c>ClimberNuevo.prefab</c>. Cuerda y golpes siguen con los clips de Mixamo. El cuy no cambia.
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
        const string ClimbPath = "Assets/_Project/Tuning/ClimbTuning_Nuevo.asset";
        const string BaseClimbPath = "Assets/_Project/Tuning/ClimbTuning.asset";
        const string CapePath = "Assets/_Project/Tuning/ClimberCapeTuning_Nuevo.asset";
        const string ShapedCapePath = "Assets/_Project/Tuning/ClimberCapeTuning_NuevoForma.asset";
        const string VisualTuningPath = "Assets/_Project/Tuning/ClimberVisualTuning_Nuevo.asset";

        // Velocidad a la que cada clip pisa sin resbalar: la de Escalador_Clips.blend.
        const float WalkClip = 1.6f, RunClip = 3.11f, SprintClip = 5.25f;

        // m/s a partir de los cuales el salto y el aterrizaje son los de carrera.
        const float RunningSpeed = 2f;

        static readonly string[] Loops = { "Idle", "Walk", "Run", "Sprint", "Apex", "Descend", "Fall" };
        static readonly string[] OneShots = { "Stop", "JumpIdle", "JumpRun", "LandSoft", "LandRun", "LandHard" };

        static readonly string[] ClimbLoops = { "ClimbUp", "ClimbDown", "ClimbLeft", "ClimbRight", "ClimbIdle", "HangIdle", "BraceIdle", "ProneIdle",
            "RoofUp", "RoofDown", "RoofLeft", "RoofRight", "RoofIdle", "WallBackCharge" };
        static readonly string[] ClimbOneShots =
            { "GrabCatch", "GrabOneHand", "ClimbSlip", "GripSlip", "WallJumpUp", "WallJumpLeft", "WallJumpRight", "WallJumpBack", "WallBackTurn",
              "Mantle", "StandUp" };

        [MenuItem("ANDES/Animación/Conectar clips")]
        static void Build()
        {
            if (EditorApplication.isPlaying)
            {
                Debug.LogError("[Animación] Sal de Play y repite «Conectar clips».");
                return;
            }
            // Con código nuevo sin compilar se conectaría con el de antes: espera a Unity y sigue solo.
            AssetDatabase.Refresh();
            if (EditorApplication.isCompiling)
            {
                SessionState.SetBool(PendingKey, true);
                Debug.Log("[Animación] Unity está compilando: los clips se conectan solos al terminar.");
                return;
            }
            if (ClimberModelBuilder.ReimportModel()) ImportAndConnect();
        }

        const string PendingKey = "ANDES.ConectarClips";

        [InitializeOnLoadMethod]
        static void ResumeBuild()
        {
            if (!SessionState.GetBool(PendingKey, false)) return;
            SessionState.EraseBool(PendingKey);
            EditorApplication.delayCall += Build;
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
            foreach (string name in Loops.Concat(ClimbLoops).Concat(OneShots).Concat(ClimbOneShots))
            {
                AnimationClip clip = Import(name, avatar, Loops.Contains(name) || ClimbLoops.Contains(name));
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
            if (!AddClimbing(controller, clips) || !AddCatches(controller, clips) ||
                !AddGrip(controller, clips) || !AddRoof(controller, clips) ||
                !AddMantle(controller, clips) || !AddBackCharge(controller, clips)) return;
            AddLedges(controller);
            Connect(controller, LoadOrCreateTuning(), LoadOrCreateMovement(), LoadOrCreateClimb(), LoadOrCreateShapedCape());
            Debug.Log($"[Animación] {clips.Count} clips conectados en {ClimberModelBuilder.VariantPath}.");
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

        /// <summary>
        /// Escalar: quieto o colgado, trepar en cuatro direcciones con la fase del paso, agarrarse y saltar. Se añade una vez;
        /// un controlador que ya lo tiene no se toca.
        /// </summary>
        static bool AddClimbing(AnimatorController controller, IReadOnlyDictionary<string, AnimationClip> clips)
        {
            AnimatorStateMachine machine = controller.layers[0].stateMachine;
            AnimatorState[] others = machine.states.Select(s => s.state).ToArray();
            if (others.Any(s => s.name == "ClimbMove")) return true;
            AnimatorState Find(string name) => others.FirstOrDefault(s => s.name == name);
            AnimatorState climb = Find("Climb"), air = Find("Air"), rope = Find("RopeClimb"), locomotion = Find("Locomotion");
            if (climb == null || air == null || locomotion == null)
            {
                Debug.LogError($"[Animación] {ControllerPath} ya no tiene los estados Climb, Air y Locomotion.");
                return false;
            }
            others = others.Where(s => s != climb && s != rope).ToArray();

            void Parameter(string name, AnimatorControllerParameterType type)
            {
                if (controller.parameters.All(p => p.name != name)) controller.AddParameter(name, type);
            }
            foreach (string name in new[] { "ClimbMoving", "WallJumping", "BackJump", "GrabHard" })
                Parameter(name, AnimatorControllerParameterType.Bool);
            foreach (string name in new[] { "ClimbX", "ClimbY", "ClimbPhase", "JumpX", "JumpY" })
                Parameter(name, AnimatorControllerParameterType.Float);
            Parameter("Grab", AnimatorControllerParameterType.Trigger);

            // Quieto. Antes iba y venía con el ritmo del clip de trepar.
            var hold = climb.motion as BlendTree;
            foreach (BlendTree nested in hold != null ? hold.children.Select(c => c.motion).OfType<BlendTree>().ToArray()
                                                      : new BlendTree[0])
                Object.DestroyImmediate(nested, true);
            SetMotion(climb, Tree(controller, "ClimbOrHang", "FreeHang", (clips["ClimbIdle"], 0f), (clips["HangIdle"], 1f)));
            climb.speed = 1f;
            climb.speedParameterActive = false;

            // Trepar: el punto del clip lo da la distancia recorrida, igual que a las manos.
            AnimatorState move = State(machine, "ClimbMove", new Vector3(860f, 120f), climb,
                                       Directions(controller, "ClimbMove", "ClimbX", "ClimbY", (clips["ClimbUp"], Vector2.up),
                                                  (clips["ClimbDown"], Vector2.down), (clips["ClimbLeft"], Vector2.left),
                                                  (clips["ClimbRight"], Vector2.right)));
            move.timeParameterActive = true;
            move.timeParameter = "ClimbPhase";
            AnimatorState grab = State(machine, "GrabCatch", new Vector3(860f, 40f), climb, clips["GrabCatch"]);
            // Hacia abajo solo se salta por un suelo o un techo: vale el mismo clip que hacia arriba.
            AnimatorState leap = State(machine, "WallJump", new Vector3(860f, 200f), climb,
                                       Directions(controller, "WallJump", "JumpX", "JumpY", (clips["WallJumpUp"], Vector2.up),
                                                  (clips["WallJumpUp"], Vector2.down), (clips["WallJumpLeft"], Vector2.left),
                                                  (clips["WallJumpRight"], Vector2.right)));
            AnimatorState back = State(machine, "WallJumpBack", new Vector3(860f, 280f), climb, clips["WallJumpBack"]);
            foreach (AnimatorState s in new[] { climb, move, grab, leap, back }) s.iKOnFeet = false;

            // Lo que ya hacía Climb al dejar la pared, también desde los estados nuevos. Los saltos se miran primero.
            AnimatorStateTransition[] leaving = climb.transitions;
            foreach (AnimatorStateTransition t in leaving) climb.RemoveTransition(t);
            foreach (AnimatorState from in new[] { climb, move, grab })
            {
                Add(from, leap, 0.04f, If("WallJumping", true));
                Add(from, back, 0.05f, If("BackJump", true));
            }
            Add(climb, move, 0.12f, If("ClimbMoving", true), If("Climbing", true));
            Add(move, climb, 0.25f, If("ClimbMoving", false), If("Climbing", true));
            AnimatorStateTransition resume = Add(grab, move, 0.15f, 0.3f);
            resume.AddCondition(AnimatorConditionMode.If, 0f, "ClimbMoving");
            Add(grab, climb, 0.15f, 0.9f);
            foreach (AnimatorState from in new[] { climb, move, grab })
            {
                Add(from, Named("Mantle"), 0.1f, If("Mantling", true), If("Grounded", true));
                Add(from, locomotion, 0.2f, If("Climbing", false), If("Grounded", true), If("Mantling", false));
                Add(from, air, 0.1f, If("Climbing", false), If("Grounded", false), If("WallJumping", false));
            }
            AnimatorState Named(string name) => Find(name) ?? locomotion;

            Add(leap, locomotion, 0.15f, If("WallJumping", false), If("Grounded", true));
            Add(leap, air, 0.15f, If("WallJumping", false), If("Climbing", false));
            Add(back, Find("Land") ?? locomotion, 0.06f, If("Grounded", true));
            Add(back, air, 0.15f, 0.85f);
            Add(air, back, 0.05f, If("BackJump", true)); // la velocidad puede verse un par de frames tarde

            // Agarrarse: con impulso si viene del aire. El disparador salta una vez, así que no corta lo que ya escala.
            foreach (AnimatorStateTransition t in machine.anyStateTransitions)
                if (t.destinationState == climb) machine.RemoveAnyStateTransition(t);
            Any(machine, grab, 0.06f, Trigger("Grab"), If("GrabHard", true), If("Climbing", true));
            Any(machine, climb, 0.15f, Trigger("Grab"), If("Climbing", true));
            foreach (AnimatorState from in others.Concat(new[] { leap, back }))
                Add(from, climb, 0.15f, If("Climbing", true)); // por si el disparador se pierde
            if (rope != null) Add(rope, climb, 0.15f, If("Climbing", true));

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssetIfDirty(controller);
            return true;
        }

        /// <summary>
        /// Llegar con una sola mano y el resbalón del pie. También deja que el rebote de agarrarse se vea entero antes de
        /// trepar. Se añade una vez, sobre un controlador que ya tiene la escalada.
        /// </summary>
        static bool AddCatches(AnimatorController controller, IReadOnlyDictionary<string, AnimationClip> clips)
        {
            AnimatorStateMachine machine = controller.layers[0].stateMachine;
            AnimatorState[] states = machine.states.Select(s => s.state).ToArray();
            if (states.Any(s => s.name == "GrabOneHand")) return true;
            AnimatorState At(string name) => states.FirstOrDefault(s => s.name == name);
            AnimatorState climb = At("Climb"), move = At("ClimbMove"), grab = At("GrabCatch"), leap = At("WallJump"),
                back = At("WallJumpBack"), air = At("Air"), locomotion = At("Locomotion");
            AnimatorStateTransition hard = machine.anyStateTransitions.FirstOrDefault(t => t.destinationState == grab);
            if (climb == null || move == null || grab == null || leap == null || back == null || air == null ||
                locomotion == null || hard == null)
            {
                Debug.LogError($"[Animación] A {ControllerPath} le faltan estados de escalar. Bórralo y repite el menú.");
                return false;
            }
            foreach (string name in new[] { "OneHand", "MirrorGrab", "SlipMirror" })
                if (controller.parameters.All(p => p.name != name))
                    controller.AddParameter(name, AnimatorControllerParameterType.Bool);
            if (controller.parameters.All(p => p.name != "Slip"))
                controller.AddParameter("Slip", AnimatorControllerParameterType.Trigger);

            AnimatorState one = State(machine, "GrabOneHand", new Vector3(1100f, 40f), climb, clips["GrabOneHand"]);
            AnimatorState slip = State(machine, "ClimbSlip", new Vector3(1100f, 120f), climb, clips["ClimbSlip"]);
            foreach ((AnimatorState state, string mirror) in new[] { (one, "MirrorGrab"), (slip, "SlipMirror") })
            {
                state.iKOnFeet = false;
                state.mirrorParameterActive = true;
                state.mirrorParameter = mirror;
                Add(state, leap, 0.04f, If("WallJumping", true));
                Add(state, back, 0.05f, If("BackJump", true));
                Add(state, At("Mantle") ?? locomotion, 0.1f, If("Mantling", true), If("Grounded", true));
                Add(state, locomotion, 0.2f, If("Climbing", false), If("Grounded", true), If("Mantling", false));
                Add(state, air, 0.1f, If("Climbing", false), If("Grounded", false), If("WallJumping", false));
            }
            Add(climb, slip, 0.1f, Trigger("Slip"));
            Add(slip, move, 0.12f, If("ClimbMoving", true), If("Climbing", true));
            Add(slip, climb, 0.2f, 0.88f);
            Add(one, move, 0.2f, 0.7f).AddCondition(AnimatorConditionMode.If, 0f, "ClimbMoving");
            Add(one, climb, 0.2f, 0.88f);

            // Con el stick pulsado se pasaba a trepar a los 0,14 s y el rebote no llegaba a verse.
            foreach (AnimatorStateTransition t in grab.transitions)
                if (t.hasExitTime && t.destinationState == move) (t.exitTime, t.duration) = (0.58f, 0.2f);

            hard.AddCondition(AnimatorConditionMode.IfNot, 0f, "OneHand");
            AnimatorStateTransition late = Any(machine, one, 0.06f, Trigger("Grab"), If("GrabHard", true), If("OneHand", true),
                                               If("Climbing", true));
            // Antes que la de agarrarse sin impulso, que también usa el disparador.
            machine.anyStateTransitions = new[] { late }.Concat(machine.anyStateTransitions.Where(t => t != late)).ToArray();

            EditorUtility.SetDirty(machine);
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssetIfDirty(controller);
            return true;
        }

        static AnimatorStateTransition Any(AnimatorStateMachine machine, AnimatorState to, float seconds,
                                           params AnimatorCondition[] conditions)
        {
            AnimatorStateTransition t = machine.AddAnyStateTransition(to);
            t.hasExitTime = false;
            t.hasFixedDuration = true;
            t.duration = seconds;
            t.canTransitionToSelf = false;
            foreach (AnimatorCondition c in conditions) t.AddCondition(c.mode, c.threshold, c.parameter);
            return t;
        }

        static AnimatorCondition Trigger(string parameter) => If(parameter, true);

        static BlendTree Directions(AnimatorController controller, string name, string x, string y,
                                    params (AnimationClip clip, Vector2 at)[] children)
        {
            var tree = new BlendTree
            {
                name = name, blendType = BlendTreeType.SimpleDirectional2D, blendParameter = x, blendParameterY = y,
                hideFlags = HideFlags.HideInHierarchy,
            };
            AssetDatabase.AddObjectToAsset(tree, controller);
            foreach ((AnimationClip clip, Vector2 at) in children) tree.AddChild(clip, at);
            return tree;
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

        /// <summary>
        /// Aguantar un tirón: encogido y pegado (Brace), tumbado sobre el lomo (Prone) y la mano que se suelta. Se añade una
        /// vez, sobre un controlador que ya tiene la escalada.
        /// </summary>
        static bool AddGrip(AnimatorController controller, IReadOnlyDictionary<string, AnimationClip> clips)
        {
            AnimatorStateMachine machine = controller.layers[0].stateMachine;
            AnimatorState[] states = machine.states.Select(s => s.state).ToArray();
            if (states.Any(s => s.name == "GripSlip")) return true;
            AnimatorState At(string name) => states.FirstOrDefault(s => s.name == name);
            AnimatorState climb = At("Climb"), move = At("ClimbMove"), leap = At("WallJump"), back = At("WallJumpBack"),
                air = At("Air"), locomotion = At("Locomotion");
            if (climb == null || move == null || leap == null || back == null || air == null || locomotion == null)
            {
                Debug.LogError($"[Animación] A {ControllerPath} le faltan estados de escalar. Bórralo y repite el menú.");
                return false;
            }
            void Parameter(string name, AnimatorControllerParameterType type)
            {
                if (controller.parameters.All(p => p.name != name)) controller.AddParameter(name, type);
            }
            Parameter("Brace", AnimatorControllerParameterType.Float);
            Parameter("Prone", AnimatorControllerParameterType.Float);
            Parameter("GripSlipMirror", AnimatorControllerParameterType.Bool);
            Parameter("GripSlip", AnimatorControllerParameterType.Trigger);

            // Quieto en la pared, aguantando o colgado; y todo eso, o tumbado si lo agarrado mira hacia arriba.
            BlendTree brace = Tree(controller, "Brace", "Brace", (clips["ClimbIdle"], 0f), (clips["BraceIdle"], 1f));
            BlendTree hang = Tree(controller, "ClimbOrHang", "FreeHang");
            hang.AddChild(brace, 0f);
            hang.AddChild(clips["HangIdle"], 1f);
            BlendTree prone = Tree(controller, "Prone", "Prone");
            prone.AddChild(hang, 0f);
            prone.AddChild(clips["ProneIdle"], 1f);
            SetMotion(climb, prone);

            AnimatorState slip = State(machine, "GripSlip", new Vector3(1100f, 200f), climb, clips["GripSlip"]);
            slip.iKOnFeet = false;
            slip.mirrorParameterActive = true;
            slip.mirrorParameter = "GripSlipMirror";
            Add(slip, leap, 0.04f, If("WallJumping", true));
            Add(slip, back, 0.05f, If("BackJump", true));
            Add(slip, At("Mantle") ?? locomotion, 0.1f, If("Mantling", true), If("Grounded", true));
            Add(slip, locomotion, 0.2f, If("Climbing", false), If("Grounded", true), If("Mantling", false));
            Add(slip, air, 0.1f, If("Climbing", false), If("Grounded", false), If("WallJumping", false));
            Add(slip, move, 0.15f, 0.7f).AddCondition(AnimatorConditionMode.If, 0f, "ClimbMoving");
            Add(slip, climb, 0.2f, 0.85f);
            Any(machine, slip, 0.05f, Trigger("GripSlip"), If("Climbing", true), If("WallJumping", false));

            EditorUtility.SetDirty(machine);
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssetIfDirty(controller);
            return true;
        }

        /// <summary>
        /// Escalar por debajo: quieto (RoofStill) y en las cuatro direcciones (Roof), mezclado con lo que ya hay según el ángulo.
        /// Se añade una vez.
        /// </summary>
        static bool AddRoof(AnimatorController controller, IReadOnlyDictionary<string, AnimationClip> clips)
        {
            if (controller.parameters.Any(p => p.name == "Roof")) return true;
            AnimatorState[] states = controller.layers[0].stateMachine.states.Select(s => s.state).ToArray();
            AnimatorState climb = states.FirstOrDefault(s => s.name == "Climb"), move = states.FirstOrDefault(s => s.name == "ClimbMove");
            if (climb == null || move == null || climb.motion == null || move.motion == null)
            {
                Debug.LogError($"[Animación] A {ControllerPath} le faltan estados de escalar. Bórralo y repite el menú.");
                return false;
            }
            controller.AddParameter("Roof", AnimatorControllerParameterType.Float);
            controller.AddParameter("RoofStill", AnimatorControllerParameterType.Float);

            BlendTree still = Tree(controller, "RoofStill", "RoofStill");
            still.AddChild(climb.motion, 0f);
            still.AddChild(clips["RoofIdle"], 1f);
            climb.motion = still;
            BlendTree roof = Tree(controller, "Roof", "Roof");
            roof.AddChild(move.motion, 0f);
            roof.AddChild(Directions(controller, "RoofMove", "ClimbX", "ClimbY", (clips["RoofUp"], Vector2.up),
                                     (clips["RoofDown"], Vector2.down), (clips["RoofLeft"], Vector2.left),
                                     (clips["RoofRight"], Vector2.right)), 1f);
            move.motion = roof;

            EditorUtility.SetDirty(climb);
            EditorUtility.SetDirty(move);
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssetIfDirty(controller);
            return true;
        }

        /// <summary>
        /// Coronar con su propio clip, o levantarse de tumbado: el punto del clip lo da el movimiento (MantlePhase), no el tiempo.
        /// Se entra en cuanto empieza, aún sin suelo bajo los pies. Se añade una vez.
        /// </summary>
        static bool AddMantle(AnimatorController controller, IReadOnlyDictionary<string, AnimationClip> clips)
        {
            if (controller.parameters.Any(p => p.name == "MantlePhase")) return true;
            AnimatorState[] states = controller.layers[0].stateMachine.states.Select(s => s.state).ToArray();
            AnimatorState At(string name) => states.FirstOrDefault(s => s.name == name);
            AnimatorState mantle = At("Mantle"), climb = At("Climb"), air = At("Air"), locomotion = At("Locomotion"), jump = At("Jump");
            if (mantle == null || climb == null || air == null || locomotion == null || jump == null)
            {
                Debug.LogError($"[Animación] A {ControllerPath} le faltan estados. Bórralo y repite el menú.");
                return false;
            }
            controller.AddParameter("MantlePhase", AnimatorControllerParameterType.Float);
            controller.AddParameter("MantleLying", AnimatorControllerParameterType.Float);
            SetMotion(mantle, Tree(controller, "Mantle", "MantleLying", (clips["Mantle"], 0f), (clips["StandUp"], 1f)));
            mantle.speed = 1f;
            mantle.iKOnFeet = false;
            mantle.timeParameterActive = true;
            mantle.timeParameter = "MantlePhase";

            foreach (AnimatorState from in states)
                foreach (AnimatorStateTransition t in from.transitions)
                    if (from == mantle || t.destinationState == mantle) from.RemoveTransition(t);
            foreach (string name in new[] { "Climb", "ClimbMove", "GrabCatch", "GrabOneHand", "ClimbSlip", "GripSlip", "WallJump" })
            {
                AnimatorState from = At(name);
                if (from == null) continue;
                AnimatorStateTransition enter = Add(from, mantle, 0.08f, If("Mantling", true));
                // La primera: si no, al dejar de escalar sin suelo se iría antes a la caída.
                from.transitions = new[] { enter }.Concat(from.transitions.Where(t => t != enter)).ToArray();
            }
            Add(mantle, climb, 0.12f, If("Climbing", true));
            Add(mantle, jump, 0.08f, If("Mantling", false), If("Grounded", false), Above("VerticalSpeed", 0.1f));
            Add(mantle, air, 0.12f, If("Mantling", false), If("Grounded", false));
            Add(mantle, locomotion, 0.2f, If("Mantling", false), If("Grounded", true));

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssetIfDirty(controller);
            return true;
        }

        /// <summary>
        /// Salto hacia atrás: se da la vuelta (WallBackTurn) y espera de espaldas a la pared (WallBackCharge). Entra desde
        /// cualquier estado de escalar. Se añade una vez.
        /// </summary>
        static bool AddBackCharge(AnimatorController controller, IReadOnlyDictionary<string, AnimationClip> clips)
        {
            if (controller.parameters.Any(p => p.name == "BackCharge")) return true;
            AnimatorStateMachine machine = controller.layers[0].stateMachine;
            AnimatorState[] states = machine.states.Select(s => s.state).ToArray();
            AnimatorState At(string name) => states.FirstOrDefault(s => s.name == name);
            AnimatorState climb = At("Climb"), back = At("WallJumpBack"), air = At("Air"), locomotion = At("Locomotion");
            if (climb == null || back == null || air == null || locomotion == null)
            {
                Debug.LogError($"[Animación] A {ControllerPath} le faltan estados de escalar. Bórralo y repite el menú.");
                return false;
            }
            controller.AddParameter("BackCharge", AnimatorControllerParameterType.Bool);
            AnimatorState turn = State(machine, "WallBackTurn", new Vector3(1100f, 280f), climb, clips["WallBackTurn"]);
            AnimatorState wait = State(machine, "WallBackCharge", new Vector3(1100f, 360f), climb, clips["WallBackCharge"]);
            foreach (AnimatorState state in new[] { turn, wait })
            {
                state.iKOnFeet = false;
                Add(state, back, 0.05f, If("BackJump", true));
                Add(state, climb, 0.2f, If("BackCharge", false), If("Climbing", true)); // cambió de idea: vuelve a mirar a la pared
                Add(state, locomotion, 0.2f, If("Climbing", false), If("Grounded", true));
                Add(state, air, 0.15f, If("Climbing", false), If("Grounded", false));
            }
            Add(turn, wait, 0.15f, 0.85f);
            foreach (string name in new[] { "Climb", "ClimbMove", "GrabCatch", "GrabOneHand", "ClimbSlip", "GripSlip" })
            {
                AnimatorState from = At(name);
                if (from == null) continue;
                AnimatorStateTransition enter = Add(from, turn, 0.1f, If("BackCharge", true));
                from.transitions = new[] { enter }.Concat(from.transitions.Where(t => t != enter)).ToArray();
            }

            EditorUtility.SetDirty(machine);
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssetIfDirty(controller);
            return true;
        }

        static AnimationTuning LoadOrCreateTuning()
        {
            FitClimbing();
            FitRhythm();
            FitGrip();
            FitRoof();
            FitCharge();
            var tuning = AssetDatabase.LoadAssetAtPath<AnimationTuning>(TuningPath);
            if (tuning != null)
            {
                if (Mathf.Approximately(tuning.climbClipWallDistance, 0.3f)) tuning.climbClipWallDistance = WallDistance;
                // Los números del primer montaje pasan a los nuevos; lo que se haya ajustado a mano no se pisa.
                if (Mathf.Approximately(tuning.runClipSpeed, 7f)) tuning.runClipSpeed = SprintClip;
                if (Mathf.Approximately(tuning.stopMinSpeed, 1.7f)) tuning.stopMinSpeed = StopMinSpeed;
                if (Mathf.Approximately(tuning.stopSignalSeconds, 0.4f)) tuning.stopSignalSeconds = 0.75f;
                FitCatch(tuning);
                EditorUtility.SetDirty(tuning);
                AssetDatabase.SaveAssetIfDirty(tuning);
                return tuning;
            }
            AssetDatabase.CopyAsset(BaseTuningPath, TuningPath);
            tuning = AssetDatabase.LoadAssetAtPath<AnimationTuning>(TuningPath);
            tuning.stopMinSpeed = StopMinSpeed;
            tuning.climbClipWallDistance = WallDistance;
            FitCatch(tuning);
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

        // Metros del modelo a la pared en los clips de escalar.
        const float WallDistance = 0.32f;

        // Los sitios de manos y pies con que se animó la escalada. Solo la primera vez: después no se pisa lo ajustado.
        static void FitClimbing()
        {
            var visual = AssetDatabase.LoadAssetAtPath<ClimberVisualTuning>(VisualTuningPath);
            if (visual == null || !Mathf.Approximately(visual.footSurfaceOffset, 0.06f)) return;
            visual.handSide = 0.235f;
            visual.handHeight = 1.205f;
            visual.footHeight = 0.37f;
            visual.handSurfaceOffset = 0.055f;
            visual.footSurfaceOffset = 0.205f;   // apoya la punta de la bota, no el tobillo
            visual.climbSurge = 0.7f;
            visual.jumpChargeDip = 0.09f;
            visual.wallKneeOut = 0.9f;
            EditorUtility.SetDirty(visual);
            AssetDatabase.SaveAssetIfDirty(visual);
        }

        // Brazadas con pausas, pie después de la mano y rodillas menos abiertas. Solo la primera vez.
        static void FitRhythm()
        {
            var visual = AssetDatabase.LoadAssetAtPath<ClimberVisualTuning>(VisualTuningPath);
            if (visual == null || !Mathf.Approximately(visual.handHeight, 1.205f) || visual.climbRest > 0f) return;
            visual.handHeight = 1.13f;
            visual.footHeight = 0.32f;
            visual.footSide = 0.165f;
            visual.strideLength = 0.75f;
            visual.swingFraction = 0.32f;
            visual.climbSurgePeak = 0.3f;
            visual.climbRest = 0.26f;
            visual.footDelay = 0.1f;
            visual.sideStrideScale = 0.72f;
            visual.holdVariation = 0.03f;
            visual.slipMinSeconds = 3.5f;
            visual.slipMaxSeconds = 8f;
            visual.wallKneeOut = 0.45f;
            EditorUtility.SetDirty(visual);
            AssetDatabase.SaveAssetIfDirty(visual);
        }

        // El muelle de los brazos y un péndulo con más peso: antes, media Sacudida se pasaba en el tope de 55°. Solo la
        // primera vez, y el péndulo solo si nadie lo había tocado.
        static void FitGrip()
        {
            var visual = AssetDatabase.LoadAssetAtPath<ClimberVisualTuning>(VisualTuningPath);
            if (visual == null || visual.armStretch > 0f) return;
            visual.armStretch = 0.3f;
            visual.pullLift = 0.4f;
            if (Mathf.Approximately(visual.inertiaScale, 1.5f) && Mathf.Approximately(visual.turnInertiaScale, 1.8f) &&
                Mathf.Approximately(visual.freeHangDamping, 1.8f))
            {
                visual.inertiaScale = 1.1f;
                visual.turnInertiaScale = 1.2f;
                visual.freeHangDamping = 2.4f;
            }
            EditorUtility.SetDirty(visual);
            AssetDatabase.SaveAssetIfDirty(visual);
        }

        // Al cargar un salto el cuerpo se encoge sin irse de donde está. Solo la primera vez; jumpChargeDip no se toca.
        static void FitCharge()
        {
            var visual = AssetDatabase.LoadAssetAtPath<ClimberVisualTuning>(VisualTuningPath);
            if (visual == null || visual.jumpChargeMaxDip > 0f) return;
            visual.jumpChargeMaxDip = 0.18f;
            EditorUtility.SetDirty(visual);
            AssetDatabase.SaveAssetIfDirty(visual);
        }

        // Bajo un techo, pegado y con los brazos estirados. Solo la primera vez.
        static void FitRoof()
        {
            var visual = AssetDatabase.LoadAssetAtPath<ClimberVisualTuning>(VisualTuningPath);
            if (visual == null || visual.roofPose > 0f) return;
            visual.roofPose = 1f;
            EditorUtility.SetDirty(visual);
            AssetDatabase.SaveAssetIfDirty(visual);
        }

        // Lo que se mueve frena y obliga a aguantar, el respiro de la Sacudida se aprovecha y un tirón puede soltar una mano.
        static void FitPull(ClimbTuning climb)
        {
            if (climb.pullMinSpeed < 1f || climb.gripSlipDistance > 0f) return;
            climb.pullMinSpeed = 0.45f;
            climb.lullClimbFactor = 1.6f;
            climb.gripSlipDistance = 0.25f;
            EditorUtility.SetDirty(climb);
            AssetDatabase.SaveAssetIfDirty(climb);
        }

        // Coronar y levantarse duran un momento. Solo mientras los dos sigan a cero.
        // Coronar también desde el suelo y desde el aire, sin agarrarse (LedgeProbe). Se puede repetir.
        static void AddLedges(AnimatorController controller)
        {
            AnimatorState[] states = controller.layers[0].stateMachine.states.Select(s => s.state).ToArray();
            AnimatorState mantle = states.FirstOrDefault(s => s.name == "Mantle");
            if (mantle == null) return;
            foreach (string name in new[] { "Locomotion", "Stop", "Jump", "Air", "Land", "LandRun", "HardLand", "WallJumpBack" })
            {
                AnimatorState from = states.FirstOrDefault(s => s.name == name);
                if (from == null || from.transitions.Any(t => t.destinationState == mantle)) continue;
                AnimatorStateTransition enter = Add(from, mantle, 0.1f, If("Mantling", true));
                // La primera: coronando no hay suelo, y si no se iría a la caída.
                from.transitions = new[] { enter }.Concat(from.transitions.Where(t => t != enter)).ToArray();
            }
            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssetIfDirty(controller);
        }

        // Saltos en la pared con curva y salto hacia atrás sin moverse antes (25 dic 2026). Una vez: después mandan tus valores.
        static void FitLeap(ClimbTuning climb)
        {
            bool curved = climb.wallJumpArc > 0f || climb.wallJumpBulge > 0f || climb.backJumpStays;
            if (curved && climb.wallJumpMaxRise > 0f) return;
            if (!curved)
            {
                climb.wallJumpArc = 0.22f;
                climb.wallJumpBulge = 0.1f;
                climb.backJumpStays = true;
            }
            if (climb.wallJumpMaxRise <= 0f)
            {
                climb.wallJumpMaxRise = 2.5f;
                climb.chargeStays = true;
            }
            EditorUtility.SetDirty(climb);
            AssetDatabase.SaveAssetIfDirty(climb);
        }

        static void FitMantle(ClimbTuning climb)
        {
            bool fitted = climb.mantleSeconds > 0f || climb.standUpSeconds > 0f;
            bool ledges = climb.ledgeMaxHeight > 0f || climb.ledgeMaxSlope > 0f;
            if (fitted && ledges) return;
            if (!fitted)
            {
                climb.mantleSeconds = 0.7f;
                climb.standUpSeconds = 0.55f;
            }
            if (!ledges)
            {
                climb.ledgeMaxHeight = 1.5f;
                climb.ledgeMaxSlope = 15f;
            }
            EditorUtility.SetDirty(climb);
            AssetDatabase.SaveAssetIfDirty(climb);
        }

        // El rebote al agarrarse desde el aire, y una de cada dos llegadas rápidas con una sola mano.
        static void FitCatch(AnimationTuning tuning)
        {
            if (tuning.catchHoldSeconds > 0f || tuning.oneHandHoldSeconds > 0f || tuning.oneHandEvery > 0) return;
            tuning.catchHoldSeconds = 0.5f;
            tuning.oneHandHoldSeconds = 1.1f;
            tuning.oneHandEvery = 2;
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

        // Escalada propia del escalador nuevo: más lenta (Joel, 25 dic 2026). El aliento por segundo baja en proporción, así que
        // con la barra llena trepa los mismos metros. El del juego no cambia.
        const float ClimbSpeed = 0.6f;

        static ClimbTuning LoadOrCreateClimb()
        {
            var climb = AssetDatabase.LoadAssetAtPath<ClimbTuning>(ClimbPath);
            if (climb != null)
            {
                FitPull(climb);
                FitMantle(climb);
                FitLeap(climb);
                return climb;
            }
            AssetDatabase.CopyAsset(BaseClimbPath, ClimbPath);
            climb = AssetDatabase.LoadAssetAtPath<ClimbTuning>(ClimbPath);
            climb.climbCostPerSecond *= ClimbSpeed / climb.climbSpeed;
            climb.climbSpeed = ClimbSpeed;
            FitPull(climb);
            FitMantle(climb);
            FitLeap(climb);
            EditorUtility.SetDirty(climb);
            AssetDatabase.SaveAssetIfDirty(climb);
            return climb;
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
                            ClimbTuning climb, ClimberCapeTuning cape)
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
                Replace(root, climb);
                PrefabUtility.SaveAsPrefabAsset(root, ClimberModelBuilder.VariantPath);
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        // Todos los componentes que usan el movimiento (motor, cámara, animación…) pasan al mismo asset.
        static void Replace<T>(GameObject root, T asset) where T : ScriptableObject
        {
            foreach (MonoBehaviour component in root.GetComponentsInChildren<MonoBehaviour>(true))
            {
                if (component == null) continue;
                var so = new SerializedObject(component);
                SerializedProperty property = so.GetIterator();
                bool changed = false;
                while (property.NextVisible(true))
                    if (property.propertyType == SerializedPropertyType.ObjectReference &&
                        property.objectReferenceValue is T && property.objectReferenceValue != asset)
                    {
                        property.objectReferenceValue = asset;
                        changed = true;
                    }
                if (changed) so.ApplyModifiedPropertiesWithoutUndo();
            }
        }
    }
}
