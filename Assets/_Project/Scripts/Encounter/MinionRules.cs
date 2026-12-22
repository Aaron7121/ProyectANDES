using ANDES.Colossus;
using UnityEngine;

namespace ANDES.Encounter
{
    /// <summary>
    /// Reglas puras de los esbirros (sin red ni escena) para las pruebas EditMode y para que el anfitrión y los clientes
    /// apliquen los mismos límites. El anfitrión manda.
    /// </summary>
    public static class MinionRules
    {
        public const int SlotCount = 4;

        /// <summary>Tierra máxima según jugadores conectados (opción B aprobada).</summary>
        public static int GroundCap(int players) => players >= 4 ? 2 : 1;

        /// <summary>Cuerpo máximo según jugadores conectados (opción B aprobada).</summary>
        public static int BodyCap(int players) => players >= 3 ? 2 : 1;

        public static MinionKind KindOf(MinionSlot slot) =>
            slot is MinionSlot.GroundOne or MinionSlot.GroundTwo ? MinionKind.Ground : MinionKind.Body;

        public static (int ground, int body) SandboxCounts(MinionTuning tuning, int players)
        {
            int factor = tuning.scaleWithPlayers ? Mathf.Max(1, players) : 1;
            int ground = Mathf.Clamp(tuning.groundMinionCount, 0, MinionTuning.SandboxCapacity) * factor;
            int body = Mathf.Clamp(tuning.bodyMinionCount, 0, MinionTuning.SandboxCapacity) * factor;
            int cap = Mathf.Clamp(tuning.maxActiveMinions, 1, MinionTuning.SandboxCapacity);
            if (ground + body <= cap) return (ground, body);
            int share = Mathf.FloorToInt((float)ground * cap / (ground + body) + 0.5f);
            if (ground > 0 && body > 0 && cap >= 2) share = Mathf.Clamp(share, 1, cap - 1);
            return (share, cap - share);
        }

        public static bool SandboxReady(MinionTuning tuning, int order, double startedAt, double? defeatedAt, double now)
        {
            if (defeatedAt.HasValue)
                return tuning.respawnEnabled && now >= defeatedAt.Value + Mathf.Max(0f, tuning.respawnSeconds);
            return tuning.spawnAllOnAwake || now >= startedAt + order * Mathf.Max(0f, tuning.spawnInterval);
        }

        // Los puestos se distribuyen en círculo. Se amplía el radio si no cabe la separación solicitada.
        public static Vector3 GroundOffset(Vector3 direction, int ordinal, int count, float radius, float separation)
        {
            if (count <= 1) return direction * radius;
            float minRadius = separation / (2f * Mathf.Sin(Mathf.PI / count));
            return Quaternion.AngleAxis(360f * ordinal / count, Vector3.up) * direction * Mathf.Max(radius, minRadius);
        }

        /// <summary>
        /// Zonas permitidas del cuerpo: todo salvo las patas. Incluye la pelvis porque el punto del lomo del coloso
        /// actual está agarrado a ese hueso (ver EncounterTuning.asset).
        /// </summary>
        public static bool IsAllowedBodyBone(ColossusBone bone) =>
            bone is ColossusBone.Pelvis or ColossusBone.Spine or ColossusBone.Chest or ColossusBone.Neck or
                ColossusBone.Head;

        /// <summary>Un esbirro de tierra solo puede atacar a quien está en el suelo del mundo, no sobre el coloso.</summary>
        public static bool CanGroundTarget(bool incapacitated, bool onGround, bool riding) =>
            !incapacitated && onGround && !riding;

        /// <summary>
        /// La embestida o empujón conecta si el objetivo sigue siendo válido y dentro del alcance más el margen de
        /// esquiva. Si no, el esbirro falla (tropieza o resbala).
        /// </summary>
        public static bool StrikeConnects(bool targetStillValid, float distance, float range, float dodgeMargin) =>
            targetStillValid && distance <= range + Mathf.Max(0f, dodgeMargin);

        // Barrido horizontal entre dos muestras del anfitrión. Incluye ambos extremos aunque se salte un frame.
        public static bool RollConnects(Vector3 from, Vector3 to, Vector3 center, float radius)
        {
            Vector3 step = to - from;
            Vector3 offset = center - from;
            step.y = offset.y = 0f;
            float length2 = step.sqrMagnitude;
            float u = length2 > 0f ? Mathf.Clamp01(Vector3.Dot(offset, step) / length2) : 0f;
            return (offset - step * u).sqrMagnitude <= radius * radius;
        }

        /// <summary>Un golpe de suelo del coloso entierra a un esbirro de tierra si es dirigido y cae en su núcleo.</summary>
        public static bool DirectedImpactDefeats(float strength, float minStrength, float distance, float coreRadius,
                                                  float margin) =>
            strength >= minStrength && distance <= coreRadius + Mathf.Max(0f, margin);
    }
}
