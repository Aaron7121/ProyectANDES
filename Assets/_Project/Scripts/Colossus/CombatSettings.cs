using System;
using UnityEngine;

namespace ANDES.Colossus
{
    [Serializable]
    public class ImpactProfile
    {
        [Min(0)] public float directDamage, waveDamage, pushSpeed;
        [Min(0)] public float coreRadius, radius;
        [Range(0, 1)] public float strength;

        public ImpactProfile(float direct, float wave, float push, float core, float range, float power)
        {
            directDamage = direct;
            waveDamage = wave;
            pushSpeed = push;
            coreRadius = core;
            radius = range;
            strength = power;
        }
    }

    [Serializable]
    public struct FootContact
    {
        public string support;
        [Range(0, 1)] public float phase;
        [Tooltip("Centro de apoyo XZ a escala 1 en el espacio de la raíz al tocar suelo.")]
        public Vector2 center;

        public FootContact(string bone, float at, float x, float z)
        {
            support = bone;
            phase = at;
            center = new Vector2(x, z);
        }
    }

    [Serializable]
    public class GroundAttack
    {
        public string name;
        [Tooltip("Sin clip específico usa el golpe frontal del prefab.")]
        public AnimationClip clip;
        public FootContact contact;
        [Min(1.5f)] public float windup;
        [Min(0.1f)] public float recovery;
        public ImpactProfile impact;

        public float Windup => Mathf.Max(CombatSettings.MinWarning, windup);
        public float Length => Windup + Mathf.Max(0.1f, recovery);
    }

    // Datos del modelo dentro de ColossusTuning. Sustituir clips o apoyos no cambia la IA ni Player.
    [Serializable]
    public class CombatSettings
    {
        public const float MinWarning = 1.5f;
        public bool enabled = true;
        [Header("Arena plana en el espacio de la raíz")]
        [Min(1)] public float arenaRadius = 110f;
        [Min(0)] public float clearance = 23f;
        [Min(0)] public float obstacleProbeHeight = 1.5f;
        public LayerMask obstacles = Physics.DefaultRaycastLayers;
        [Range(1, 90)] public float avoidanceDegrees = 30f;
        [Min(0)] public float patrolSpeed = 0.85f, pursuitSpeed = 6.2f, enragedSpeed = 8.2f;
        [Min(0)] public float closeRange = 38f, closeSpeed = 7.6f;
        [Min(0)] public float turnSpeed = 10f, riderTurnSpeed = 2f;
        [Range(0, 90)] public float walkAngle = 50f;
        [Min(0)] public float turnStrideRadius = 6f;
        [Min(0)] public float haltDistance = 1f;
        [Min(0)] public float planLead = 0.45f;
        [Min(1.5f)] public float stepWarning = 1.9f;
        [Min(0.1f)] public float segmentSeconds = 2.8f;
        [Min(0)] public float alertSeconds = 1.7f;
        [Tooltip("Clips manuales opcionales, in situ. Los giros representan un ciclo de apoyos.")]
        public AnimationClip alertClip, leftTurnClip, rightTurnClip;
        public FootContact[] leftTurnFeet = Array.Empty<FootContact>();
        public FootContact[] rightTurnFeet = Array.Empty<FootContact>();

        public FootContact[] Supports(in HuntSegment leg)
        {
            if (leg.Action != HuntAction.Turn) return feet;
            if (leg.Turn < 0 && leftTurnClip != null && leftTurnFeet.Length > 0) return leftTurnFeet;
            if (leg.Turn > 0 && rightTurnClip != null && rightTurnFeet.Length > 0) return rightTurnFeet;
            return feet;
        }
        [Header("Mirada relativa al cuerpo")]
        [Range(0, 90)] public float lookYaw = 42f, lookDown = 30f;
        [Range(0, 1)] public float neckShare = 0.45f;
        [Min(0.1f)] public float gazeSeconds = 1.2f;
        [Header("Impactos en metros de juego")]
        [Min(0)] public float hitCooldown = 0.8f;
        [Min(0)] public float maxContactHeight = 3.5f;
        [Min(0)] public float attackCooldown = 2f, enragedCooldown = 1f;
        [Range(0, 1)] public float attackReach = 0.85f;
        [Min(0)] public float shakeBuffer = 0.5f;
        public ImpactProfile step = new(20, 8, 5, 1.8f, 4, 0.35f);
        public ImpactProfile stomp = new(35, 15, 8, 2, 6, 0.65f);
        [Range(0, 1)] public float massiveThreshold = 0.95f;
        [Header("Onda expansiva del golpe frontal")]
        [Min(1)] public float waveSpeed = 18f;
        [Min(0)] public float firstMassiveDelay = 6f;
        [Min(1)] public float massiveInterval = 16f, enragedMassiveInterval = 12f;
        [Tooltip("Probabilidad de una segunda onda en el golpe masivo.")]
        [Range(0, 1)] public float doubleWaveChance = 0.5f;
        [Tooltip("Segundos entre los dos frentes. Se reserva al menos un aviso completo.")]
        [Min(MinWarning)] public float waveGap = 2f;
        [Range(0, 1)] public float echoFeedback = 0.5f;
        public float WaveGap => Mathf.Max(Mathf.Max(waveGap, MinWarning + Mathf.Max(0, planLead)), hitCooldown);
        [Min(0)] public float openingRange = 40f;
        public float WaveSpeed => Mathf.Max(1f, waveSpeed);
        public ImpactProfile massive = new(75, 40, 15, 4, 48, 1);
        public FootContact[] feet = {
            new("FrontLeftLower", 0.95f, 6.32f, 2.28f),
            new("FrontRightLower", 0.15f, -6.08f, 2.54f),
            new("HindLeftLower", 0.35f, 3.12f, -4.26f),
            new("HindRightLower", 0.75f, -2.74f, -4.06f),
            new("FrontCenterLower", 0.55f, -0.06f, 5.48f),
        };
        public GroundAttack[] attacks = {
            new() {
                name = "Golpe frontal", contact = new("FrontCenterLower", 0.58f, 0.17f, 5.08f),
                windup = 2.8f, recovery = 2.7f, impact = new(55, 30, 12, 3, 10, 1)
            }
        };
        public ImpactFeedbackProfile feedback = new();

        public float Warning => Mathf.Max(MinWarning, stepWarning);
        public float Horizon => Warning + Mathf.Max(0, planLead);
        public float Segment => Mathf.Max(segmentSeconds, Horizon + Mathf.Max(0.01f, planLead));
    }
}
