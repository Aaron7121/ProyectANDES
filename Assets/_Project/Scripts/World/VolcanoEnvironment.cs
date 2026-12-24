using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace ANDES.World
{
    [DisallowMultipleComponent]
    public class VolcanoEnvironment : MonoBehaviour
    {
        [SerializeField] VolcanoTuning tuning;
        [SerializeField] Light sun;
        [SerializeField] Camera view;
        [SerializeField] bool applyLight = true;
        [SerializeField] bool applyPost = true;
        [SerializeField] bool spawnVfx = true;
        [SerializeField] bool assignMaterials = false;
        [SerializeField] Renderer[] rockRenderers = new Renderer[0];
        [SerializeField] Renderer[] lavaRenderers = new Renderer[0];
        [SerializeField] Transform vfxAnchor;

        VolcanoTuning ownTuning;
        bool applied;
        bool savedLight;
        Color savedLightColor;
        float savedLightIntensity;
        Quaternion savedLightRotation;

        UniversalAdditionalCameraData cameraData;
        bool savedCameraPost;
        bool addedCameraData;

        GameObject postObject;
        VolumeProfile postProfile;
        readonly List<GameObject> vfxObjects = new List<GameObject>();
        readonly List<Object> generated = new List<Object>();

        Material rockMaterial;
        Material lavaMaterial;
        Material[] savedRock;
        Material[] savedLava;

        public bool Applied => applied;

        public VolcanoTuning Tuning
        {
            get
            {
                if (tuning != null) return tuning;
                if (ownTuning == null)
                {
                    ownTuning = ScriptableObject.CreateInstance<VolcanoTuning>();
                    ownTuning.hideFlags = HideFlags.HideAndDontSave;
                }
                return ownTuning;
            }
            set => tuning = value;
        }

        void OnEnable()
        {
            if (Application.isPlaying) Apply();
        }

        void OnDisable()
        {
            Restore();
        }

        void OnDestroy()
        {
            Restore();
            if (ownTuning != null) DestroySafe(ownTuning);
            ownTuning = null;
        }

        public void Apply()
        {
            if (applied) return;
            applied = true;
            VolcanoTuning t = Tuning;
            if (applyLight && !HorizonBackdrop.AnyControlsSun()) ApplyLight(t); // un solo dueño del sol
            if (applyPost)
            {
                ApplyCameraPost();
                BuildPost(t);
            }
            if (assignMaterials) BuildMaterials(t);
            if (spawnVfx) BuildVfx(t);
        }

        public void Restore()
        {
            if (!applied) return;
            applied = false;

            RestoreLight();
            RestoreCameraPost();

            if (postObject != null) DestroySafe(postObject);
            postObject = null;
            if (postProfile != null) DestroySafe(postProfile);
            postProfile = null;

            foreach (GameObject go in vfxObjects)
                if (go != null) DestroySafe(go);
            vfxObjects.Clear();

            RestoreMaterials();

            foreach (Object o in generated)
                if (o != null) DestroySafe(o);
            generated.Clear();
            rockMaterial = null;
            lavaMaterial = null;
        }

        void ApplyLight(VolcanoTuning t)
        {
            Light target = sun != null ? sun : ResolveSun();
            if (target == null) return;
            sun = target;
            savedLight = true;
            savedLightColor = target.color;
            savedLightIntensity = target.intensity;
            savedLightRotation = target.transform.rotation;
            target.color = t.sunColor;
            target.intensity = t.sunIntensity;
            target.transform.rotation = Quaternion.Euler(t.sunEuler);
        }

        void RestoreLight()
        {
            if (!savedLight || sun == null) return;
            sun.color = savedLightColor;
            sun.intensity = savedLightIntensity;
            sun.transform.rotation = savedLightRotation;
            savedLight = false;
        }

        void ApplyCameraPost()
        {
            Camera camera = view != null ? view : Camera.main;
            if (camera == null) return;
            cameraData = camera.GetComponent<UniversalAdditionalCameraData>();
            if (cameraData == null)
            {
                cameraData = camera.gameObject.AddComponent<UniversalAdditionalCameraData>();
                addedCameraData = true;
            }
            savedCameraPost = cameraData.renderPostProcessing;
            cameraData.renderPostProcessing = true;
        }

        void RestoreCameraPost()
        {
            if (cameraData == null) return;
            cameraData.renderPostProcessing = savedCameraPost;
            if (addedCameraData) DestroySafe(cameraData);
            cameraData = null;
            addedCameraData = false;
        }

        static Light ResolveSun()
        {
            Light fallback = null;
            foreach (Light l in FindObjectsByType<Light>(FindObjectsSortMode.None))
            {
                if (l == null || l.type != LightType.Directional) continue;
                if (l == RenderSettings.sun) return l;
                if (fallback == null) fallback = l;
            }
            return fallback != null ? fallback : RenderSettings.sun;
        }

        void BuildPost(VolcanoTuning t)
        {
            postObject = new GameObject("Volcan (post)")
            {
                hideFlags = HideFlags.DontSave | HideFlags.NotEditable,
            };
            postObject.transform.SetParent(transform, false);

            var volume = postObject.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 20f;

            postProfile = ScriptableObject.CreateInstance<VolumeProfile>();
            postProfile.hideFlags = HideFlags.DontSave;
            volume.sharedProfile = postProfile;

            var bloom = postProfile.Add<Bloom>(true);
            bloom.intensity.Override(t.bloomIntensity);
            bloom.threshold.Override(t.bloomThreshold);
            bloom.scatter.Override(t.bloomScatter);

            var color = postProfile.Add<ColorAdjustments>(true);
            color.postExposure.Override(t.postExposure);
            color.contrast.Override(t.contrast);
            color.saturation.Override(t.saturation);
            color.colorFilter.Override(t.colorFilter);

            var tone = postProfile.Add<Tonemapping>(true);
            tone.mode.Override(t.useAcesTonemapping ? TonemappingMode.ACES : TonemappingMode.Neutral);

            var vignette = postProfile.Add<Vignette>(true);
            vignette.intensity.Override(t.vignetteIntensity);
            vignette.smoothness.Override(t.vignetteSmoothness);
            vignette.color.Override(t.vignetteColor);
        }

        void BuildMaterials(VolcanoTuning t)
        {
            int size = Mathf.Max(8, t.textureSize);
            Texture2D rockTex = VolcanoLook.ToTexture(
                VolcanoLook.BuildRockPixels(t.rockSeed, size, t.rockDark, t.rockLight), size, "Roca (generada)", true);
            Texture2D lavaTex = VolcanoLook.ToTexture(
                VolcanoLook.BuildLavaPixels(t.lavaSeed, size, t.lavaDark, t.lavaHot, t.lavaCoverage), size, "Lava (generada)", true);
            generated.Add(rockTex);
            generated.Add(lavaTex);

            rockMaterial = VolcanoLook.CreateRockMaterial(rockTex, t.rockSmoothness);
            lavaMaterial = VolcanoLook.CreateLavaMaterial(lavaTex, t.lavaBaseColor, Emission(t), t.lavaSmoothness);
            generated.Add(rockMaterial);
            generated.Add(lavaMaterial);

            savedRock = Swap(rockRenderers, rockMaterial);
            savedLava = Swap(lavaRenderers, lavaMaterial);
        }

        static Color Emission(VolcanoTuning t)
        {
            return new Color(t.lavaHot.r * t.lavaEmission, t.lavaHot.g * t.lavaEmission,
                t.lavaHot.b * t.lavaEmission, 1f);
        }

        static Material[] Swap(Renderer[] renderers, Material material)
        {
            if (renderers == null) return new Material[0];
            var saved = new Material[renderers.Length];
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] == null) continue;
                saved[i] = renderers[i].sharedMaterial;
                renderers[i].sharedMaterial = material;
            }
            return saved;
        }

        void RestoreMaterials()
        {
            RestoreRenderers(rockRenderers, savedRock);
            RestoreRenderers(lavaRenderers, savedLava);
            savedRock = null;
            savedLava = null;
        }

        static void RestoreRenderers(Renderer[] renderers, Material[] saved)
        {
            if (renderers == null || saved == null) return;
            int count = Mathf.Min(renderers.Length, saved.Length);
            for (int i = 0; i < count; i++)
                if (renderers[i] != null) renderers[i].sharedMaterial = saved[i];
        }

        void BuildVfx(VolcanoTuning t)
        {
            Vector3 origin = vfxAnchor != null ? vfxAnchor.position : transform.position;
            Texture2D particleTex = VolcanoLook.ToTexture(
                VolcanoLook.BuildParticlePixels(64), 64, "Particula (generada)", false);
            generated.Add(particleTex);

            Material emberMat = VolcanoLook.CreateParticleMaterial(particleTex, Color.white, true);
            Material ashMat = VolcanoLook.CreateParticleMaterial(particleTex, Color.white, false);
            generated.Add(emberMat);
            generated.Add(ashMat);

            vfxObjects.Add(CreateEmbers(t, origin, emberMat));
            vfxObjects.Add(CreateAsh(t, origin, ashMat));
        }

        GameObject CreateEmbers(VolcanoTuning t, Vector3 origin, Material material)
        {
            GameObject go = NewParticleObject("Brasas", origin);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.duration = 6f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(3f, 6f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.2f, 0.8f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.12f);
            main.startColor = new ParticleSystem.MinMaxGradient(t.emberColor);
            main.maxParticles = Mathf.Max(1, t.emberRate * 8);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = -0.02f;

            var emission = ps.emission;
            emission.rateOverTime = new ParticleSystem.MinMaxCurve(t.emberRate);

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(t.vfxRadius, 1.5f, t.vfxRadius);

            var velocity = ps.velocityOverLifetime;
            velocity.enabled = true;
            velocity.space = ParticleSystemSimulationSpace.World;
            velocity.x = new ParticleSystem.MinMaxCurve(t.wind.x * 0.25f, t.wind.x * 0.6f);
            velocity.y = new ParticleSystem.MinMaxCurve(0.8f, 2.2f);
            velocity.z = new ParticleSystem.MinMaxCurve(t.wind.z * 0.25f, t.wind.z * 0.6f);

            var gradient = new Gradient();
            gradient.SetKeys(
                new[]
                {
                    new GradientColorKey(new Color(1f, 0.9f, 0.5f, 1f), 0f),
                    new GradientColorKey(t.emberColor, 1f),
                },
                new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(1f, 0.15f),
                    new GradientAlphaKey(0f, 1f),
                });
            var color = ps.colorOverLifetime;
            color.enabled = true;
            color.color = new ParticleSystem.MinMaxGradient(gradient);

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1f,
                new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0.2f)));

            ConfigureRenderer(go, material, true);
            ps.Play(true);
            return go;
        }

        GameObject CreateAsh(VolcanoTuning t, Vector3 origin, Material material)
        {
            GameObject go = NewParticleObject("Ceniza", origin);
            var ps = go.AddComponent<ParticleSystem>();
            var main = ps.main;
            main.loop = true;
            main.duration = 8f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(8f, 14f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.1f, 0.4f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.08f);
            main.startColor = new ParticleSystem.MinMaxGradient(t.ashColor);
            main.maxParticles = Mathf.Max(1, t.ashRate * 12);
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = 0.015f;

            var emission = ps.emission;
            emission.rateOverTime = new ParticleSystem.MinMaxCurve(t.ashRate);

            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(t.vfxRadius * 1.6f, 8f, t.vfxRadius * 1.6f);
            shape.position = new Vector3(0f, 8f, 0f);

            var velocity = ps.velocityOverLifetime;
            velocity.enabled = true;
            velocity.space = ParticleSystemSimulationSpace.World;
            velocity.x = new ParticleSystem.MinMaxCurve(t.wind.x * 0.6f, t.wind.x);
            velocity.y = new ParticleSystem.MinMaxCurve(-0.9f, -0.3f);
            velocity.z = new ParticleSystem.MinMaxCurve(t.wind.z * 0.6f, t.wind.z);

            var gradient = new Gradient();
            gradient.SetKeys(
                new[]
                {
                    new GradientColorKey(t.ashColor, 0f),
                    new GradientColorKey(t.ashColor, 1f),
                },
                new[]
                {
                    new GradientAlphaKey(0f, 0f),
                    new GradientAlphaKey(0.8f, 0.2f),
                    new GradientAlphaKey(0f, 1f),
                });
            var color = ps.colorOverLifetime;
            color.enabled = true;
            color.color = new ParticleSystem.MinMaxGradient(gradient);

            ConfigureRenderer(go, material, false);
            ps.Play(true);
            return go;
        }

        GameObject NewParticleObject(string name, Vector3 position)
        {
            var go = new GameObject(name)
            {
                hideFlags = HideFlags.DontSave | HideFlags.NotEditable,
            };
            go.transform.SetParent(transform, false);
            go.transform.position = position;
            return go;
        }

        static void ConfigureRenderer(GameObject go, Material material, bool additive)
        {
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.alignment = ParticleSystemRenderSpace.View;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            renderer.sortingOrder = additive ? 1 : 0;
        }

        static void DestroySafe(Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Destroy(o);
            else DestroyImmediate(o);
        }
    }
}
