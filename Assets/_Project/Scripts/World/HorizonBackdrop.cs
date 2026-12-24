using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace ANDES.World
{
    /// <summary>
    /// Horizonte por capas con paralaje (ADR-028; rúbrica de la Evaluación Sumativa I: cámara con paralaje). Genera las
    /// capas de montañas de <see cref="HorizonTuning"/> como hijos y, cada frame, mueve cada capa una fracción de lo que
    /// se mueve la cámara: la capa cercana se queda quieta y la más lejana casi viaja con la cámara, como el cielo. En 3D
    /// la perspectiva ya da paralaje, pero la cordillera tendría que estar a varios kilómetros, más allá del plano lejano
    /// de la cámara; con el paralaje parece lejísimos estando a cientos de metros (una capa a D que sigue la fracción f se
    /// ve a D / (1 − f)). Además pone el cielo en degradado (shader ANDES/SkyGradient) y la niebla del color del horizonte,
    /// y los devuelve como estaban al apagarse, para no tocar la configuración guardada de la escena.
    /// <para>Sol, luz ambiente, niebla dinámica y postproceso los lleva <see cref="HorizonAtmosphere"/>. Cada bloque se
    /// enciende por separado en el asset y lo apagado no se toca. Con <see cref="HorizonTuning.previewInEditor"/> se ve
    /// todo sin Play y cada cambio del asset se aplica al momento.</para>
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

        [SerializeField, Tooltip("Shader ANDES/HorizonMist (Art/Shaders): la niebla dinámica.")]
        Shader mistShader;

        [SerializeField, Tooltip("Luz que hace de sol. Vacío: la de Lighting o la direccional más intensa.")]
        Light sun;

        [SerializeField, Tooltip("Cámara que manda el paralaje. Vacío: Camera.main.")]
        Camera view;

        [SerializeField, Tooltip("Permite el cielo en degradado, si el asset lo pide.")]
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
        bool appliedSky, appliedFog;
        readonly HorizonAtmosphere atmosphere = new HorizonAtmosphere();
        UniversalAdditionalCameraData postCamera;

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

        /// <summary>¿Hay un horizonte encendido que ya coloca el sol? Entonces nadie más debe moverlo.</summary>
        public static bool AnyControlsSun()
        {
            foreach (HorizonBackdrop b in FindObjectsByType<HorizonBackdrop>(FindObjectsSortMode.None))
                if (b.isActiveAndEnabled && b.Tuning.applySun) return true;
            return false;
        }

        void OnEnable()
        {
#if UNITY_EDITOR
            HorizonTuning.Edited += OnTuningEdited;
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaving += OnSceneSaving;
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaved += OnSceneSaved;
            UnityEditor.EditorApplication.playModeStateChanged += OnPlayModeChanged;
#endif
            Refresh();
            extraOrigins.Clear();
            foreach (ExtraLayer extra in extraLayers)
                extraOrigins.Add(extra.target != null ? extra.target.position : Vector3.zero);
        }

        void OnDisable()
        {
#if UNITY_EDITOR
            HorizonTuning.Edited -= OnTuningEdited;
            UnityEditor.EditorApplication.update -= RefreshNow;
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaving -= OnSceneSaving;
            UnityEditor.SceneManagement.EditorSceneManager.sceneSaved -= OnSceneSaved;
            UnityEditor.EditorApplication.playModeStateChanged -= OnPlayModeChanged;
#endif
            RestoreLook();
            ClearGenerated();
        }

        void OnDestroy()
        {
            DestroySafe(layerMaterial);
            DestroySafe(skyMaterial);
            DestroySafe(ownTuning);
        }

        /// <summary>Regenera las capas y vuelve a aplicar cielo, sol, niebla y postproceso.</summary>
        public void Refresh()
        {
            Rebuild();
            if (CanApplyLook()) ApplyLook();
            else RestoreLook();
        }

        bool CanApplyLook()
        {
            if (Application.isPlaying) return true;
            if (!Tuning.previewInEditor) return false;
#if UNITY_EDITOR
            // En la edición de prefabs no: cambiaría la luz de la escena que está detrás.
            return UnityEditor.SceneManagement.PrefabStageUtility.GetPrefabStage(gameObject) == null;
#else
            return false;
#endif
        }

        void ApplyLook()
        {
            ApplyRenderSettings();
            atmosphere.Apply(Tuning, transform, sun, mistShader);
        }

        void RestoreLook()
        {
            atmosphere.Restore();
            RestoreRenderSettings();
        }

#if UNITY_EDITOR
        // En el Editor, cambiar el asset o el componente se ve al momento.
        void OnValidate() => RefreshSoon();

        void OnTuningEdited(HorizonTuning edited)
        {
            if (edited == tuning) RefreshSoon();
        }

        void RefreshSoon()
        {
            if (!isActiveAndEnabled) return;
            UnityEditor.EditorApplication.update -= RefreshNow; // muchos cambios seguidos, una sola vez
            UnityEditor.EditorApplication.update += RefreshNow;
        }

        void RefreshNow()
        {
            UnityEditor.EditorApplication.update -= RefreshNow;
            if (this == null || !isActiveAndEnabled) return;
            Refresh();
            UnityEditor.EditorApplication.QueuePlayerLoopUpdate(); // redibuja la vista de juego sin tener que tocarla
            UnityEditor.SceneView.RepaintAll();
        }

        // La vista previa nunca se guarda: se quita justo antes de guardar o de entrar en Play, y vuelve después.
        void OnSceneSaving(UnityEngine.SceneManagement.Scene scene, string path)
        {
            if (!Application.isPlaying && scene == gameObject.scene) RestoreLook();
        }

        void OnSceneSaved(UnityEngine.SceneManagement.Scene scene)
        {
            if (!Application.isPlaying && scene == gameObject.scene && CanApplyLook()) ApplyLook();
        }

        void OnPlayModeChanged(UnityEditor.PlayModeStateChange change)
        {
            if (change == UnityEditor.PlayModeStateChange.ExitingEditMode) RestoreLook();
            else if (change == UnityEditor.PlayModeStateChange.EnteredEditMode && CanApplyLook()) ApplyLook();
        }

        /// <summary>Lleva al asset el sol colocado a mano en la escena (giro, color, intensidad y sombra).</summary>
        [ContextMenu("Copiar el sol de la escena al asset")]
        void CopySunToTuning()
        {
            Light source = atmosphere.Sun != null ? atmosphere.Sun : HorizonAtmosphere.FindSun(sun);
            if (source == null || tuning == null) return;
            UnityEditor.Undo.RecordObject(tuning, "Copiar el sol");
            Vector3 toSun = -source.transform.forward;
            tuning.sunElevation = Mathf.Clamp(Mathf.Asin(Mathf.Clamp(toSun.y, -1f, 1f)) * Mathf.Rad2Deg, 1f, 90f);
            tuning.sunAzimuth = Mathf.Repeat(Mathf.Atan2(toSun.x, toSun.z) * Mathf.Rad2Deg, 360f);
            tuning.sunColor = source.color;
            tuning.sunIntensity = source.intensity;
            tuning.sunShadowStrength = source.shadowStrength;
            UnityEditor.EditorUtility.SetDirty(tuning);
            RefreshSoon();
        }
#endif

        void LateUpdate()
        {
            if (!Application.isPlaying) return; // en el Editor las capas no se mueven
            Camera cam = view != null ? view : Camera.main;
            if (cam == null) return;
            if (Tuning.applyPost) EnablePost(cam);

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

        // La cámara del jugador aparece después que la escena: se le enciende el postproceso cuando toma el mando.
        void EnablePost(Camera cam)
        {
            if (postCamera != null && postCamera.gameObject == cam.gameObject) return;
            postCamera = cam.GetUniversalAdditionalCameraData();
            postCamera.renderPostProcessing = true;
        }

        /// <summary>Vuelve a generar las capas con los ajustes actuales.</summary>
        [ContextMenu("Regenerar horizonte")]
        public void Rebuild()
        {
            ClearGenerated();
            HorizonTuning t = Tuning;
            if (skyMaterial != null) UpdateSky(skyMaterial, t);
            if (!t.showMountains) return;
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
                if (atmosphere.Owns(child.gameObject)) continue; // la niebla y el postproceso los lleva él
                var filter = child.GetComponent<MeshFilter>();
                if (filter != null) DestroySafe(filter.sharedMesh);
                DestroySafe(child.gameObject);
            }
        }

        void ApplyRenderSettings()
        {
            HorizonTuning t = Tuning;
            if (applySky && skyShader != null && t.sky == HorizonSky.Degradado)
            {
                if (!appliedSky) previousSky = RenderSettings.skybox;
                appliedSky = true;
                if (skyMaterial == null)
                    skyMaterial = new Material(skyShader) { name = "Cielo (generado)", hideFlags = HideFlags.DontSave };
                UpdateSky(skyMaterial, t);
                RenderSettings.skybox = skyMaterial;
            }
            else RestoreSky();

            if (t.applyMist || t.applyFog)
            {
                if (!appliedFog)
                {
                    previousFog = RenderSettings.fog;
                    previousFogColor = RenderSettings.fogColor;
                    previousFogMode = RenderSettings.fogMode;
                    previousFogStart = RenderSettings.fogStartDistance;
                    previousFogEnd = RenderSettings.fogEndDistance;
                }
                appliedFog = true;
                RenderSettings.fog = !t.applyMist; // las dos a la vez se sumarían
                RenderSettings.fogMode = FogMode.Linear;
                RenderSettings.fogColor = t.FogColor;
                RenderSettings.fogStartDistance = t.fogRange.x;
                RenderSettings.fogEndDistance = Mathf.Max(t.fogRange.x + 1f, t.fogRange.y);
            }
            else RestoreFog();
        }

        void RestoreRenderSettings()
        {
            RestoreSky();
            RestoreFog();
        }

        void RestoreSky()
        {
            if (!appliedSky) return;
            appliedSky = false;
            RenderSettings.skybox = previousSky;
        }

        void RestoreFog()
        {
            if (!appliedFog) return;
            appliedFog = false;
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
