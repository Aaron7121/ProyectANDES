using ANDES.Player;
using UnityEngine;
using UnityEngine.UI;

namespace ANDES.UI
{
    /// <summary>
    /// Barra de vida de cada escalador, el propio y los de los compañeros (S1 · B7, issue #46; GDD 4.7 y 8). Se distingue
    /// del aliento (<see cref="BreathIndicator"/>) por forma y posición, no solo por color: es horizontal, va sobre la
    /// cabeza y está partida en cuatro tramos por muescas. Aparece cuando falta vida y se oculta llena. Greybox: arma su
    /// propio Canvas por código, como el aliento; el HUD definitivo llegará con la interfaz.
    /// </summary>
    [RequireComponent(typeof(ClimberLife), typeof(CharacterController))]
    public class LifeIndicator : MonoBehaviour
    {
        [SerializeField, Tooltip("Muestra la barra de vida.")]
        bool visible = true;

        // Presentación, no ajuste de juego: píxeles en una pantalla de 1080 de alto, que el CanvasScaler escala.
        static readonly Vector2 ReferenceResolution = new(1920f, 1080f);
        static readonly Vector2 BarSize = new(120f, 14f);
        const float HeadClearance = 0.35f; // metros sobre la cabeza
        const float Border = 2f;
        const float OutlineWidth = 1.5f;
        const int Segments = 4;            // muescas cada 25 %: la cantidad se lee también por tramos
        const float NotchWidth = 2f;

        static readonly Color FrameColor = new(0.05f, 0.05f, 0.05f, 0.8f);
        static readonly Color OutlineColor = new(0.95f, 0.95f, 0.9f, 0.9f);
        static readonly Color FillColor = new(0.85f, 0.2f, 0.2f, 1f);

        ClimberLife life;
        CharacterController body;

        GameObject root;
        Canvas canvas;
        RectTransform bar, fill;

        /// <summary>Muestra u oculta la barra. Lo usará el menú de opciones.</summary>
        public bool Visible
        {
            get => visible;
            set => visible = value;
        }

        void Awake()
        {
            life = GetComponent<ClimberLife>();
            body = GetComponent<CharacterController>();
        }

        void OnDestroy()
        {
            if (root != null) Destroy(root);
        }

        void LateUpdate()
        {
            if (!life.IsSpawned) return;

            float amount = life.Normalized;
            Camera view = Camera.main;
            Vector3 head = transform.TransformPoint(body.center + Vector3.up * (body.height / 2f + HeadClearance));
            Vector3 screen = view != null ? view.WorldToScreenPoint(head) : default;
            bool show = visible && view != null && screen.z > 0f && amount < 1f;

            if (root == null)
            {
                if (!show) return;
                Build();
            }

            root.SetActive(show);
            if (!show) return;

            bar.position = (Vector2)screen;
            fill.anchorMax = new Vector2(Mathf.Clamp01(amount), 1f);
        }

        void Build()
        {
            root = new GameObject($"{nameof(LifeIndicator)} ({name})", typeof(Canvas), typeof(CanvasScaler));
            canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;

            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = ReferenceResolution;
            scaler.matchWidthOrHeight = 1f;

            Image frame = NewImage("Marco", root.transform, FrameColor);
            var outline = frame.gameObject.AddComponent<Outline>();
            outline.effectColor = OutlineColor;
            outline.effectDistance = new Vector2(OutlineWidth, -OutlineWidth);
            bar = frame.rectTransform;
            bar.sizeDelta = BarSize;

            RectTransform inside = NewRect("Interior", bar);
            inside.anchorMin = Vector2.zero;
            inside.anchorMax = Vector2.one;
            inside.offsetMin = new Vector2(Border, Border);
            inside.offsetMax = new Vector2(-Border, -Border);

            fill = NewImage("Relleno", inside, FillColor).rectTransform;
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = Vector2.one;
            fill.offsetMin = fill.offsetMax = Vector2.zero;

            // Muescas sobre el relleno, del color del marco: parten la barra en tramos iguales.
            for (int i = 1; i < Segments; i++)
            {
                RectTransform notch = NewImage($"Muesca {i}", inside, FrameColor).rectTransform;
                float x = (float)i / Segments;
                notch.anchorMin = new Vector2(x, 0f);
                notch.anchorMax = new Vector2(x, 1f);
                notch.sizeDelta = new Vector2(NotchWidth, 0f);
            }
        }

        static RectTransform NewRect(string objectName, Transform parent)
        {
            var go = new GameObject(objectName, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        static Image NewImage(string objectName, Transform parent, Color color)
        {
            var image = NewRect(objectName, parent).gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }
    }
}
