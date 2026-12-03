using UnityEngine;

namespace ANDES.Encounter
{
    /// <summary>
    /// Pieza greybox de un punto débil, solo local (S4 · B1, issue #82): una primitiva sobre el hueso con la forma del punto
    /// y un anillo de progreso que mira a la cámara. Se lee sin color (GDD 8): en reposo pulsa despacio; cargando pulsa
    /// rápido y el anillo se llena; activo deja de pulsar, crece y el anillo se vacía al acabar la ventana. Sin colisionador:
    /// no se agarra ni se pisa.
    /// </summary>
    sealed class WeakPointVisual
    {
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor"); // URP
        static readonly int ColorId = Shader.PropertyToID("_Color");         // otros shaders
        const int IgnoreRaycastLayer = 2;

        readonly GameObject root;
        readonly Transform piece;
        readonly Renderer pieceRenderer;
        readonly Transform ringTransform;
        readonly LineRenderer ring;
        readonly MaterialPropertyBlock block = new();
        readonly WeakPointDefinition definition;
        bool shown = true;

        public WeakPointVisual(Transform bone, in WeakPointDefinition definition, Vector3 localCenter,
                               Material pieceMaterial, Material ringMaterial, EncounterTuning tuning)
        {
            this.definition = definition;
            root = new GameObject($"Punto débil · {definition.name}") { layer = IgnoreRaycastLayer };
            root.transform.SetParent(bone, false);
            root.transform.localPosition = localCenter; // con el tamaño del coloso

            GameObject shape = GameObject.CreatePrimitive(definition.shape switch
            {
                WeakPointShape.Cube => PrimitiveType.Cube,
                WeakPointShape.Cylinder => PrimitiveType.Cylinder,
                _ => PrimitiveType.Sphere,
            });
            Object.DestroyImmediate(shape.GetComponent<Collider>()); // ya, no al final del frame: ningún rayo lo ve
            shape.name = "Forma";
            shape.layer = IgnoreRaycastLayer;
            piece = shape.transform;
            piece.SetParent(root.transform, false);
            pieceRenderer = shape.GetComponent<Renderer>();
            if (pieceMaterial != null) pieceRenderer.sharedMaterial = pieceMaterial;

            var ringObject = new GameObject("Anillo") { layer = IgnoreRaycastLayer };
            ringTransform = ringObject.transform;
            ringTransform.SetParent(root.transform, false);
            ring = ringObject.AddComponent<LineRenderer>();
            ring.useWorldSpace = false;
            ring.loop = false;
            ring.widthMultiplier = tuning.ringWidth;
            ring.numCapVertices = 2;
            ring.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            ring.receiveShadows = false;
            ring.sharedMaterial = ringMaterial != null ? ringMaterial : FallbackRingMaterial();
        }

        /// <summary>
        /// Coloca la pieza para este frame. <paramref name="time"/>: hora del servidor, así el pulso va igual en todas las
        /// máquinas. <paramref name="revealed"/>: el escalador local está dentro del radio de revelado.
        /// </summary>
        public void Show(in WeakPointState state, double time, bool revealed, EncounterTuning tuning, Camera view)
        {
            if (revealed != shown)
            {
                shown = revealed;
                root.SetActive(revealed);
            }
            if (!revealed) return;

            float scale;
            Color color;
            float arc; // fracción del anillo dibujada
            switch (state.Stage)
            {
                case WeakPointStage.Charging:
                    scale = Pulse(time, tuning.chargePulseHz, tuning.pulseAmplitude);
                    color = tuning.chargeColor;
                    arc = state.Progress(time);
                    break;
                case WeakPointStage.Active:
                    scale = tuning.activeScale;
                    color = tuning.activeColor;
                    arc = 1f - state.Progress(time); // lo que le queda a la ventana
                    break;
                default:
                    scale = Pulse(time, tuning.idlePulseHz, tuning.pulseAmplitude);
                    color = tuning.idleColor;
                    arc = 0f;
                    break;
            }

            float size = Mathf.Max(0.05f, definition.size);
            piece.localScale = definition.shape == WeakPointShape.Cylinder
                ? new Vector3(size, size * 0.5f, size) * scale // el cilindro de Unity mide 2 de alto
                : Vector3.one * (size * scale);

            pieceRenderer.GetPropertyBlock(block);
            block.SetColor(BaseColorId, color);
            block.SetColor(ColorId, color);
            pieceRenderer.SetPropertyBlock(block);

            DrawRing(arc, size * 0.5f * tuning.activeScale + tuning.ringGap, color, tuning, view);
        }

        public void Destroy()
        {
            if (root != null) Object.Destroy(root);
        }

        static float Pulse(double time, float hz, float amplitude) =>
            1f + amplitude * Mathf.Sin((float)(time * hz % 1.0) * 2f * Mathf.PI);

        // Arco que empieza arriba y avanza en el sentido de las agujas del reloj, en el plano que mira a la cámara.
        void DrawRing(float arc, float radius, Color color, EncounterTuning tuning, Camera view)
        {
            int segments = Mathf.Max(1, Mathf.RoundToInt(tuning.ringSegments * Mathf.Clamp01(arc)));
            if (arc <= 0f)
            {
                ring.enabled = false;
                return;
            }
            ring.enabled = true;
            if (view != null)
                ringTransform.rotation = Quaternion.LookRotation(view.transform.forward, view.transform.up);

            float step = 2f * Mathf.PI / Mathf.Max(1, tuning.ringSegments);
            ring.positionCount = segments + 1;
            for (int i = 0; i <= segments; i++)
            {
                float a = Mathf.PI * 0.5f - Mathf.Min(i * step, arc * 2f * Mathf.PI);
                ring.SetPosition(i, new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * radius);
            }
            ring.startColor = color;
            ring.endColor = color;
        }

        static Material fallbackRing;

        // Sin material asignado: uno sin luz que usa el color de los vértices.
        static Material FallbackRingMaterial()
        {
            if (fallbackRing != null) return fallbackRing;
            Shader shader = Shader.Find("Sprites/Default") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (shader != null) fallbackRing = new Material(shader) { name = "Anillo de punto débil" };
            return fallbackRing;
        }
    }
}
