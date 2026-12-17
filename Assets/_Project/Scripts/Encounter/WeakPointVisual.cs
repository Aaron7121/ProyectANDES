using UnityEngine;

namespace ANDES.Encounter
{
    /// <summary>
    /// Pieza de un punto débil, solo local (S4 · B1, issue #82), con un anillo de progreso que mira a la cámara. Se lee sin
    /// color (GDD 8): en reposo pulsa despacio; cargando pulsa rápido y el anillo se llena; activo deja de pulsar y el
    /// anillo se vacía al acabar la ventana. Sin colisionador: no se agarra ni se pisa.
    /// <para>Con material de signo (GDD 4.4, ADR-019): el signo de Joel tallado en la piedra, siempre visible y apagado;
    /// al revelarse brilla en dorado con el pulso, y activo sigue brillando aunque uno se aleje, hasta que acaba su
    /// ventana. Sin él, la primitiva greybox con la forma del punto, que solo aparece al revelarse.</para>
    /// </summary>
    sealed class WeakPointVisual
    {
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor"); // URP
        static readonly int ColorId = Shader.PropertyToID("_Color");         // otros shaders
        static readonly int GlowId = Shader.PropertyToID("_Glow");           // ANDES/SignoPuntoDebil
        static readonly int GlowColorId = Shader.PropertyToID("_GlowColor");
        const int IgnoreRaycastLayer = 2;

        readonly GameObject root;
        readonly Transform piece;       // null con signo
        readonly Renderer pieceRenderer;
        readonly Renderer signRenderer; // null sin signo
        readonly Transform ringTransform;
        readonly LineRenderer ring;
        readonly MaterialPropertyBlock block = new();
        readonly WeakPointDefinition definition;
        bool shown = true;

        public WeakPointVisual(Transform bone, in WeakPointDefinition definition, Vector3 localCenter,
                               Material pieceMaterial, Material ringMaterial, Material signMaterial, float bodySize,
                               EncounterTuning tuning)
        {
            this.definition = definition;
            root = new GameObject($"Punto débil · {definition.name}") { layer = IgnoreRaycastLayer };
            root.transform.SetParent(bone, false);
            root.transform.localPosition = localCenter; // con el tamaño del coloso

            if (signMaterial != null)
            {
                // El signo se tumba sobre la piedra: su +Z mira por la normal de la superficie (en el espacio del hueso).
                Vector3 n = definition.normal.sqrMagnitude > 1e-6f ? definition.normal.normalized : Vector3.up;
                Vector3 up = Mathf.Abs(Vector3.Dot(n, Vector3.up)) < 0.95f ? Vector3.up : Vector3.forward;
                root.transform.localRotation = Quaternion.LookRotation(n, up);
                var sign = new GameObject("Signo") { layer = IgnoreRaycastLayer };
                sign.transform.SetParent(root.transform, false);
                sign.transform.localPosition = Vector3.forward * tuning.signLift;
                sign.transform.localScale = Vector3.one * (tuning.signDiameter * Mathf.Max(0.01f, bodySize));
                sign.AddComponent<MeshFilter>().sharedMesh = SignMesh();
                signRenderer = sign.AddComponent<MeshRenderer>();
                signRenderer.sharedMaterial = signMaterial;
                signRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            else
            {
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
            }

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
            if (signRenderer != null)
            {
                ShowSign(state, time, revealed, tuning, view);
                return;
            }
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

        // Signo: tallado y apagado mientras nadie se acerca; revelado (el escalador local a revealRadius), brilla con el
        // pulso de su etapa. Activo brilla siempre, también de lejos, hasta que acaba su ventana: así todos ven qué puntos
        // faltan para la sincronía.
        void ShowSign(in WeakPointState state, double time, bool revealed, EncounterTuning tuning, Camera view)
        {
            float glow = 0f, arc = 0f;
            Color color = tuning.signGlowColor, ringColor = tuning.idleColor;
            if (state.Stage == WeakPointStage.Active)
            {
                glow = tuning.signGlowActive;
                color = tuning.activeColor;
                ringColor = tuning.activeColor;
                arc = 1f - state.Progress(time);
            }
            else if (revealed && state.Stage == WeakPointStage.Charging)
            {
                glow = tuning.signGlowCharge * Pulse(time, tuning.chargePulseHz, tuning.signPulseAmplitude);
                ringColor = tuning.chargeColor;
                arc = state.Progress(time);
            }
            else if (revealed)
            {
                glow = tuning.signGlowIdle * Pulse(time, tuning.idlePulseHz, tuning.signPulseAmplitude);
            }
            signRenderer.GetPropertyBlock(block);
            block.SetFloat(GlowId, glow);
            block.SetColor(GlowColorId, color);
            signRenderer.SetPropertyBlock(block);

            float radius = signRenderer.transform.localScale.x * 0.5f;
            DrawRing(arc, radius + tuning.ringGap, ringColor, tuning, view);
        }

        static Mesh signMesh;

        // Cuadrado de 1 × 1 en el plano XY, mirando a +Z, con UV de 0 a 1 y tangentes (para el relieve del tallado).
        static Mesh SignMesh()
        {
            if (signMesh != null) return signMesh;
            signMesh = new Mesh { name = "Signo de punto débil" };
            signMesh.SetVertices(new[]
            {
                new Vector3(-0.5f, -0.5f, 0f), new Vector3(0.5f, -0.5f, 0f),
                new Vector3(0.5f, 0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f),
            });
            signMesh.SetUVs(0, new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) });
            signMesh.SetNormals(new[] { Vector3.forward, Vector3.forward, Vector3.forward, Vector3.forward });
            var t = new Vector4(1, 0, 0, 1);
            signMesh.SetTangents(new[] { t, t, t, t });
            signMesh.SetTriangles(new[] { 0, 2, 1, 0, 3, 2 }, 0);
            signMesh.RecalculateBounds();
            return signMesh;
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
