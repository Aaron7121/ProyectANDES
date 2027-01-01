using System.Collections.Generic;
using ANDES.Colossus;
using ANDES.Encounter;
using ANDES.Player;
using ANDES.Rope;
using UnityEngine;
using UnityEngine.UI;

namespace ANDES.UI
{
    /// <summary>
    /// Lectura del encuentro en pantalla (S4 · B4, issue #85; GDD 4.4, 4.5 y 8). Solo la dibuja el dueño del escalador:
    /// <list type="bullet">
    /// <item>Arriba, la fase del encuentro con el tiempo y las caídas, y el aviso de la Sacudida en texto.</item>
    /// <item>Debajo, los puntos débiles: cada uno con su forma (círculo, cuadrado o barra, como su pieza en el coloso) y su
    /// nombre. Libre se ve vacío; cargando se llena de abajo arriba; activo, lleno y más grande, con un anillo que se vacía y
    /// los segundos en texto (la ventana de sincronía o el enganche).</item>
    /// <item>Abajo a la izquierda, las anclas que quedan, el tiempo de la tuya con anillo y segundos, y el aviso de que se
    /// suelta; abajo en el centro, los rechazos del anfitrión.</item>
    /// <item>Con un resultado, la pantalla de fin con el tiempo y las caídas. El anfitrión reinicia con R (Start en el
    /// mando); los demás esperan.</item>
    /// </list>
    /// Nada se lee solo por color (GDD 8, Game Accessibility Guidelines): forma, relleno, tamaño y texto. Greybox: arma su
    /// propio Canvas por código, como el aliento y la vida.
    /// </summary>
    [RequireComponent(typeof(ClimberSync), typeof(ClimberInput))]
    [DisallowMultipleComponent]
    public class EncounterHud : MonoBehaviour
    {
        [SerializeField, Tooltip("Muestra la lectura del encuentro.")]
        bool visible = true;

        // Presentación, no ajuste de juego: píxeles en una pantalla de 1080 de alto, que el CanvasScaler escala.
        static readonly Vector2 ReferenceResolution = new(1920f, 1080f);
        const float SlotWidth = 190f;
        const float ActiveScale = 1.15f;
        const int Border = 5;

        static readonly Color TextColor = new(0.97f, 0.97f, 0.93f, 1f);
        static readonly Color ShadowColor = new(0f, 0f, 0f, 0.85f);
        static readonly Color BackColor = new(0.05f, 0.05f, 0.05f, 0.6f);
        static readonly Color FillColor = new(0.95f, 0.95f, 0.9f, 1f);
        static readonly Color PanelColor = new(0.02f, 0.02f, 0.02f, 0.8f);

        ClimberSync sync;
        ClimberInput input;
        ClimberMotor motor;

        GameObject root;
        Text banner, anchors, notice, endTitle, endDetail, endHint;
        RectTransform pointsRow, endPanel, tetherIcon;
        Image tetherRing;
        readonly List<Slot> slots = new();
        WeakPoints slotsFor;

        sealed class Slot
        {
            public RectTransform Icon;
            public Image Fill, Ring;
            public Text Label;
        }

        /// <summary>Muestra u oculta la lectura. Lo usará el menú de opciones.</summary>
        public bool Visible
        {
            get => visible;
            set => visible = value;
        }

        void Awake()
        {
            sync = GetComponent<ClimberSync>();
            input = GetComponent<ClimberInput>();
            motor = GetComponent<ClimberMotor>();
        }

        void OnDestroy()
        {
            if (root != null) Destroy(root);
        }

        void Update()
        {
            // El anfitrión reinicia desde la pantalla de fin (B3 y B4): una pulsación, no repetida (GDD 8).
            EncounterDirector director = EncounterDirector.Current;
            if (director != null && director.CanRestart && sync.IsSpawned && sync.IsOwner && input.RestartPressedThisFrame)
                director.ServerRestart();
        }

