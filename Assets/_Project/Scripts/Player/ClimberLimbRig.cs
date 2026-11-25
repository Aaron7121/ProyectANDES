using UnityEngine;
using UnityEngine.Animations.Rigging;

namespace ANDES.Player
{
    /// <summary>
    /// IK de manos y pies del escalador con Animation Rigging (AR1.3, issue #58; ADR-009). Lo arma
    /// <see cref="ClimberVisual"/> en tiempo de ejecución sobre el Animator Humanoid del modelo, así que el prefab y el
    /// FBX no cambian. Dos capas del <see cref="RigBuilder"/>:
    /// <list type="number">
    /// <item>Lectura: una <see cref="MultiPositionConstraint"/> por extremidad lleva un «fantasma» a la mano o el pie que
    /// pide el clip, antes del IK. Sin ella, leer el hueso en LateUpdate devolvería la pose ya corregida y la mano se
    /// quedaría congelada.</item>
    /// <item>IK: una <see cref="TwoBoneIKConstraint"/> por extremidad (brazo y antebrazo, muslo y pierna) lleva la mano o
    /// el pie a su objetivo, que es hijo del fantasma: el clip de este frame más la corrección hasta la pared que
    /// <see cref="ClimberVisual"/> calculó en el anterior. Así el IK no va un frame por detrás del clip ni de la base.</item>
    /// </list>
    /// Solo cosmético y local: no se replica nada (ADR-002).
    /// </summary>
    public sealed class ClimberLimbRig
    {
        public const int LeftHand = 0, RightHand = 1, LeftFoot = 2, RightFoot = 3, Count = 4;

        static readonly HumanBodyBones[,] Chains =
        {
            { HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand },
            { HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand },
            { HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot },
            { HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, HumanBodyBones.RightFoot },
        };

        static readonly string[] Names = { "LeftHand", "RightHand", "LeftFoot", "RightFoot" };

        readonly GameObject container;
        readonly Transform[] ghosts = new Transform[Count];
        readonly Transform[] targets = new Transform[Count];
        readonly TwoBoneIKConstraint[] iks = new TwoBoneIKConstraint[Count];
        readonly float[] weights = new float[Count];
        readonly Rig ikRig;

        /// <summary>El modelo: los fantasmas y objetivos viven bajo él.</summary>
        public Transform Model { get; }

        ClimberLimbRig(Animator animator)
        {
            Model = animator.transform;
            container = new GameObject("ClimberIK");
            container.transform.SetParent(Model, false);

            var readRoot = new GameObject("Read");
            readRoot.transform.SetParent(container.transform, false);
            Rig readRig = readRoot.AddComponent<Rig>();
            readRig.weight = 1f;

            var ikRoot = new GameObject("Limbs");
            ikRoot.transform.SetParent(container.transform, false);
            ikRig = ikRoot.AddComponent<Rig>();
            ikRig.weight = 1f;

            for (int limb = 0; limb < Count; limb++)
            {
                Transform root = animator.GetBoneTransform(Chains[limb, 0]);
                Transform mid = animator.GetBoneTransform(Chains[limb, 1]);
                Transform tip = animator.GetBoneTransform(Chains[limb, 2]);

                // Fantasma: bajo el modelo pero fuera del esqueleto, sin animar; la capa de lectura lo pone sobre el
                // hueso del clip.
                ghosts[limb] = new GameObject("Ghost" + Names[limb]).transform;
                ghosts[limb].SetParent(container.transform, false);
                ghosts[limb].position = tip.position;
                targets[limb] = new GameObject("Target" + Names[limb]).transform;
                targets[limb].SetParent(ghosts[limb], false);

                var read = new GameObject("Read" + Names[limb]);
                read.transform.SetParent(readRoot.transform, false);
                MultiPositionConstraint follow = read.AddComponent<MultiPositionConstraint>();
                follow.weight = 1f;
                follow.data.constrainedObject = ghosts[limb];
                var sources = new WeightedTransformArray(0);
                sources.Add(new WeightedTransform(tip, 1f));
                follow.data.sourceObjects = sources;
                follow.data.maintainOffset = false;
                follow.data.offset = Vector3.zero;
                follow.data.constrainedXAxis = true;
                follow.data.constrainedYAxis = true;
                follow.data.constrainedZAxis = true;

                var ik = new GameObject("IK" + Names[limb]);
                ik.transform.SetParent(ikRoot.transform, false);
                TwoBoneIKConstraint twoBone = ik.AddComponent<TwoBoneIKConstraint>();
                twoBone.weight = 0f;
                twoBone.data.root = root;
                twoBone.data.mid = mid;
                twoBone.data.tip = tip;
                twoBone.data.target = targets[limb];
                twoBone.data.hint = null;
                twoBone.data.targetPositionWeight = 1f;
                twoBone.data.targetRotationWeight = 0f; // la mano y el pie conservan el giro del clip
                twoBone.data.hintWeight = 0f;           // y el plano del codo y la rodilla
                twoBone.data.maintainTargetPositionOffset = false;
                twoBone.data.maintainTargetRotationOffset = false;
                iks[limb] = twoBone;
            }

            // El orden de las capas es el de evaluación: primero la lectura, luego el IK.
            RigBuilder builder = animator.GetComponent<RigBuilder>();
            if (builder == null) builder = animator.gameObject.AddComponent<RigBuilder>();
            builder.layers.Add(new RigLayer(readRig));
            builder.layers.Add(new RigLayer(ikRig));
            // Los transforms nuevos tienen que entrar en el enlace del Animator antes de construir el grafo.
            animator.Rebind();
            Valid = builder.Build();
            Builder = builder;
        }

