using Unity.Netcode;
using UnityEngine;

namespace ANDES.Colossus
{
    /// <summary>
    /// Coloso greybox (S3 · B1, issue #67; ADR-017): coloca sus huesos cada frame a partir de la hora del servidor. El
    /// anfitrión publica solo <see cref="ColossusState"/> (fase, inicio y semilla; ADR-002) y cada máquina calcula la pose
    /// con <see cref="ColossusPose"/>; no se replican huesos ni hay NetworkTransform ni Animator. Cada hueso lleva un
    /// <c>Climbable</c> (módulo Climb), así que el escalador guarda su agarre en el espacio local del hueso y lo sigue,
    /// igual que con la superficie móvil del S2 (ADR-006).
    /// <para>Se mueve antes que nadie en el frame (orden -1000, como <see cref="MovingBody"/>) y sincroniza la física en el
    /// acto, para que el motor del escalador y ClimberSync vean ya la pose de este frame.</para>
    /// <para>Los hijos con <c>Climbable</c> deben estar activos al spawnear: NGO no registra los NetworkBehaviour de un
    /// hijo inactivo.</para>
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    [DisallowMultipleComponent]
    public class ColossusBody : NetworkBehaviour
    {
        [SerializeField, Tooltip("Ajustes de la pose y topes. Mismo asset en todas las máquinas.")]
        ColossusTuning tuning;

        [SerializeField, Tooltip("Un transform por hueso, en el orden de ColossusBone.")]
        Transform[] bones = new Transform[ColossusSkeleton.Count];

        [SerializeField, Tooltip("Llama a Physics.SyncTransforms tras mover, para que los rayos del agarre de este frame " +
                                 "vean la pose nueva.")]
        bool syncPhysics = true;

        readonly NetworkVariable<ColossusState> state = new(
            default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        Quaternion[] rest;
        Quaternion[] offsets;
        ColossusLevers levers;

        /// <summary>Estado publicado por el anfitrión (por defecto, reposo).</summary>
        public ColossusState State => IsSpawned ? state.Value : default;

        /// <summary>Hora del servidor con la que se colocó este frame (0 sin conexión).</summary>
        public double SampleTime { get; private set; }

        /// <summary>Palancas medidas en el prefab al arrancar (de la articulación al punto más lejano que mueve).</summary>
        public ColossusLevers Levers => levers;

        public ColossusTuning Tuning => tuning;

        /// <summary>Transform del hueso.</summary>
        public Transform Bone(ColossusBone bone) => bones[(int)bone];

        void Awake()
        {
            rest = new Quaternion[ColossusSkeleton.Count];
            offsets = new Quaternion[ColossusSkeleton.Count];
            for (int i = 0; i < ColossusSkeleton.Count; i++)
                rest[i] = bones[i] != null ? bones[i].localRotation : Quaternion.identity;
            levers = MeasureLevers();
        }

        public override void OnNetworkSpawn()
        {
            if (!IsServer) return;
            state.Value = new ColossusState
            {
                Phase = tuning != null && tuning.testPose ? ColossusPhase.TestPose : ColossusPhase.Rest,
                StartTime = ServerClock.Now(),
                Seed = (uint)Random.Range(int.MinValue, int.MaxValue),
            };
        }

        void Update()
        {
            SampleTime = ServerClock.Now();
            GetOffsetsAt(SampleTime, offsets);
            for (int i = 0; i < ColossusSkeleton.Count; i++)
                if (bones[i] != null) bones[i].localRotation = rest[i] * offsets[i];
            if (syncPhysics) Physics.SyncTransforms();
        }

        /// <summary>
        /// Giro de cada hueso respecto de su reposo en cualquier hora del servidor: lo que ve cualquier máquina en esa
        /// hora. Sin conexión, el reposo.
        /// </summary>
        public void GetOffsetsAt(double time, Quaternion[] result)
        {
            ColossusState s = State;
            ColossusPoseParams p = s.Phase == ColossusPhase.TestPose && tuning != null
                ? ColossusPose.Limit(tuning.TestPoseParams, levers, tuning.Limits)
                : default;
            ColossusPose.Evaluate(p, time - s.StartTime, result);
        }

        // Palanca de cada articulación: distancia del hueso al punto más lejano de los colliders que mueve (los suyos y
        // los de sus hijos), en la pose del prefab. Las cajas de los límites del collider dan una cota por arriba.
        ColossusLevers MeasureLevers()
        {
            var result = new ColossusLevers();
            for (int leg = 0; leg < ColossusSkeleton.LegCount; leg++)
            {
                result.Hip = Mathf.Max(result.Hip, Reach(Bone(ColossusSkeleton.Upper((ColossusLeg)leg))));
                result.Knee = Mathf.Max(result.Knee, Reach(Bone(ColossusSkeleton.Lower((ColossusLeg)leg))));
            }
            result.Neck = Reach(Bone(ColossusBone.Neck));
            result.Head = Reach(Bone(ColossusBone.Head));
            return result;
        }

        static float Reach(Transform joint)
        {
            if (joint == null) return 0f;
            float reach = 0f;
            foreach (Collider c in joint.GetComponentsInChildren<Collider>(true))
            {
                Bounds b = c.bounds;
                for (int corner = 0; corner < 8; corner++)
                {
                    var p = new Vector3(
                        (corner & 1) == 0 ? b.min.x : b.max.x,
                        (corner & 2) == 0 ? b.min.y : b.max.y,
                        (corner & 4) == 0 ? b.min.z : b.max.z);
                    reach = Mathf.Max(reach, Vector3.Distance(joint.position, p));
                }
            }
            return reach;
        }

#if UNITY_EDITOR
        void OnValidate()
        {
            if (bones == null || bones.Length != ColossusSkeleton.Count)
                System.Array.Resize(ref bones, ColossusSkeleton.Count);
            var missing = new System.Collections.Generic.List<string>();
            for (int i = 0; i < bones.Length; i++)
                if (bones[i] == null) missing.Add(((ColossusBone)i).ToString());
            if (missing.Count > 0)
                Debug.LogWarning($"[{nameof(ColossusBody)}] {name}: faltan huesos ({string.Join(", ", missing)}).", this);
        }
#endif
    }
}
