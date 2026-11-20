using UnityEngine;

namespace ANDES.Colossus
{
    /// <summary>
    /// Retumbo de la Sacudida (S3 · B4, issue #70): un ruido grave que sube con el aviso, suena en la Sacudida y se apaga
    /// al enderezarse. Es presentación local de cada máquina, sin red: sale de <see cref="ColossusBody.ShakeEnvelope"/>.
    /// Acompaña al aviso visual (se agacha y tiembla) y al rótulo de <c>ColossusDebugKeys</c>; nada de la Sacudida
    /// depende solo de él (GDD 8). El clip se genera al arrancar (ruido marrón), así que no hay archivo de audio. Suena
    /// desde la pelvis, que es lo que se mueve.
    /// </summary>
    [RequireComponent(typeof(ColossusBody))]
    [DisallowMultipleComponent]
    public class ColossusRumble : MonoBehaviour
    {
        const int SampleRate = 22050;
        const int ClipSamples = SampleRate * 2;
        const int LoopFade = SampleRate / 10;
        const float Pitch = 0.8f;

        ColossusBody body;
        AudioSource source;

        void Awake()
        {
            body = GetComponent<ColossusBody>();
            Transform pelvis = body.Bone(ColossusBone.Pelvis);
            source = (pelvis != null ? pelvis.gameObject : gameObject).AddComponent<AudioSource>();
            source.clip = BrownNoise();
            source.loop = true;
            source.playOnAwake = false;
            source.spatialBlend = 1f;
            source.rolloffMode = AudioRolloffMode.Linear;
            source.dopplerLevel = 0f;
            source.pitch = Pitch;
            source.volume = 0f;
        }

        void Update()
        {
            ColossusTuning tuning = body.Tuning;
            float volume = tuning != null ? tuning.shakeRumbleVolume * body.ShakeEnvelope : 0f;
            if (tuning != null)
            {
                source.maxDistance = tuning.shakeRumbleMaxDistance;
                source.minDistance = 0.1f * tuning.shakeRumbleMaxDistance;
            }
            source.volume = volume;
            if (volume > 0f && !source.isPlaying) source.Play();
            else if (volume <= 0f && source.isPlaying) source.Stop();
        }

        void OnDestroy()
        {
            if (source != null && source.clip != null) Destroy(source.clip);
        }

        // Ruido marrón (ruido blanco integrado con fuga): grave y continuo. El final se funde con lo que seguiría, así que
        // el bucle no hace clic.
        static AudioClip BrownNoise()
        {
            var raw = new float[ClipSamples + LoopFade];
            var random = new System.Random(70);
            double y = 0.0, peak = 1e-6;
            for (int i = 0; i < raw.Length; i++)
            {
                y = 0.995 * y + 0.05 * (2.0 * random.NextDouble() - 1.0);
                raw[i] = (float)y;
                peak = System.Math.Max(peak, System.Math.Abs(y));
            }

            var data = new float[ClipSamples];
            float gain = (float)(0.9 / peak);
            for (int i = 0; i < ClipSamples; i++)
            {
                float sample = raw[i];
                if (i < LoopFade)
                {
                    float w = i / (float)LoopFade;
                    sample = w * raw[i] + (1f - w) * raw[ClipSamples + i];
                }
                data[i] = sample * gain;
            }

            AudioClip clip = AudioClip.Create("Retumbo de la Sacudida", ClipSamples, 1, SampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
