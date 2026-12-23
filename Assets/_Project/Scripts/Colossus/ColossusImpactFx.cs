using System.Collections.Generic;
using ANDES.Core;
using UnityEngine;

namespace ANDES.Colossus
{
    /// <summary>Presentación local en el asset de combate. Los radios y el reloj vienen del ataque.</summary>
    [System.Serializable]
    public sealed class ImpactFeedbackProfile
    {
        [Header("Aviso: núcleo continuo, onda discontinua y cuenta atrás")]
        [Min(0.01f)] public float groundOffset = 0.055f;
        [Min(0.01f)] public float doubleRingSpacing = 1.5f;
        [Min(0.01f)] public float groundProbe = 1.25f;
        [Tooltip("Margen para retirar un aviso huérfano si el impacto o su cancelación no llegan.")]
        [Min(0f)] public float warningGrace = 0.5f;
        public Color warning = new(1f, 0.78f, 0.3f);
        public Color countdown = Color.white;

        [Header("Frente de onda del golpe frontal")]
        public Shader shockwaveShader;
        [Min(0.1f)] public float trailWidth = 1.8f;
        [Min(0f)] public float slashHeight = 1.45f;
        [ColorUsage(false, true)] public Color waveColor = new(0.08f, 0.72f, 3.8f);

        [Header("Suelo y partículas al máximo de fuerza")]
        [Min(0f)] public float lift = 0.55f;
        [Min(0.01f)] public float liftSeconds = 0.16f;
        [Min(0.1f)] public float imprintSeconds = 5f;
        public Color soil = new(0.37f, 0.29f, 0.21f);
        public Color dust = new(0.68f, 0.56f, 0.43f, 0.56f);
        [Range(0, 128)] public int dustCount = 48, stoneCount = 22;
        [Min(0.01f)] public float dustSeconds = 1.8f;
        [Min(0f)] public float dustSpeed = 3.2f, stoneSpeed = 5.5f;
        [Min(0f)] public float dustSize = 2.4f, stoneSize = 0.35f;

        [Header("Retumbo espacial y reutilización")]
        [Range(0f, 1f)] public float volume = 0.83f;
        [Min(1f)] public float audibleDistance = 100f;
        [Range(0, 16)] public int prewarm = 4;
    }

    /// <summary>Un objeto por apoyo, desde el anuncio hasta que se asienta el suelo.
    /// No añade colliders, no resuelve daño y no mueve el terreno ni las superficies de agarre.</summary>
    [DisallowMultipleComponent, RequireComponent(typeof(ColossusBody))]
    public sealed class ColossusImpactFx : MonoBehaviour
    {
        sealed class Effect
        {
            public GameObject Root;
            public Transform Core, Wave, Clock, EchoClock, Earth, Front;
            public ParticleSystem Dust, Stones;
            public AudioSource Audio;
            public GroundImpact Event;
            public double Start;
            public float Lifetime;
        }

        readonly List<Effect> active = new();
        readonly RaycastHit[] groundHits = new RaycastHit[32];
        ColossusBody body;
        ImpactFeedbackProfile settings;
        ImpactMedia media;
        Pool<Effect> pool;

        void OnEnable()
        {
            body = GetComponent<ColossusBody>();
            if (body.Combat == null || body.Combat.feedback == null)
                return;
            settings = body.Combat.feedback;
            media = new ImpactMedia(settings);
            pool = new Pool<Effect>(Create, onRelease: Stop, onDestroy: fx => Destroy(fx.Root),
                maxInactive: Mathf.Max(1, settings.prewarm * 2));
            pool.Prewarm(settings.prewarm);
            EventBus.Subscribe<GroundImpact>(OnImpact);
            EventBus.Subscribe<EncounterRestarted>(OnRestart);
        }

        void OnDisable()
        {
            EventBus.Unsubscribe<GroundImpact>(OnImpact);
            EventBus.Unsubscribe<EncounterRestarted>(OnRestart);
            Clear();
            pool?.Clear();
            media?.Dispose();
            media = null;
            pool = null;
        }

        void OnRestart(EncounterRestarted _) => Clear();

        void Clear()
        {
            foreach (Effect fx in active) pool.Release(fx);
            active.Clear();
        }