        void LateUpdate()
        {
            EncounterDirector director = EncounterDirector.Current;
            bool show = visible && sync.IsSpawned && sync.IsOwner && director != null && director.IsSpawned;
            if (root == null)
            {
                if (!show) return;
                Build();
            }
            root.SetActive(show);
            if (!show) return;

            EncounterState e = director.State;
            double now = director.Now;
            banner.text = Banner(director, e, now);
            ShowPoints(director.WeakPoints, now);
            ShowAnchors(Pitons.Current);
            ShowEnd(director, e);
        }

        // -------------------------------------------------------------------------------------------------------------

        string Banner(EncounterDirector director, in EncounterState e, double now)
        {
            string text = e.Phase switch
            {
                EncounterPhase.Preparation => "Preparación: acércate a la cabeza del coloso para despertarlo",
                EncounterPhase.InProgress =>
                    $"En curso · {EncounterFlow.Clock(director.Elapsed)} · {Falls(e.Falls)}",
                _ => e.Won ? "¡Victoria!" : "Derrota",
            };
            if (e.Phase != EncounterPhase.InProgress) return text;

            ColossusBody body = director.Body;
            ColossusShakeSample shake = body.CurrentShake;
            ColossusShakeParams p = body.States != null ? body.States.Shake : default;
            double tau = now - shake.Start;
            return shake.Stage switch
            {
                ColossusShakeStage.Telegraph => $"{text}\n¡SACUDIDA en {p.TelegraphSeconds - tau:0.0} s! Agárrate",
                ColossusShakeStage.Shake when shake.Lull => $"{text}\n¡AHORA! Trepa",
                ColossusShakeStage.Shake => $"{text}\n¡SACUDIDA! Aférrate",
                _ => text,
            };
        }

        void ShowPoints(WeakPoints points, double now)
        {
            if (points == null || !points.IsSpawned)
            {
                pointsRow.gameObject.SetActive(false);
                return;
            }
            pointsRow.gameObject.SetActive(true);
            if (slotsFor != points || slots.Count != points.Count) BuildSlots(points);

            ulong me = sync.OwnerClientId;
            for (int i = 0; i < slots.Count; i++)
            {
                WeakPointState s = points[i];
                Slot slot = slots[i];
                string name = points.PointName(i);
                string who = s.Stage != WeakPointStage.Idle && s.Climber == me ? " (tú)" : "";
                switch (s.Stage)
                {
                    case WeakPointStage.Charging:
                        slot.Fill.fillAmount = s.Progress(now);
                        slot.Ring.enabled = false;
                        slot.Icon.localScale = Vector3.one;
                        slot.Label.text = $"{name}\ncargando {Mathf.FloorToInt(100f * s.Progress(now))} %{who}";
                        break;
                    case WeakPointStage.Active:
                        slot.Fill.fillAmount = 1f;
                        slot.Ring.enabled = true;
                        slot.Ring.fillAmount = 1f - s.Progress(now); // lo que le queda
                        slot.Icon.localScale = Vector3.one * ActiveScale;
                        slot.Label.text = $"{name}\n{(s.Engaged ? "ENGANCHADO" : "ACTIVO")} {s.Remaining(now):0.0} s{who}";
                        break;
                    default:
                        slot.Fill.fillAmount = 0f;
                        slot.Ring.enabled = false;
                        slot.Icon.localScale = Vector3.one;
                        slot.Label.text = $"{name}\nlibre";
                        break;
                }
            }
        }

