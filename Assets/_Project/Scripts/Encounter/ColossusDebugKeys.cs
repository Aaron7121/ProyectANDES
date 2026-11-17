using ANDES.Colossus;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ANDES.Encounter
{
    /// <summary>
    /// Teclas de depuración de la máquina de estados del coloso (S3 · B3, issue #69): en el anfitrión, F5 lo despierta y
    /// F6 lo resuelve. Sustituyen al disparador del encuentro y a la victoria, que llegan en el S4. En todas las máquinas
    /// muestra un rótulo con la fase y los segundos que lleva, para comparar ventanas: el estado se lee en texto, no solo
    /// en la pose (GDD 8).
    /// </summary>
    [RequireComponent(typeof(ColossusBody))]
    [DisallowMultipleComponent]
    public class ColossusDebugKeys : MonoBehaviour
    {
        [SerializeField, Tooltip("Muestra el rótulo con la fase arriba a la derecha.")]
        bool showLabel = true;

        ColossusBody body;
        GUIStyle style;

        void Awake() => body = GetComponent<ColossusBody>();

        void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || !body.IsSpawned || !body.IsServer) return;
            if (keyboard.f5Key.wasPressedThisFrame) body.RequestAwaken();
            if (keyboard.f6Key.wasPressedThisFrame) body.RequestResolution();
        }

        void OnGUI()
        {
            if (!showLabel || !body.IsSpawned) return;
            style ??= new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 14, wordWrap = true };

            ColossusState s = body.State;
            double time = body.SampleTime;
            ColossusPhase phase = ColossusStates.PhaseAt(s, time);
            double start = phase == s.Phase ? s.StartTime : s.FromStartTime;
            string text = $"Coloso: {Name(phase)} · {System.Math.Max(0.0, time - start):0} s";
            if (phase != s.Phase) text += $"\n{Name(s.Phase)} en {s.StartTime - time:0.0} s";
            if (body.IsServer)
            {
                if (body.ResolutionPending) text += "\nResolución pedida: espera a que acabe el Despertar";
                if (s.Phase == ColossusPhase.Calm) text += "\nF5: Despertar";
                else if (s.Phase is ColossusPhase.Awaken or ColossusPhase.Chaos or ColossusPhase.Walk)
                    text += "\nF6: Resolución";
            }

            const float width = 300f;
            GUI.Box(new Rect(Screen.width - width - 10f, 10f, width, style.CalcHeight(new GUIContent(text), width)),
                text, style);
        }

        static string Name(ColossusPhase phase) => phase switch
        {
            ColossusPhase.Rest => "Reposo",
            ColossusPhase.TestPose => "Pose de prueba",
            ColossusPhase.Walk => "Caminata",
            ColossusPhase.Calm => "Calma",
            ColossusPhase.Awaken => "Despertar",
            ColossusPhase.Chaos => "Caos",
            ColossusPhase.Resolution => "Resolución",
            _ => phase.ToString(),
        };
    }
}
