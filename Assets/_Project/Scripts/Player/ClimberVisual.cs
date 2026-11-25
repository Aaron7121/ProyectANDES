using System.Collections.Generic;
using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Capa visual del escalador (ADR-009, capa 3). Solo cosmética y local: la raíz, la física y lo que se replica no
    /// cambian, y funciona igual en el dueño y en las copias, que leen lo que <see cref="ClimberSync"/> ya muestra.
    /// <list type="number">
    /// <item>Saltos de pose (S2-4, issue #56): cuando la pose replicada da un salto que ya venía del dueño (agarrarse,
    /// doblar una esquina, ponerse de pie al coronar), el hijo <see cref="visual"/> se queda donde estaba y lo alcanza
    /// en <see cref="ReplicationTuning.visualSmoothingSeconds"/>. Un salto es moverse en un frame, en el espacio de la
    /// base, más del doble de lo que el dueño puede en ese estado (<see cref="SpeedLimits"/>). Los teletransportes no
    /// se suavizan.</item>
    /// <item>Péndulo (AR1.3, issue #58): escalando, un péndulo amortiguado gira <see cref="visual"/> con pivote en las
    /// manos, alimentado por la aceleración del punto de agarre (solo la de la base: el coloso al arrancar, frenar o
    /// sacudirse). Ver <see cref="ClimberSwingMath"/>.</item>
    /// <item>Braced ↔ free hang: los pies se sueltan si no tienen pared delante, bajo un techo o si el agarre acelera
    /// más de un umbral; en free hang el cuerpo también cuelga por la gravedad. Si el controlador tiene un parámetro
    /// float <c>FreeHang</c>, recibe la mezcla (0 braced, 1 free hang) para el clip de colgar con los pies sueltos.</item>
    /// <item>IK de manos y pies con Animation Rigging (<see cref="ClimberLimbRig"/>): las manos, y los pies en braced,
    /// se llevan a la superficie agarrada a lo largo de su normal, así no se despegan del agarre ni la atraviesan.</item>
    /// </list>
    /// Orden: corre en LateUpdate después de <see cref="ClimberSync"/> (que coloca a los compañeros) y antes de
    /// <see cref="ClimberAnimator"/> (110) y <see cref="ClimberCape"/> (120). El Animator y su IK se evalúan antes de
    /// LateUpdate, así que los objetivos que se fijan aquí se aplican en el frame siguiente, relativos al clip de ese
    /// frame (<see cref="ClimberLimbRig"/>). Los números van en <see cref="ClimberVisualTuning"/>.
    /// </summary>
    [DefaultExecutionOrder(100)]
    [RequireComponent(typeof(ClimberSync), typeof(ClimberMotor))]
    public class ClimberVisual : MonoBehaviour
    {
        static readonly int FreeHangId = Animator.StringToHash("FreeHang");

        [SerializeField, Tooltip("Hijo con el cuerpo visible (cápsula, nariz). La raíz no se toca.")]
        Transform visual;

        [SerializeField, Tooltip("Asset ReplicationTuning (Assets/_Project/Tuning). Sin asignar, 0,1 s.")]
        ReplicationTuning tuning;

        [SerializeField, Tooltip("Asset ClimberVisualTuning (Assets/_Project/Tuning): péndulo, braced ↔ free hang e " +
                                 "IK. Sin asignar, los valores por defecto.")]
        ClimberVisualTuning proceduralTuning;

        [SerializeField, Tooltip("Animator Humanoid del modelo (Visual/CuyClimber). Sin asignar, el primero de los " +
                                 "hijos de Visual. Sin modelo Humanoid hay péndulo pero no IK.")]
        Animator animator;

        ClimberSync sync;
        ClimberMotor motor;
        SpeedLimits limits;
        bool hasLimits;
        ClimberVisualTuning defaults;

        // Frame anterior, en el espacio de su base.
        bool hasPrevious;
        Transform previousFrame;
        bool previousOnWorld;
        Vector3 previousRoot, previousVisual;
        Quaternion previousVisualRotation;
        ClimberState previousState;
        byte previousTeleport;

        // Desfase actual de lo visible respecto a la raíz, en el espacio de la base actual.
        Vector3 offset;
        Quaternion rotationOffset = Quaternion.identity;

        // Péndulo y braced ↔ free hang.
        ClimberSwingState swing;
        ClimberHangState hang;
        Vector3 smoothedAcceleration;
        bool feetOnWall = true;
        bool hasPivot;
        Vector3 pivotLocal; // punto medio de las manos del clip, en el espacio de Visual

        // Las tres últimas poses de la base, para la aceleración del punto de agarre.
        Transform historyFrame;
        int historyCount;
        Matrix4x4 history1, history2;
        float historyDeltaTime;

        // IK.
        ClimberLimbRig rig;
        bool hasFreeHangParameter;
        Transform collidersFrame;
        readonly List<Collider> baseColliders = new();
        readonly List<Collider> scratch = new();

        ClimberVisualTuning Procedural => proceduralTuning != null ? proceduralTuning : defaults;

        /// <summary>Balanceo actual (radianes, en el espacio de la raíz). Solo lectura, para pruebas y depuración.</summary>
        public ClimberSwingState Swing => swing;

        /// <summary>Braced (0) o free hang (1), con la mezcla. Solo lectura.</summary>
        public ClimberHangState Hang => hang;

        /// <summary>El IK de manos y pies está armado (modelo Humanoid con Animation Rigging).</summary>
        public bool HasLimbIK => rig != null;

        void Awake()
        {
            sync = GetComponent<ClimberSync>();
            motor = GetComponent<ClimberMotor>();
            if (proceduralTuning == null) defaults = ScriptableObject.CreateInstance<ClimberVisualTuning>();
            if (animator == null && visual != null) animator = visual.GetComponentInChildren<Animator>(true);
        }

        // En Start, cuando ya corrieron todos los Awake (el poncho toma su pose de reposo en el suyo).
        void Start()
        {
            if (animator == null) return;
            rig = ClimberLimbRig.TryBuild(animator, out string problem);
            if (rig == null)
            {
                Debug.LogWarning($"ClimberVisual: sin IK de manos y pies ({problem}). El péndulo sigue.", this);
                return;
            }
            foreach (AnimatorControllerParameter parameter in animator.parameters)
                if (parameter.nameHash == FreeHangId && parameter.type == AnimatorControllerParameterType.Float)
                    hasFreeHangParameter = true;
        }

        void OnDisable()
        {
            hasPrevious = false;
            ResetProcedural();
            if (visual != null) visual.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        }

        void OnDestroy()
        {
            rig?.Dispose();
            rig = null;
            if (defaults != null) Destroy(defaults);
        }

        void LateUpdate()
        {
            if (visual == null || !sync.IsSpawned) return;
            if (!hasLimits && motor.Tuning != null && motor.ClimbTuning != null)
            {
                limits = SpeedLimits.From(motor.Tuning, motor.ClimbTuning);
                hasLimits = true;
            }

            float dt = Time.deltaTime;
            Transform frame = sync.BaseFrame;
            bool onWorld = frame == null;
            ClimbSpace.ToLocal(frame, transform.position, transform.rotation, out Vector3 root, out Quaternion rootRotation);
            ClimberState state = sync.State;
            byte teleport = sync.TeleportCount;
            bool teleported = hasPrevious && teleport != previousTeleport;

            if (hasPrevious && !teleported && dt > 0f && hasLimits && (previousOnWorld || previousFrame != null))
            {
                // Dónde quedan ahora, en la base actual, la raíz y lo visible del frame anterior (pegados a su base).
                Vector3 previousRootNow = Rebase(previousRoot);
                ClimbSpace.ToWorld(previousOnWorld ? null : previousFrame, previousVisual, previousVisualRotation,
                                   out Vector3 visualWorld, out Quaternion visualWorldRotation);
                ClimbSpace.ToLocal(frame, visualWorld, visualWorldRotation, out Vector3 visualNow,
                                   out Quaternion visualRotationNow);

                float step = (root - previousRootNow).magnitude;
                float limit = 2f * limits.For(previousState, state) * dt;
                if (step > limit)
                {
                    // Salto de pose: lo visible se queda donde estaba y lo alcanza poco a poco.
                    offset = visualNow - root;
                    rotationOffset = Quaternion.Inverse(rootRotation) * visualRotationNow;
                }
                else if (frame != previousFrame)
                {
                    // Cambio de base sin salto: el desfase pendiente pasa al espacio nuevo.
                    offset = visualNow - root;
                }

                float keep = Mathf.Exp(-dt / Mathf.Max(0.01f, tuning != null ? tuning.visualSmoothingSeconds : 0.1f));
                offset *= keep;
                rotationOffset = Quaternion.Slerp(Quaternion.identity, rotationOffset, keep);
            }
            else
            {
                offset = Vector3.zero;
                rotationOffset = Quaternion.identity;
            }

            Vector3 visualLocal = root + offset;
            Quaternion visualRotation = rootRotation * rotationOffset;
            ClimbSpace.ToWorld(frame, visualLocal, visualRotation, out Vector3 position, out Quaternion rotation);

            // Capa procedural: el péndulo gira lo visible alrededor de las manos.
            ClimberVisualTuning t = Procedural;
            bool climbing = state == ClimberState.Climb && frame != null;
            if (teleported) ResetProcedural();
            Vector3 pivot = hasPivot ? pivotLocal : new Vector3(0f, t.fallbackPivotHeight, 0f);
            Vector3 gripPoint = transform.position + transform.rotation * pivot;
            StepProcedural(t, climbing, frame, gripPoint, dt);

            Quaternion swingWorld = transform.rotation * ClimberSwingMath.Rotation(swing) *
                                    Quaternion.Inverse(transform.rotation);
            Vector3 pivotWorld = position + rotation * pivot;
            position = pivotWorld + swingWorld * (position - pivotWorld);
            rotation = swingWorld * rotation;
            visual.SetPositionAndRotation(position, rotation);

            UpdateLimbs(t, climbing, frame, pivotWorld, swingWorld, dt);

            // Se guarda la pose sin balanceo: el balanceo no es un salto de pose.
            hasPrevious = true;
            previousFrame = frame;
            previousOnWorld = onWorld;
            previousRoot = root;
            previousVisual = visualLocal;
            previousVisualRotation = visualRotation;
            previousState = state;
            previousTeleport = teleport;

            Vector3 Rebase(Vector3 local)
            {
                if (frame == previousFrame) return local;
                ClimbSpace.ToWorld(previousOnWorld ? null : previousFrame, local, Quaternion.identity, out Vector3 world,
                                   out _);
                ClimbSpace.ToLocal(frame, world, Quaternion.identity, out Vector3 now, out _);
                return now;
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // Péndulo y braced ↔ free hang

        void StepProcedural(ClimberVisualTuning t, bool climbing, Transform frame, Vector3 gripPoint, float dt)
        {
            if (dt <= 0f) return;
            if (!climbing)
            {
                historyCount = 0;
                smoothedAcceleration = Vector3.zero;
                swing = ClimberSwingMath.Relax(swing, t.releaseSeconds, dt);
                hang = ClimberSwingMath.StepHang(new ClimberHangState { Blend = hang.Blend }, 0f, true, false, t.Hang,
                                                 dt);
                return;
            }

            Vector3 acceleration = GripAcceleration(frame, gripPoint, dt);
            float keep = t.accelerationSmoothingSeconds > 0f ? Mathf.Exp(-dt / t.accelerationSmoothingSeconds) : 0f;
            smoothedAcceleration = Vector3.ClampMagnitude(acceleration + (smoothedAcceleration - acceleration) * keep,
                                                          t.maxAcceleration);

            Quaternion toRoot = Quaternion.Inverse(transform.rotation);
            float gravity = motor.Tuning != null ? motor.Tuning.gravity : -Physics.gravity.y;
            Vector3 gravityLocal = toRoot * (Vector3.down * gravity);
            Vector3 accelerationLocal = toRoot * smoothedAcceleration;

            // La raíz mira a la pared: su normal es -forward. Un techo mira hacia abajo.
            bool ceiling = Vector3.Dot(-transform.forward, Vector3.up) < t.ceilingDot;
            hang = ClimberSwingMath.StepHang(hang, smoothedAcceleration.magnitude, feetOnWall, ceiling, t.Hang, dt);
            swing = ClimberSwingMath.Step(swing, gravityLocal, accelerationLocal, hang.Blend, t.Swing, dt);
        }

        // Aceleración del punto de la base que está bajo las manos, solo por el movimiento de la base.
        Vector3 GripAcceleration(Transform frame, Vector3 gripPoint, float dt)
        {
            Matrix4x4 current = frame.localToWorldMatrix;
            if (frame != historyFrame)
            {
                historyFrame = frame;
                historyCount = 0;
            }

            Vector3 acceleration = Vector3.zero;
            if (historyCount >= 2)
            {
                Vector3 local = frame.InverseTransformPoint(gripPoint);
                acceleration = ClimberSwingMath.PointAcceleration(local, current, history1, history2, dt,
                                                                  historyDeltaTime);
            }
            history2 = history1;
            history1 = current;
            historyDeltaTime = dt;
            historyCount = Mathf.Min(historyCount + 1, 2);
            return acceleration;
        }

        void ResetProcedural()
        {
            swing = ClimberSwingState.Rest;
            hang = default;
            smoothedAcceleration = Vector3.zero;
            historyCount = 0;
            feetOnWall = true;
            rig?.Relax();
            if (hasFreeHangParameter && animator != null && animator.isActiveAndEnabled)
                animator.SetFloat(FreeHangId, 0f);
        }

        // -------------------------------------------------------------------------------------------------------------
        // IK de manos y pies

        void UpdateLimbs(ClimberVisualTuning t, bool climbing, Transform frame, Vector3 pivotWorld,
                         Quaternion swingWorld, float dt)
        {
            if (rig == null) return;
            if (hasFreeHangParameter && animator.isActiveAndEnabled) animator.SetFloat(FreeHangId, hang.Blend);

            if (climbing) CollectBaseColliders(frame);
            Vector3 inward = transform.forward; // hacia la pared
            Quaternion unswing = Quaternion.Inverse(swingWorld);
            float blendStep = dt > 0f ? dt / Mathf.Max(0.001f, t.ikBlendSeconds) : 0f;
            float maxCorrection = t.maxCorrection * t.maxCorrection;
            bool anyFoot = false;

            for (int limb = 0; limb < ClimberLimbRig.Count; limb++)
            {
                bool isHand = limb <= ClimberLimbRig.RightHand;
                Vector3 animated = rig.AnimatedPosition(limb);
                bool reach = false;
                Vector3 desired = animated;
                if (climbing && Probe(animated, inward, t, out RaycastHit hit))
                {
                    float surfaceOffset = isHand ? t.handSurfaceOffset : t.footSurfaceOffset;
                    desired = ClimberSwingMath.OntoSurface(animated, hit.point, hit.normal, surfaceOffset);
                    reach = (desired - animated).sqrMagnitude <= maxCorrection;
                }

                // Braced o free hang se decide con los pies sin balanceo: si no, al separarse de la pared se quedaría
                // colgando para siempre.
                if (!isHand && climbing)
                {
                    Vector3 unswung = pivotWorld + unswing * (animated - pivotWorld);
                    if (Probe(unswung, inward, t, out _)) anyFoot = true;
                }

                float limbWeight = isHand ? t.handWeight : t.footWeight * (1f - hang.Blend);
                float weight = Mathf.MoveTowards(rig.GetWeight(limb), reach ? limbWeight : 0f, blendStep);
                rig.SetWeight(limb, weight);
                if (reach) rig.SetTarget(limb, desired);
                else if (weight <= 0f) rig.ClearTarget(limb);
            }
            feetOnWall = !climbing || anyFoot;

            // El pivote del péndulo es el punto medio de las manos del clip, en el espacio de Visual.
            if (climbing)
            {
                Vector3 hands = 0.5f * (rig.AnimatedPosition(ClimberLimbRig.LeftHand) +
                                        rig.AnimatedPosition(ClimberLimbRig.RightHand));
                Vector3 measured = visual.InverseTransformPoint(hands);
                float keep = hasPivot && t.pivotSmoothingSeconds > 0f && dt > 0f
                    ? Mathf.Exp(-dt / t.pivotSmoothingSeconds)
                    : 0f;
                pivotLocal = measured + (pivotLocal - measured) * keep;
                hasPivot = true;
            }
        }

        // La superficie más cercana de la base agarrada en la línea que pasa por la extremidad hacia la pared.
        bool Probe(Vector3 from, Vector3 inward, ClimberVisualTuning t, out RaycastHit best)
        {
            best = default;
            bool found = false;
            var ray = new Ray(from - inward * t.probeBack, inward);
            float distance = t.probeBack + t.probeReach;
            foreach (Collider c in baseColliders)
            {
                if (c == null || !c.enabled || !c.gameObject.activeInHierarchy) continue;
                if (!c.Raycast(ray, out RaycastHit hit, distance)) continue;
                if (found && hit.distance >= best.distance) continue;
                best = hit;
                found = true;
            }
            return found;
        }

        // Colliders de la superficie agarrada: los suyos, no los de otro Climbable hijo (otro hueso). Como en el poncho.
        void CollectBaseColliders(Transform frame)
        {
            if (frame == collidersFrame) return;
            collidersFrame = frame;
            baseColliders.Clear();
            if (frame == null) return;
            frame.GetComponentsInChildren(false, scratch);
            foreach (Collider c in scratch)
            {
                if (c.isTrigger) continue;
                IClimbSurface owner = c.GetComponentInParent<IClimbSurface>();
                if (owner != null && owner.Frame != frame) continue;
                baseColliders.Add(c);
            }
            scratch.Clear();
        }
    }
}
