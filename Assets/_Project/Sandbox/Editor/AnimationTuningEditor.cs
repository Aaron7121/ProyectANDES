using ANDES.Player;
using Unity.Netcode;
using UnityEditor;
using UnityEngine;

namespace ANDES.Sandbox
{
    [CustomEditor(typeof(AnimationTuning))]
    public class AnimationTuningEditor : Editor
    {
        AnimationClip[] clips;

        void OnEnable()
        {
            var controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(
                "Assets/_Project/Art/Climber/Climber.controller");
            clips = controller != null ? controller.animationClips : System.Array.Empty<AnimationClip>();
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var field = serializedObject.GetIterator();
            bool enterChildren = true;
            while (field.NextVisible(enterChildren))
            {
                enterChildren = false;
                if (field.type == nameof(ReactionPlayback))
                {
                    DrawReaction(field);
                    if (field.name == nameof(AnimationTuning.riseSupine)) DrawPreview();
                }
                else
                {
                    using (new EditorGUI.DisabledScope(field.propertyPath == "m_Script"))
                        EditorGUILayout.PropertyField(field, true);
                }
            }
            serializedObject.ApplyModifiedProperties();
        }

        void DrawReaction(SerializedProperty field)
        {
            string title = field.name switch
            {
                nameof(AnimationTuning.stagger) => "Tropiezo por ataque",
                nameof(AnimationTuning.fallForward) => "Caída de frente",
                nameof(AnimationTuning.riseProne) => "Levantarse de frente",
                nameof(AnimationTuning.fallBackward) => "Caída de espaldas",
                _ => "Levantarse de espaldas",
            };
            var playback = (ReactionPlayback)field.boxedValue;
            foreach (var clip in clips)
            {
                if (clip == null || !string.Equals(clip.name, field.name, System.StringComparison.OrdinalIgnoreCase))
                    continue;
                title += $"   ·   {playback.Duration(clip.length):0.00} s";
                break;
            }

            using var panel = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
            field.isExpanded = EditorGUILayout.Foldout(field.isExpanded, title, true, EditorStyles.foldoutHeader);
            if (!field.isExpanded) return;
            EditorGUILayout.PropertyField(field.FindPropertyRelative(nameof(ReactionPlayback.speed)),
                                          new GUIContent("Velocidad (×)", "1 es normal, 2 es el doble y 0,5 es la mitad."));
            EditorGUILayout.PropertyField(field.FindPropertyRelative(nameof(ReactionPlayback.startPercent)),
                                          new GUIContent("Inicio (%)"));
            EditorGUILayout.PropertyField(field.FindPropertyRelative(nameof(ReactionPlayback.endPercent)),
                                          new GUIContent("Fin (%)"));
            EditorGUILayout.PropertyField(field.FindPropertyRelative(nameof(ReactionPlayback.lockControls)),
                                          new GUIContent("Bloquear controles", "La cámara y el reinicio siguen disponibles."));
        }

        void DrawPreview()
        {
            if (!Application.isPlaying)
            {
                EditorGUILayout.HelpBox("En Play Mode podrás probar las reacciones sobre suelo firme.", MessageType.Info);
                return;
            }

            var network = NetworkManager.Singleton;
            var player = network != null && network.IsConnectedClient ? network.LocalClient.PlayerObject : null;
            var visual = player != null ? player.GetComponent<ClimberAnimator>() : null;
            bool ready = visual != null && visual.CanPreview((AnimationTuning)target);
            EditorGUILayout.LabelField("Prueba local", EditorStyles.boldLabel);
            if (!ready)
            {
                EditorGUILayout.HelpBox("Ponte de pie con el escalador local que usa este asset.", MessageType.Info);
                return;
            }

            using (new EditorGUILayout.HorizontalScope())
            {
                if (GUILayout.Button("Ataque")) visual.PreviewStagger();
                if (GUILayout.Button("De frente")) visual.PreviewForward();
                if (GUILayout.Button("De espaldas")) visual.PreviewBackward();
                if (GUILayout.Button("Detener")) visual.PreviewStop();
            }
        }
    }
}
