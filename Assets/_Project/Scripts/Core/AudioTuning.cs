using UnityEngine;
using UnityEngine.Audio;

namespace ANDES.Core
{
    /// <summary>Ajustes y clips de audio local del prototipo.</summary>
    [CreateAssetMenu(menuName = "ANDES/Audio Tuning", fileName = "AudioTuning")]
    public sealed class AudioTuning : ScriptableObject
    {
        [Header("Música")]
        public AudioClip tutorialMusic;
        public AudioClip forestMusic;
        public AudioClip bossMusic;
        [Range(0f, 1f)] public float musicVolume = 0.55f;
        [Min(0f)] public float musicCrossfadeSeconds = 1.2f;
        public AudioMixerGroup musicOutput;

        [Header("SFX del escalador")]
        public AudioClip pickaxe1;
        public AudioClip pickaxe2;
        public AudioClip ropeLoop;
        public AudioClip touchFloor;
        [Range(0f, 1f)] public float sfxVolume = 0.8f;
        [Min(0.05f)] public float pickaxeInterval = 0.55f;
        [Min(0f)] public float pickaxeMinSpeed = 0.05f;
        [Min(0f)] public float landingMinFallSpeed = 2f;
        [Range(0f, 1f)] public float ropeVolume = 0.6f;
        public AudioMixerGroup sfxOutput;
    }
}
