using UnityEngine;

namespace ANDES.Rope
{
    /// <summary>
    /// Lo que se ve de un ancla, solo local (S4 · B5, issue #88): un taco greybox clavado, un anillo que se vacía con su
    /// tiempo, los segundos en texto y la cuerda hasta quien está atado, simulada con verlet en cada máquina (CLAUDE.md: la
    /// cuerda no viaja por la red). Se lee sin color (GDD 8): en los últimos segundos la cuerda tiembla y el texto dice que
    /// se suelta; al tensarse en una caída da un tirón visible. Sin colisionadores: nada de esto se agarra ni se pisa.
    /// </summary>
    sealed class PitonVisual
    {
        const int IgnoreRaycastLayer = 2;
        const float Damping = 0.985f;
        const float SnapSeconds = 0.3f;
        const float FrayPulseHz = 5f;

        readonly PitonTuning tuning;
        readonly GameObject root;
        readonly Transform marker;
        readonly Transform label;
        readonly LineRenderer ring;
        readonly LineRenderer rope;
        readonly TextMesh text;
        readonly Vector3[] points;
        readonly Vector3[] previous;
        bool ropeLive;
        float snapUntil;

        public PitonVisual(PitonTuning tuning)
        {
            this.tuning = tuning;
            root = new GameObject("Ancla") { layer = IgnoreRaycastLayer };

            GameObject block = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(block.GetComponent<Collider>()); // ya: ningún rayo del agarre lo ve
            block.name = "Taco";
            block.layer = IgnoreRaycastLayer;
            marker = block.transform;
            marker.SetParent(root.transform, false);
            marker.localScale = new Vector3(0.12f, 0.12f, 0.25f);

            ring = NewLine("Tiempo", root.transform, false);
            ring.widthMultiplier = 0.04f;

            var labelObject = new GameObject("Segundos") { layer = IgnoreRaycastLayer };
            label = labelObject.transform;
            label.SetParent(root.transform, false);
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

            rope = NewLine("Cuerda", root.transform, true);
            int segments = Mathf.Max(2, tuning.ropeSegments);
            points = new Vector3[segments + 1];
            previous = new Vector3[segments + 1];
            rope.positionCount = points.Length;
            rope.enabled = false;
        }

        /// <summary>
        /// Coloca el ancla y su cuerda para este frame. <paramref name="end"/>: el extremo en el escalador atado, o null si
        /// nadie está atado. <paramref name="remaining"/> y <paramref name="lifetime"/>: segundos que le quedan y que dura.
        /// </summary>
        public void Show(Vector3 anchor, Vector3? end, float remaining, float lifetime, float deltaTime, Camera view)
        {
            root.transform.position = anchor;
            bool fraying = remaining <= tuning.warningSeconds;
            float pulse = fraying ? 0.5f + 0.5f * Mathf.Sin(Time.time * FrayPulseHz * 2f * Mathf.PI) : 0f;
            Color color = fraying ? Color.Lerp(tuning.ropeColor, tuning.frayColor, 0.5f + 0.5f * pulse) : tuning.ropeColor;

            if (view != null)
            {
                Quaternion facing = Quaternion.LookRotation(view.transform.forward, view.transform.up);
                ring.transform.rotation = facing;
                label.rotation = facing;
            }
            DrawRing(lifetime > 0f ? remaining / lifetime : 0f, color);
            label.localPosition = Vector3.up * (tuning.ringRadius + 0.08f);
            text.text = fraying ? $"¡Se suelta! {remaining:0.0} s" : $"{Mathf.CeilToInt(remaining)} s";
            text.color = color;

            if (end == null)
            {
                rope.enabled = false;
                ropeLive = false;
                return;
            }
            Simulate(anchor, end.Value, deltaTime);
            rope.enabled = true;
            rope.SetPositions(points);
            float width = tuning.ropeWidth * (1f + 0.6f * pulse);
            if (Time.time < snapUntil) width *= 2f; // el tirón de la caída
            rope.widthMultiplier = width;
            rope.startColor = color;
            rope.endColor = color;
        }

        /// <summary>La cuerda se tensó al parar una caída (evento replicado): tirón visible y cuerda recta.</summary>
        public void Snap()
        {
            snapUntil = Time.time + SnapSeconds;
            if (!ropeLive) return;
            Vector3 a = points[0], b = points[^1];
            for (int i = 1; i < points.Length - 1; i++)
            {
                points[i] = Vector3.Lerp(a, b, i / (float)(points.Length - 1));
                previous[i] = points[i];
            }
        }

        public void Destroy()
        {
            if (root != null) Object.Destroy(root);
        }

        // Verlet con los extremos fijos: el ancla y el escalador. El largo de cada tramo es el de la cuerda repartido, o la
        // distancia si alguna copia remota la estira un poco (la regla la cumple el dueño).
        void Simulate(Vector3 anchor, Vector3 end, float deltaTime)
        {
            int last = points.Length - 1;
            if (!ropeLive)
            {
                for (int i = 0; i <= last; i++)
                {
                    points[i] = Vector3.Lerp(anchor, end, i / (float)last);
                    previous[i] = points[i];
                }
                ropeLive = true;
            }
            float dt = Mathf.Min(deltaTime, 1f / 30f);
            Vector3 fall = Physics.gravity * (dt * dt);
            for (int i = 1; i < last; i++)
            {
                Vector3 p = points[i];
                points[i] += (p - previous[i]) * Damping + fall;
                previous[i] = p;
            }
            points[0] = anchor;
            points[last] = end;
            float segment = Mathf.Max(tuning.ropeLength, Vector3.Distance(anchor, end)) / last;
            for (int k = 0; k < tuning.ropeIterations; k++)
            {
                for (int i = 0; i < last; i++)
                {
                    Vector3 delta = points[i + 1] - points[i];
                    float d = delta.magnitude;
                    if (d <= segment || d < 1e-5f) continue; // la cuerda se afloja, no se estira
                    Vector3 fix = delta * ((d - segment) / d);
                    if (i == 0) points[i + 1] -= fix;
                    else if (i + 1 == last) points[i] += fix;
                    else
                    {
                        points[i] += fix * 0.5f;
                        points[i + 1] -= fix * 0.5f;
                    }
                }
            }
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

        static LineRenderer NewLine(string name, Transform parent, bool world)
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
