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
    /// <see cref="GripIntent"/>, que aplica el modo mantener o alternar (B6, issue #35). Desde B8 (issue #49, ADR-010)
    /// el agarre vale con cualquier ángulo, dobla esquinas exteriores y pasa por los bordes sin ponerse de pie: el
    /// escalador se pone de pie al soltar sobre algo pisable. La orientación sobre cada cara sale de
    /// <see cref="ClimbFrame"/>. Solo el dueño se mueve aquí (ADR-002); las demás copias las mueve
    /// <see cref="ClimberSync"/> (C2, issue #32).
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

        // Top: corona algo pisable que no es escalable. Ground: baja trepando a un suelo que no es escalable.
        // Stand: suelta el agarre (o se agota) con algo pisable bajo el pecho y se pone de pie.
        enum ClimbExit { None, Top, Ground, Stand }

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

        // Escalar: giro, alrededor de la normal, entre el «arriba» del cuerpo y el «arriba» del stick. Es cero salvo
        // justo después de doblar un borde con el stick inclinado: así la dirección no se invierte al pasar, por ejemplo,
        // del lomo a un costado (el cuerpo se endereza, el stick sigue llevándolo hacia abajo). Se anula al soltar el
        // stick (ADR-010).
        float moveTwist;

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

            SpawnPoint = transform.position + Vector3.right * (spawnSpacing * OwnerClientId);
            Teleport(SpawnPoint);
        }

        /// <summary>
        /// Donde apareció el escalador. Con la vida en cero reaparece aquí (provisional hasta decidir el desplomado y
        /// rescate, GDD 4.7; B7, issue #46). Solo tiene sentido en el dueño.
        /// </summary>
        public Vector3 SpawnPoint { get; private set; }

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
            moveTwist = 0f;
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
                // Solo al dejar de agarrarse en Escalar, y si este frame no corona ni baja al suelo.
                CanStandUp = climbing && climbExit == ClimbExit.None && (!grip.Wanted || breath.Exhausted) &&
                             TryFindStand(),
            };
        }

        // Busca un Climbable si el jugador quiere agarrarse y puede (también: no está agotado). Primero delante del
        // pecho (una pared); si no, bajo los pies (un suelo escalable, con cualquier ángulo desde B8, issue #49).
        bool TryFindGrip(float now)
        {
            if (!grip.Wanted || gripNeedsRelease || now < regrabAt || !breath.CanExert) return false;

            ClimbTuning t = climbTuning;
            Vector3 chest = transform.position + transform.up * t.gripHeight;
            if (ClimbProbe.TryFindGrip(chest, transform.forward, t.grabProbeRadius, t.grabReach, t.surfaceLayers,
                                       transform, out gripCandidate)) return true;
            return ClimbProbe.TryFindGripBelow(chest, t.gripHeight + t.grabProbeRadius, t.surfaceLayers, transform,
                                               out gripCandidate);
        }

        // Al soltar el agarre o agotarse: se pone de pie si bajo el pecho, a no más del largo del cuerpo, hay algo
        // pisable con sitio. Así se levanta de un suelo escalable o se suelta con los pies ya en el suelo (ADR-010).
        bool TryFindStand()
        {
            ClimbTuning t = climbTuning;
            Vector3 up = transform.up;
            Vector3 chest = transform.position + up * t.gripHeight;
            float reach = t.gripHeight + t.climbGroundDistance;
            if (!ClimbProbe.TryRaycast(chest, Vector3.down, reach, t.surfaceLayers, transform, out RaycastHit hit))
                return false;
            if (!ClimbProbe.IsWalkableSlope(hit.normal, body.slopeLimit)) return false;
            if (!ClimbProbe.HasRoomToStand(hit.point, body.height, body.radius, t.surfaceLayers, transform)) return false;

            // De pie mirando a la pared, o hacia donde iba la cabeza si estaba tumbado en un suelo o bajo un techo.
            Vector3 normal = transform.rotation * Vector3.back;
            SetClimbExit(ClimbExit.Stand, hit.point, ClimbFrame.IsSteep(normal, body.slopeLimit) ? -normal : up);
            return true;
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
                        Vector3 feet = chest - Vector3.up * climbTuning.gripHeight;
                        // Tumbado sobre un suelo escalable, los pies no pueden quedar dentro de lo que hay bajo el pecho.
                        if (ClimbProbe.TryRaycast(chest, Vector3.down, climbTuning.gripHeight, climbTuning.surfaceLayers,
                                                  transform, out RaycastHit below)) feet = below.point;
                        transform.SetPositionAndRotation(feet, Upright(transform.forward));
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
                    // Al agarrarse se orienta con lo que mira: en una pared, cabeza arriba; en un suelo, hacia delante.
                    GripAt(gripCandidate, transform.forward);
                    moveTwist = 0f;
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
        // Escalar (B4, B8): la pose sale del agarre en espacio local; el movimiento recorre la superficie en todas
        // direcciones (ADR-010).

        void TickClimb(float dt)
        {
            // La pose sale del agarre: si la superficie se movió, el escalador va con ella.
            Vector3 position = anchor.WorldPosition;
            Quaternion rotation = anchor.WorldRotation;
            transform.SetPositionAndRotation(position, rotation);
            velocity = Vector3.zero;

            Vector2 move = input.Move;
            if (move.sqrMagnitude <= MoveEpsilonSqr)
            {
                moveTwist = 0f; // stick suelto: «arriba» vuelve a ser el del cuerpo
                return;         // colgar quieto
            }

            ClimbTuning t = climbTuning;
            Vector3 normal = rotation * Vector3.back; // la cara agarrada mira hacia el escalador
            Vector3 bodyUp = rotation * Vector3.up;
            Vector3 moveUp = Quaternion.AngleAxis(moveTwist, normal) * bodyUp;
            Vector3 moveRight = ClimbFrame.Right(normal, moveUp);
            bool steep = ClimbFrame.IsSteep(normal, body.slopeLimit);
            Vector3 chest = position + bodyUp * t.gripHeight;
            Vector3 step = (moveRight * move.x + moveUp * move.y) * (t.climbSpeed * dt);
            float stepLength = step.magnitude;
            if (stepLength < 1e-6f) return;
            Vector3 stepDirection = step / stepLength;

            // 1. Bajando por una pared hasta que los pies tocan suelo pisable: si no es escalable, se suelta y camina;
            //    si lo es, se queda con los pies apoyados (para ponerse de pie, se suelta). En un suelo o un techo no
            //    cuenta: ahí los pies no van por debajo.
            if (steep && step.y < 0f && TryFindGroundBelow(position + step, out RaycastHit ground))
            {
                if (!ClimbProbe.TryAsGrip(ground, out _)) SetClimbExit(ClimbExit.Ground, ground.point, -normal);
                return;
            }

            // 2. Algo en el camino del pecho: si es escalable (esquina interior, voladizo, techo, suelo) pasa a esa
            //    cara; si no, se queda donde está.
            if (ClimbProbe.TrySphereCast(chest, stepDirection, t.grabProbeRadius, stepLength, t.surfaceLayers,
                                         transform, out RaycastHit block))
            {
                if (ClimbProbe.TryAsGrip(block, out ClimbContact corner))
                {
                    MoveGripTo(corner, normal, bodyUp, moveUp);
                    velocity = step / dt;
                }
                return;
            }

            // 3. Sigue la superficie: desde el pecho desplazado, hacia ella.
            if (ClimbProbe.TryFollowSurface(chest + step, -normal, t.grabReach, t.surfaceLayers, transform,
                                            out ClimbContact next))
            {
                MoveGripTo(next, normal, bodyUp, moveUp);
                velocity = step / dt;
                return;
            }

            // 4. Se acabó la cara: dobla la esquina exterior hacia la cara siguiente sin soltarse (rodear un costado,
            //    pasar por encima al lomo, bajar por el otro lado).
            if (ClimbProbe.TryWrapOuterCorner(chest, stepDirection, stepLength, normal, t.surfaceOffset, t.grabReach,
                                              t.surfaceLayers, transform, out ClimbContact around))
            {
                MoveGripTo(around, normal, bodyUp, moveUp);
                velocity = step / dt;
                return;
            }

            // 5. La cara siguiente no es escalable: subiendo, se pone de pie encima si es pisable; si no, se queda en el
            //    borde.
            if (step.y > 0f && TryFindTop(chest, normal, out Vector3 feet))
                SetClimbExit(ClimbExit.Top, feet, -normal);
        }

        // Cuelga el cuerpo de un punto de la superficie y guarda el agarre en su espacio local. «carriedUp» es la
        // orientación con que se llega; en una pared manda la vertical (ClimbFrame.BodyUp).
        void GripAt(in ClimbContact contact, Vector3 carriedUp)
        {
            Vector3 normal = contact.Normal;
            Vector3 up = ClimbFrame.BodyUp(normal, carriedUp, transform.forward, body.slopeLimit);
            Quaternion rotation = Quaternion.LookRotation(-normal, up);
            Vector3 position = contact.Point + normal * climbTuning.surfaceOffset - up * climbTuning.gripHeight;
            transform.SetPositionAndRotation(position, rotation);
            anchor = ClimbAnchor.FromWorld(contact.Surface, position, rotation);
        }

        // Pasa el agarre a otro punto o a otra cara trasladando por el borde la orientación del cuerpo y la del stick,
        // para que mantener la misma dirección siga llevando al mismo sitio (ADR-010).
        void MoveGripTo(in ClimbContact contact, Vector3 fromNormal, Vector3 bodyUp, Vector3 moveUp)
        {
            GripAt(contact, ClimbFrame.Transport(bodyUp, fromNormal, contact.Normal));

            Vector3 carriedMove = ClimbFrame.Transport(moveUp, fromNormal, contact.Normal);
            moveTwist = carriedMove == Vector3.zero ? 0f : Vector3.SignedAngle(transform.up, carriedMove, contact.Normal);
        }

        bool TryFindGroundBelow(Vector3 feet, out RaycastHit hit)
        {
            float reach = climbTuning.climbGroundDistance;
            if (!ClimbProbe.TryRaycast(feet + Vector3.up * reach, Vector3.down, 2f * reach, climbTuning.surfaceLayers,
                                       transform, out hit)) return false;
            return ClimbProbe.IsWalkableSlope(hit.normal, body.slopeLimit);
        }

        // Al acabarse la superficie por arriba sin cara escalable siguiente: busca suelo pisable al otro lado del borde
        // con sitio para estar de pie.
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
