using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Brazos y piernas del modelo Humanoid para el IK de <see cref="ClimberVisual"/> (ADR-009, capa 3). El Animator
    /// escribe la pose del clip antes de LateUpdate; aquí se lee y se corrige sobre los huesos con
    /// <see cref="LimbSolver"/>, cuando el cuerpo ya está en su sitio de este frame.
    /// <para>Cada frame: <see cref="Begin"/>, leer y resolver, <see cref="End"/>. Si el Animator no escribió la pose en
    /// este frame, Begin devuelve los huesos a la del clip: sin eso la corrección se sumaría a la anterior.</para>
    /// Solo cosmético y local: no se replica nada (ADR-002).
    /// </summary>
    public sealed class ClimberLimbRig
    {
        public const int LeftHand = 0, RightHand = 1, LeftFoot = 2, RightFoot = 3, Count = 4;

        static readonly HumanBodyBones[] Chains =
        {
            HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand,
            HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand,
            HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot,
            HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot,
        };

        readonly Transform[] bones = new Transform[Chains.Length];
        readonly Quaternion[] clip = new Quaternion[Chains.Length];
        readonly Quaternion[] written = new Quaternion[Chains.Length];
        bool hasWritten;

        ClimberLimbRig() { }

        /// <summary>
        /// Null si el modelo no es Humanoid o le falta alguno de los 12 huesos; en <paramref name="problem"/>, por qué.
        /// </summary>
        public static ClimberLimbRig TryBuild(Animator animator, out string problem)
        {
            problem = null;
            if (animator == null) { problem = "sin Animator"; return null; }
            if (!animator.isHuman) { problem = "el Animator no es Humanoid"; return null; }
            var rig = new ClimberLimbRig();
            for (int i = 0; i < Chains.Length; i++)
            {
                rig.bones[i] = animator.GetBoneTransform(Chains[i]);
                if (rig.bones[i] != null) continue;
                problem = $"falta el hueso {Chains[i]}";
                return null;
            }
            return rig;
        }

        public static bool IsHand(int limb) => limb <= RightHand;

        /// <summary>Hombro o cadera.</summary>
        public Vector3 Root(int limb) => bones[limb * 3].position;

        /// <summary>Mano o pie, tal como está ahora: tras <see cref="Begin"/>, donde lo pone el clip.</summary>
        public Vector3 Tip(int limb) => bones[limb * 3 + 2].position;

        /// <summary>Largo del brazo o la pierna en metros.</summary>
        public float Length(int limb) =>
            Vector3.Distance(bones[limb * 3].position, bones[limb * 3 + 1].position) +
            Vector3.Distance(bones[limb * 3 + 1].position, bones[limb * 3 + 2].position);

        /// <summary>Antes de leer la pose: deja en los huesos la del clip.</summary>
        public void Begin()
        {
            for (int i = 0; i < bones.Length; i++)
            {
                Quaternion now = bones[i].localRotation;
                // Exacta a propósito: es el mismo valor que se leyó en End si nadie lo volvió a escribir.
                if (hasWritten && now.Equals(written[i])) bones[i].localRotation = clip[i];
                else clip[i] = now;
            }
        }

        /// <summary>
        /// Lleva la mano o el pie a <paramref name="target"/>. Conserva su giro, más <paramref name="tipTurn"/>.
        /// </summary>
        public void Solve(int limb, Vector3 target, Vector3 bendHint, float softStart, Quaternion tipTurn)
        {
            Transform root = bones[limb * 3], mid = bones[limb * 3 + 1], tip = bones[limb * 3 + 2];
            Quaternion tipRotation = tip.rotation;
            if (LimbSolver.Solve(root.position, mid.position, tip.position, target, bendHint, softStart,
                                 out Quaternion rootTurn, out Quaternion midTurn))
            {
                mid.rotation = midTurn * mid.rotation;
                root.rotation = rootTurn * root.rotation;
            }
            tip.rotation = tipTurn * tipRotation;
        }

        /// <summary>Al terminar con los huesos en este frame.</summary>
        public void End()
        {
            for (int i = 0; i < bones.Length; i++) written[i] = bones[i].localRotation;
            hasWritten = true;
        }
    }
}
