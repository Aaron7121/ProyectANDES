using ANDES.Core;
using UnityEngine;

namespace ANDES.Player
{
    /// <summary>SFX locales del escalador: pico al trepar con movimiento, cuerda colgado y golpe al aterrizar.</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(ClimberMotor))]
    public sealed class ClimberAudio : MonoBehaviour
    {
        [SerializeField] AudioTuning tuning;

        ClimberMotor motor;
        AudioSource pickaxeSource;
        AudioSource ropeSource;
        AudioSource landingSource;
        int pickaxeIndex;
        float nextPickaxe;
        float lastFallSpeed;

        void Awake()
        {
            motor = GetComponent<ClimberMotor>();
            pickaxeSource = CreateSource("Pico local");
            ropeSource = CreateSource("Cuerda local");
            ropeSource.loop = true;
            landingSource = CreateSource("Caída local");
        }

        void OnEnable()
        {
            if (motor != null) motor.StateChanged += OnStateChanged;
        }

        void OnDisable()
        {
            if (motor != null) motor.StateChanged -= OnStateChanged;
            StopAll();
        }

        AudioSource CreateSource(string name)
        {
            var child = new GameObject(name);
            child.transform.SetParent(transform, false);
            AudioSource source = child.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.dopplerLevel = 0f;
            return source;
        }

        void Update()
        {
            if (tuning == null || motor == null || !motor.IsSpawned || !motor.IsOwner) return;

            ClimberState state = motor.State;
            if (state is ClimberState.Fall or ClimberState.WallJump)
                lastFallSpeed = Mathf.Max(lastFallSpeed, -motor.Velocity.y);
            else if (state is ClimberState.Walk or ClimberState.Rest or ClimberState.Climb or ClimberState.Hang)
                lastFallSpeed = 0f;

            if (ClimberAudioRules.ShouldPlayPickaxe(state, motor.Velocity.magnitude, tuning.pickaxeMinSpeed))
            {
                if (Time.time >= nextPickaxe)
                {
                    AudioClip clip = pickaxeIndex == 0 ? tuning.pickaxe1 : tuning.pickaxe2;
                    if (clip == null) clip = pickaxeIndex == 0 ? tuning.pickaxe2 : tuning.pickaxe1;
                    if (clip != null) pickaxeSource.PlayOneShot(clip, tuning.sfxVolume);
                    pickaxeIndex ^= 1;
                    nextPickaxe = Time.time + tuning.pickaxeInterval;
                }
            }
            else
            {
                nextPickaxe = 0f;
            }

            bool rope = ClimberAudioRules.ShouldLoopRope(state);
            if (rope)
            {
                if (tuning.ropeLoop != null && !ropeSource.isPlaying)
                {
                    ropeSource.clip = tuning.ropeLoop;
                    ropeSource.volume = tuning.ropeVolume;
                    ropeSource.Play();
                }
            }
            else if (ropeSource.isPlaying)
            {
                ropeSource.Stop();
            }
        }

        void OnStateChanged(ClimberState from, ClimberState to)
        {
            if (tuning == null || !motor.IsOwner) return;
            if (ClimberAudioRules.ShouldPlayLanding(from, to, lastFallSpeed, tuning.landingMinFallSpeed) &&
                tuning.touchFloor != null)
                landingSource.PlayOneShot(tuning.touchFloor, tuning.sfxVolume);
        }

        void StopAll()
        {
            if (pickaxeSource != null) pickaxeSource.Stop();
            if (ropeSource != null) ropeSource.Stop();
            if (landingSource != null) landingSource.Stop();
        }
    }
}