        Effect Create()
        {
            var fx = new Effect { Root = new GameObject("Pisada local") };
            fx.Root.SetActive(false);
            fx.Root.transform.SetParent(transform, false); // raíz fija del NetworkObject, nunca la pelvis móvil
            fx.Core = media.Shape(fx.Root, media.Core);
            fx.Wave = media.Shape(fx.Root, media.Wave);
            fx.Clock = media.Shape(fx.Root, media.Clock);
            fx.EchoClock = media.Shape(fx.Root, media.Clock);
            fx.Front = media.Shape(fx.Root, media.Front);
            fx.Earth = media.Shape(fx.Root, media.Earth);
            fx.Dust = media.Particles(fx.Root, true);
            fx.Stones = media.Particles(fx.Root, false);
            fx.Audio = fx.Root.AddComponent<AudioSource>();
            fx.Audio.playOnAwake = false;
            fx.Audio.clip = media.Thud;
            fx.Audio.spatialBlend = 1f;
            fx.Audio.dopplerLevel = 0f;
            fx.Audio.rolloffMode = AudioRolloffMode.Linear;
            return fx;
        }

        static void Stop(Effect fx)
        {
            if (!fx.Root || !fx.Root.activeSelf) return;
            fx.Audio.Stop();
            fx.Dust.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            fx.Stones.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
            fx.Root.SetActive(false);
        }

