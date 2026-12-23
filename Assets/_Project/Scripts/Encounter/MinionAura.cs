using UnityEngine;
using UnityEngine.Rendering;

namespace ANDES.Encounter
{
    // Presentación local. El humo se queda con el esbirro y las chispas se desprenden en espacio de mundo.
    sealed class MinionAura
    {
        readonly ParticleSystem smoke, sparks;
        readonly Material smokeMat, sparkMat, coreMat;
        readonly GameObject core;
        readonly Transform origin;
        readonly float coreScale;
        Vector3 previous;
        float remainder;
        bool tracking;
        bool wasRolling;
        public bool HasCore => core != null;

        public MinionAura(Transform parent, MinionTuning t, int seed)
        {
            if (t.auraShader == null || !t.auraShader.isSupported) return;
            origin = new GameObject("Aura").transform;
            origin.SetParent(parent, false);
            origin.localPosition = Vector3.up * (t.visualHeight * 0.5f);
            smokeMat = MakeMaterial(0, "Humo");
            sparkMat = MakeMaterial(1, "Destellos");
            coreMat = MakeMaterial(2, "Núcleo");
            coreMat.renderQueue = (int)RenderQueue.Transparent - 1;
            sparkMat.renderQueue = (int)RenderQueue.Transparent + 1;
            smoke = CreateParticles(smokeMat, false);
            sparks = CreateParticles(sparkMat, true);

            core = new GameObject("Núcleo de humo");
            core.transform.SetParent(origin, false);
            var sphere = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
            coreScale = t.rollRadius / sphere.bounds.extents.y;
            core.AddComponent<MeshFilter>().sharedMesh = sphere;
            var renderer = core.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = coreMat;
            renderer.shadowCastingMode = ShadowCastingMode.On;
            renderer.receiveShadows = false;
            core.SetActive(false);

            Material MakeMaterial(int mode, string name)
            {
                var mat = new Material(t.auraShader) { name = name };
                mat.SetFloat("_Mode", mode);
                mat.SetColor("_Glow", t.sparkColor);
                return mat;
            }

            ParticleSystem CreateParticles(Material mat, bool trails)
            {
                var go = new GameObject(mat.name);
                go.transform.SetParent(origin, false);
                var ps = go.AddComponent<ParticleSystem>();
                ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                ps.randomSeed = (uint)(seed * 2 + (trails ? 2 : 1));
                var main = ps.main;
                main.playOnAwake = false;
                main.simulationSpace = trails ? ParticleSystemSimulationSpace.World : ParticleSystemSimulationSpace.Local;
                main.startLifetime = trails ? t.sparkSeconds : t.smokeSeconds;
                main.maxParticles = trails ? 96 : Mathf.Max(1, t.smokeCount * 3);
                main.startSpeed = 0f;
                float size = trails ? t.sparkSize : t.smokeSize;
                main.startSize = new ParticleSystem.MinMaxCurve(size * 0.55f, size);
                main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
                var emission = ps.emission;
                emission.rateOverTime = trails ? 0f : t.smokeCount / t.smokeSeconds;
                var shape = ps.shape;
                shape.shapeType = ParticleSystemShapeType.Sphere;
                shape.radius = t.visualHeight * (trails ? 0.44f : 0.49f);
                shape.radiusThickness = 0.25f;
                var drift = ps.velocityOverLifetime;
                drift.enabled = true;
                drift.y = t.smokeSize / t.smokeSeconds * 0.28f;
                var fade = ps.colorOverLifetime;
                fade.enabled = true;
                var gradient = new Gradient();
                gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                    new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(trails ? 1f : 0.76f, 0.18f),
                        new GradientAlphaKey(0f, 1f) });
                fade.color = gradient;
                var r = go.GetComponent<ParticleSystemRenderer>();
                r.sharedMaterial = mat;
                r.shadowCastingMode = ShadowCastingMode.Off;
                r.receiveShadows = false;
                return ps;
            }
        }

        public void Show(in MinionSnapshot state, MinionTuning t, float curl, float spin)
        {
            if (origin == null) return;
            bool rolling = state.Phase == MinionPhase.Rolling;
            origin.localPosition = Vector3.up * Mathf.Lerp(t.visualHeight * 0.42f, t.rollRadius, curl);
            core.SetActive(curl > 0f);
            if (curl > 0f)
            {
                core.transform.localScale = Vector3.one * (coreScale * curl);
                coreMat.SetFloat("_Spin", spin);
            }
            if (state.Phase == MinionPhase.Falling)
            {
                if (smoke.isEmitting) smoke.Stop(false);
                if (sparks.isEmitting) sparks.Stop(false);
            }
            else
            {
                if (!smoke.isPlaying) smoke.Play(false);
                if (!sparks.isPlaying) sparks.Play(false);
                if (rolling != wasRolling)
                {
                    // La nube cubre el cambio de silueta al entrar y salir de la bola.
                    smoke.Emit(t.smokeCount);
                }
                if (tracking && state.Phase is MinionPhase.Chase or MinionPhase.Rolling)
                {
                    float distance = Vector3.Distance(previous, state.Position);
                    remainder += distance * t.sparksPerMeter;
                    int count = Mathf.FloorToInt(remainder);
                    remainder -= count;
                    if (count > 0) sparks.Emit(Mathf.Min(count, sparks.main.maxParticles));
                }
            }
            tracking = true;
            wasRolling = rolling;
            previous = state.Position;
        }

        public void Clear()
        {
            if (origin == null) return;
            tracking = false;
            wasRolling = false;
            remainder = 0f;
            smoke.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            sparks.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
        }

        public void Destroy()
        {
            if (smokeMat != null) Object.Destroy(smokeMat);
            if (sparkMat != null) Object.Destroy(sparkMat);
            if (coreMat != null) Object.Destroy(coreMat);
        }
    }
}
