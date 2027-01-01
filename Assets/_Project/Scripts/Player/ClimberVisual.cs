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
    /// manos. Arranca con la velocidad de llegada. Lo mueven la aceleración del punto de agarre y el giro de la base
    /// (por ejemplo, el vaivén en la Sacudida). Trepar no cuenta. Tiene tres ejes: separarse de
    /// la pared, de lado a lado y girar sobre sí mismo. Ver <see cref="ClimberSwingMath"/>.</item>
    /// <item>Braced ↔ free hang: los pies se sueltan si no tienen pared delante, bajo un techo, en plena Sacudida o si
    /// el agarre acelera o gira más de un umbral; en free hang el cuerpo también cuelga por la gravedad y las piernas
    /// son un segundo péndulo (doble péndulo, como Wander).</item>
    /// <item>Clip de colgar: moviéndose siempre se ve el clip de escalar de cuerpo entero (con los pies apoyados o
    /// sueltos, con el balanceo encima); solo tras estar quieto un rato corto pasa a Hanging Idle (float
    /// <c>FreeHang</c> del controlador, <see cref="ClimberSwingMath.StepHangPose"/>), y en cuanto se mueve vuelve a
    /// escalar. Con el clip de colgar las piernas cuelgan (sin IK de pies, con su péndulo) y el cuerpo se desplaza
    /// para que las manos queden donde estaban.</item>
    /// <item>Contactos: escalando, manos y pies se clavan en la pared y se sueltan por turnos
    /// (<c>ClimberVisual.Climb.cs</c>), así que los brazos absorben el balanceo; de pie, los pies siguen el terreno y el
    /// de apoyo se clava (<c>ClimberVisual.Ground.cs</c>). El clip manda en la pose y el IK solo la corrige.</item>
    /// </list>
    /// Orden: corre en LateUpdate después de <see cref="ClimberSync"/> (que coloca a los compañeros) y de
    /// <see cref="ClimberAnimator"/> (95, que acerca el modelo a la pared), y antes de <see cref="ClimberCape"/> (120).
    /// El Animator ya escribió la pose del clip, así que el IK (<see cref="ClimberLimbRig"/>) se resuelve aquí, con el
    /// cuerpo en su sitio de este frame. Los números van en <see cref="ClimberVisualTuning"/>.
    /// </summary>
    [DefaultExecutionOrder(100)]
    [RequireComponent(typeof(ClimberSync), typeof(ClimberMotor))]
    public partial class ClimberVisual : MonoBehaviour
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
                                 "hijos de Visual. Sin modelo Humanoid hay péndulo pero no IK ni piernas.")]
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
        Vector3 approachVelocity;
        CharacterController body;
        byte previousTeleport;

        // Desfase actual de lo visible respecto a la raíz, en el espacio de la base actual.
        Vector3 offset;
        Quaternion rotationOffset = Quaternion.identity;

        // Péndulo y braced ↔ free hang.
        ClimberSwingState swing;
        ClimberHangState hang;
        Vector3 smoothedAcceleration, smoothedAngular;
        bool feetOnWall = true;
        bool hasPivot;
        Vector3 pivotLocal; // punto medio de las manos del clip, en el espacio de Visual
        bool hasGrip;
        Vector3 gripLocal;  // el mismo punto con el clip de braced: donde se quedan las manos en free hang
        float climbSpeed;   // m/s respecto a la base, suavizada
        ClimberHangPoseState hangPose; // clip de escalar (0) o de colgar (1): el float FreeHang del controlador

        // Las tres últimas poses de la base, para la aceleración del punto de agarre y la angular.
        Transform historyFrame;
        int historyCount;
        Matrix4x4 history1, history2;
        Quaternion historyRotation1, historyRotation2;
        float historyDeltaTime;
        IClimbSurface surface;

        // Piernas: segundo péndulo, respecto al cuerpo.
        ClimberSwingState legs;
        Transform hips, leftUpperLeg, rightUpperLeg;
        int legHistoryCount;
        Vector3 hip1, hip2;
        Quaternion body1, body2;
        float legDeltaTime;
        Vector3 smoothedHipAcceleration, smoothedBodyAngular;

        // IK. La corrección de cada extremidad se mezcla al cambiar quién la lleva (clip, suelo o pared).
        enum LimbMode : byte { Clip, Ground, Wall }

        struct LimbState
        {
            public LimbMode Mode;
            public Vector3 Correction, From; // metros, en mundo
            public float Blend;
        }

        ClimberLimbRig rig;
        ClimberAnimator climberAnimator;
        readonly LimbState[] limbs = new LimbState[ClimberLimbRig.Count];
        bool hasFreeHangParameter;
        Transform collidersFrame;
        readonly List<Collider> baseColliders = new();
        readonly List<Collider> scratch = new();

        ClimberVisualTuning Procedural => proceduralTuning != null ? proceduralTuning : defaults;

        // Piernas sueltas: por free hang (los pies no tienen pared) o porque se ve el clip de colgar.
        float LegsFree => Mathf.Max(hang.Blend, hangPose.Weight);

        /// <summary>Balanceo actual del cuerpo (radianes, en el espacio de la raíz). Solo lectura.</summary>
        public ClimberSwingState Swing => swing;

        /// <summary>Balanceo actual de las piernas (radianes, en el espacio del cuerpo). Solo lectura.</summary>
        public ClimberSwingState Legs => legs;

        /// <summary>Braced (0) o free hang (1), con la mezcla. Solo lectura.</summary>
        public ClimberHangState Hang => hang;

        /// <summary>El IK de manos y pies está armado (modelo Humanoid).</summary>
        public bool HasLimbIK => rig != null;

        /// <summary>
        /// Dónde debería estar clavada la extremidad y dónde está de verdad, en mundo. False si ahora no está clavada o
        /// el IK aún está entrando. Para medir el resbalón (índices de <see cref="ClimberLimbRig"/>).
        /// </summary>
        public bool TryGetContact(int limb, out Vector3 hold, out Vector3 actual)
        {
            hold = actual = default;
            if (rig == null || limbs[limb].Blend < 1f) return false;
            actual = rig.Tip(limb);
            if (limbs[limb].Mode == LimbMode.Wall)
            {
                if (settling) return false; // aún está llegando
                if (!ClimberLimbRig.IsHand(limb) && LegsFree > 0.01f) return false;
                if (!contacts[limb].Set || contacts[limb].Swinging || !Usable(contacts[limb].Frame)) return false;
                hold = contacts[limb].Hold;
                return true;
            }
            if (limbs[limb].Mode != LimbMode.Ground || !feet[limb - ClimberLimbRig.LeftFoot].Locked) return false;
            Vector3 planted = feet[limb - ClimberLimbRig.LeftFoot].Hold;
            if (groundFrame != null) planted = groundFrame.TransformPoint(planted);
            hold = new Vector3(planted.x, actual.y, planted.z); // el talón sube con el clip: solo cuenta el patinazo
            return true;
        }

        void Awake()
        {
            sync = GetComponent<ClimberSync>();
            motor = GetComponent<ClimberMotor>();
            body = GetComponent<CharacterController>();
            climberAnimator = GetComponent<ClimberAnimator>();
            if (proceduralTuning == null) defaults = ScriptableObject.CreateInstance<ClimberVisualTuning>();
            if (animator == null && visual != null) animator = visual.GetComponentInChildren<Animator>(true);
            // Aquí el modelo aún tiene la pose del FBX, con las suelas en el suelo: el Animator no ha evaluado.
            rig = ClimberLimbRig.TryBuild(animator, out string problem);
            MeasureHead();
            if (rig != null) MeasureAnkles();
            else if (animator != null)
                Debug.LogWarning($"ClimberVisual: sin IK de manos y pies ({problem}). El péndulo sigue.", this);
        }

        void Start()
        {
            if (animator == null) return;
            if (animator.isHuman)
            {
                hips = animator.GetBoneTransform(HumanBodyBones.Hips);
                leftUpperLeg = animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
                rightUpperLeg = animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            }
            foreach (AnimatorControllerParameter parameter in animator.parameters)
                if (parameter.nameHash == FreeHangId && parameter.type == AnimatorControllerParameterType.Float)
                    hasFreeHangParameter = true;
                else if (parameter.nameHash == ClimbPhaseId)
                    hasClimbParameters = true; // el controlador del cuy no los tiene
                else if (parameter.nameHash == SlipId)
                    hasSlipParameters = true;
                else if (parameter.nameHash == BraceId)
                    hasGripParameters = true;
                else if (parameter.nameHash == RoofId)
                    hasRoofParameters = true;
        }

        void OnDisable()
        {
            hasPrevious = false;
            ResetProcedural();
            if (visual != null) visual.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
        }

        void OnDestroy()
        {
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

            rig?.Begin();
            float dt = Time.deltaTime;
            Transform frame = sync.BaseFrame;
            bool onWorld = frame == null;
            ClimbSpace.ToLocal(frame, transform.position, transform.rotation, out Vector3 root, out Quaternion rootRotation);
            ClimberState state = sync.State;
            byte teleport = sync.TeleportCount;
            bool teleported = hasPrevious && teleport != previousTeleport;
            float measuredSpeed = 0f;
            bool grabbed = state == ClimberState.Climb && previousState != ClimberState.Climb;
            bool letGo = previousState == ClimberState.Climb && state is not (ClimberState.Climb or ClimberState.WallJump);
            bool roofed = UnderRoof;

            if (hasPrevious && !teleported && dt > 0f && hasLimits && (previousOnWorld || previousFrame != null))
            {
                // Dónde quedan ahora, en la base actual, la raíz y lo visible del frame anterior (pegados a su base).
                Vector3 previousRootNow = Rebase(previousRoot);
                ClimbSpace.ToWorld(previousOnWorld ? null : previousFrame, previousVisual, previousVisualRotation,
                                   out Vector3 visualWorld, out Quaternion visualWorldRotation);
                ClimbSpace.ToLocal(frame, visualWorld, visualWorldRotation, out Vector3 visualNow,
                                   out Quaternion visualRotationNow);

                Vector3 delta = root - previousRootNow;
                float step = delta.magnitude;
                float limit = 2f * limits.For(previousState, state) * dt;
                if (step <= limit) measuredSpeed = step / dt;
                // La velocidad anterior a la captura excluye el salto de pose al fijar el nuevo agarre.
                Vector3 arriving = approachVelocity;
                if (grabbed && !roofed)
                {
                    Vector3 local = transform.InverseTransformDirection(approachVelocity);
                    swing = ClimberSwingMath.Catch(swing, local, Procedural.pendulumLength, Procedural.catchInertia);
                }
                approachVelocity = step <= limit ? (onWorld ? delta : frame.TransformVector(delta)) / dt : Vector3.zero;
                if (roofed && (step > limit || grabbed || letGo))
                {
                    // Techo: gira sobre el pecho desde lo que se estaba viendo, balanceo incluido.
                    ClimbSpace.ToWorld(previousOnWorld ? null : previousFrame, drawnPosition, drawnRotation,
                                       out Vector3 drawnWorld, out Quaternion drawnWorldRotation);
                    ClimbSpace.ToLocal(frame, drawnWorld, drawnWorldRotation, out Vector3 drawnNow, out Quaternion drawnRotationNow);
                    StartSettle(drawnNow, drawnRotationNow, root, rootRotation, frame, arriving);
                }
                else if (step > limit)
                {
                    settling = false;
                    // Salto de pose: lo visible se queda donde estaba y lo alcanza poco a poco.
                    offset = visualNow - root;
                    rotationOffset = Quaternion.Inverse(rootRotation) * visualRotationNow;
                }
                else if (frame != previousFrame)
                {
                    // Cambio de base sin salto: el desfase pendiente pasa al espacio nuevo.
                    offset = visualNow - root;
                    if (settling)
                    {
                        settleOffset = visualNow + InFrame(frame, visualRotationNow * Chest) -
                                       (root + InFrame(frame, rootRotation * Chest));
                        settleOffsetSpeed = Vector3.zero;
                    }
                }

                float keep = Mathf.Exp(-dt / Mathf.Max(0.01f, tuning != null ? tuning.visualSmoothingSeconds : 0.1f));
                offset *= keep;
                rotationOffset = Quaternion.Slerp(Quaternion.identity, rotationOffset, keep);
                StepSettle(Procedural, state == ClimberState.Climb && frame != null, rootRotation, frame, dt);
            }
            else
            {
                approachVelocity = Vector3.zero;
                offset = Vector3.zero;
                rotationOffset = Quaternion.identity;
                settling = false;
            }

            Vector3 visualLocal = root + offset;
            Quaternion visualRotation = rootRotation * rotationOffset;
            ClimbSpace.ToWorld(frame, visualLocal, visualRotation, out Vector3 position, out Quaternion rotation);
            if (state is ClimberState.Walk or ClimberState.Rest)
                position -= Vector3.up * SlopeGap();

            // Capa procedural.
            ClimberVisualTuning t = Procedural;
            bool climbing = state == ClimberState.Climb && frame != null;
            bool mantleStarts = state == ClimberState.Mantle && !mantling;
            mantling = state == ClimberState.Mantle;
            if (mantleStarts)
                mantleLying = motor.Tuning != null && ClimbFrame.LiesOn(-transform.forward, motor.Tuning.ControllerSlopeLimit);
            if (teleported) ResetProcedural();

            UpdateGrip(t, climbing, frame, dt);
            UpdateRoof(t, climbing, grabbed, dt);

            // Clip: moviéndose, el de escalar; quieto un rato o aguantando un tirón, el de colgar.
            if (dt > 0f)
            {
                float keepSpeed = t.hangSpeedSmoothingSeconds > 0f ? Mathf.Exp(-dt / t.hangSpeedSmoothingSeconds) : 0f;
                climbSpeed = measuredSpeed + (climbSpeed - measuredSpeed) * keepSpeed;
                float allowed = !climbing || sync.BackCharging ? 0f : t.hangOnlyWithFeetFree ? hang.Blend : 1f;
                // Bajar con una mano suelta no es trepar.
                hangPose = ClimberSwingMath.StepHangPose(hangPose, allowed, LosingHand ? 0f : climbSpeed, HangPoseNow(t), dt);
            }

            UpdateBodyOffset(t, climbing, dt);
            position += rotation * bodyOffset;
            TurnBack(climbing, dt, ref position, ref rotation);

            // Pivote: las manos del clip. Con el clip de colgar, el cuerpo se desplaza para dejarlas donde estaban.
            Vector3 pivot = MeasurePivot(t, climbing, dt);
            Vector3 anchor = hasGrip ? (gripLocal - pivot) * (hangPose.Weight * t.freeHangHandAnchor * (1f - looseWeight) * (1f - backTurn))
                : mantling ? heldAnchor * Mathf.Exp(-dt / Mathf.Max(0.001f, t.releaseSeconds)) : Vector3.zero;
            heldAnchor = anchor;
            position += rotation * anchor;
            pivot += anchor;
            Vector3 pivotWorld = position + rotation * pivot;

            StepProcedural(t, climbing, frame, pivotWorld, climbing ? RoofSwing(t, position, rotation, pivotWorld) : default, dt);

            // El péndulo gira lo visible alrededor de las manos.
            Quaternion swingWorld = transform.rotation * ClimberSwingMath.Rotation(swing) *
                                    Quaternion.Inverse(transform.rotation);
            position = pivotWorld + swingWorld * (position - pivotWorld);
            rotation = swingWorld * rotation;
            position += transform.rotation * stretch;
            // Se inclina alrededor de los pies, sin contaminar el historial ni la cápsula.
            bool grounded = ClimberAnimationRules.IsGrounded(state);
            rotation = GroundLean(t, grounded, dt) * rotation;
            if (grounded) rotation = sync.BalanceLean * rotation;
            visual.SetPositionAndRotation(position, rotation);
            KeepHandsReachable(t);
            KeepHeadOut(t, climbing, frame);
            ClimbSpace.ToLocal(frame, visual.position, visual.rotation, out drawnPosition, out drawnRotation);

            bool landed = grounded && hasPrevious && !teleported && ClimberAnimationRules.IsAirborne(previousState);
            UpdateGround(t, grounded, landed, frame, dt);
            UpdateLegs(t, climbing, dt);
            if (mantling) UpdateMantleContacts(t, frame != null ? frame : MantleFrame, mantleStarts, dt);
            else if (climbing && backTurn > 0f) UpdateBackContacts(t, frame);
            else UpdateWallContacts(t, climbing, frame, measuredSpeed, dt);
            UpdateSlip(t, climbing, dt);
            ApplyAnimator();
            ApplyLimbs(t, dt);
            rig?.End();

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

        // Sobre una rampa la cápsula redondeada toca por el costado y eleva la raíz respecto al plano.
        // Corregir solo el dibujo, sin guardar la corrección como desplazamiento ni mover el ancla de red.
        float SlopeGap()
        {
            if (motor.ClimbTuning == null || motor.Tuning == null) return 0f;
            float radius = body.radius + body.skinWidth;
            Vector3 origin = transform.position + Vector3.up * body.radius;
            if (!ClimbProbe.TryRaycast(origin, Vector3.down, radius + Procedural.maxCorrection,
                                       motor.ClimbTuning.surfaceLayers, transform, out RaycastHit hit) ||
                !ClimbProbe.IsWalkableSlope(hit.normal, motor.Tuning.ControllerSlopeLimit)) return 0f;
            return Mathf.Clamp(hit.distance - radius, 0f, Procedural.maxCorrection);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Péndulo y braced ↔ free hang

        // Punto medio de las manos del clip en el espacio de Visual (no depende de dónde esté Visual). Mientras se ve
        // el clip de escalar se guarda como agarre de referencia: ahí se quedan las manos con el de colgar.
        Vector3 MeasurePivot(ClimberVisualTuning t, bool climbing, float dt)
        {
            if (rig == null) return new Vector3(0f, t.fallbackPivotHeight, 0f);
            Vector3 left = rig.Tip(ClimberLimbRig.LeftHand), right = rig.Tip(ClimberLimbRig.RightHand);
            Vector3 hands = 0.5f * (left + right);
            // Colgado de una mano, el cuerpo se balancea alrededor de ella.
            bool leftHolds = contacts[ClimberLimbRig.LeftHand].Set, rightHolds = contacts[ClimberLimbRig.RightHand].Set;
            if (climbing && climberAnimator != null && (climberAnimator.Catching || LosingHand) && leftHolds != rightHolds)
                hands = leftHolds ? left : right;
            Vector3 measured = visual.InverseTransformPoint(hands);
            float keep = hasPivot && dt > 0f && t.pivotSmoothingSeconds > 0f ? Mathf.Exp(-dt / t.pivotSmoothingSeconds) : 0f;
            pivotLocal = measured + (pivotLocal - measured) * keep;
            hasPivot = true;

            if (!climbing) hasGrip = false;
            else if (hangPose.Weight < 0.05f)
            {
                gripLocal = hasGrip ? pivotLocal + (gripLocal - pivotLocal) * keep : pivotLocal;
                hasGrip = true;
            }
            return pivotLocal;
        }

        void StepProcedural(ClimberVisualTuning t, bool climbing, Transform frame, Vector3 gripPoint,
                            in ClimberSwingSettings swingSettings, float dt)
        {
            if (dt <= 0f) return;
            if (!climbing)
            {
                historyCount = 0;
                smoothedAcceleration = Vector3.zero;
                smoothedAngular = Vector3.zero;
                swing = ClimberSwingMath.Relax(swing, t.releaseSeconds, dt);
                stretch *= Mathf.Exp(-dt / Mathf.Max(0.001f, t.releaseSeconds));
                stretchSpeed = Vector3.zero;
                hang = ClimberSwingMath.StepHang(new ClimberHangState { Blend = hang.Blend }, 0f, true, false, t.Hang,
                                                 dt);
                return;
            }

            BaseMotion(frame, gripPoint, dt, out Vector3 acceleration, out Vector3 angular);
            float keep = t.accelerationSmoothingSeconds > 0f ? Mathf.Exp(-dt / t.accelerationSmoothingSeconds) : 0f;
            smoothedAcceleration = Vector3.ClampMagnitude(acceleration + (smoothedAcceleration - acceleration) * keep,
                                                          t.maxAcceleration);
            smoothedAngular = Vector3.ClampMagnitude(angular + (smoothedAngular - angular) * keep,
                                                     t.maxAngularAcceleration);

            Quaternion toRoot = Quaternion.Inverse(transform.rotation);
            Vector3 gravityLocal = toRoot * (Vector3.down * Gravity);

            // La raíz mira a la pared: su normal es -forward. Un techo mira hacia abajo.
            // Con pose de techo no se cuelga solo por el ángulo: va pegado, con los pies puestos.
            bool ceiling = t.roofPose <= 0f && Vector3.Dot(-transform.forward, Vector3.up) < t.ceilingDot;
            SurfaceShake shake = SeenShake;
            bool shaking = t.freeHangWhileShaking && shake == SurfaceShake.Shaking;
            float effective = smoothedAcceleration.magnitude + smoothedAngular.magnitude * t.pendulumLength;
            if (shake == SurfaceShake.Lull)
            {
                // En el respiro los pies vuelven a la pared ya: es el momento de trepar.
                effective = 0f;
                hang.Hold = 0f;
            }
            hang = ClimberSwingMath.StepHang(hang, effective, feetOnWall, ceiling || shaking, t.Hang, dt);
            Vector3 felt = toRoot * smoothedAcceleration;
            // Aguantando, un tirón de lado también despega el cuerpo de la pared: si no, se balancea pegado como un cartel.
            felt.z += t.pullLift * holdWeight * new Vector2(felt.x, felt.y).magnitude;
            swing = ClimberSwingMath.Step(swing, gravityLocal, felt, toRoot * smoothedAngular,
                                          hang.Blend, swingSettings, dt);
            StepStretch(t, felt, dt);
        }

        float Gravity => motor.Tuning != null ? motor.Tuning.gravity : -Physics.gravity.y;

        // Aceleración del punto de la base que está bajo las manos y aceleración angular de la base, solo por el
        // movimiento de la base.
        void BaseMotion(Transform frame, Vector3 gripPoint, float dt, out Vector3 acceleration, out Vector3 angular)
        {
            Matrix4x4 current = frame.localToWorldMatrix;
            Quaternion currentRotation = frame.rotation;
            if (frame != historyFrame)
            {
                historyFrame = frame;
                historyCount = 0;
                surface = frame.GetComponent<IClimbSurface>();
            }

            acceleration = Vector3.zero;
            angular = Vector3.zero;
            if (historyCount >= 2)
            {
                Vector3 local = frame.InverseTransformPoint(gripPoint);
                acceleration = ClimberSwingMath.PointAcceleration(local, current, history1, history2, dt,
                                                                  historyDeltaTime);
                angular = ClimberSwingMath.AngularAcceleration(currentRotation, historyRotation1, historyRotation2, dt,
                                                               historyDeltaTime);
            }
            history2 = history1;
            history1 = current;
            historyRotation2 = historyRotation1;
            historyRotation1 = currentRotation;
            historyDeltaTime = dt;
            historyCount = Mathf.Min(historyCount + 1, 2);
        }

        void ResetProcedural()
        {
            swing = ClimberSwingState.Rest;
            legs = ClimberSwingState.Rest;
            hang = default;
            smoothedAcceleration = Vector3.zero;
            smoothedAngular = Vector3.zero;
            smoothedHipAcceleration = Vector3.zero;
            smoothedBodyAngular = Vector3.zero;
            historyCount = 0;
            legHistoryCount = 0;
            hasGrip = false;
            feetOnWall = true;
            climbSpeed = 0f;
            hangPose = default;
            surgeWeight = 0f;
            bodyOffset = Vector3.zero;
            backTurn = backYaw = 0f;
            ResetGrip();
            ResetRoof();
            ClearContacts();
            ResetGround();
            for (int limb = 0; limb < limbs.Length; limb++) limbs[limb] = default;
            ApplyAnimator();
        }

        // Clip de escalar o de colgar: float FreeHang del árbol ClimbOrHang.
        void ApplyAnimator()
        {
            if (hasFreeHangParameter && animator != null && animator.isActiveAndEnabled)
                animator.SetFloat(FreeHangId, hangPose.Weight);
            if (animator != null && animator.isActiveAndEnabled)
            {
                ApplyClimbAnimator();
                ApplyGripAnimator();
                ApplyRoofAnimator();
            }
        }

        // -------------------------------------------------------------------------------------------------------------
        // Piernas: segundo péndulo colgado de la cadera, en el espacio del cuerpo. Siente la aceleración de la cadera
        // (que ya incluye el balanceo del cuerpo y el coloso) y el giro del cuerpo: doble péndulo.

        void UpdateLegs(ClimberVisualTuning t, bool climbing, float dt)
        {
            if (hips == null || leftUpperLeg == null || rightUpperLeg == null || dt <= 0f) return;
            Quaternion body = visual.rotation;

            if (!climbing)
            {
                legHistoryCount = 0;
                smoothedHipAcceleration = Vector3.zero;
                smoothedBodyAngular = Vector3.zero;
                legs = ClimberSwingMath.Relax(legs, t.releaseSeconds, dt);
            }
            else
            {
                Vector3 hip = hips.position;
                Vector3 acceleration = Vector3.zero, angular = Vector3.zero;
                if (legHistoryCount >= 2)
                {
                    acceleration = ClimberSwingMath.Acceleration(hip, hip1, hip2, dt, legDeltaTime);
                    angular = ClimberSwingMath.AngularAcceleration(body, body1, body2, dt, legDeltaTime);
                }
                hip2 = hip1;
                hip1 = hip;
                body2 = body1;
                body1 = body;
                legDeltaTime = dt;
                legHistoryCount = Mathf.Min(legHistoryCount + 1, 2);

                float keep = t.accelerationSmoothingSeconds > 0f ? Mathf.Exp(-dt / t.accelerationSmoothingSeconds) : 0f;
                smoothedHipAcceleration = Vector3.ClampMagnitude(
                    acceleration + (smoothedHipAcceleration - acceleration) * keep, t.maxAcceleration);
                smoothedBodyAngular = Vector3.ClampMagnitude(
                    angular + (smoothedBodyAngular - angular) * keep, t.maxAngularAcceleration);

                Quaternion toBody = Quaternion.Inverse(body);
                ClimberSwingSettings legSettings = t.Legs;
                legSettings.Wall = proneWeight > 0.5f; // tumbado, las piernas caen sobre lo que agarra, no dentro
                legs = ClimberSwingMath.Step(legs, toBody * (Vector3.down * Gravity), toBody * smoothedHipAcceleration,
                                             toBody * smoothedBodyAngular, 1f, legSettings, dt);
            }

            // Solo en free hang: en braced los pies están en la pared (IK).
            float weight = LegsFree * t.legWeight;
            if (weight <= 0.001f) return;
            Quaternion swingLegs = body * ClimberSwingMath.Rotation(legs) * Quaternion.Inverse(body);
            Quaternion applied = Quaternion.Slerp(Quaternion.identity, swingLegs, weight);
            leftUpperLeg.rotation = applied * leftUpperLeg.rotation;
            rightUpperLeg.rotation = applied * rightUpperLeg.rotation;
        }

        // -------------------------------------------------------------------------------------------------------------
        // IK de manos y pies

        // Lleva cada extremidad a su contacto, si lo tiene. Al cambiar de modo la corrección pasa de una a otra en
        // ikBlendSeconds: así entra el alcance al agarrarse y sale sin tirón al soltarse.
        void ApplyLimbs(ClimberVisualTuning t, float dt)
        {
            if (rig == null) return;
            for (int limb = 0; limb < ClimberLimbRig.Count; limb++)
            {
                bool hand = ClimberLimbRig.IsHand(limb);
                Vector3 animated = rig.Tip(limb);
                LimbMode mode = LimbMode.Clip;
                Vector3 wanted = Vector3.zero;
                Quaternion turn = Quaternion.identity;
                if (contacts[limb].Set)
                {
                    mode = LimbMode.Wall;
                    Vector3 hold = ContactPosition(t, contacts[limb]);
                    if (hand) hold = SettleReach(t, limb, hold);
                    wanted = (hold - animated) *
                             (hand ? t.handWeight : t.footWeight * (1f - LegsFree));
                }
                else if (!hand && standing)
                {
                    mode = LimbMode.Ground;
                    GroundFoot foot = feet[limb - ClimberLimbRig.LeftFoot];
                    wanted = (foot.Target - animated) * t.groundWeight;
                    turn = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(Vector3.up, foot.Normal),
                                            foot.Closeness * t.groundWeight);
                }

                ref LimbState state = ref limbs[limb];
                if (state.Mode != mode)
                {
                    state.Mode = mode;
                    state.From = state.Correction;
                    state.Blend = 0f;
                }
                state.Blend = Mathf.Min(1f, state.Blend + dt / Mathf.Max(0.001f, t.ikBlendSeconds));
                float blend = Mathf.SmoothStep(0f, 1f, state.Blend);
                state.Correction = Vector3.Lerp(state.From, wanted, blend);
                if (mode == LimbMode.Clip && state.Correction.sqrMagnitude < 1e-8f) continue;

                bool left = limb is ClimberLimbRig.LeftHand or ClimberLimbRig.LeftFoot;
                Vector3 outward = left ? -visual.right : visual.right;
                Vector3 bendHint = hand ? outward - visual.up - visual.forward * roofWeight // bajo un techo, el codo cae
                    : visual.forward + outward * (mode == LimbMode.Wall ? t.wallKneeOut : 0.2f);
                rig.Solve(limb, animated + state.Correction, bendHint, t.softReach,
                          Quaternion.Slerp(Quaternion.identity, turn, blend));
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