        void ShowAnchors(Pitons pitons)
        {
            notice.text = pitons != null ? pitons.Notice : "";
            if (pitons == null || !pitons.IsSpawned)
            {
                anchors.text = "";
                tetherIcon.gameObject.SetActive(false);
                return;
            }

            PitonTuning tuning = pitons.Tuning;
            string text = $"Anclas: {pitons.Left}/{tuning.maxPerEncounter}";
            int mine = pitons.IndexTetheredTo(sync.OwnerClientId);
            if (pitons.TryGetWeakestPartnerTie(sync.OwnerClientId, out PartnerTie weakest))
            {
                text += PartnerText(pitons, tuning, weakest);
            }
            else if (mine < 0)
            {
                text += AnchorHint(pitons, tuning);
                tetherIcon.gameObject.SetActive(false);
            }
            else
            {
                PitonState p = pitons[mine];
                float remaining = (float)p.Remaining(pitons.Now);
                float lifetime = p.Lifetime;
                bool fraying = remaining <= tuning.warningSeconds;
                int tied = pitons.TiesOn(p.Id);
                text += fraying ? $"\n¡TU ANCLA SE SUELTA! {remaining:0.0} s" : $"\nAtado · {Mathf.CeilToInt(remaining)} s";
                if (tied >= 2) text += $" · cordada de {tied}, se gasta ×{tied}";
                bool hanging = motor != null && motor.State == ClimberState.Hang;
                if (hanging && tied >= 2) text += "\nTe sostiene un compañero agarrado: si se suelta, caes";
                if (pitons.IsHolding(sync.OwnerClientId)) text += "\nSOSTIENES LA CORDADA: no te sueltes";
                text += hanging
                    ? "\nColgado: stick para balancearte · mantén Espacio (A) para subir y Mayús (LB) para bajar" +
                      "\nQ (Y): soltarte con impulso hacia donde apuntes"
                    : "\nQ (Y): soltarte";
                tetherIcon.gameObject.SetActive(true);
                tetherRing.fillAmount = lifetime > 0f ? Mathf.Clamp01(remaining / lifetime) : 0f;
                // Al deshilacharse, el anillo late: se nota sin leer y sin color.
                float beat = fraying ? 1f + 0.2f * Mathf.Abs(Mathf.Sin(Time.time * 5f * Mathf.PI)) : 1f;
                tetherIcon.localScale = Vector3.one * beat;
            }
            anchors.text = text;
        }

        // En una cordada entre compañeros: cuántos van, la resistencia de su tramo más gastado (solo se gasta con alguien
        // colgado), quién sostiene a quién y qué hace la acción del ancla. El anillo es la resistencia de ese tramo.
        string PartnerText(Pitons pitons, PitonTuning tuning, in PartnerTie weakest)
        {
            ulong me = sync.OwnerClientId;
            int size = pitons.RopeSize(me);
            int mineTies = pitons.PartnerCountOf(me);
            float remaining = (float)weakest.Remaining(pitons.Now);
            bool fraying = remaining <= tuning.warningSeconds;
            string where = mineTies >= 2 ? "en medio" : "en un extremo";
            string text = $"\nCordada de {size} · vas {where}";
            text += fraying
                ? $"\n¡UN TRAMO SE ROMPE! {remaining:0.0} s"
                : $" · tu tramo resiste {Mathf.CeilToInt(remaining)} s" + (weakest.Loaded ? " (cargado)" : " (sin carga)");
            bool hanging = motor != null && motor.State == ClimberState.Hang;
            if (pitons.HangsByCounterweight(me))
                text += "\nCONTRAPESO: la cornisa os sostiene a los dos mientras aguante el tramo";
            else if (hanging) text += "\nTe sostiene la cordada: si se sueltan o se rompe el tramo, caes";
            else if (!pitons.AnyoneBears(me)) text += "\nAhora nadie de la cordada puede sostenerte";
            if (pitons.IsHoldingPartner(me)) text += "\nSOSTIENES A UN COMPAÑERO: te cuesta aliento, no te sueltes";
            text += hanging
                ? "\nColgado: stick para balancearte · mantén Espacio (A) para subir y Mayús (LB) para bajar" +
                  "\nQ (Y): soltarte con impulso hacia donde apuntes"
                : mineTies >= 2
                    ? "\nQ (Y): desatarte (la cordada queda partida en dos)"
                    : "\nQ (Y): desatarte de la cordada";
            tetherIcon.gameObject.SetActive(true);
            tetherRing.fillAmount = weakest.Resistance > 0f ? Mathf.Clamp01(remaining / weakest.Resistance) : 0f;
            float beat = fraying ? 1f + 0.2f * Mathf.Abs(Mathf.Sin(Time.time * 5f * Mathf.PI)) : 1f;
            tetherIcon.localScale = Vector3.one * beat;
            return text;
        }

