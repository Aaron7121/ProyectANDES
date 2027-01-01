using ANDES.Colossus;
using ANDES.Core;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ANDES.Encounter
{
    /// <summary>
    /// Teclas de depuración de la máquina de estados del coloso (S3 · B3, issue #69): en el anfitrión, F5 lo despierta y
    /// F6 lo resuelve sin victoria. El encuentro (B3, issue #84) despierta al coloso por cercanía; F5 queda para depurar. La victoria la
    /// declara <see cref="WeakPoints"/> con los puntos activos a la vez (B2, issue #83). F7 lanza una Sacudida
    /// en Caos (B4, issue #70) sin esperar a la de la semilla. En todas las máquinas muestra un rótulo con la fase, los
    /// segundos que lleva y la Sacudida, para comparar ventanas: el estado se lee en texto, no solo en la pose ni en el
    /// sonido (GDD 8). Con <see cref="WeakPoints"/> en el coloso, añade el estado de cada punto débil y lo que el jugador
    /// local tiene al alcance (S4 · B1, issue #82).
    /// </summary>
    [RequireComponent(typeof(ColossusBody))]
    [DisallowMultipleComponent]
    public class ColossusDebugKeys : MonoBehaviour
    {
        [SerializeField, Tooltip("Muestra el rótulo con la fase arriba a la derecha.")]
        bool showLabel = true;

        ColossusBody body;
        WeakPoints weakPoints;
        EncounterDirector director;
        string lastDecision; // la última decisión de la IA del coloso, recibida por el EventBus (ADR-025, ADR-026)
        GUIStyle style;

        void Awake()
        {
            body = GetComponent<ColossusBody>();
            weakPoints = GetComponent<WeakPoints>();
            director = GetComponent<EncounterDirector>();
        }

        void OnEnable() => EventBus.Subscribe<ColossusDecided>(OnDecided);

        void OnDisable() => EventBus.Unsubscribe<ColossusDecided>(OnDecided);

        void OnDecided(ColossusDecided e) => lastDecision = $"{(e.Intent == ColossusIntent.Shake ? "Sacudida" : "Despertar")}" +
                                                            $" por {e.Reason} (t={e.Time:0})";

        void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || !body.IsSpawned || !body.IsServer) return;
            if (keyboard.f5Key.wasPressedThisFrame) body.RequestAwaken();
            if (keyboard.f6Key.wasPressedThisFrame) body.RequestResolution();
            if (keyboard.f7Key.wasPressedThisFrame && !body.RequestShake())
                Debug.Log($"[{nameof(ColossusDebugKeys)}] F7: solo en Caos y sin otra Sacudida en curso o a punto de " +
                          "empezar.", this);
            if (director == null) return;
            if (keyboard.f8Key.wasPressedThisFrame) director.ServerDefeat(); // hasta el B6 (todos incapacitados)
            if (keyboard.f9Key.wasPressedThisFrame) director.ServerRestart(force: true);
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
            text += Shake(body.CurrentShake, time);
            if (body.IsServer)
            {
                if (body.ResolutionPending) text += "\nResolución pedida: espera a que acabe el Despertar";
                if (s.Phase == ColossusPhase.Calm) text += "\nF5: Despertar";
                else if (s.Phase is ColossusPhase.Awaken or ColossusPhase.Walk) text += "\nF6: Resolución";
                else if (s.Phase == ColossusPhase.Chaos) text += "\nF6: Resolución · F7: Sacudida ya";
                if (director != null) text += "\nF8: Derrota · F9: Reiniciar";
            }
            if (director != null && director.IsSpawned)
            {
                EncounterState e = director.State;
                text += $"\nEncuentro: {e.Phase} · {EncounterFlow.Clock(director.Elapsed)} · {e.Falls} caídas";
            }
            if (weakPoints != null && weakPoints.IsSpawned) text += "\n" + weakPoints.DebugText(time);
            if (director != null && body.IsServer)
            {
                text += "\n" + director.Agent.DebugText();
                if (lastDecision != null) text += "\nÚltima decisión: " + lastDecision;
            }

            const float width = 320f;
            GUI.Box(new Rect(Screen.width - width - 10f, 10f, width, style.CalcHeight(new GUIContent(text), width)),
                text, style);
        }

        // La Sacudida en texto: el aviso y la Sacudida en mayúsculas, para que se lean de un vistazo.
        string Shake(in ColossusShakeSample shake, double time)
        {
            ColossusShakeParams p = body.States != null ? body.States.Shake : default;
            double tau = time - shake.Start;
            switch (shake.Stage)
            {
                case ColossusShakeStage.Telegraph:
                    return $"\n¡AVISO DE SACUDIDA! Agárrate · {p.TelegraphSeconds - tau:0.0} s";
                case ColossusShakeStage.Shake:
                    return $"\n{(shake.Lull ? "RESPIRO: ¡trepa!" : "¡SACUDIDA!")} · " +
                           $"{p.TelegraphSeconds + p.SpanSeconds - tau:0.0} s";
                case ColossusShakeStage.Recovery:
                    return "\nSacudida: se endereza";
                default:
                    return double.IsInfinity(shake.Next) ? "" : $"\nPróxima Sacudida en {shake.Next - time:0} s";
            }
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
