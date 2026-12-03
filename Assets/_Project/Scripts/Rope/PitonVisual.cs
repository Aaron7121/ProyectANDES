using UnityEngine;

namespace ANDES.Rope
{
    /// <summary>
    /// Lo que se ve de un ancla, solo local (S4 · B5, issue #88): un taco greybox clavado, un anillo que se vacía con su
    /// tiempo y los segundos en texto. La cuerda de cada atado la dibuja <see cref="RopeLine"/>. Se lee sin color (GDD 8):
    /// en los últimos segundos el texto dice que se suelta, y con varios atados dice cuántos y lo rápido que se gasta. Sin
    /// colisionadores: nada de esto se agarra ni se pisa.
    /// </summary>
    sealed class PitonVisual
    {
        internal const int IgnoreRaycastLayer = 2;
        const float FrayPulseHz = 5f;

        readonly PitonTuning tuning;
        readonly GameObject root;
        readonly Transform label;
        readonly LineRenderer ring;
        readonly TextMesh text;

        public PitonVisual(PitonTuning tuning)
        {
            this.tuning = tuning;
            root = new GameObject("Ancla") { layer = IgnoreRaycastLayer };

            GameObject block = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(block.GetComponent<Collider>()); // ya: ningún rayo del agarre ni de la cuerda lo ve
            block.name = "Taco";
            block.layer = IgnoreRaycastLayer;
            block.transform.SetParent(root.transform, false);
            block.transform.localScale = new Vector3(0.12f, 0.12f, 0.25f);

            ring = NewLine("Tiempo", root.transform, false);
            ring.widthMultiplier = 0.04f;

            label = NewLabel("Segundos", root.transform, out text);
        }

        /// <summary>
        /// Coloca el ancla para este frame. <paramref name="remaining"/> y <paramref name="lifetime"/>: segundos que le
        /// quedan y que dura a ritmo 1; <paramref name="tied"/>: cuántos están atados (con 2 o más se gasta más rápido).
        /// </summary>
        public void Show(Vector3 anchor, float remaining, float lifetime, int tied, Camera view)
        {
            root.transform.position = anchor;
            Color color = Tint(tuning, remaining, out _);
            if (view != null)
            {
                Quaternion facing = Quaternion.LookRotation(view.transform.forward, view.transform.up);
                ring.transform.rotation = facing;
                label.rotation = facing;
            }
            DrawRing(lifetime > 0f ? remaining / lifetime : 0f, color);
            label.localPosition = Vector3.up * (tuning.ringRadius + 0.08f);
            string time = remaining <= tuning.warningSeconds ? $"¡Se suelta! {remaining:0.0} s" : $"{Mathf.CeilToInt(remaining)} s";
            text.text = tied >= 2 ? $"{time}\ncordada de {tied} · ×{tied}" : time;
            text.color = color;
        }

        public void Destroy()
        {
            if (root != null) Object.Destroy(root);
        }

        /// <summary>Lo enciende o lo apaga sin destruirlo: el pool de <see cref="Pitons"/> lo reutiliza (ADR-027).</summary>
        public void SetActive(bool active)
        {
            if (root != null) root.SetActive(active);
        }

        /// <summary>
        /// El color del ancla y de su cuerda con el tiempo que le queda: en los últimos segundos late hacia el color de
        /// rotura (<paramref name="pulse"/> de 0 a 1; el texto lo dice también, GDD 8).
        /// </summary>
        internal static Color Tint(PitonTuning tuning, float remaining, out float pulse)
        {
            if (remaining > tuning.warningSeconds)
            {
                pulse = 0f;
                return tuning.ropeColor;
            }
            pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * FrayPulseHz * 2f * Mathf.PI);
            return Color.Lerp(tuning.ropeColor, tuning.frayColor, 0.5f + 0.5f * pulse);
        }

        // Arco que empieza arriba y se vacía en el sentido contrario a las agujas: lo que le queda al ancla.
        void DrawRing(float arc, Color color)
        {
            arc = Mathf.Clamp01(arc);
            if (arc <= 0f)
            {
                ring.enabled = false;
                return;
            }
            const int Full = 32;
            int segments = Mathf.Max(1, Mathf.RoundToInt(Full * arc));
            float step = 2f * Mathf.PI / Full;
            ring.enabled = true;
            ring.positionCount = segments + 1;
            for (int i = 0; i <= segments; i++)
            {
                float a = Mathf.PI * 0.5f - Mathf.Min(i * step, arc * 2f * Mathf.PI);
                ring.SetPosition(i, new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * tuning.ringRadius);
            }
            ring.startColor = color;
            ring.endColor = color;
        }

        internal static LineRenderer NewLine(string name, Transform parent, bool world)
        {
            var go = new GameObject(name) { layer = IgnoreRaycastLayer };
            go.transform.SetParent(parent, false);
            var line = go.AddComponent<LineRenderer>();
            line.useWorldSpace = world;
            line.numCapVertices = 2;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            line.sharedMaterial = LineMaterial();
            return line;
        }

        internal static Transform NewLabel(string name, Transform parent, out TextMesh text)
        {
            var labelObject = new GameObject(name) { layer = IgnoreRaycastLayer };
            labelObject.transform.SetParent(parent, false);
            text = labelObject.AddComponent<TextMesh>();
            text.anchor = TextAnchor.LowerCenter;
            text.alignment = TextAlignment.Center;
            text.fontSize = 48;
            text.characterSize = 0.02f;
            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (font != null)
            {
                text.font = font;
                labelObject.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            }
            return labelObject.transform;
        }

        static Material lineMaterial;

        // Sin luz y con el color de los vértices, como el anillo de los puntos débiles.
        static Material LineMaterial()
        {
            if (lineMaterial != null) return lineMaterial;
            Shader shader = Shader.Find("Sprites/Default") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (shader != null) lineMaterial = new Material(shader) { name = "Cuerda y anillo del ancla" };
            return lineMaterial;
        }
    }
}