        // Sin atar: qué hará la acción del ancla. Con un compañero libre más cerca que cualquier ancla al alcance
        // (agarrado o de pie), atarse a él; agarrado y con una cerca, atarse a ella (aunque tenga atados); si no, clavar
        // una nueva.
        string AnchorHint(Pitons pitons, PitonTuning tuning)
        {
            bool gripping = motor != null && motor.State == ClimberState.Climb;
            bool standing = motor != null && motor.State is ClimberState.Walk or ClimberState.Rest;
            int near = gripping ? pitons.IndexInReach(motor.RopeChest) : -1;
            if (gripping || standing)
            {
                ulong partner = pitons.PartnerInReach(motor.RopeChest, sync.OwnerClientId, out float distance);
                bool pitonCloser = near >= 0 &&
                                   Vector3.Distance(pitons.WorldPosition(pitons[near]), motor.RopeChest) < distance;
                if (partner != PitonHost.Nobody && !pitonCloser)
                {
                    int size = pitons.RopeSize(partner);
                    string rope = size > 1 ? $" (a su cordada de {size})" : "";
                    return $"\nQ (Y): atarte a tu compañero{rope} · {tuning.partnerTieCost:0} de aliento";
                }
            }
            if (!gripping)
                return "\nAgárrate y pulsa Q (Y en el mando) para clavar un ancla o atarte a una cercana" +
                       "\nJunto a un compañero con un extremo libre, agarrado o de pie: Q (Y) para atarte a él";
            if (near >= 0)
            {
                int tied = pitons.TiesOn(pitons[near].Id);
                string who = tied == 0 ? "" : tied == 1 ? " (con 1 atado: cordada)" : $" (con {tied} atados: cordada)";
                return $"\nQ (Y): atarte al ancla cercana{who} · {tuning.tetherCost:0} de aliento";
            }
            return pitons.Left > 0 ? "\nQ (Y): clavar un ancla aquí" : "\nNo quedan anclas en este encuentro";
        }

        void ShowEnd(EncounterDirector director, in EncounterState e)
        {
            bool over = e.Phase is EncounterPhase.Victory or EncounterPhase.Defeat or EncounterPhase.End;
            endPanel.gameObject.SetActive(over);
            if (!over) return;
            endTitle.text = e.Won ? "VICTORIA" : "DERROTA";
            endDetail.text = $"Tiempo {EncounterFlow.Clock(e.Seconds)} · {Falls(e.Falls)}";
            endHint.text = director.IsServer
                ? "Pulsa R (Start en el mando) para reiniciar"
                : "Esperando a que el anfitrión reinicie";
        }

        static string Falls(int n) => n == 1 ? "1 caída" : $"{n} caídas";

        // -------------------------------------------------------------------------------------------------------------

        void Build()
        {
            root = new GameObject($"{nameof(EncounterHud)} ({name})", typeof(Canvas), typeof(CanvasScaler));
            var canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10; // sobre el aliento y la vida

            var scaler = root.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = ReferenceResolution;
            scaler.matchWidthOrHeight = 1f;

            banner = NewText("Fase", root.transform, 30, TextAnchor.UpperCenter);
            Place(banner.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -24f), new Vector2(1200f, 80f));

            pointsRow = NewRect("Puntos débiles", root.transform);
            Place(pointsRow, new Vector2(0.5f, 1f), new Vector2(0f, -150f), new Vector2(SlotWidth * 3f, 140f));

