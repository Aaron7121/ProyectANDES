using ANDES.Player;
using UnityEngine;
using UnityEngine.UI;

namespace ANDES.UI
{
    /// <summary>
    /// Indicador visual opcional del aliento (S1 · B5, issue #31; GDD 7 y 8): una barra vertical junto al pecho de cada
    /// escalador, el propio y los de los compañeros (C2, issue #32: lo ven para decidir si ceder aliento). Aparece al
    /// gastar aliento y desaparece al llenarse, como la rueda de estamina de Breath of the Wild, para no cargar la
    /// pantalla. Nada depende solo del color (GDD 8): la cantidad se
    /// lee por la altura del relleno, y agotado se ve porque el relleno se estrecha y una marca indica hasta dónde
    /// tiene que recuperarse. Greybox: arma su propio Canvas por código; el HUD definitivo llegará con la interfaz.
    /// </summary>
    [RequireComponent(typeof(ClimberSync), typeof(CharacterController))]
    public class BreathIndicator : MonoBehaviour
    {
        [SerializeField, Tooltip("Muestra el indicador. Es opcional (GDD 8): la lectura principal será el cuerpo del " +
                                 "personaje (respiración, postura). Mientras no haya animaciones, es la única lectura.")]
        bool visible = true;

        // Presentación, no ajuste de juego: píxeles en una pantalla de 1080 de alto, que el CanvasScaler escala.
        static readonly Vector2 ReferenceResolution = new(1920f, 1080f);
        static readonly Vector2 BarSize = new(16f, 110f);
        static readonly Vector2 ScreenOffset = new(96f, 0f); // a la derecha del pecho, fuera del cuerpo
        const float Border = 2f;
        const float OutlineWidth = 1.5f;
        const float MarkHeight = 3f;
        const float ExhaustedFillWidth = 0.4f; // fracción del ancho interior cuando está agotado

        // Marco oscuro con contorno claro: se lee sobre cielo, roca clara y pared en sombra.
        static readonly Color FrameColor = new(0.05f, 0.05f, 0.05f, 0.8f);
        static readonly Color OutlineColor = new(0.95f, 0.95f, 0.9f, 0.9f);
        static readonly Color FillColor = new(0.95f, 0.95f, 0.9f, 1f);
        static readonly Color ExhaustedColor = new(1f, 0.55f, 0.15f, 1f);

        ClimberSync sync;
        CharacterController body;

        GameObject root;
        Canvas canvas;
        RectTransform bar, fill, mark;
        Image fillImage;

        /// <summary>Muestra u oculta el indicador. Lo usará el menú de opciones.</summary>
        public bool Visible
        {
            get => visible;
            set => visible = value;
        }

        void Awake()
        {
            sync = GetComponent<ClimberSync>();
            body = GetComponent<CharacterController>();
        }

        void OnDestroy()
        {
            if (root != null) Destroy(root);
        }

        void LateUpdate()
        {
            // El aliento del dueño, o el replicado si es un compañero (solo lectura).
            if (!sync.IsSpawned) return;

            float amount = sync.BreathNormalized;
            Camera view = Camera.main;
            Vector3 screen = view != null ? view.WorldToScreenPoint(transform.TransformPoint(body.center)) : default;
            bool show = visible && view != null && screen.z > 0f && amount < 1f;

            if (root == null)
            {
                if (!show) return;
                Build();
            }

            root.SetActive(show);
            if (!show) return;

            bar.position = (Vector2)screen + ScreenOffset * canvas.scaleFactor;

            bool exhausted = sync.BreathExhausted;
            float margin = exhausted ? (1f - ExhaustedFillWidth) * 0.5f : 0f;
            fill.anchorMin = new Vector2(margin, 0f);
            fill.anchorMax = new Vector2(1f - margin, amount);
            fillImage.color = exhausted ? ExhaustedColor : FillColor;

            mark.gameObject.SetActive(exhausted);
            float recovered = sync.BreathRecoveryFraction;
            mark.anchorMin = new Vector2(0f, recovered);
            mark.anchorMax = new Vector2(1f, recovered);
        }

        void Build()
        {
            root = new GameObject($"{nameof(BreathIndicator)} ({name})", typeof(Canvas), typeof(CanvasScaler));
            canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;

            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = ReferenceResolution;
            scaler.matchWidthOrHeight = 1f; // escala con el alto de la pantalla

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

            fillImage = NewImage("Relleno", inside, FillColor);
            fill = fillImage.rectTransform;
            fill.offsetMin = fill.offsetMax = Vector2.zero;

            mark = NewImage("Umbral", inside, FillColor).rectTransform;
            mark.sizeDelta = new Vector2(2f * Border, MarkHeight); // sobresale del marco para verse sobre el relleno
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
