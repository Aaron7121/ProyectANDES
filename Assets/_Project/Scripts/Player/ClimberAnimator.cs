using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Mueve el Animator del cuerpo visible con el estado y la velocidad del escalador (AR1.2, TDD 7.1): andar, saltar,
    /// caer, aterrizar (normal o duro), colgar, trepar y el final de la subida a una cornisa. La velocidad sale de
    /// cuánto se movió la raíz en el espacio de su base (<see cref="ClimbSpace"/>), así que funciona igual en el dueño y
    /// en las copias, que <see cref="ClimberSync"/> coloca desde lo replicado, y sobre el coloso en movimiento.
    /// Los golpes llegan por <see cref="ClimberLife.HitReceived"/>. Cada reacción puede bloquear acciones en el dueño.
    /// <para>Coronar se reconoce sin señal propia: al pasar de Escalar a de pie, la raíz sube de golpe al borde. Los
    /// saltos de pose (más del doble de lo que el dueño puede, el criterio de <see cref="ClimberVisual"/>) no cuentan
    /// como velocidad. Escalando, el modelo se acerca a la pared lo que los clips piden (los clips de Mixamo se agarran
    /// más cerca que el motor).</para>
    /// <para>Corre en LateUpdate, después de <see cref="ClimberSync"/> (que coloca a los compañeros) y antes de
    /// <see cref="ClimberVisual"/>: si acercara el modelo a la pared después del IK, movería las manos ya clavadas. El
    /// Animator usa los valores en el frame siguiente.</para>
    /// </summary>
    [DefaultExecutionOrder(95)]
    [RequireComponent(typeof(ClimberSync), typeof(ClimberMotor))]
    public partial class ClimberAnimator : MonoBehaviour
    {
        static readonly int SpeedId = Animator.StringToHash("Speed");
        static readonly int VerticalSpeedId = Animator.StringToHash("VerticalSpeed");
        static readonly int GroundedId = Animator.StringToHash("Grounded");
        static readonly int PlayRateId = Animator.StringToHash("PlayRate");
        static readonly int ClimbingId = Animator.StringToHash("Climbing");
        static readonly int FallingId = Animator.StringToHash("Falling");
        static readonly int HardLandingId = Animator.StringToHash("HardLanding");
        static readonly int MantlingId = Animator.StringToHash("Mantling");
        static readonly int OnRopeId = Animator.StringToHash("OnRope");
        static readonly int StoppingId = Animator.StringToHash("Stopping");
        static readonly int MirrorStepId = Animator.StringToHash("MirrorStep");

        [SerializeField, Tooltip("Animator del modelo (Visual/CuyClimber). Sin asignar, el primero de los hijos.")]
        Animator animator;

        [SerializeField, Tooltip("Asset AnimationTuning (Assets/_Project/Tuning). Sin asignar, los valores por defecto.")]
        AnimationTuning tuning;

        ClimberSync sync;
        ClimberMotor motor;
        ClimberLife life;
        AnimationTuning defaults;
        bool hasSettings;
        ClimberAnimationSettings settings;
        bool hasLimits;
        SpeedLimits limits;

        // El modelo se mueve hacia la pared sobre su posición original, en el espacio de su padre (Visual).
        Transform model;
        Vector3 modelBase;

        ClimberAnimationSignals signals = ClimberAnimationSignals.Idle;

        // Frame anterior, en el espacio de su base.
        bool hasPrevious;
        bool previousOnWorld;
        Transform previousFrame;
        Vector3 previousRoot;
        ClimberState previousState;
        byte previousTeleport;

        /// <summary>Se ve una reacción a un golpe (tropiezo, caída o levantarse).</summary>
        public bool Reacting => reactionLayer >= 0;

        /// <summary>Lo último que se le pasó al Animator.</summary>
        public ClimberAnimationSignals Signals => signals;

        /// <summary>
        /// Dónde se ve que el modelo lleva la cuerda de un ancla, con la pose de este frame: colgado, entre las manos (si el
        /// Animator ya tiene el estado de la cuerda, <c>OnRope</c>); si no, en la cadera, el arnés. False si el modelo no
        /// es humanoide: la cuerda va entonces al pecho.
        /// </summary>
        public bool TryGetRopeHold(out Vector3 point)
        {
            point = default;
            if (animator == null || !animator.isActiveAndEnabled || !animator.isHuman) return false;
            if (signals.OnRope && animator.runtimeAnimatorController != null && HasParameter(OnRopeId))
            {
                Transform left = animator.GetBoneTransform(HumanBodyBones.LeftHand);
                Transform right = animator.GetBoneTransform(HumanBodyBones.RightHand);
                if (left != null && right != null)
                {
                    point = (left.position + right.position) * 0.5f;
                    return true;
                }
            }
            Transform hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            if (hips == null) return false;
            point = hips.position;
            return true;
        }

        void Awake()
        {
            sync = GetComponent<ClimberSync>();
            motor = GetComponent<ClimberMotor>();
            life = GetComponent<ClimberLife>();
            if (animator == null) animator = GetComponentInChildren<Animator>();
            if (animator != null)
            {
                model = animator.transform;
                modelBase = model.localPosition;
            }
        }

        void OnEnable()
        {
            if (life != null) life.HitReceived += OnHit;
            sync.KnockedDown += OnKnockdown;
        }

        void OnDisable()
        {
            if (life != null) life.HitReceived -= OnHit;
            sync.KnockedDown -= OnKnockdown;
            StopReaction();
            hasPrevious = false;
            signals = ClimberAnimationSignals.Idle;
            Apply();
        }

        void OnDestroy()
        {
            if (defaults != null) Destroy(defaults);
        }

        void LateUpdate()
        {
            if (!sync.IsSpawned)
            {
                StopReaction();
                return;
            }
            EnsureSettings();

            float dt = Time.deltaTime;
            Transform frame = sync.BaseFrame;
            bool onWorld = frame == null;
            ClimbSpace.ToLocal(frame, transform.position, transform.rotation, out Vector3 root, out _);
            ClimberState state = sync.State;
            byte teleport = sync.TeleportCount;
            bool wasGrounded = signals.Grounded;

            if (hasPrevious && teleport == previousTeleport && (previousOnWorld || previousFrame != null))
            {
                // Dónde queda ahora la raíz del frame anterior, pegada a su base (aunque la base haya cambiado).
                ClimbSpace.ToWorld(previousOnWorld ? null : previousFrame, previousRoot, Quaternion.identity,
                                   out Vector3 previousNow, out _);
                Vector3 delta = transform.position - previousNow;
                bool poseJump = hasLimits && delta.magnitude > 2f * limits.For(previousState, state) * dt;
                signals = ClimberAnimationRules.Step(signals, state, delta, dt, settings, measured: !poseJump,
                                                     ropeClimb: sync.RopeClimb);
            }
            else
            {
                // Primer frame, teletransporte o base perdida: no hay de dónde medir.
                if (hasPrevious && teleport != previousTeleport) signals = ClimberAnimationSignals.Idle;
                signals = ClimberAnimationRules.Step(signals, state, Vector3.zero, dt, settings, measured: false,
                                                     ropeClimb: sync.RopeClimb);
            }
            if (wasGrounded && !signals.Grounded) ChooseJumpLeg();
            Apply();
            UpdateReaction(dt);

            hasPrevious = true;
            previousOnWorld = onWorld;
            previousFrame = frame;
            previousRoot = root;
            previousState = state;
            previousTeleport = teleport;
        }

        void EnsureSettings()
        {
            if (!hasSettings)
            {
                AnimationTuning animation = tuning;
                if (animation == null)
                {
                    defaults = ScriptableObject.CreateInstance<AnimationTuning>();
                    animation = defaults;
                }
                settings = ClimberAnimationSettings.From(animation, motor.Tuning, motor.ClimbTuning,
                                                         life != null ? life.Tuning : null);
                hasSettings = true;
            }
            if (!hasLimits && motor.Tuning != null && motor.ClimbTuning != null)
            {
                limits = SpeedLimits.From(motor.Tuning, motor.ClimbTuning);
                hasLimits = true;
            }
        }

        void Apply()
        {
            if (model != null) model.localPosition = modelBase + Vector3.forward * signals.ModelForward;
            if (animator == null || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null) return;
            animator.SetFloat(SpeedId, signals.Speed);
            animator.SetFloat(VerticalSpeedId, signals.VerticalSpeed);
            animator.SetBool(GroundedId, signals.Grounded);
            animator.SetFloat(PlayRateId, signals.PlayRate);
            animator.SetBool(ClimbingId, signals.Climbing);
            animator.SetBool(FallingId, signals.Falling);
            animator.SetBool(HardLandingId, signals.HardLanding);
            animator.SetBool(MantlingId, signals.Mantling);
            if (HasParameter(OnRopeId)) animator.SetBool(OnRopeId, signals.OnRope);
            if (HasParameter(StoppingId)) animator.SetBool(StoppingId, signals.Stopping);
        }

        // El salto se anima con la pierna izquierda delante. Si al despegar va delante la derecha, se ve en espejo.
        void ChooseJumpLeg()
        {
            if (animator == null || !animator.isActiveAndEnabled || !animator.isHuman || !HasParameter(MirrorStepId)) return;
            Transform left = animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            Transform right = animator.GetBoneTransform(HumanBodyBones.RightFoot);
            if (left == null || right == null) return;
            animator.SetBool(MirrorStepId, Vector3.Dot(right.position - left.position, model.forward) > 0f);
        }

        // Un controlador sin alguno de estos parámetros (el del cuy no tiene la frenada) no debe llenar la consola de avisos.
        RuntimeAnimatorController checkedController;
        readonly System.Collections.Generic.HashSet<int> parameters = new();

        bool HasParameter(int id)
        {
            if (animator.runtimeAnimatorController != checkedController)
            {
                checkedController = animator.runtimeAnimatorController;
                parameters.Clear();
                foreach (AnimatorControllerParameter p in animator.parameters) parameters.Add(p.nameHash);
            }
            return parameters.Contains(id);
        }
    }
}
