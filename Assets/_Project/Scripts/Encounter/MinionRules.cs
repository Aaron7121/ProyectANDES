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

        /// <summary>Un golpe de suelo del coloso entierra a un esbirro de tierra si es dirigido y cae en su núcleo.</summary>
        public static bool DirectedImpactDefeats(float strength, float minStrength, float distance, float coreRadius,
                                                  float margin) =>
            strength >= minStrength && distance <= coreRadius + Mathf.Max(0f, margin);
    }
}
