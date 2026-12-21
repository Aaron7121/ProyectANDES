using ANDES.Colossus;
using ANDES.Core;
using UnityEngine;

namespace ANDES.Encounter
{
    /// <summary>Música local por zona: tutorial, bosque y jefe; el jefe manda hasta reiniciar el encuentro.</summary>
    public sealed class MusicDirector : MonoBehaviour
    {
        [SerializeField] AudioTuning tuning;
        [SerializeField] Vector3 forestCenter = new(0f, 50f, 300f);
        [SerializeField] Vector3 forestSize = new(400f, 160f, 600f);

        AudioSource active;
        AudioSource fading;
        Coroutine fade;
        ColossusBody colossus;
        MusicTrack current;
        bool hasTrack;
        bool bossStarted;
        bool inForest;
        float bossCheckAfter;

        void Awake()
        {
            active = CreateSource("Música A");
            fading = CreateSource("Música B");
        }

        void OnEnable()
        {
            EventBus.Subscribe<ColossusPhaseChanged>(OnPhaseChanged);
            EventBus.Subscribe<EncounterRestarted>(OnRestarted);
        }

        void OnDisable()
        {
            EventBus.Unsubscribe<ColossusPhaseChanged>(OnPhaseChanged);
            EventBus.Unsubscribe<EncounterRestarted>(OnRestarted);
            if (fade != null) StopCoroutine(fade);
            fade = null;
        }

        void Start()
        {
            colossus = FindAnyObjectByType<ColossusBody>();
            RefreshZone();
            PlaySelected(force: true);
        }

        void Update()
        {
            if (tuning == null) return;
            RefreshZone();
            if (colossus == null) colossus = FindAnyObjectByType<ColossusBody>();
            if (!bossStarted && Time.time >= bossCheckAfter && colossus != null && colossus.IsSpawned)
            {
                ColossusPhase phase = ColossusStates.PhaseAt(colossus.State, colossus.SampleTime);
                if (phase is ColossusPhase.Awaken or ColossusPhase.Chaos) bossStarted = true;
            }
            PlaySelected(force: false);
        }

        AudioSource CreateSource(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            AudioSource source = go.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = true;
            source.spatialBlend = 0f;
            source.dopplerLevel = 0f;
            if (tuning != null && tuning.musicOutput != null) source.outputAudioMixerGroup = tuning.musicOutput;
            return source;
        }

        void RefreshZone()
        {
            IClimberView local = ClimberRegistry.Local;
            if (local == null)
            {
                inForest = false;
                return;
            }
            Vector3 p = local.BodyCenter;
            Vector3 half = new(Mathf.Abs(forestSize.x) * 0.5f, Mathf.Abs(forestSize.y) * 0.5f,
                Mathf.Abs(forestSize.z) * 0.5f);
            Vector3 d = p - forestCenter;
            inForest = Mathf.Abs(d.x) <= half.x && Mathf.Abs(d.y) <= half.y && Mathf.Abs(d.z) <= half.z;
        }

        void PlaySelected(bool force)
        {
            if (tuning == null) return;
            MusicTrack track = MusicSelector.Select(bossStarted, inForest);
            if (!force && hasTrack && track == current) return;
            AudioClip clip = ClipFor(track);
            if (clip == null) return;
            current = track;
            hasTrack = true;
            if (fade != null) StopCoroutine(fade);
            fade = StartCoroutine(Crossfade(clip));
        }

        AudioClip ClipFor(MusicTrack track) => track switch
        {
            MusicTrack.Tutorial => tuning.tutorialMusic,
            MusicTrack.Forest => tuning.forestMusic,
            MusicTrack.Boss => tuning.bossMusic,
            _ => null,
        };

        System.Collections.IEnumerator Crossfade(AudioClip clip)
        {
            AudioSource from = active;
            AudioSource to = fading;
            active = to;
            fading = from;
            to.clip = clip;
            to.loop = true;
            to.volume = 0f;
            to.Play();

            float duration = Mathf.Max(0f, tuning.musicCrossfadeSeconds);
            float target = tuning.musicVolume;
            float start = from != null ? from.volume : 0f;
            if (duration > 0f)
            {
                for (float elapsed = 0f; elapsed < duration; elapsed += Time.unscaledDeltaTime)
                {
                    float k = Mathf.Clamp01(elapsed / duration);
                    to.volume = Mathf.Lerp(0f, target, k);
                    if (from != null) from.volume = Mathf.Lerp(start, 0f, k);
                    yield return null;
                }
            }
            to.volume = target;
            if (from != null)
            {
                from.Stop();
                from.volume = 0f;
            }
            fade = null;
        }

        void OnPhaseChanged(ColossusPhaseChanged e)
        {
            bool next = MusicSelector.NextBossStarted(bossStarted, e.To);
            if (next == bossStarted) return;
            bossStarted = next;
            PlaySelected(force: false);
        }

        void OnRestarted(EncounterRestarted _)
        {
            bossStarted = false;
            bossCheckAfter = Time.time + 1f;
            RefreshZone();
            PlaySelected(force: true);
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.2f, 0.8f, 0.35f, 0.8f);
            Gizmos.DrawWireCube(forestCenter, forestSize);
        }
    }
}
