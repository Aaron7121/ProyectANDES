using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ANDES.World
{
    /// <summary>
    /// Horizonte por capas con paralaje (ADR-028; rúbrica de la Evaluación Sumativa I: cámara con paralaje). Genera las
    /// capas de montañas de <see cref="HorizonTuning"/> como hijos y, cada frame, mueve cada capa una fracción de lo que
    /// se mueve la cámara: la capa cercana se queda quieta y la más lejana casi viaja con la cámara, como el cielo. En 3D
    /// la perspectiva ya da paralaje, pero la cordillera tendría que estar a varios kilómetros, más allá del plano lejano
    /// de la cámara; con el paralaje parece lejísimos estando a cientos de metros (una capa a D que sigue la fracción f se
    /// ve a D / (1 − f)). Además pone el cielo en degradado (shader ANDES/SkyGradient) y la niebla del color del horizonte,
    /// solo en Play, y los devuelve como estaban al apagarse, para no tocar la configuración guardada de la escena.
    /// <para>Todo es local y determinista: no viaja nada por la red (ADR-002). Cada máquina mueve las capas con su propia
    /// cámara. En el Editor se ve sin Play para colocar la escena, pero las capas no se mueven.</para>
    /// <para>Se pueden añadir capas hechas a mano (por ejemplo, modelos importados) en <see cref="extraLayers"/>, con su
    /// propio paralaje. Su licencia va a la lista de assets del TDD 7.1.</para>
    /// </summary>
    [ExecuteAlways]
    [DisallowMultipleComponent]
    public class HorizonBackdrop : MonoBehaviour
    {
        [Serializable]
        public struct ExtraLayer
        {
            [Tooltip("Raíz de la capa (hija o no de este objeto).")]
            public Transform target;

            [Tooltip("Cuánto sigue a la cámara: 0 = quieta, 1 = como el cielo.")]
            [Range(0f, 0.99f)] public float parallax;
        }

        [SerializeField, Tooltip("Asset HorizonTuning (Assets/_Project/Tuning). Sin asset, valores iniciales.")]
        HorizonTuning tuning;

        [SerializeField, Tooltip("Shader ANDES/HorizonLayer (Art/Shaders): color de vértice sin luz.")]
        Shader layerShader;

        [SerializeField, Tooltip("Shader ANDES/SkyGradient (Art/Shaders): el cielo.")]
        Shader skyShader;

        [SerializeField, Tooltip("Cámara que manda el paralaje. Vacío: Camera.main.")]
        Camera view;

        [SerializeField, Tooltip("Pone el cielo en degradado al entrar en Play.")]
        bool applySky = true;

        [SerializeField, Tooltip("Capas hechas a mano, con su propio paralaje.")]
        List<ExtraLayer> extraLayers = new List<ExtraLayer>();

        readonly List<Transform> generated = new List<Transform>();
        readonly List<Vector3> extraOrigins = new List<Vector3>();
        HorizonTuning ownTuning;
        Material layerMaterial, skyMaterial;

        // Lo que había en la escena, para dejarlo igual al apagarse.
        Material previousSky;
        bool previousFog;
        Color previousFogColor;
        FogMode previousFogMode;
        float previousFogStart, previousFogEnd;
        bool appliedRender;

        static readonly int TopId = Shader.PropertyToID("_TopColor");
        static readonly int MiddleId = Shader.PropertyToID("_MiddleColor");
        static readonly int HorizonId = Shader.PropertyToID("_HorizonColor");
        static readonly int BottomId = Shader.PropertyToID("_BottomColor");
        static readonly int MiddleHeightId = Shader.PropertyToID("_MiddleHeight");
        static readonly int CloudColorId = Shader.PropertyToID("_CloudColor");
        static readonly int CloudCoverageId = Shader.PropertyToID("_CloudCoverage");
        static readonly int SunDirectionId = Shader.PropertyToID("_SunDirection");

        HorizonTuning Tuning
        {
            get
            {
                if (tuning != null) return tuning;
                if (ownTuning == null)
                {
                    ownTuning = ScriptableObject.CreateInstance<HorizonTuning>(); // valores iniciales
                    ownTuning.hideFlags = HideFlags.HideAndDontSave;
                }
                return ownTuning;
            }
        }

        /// <summary>Capas generadas, de la más cercana a la más lejana (pruebas y depuración).</summary>
        public IReadOnlyList<Transform> Layers => generated;

        void OnEnable()
        {
            Rebuild();
            if (Application.isPlaying) ApplyRenderSettings();
            extraOrigins.Clear();
            foreach (ExtraLayer extra in extraLayers)
                extraOrigins.Add(extra.target != null ? extra.target.position : Vector3.zero);
        }

        void OnDisable()
        {
            RestoreRenderSettings();
            ClearGenerated();
        }

        void OnDestroy()
        {
            DestroySafe(layerMaterial);
            DestroySafe(skyMaterial);
            DestroySafe(ownTuning);
        }

#if UNITY_EDITOR
        // En el Editor, cambiar el asset o el componente regenera las capas al momento.
        void OnValidate()
        {
            if (!isActiveAndEnabled) return;
            UnityEditor.EditorApplication.delayCall += () =>
            {
                if (this != null && isActiveAndEnabled) Rebuild();
            };
        }
#endif

        void LateUpdate()
        {
            if (!Application.isPlaying) return; // en el Editor las capas no se mueven
            Camera cam = view != null ? view : Camera.main;
            if (cam == null) return;

            // Paralaje: cada capa se desplaza la fracción «parallax» de lo que la cámara se ha alejado del centro.
            Vector3 offset = cam.transform.position - transform.position;
            HorizonLayer[] layers = Tuning.layers;
            for (int i = 0; i < generated.Count && i < layers.Length; i++)
                if (generated[i] != null)
                    generated[i].position = transform.position + offset * layers[i].parallax;
            for (int i = 0; i < extraLayers.Count && i < extraOrigins.Count; i++)
                if (extraLayers[i].target != null)
                    extraLayers[i].target.position = extraOrigins[i] + offset * extraLayers[i].parallax;
        }

        /// <summary>Vuelve a generar las capas con los ajustes actuales.</summary>
        [ContextMenu("Regenerar horizonte")]
        public void Rebuild()
        {
            ClearGenerated();
            HorizonTuning t = Tuning;
            if (layerShader != null && layerMaterial == null)
                layerMaterial = new Material(layerShader) { name = "Horizonte (generado)", hideFlags = HideFlags.DontSave };
            Color haze = t.FogColor;
            foreach (HorizonLayer layer in t.layers)
            {
                if (layer == null) continue;
                HorizonMeshData data = HorizonMountains.Build(layer, t, haze);
                var mesh = new Mesh { name = layer.name, hideFlags = HideFlags.DontSave, indexFormat = IndexFormat.UInt32 };
                mesh.SetVertices(data.Vertices);
                mesh.SetColors(data.Colors);
                mesh.SetTriangles(data.Triangles, 0);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();

                var go = new GameObject(layer.name) { hideFlags = HideFlags.DontSave | HideFlags.NotEditable };
                go.transform.SetParent(transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var renderer = go.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = layerMaterial;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
                generated.Add(go.transform);
            }
            if (skyMaterial != null) UpdateSky(skyMaterial, t);
        }

        void ClearGenerated()
        {
            foreach (Transform layer in generated)
            {
                if (layer == null) continue;
                var filter = layer.GetComponent<MeshFilter>();
                if (filter != null) DestroySafe(filter.sharedMesh);
                DestroySafe(layer.gameObject);
            }
            generated.Clear();

            // Capas de una sesión anterior del Editor (recarga de scripts): la lista se perdió, los objetos no.
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                Transform child = transform.GetChild(i);
                if ((child.gameObject.hideFlags & HideFlags.DontSave) == 0) continue;
                var filter = child.GetComponent<MeshFilter>();
                if (filter != null) DestroySafe(filter.sharedMesh);
                DestroySafe(child.gameObject);
            }
        }

        void ApplyRenderSettings()
        {
            if (appliedRender) return;
            HorizonTuning t = Tuning;
            previousSky = RenderSettings.skybox;
            previousFog = RenderSettings.fog;
            previousFogColor = RenderSettings.fogColor;
            previousFogMode = RenderSettings.fogMode;
            previousFogStart = RenderSettings.fogStartDistance;
            previousFogEnd = RenderSettings.fogEndDistance;
            appliedRender = true;

            if (applySky && skyShader != null)
            {
                skyMaterial ??= new Material(skyShader) { name = "Cielo (generado)", hideFlags = HideFlags.DontSave };
                UpdateSky(skyMaterial, t);
                RenderSettings.skybox = skyMaterial;
            }
            if (t.applyFog)
            {
                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.Linear;
                RenderSettings.fogColor = t.FogColor;
                RenderSettings.fogStartDistance = t.fogRange.x;
                RenderSettings.fogEndDistance = Mathf.Max(t.fogRange.x + 1f, t.fogRange.y);
            }
        }

        void RestoreRenderSettings()
        {
            if (!appliedRender) return;
            appliedRender = false;
            RenderSettings.skybox = previousSky;
            RenderSettings.fog = previousFog;
            RenderSettings.fogColor = previousFogColor;
            RenderSettings.fogMode = previousFogMode;
            RenderSettings.fogStartDistance = previousFogStart;
            RenderSettings.fogEndDistance = previousFogEnd;
        }

        static void UpdateSky(Material sky, HorizonTuning t)
        {
            sky.SetColor(TopId, t.skyTop);
            sky.SetColor(MiddleId, t.skyMiddle);
            sky.SetColor(HorizonId, t.skyHorizon);
            sky.SetColor(BottomId, t.skyBottom);
            sky.SetFloat(MiddleHeightId, t.skyMiddleHeight);
            sky.SetColor(CloudColorId, t.cloudColor);
            sky.SetFloat(CloudCoverageId, t.cloudCoverage);
            Vector3 sun = t.sunDirection.sqrMagnitude > 1e-6f ? t.sunDirection.normalized : Vector3.up;
            sky.SetVector(SunDirectionId, new Vector4(sun.x, sun.y, sun.z, 0f));
        }

        static void DestroySafe(UnityEngine.Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Destroy(o);
            else DestroyImmediate(o);
        }
    }
}