        // La raíz de Sandbox_Colossus queda unos centímetros bajo el plano del escenario.
        // Ajustar solo la representación y omitir el propio pie y los jugadores.
        void PlaceOnFloor(Transform root, Vector3 point)
        {
            float h = settings.groundProbe;
            int n = Physics.RaycastNonAlloc(point + Vector3.up * h, Vector3.down, groundHits,
                2 * h, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            Vector3 up = Vector3.up;
            float closest = float.PositiveInfinity;
            for (int i = 0; i < n; i++)
            {
                RaycastHit hit = groundHits[i];
                if (hit.distance >= closest || hit.collider is CharacterController ||
                    hit.collider.transform.IsChildOf(body.transform)) continue;
                point = hit.point;
                closest = hit.distance;
                up = hit.normal;
            }
            root.SetPositionAndRotation(point + up * settings.groundOffset, Quaternion.FromToRotation(Vector3.up, up));
        }

        void OnImpact(GroundImpact e)
        {
            if (!body.IsSpawned || e.Source != body.NetworkObjectId) return;
            Effect fx = null;
            for (int i = 0; i < active.Count; i++)
            {
                if (active[i].Event.Id != e.Id) continue;
                fx = active[i];
                if (e.Stage == ImpactStage.Cancel)
                {
                    pool.Release(fx);
                    active.RemoveAt(i);
                    return;
                }
                if (fx.Event.Stage == ImpactStage.Hit) return;
                break;
            }
            if (e.Stage == ImpactStage.Cancel) return;
            if (fx == null)
            {
                fx = pool.Get();
                active.Add(fx);
            }
            fx.Start = body.SampleTime;
            fx.Event = e;
            PlaceOnFloor(fx.Root.transform, e.Point);
            bool warn = e.Stage == ImpactStage.Warn;
            fx.Core.gameObject.SetActive(warn && !e.IsEcho);
            fx.Wave.gameObject.SetActive(warn);
            fx.Clock.gameObject.SetActive(warn);
            fx.EchoClock.gameObject.SetActive(warn && e.HasEcho);
            fx.Front.gameObject.SetActive(false);
            fx.Earth.gameObject.SetActive(!warn && !e.IsEcho);
            fx.Root.SetActive(true);
            if (warn)
            {
                fx.Core.localScale = Vector3.one * e.CoreRadius;
                fx.Wave.localScale = fx.Clock.localScale = Vector3.one * e.Radius;
                fx.Lifetime = Mathf.Max(CombatSettings.MinWarning, e.Duration) + settings.warningGrace;
                Animate(fx, 0);
                return;
            }

            if (e.WaveSpeed > 0)
            {
                fx.Front.rotation = Quaternion.identity;
                fx.Front.gameObject.SetActive(true);
            }
            // Solo hubo un golpe físico. El eco tiene su propio frente y un temblor más suave.
            if (e.IsEcho)
            {
                fx.Lifetime = e.TravelSeconds;
                Animate(fx, 0);
                return;
            }
            float power = Mathf.Clamp01(e.Strength);
            fx.Audio.pitch = Mathf.Lerp(1.25f, 0.83f, power);
            fx.Audio.volume = settings.volume * Mathf.Sqrt(power);
            fx.Audio.maxDistance = settings.audibleDistance;
            fx.Audio.minDistance = Mathf.Max(1f, e.CoreRadius);
            fx.Audio.Play();
            float scale = Mathf.Sqrt(power);
            float flight = 2f * settings.stoneSpeed * scale / Mathf.Max(1f, -Physics.gravity.y);
            Emit(fx.Dust, settings.dustCount, settings.dustSize, settings.dustSpeed, settings.dustSeconds, true);
            Emit(fx.Stones, settings.stoneCount, settings.stoneSize, settings.stoneSpeed, flight, false);
            fx.Lifetime = Mathf.Max(settings.imprintSeconds, Mathf.Max(flight, settings.dustSeconds));
            fx.Lifetime = Mathf.Max(fx.Lifetime, fx.Audio.clip.length / fx.Audio.pitch);
            fx.Lifetime = Mathf.Max(fx.Lifetime, e.TravelSeconds);
            fx.Earth.localRotation = Quaternion.Euler(0f, e.Id % 144 * 137.5f, 0f);
            Animate(fx, 0f);

            void Emit(ParticleSystem system, int count, float size, float speed, float lifetime, bool dust)
            {
                int n = Mathf.RoundToInt(count * scale);
                if (n == 0 || lifetime <= 0f || size <= 0f) return;
                system.Play(false);
                for (int i = 0; i < n; i++)
                {
                    float angle = i * 2f * Mathf.PI / n;
                    var radial = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                    float variation = Mathf.Lerp(0.45f, 1f, Mathf.Repeat(i * 0.618034f, 1f));
                    Vector3 direction = radial * variation + Vector3.up * (dust ? 0.24f : variation);
                    var particle = new ParticleSystem.EmitParams
                    {
                        position = radial * e.CoreRadius * variation,
                        velocity = direction * speed * scale,
                        startLifetime = lifetime * (dust ? 1f : variation),
                        startSize = size * variation * scale,
                        startColor = dust ? settings.dust : settings.soil,
                        rotation = angle * Mathf.Rad2Deg,
                    };
                    system.Emit(particle, 1);
                }
            }
        }

        void LateUpdate()
        {
            if (active.Count == 0) return;
            ColossusPhase phase = ColossusStates.PhaseAt(body.State, body.SampleTime);
            if (!body.IsSpawned || (phase != ColossusPhase.Chaos && phase != ColossusPhase.Walk))
            {
                Clear();
                return;
            }
            for (int i = active.Count - 1; i >= 0; i--)
            {
                Effect fx = active[i];
                float age = (float)(body.SampleTime - fx.Start);
                if (age < fx.Lifetime) Animate(fx, age);
                else
                {
                    pool.Release(fx);
                    active.RemoveAt(i);
                }
            }
        }

        void Animate(Effect fx, float age)
        {
            GroundImpact e = fx.Event;
            if (e.Stage == ImpactStage.Warn)
            {
                // Uno o dos anillos móviles anuncian cuántos frentes quedan.
                float fraction = Mathf.Clamp01(age / Mathf.Max(0.001f, e.Duration));
                float spacing = e.HasEcho ? Mathf.Min(settings.doubleRingSpacing, e.Radius - e.CoreRadius) : 0;
                float radius = Mathf.Lerp(e.Radius - spacing, e.CoreRadius, fraction);
                fx.Clock.localScale = Vector3.one * radius;
                if (e.HasEcho) fx.EchoClock.localScale = Vector3.one * (radius + spacing);
                return;
            }
            if (e.WaveSpeed > 0)
            {
                double now = body.SampleTime;
                if (now >= e.ContactTime + e.TravelSeconds) fx.Front.gameObject.SetActive(false);
                else fx.Front.localScale = Vector3.one * e.FrontAt(now);
            }
            if (e.IsEcho) return;
            float up = Mathf.SmoothStep(0f, 1f, age / Mathf.Max(0.01f, settings.liftSeconds));
            float down = Mathf.SmoothStep(0f, 1f, age / Mathf.Max(0.1f, settings.imprintSeconds));
            float height = settings.lift * e.Strength * up * (1f - down);
            fx.Earth.localPosition = Vector3.down * (settings.groundOffset * down);
            fx.Earth.localScale = new Vector3(e.CoreRadius, height, e.CoreRadius);
        }
    }
}
