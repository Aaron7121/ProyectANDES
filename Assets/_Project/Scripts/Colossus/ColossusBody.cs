using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Colossus
{
    /// <summary>
    /// Coloso greybox (S3 · B1 y B2, issues #67 y #68; ADR-017): coloca sus huesos cada frame a partir de la hora del
    /// servidor. El anfitrión publica solo <see cref="ColossusState"/> (fase, inicio y semilla; ADR-002) y cada máquina
    /// calcula la pose con <see cref="ColossusPose"/>; no se replican huesos ni hay NetworkTransform ni Animator. Cada
    /// hueso lleva un <c>Climbable</c> (módulo Climb), así que el escalador guarda su agarre en el espacio local del hueso
    /// y lo sigue, igual que con la superficie móvil del S2 (ADR-006).
    /// <para>En la caminata, la raíz (el NetworkObject) no se mueve: es el marco del circuito, colocado donde se puso el
    /// coloso en la escena. Lo que avanza y gira es la pelvis, de la que cuelga todo el esqueleto. Así NGO nunca
    /// sincroniza ni corrige la posición de la raíz.</para>
    /// <para>Se mueve antes que nadie en el frame (orden -1000, como <see cref="MovingBody"/>) y sincroniza la física en el
    /// acto, para que el motor del escalador y ClimberSync vean ya la pose de este frame.</para>
    /// <para>Los hijos con <c>Climbable</c> deben estar activos al spawnear: NGO no registra los NetworkBehaviour de un
    /// hijo inactivo.</para>
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    [DisallowMultipleComponent]
    public class ColossusBody : NetworkBehaviour, IMovingBase
    {
        [SerializeField, Tooltip("Ajustes de la pose, la caminata y los topes. Mismo asset en todas las máquinas; se lee " +
                                 "al arrancar, así que para probar otros valores hay que salir del Play y volver a entrar.")]
        ColossusTuning tuning;

        [SerializeField, Tooltip("Un transform por hueso, en el orden de ColossusBone.")]
        Transform[] bones = new Transform[ColossusSkeleton.Count];

        [SerializeField, Tooltip("Llama a Physics.SyncTransforms tras mover, para que los rayos del agarre de este frame " +
                                 "vean la pose nueva.")]
        bool syncPhysics = true;

        readonly NetworkVariable<ColossusState> state = new(
            default, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        Quaternion[] rest;
        Vector3[] restPositions;
        Quaternion[] offsets;
        ColossusLevers levers;
        ColossusCircuit circuit;
        ColossusWalkParams walk;
        ColossusPoseParams testPose;
        bool initialized;

        /// <summary>Estado publicado por el anfitrión (por defecto, reposo).</summary>
        public ColossusState State => IsSpawned ? state.Value : default;

        /// <summary>Hora del servidor con la que se colocó este frame (0 sin conexión).</summary>
        public double SampleTime { get; private set; }

        /// <summary>Palancas y alcances medidos en el prefab al arrancar.</summary>
        public ColossusLevers Levers
        {
            get
            {
                EnsureInitialized();
                return levers;
            }
        }

        /// <summary>Circuito de la caminata, en el espacio de la raíz.</summary>
        public ColossusCircuit Circuit
        {
            get
            {
                EnsureInitialized();
                return circuit;
            }
        }

        /// <summary>Parámetros de la caminata ya limitados por los topes (velocidad de crucero, arranque, apoyo).</summary>
        public ColossusWalkParams Walk
        {
            get
            {
                EnsureInitialized();
                return walk;
            }
        }

        public ColossusTuning Tuning => tuning;

        public Transform Root => transform;

        public bool IsMoving => State.Phase != ColossusPhase.Rest;

        /// <summary>
        /// El mismo tope para cualquier punto del coloso: <see cref="ColossusWalk.Limit"/> y <see cref="ColossusPose.Limit"/>
        /// ya ajustan la caminata y la pose de prueba para que el punto más lejano de cada hueso lo cumpla.
        /// </summary>
        public float PointSpeedCap(Vector3 worldPoint) => tuning != null ? tuning.maxLinearSpeed : 0f;

        /// <summary>Transform del hueso.</summary>
        public Transform Bone(ColossusBone bone) => bones[(int)bone];

        void Awake() => EnsureInitialized();

        /// <summary>
        /// Guarda la pose de reposo, mide palancas y alcances, construye el circuito y limita la caminata. Lo llama Awake;
        /// es público para las pruebas EditMode, donde Awake no corre. Solo hace algo la primera vez, con los huesos aún en
        /// la pose del prefab.
        /// </summary>
        public void EnsureInitialized()
        {
            if (initialized) return;
            initialized = true;

            rest = new Quaternion[ColossusSkeleton.Count];
            restPositions = new Vector3[ColossusSkeleton.Count];
            offsets = new Quaternion[ColossusSkeleton.Count];
            for (int i = 0; i < ColossusSkeleton.Count; i++)
            {
                rest[i] = bones[i] != null ? bones[i].localRotation : Quaternion.identity;
                restPositions[i] = bones[i] != null ? bones[i].localPosition : Vector3.zero;
            }
            levers = MeasureLevers();

            if (tuning == null) return;
            circuit = new ColossusCircuit(tuning.CircuitParams);
            walk = ColossusWalk.Limit(tuning.WalkParams, levers, circuit.MaxCurvature, circuit.MaxCurvatureRate,
                tuning.Limits);
            testPose = ColossusPose.Limit(tuning.TestPoseParams, levers, tuning.Limits);
        }

        public override void OnNetworkSpawn()
        {
            if (!IsServer) return;
            state.Value = new ColossusState
            {
                Phase = tuning != null ? tuning.startPhase : ColossusPhase.Rest,
                StartTime = ServerClock.Now(),
                Seed = (uint)Random.Range(int.MinValue, int.MaxValue),
            };
        }

        void Update()
        {
            SampleTime = ServerClock.Now();
            ApplyPose(State, SampleTime);
            if (syncPhysics) Physics.SyncTransforms();
        }

        /// <summary>
        /// Coloca los huesos como los vería cualquier máquina con ese estado a esa hora del servidor. Lo usa Update; es
        /// público para las pruebas EditMode.
        /// </summary>
        public void ApplyPose(in ColossusState s, double time)
        {
            EnsureInitialized();
            GetPoseAt(s, time, offsets, out Vector3 bodyPosition, out float bodyYaw);
            Quaternion yaw = Quaternion.Euler(0f, bodyYaw, 0f);
            for (int i = 0; i < ColossusSkeleton.Count; i++)
            {
                if (bones[i] == null) continue;
                if (ColossusSkeleton.Parent((ColossusBone)i) < 0)
                {
                    // La pelvis lleva el avance y el giro del circuito; el resto del esqueleto cuelga de ella.
                    bones[i].localPosition = bodyPosition + yaw * restPositions[i];
                    bones[i].localRotation = yaw * rest[i] * offsets[i];
                }
                else
                {
                    bones[i].localRotation = rest[i] * offsets[i];
                }
            }
        }

        /// <summary>
        /// Pose a una hora del servidor: giro de cada hueso respecto de su reposo, y posición y rumbo del centro del coloso
        /// en el espacio de la raíz. Sin estado de caminata, el centro se queda en el origen.
        /// </summary>
        public void GetPoseAt(in ColossusState s, double time, Quaternion[] result, out Vector3 bodyPosition,
            out float bodyYaw)
        {
            EnsureInitialized();
            bodyPosition = Vector3.zero;
            bodyYaw = 0f;
            double elapsed = time - s.StartTime;
            switch (s.Phase)
            {
                case ColossusPhase.Walk when circuit != null:
                    ColossusPose.EvaluateWalk(walk, circuit, elapsed, result, out bodyPosition, out bodyYaw);
                    break;
                case ColossusPhase.TestPose when tuning != null:
                    ColossusPose.Evaluate(testPose, elapsed, result);
                    break;
                default:
                    ColossusPose.Evaluate(default, elapsed, result);
                    break;
            }
        }

        // Palanca de cada articulación: distancia del hueso al punto más lejano de las cajas que mueve (las suyas y las de
        // sus hijos). Alcance de cada grupo: distancia horizontal del origen de la raíz a su punto más lejano. En la pose
        // del prefab.
        ColossusLevers MeasureLevers()
        {
            var owner = new Dictionary<Transform, int>();
            for (int i = 0; i < ColossusSkeleton.Count; i++)
                if (bones[i] != null) owner[bones[i]] = i;

            var result = new ColossusLevers();
            var corners = new Vector3[8];
            foreach (Collider c in GetComponentsInChildren<Collider>(true))
            {
                int bone = OwnerOf(c.transform, owner);
                if (bone < 0) continue;
                Corners(c, corners);
                foreach (Vector3 p in corners)
                {
                    for (int joint = bone; joint >= 0; joint = ColossusSkeleton.Parent((ColossusBone)joint))
                    {
                        if (bones[joint] == null) continue;
                        float d = Vector3.Distance(bones[joint].position, p);
                        switch ((ColossusBone)joint)
                        {
                            case ColossusBone.Neck: result.Neck = Mathf.Max(result.Neck, d); break;
                            case ColossusBone.Head: result.Head = Mathf.Max(result.Head, d); break;
                            default:
                                if (IsLeg(joint, out bool upper))
                                {
                                    if (upper) result.Hip = Mathf.Max(result.Hip, d);
                                    else result.Knee = Mathf.Max(result.Knee, d);
                                }
                                break;
                        }
                    }

                    Vector3 local = transform.InverseTransformPoint(p);
                    float horizontal = new Vector2(local.x, local.z).magnitude;
                    if (IsLeg(bone, out _)) result.LegReach = Mathf.Max(result.LegReach, horizontal);
                    else if (bone == (int)ColossusBone.Neck || bone == (int)ColossusBone.Head)
                        result.HeadReach = Mathf.Max(result.HeadReach, horizontal);
                    else result.TrunkReach = Mathf.Max(result.TrunkReach, horizontal);
                }
            }
            return result;
        }

        static int OwnerOf(Transform t, Dictionary<Transform, int> owner)
        {
            for (; t != null; t = t.parent)
                if (owner.TryGetValue(t, out int bone)) return bone;
            return -1;
        }

        static bool IsLeg(int bone, out bool upper)
        {
            upper = false;
            for (int leg = 0; leg < ColossusSkeleton.LegCount; leg++)
            {
                if (bone == (int)ColossusSkeleton.Upper((ColossusLeg)leg)) { upper = true; return true; }
                if (bone == (int)ColossusSkeleton.Lower((ColossusLeg)leg)) return true;
            }
            return false;
        }

        // Esquinas en mundo: las de la caja orientada si es un BoxCollider (no depende de la física, vale en EditMode) y,
        // si no, las de sus límites.
        static void Corners(Collider c, Vector3[] result)
        {
            if (c is BoxCollider box)
            {
                Vector3 half = box.size * 0.5f;
                for (int i = 0; i < 8; i++)
                {
                    var local = new Vector3((i & 1) == 0 ? -half.x : half.x, (i & 2) == 0 ? -half.y : half.y,
                        (i & 4) == 0 ? -half.z : half.z);
                    result[i] = box.transform.TransformPoint(box.center + local);
                }
                return;
            }
            Bounds b = c.bounds;
            for (int i = 0; i < 8; i++)
                result[i] = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y,
                    (i & 4) == 0 ? b.min.z : b.max.z);
        }

#if UNITY_EDITOR
        void OnValidate()
        {
            if (bones == null || bones.Length != ColossusSkeleton.Count)
                System.Array.Resize(ref bones, ColossusSkeleton.Count);
            var missing = new List<string>();
            for (int i = 0; i < bones.Length; i++)
                if (bones[i] == null) missing.Add(((ColossusBone)i).ToString());
            if (missing.Count > 0)
                Debug.LogWarning($"[{nameof(ColossusBody)}] {name}: faltan huesos ({string.Join(", ", missing)}).", this);
        }
#endif
    }
}