        /// <summary>El grafo del rig se construyó.</summary>
        public bool Valid { get; }

        RigBuilder Builder { get; }

        /// <summary>
        /// Arma el rig si el modelo es Humanoid y tiene los 12 huesos de brazos y piernas. Null si no se puede; en
        /// <paramref name="problem"/>, por qué.
        /// </summary>
        public static ClimberLimbRig TryBuild(Animator animator, out string problem)
        {
            problem = null;
            if (animator == null) { problem = "sin Animator"; return null; }
            if (!animator.isHuman) { problem = "el Animator no es Humanoid"; return null; }
            foreach (HumanBodyBones bone in Chains)
            {
                if (animator.GetBoneTransform(bone) != null) continue;
                problem = $"falta el hueso {bone}";
                return null;
            }
            var rig = new ClimberLimbRig(animator);
            if (rig.Valid) return rig;
            problem = "el RigBuilder no pudo construir el grafo";
            rig.Dispose();
            return null;
        }

        /// <summary>Dónde pone el clip la mano o el pie en este frame, antes del IK (en mundo).</summary>
        public Vector3 AnimatedPosition(int limb) => ghosts[limb].position;

        /// <summary>
        /// Objetivo del IK para el próximo frame, en mundo: se guarda relativo al fantasma, así que en el próximo frame
        /// se aplica al clip nuevo con la misma corrección.
        /// </summary>
        public void SetTarget(int limb, Vector3 position) => targets[limb].position = position;

        /// <summary>Sin corrección: el objetivo cae sobre lo que pide el clip.</summary>
        public void ClearTarget(int limb) => targets[limb].localPosition = Vector3.zero;

        /// <summary>Peso del IK de una extremidad (0 = el clip tal cual).</summary>
        public float GetWeight(int limb) => weights[limb];

        public void SetWeight(int limb, float weight)
        {
            weights[limb] = Mathf.Clamp01(weight);
            iks[limb].weight = weights[limb];
        }

        /// <summary>Apaga el IK sin desarmar el rig.</summary>
        public void Relax()
        {
            for (int limb = 0; limb < Count; limb++)
            {
                SetWeight(limb, 0f);
                ClearTarget(limb);
            }
        }

        /// <summary>Desarma el rig y borra lo que creó.</summary>
        public void Dispose()
        {
            if (Builder != null)
            {
                Builder.Clear();
                Builder.layers.Clear();
                Object.Destroy(Builder);
            }
            if (container != null) Object.Destroy(container);
        }
    }
}
