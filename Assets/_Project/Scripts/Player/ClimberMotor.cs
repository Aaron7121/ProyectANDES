using System;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Locomoción del escalador en tercera persona (S1 · B2, issue #28) y agarre sobre superficies escalables (B4,
    /// issue #30). Caminar, Descansar y Caer usan un CharacterController cinemático, sin Rigidbody (ADR-006, decisión 1,
    /// corregida por el ADR-008). Escalar lo apaga: la pose se guarda como superficie + pose local
    /// (<see cref="ClimbAnchor"/>) y se reconstruye cada frame, así que el escalador acompaña a la superficie si se
    /// mueve. Las transiciones están en <see cref="ClimberTransitions"/>. También lleva el aliento (B5, issue #31): la
    /// lógica está en <see cref="Breath"/> y aquí solo se le dice qué hizo el escalador cada frame. El agarre se lee de
    /// <see cref="GripIntent"/>, que aplica el modo mantener o alternar (B6, issue #35). Solo el dueño se mueve aquí
    /// (ADR-002); las demás copias las mueve <see cref="ClimberSync"/> (C2, issue #32).
    /// </summary>
    [RequireComponent(typeof(CharacterController), typeof(ClimberInput))]
    public class ClimberMotor : NetworkBehaviour
    {
        [SerializeField, Tooltip("Asset MovementTuning con velocidades, salto y gravedad.")]
        MovementTuning tuning;

        [SerializeField, Tooltip("Asset ClimbTuning con alcance, velocidad al trepar y distancias del agarre.")]
        ClimbTuning climbTuning;

        [SerializeField, Tooltip("Separación en X entre jugadores al aparecer, en metros, para que no nazcan " +
                                 "superpuestos. Provisional hasta que el encuentro tenga puntos de aparición.")]
        float spawnSpacing = 2f;

        [SerializeField, Tooltip("Depuración: escribe en la consola cada cambio de estado del jugador local.")]
        bool logStateChanges;

        // Por debajo de esto no hay entrada (el Input System ya aplica la zona muerta del stick).
        const float MoveEpsilonSqr = 1e-4f;

        enum ClimbExit { None, Top, Ground }

        CharacterController body;
        ClimberInput input;
        Vector3 velocity;
        float groundedAt = float.NegativeInfinity;
        float jumpPressedAt = float.NegativeInfinity;
        bool onWalkableGround;

        // Agarre: la intención (mantener o alternar) y, en Escalar, dónde.
        readonly GripIntent grip = new();
        ClimbAnchor anchor;
        ClimbContact gripCandidate;
        float regrabAt = float.NegativeInfinity;
        bool gripNeedsRelease;

        // Escalar: salida que el movimiento de este frame deja para la decisión del siguiente.
        ClimbExit climbExit;
        Vector3 exitFeet;
        Vector3 exitForward;

        Breath breath;

        /// <summary>Estado actual. Empieza en Caer y pasa a Caminar al tocar el suelo.</summary>
        public ClimberState State { get; private set; } = ClimberState.Fall;

        /// <summary>Se dispara al cambiar de estado, con (anterior, nuevo). Solo en el dueño.</summary>
        public event Action<ClimberState, ClimberState> StateChanged;

        /// <summary>
        /// Velocidad actual en m/s, en espacio de mundo. Al Escalar es la de trepar (cero si cuelga quieto), sin contar
        /// lo que mueva la superficie. Solo tiene sentido en el dueño.
        /// </summary>
        public Vector3 Velocity => velocity;

        /// <summary>
        /// True si en el último movimiento pisó una superficie no más inclinada que
        /// <see cref="MovementTuning.walkableSlopeLimit"/>. Con Caminar o
        /// Descansar, es cuando el aliento se recupera (B5, issue #31).
        /// </summary>
        public bool OnWalkableGround => (State is ClimberState.Walk or ClimberState.Rest) && onWalkableGround;

        /// <summary>
        /// Agarre actual: superficie + pose local (ADR-006). Válido al Escalar; lo envía <see cref="ClimberSync"/>
        /// (C2, issue #32).
        /// </summary>
        public ClimbAnchor Anchor => anchor;

        /// <summary>
        /// Aliento del escalador (B5, issue #31). Solo se gasta y recupera en el dueño; los compañeros lo ven por
        /// <see cref="ClimberSync"/>.
        /// </summary>
        public Breath Breath => breath;

        /// <summary>Ajuste del agarre y del aliento asignado en el prefab (puede faltar: se avisa al spawnear).</summary>
        public ClimbTuning ClimbTuning => climbTuning;

        /// <summary>
        /// Cambia en cada <see cref="Teleport"/>, sin valer nunca 0. <see cref="ClimberSync"/> lo envía para que los
        /// demás salten a la pose nueva en vez de interpolar hasta ella.
        /// </summary>
        public byte TeleportCount { get; private set; }

        void Awake()
        {
            body = GetComponent<CharacterController>();
            input = GetComponent<ClimberInput>();
            breath = new Breath(climbTuning != null ? climbTuning.BreathRates : default);
        }

        public override void OnNetworkSpawn()
        {
            if (!IsOwner) return;

            if (tuning == null || climbTuning == null)
                Debug.LogError($"[{nameof(ClimberMotor)}] Falta asignar MovementTuning o ClimbTuning en el prefab.", this);
            else
            {
                body.slopeLimit = tuning.walkableSlopeLimit; // el número vive en el ScriptableObject, no en el prefab
                breath.Rates = climbTuning.BreathRates;
                breath.Refill();
            }

            Teleport(transform.position + Vector3.right * (spawnSpacing * OwnerClientId));
        }

        void Update()
        {
            if (!IsOwner || !IsSpawned || tuning == null || climbTuning == null) return;

            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            float now = Time.time;

            if (input.JumpPressedThisFrame) jumpPressedAt = now;
            grip.Tick(input.GripMode, input.GrabHeld, input.GrabPressedThisFrame);
            if (!grip.Wanted) gripNeedsRelease = false;

            ClimberSignals signals = Sense(now);
            ClimberState next = ClimberTransitions.Next(State, signals);
            if (next != State) ChangeState(next, signals.Jump, now);
            else if (State == ClimberState.Fall && signals.Jump) Jump(); // salto en el tiempo coyote

            switch (State)
            {
                case ClimberState.Walk: TickGround(WishDirection(input.Move), dt, now); break;
                case ClimberState.Rest: TickGround(Vector3.zero, dt, now); break;
                case ClimberState.Fall: TickFall(dt, now); break;
                case ClimberState.Climb: TickClimb(dt); break;
            }

            // Aliento: según cómo terminó el movimiento de este frame. Se relee el ajuste por si cambia en juego.
            breath.Rates = climbTuning.BreathRates;
            breath.Tick(Breath.UseFor(State, velocity.sqrMagnitude > 0f, onWalkableGround), dt);
        }

        /// <summary>Coloca al personaje de pie y cayendo, sin agarre. Sin pasar por el CharacterController, que si no
        /// deshace el cambio.</summary>
        public void Teleport(Vector3 position)
        {
            body.enabled = false;
            transform.SetPositionAndRotation(position, Upright(transform.forward));
            body.enabled = true;
            velocity = Vector3.zero;
            anchor = default;
            climbExit = ClimbExit.None;
            onWalkableGround = false;
            grip.EndClimb();
            SetState(ClimberState.Fall);
            TeleportCount = (byte)(TeleportCount == byte.MaxValue ? 1 : TeleportCount + 1);
        }

        // ---------------------------------------------------------------------------------------------------------
        // Decisión: qué ve el escalador este frame. Solo se calcula lo que el estado actual puede usar.

        ClimberSignals Sense(float now)
        {
            bool climbing = State == ClimberState.Climb;
            bool jumpBuffered = now - jumpPressedAt <= tuning.jumpBufferTime;
            bool groundedRecently = now - groundedAt <= tuning.coyoteTime;

            return new ClimberSignals
            {
                Jump = climbing ? input.JumpPressedThisFrame : jumpBuffered && groundedRecently,
                Grounded = body.enabled && body.isGrounded,
                OnWalkableGround = onWalkableGround,
                Rising = velocity.y > 0f,
                GripHeld = grip.Wanted,
                GripReachable = !climbing && TryFindGrip(now),
                HasMoveInput = input.Move.sqrMagnitude > MoveEpsilonSqr,
                AnchorValid = anchor.IsValid,
                ReachedTop = climbExit == ClimbExit.Top,
                ReachedGround = climbExit == ClimbExit.Ground,
                OutOfBreath = breath.Exhausted,
            };
        }

        // Busca un Climbable delante del pecho si el jugador quiere agarrarse y puede (también: no está agotado).
        bool TryFindGrip(float now)
        {
            if (!grip.Wanted || gripNeedsRelease || now < regrabAt || !breath.CanExert) return false;

            Vector3 chest = transform.position + transform.up * climbTuning.gripHeight;
            return ClimbProbe.TryFindGrip(chest, transform.forward, climbTuning.grabProbeRadius, climbTuning.grabReach,
                                          climbTuning.minClimbAngle, climbTuning.surfaceLayers, transform,
                                          out gripCandidate);
        }

        // ---------------------------------------------------------------------------------------------------------
        // Efectos de cada cambio de estado.

        void ChangeState(ClimberState next, bool jumped, float now)
        {
            ClimberState previous = State;

            // Fin de la escalada, por la causa que sea: en modo alternar el agarre se apaga (B6, issue #35).
            if (previous == ClimberState.Climb && next != ClimberState.Climb) grip.EndClimb();

            switch (next)
            {
                case ClimberState.Walk:
                    if (previous == ClimberState.Climb)
                    {
                        transform.SetPositionAndRotation(exitFeet, Upright(exitForward));
                        velocity = Vector3.zero;
                        if (climbExit == ClimbExit.Ground) gripNeedsRelease = true; // no volver a agarrarse en el acto
                    }
                    groundedAt = now;
                    break;

                case ClimberState.Fall:
                    if (previous == ClimberState.Climb)
                    {
                        // Se endereza girando sobre el pecho, no sobre los pies: en un voladizo, girar sobre los pies
                        // metería la cabeza en la pared.
                        Vector3 wallNormal = -transform.forward;
                        Vector3 chest = transform.position + transform.up * climbTuning.gripHeight;
                        transform.SetPositionAndRotation(chest - Vector3.up * climbTuning.gripHeight,
                                                         Upright(transform.forward));
                        velocity = jumped ? wallNormal * climbTuning.releasePushSpeed : Vector3.zero;
                        jumpPressedAt = float.NegativeInfinity;
                        regrabAt = now + climbTuning.regrabDelay;
                    }
                    else if (jumped)
                    {
                        Jump();
                    }
                    else
                    {
                        velocity.y = 0f;
                    }
                    break;

                case ClimberState.Climb:
                    GripAt(gripCandidate);
                    velocity = Vector3.zero;
                    jumpPressedAt = float.NegativeInfinity;
                    break;

                case ClimberState.Rest:
                    break; // Caminar sin entrada: el CharacterController sigue encendido (ADR-008)
            }

            if (next != ClimberState.Climb) anchor = default;
            climbExit = ClimbExit.None;
            body.enabled = next != ClimberState.Climb;
            SetState(next);
        }

        void Jump()
        {
            velocity.y = Mathf.Sqrt(2f * tuning.gravity * tuning.jumpHeight);
            jumpPressedAt = float.NegativeInfinity;
            groundedAt = float.NegativeInfinity;
        }

        void SetState(ClimberState next)
        {
            if (next == State) return;
            ClimberState previous = State;
            State = next;
            if (logStateChanges) Debug.Log($"[{nameof(ClimberMotor)} {OwnerClientId}] {previous} → {next}", this);
            StateChanged?.Invoke(previous, next);
        }

        // ---------------------------------------------------------------------------------------------------------
        // Caminar, Descansar y Caer: CharacterController.

        // Caminar, y Descansar con wish = cero: frena hasta pararse y se pega al suelo.
        void TickGround(Vector3 wish, float dt, float now)
        {
            Vector3 horizontal = Accelerate(wish, tuning.groundAcceleration, dt);
            velocity = new Vector3(horizontal.x, -tuning.groundSnapSpeed, horizontal.z);
            Face(wish, dt);

            MoveBody(dt);
            if (body.isGrounded) groundedAt = now;
        }

        void TickFall(float dt, float now)
        {
            Vector3 wish = WishDirection(input.Move);
            Vector3 horizontal = Accelerate(wish, tuning.airAcceleration, dt);
            float vertical = Mathf.Max(velocity.y - tuning.gravity * dt, -tuning.maxFallSpeed);
            velocity = new Vector3(horizontal.x, vertical, horizontal.z);
            Face(wish, dt);

            CollisionFlags hits = MoveBody(dt);
            if ((hits & CollisionFlags.Above) != 0 && velocity.y > 0f) velocity.y = 0f;
            if (body.isGrounded && velocity.y <= 0f) groundedAt = now;
        }

        CollisionFlags MoveBody(float dt)
        {
            onWalkableGround = false; // lo rellena OnControllerColliderHit durante Move
            return body.Move(velocity * dt);
        }

        void OnControllerColliderHit(ControllerColliderHit hit)
        {
            if (ClimbProbe.IsWalkableSlope(hit.normal, body.slopeLimit)) onWalkableGround = true;
        }

        Vector3 Accelerate(Vector3 wish, float acceleration, float dt)
        {
            var current = new Vector3(velocity.x, 0f, velocity.z);
            return Vector3.MoveTowards(current, wish * tuning.walkSpeed, acceleration * dt);
        }

        void Face(Vector3 wish, float dt)
        {
            if (wish.sqrMagnitude < 1e-4f) return;
            Quaternion target = Quaternion.LookRotation(wish, Vector3.up);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, target, tuning.turnSpeed * dt);
        }

        // Pasa la entrada (x = derecha, y = adelante) al plano horizontal según hacia dónde mira la cámara.
        static Vector3 WishDirection(Vector2 move)
        {
            if (move.sqrMagnitude < 1e-6f) return Vector3.zero;

            Transform view = Camera.main != null ? Camera.main.transform : null;
            if (view == null) return new Vector3(move.x, 0f, move.y);

            Vector3 forward = Vector3.ProjectOnPlane(view.forward, Vector3.up);
            if (forward.sqrMagnitude < 1e-4f) forward = Vector3.ProjectOnPlane(view.up, Vector3.up);
            forward.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            return forward * move.y + right * move.x;
        }

        // ---------------------------------------------------------------------------------------------------------
        // Escalar (B4): la pose sale del agarre en espacio local.

        void TickClimb(float dt)
        {
            // La pose sale del agarre: si la superficie se movió, el escalador va con ella.
            Vector3 position = anchor.WorldPosition;
            Quaternion rotation = anchor.WorldRotation;
            transform.SetPositionAndRotation(position, rotation);
            velocity = Vector3.zero;

            Vector2 move = input.Move;
            if (move.sqrMagnitude <= MoveEpsilonSqr) return; // colgar quieto

            ClimbTuning t = climbTuning;
            Vector3 up = rotation * Vector3.up;
            Vector3 right = rotation * Vector3.right;
            Vector3 normal = rotation * Vector3.back; // la cara agarrada mira hacia el escalador
            Vector3 chest = position + up * t.gripHeight;
            Vector3 step = (right * move.x + up * move.y) * (t.climbSpeed * dt);
            float stepLength = step.magnitude;
            if (stepLength < 1e-6f) return;

            // 1. Bajando: si los pies llegan al suelo, se suelta y camina.
            if (step.y < 0f && TryFindGroundBelow(position + step, out Vector3 ground))
            {
                SetClimbExit(ClimbExit.Ground, ground, -normal);
                return;
            }

            // 2. Algo en el camino del pecho: si es escalable (esquina interior, voladizo) pasa a esa cara; si no,
            //    se queda donde está.
            if (ClimbProbe.TrySphereCast(chest, step / stepLength, t.grabProbeRadius, stepLength, t.surfaceLayers,
                                         transform, out RaycastHit block))
            {
                if (ClimbProbe.TryAsGrip(block, t.minClimbAngle, out ClimbContact corner))
                {
                    GripAt(corner);
                    velocity = step / dt;
                }
                return;
            }

            // 3. Sigue la superficie: desde el pecho desplazado, hacia ella.
            if (ClimbProbe.TryFollowSurface(chest + step, -normal, t.grabReach, t.minClimbAngle, t.surfaceLayers,
                                            transform, out ClimbContact next))
            {
                GripAt(next);
                velocity = step / dt;
                return;
            }

            // 4. Se acabó la superficie: subiendo, intenta ponerse de pie encima; si no, se queda en el borde.
            if (move.y > 0f && TryFindTop(chest, normal, out Vector3 feet))
                SetClimbExit(ClimbExit.Top, feet, -normal);
        }

        // Cuelga el cuerpo de un punto de la superficie y guarda el agarre en su espacio local.
        void GripAt(in ClimbContact contact)
        {
            Vector3 up = ClimbUp(contact.Normal);
            Quaternion rotation = Quaternion.LookRotation(-contact.Normal, up);
            Vector3 position = contact.Point + contact.Normal * climbTuning.surfaceOffset - up * climbTuning.gripHeight;
            transform.SetPositionAndRotation(position, rotation);
            anchor = ClimbAnchor.FromWorld(contact.Surface, position, rotation);
        }

        // «Arriba» sobre la superficie: la vertical proyectada en ella; en un techo, la del propio cuerpo.
        Vector3 ClimbUp(Vector3 normal)
        {
            Vector3 up = Vector3.ProjectOnPlane(Vector3.up, normal);
            if (up.sqrMagnitude < 0.01f) up = Vector3.ProjectOnPlane(transform.up, normal);
            if (up.sqrMagnitude < 0.01f) up = Vector3.ProjectOnPlane(transform.forward, normal);
            return up.normalized;
        }

        bool TryFindGroundBelow(Vector3 feet, out Vector3 point)
        {
            point = default;
            float reach = climbTuning.climbGroundDistance;
            if (!ClimbProbe.TryRaycast(feet + Vector3.up * reach, Vector3.down, 2f * reach, climbTuning.surfaceLayers,
                                       transform, out RaycastHit hit)) return false;
            if (!ClimbProbe.IsWalkableSlope(hit.normal, body.slopeLimit)) return false;
            point = hit.point;
            return true;
        }

        // Al acabarse la superficie por arriba: busca suelo pisable al otro lado del borde con sitio para estar de pie.
        bool TryFindTop(Vector3 chest, Vector3 normal, out Vector3 feet)
        {
            feet = default;
            ClimbTuning t = climbTuning;

            Vector3 inward = Vector3.ProjectOnPlane(-normal, Vector3.up);
            if (inward.sqrMagnitude < 1e-4f) return false; // en un techo no hay «encima»
            inward.Normalize();

            Vector3 origin = chest + Vector3.up * t.mantleProbeHeight + inward * (t.surfaceOffset + t.mantleReach);
            if (!ClimbProbe.TryRaycast(origin, Vector3.down, 2f * t.mantleProbeHeight, t.surfaceLayers, transform,
                                       out RaycastHit hit)) return false;
            if (!ClimbProbe.IsWalkableSlope(hit.normal, body.slopeLimit)) return false;
            if (!ClimbProbe.HasRoomToStand(hit.point, body.height, body.radius, t.surfaceLayers, transform)) return false;

            feet = hit.point;
            return true;
        }

        void SetClimbExit(ClimbExit kind, Vector3 feet, Vector3 forward)
        {
            climbExit = kind;
            exitFeet = feet;
            exitForward = forward;
        }

        // Rotación de pie mirando hacia «forward» aplanado; si es vertical, hacia el «arriba» del cuerpo aplanado.
        Quaternion Upright(Vector3 forward)
        {
            Vector3 flat = Vector3.ProjectOnPlane(forward, Vector3.up);
            if (flat.sqrMagnitude < 1e-4f) flat = Vector3.ProjectOnPlane(transform.up, Vector3.up);
            if (flat.sqrMagnitude < 1e-4f) flat = Vector3.forward;
            return Quaternion.LookRotation(flat, Vector3.up);
        }
    }
}