            anchors = NewText("Anclas", root.transform, 24, TextAnchor.LowerLeft);
            Place(anchors.rectTransform, new Vector2(0f, 0f), new Vector2(130f, 40f), new Vector2(760f, 110f), new Vector2(0f, 0f));

            tetherIcon = NewRect("Tiempo del ancla", root.transform);
            Place(tetherIcon, new Vector2(0f, 0f), new Vector2(40f, 40f), new Vector2(72f, 72f), new Vector2(0f, 0f));
            NewImage("Fondo", tetherIcon, Shapes.Get(WeakPointShape.Sphere, Shapes.Kind.Fill), BackColor);
            tetherRing = NewImage("Anillo", tetherIcon, Shapes.Get(WeakPointShape.Sphere, Shapes.Kind.Ring), FillColor);
            Radial(tetherRing);

            notice = NewText("Aviso", root.transform, 28, TextAnchor.MiddleCenter);
            Place(notice.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 190f), new Vector2(1200f, 50f));

            Image panel = NewImage("Fin", root.transform, null, PanelColor);
            endPanel = panel.rectTransform;
            Place(endPanel, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(720f, 300f));
            endTitle = NewText("Resultado", endPanel, 72, TextAnchor.MiddleCenter);
            Place(endTitle.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -80f), new Vector2(700f, 100f));
            endDetail = NewText("Tiempo y caídas", endPanel, 34, TextAnchor.MiddleCenter);
            Place(endDetail.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, -10f), new Vector2(700f, 50f));
            endHint = NewText("Reinicio", endPanel, 26, TextAnchor.MiddleCenter);
            Place(endHint.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 50f), new Vector2(700f, 40f));
            endPanel.gameObject.SetActive(false);
        }

        void BuildSlots(WeakPoints points)
        {
            foreach (Transform child in pointsRow) Destroy(child.gameObject);
            slots.Clear();
            slotsFor = points;
            int n = points.Count;
            EncounterTuning tuning = points.Tuning;
            for (int i = 0; i < n; i++)
            {
                WeakPointShape shape = tuning != null && i < tuning.PointCount ? tuning.points[i].shape : WeakPointShape.Sphere;
                float x = (i - (n - 1) * 0.5f) * SlotWidth;

                RectTransform icon = NewRect($"Punto {i + 1}", pointsRow);
                Vector2 size = Shapes.Size(shape);
                Place(icon, new Vector2(0.5f, 1f), new Vector2(x, -size.y * 0.5f - 12f), size);

                Image ring = NewImage("Anillo", icon, Shapes.Get(WeakPointShape.Sphere, Shapes.Kind.Ring), FillColor);
                ring.rectTransform.sizeDelta = Vector2.one * (Mathf.Max(size.x, size.y) + 26f);
                Radial(ring);
                NewImage("Fondo", icon, Shapes.Get(shape, Shapes.Kind.Fill), BackColor).rectTransform.sizeDelta = size;
                Image fill = NewImage("Relleno", icon, Shapes.Get(shape, Shapes.Kind.Fill), FillColor);
                fill.rectTransform.sizeDelta = size;
                fill.type = Image.Type.Filled;
                fill.fillMethod = Image.FillMethod.Vertical;
                fill.fillOrigin = (int)Image.OriginVertical.Bottom;
                NewImage("Contorno", icon, Shapes.Get(shape, Shapes.Kind.Frame), FillColor).rectTransform.sizeDelta = size;

                Text label = NewText("Estado", pointsRow, 20, TextAnchor.UpperCenter);
                Place(label.rectTransform, new Vector2(0.5f, 1f), new Vector2(x, -size.y - 50f), new Vector2(SlotWidth, 50f));

                slots.Add(new Slot { Icon = icon, Fill = fill, Ring = ring, Label = label });
            }
        }

        static void Radial(Image image)
        {
            image.type = Image.Type.Filled;
            image.fillMethod = Image.FillMethod.Radial360;
            image.fillOrigin = (int)Image.Origin360.Top;
            image.fillClockwise = true; // el arco empieza arriba y avanza como las agujas, como el anillo de la pieza
        }

        static void Place(RectTransform rect, Vector2 anchor, Vector2 position, Vector2 size, Vector2? pivot = null)
        {
            rect.anchorMin = rect.anchorMax = anchor;
            rect.pivot = pivot ?? new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
        }

        static RectTransform NewRect(string objectName, Transform parent)
        {
            var go = new GameObject(objectName, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        static Image NewImage(string objectName, Transform parent, Sprite sprite, Color color)
        {
            var image = NewRect(objectName, parent).gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        static Font font;

        static Text NewText(string objectName, Transform parent, int size, TextAnchor alignment)
        {
            if (font == null) font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            var text = NewRect(objectName, parent).gameObject.AddComponent<Text>();
            text.font = font;
            text.fontSize = size;
            text.alignment = alignment;
            text.color = TextColor;
            text.raycastTarget = false;
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            text.verticalOverflow = VerticalWrapMode.Overflow;
            var shadow = text.gameObject.AddComponent<Outline>(); // se lee sobre cielo claro y roca oscura
            shadow.effectColor = ShadowColor;
            shadow.effectDistance = new Vector2(2f, -2f);
            return text;
        }

        /// <summary>
        /// Formas de los iconos, generadas una vez por proceso (sin assets): círculo para la esfera, cuadrado para el cubo y
        /// barra para el cilindro, como la pieza de cada punto en el coloso.
        /// </summary>
        static class Shapes
        {
            public enum Kind { Fill, Frame, Ring }

            static readonly Dictionary<(WeakPointShape, Kind), Sprite> cache = new();

            public static Vector2 Size(WeakPointShape shape) =>
                shape == WeakPointShape.Cylinder ? new Vector2(96f, 44f) : new Vector2(64f, 64f);

            public static Sprite Get(WeakPointShape shape, Kind kind)
            {
                if (cache.TryGetValue((shape, kind), out Sprite sprite) && sprite != null) return sprite;
                Vector2 size = kind == Kind.Ring ? new Vector2(96f, 96f) : Size(shape);
                int w = (int)size.x, h = (int)size.y;
                bool round = shape == WeakPointShape.Sphere || kind == Kind.Ring;
                int border = kind == Kind.Ring ? 7 : Border;
                var texture = new Texture2D(w, h, TextureFormat.RGBA32, false)
                {
                    name = $"Icono {shape} {kind}", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear,
                };
                var pixels = new Color32[w * h];
                const int Samples = 4; // 4×4 por píxel: bordes suaves
                for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    int hits = 0;
                    for (int sy = 0; sy < Samples; sy++)
                    for (int sx = 0; sx < Samples; sx++)
                    {
                        float px = x + (sx + 0.5f) / Samples, py = y + (sy + 0.5f) / Samples;
                        bool outer = Inside(round, px, py, w, h, 0f);
                        bool inner = kind != Kind.Fill && Inside(round, px, py, w, h, border);
                        if (outer && !inner) hits++;
                    }
                    pixels[y * w + x] = new Color32(255, 255, 255, (byte)(255 * hits / (Samples * Samples)));
                }
                texture.SetPixels32(pixels);
                texture.Apply(false, true);
                sprite = Sprite.Create(texture, new Rect(0f, 0f, w, h), new Vector2(0.5f, 0.5f), 100f);
                cache[(shape, kind)] = sprite;
                return sprite;
            }

            static bool Inside(bool round, float x, float y, int w, int h, float inset)
            {
                float ax = w * 0.5f - inset, ay = h * 0.5f - inset;
                if (ax <= 0f || ay <= 0f) return false;
                float dx = x - w * 0.5f, dy = y - h * 0.5f;
                if (!round) return Mathf.Abs(dx) <= ax && Mathf.Abs(dy) <= ay;
                return dx * dx / (ax * ax) + dy * dy / (ay * ay) <= 1f;
            }
        }
    }
}
