using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Poncho del escalador como capa (ADR-018): simula las cadenas de huesos <c>Capa_00_1</c> … <c>Capa_11_4</c>, hijas
    /// de Chest, en espacio de mundo con Verlet, al estilo de SpringBone de VRM (rigidez, gravedad, arrastre y radio por
    /// hueso). Cada cadena se une a sus vecinas, así que se mueve como una tela y no como tiras. El viento del movimiento
    /// sale de la propia simulación: el arrastre frena la tela respecto al aire, así que al caer, al balancearse o cuando
    /// el coloso acelera se queda atrás. El del entorno es una dirección con ráfagas calculadas de la hora del servidor y
    /// una semilla (<see cref="ClimberCapeMath.WindSpeed"/>): los 4 jugadores ven la misma ráfaga sin enviar nada.
    /// <para>Choca con cápsulas en torso, brazos, antebrazos y muslos, una esfera en la cabeza y una caja en la mochila
    /// (<see cref="ClimberCapeTuning"/>), y con las cajas, esferas y cápsulas de la superficie agarrada o pisada (el
    /// hueso del coloso, ADR-017).</para>
    /// <para>Solo cosmético y local: no se replica nada y no toca el gameplay (ADR-002, como la cuerda). Cada máquina
    /// simula la capa de cada escalador a partir de la pose que ve, en el dueño y en las copias. Corre al final del
    /// frame, después de <see cref="ClimberVisual"/> (100), <see cref="ClimberAnimator"/> (110) y del Animator y su IK
    /// (ADR-009), y limita cuánto se aparta cada hueso por frame de seguir rígido al pecho. Al teletransportarse
    /// (<see cref="ClimberSync.TeleportCount"/>) vuelve a la forma de reposo sin latigazo.</para>
    /// <para>La forma de reposo se toma en Awake, cuando el modelo aún tiene la pose del FBX: el Animator no ha
    /// evaluado y Humanoid nunca mueve estos huesos.</para>
    /// </summary>
    [DefaultExecutionOrder(120)]
    [RequireComponent(typeof(ClimberSync))]
    public class ClimberCape : MonoBehaviour
    {
        enum ShapeKind : byte { Sphere, Capsule, Box }

        // Un colisionador en mundo, recalculado cada frame.
        struct Shape
        {
            public ShapeKind Kind;
            public Vector3 A, B;          // esfera: A; cápsula: A-B; caja: centro en A
            public float Radius;
            public Quaternion Rotation;   // caja
            public Vector3 HalfExtents;   // caja
        }

        // Colisionador del cuerpo pegado a huesos del modelo, con su forma en el espacio local del hueso.
        struct BodyShape
        {
            public ShapeKind Kind;
            public Transform Bone, To;    // cápsula: de Bone a To
            public Vector3 LocalCenter;   // esfera y caja
            public Quaternion LocalRotation;
            public float Radius;
            public Vector3 HalfExtents;
        }

        [SerializeField, Tooltip("Animator Humanoid del modelo (Visual/CuyClimber). Sin asignar, el primero de los hijos.")]
        Animator animator;

        [SerializeField, Tooltip("Asset ClimberCapeTuning (Assets/_Project/Tuning). Sin asignar, los valores por defecto.")]
        ClimberCapeTuning tuning;

        ClimberSync sync;
        ClimberCapeTuning defaults;
        bool ready;

        Transform model, chest;
        int chains, levels;

        // Por hueso, índice cadena * levels + nivel (nivel 0 = Capa_XX_1, el que cuelga de Chest).
        Transform[] bones;
        Quaternion[] restLocalRotation;
        Vector3[] tailAxis;       // dirección de la punta en el espacio local del hueso, en reposo
        float[] boneLength;       // largo en mundo, en reposo

        // Por partícula: la punta de cada hueso, mismo índice. La cabeza del nivel 0 es la raíz de la cadena.
        Vector3[] restInChest;    // punta en reposo, en el espacio local del pecho
        Vector3[] current, previous, carried;
        Vector3[] roots;          // por cadena
        float[] ringRest;         // distancia en reposo entre la punta (k, j) y la (k + 1, j)

        readonly List<BodyShape> body = new();
        Shape[] shapes = System.Array.Empty<Shape>();
        int shapeCount;

        // Superficie agarrada o pisada y sus colliders.
        Transform baseFrame;
        readonly List<Collider> baseColliders = new();
        readonly List<Collider> scratch = new();

        // Frame anterior.
        bool hasState;
        byte lastTeleport;
        Matrix4x4 lastChestWorldToLocal;
        Vector3 lastChestPosition;
        float lastDt;

        ClimberCapeTuning Tuning => tuning != null ? tuning : defaults;

        /// <summary>Cadenas encontradas en el modelo (12 en el cuy).</summary>
        public int ChainCount => chains;

        /// <summary>Huesos simulados por cadena (4 en el cuy).</summary>
        public int BonesPerChain => levels;

        void Awake()
        {
            sync = GetComponent<ClimberSync>();
            if (tuning == null) defaults = ScriptableObject.CreateInstance<ClimberCapeTuning>();
            if (animator == null) animator = GetComponentInChildren<Animator>(true);
            ready = animator != null && Build();
        }

        void OnDisable()
        {
            hasState = false;
            if (!ready) return;
            for (int b = 0; b < bones.Length; b++) bones[b].localRotation = restLocalRotation[b];
        }

        void OnDestroy()
        {
            if (defaults != null) Destroy(defaults);
        }

        void LateUpdate()
        {
            if (!ready || !chest.gameObject.activeInHierarchy) return;
            ClimberCapeTuning t = Tuning;
            float dt = Mathf.Min(Time.deltaTime, t.maxDeltaTime);
            byte teleport = sync.TeleportCount;

            for (int k = 0; k < chains; k++) roots[k] = bones[k * levels].position;

            bool reset = !hasState || teleport != lastTeleport ||
                         (chest.position - lastChestPosition).sqrMagnitude > t.resetDistance * t.resetDistance;
            if (reset) ResetToRest();
            else if (dt > 0f) Simulate(t, dt);
            Apply();

            hasState = true;
            lastTeleport = teleport;
            lastChestWorldToLocal = chest.worldToLocalMatrix;
            lastChestPosition = chest.position;
            if (dt > 0f) lastDt = dt;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Simulación

        void Simulate(ClimberCapeTuning t, float dt)
        {
            UpdateShapes(t);
            CapeWind wind = CapeWind.From(t);
            double now = ServerTime();
            float dtRatio = lastDt > 0f ? Mathf.Clamp(dt / lastDt, 0f, 2f) : 1f;
            Matrix4x4 carry = chest.localToWorldMatrix * lastChestWorldToLocal;
            Quaternion chestRotation = chest.rotation;

            // Verlet por cadena, de la raíz al borde: la rigidez tira hacia la forma de reposo respecto al hueso de
            // arriba ya movido este frame (SpringBone).
            for (int k = 0; k < chains; k++)
            {
                Quaternion parentRotation = chestRotation;
                Vector3 head = roots[k];
                for (int j = 0; j < levels; j++)
                {
                    int i = k * levels + j;
                    CapeJointTuning joint = Joint(t, j);
                    Vector3 point = current[i];
                    carried[i] = carry.MultiplyPoint3x4(point);

                    Quaternion restRotation = parentRotation * restLocalRotation[i];
                    Vector3 restDirection = restRotation * tailAxis[i];
                    Vector3 target = head + restDirection * boneLength[i];
                    Vector3 acceleration = Vector3.down * joint.gravity + (target - point) * joint.stiffness;
                    Vector3 air = wind.Direction * ClimberCapeMath.WindSpeed(now, Vector3.Dot(point, wind.Direction),
                                                                             wind);
                    Vector3 next = ClimberCapeMath.VerletStep(point, previous[i], dtRatio, air, joint.drag,
                                                              acceleration, dt);
                    next = ClimberCapeMath.KeepLength(head, next, boneLength[i], target);

                    previous[i] = point;
                    current[i] = next;
                    parentRotation = Rotation(restDirection, next - head) * restRotation;
                    head = next;
                }
            }

            // Tela: uniones con la cadena vecina, choques y largo de los huesos.
            for (int pass = 0; pass < t.iterations; pass++)
            {
                for (int j = 0; j < levels; j++)
                    for (int k = 0; k < chains; k++)
                    {
                        int a = k * levels + j, b = (k + 1) % chains * levels + j;
                        ClimberCapeMath.SolveDistance(ref current[a], ref current[b], ringRest[a], t.ringStretch,
                                                      t.ringCompression);
                    }
                CollideAndKeepLength(t);
            }

            // Tope por frame respecto a seguir rígido al pecho, y una última pasada de choques y largo.
            float maxStep = t.maxRelativeSpeed * dt;
            for (int i = 0; i < current.Length; i++)
                current[i] = ClimberCapeMath.LimitStep(current[i], carried[i], maxStep);
            CollideAndKeepLength(t);
        }

        void CollideAndKeepLength(ClimberCapeTuning t)
        {
            for (int k = 0; k < chains; k++)
            {
                Vector3 head = roots[k];
                for (int j = 0; j < levels; j++)
                {
                    int i = k * levels + j;
                    Vector3 point = current[i];
                    float radius = Joint(t, j).radius;
                    for (int s = 0; s < shapeCount; s++) Collide(ref point, radius, shapes[s]);
                    point = ClimberCapeMath.KeepLength(head, point, boneLength[i], current[i]);
                    current[i] = point;
                    head = point;
                }
            }
        }

        static void Collide(ref Vector3 point, float radius, in Shape shape)
        {
            switch (shape.Kind)
            {
                case ShapeKind.Sphere:
                    ClimberCapeMath.CollideSphere(ref point, radius, shape.A, shape.Radius);
                    break;
                case ShapeKind.Capsule:
                    ClimberCapeMath.CollideCapsule(ref point, radius, shape.A, shape.B, shape.Radius);
                    break;
                default:
                    ClimberCapeMath.CollideBox(ref point, radius, shape.A, shape.Rotation, shape.HalfExtents);
                    break;
            }
        }

        // La capa en reposo respecto al pecho, sin velocidad (primer frame, teletransporte, salto grande).
        void ResetToRest()
        {
            for (int i = 0; i < current.Length; i++)
            {
                Vector3 rest = chest.TransformPoint(restInChest[i]);
                current[i] = previous[i] = carried[i] = rest;
            }
            lastDt = 0f;
        }

        // Gira cada hueso para que apunte a su partícula, de la raíz al borde.
        void Apply()
        {
            Quaternion chestRotation = chest.rotation;
            for (int k = 0; k < chains; k++)
            {
                Quaternion parentRotation = chestRotation;
                Vector3 head = roots[k];
                for (int j = 0; j < levels; j++)
                {
                    int i = k * levels + j;
                    Quaternion restRotation = parentRotation * restLocalRotation[i];
                    Quaternion rotation = Rotation(restRotation * tailAxis[i], current[i] - head) * restRotation;
                    bones[i].rotation = rotation;
                    parentRotation = rotation;
                    head = current[i];
                }
            }
        }

        static Quaternion Rotation(Vector3 from, Vector3 to) =>
            to.sqrMagnitude > 1e-12f ? Quaternion.FromToRotation(from, to) : Quaternion.identity;

        static CapeJointTuning Joint(ClimberCapeTuning t, int level)
        {
            CapeJointTuning[] joints = t.joints;
            if (joints == null || joints.Length == 0) return new CapeJointTuning(30f, 9.81f, 2f, 0.04f);
            return joints[Mathf.Min(level, joints.Length - 1)];
        }

        // Hora del servidor (la del coloso y la superficie móvil, ADR-002); sin red, la local.
        static double ServerTime()
        {
            NetworkManager nm = NetworkManager.Singleton;
            if (nm != null && nm.IsListening && (nm.IsServer || nm.IsConnectedClient)) return nm.ServerTime.Time;
            return Time.timeAsDouble;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Colisionadores

        void UpdateShapes(ClimberCapeTuning t)
        {
            Transform frame = t.collideWithBase ? sync.BaseFrame : null;
            if (frame != baseFrame) CollectBaseColliders(frame, t.maxBaseColliders);

            int needed = body.Count + baseColliders.Count;
            if (shapes.Length < needed) shapes = new Shape[needed];
            shapeCount = 0;

            foreach (BodyShape s in body)
            {
                Shape shape = new() { Kind = s.Kind, Radius = s.Radius };
                switch (s.Kind)
                {
                    case ShapeKind.Capsule:
                        shape.A = s.Bone.position;
                        shape.B = s.To.position;
                        break;
                    case ShapeKind.Sphere:
                        shape.A = s.Bone.TransformPoint(s.LocalCenter);
                        break;
                    default:
                        shape.A = s.Bone.TransformPoint(s.LocalCenter);
                        shape.Rotation = s.Bone.rotation * s.LocalRotation;
                        shape.HalfExtents = s.HalfExtents;
                        break;
                }
                shapes[shapeCount++] = shape;
            }

            foreach (Collider c in baseColliders)
                if (c != null && c.enabled && c.gameObject.activeInHierarchy && ToShape(c, out Shape shape))
                    shapes[shapeCount++] = shape;
        }

        // Colliders de la superficie agarrada o pisada: los suyos, no los de otro Climbable hijo (otro hueso).
        void CollectBaseColliders(Transform frame, int max)
        {
            baseFrame = frame;
            baseColliders.Clear();
            if (frame == null || max <= 0) return;
            frame.GetComponentsInChildren(false, scratch);
            foreach (Collider c in scratch)
            {
                if (baseColliders.Count >= max) break;
                if (c.isTrigger || !(c is BoxCollider || c is SphereCollider || c is CapsuleCollider)) continue;
                IClimbSurface owner = c.GetComponentInParent<IClimbSurface>();
                if (owner != null && owner.Frame != frame) continue;
                baseColliders.Add(c);
            }
            scratch.Clear();
        }

        static bool ToShape(Collider c, out Shape shape)
        {
            shape = default;
            Transform t = c.transform;
            Vector3 scale = t.lossyScale;
            Vector3 abs = new(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
            switch (c)
            {
                case BoxCollider box:
                    shape.Kind = ShapeKind.Box;
                    shape.A = t.TransformPoint(box.center);
                    shape.Rotation = t.rotation;
                    shape.HalfExtents = Vector3.Scale(box.size * 0.5f, abs);
                    return true;
                case SphereCollider sphere:
                    shape.Kind = ShapeKind.Sphere;
                    shape.A = t.TransformPoint(sphere.center);
                    shape.Radius = sphere.radius * Mathf.Max(abs.x, Mathf.Max(abs.y, abs.z));
                    return true;
                case CapsuleCollider capsule:
                {
                    int axis = capsule.direction;
                    Vector3 direction = axis == 0 ? Vector3.right : axis == 1 ? Vector3.up : Vector3.forward;
                    float across = axis == 0 ? Mathf.Max(abs.y, abs.z)
                                 : axis == 1 ? Mathf.Max(abs.x, abs.z) : Mathf.Max(abs.x, abs.y);
                    float along = axis == 0 ? abs.x : axis == 1 ? abs.y : abs.z;
                    float radius = capsule.radius * across;
                    float half = Mathf.Max(0f, capsule.height * 0.5f * along - radius) / Mathf.Max(along, 1e-6f);
                    shape.Kind = ShapeKind.Capsule;
                    shape.A = t.TransformPoint(capsule.center - direction * half);
                    shape.B = t.TransformPoint(capsule.center + direction * half);
                    shape.Radius = radius;
                    return true;
                }
                default:
                    return false;
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // Montaje: busca las cadenas y toma la forma de reposo.

        bool Build()
        {
            ClimberCapeTuning t = Tuning;
            model = animator.transform;
            string prefix = string.IsNullOrEmpty(t.bonePrefix) ? "Capa_" : t.bonePrefix;
            Transform first = FindDeep(model, $"{prefix}00_1");
            if (first == null || first.parent == null)
            {
                Debug.LogWarning($"[{nameof(ClimberCape)}] {name}: no hay huesos {prefix}00_1 en el modelo; el poncho " +
                                 "queda rígido.", this);
                return false;
            }
            chest = first.parent;

            // Cadenas seguidas desde la 00, cada una con sus huesos _1, _2, … colgando uno del otro.
            var found = new List<List<Transform>>();
            for (int k = 0; k < 100; k++)
            {
                Transform bone = chest.Find($"{prefix}{k:00}_1");
                if (bone == null) break;
                var chain = new List<Transform>();
                for (int j = 1; bone != null; j++)
                {
                    chain.Add(bone);
                    bone = bone.Find($"{prefix}{k:00}_{j + 1}");
                }
                found.Add(chain);
            }
            chains = found.Count;
            levels = int.MaxValue;
            foreach (List<Transform> chain in found) levels = Mathf.Min(levels, chain.Count);
            if (chains < 2 || levels < 1)
            {
                Debug.LogWarning($"[{nameof(ClimberCape)}] {name}: hacen falta al menos 2 cadenas {prefix}XX_N.", this);
                return false;
            }

            int count = chains * levels;
            bones = new Transform[count];
            restLocalRotation = new Quaternion[count];
            tailAxis = new Vector3[count];
            boneLength = new float[count];
            restInChest = new Vector3[count];
            current = new Vector3[count];
            previous = new Vector3[count];
            carried = new Vector3[count];
            roots = new Vector3[chains];
            ringRest = new float[count];

            var tails = new Vector3[count];
            for (int k = 0; k < chains; k++)
            {
                List<Transform> chain = found[k];
                for (int j = 0; j < levels; j++)
                {
                    int i = k * levels + j;
                    Transform bone = chain[j];
                    bones[i] = bone;
                    restLocalRotation[i] = bone.localRotation;

                    // La punta es el hueso siguiente; la del último (sin hijo en el FBX) sigue la dirección y el largo
                    // del anterior.
                    Vector3 tail;
                    if (j + 1 < chain.Count) tail = chain[j + 1].position;
                    else
                    {
                        Vector3 up = bone.parent.position;
                        Vector3 step = bone.position - up;
                        tail = bone.position + step;
                    }
                    Vector3 delta = tail - bone.position;
                    boneLength[i] = delta.magnitude;
                    tailAxis[i] = Quaternion.Inverse(bone.rotation) * (boneLength[i] > 1e-6f ? delta / boneLength[i]
                                                                                             : Vector3.down);
                    tails[i] = tail;
                    restInChest[i] = chest.InverseTransformPoint(tail);
                }
            }
            for (int j = 0; j < levels; j++)
                for (int k = 0; k < chains; k++)
                {
                    int a = k * levels + j, b = (k + 1) % chains * levels + j;
                    ringRest[a] = Vector3.Distance(tails[a], tails[b]);
                }

            BuildBody(t);
            return true;
        }

        void BuildBody(ClimberCapeTuning t)
        {
            body.Clear();
            Avatar avatar = animator.avatar;
            HumanBone[] mapping = avatar != null && avatar.isHuman ? avatar.humanDescription.human : null;
            Quaternion modelRotation = model.rotation;

            if (t.capsules != null)
                foreach (CapeCapsule c in t.capsules)
                {
                    Transform from = Bone(c.from), to = Bone(c.to);
                    if (from == null || to == null) continue;
                    body.Add(new BodyShape { Kind = ShapeKind.Capsule, Bone = from, To = to, Radius = c.radius });
                }
            if (t.spheres != null)
                foreach (CapeSphere s in t.spheres)
                {
                    Transform bone = Bone(s.bone);
                    if (bone == null) continue;
                    body.Add(new BodyShape
                    {
                        Kind = ShapeKind.Sphere, Bone = bone, Radius = s.radius,
                        LocalCenter = bone.InverseTransformPoint(bone.position + modelRotation * s.offset),
                    });
                }
            if (t.boxes != null)
                foreach (CapeBox b in t.boxes)
                {
                    Transform bone = Bone(b.bone);
                    if (bone == null) continue;
                    body.Add(new BodyShape
                    {
                        Kind = ShapeKind.Box, Bone = bone,
                        LocalCenter = bone.InverseTransformPoint(bone.position + modelRotation * b.center),
                        LocalRotation = Quaternion.Inverse(bone.rotation) * modelRotation,
                        HalfExtents = new Vector3(Mathf.Abs(b.size.x), Mathf.Abs(b.size.y), Mathf.Abs(b.size.z)) * 0.5f,
                    });
                }

            // El hueso Humanoid; si el Animator aún no está enlazado (esto corre en Awake), por el nombre del Avatar.
            Transform Bone(HumanBodyBones id)
            {
                if (mapping == null || id < 0 || id >= HumanBodyBones.LastBone) return Missing();
                Transform bone = animator.GetBoneTransform(id);
                if (bone == null)
                {
                    string humanName = HumanTrait.BoneName[(int)id];
                    foreach (HumanBone entry in mapping)
                        if (entry.humanName == humanName)
                        {
                            bone = FindDeep(model, entry.boneName);
                            break;
                        }
                }
                return bone != null ? bone : Missing();

                Transform Missing()
                {
                    Debug.LogWarning($"[{nameof(ClimberCape)}] {name}: el modelo no tiene el hueso {id}; ese choque del " +
                                     "poncho no se usa.", this);
                    return null;
                }
            }
        }

        static Transform FindDeep(Transform root, string boneName)
        {
            if (root.name == boneName) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindDeep(root.GetChild(i), boneName);
                if (found != null) return found;
            }
            return null;
        }

#if UNITY_EDITOR
        void OnDrawGizmosSelected()
        {
            if (!ready || !Application.isPlaying) return;
            Gizmos.color = new Color(1f, 0.6f, 0.1f, 0.8f);
            for (int s = 0; s < shapeCount; s++)
            {
                Shape shape = shapes[s];
                switch (shape.Kind)
                {
                    case ShapeKind.Sphere:
                        Gizmos.DrawWireSphere(shape.A, shape.Radius);
                        break;
                    case ShapeKind.Capsule:
                        Gizmos.DrawWireSphere(shape.A, shape.Radius);
                        Gizmos.DrawWireSphere(shape.B, shape.Radius);
                        Gizmos.DrawLine(shape.A, shape.B);
                        break;
                    default:
                        Gizmos.matrix = Matrix4x4.TRS(shape.A, shape.Rotation, Vector3.one);
                        Gizmos.DrawWireCube(Vector3.zero, shape.HalfExtents * 2f);
                        Gizmos.matrix = Matrix4x4.identity;
                        break;
                }
            }
            Gizmos.color = new Color(0.2f, 0.8f, 1f, 0.8f);
            ClimberCapeTuning t = Tuning;
            for (int i = 0; i < current.Length; i++) Gizmos.DrawWireSphere(current[i], Joint(t, i % levels).radius);
        }
#endif
    }
}
