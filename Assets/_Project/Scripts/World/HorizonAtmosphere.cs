using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace ANDES.World
{
    /// <summary>
    /// La parte de luz del horizonte (ADR-028): sol, luz ambiente, niebla dinámica y postproceso de
    /// <see cref="HorizonTuning"/>. Cada bloque tiene su interruptor y solo se toca lo que está encendido. Guarda lo que
    /// había y lo devuelve con <see cref="Restore"/>, así que la escena guardada nunca cambia. Si mientras tanto alguien
    /// movió el sol a mano, se respeta su cambio.
    /// </summary>
    public sealed class HorizonAtmosphere
    {
        const HideFlags Generated = HideFlags.DontSave | HideFlags.NotEditable;

        // Sol.
        Light sun;
        Light previousSun;
        Color previousColor, appliedColor;
        float previousIntensity, appliedIntensity, previousStrength, appliedStrength;
        Quaternion previousRotation, appliedRotation;

        // Sombras: viven en el asset de URP, no en la escena.
        UniversalRenderPipelineAsset pipeline;
        float previousShadowDistance;

        // Luz ambiente.
        bool ambientApplied;
        AmbientMode previousMode;
        Color previousSky, previousEquator, previousGround;

        // Niebla y postproceso generados.
        GameObject mistObject, postObject;
        Mesh mistMesh;
        Material mistMaterial;
        VolumeProfile profile;

        static readonly int SunColorId = Shader.PropertyToID("_SunColor");
        static readonly int FarColorId = Shader.PropertyToID("_FarColor");
        static readonly int LowColorId = Shader.PropertyToID("_LowColor");
        static readonly int HazeId = Shader.PropertyToID("_Haze");
        static readonly int LowDensityId = Shader.PropertyToID("_LowDensity");
        static readonly int BaseHeightId = Shader.PropertyToID("_BaseHeight");
        static readonly int ThicknessId = Shader.PropertyToID("_Thickness");
        static readonly int StartId = Shader.PropertyToID("_Start");
        static readonly int MaxOpacityId = Shader.PropertyToID("_MaxOpacity");
        static readonly int SkyAmountId = Shader.PropertyToID("_SkyAmount");
        static readonly int SunFocusId = Shader.PropertyToID("_SunFocus");
        static readonly int WispsId = Shader.PropertyToID("_Wisps");
        static readonly int WispSizeId = Shader.PropertyToID("_WispSize");
        static readonly int WindId = Shader.PropertyToID("_Wind");

        /// <summary>El sol que se está controlando, o null.</summary>
        public Light Sun => sun;

        /// <summary>¿Es un objeto generado por esta clase?</summary>
        public bool Owns(GameObject go) => go != null && (go == mistObject || go == postObject);

        /// <summary>Aplica los ajustes. Se puede llamar cuantas veces haga falta: solo la primera guarda lo anterior.</summary>
        public void Apply(HorizonTuning t, Transform parent, Light chosenSun, Shader mistShader)
        {
            if (t.applySun) ApplySun(t, chosenSun);
            else RestoreSun();

            if (t.applySun && t.shadowDistance > 0f) ApplyShadowDistance(t.shadowDistance);
            else RestoreShadowDistance();

            if (t.applyAmbient) ApplyAmbient(t);
            else RestoreAmbient();

            if (t.applyMist && mistShader != null) ApplyMist(t, parent, mistShader);
            else ClearMist();

            if (t.applyPost) ApplyPost(t, parent);
            else ClearPost();
        }

        /// <summary>Deja todo como estaba.</summary>
        public void Restore()
        {
            RestoreSun();
            RestoreShadowDistance();
            RestoreAmbient();
            ClearMist();
            ClearPost();
        }

        /// <summary>
        /// La luz que hace de sol: la elegida; si no, la de Lighting; si no, la direccional encendida más intensa (la misma
        /// que URP toma como luz principal).
        /// </summary>
        public static Light FindSun(Light chosen)
        {
            if (chosen != null) return chosen;
            Light best = RenderSettings.sun;
            if (best != null && best.isActiveAndEnabled) return best;
            best = null;
            foreach (Light l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l.type == LightType.Directional && (best == null || l.intensity > best.intensity)) best = l;
            return best;
        }

        void ApplySun(HorizonTuning t, Light chosen)
        {
            Light target = sun != null && (chosen == null || chosen == sun) ? sun : FindSun(chosen);
            if (target == null) return;
            if (target != sun)
            {
                RestoreSun();
                sun = target;
                previousSun = RenderSettings.sun;
                previousColor = sun.color;
                previousIntensity = sun.intensity;
                previousStrength = sun.shadowStrength;
                previousRotation = sun.transform.rotation;
            }
            RenderSettings.sun = sun;
            sun.color = t.sunColor;
            sun.intensity = t.sunIntensity;
            sun.shadowStrength = t.sunShadowStrength;
            sun.transform.rotation = t.SunRotation;
            // Se leen de vuelta: Unity puede redondear lo que se asigna.
            appliedColor = sun.color;
            appliedIntensity = sun.intensity;
            appliedStrength = sun.shadowStrength;
            appliedRotation = sun.transform.rotation;
        }

        void RestoreSun()
        {
            if (sun != null)
            {
                if (sun.color == appliedColor) sun.color = previousColor;
                if (Mathf.Approximately(sun.intensity, appliedIntensity)) sun.intensity = previousIntensity;
                if (Mathf.Approximately(sun.shadowStrength, appliedStrength)) sun.shadowStrength = previousStrength;
                if (Quaternion.Angle(sun.transform.rotation, appliedRotation) < 0.05f)
                    sun.transform.rotation = previousRotation;
                if (RenderSettings.sun == sun) RenderSettings.sun = previousSun;
            }
            sun = null;
            previousSun = null;
        }

        void ApplyShadowDistance(float distance)
        {
            if (pipeline == null)
            {
                pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
                if (pipeline == null) return;
                previousShadowDistance = pipeline.shadowDistance;
            }
            pipeline.shadowDistance = distance;
        }

        void RestoreShadowDistance()
        {
            if (pipeline != null) pipeline.shadowDistance = previousShadowDistance;
            pipeline = null;
        }

        void ApplyAmbient(HorizonTuning t)
        {
            if (!ambientApplied)
            {
                previousMode = RenderSettings.ambientMode;
                previousSky = RenderSettings.ambientSkyColor;
                previousEquator = RenderSettings.ambientEquatorColor;
                previousGround = RenderSettings.ambientGroundColor;
                ambientApplied = true;
            }
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = t.ambientSky;
            RenderSettings.ambientEquatorColor = t.ambientEquator;
            RenderSettings.ambientGroundColor = t.ambientGround;
        }

        void RestoreAmbient()
        {
            if (!ambientApplied) return;
            ambientApplied = false;
            RenderSettings.ambientSkyColor = previousSky;
            RenderSettings.ambientEquatorColor = previousEquator;
            RenderSettings.ambientGroundColor = previousGround;
            RenderSettings.ambientMode = previousMode;
        }

        void ApplyMist(HorizonTuning t, Transform parent, Shader shader)
        {
            if (mistObject == null)
            {
                ClearMist();
                mistMaterial = new Material(shader) { name = "Niebla dinámica (generada)", hideFlags = HideFlags.DontSave };
                // Un triángulo que cubre la pantalla: el shader lo coloca. Límites enormes para que nunca se descarte.
                mistMesh = new Mesh { name = "Pantalla", hideFlags = HideFlags.DontSave };
                mistMesh.SetVertices(new List<Vector3> { new(-1f, -1f, 0f), new(-1f, 3f, 0f), new(3f, -1f, 0f) });
                mistMesh.SetTriangles(new[] { 0, 1, 2 }, 0);
                mistMesh.bounds = new Bounds(Vector3.zero, Vector3.one * 100000f);
                mistObject = new GameObject("Niebla dinámica") { hideFlags = Generated };
                mistObject.transform.SetParent(parent, false);
                mistObject.AddComponent<MeshFilter>().sharedMesh = mistMesh;
                var renderer = mistObject.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = mistMaterial;
                renderer.shadowCastingMode = ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                renderer.lightProbeUsage = LightProbeUsage.Off;
                renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }
            mistMaterial.SetColor(SunColorId, t.mistSunColor);
            mistMaterial.SetColor(FarColorId, t.mistFarColor);
            mistMaterial.SetColor(LowColorId, t.mistLowColor);
            mistMaterial.SetFloat(HazeId, t.mistHaze);
            mistMaterial.SetFloat(LowDensityId, t.mistLowDensity);
            mistMaterial.SetFloat(BaseHeightId, t.mistBaseHeight);
            mistMaterial.SetFloat(ThicknessId, t.mistThickness);
            mistMaterial.SetFloat(StartId, t.mistStart);
            mistMaterial.SetFloat(MaxOpacityId, t.mistMaxOpacity);
            mistMaterial.SetFloat(SkyAmountId, t.mistOverSky);
            mistMaterial.SetFloat(SunFocusId, t.mistSunFocus);
            mistMaterial.SetFloat(WispsId, t.mistWisps);
            mistMaterial.SetFloat(WispSizeId, t.mistWispSize);
            mistMaterial.SetVector(WindId, t.mistWind);
        }

        void ClearMist()
        {
            DestroySafe(mistObject);
            DestroySafe(mistMesh);
            DestroySafe(mistMaterial);
            mistObject = null;
            mistMesh = null;
            mistMaterial = null;
        }

        void ApplyPost(HorizonTuning t, Transform parent)
        {
            if (postObject == null)
            {
                ClearPost();
                postObject = new GameObject("Horizonte (post)") { hideFlags = Generated };
                postObject.transform.SetParent(parent, false);
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                profile.hideFlags = HideFlags.DontSave;
                var volume = postObject.AddComponent<Volume>();
                volume.isGlobal = true;
                volume.priority = 30f; // por encima del volumen de VolcanoEnvironment (20)
                volume.sharedProfile = profile;
            }
            var color = Component<ColorAdjustments>();
            color.postExposure.Override(t.exposure);
            color.contrast.Override(t.contrast);
            color.saturation.Override(t.saturation);
            color.colorFilter.Override(t.colorFilter);
            var balance = Component<WhiteBalance>();
            balance.temperature.Override(t.temperature);
            balance.tint.Override(0f);
            var bloom = Component<Bloom>();
            bloom.intensity.Override(t.bloomIntensity);
            bloom.threshold.Override(t.bloomThreshold);
            bloom.scatter.Override(t.bloomScatter);
            bloom.tint.Override(t.bloomTint);
            Component<Tonemapping>().mode.Override(TonemappingMode.ACES);
            var vignette = Component<Vignette>();
            vignette.intensity.Override(t.vignette);
            vignette.smoothness.Override(0.5f);
            vignette.color.Override(Color.black);
        }

        T Component<T>() where T : VolumeComponent
            => profile.TryGet(out T component) ? component : profile.Add<T>();

        void ClearPost()
        {
            DestroySafe(postObject);
            if (profile != null)
                foreach (VolumeComponent component in profile.components) DestroySafe(component);
            DestroySafe(profile);
            postObject = null;
            profile = null;
        }

        static void DestroySafe(Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Object.Destroy(o);
            else Object.DestroyImmediate(o);
        }
    }
}
