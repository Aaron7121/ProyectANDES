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
    /// <see cref="PressIntent"/>, que aplica el modo mantener o alternar (B6, issue #35). Desde B8 (issue #49, ADR-010)
    /// el agarre vale con cualquier ángulo, dobla esquinas exteriores y pasa por los bordes sin ponerse de pie: el
    /// escalador se pone de pie al soltar sobre algo pisable. La orientación sobre cada cara sale de
    /// <see cref="ClimbFrame"/>. Correr (B10, issue #45) sube la velocidad al caminar y gasta aliento. El salto en la
    /// pared (B9, issue #44; ADR-014) lanza al escalador por la superficie, en su espacio local: saltar con el stick
    /// inclinado carga el salto (<see cref="WallJumpCharge"/>), quieto donde está, y sale al soltar, sin terminar la
    /// escalada. Con el stick hacia abajo, en una pared, el salto sale hacia atrás y se separa de ella
    /// (<see cref="BackJump"/>). En la Sacudida del coloso (S3 · B4, issue #70; ADR-020), quien está de pie sobre él
    /// puede resbalar y quien está agarrado aguanta sin trepar ni saltar, gastando aliento más rápido: la etapa la da la
    /// superficie (<see cref="IClimbSurface.Shake"/>) y la regla la aplica aquí cada dueño. Solo el dueño se mueve aquí
    /// (ADR-002); las demás copias las mueve <see cref="ClimberSync"/> (C2, issue #32). El salto desde el suelo es
    /// variable (ADR-024): soltar saltar mientras sube lo recorta (<see cref="JumpCut"/>).
    /// </summary>
    [RequireComponent(typeof(CharacterController), typeof(ClimberInput))]
    public partial class ClimberMotor : NetworkBehaviour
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
        ImpactPush impactPush;
        float groundedAt = float.NegativeInfinity;
        float jumpPressedAt = float.NegativeInfinity;
        float jumpReadyAt = float.NegativeInfinity;
        bool recoveringOnLanding;
        bool onWalkableGround;
        Vector3 groundNormal = Vector3.up;

        // Salto variable (ADR-024): el salto desde el suelo aún sube y se puede recortar al soltar saltar. La subida
        // heredada de lo que se pisaba no se recorta: solo la del salto.
        bool jumpCuttable;
        float jumpBaseRise;

        // Correr (B10): la intención (mantener o alternar), si corrió en el último frame y si salió al aire corriendo.
        readonly PressIntent sprint = new();
        bool sprinting;
        bool airSprint;
        bool runJump; // el salto salió corriendo: en el aire llega a la velocidad del salto con carrera

        // Agarre: la intención (mantener o alternar) y, en Escalar, dónde.
        readonly PressIntent grip = new();
        ClimbAnchor anchor;
        ClimbContact gripCandidate;
        BasePoint recentGrip;
        Collider recentCollider;
        float gripSeenAt;
        float recentReach;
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

        // Salto en la pared (B9). Carga: el botón de saltar mientras escala y la última inclinación del stick.
        readonly WallJumpCharge charge = new();
        Vector2 aim;
        bool chargeReleased; // la carga se soltó en este frame
        bool dropRequested;  // se pulsó saltar sin dirección: soltarse
        float jumpDistance;  // con qué sale el salto que se acaba de soltar
        float jumpCost;
        float jumpCharge;    // carga que se paga (0 a 1)
        bool jumpBack;       // el salto que se acaba de soltar es hacia atrás (stick hacia abajo en una pared)

        // Salto hacia atrás: velocidad horizontal que se conserva en el aire hasta que el jugador dirige la caída.
        float airLaunchSpeed;

        // Salto en la pared: el vuelo. La dirección va relativa al cuerpo, que no gira mientras dura.
        readonly WallJumpFlight flight = new();
        Vector3 flightDirection;
        bool flightEnded;
        bool flightLanded;

        // Con curva (WallJumpArc): el salto entero y lo recorrido, también en ejes del cuerpo.
        Vector3 flightAlong, flightUp, flightPath;
        float flightLeft;     // segundos que le quedaban al perder la pared: hasta entonces no se vuelve a agarrar
        float flightShelf;    // altura en el mundo de la repisa que hay al acabarse la pared por arriba; infinito = no hay
        float shelfHeight = float.PositiveInfinity; // en el aire por encima de ella no se agarra: caerá de pie
        bool leapingBack;     // en el aire tras un salto hacia atrás: sigue dando la espalda a la pared de la que salió
        float backTime;       // segundos que lleva preparándolo, girándose incluido
        bool backReleased;    // ya soltó el botón, pero aún se está girando

        Breath breath;

        // Sacudida del coloso (S3 · B4): la de la base al empezar el frame, y si aguanta agarrado a algo que se sacude.
        SurfaceShake baseShake;
        float climbHeldUntil;
        bool bracing;
        ImpactPush slip;
        Vector3 edgeVelocity; // movimiento del apoyo en el último paso antes de cruzar el borde

        // Sobre algo que se mueve (S2-3, issue #50; ADR-008 y ADR-015). La base de este frame (lo agarrado, o lo que pisa
        // de pie) y dónde estaba en ella; en el siguiente, lo que la base lo movió: arrastre de pie y velocidad heredada.
        BasePoint basePoint;
        Vector3 baseVelocity;    // del punto de la base donde estaba, en el último frame (m/s)
        Vector3 baseCarry;       // desplazamiento de la base que el próximo Move de pie debe sumar
        IClimbSurface groundSurface; // lo escalable que tocó por debajo el último Move (null = suelo sin Climbable)
        bool steepGround;        // el último Move tocó por debajo algo más empinado que lo pisable
        Vector3 steepNormal;
        Vector3 airCarry;        // velocidad horizontal heredada de la base, que se conserva en el aire
        readonly Collider[] overlaps = new Collider[16]; // para sacarlo de lo que lo atraviesa (Depenetration)

        /// <summary>Estado actual. Empieza en Caer y pasa a Caminar al tocar el suelo.</summary>
        public ClimberState State { get; private set; } = ClimberState.Fall;

        /// <summary>Se dispara al cambiar de estado, con (anterior, nuevo). Solo en el dueño.</summary>
        public event Action<ClimberState, ClimberState> StateChanged;

        /// <summary>
        /// Velocidad actual en m/s, en espacio de mundo. Al Escalar es la de trepar (cero si cuelga quieto) y en el
        /// salto en la pared la del vuelo, sin contar lo que mueva la superficie. Solo tiene sentido en el dueño.
        /// </summary>
        public Vector3 Velocity => velocity;

        /// <summary>True si corrió en el último frame (B10, issue #45). Solo tiene sentido en el dueño.</summary>
        public bool Sprinting => sprinting;

        /// <summary>
        /// Fracción del aliento máximo (0 a 1) que costaría el salto en la pared si la carga se soltara ahora, o 0 si
        /// no se está cargando o no alcanzaría para saltar (B9, issue #44). Para el indicador; solo en el dueño.
        /// </summary>
        public float WallJumpChargeCost
        {
            get
            {
                if (!charge.Charging || climbTuning == null) return 0f;
                WallJumpRates rates = climbTuning.WallJumpRates;
                float max = breath.Rates.Max;
                if (max <= 0f || !breath.CanExert) return 0f;
                return rates.TryAfford(UsefulCharge(rates), breath.Current, max, out float affordable)
                    ? rates.CostFor(affordable, max) / max
                    : 0f;
            }
        }

        // La carga que sirve de algo: apuntando hacia arriba, la que llega al tope de altura.
        float UsefulCharge(in WallJumpRates rates) => rates.ChargeWithin(rates.ChargeAfter(charge.Seconds), MaxLeap());

        // Metros de salto hacia donde apunta sin pasar de wallJumpMaxRise.
        float MaxLeap()
        {
            if (climbTuning.wallJumpMaxRise <= 0f || !anchor.IsValid || AimsBack) return float.PositiveInfinity;
            float rise = LeapDirection().y;
            return rise > 0.01f ? climbTuning.wallJumpMaxRise / rise : float.PositiveInfinity;
        }

        // Hacia dónde apunta el salto por la superficie, en el mundo.
        Vector3 LeapDirection()
        {
            Quaternion rotation = anchor.WorldRotation;
            Vector3 normal = rotation * Vector3.back;
            Vector3 moveUp = Quaternion.AngleAxis(moveTwist, normal) * (rotation * Vector3.up);
            return (ClimbFrame.Right(normal, moveUp) * aim.x + moveUp * aim.y).normalized;
        }

        /// <summary>Quieto y de espaldas a la pared, preparando un salto hacia atrás. Solo en el dueño.</summary>
        public bool ChargingBack => State == ClimberState.Climb && (charge.Charging || backReleased) && StaysToJumpBack;

        bool StaysToJumpBack => climbTuning != null && climbTuning.backJumpStays && anchor.IsValid && AimsBack;

        // Hacia abajo en una pared o un voladizo. En un suelo o un techo no hay «atrás».
        bool AimsBack => ClimbFrame.IsSteep(anchor.WorldRotation * Vector3.back, body.slopeLimit) &&
                         BackJump.IsAimedBack(aim.x, aim.y, climbTuning.backJumpAimAngle);

        /// <summary>Hacia dónde va el salto en la pared, en ejes del cuerpo (x = derecha, y = arriba). Solo en el dueño.</summary>
        public Vector2 WallJumpAim => flightDirection;

        /// <summary>
        /// Carga (0 a 1) del salto en la pared que se está preparando y hacia dónde apunta el stick (x = derecha, y =
        /// arriba, respecto al cuerpo). 0 si no carga. Para la pose; solo en el dueño.
        /// </summary>
        public float WallJumpCharge01(out Vector2 direction)
        {
            direction = aim;
            return (charge.Charging || backReleased) && climbTuning != null ? climbTuning.WallJumpRates.ChargeAfter(charge.Seconds) : 0f;
        }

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

        /// <summary>Ajuste de caminar, correr y caer (lo usa el banco de medición para los topes de velocidad).</summary>
        public MovementTuning Tuning => tuning;

        /// <summary>
        /// Veces que perdió el agarre sin pedirlo desde que apareció (<see cref="ClimberTransitions.IsGripLoss"/>; banco de
        /// medición del S2, issue #55). Solo cuenta en el dueño.
        /// </summary>
        public int GripLossCount { get; private set; }

        /// <summary>
        /// Base del último frame: la superficie agarrada (Escalar, Salto en la pared) o lo escalable que pisa (Caminar,
        /// Descansar); null = mundo (S2-3, issue #50). Solo en el dueño.
        /// </summary>
        public IClimbSurface CurrentBase => basePoint.IsSet ? basePoint.Surface : null;

        /// <summary>De pie (Caminar o Descansar) sobre algo escalable: la base que replica ClimberSync. Null = mundo.</summary>
        public IClimbSurface StandingSurface =>
            State is ClimberState.Walk or ClimberState.Rest && basePoint.IsSet ? basePoint.Surface : null;

        /// <summary>Lo escalable que tocó por debajo el último movimiento (al aterrizar, dónde aterrizó).</summary>
        public IClimbSurface GroundSurface => groundSurface.IsUsable() ? groundSurface : null;

        /// <summary>Velocidad, en m/s, a la que la base movía el punto donde estaba en el último frame.</summary>
        public Vector3 BaseVelocity => baseVelocity;

        /// <summary>
        /// Sacudida de la base (lo agarrado o lo que pisa) en este frame (S3 · B4, issue #70): aviso o en plena Sacudida.
        /// Solo en el dueño.
        /// </summary>
        public SurfaceShake BaseShake => baseShake;

        /// <summary>
        /// Agarrado a algo en plena Sacudida: aguanta sin trepar ni saltar y gasta aliento más rápido (S3 · B4). Solo en
        /// el dueño.
        /// </summary>
        public bool Bracing => bracing;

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
                body.slopeLimit = tuning.ControllerSlopeLimit;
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
            FollowBase(dt);

            // Sacudida (S3 · B4): la etapa de la base, que ya está en su pose de este frame (el coloso va antes).
            baseShake = basePoint.IsSet && basePoint.Surface.IsUsable() ? basePoint.Surface.Shake : SurfaceShake.None;
            bracing = State == ClimberState.Climb && baseShake == SurfaceShake.Shaking;
            TickPull(dt, now);

            // Sujeto a una superficie, saltar es soltarse o saltar por ella: no se guarda para el salto desde el suelo.
            if (input.JumpPressedThisFrame && !ClimberTransitions.IsAttached(State) && now >= jumpReadyAt)
                jumpPressedAt = now;
            grip.Tick(input.GripMode, input.GrabHeld, input.GrabPressedThisFrame);
            if (!grip.Wanted) gripNeedsRelease = false;
            sprint.Tick(input.SprintMode, input.SprintHeld, input.SprintPressedThisFrame);
            if (!breath.CanExert) sprint.Cancel(); // agotado, correr en modo alternar se apaga
            TickWallJumpCharge(dt);

            // Colgado de la cuerda de un ancla (S4 · B5, issue #88): su propio paso, fuera de las transiciones normales.
            if (State == ClimberState.Hang)
            {
                TickHang(dt, now);
                Depenetrate();
                RememberBase();
                return;
            }

            ClimberSignals signals = Sense(now);
            ClimberState next = ClimberTransitions.Next(State, signals);
            if (ClimberTransitions.IsGripLoss(State, next, signals)) GripLossCount++;
            if (next != State) ChangeState(next, signals.Jump, signals.BackJump, now);
            else if (State == ClimberState.Fall && signals.Jump) Jump(); // salto en el tiempo coyote

            // Después del cambio de estado: ChangeState necesita saber si corría en el frame anterior.
            sprinting = ClimberTransitions.IsSprinting(State, sprint.Wanted, signals.HasMoveInput, onWalkableGround,
                                                       breath.CanExert);
            switch (State)
            {
                case ClimberState.Walk:
                    TickGround(WishDirection(input.Move), sprinting ? tuning.sprintSpeed : tuning.walkSpeed, dt, now);
                    break;
                case ClimberState.Rest: TickGround(Vector3.zero, tuning.walkSpeed, dt, now); break;
                case ClimberState.Fall: TickFall(dt, now); break;
                case ClimberState.Climb: TickClimbOnRope(dt); break;
                case ClimberState.WallJump: TickWallJump(dt); break;
                case ClimberState.Mantle: TickMantle(dt); break;
            }
            KeepOnRope(now); // atado: no se aleja del ancla más que la cuerda, y al caer se queda colgado
            Depenetrate();
            RememberBase();

            // Aliento: según cómo terminó el movimiento de este frame. Se relee el ajuste por si cambia en juego.
            breath.Rates = climbTuning.BreathRates;
            breath.Tick(Breath.UseFor(State, velocity.sqrMagnitude > 0f, onWalkableGround, sprinting,
                                      bracing && State == ClimberState.Climb), dt);
        }

        // Si el aviso de red llega después de agarrarse o de subir al coloso, se respeta la nueva base.
        internal void ApplyImpact(Vector3 speed)
        {
            if (!IsOwner || tuning == null || State == ClimberState.Hang || ClimberTransitions.RidesSurface(State) ||
                StandingSurface != null) return;
            impactPush.Start(speed, tuning.impactPushSeconds);
        }

        // Empujón de un esbirro del cuerpo (GDD 4.4): suelta el agarre aunque esté escalando, lanza al escalador con el
        // impulso (horizontal y hacia arriba) y bloquea el reagarre unos segundos. No hace daño: si la caída es alta, la
        // mide ClimberLife y la paga con LifeTuning. Si ya estaba desenganchado (aviso de red tarde), solo lo empuja.
        internal void ApplyDetachPush(Vector3 speed, float regrabBlockSeconds)
        {
            if (!IsOwner || tuning == null || State == ClimberState.Hang) return;
            float now = Time.time;

            if (ClimberTransitions.RidesSurface(State))
            {
                bool wasClimbing = State == ClimberState.Climb;
                anchor = default;
                moveTwist = 0f;
                charge.Cancel();
                dropRequested = false;
                chargeReleased = false;
                grip.Cancel();
                climbExit = ClimbExit.None;
                onWalkableGround = false;
                steepGround = false;
                groundedAt = float.NegativeInfinity;
                jumpPressedAt = float.NegativeInfinity;
                jumpCuttable = false;
                airSprint = false;
                airLaunchSpeed = 0f;
                recoveringOnLanding = false;
                flightEnded = false;
                flightLanded = false;
                if (wasClimbing) gripNeedsRelease = false;
                body.enabled = true;
                transform.rotation = Upright(transform.forward);
                velocity = Vector3.zero;
                SetState(ClimberState.Fall);
                InheritBaseVelocity();
            }

            impactPush.Start(new Vector3(speed.x, 0f, speed.z), tuning.impactPushSeconds);
            if (speed.y > 0f) velocity.y = Mathf.Max(velocity.y, speed.y);
            regrabAt = Mathf.Max(regrabAt, now + Mathf.Max(0f, regrabBlockSeconds));
        }

        /// <summary>Coloca al personaje de pie y cayendo, sin agarre. Sin pasar por el CharacterController, que si no
        /// deshace el cambio.</summary>
        public void Teleport(Vector3 position)
        {
            input.UnlockActions();
            body.enabled = false;
            transform.SetPositionAndRotation(position, Upright(transform.forward));
            body.enabled = true;
            velocity = Vector3.zero;
            impactPush = default;
            slip = default;
            edgeVelocity = Vector3.zero;
            anchor = default;
            climbExit = ClimbExit.None;
            onWalkableGround = false;
            moveTwist = 0f;
            grip.Cancel();
            recentGrip = default;
            sprint.Cancel();
            sprinting = false;
            airSprint = false;
            airLaunchSpeed = 0f;
            leapingBack = false;
            shelfHeight = float.PositiveInfinity;
            charge.Cancel();
            flightEnded = false;
            flightLanded = false;
            basePoint = default;
            baseVelocity = Vector3.zero;
            baseCarry = Vector3.zero;
            airCarry = Vector3.zero;
            groundedAt = jumpPressedAt = jumpReadyAt = regrabAt = float.NegativeInfinity;
            recoveringOnLanding = steepGround = gripNeedsRelease = jumpCuttable = false;
            groundNormal = Vector3.up;
            groundSurface = null;
            baseShake = SurfaceShake.None;
            bracing = false;
            ForgetTether(); // al reaparecer o reiniciar no se lo lleva la cuerda que tenía
            SetState(ClimberState.Fall);
            TeleportCount = (byte)(TeleportCount == byte.MaxValue ? 1 : TeleportCount + 1);
        }

        // ---------------------------------------------------------------------------------------------------------
        // Decisión: qué ve el escalador este frame. Solo se calcula lo que el estado actual puede usar.

        ClimberSignals Sense(float now)
        {
            bool climbing = State == ClimberState.Climb;
            bool attached = ClimberTransitions.RidesSurface(State);
            bool jumpBuffered = now >= jumpReadyAt && now - jumpPressedAt <= tuning.jumpBufferTime;
            bool groundedRecently = now - groundedAt <= tuning.coyoteTime;
            bool launched = climbing && chargeReleased && TryPrepareWallJump();

            // Solo al dejar de agarrarse en Escalar, y si este frame no corona ni baja al suelo.
            bool canStand = climbing && climbExit == ClimbExit.None && (!grip.Wanted || breath.Exhausted) && TryFindStand();

            return new ClimberSignals
            {
                Jump = climbing ? dropRequested : !attached && jumpBuffered && groundedRecently,
                Grounded = body.enabled && body.isGrounded,
                OnWalkableGround = onWalkableGround,
                Rising = velocity.y > 0f,
                GripHeld = grip.Wanted,
                GripReachable = !attached && TryFindGrip(now),
                HasMoveInput = input.Move.sqrMagnitude > MoveEpsilonSqr,
                AnchorValid = anchor.IsValid,
                ReachedTop = climbExit == ClimbExit.Top,
                ReachedGround = climbExit == ClimbExit.Ground,
                OutOfBreath = breath.Exhausted,
                CanStandUp = canStand,
                StandTakesTime = climbing && ExitTakesTime(),
                LedgeAhead = TryFindLedgeAhead(now),
                MantleEnded = MantleEnds,
                WallJump = launched && !jumpBack,
                BackJump = launched && jumpBack,
                WallJumpEnded = flightEnded,
                WallJumpLanded = flightLanded,
                Bracing = bracing,
            };
        }

        // Salto en la pared (B9, issue #44): lee el botón de saltar mientras escala. Sin dirección, una pulsación suelta
        // al escalador, como siempre. Con dirección empieza la carga si el aliento alcanza para el salto corto; la
        // carga se queda con la última inclinación del stick y sale al soltar el botón (o con otro toque, en alternar).
        // Mientras carga se queda quieto o, sin ClimbTuning.chargeStays, sigue trepando (ver TickClimb). Aferrándose durante la
        // Sacudida (S3 · B4) no se carga ni se suelta con el botón de saltar.
        void TickWallJumpCharge(float dt)
        {
            chargeReleased = false;
            dropRequested = false;
            if (State != ClimberState.Climb || bracing)
            {
                charge.Cancel();
                backReleased = false;
                backTime = 0f;
                return;
            }
            if (backReleased)
            {
                // Soltó antes de terminar de girarse: salta en cuanto acaba.
                backTime += dt;
                if (backTime < climbTuning.backJumpTurnSeconds) return;
                backReleased = false;
                chargeReleased = true;
                return;
            }

            Vector2 move = input.Move;
            bool aiming = move.sqrMagnitude > MoveEpsilonSqr;
            bool pressed = input.JumpPressedThisFrame;
            bool wasCharging = charge.Charging;

            WallJumpRates rates = climbTuning.WallJumpRates;
            bool canStart = aiming && Time.time >= jumpReadyAt && breath.CanPay(rates.CostFor(0f, breath.Rates.Max));
            chargeReleased = charge.Tick(input.JumpChargeMode, input.JumpHeld, pressed, canStart, dt);
            if (aiming && (charge.Charging || chargeReleased)) aim = move;
            backTime = (charge.Charging || chargeReleased) && StaysToJumpBack ? backTime + dt : 0f;
            if (chargeReleased && backTime > 0f && backTime < climbTuning.backJumpTurnSeconds)
            {
                chargeReleased = false;
                backReleased = true;
            }

            // Una pulsación que ni empieza ni suelta una carga, y sin dirección: soltarse.
            dropRequested = pressed && !aiming && !wasCharging;
        }

        // Al soltar la carga: con qué sale el salto. Con lo que se cargó o, si el aliento no alcanza, con la carga que
        // puede pagar; si no alcanza ni para el salto corto, no salta (GDD 4.1).
        bool TryPrepareWallJump()
        {
            if (aim.sqrMagnitude <= MoveEpsilonSqr || !breath.CanExert) return false;

            WallJumpRates rates = climbTuning.WallJumpRates;
            float max = breath.Rates.Max;
            if (!rates.TryAfford(UsefulCharge(rates), breath.Current, max, out float affordable))
                return false;

            jumpDistance = Mathf.Min(rates.DistanceFor(affordable), MaxLeap());
            jumpCost = Mathf.Min(rates.CostFor(affordable, max), breath.Current); // que el redondeo no impida pagar
            jumpCharge = affordable;

            // Hacia abajo en una pared o un voladizo: sale hacia atrás (decidido por Joel el 12 nov 2026). En un suelo
            // o un techo no hay «atrás»: el stick hacia abajo salta por la superficie, como las demás direcciones.
            jumpBack = AimsBack;
            return jumpBack || jumpDistance > 0f;
        }

        // Guarda el contacto incluso antes de pulsar. El recuerdo se mueve con la parte del coloso, caduca
        // y nunca se renueva a sí mismo. La intención de agarre sigue siendo obligatoria.
        bool TryFindGrip(float now)
        {
            ClimbTuning t = climbTuning;
            if (gripNeedsRelease || now < regrabAt || !breath.CanExert || (!grip.Wanted && t.grabGraceTime <= 0f))
            {
                recentGrip = default;
                return false;
            }
            Vector3 chest = transform.position + transform.up * t.gripHeight;
            if (State == ClimberState.Fall && chest.y > shelfHeight)
            {
                recentGrip = default;
                return false;
            }
            // Sin pulsar basta confirmar el contacto visible anterior dentro de su alcance normal.
            float reach = t.grabReach + t.grabAssist;
            if (!grip.Wanted && recentReach <= reach &&
                ClimbProbe.TryRecoverGrip(chest, recentGrip, recentCollider, reach, t.surfaceLayers, transform, out _))
            {
                gripSeenAt = now;
                return false;
            }
            bool found = ClimbProbe.TryFindGripAround(chest, transform.forward, t.grabProbeRadius, reach,
                                                      t.surfaceLayers, transform, out gripCandidate);
            if (!found && State == ClimberState.Hang)
            {
                reach += Mathf.Max(0f, body.height - t.gripHeight);
                found = ClimbProbe.TryFindGrip(chest, Vector3.up, t.grabProbeRadius, reach, t.surfaceLayers,
                                               transform, out gripCandidate);
            }
            if (!found)
            {
                reach = t.gripHeight + t.grabProbeRadius;
                found = ClimbProbe.TryFindGripBelow(chest, reach, t.surfaceLayers, transform, out gripCandidate);
            }
            if (found)
            {
                recentGrip = BasePoint.On(gripCandidate.Surface, gripCandidate.Point);
                recentCollider = gripCandidate.Collider;
                recentReach = reach;
                gripSeenAt = now;
                return grip.Wanted;
            }
            return grip.Wanted && now - gripSeenAt <= t.grabGraceTime &&
                   ClimbProbe.TryRecoverGrip(chest, recentGrip, recentCollider, recentReach + t.grabAssist,
                                             t.surfaceLayers, transform, out gripCandidate);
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

        void ChangeState(ClimberState next, bool jumped, bool jumpedBack, float now)
        {
            ClimberState previous = State;
            airLaunchSpeed = 0f; // el impulso del salto hacia atrás solo dura su caída
            leapingBack = false;
            bool ontoShelf = shelfHeight < float.PositiveInfinity;
            shelfHeight = float.PositiveInfinity;
            runJump = false;     // el del salto con carrera, igual
            airCarry = Vector3.zero; // la velocidad heredada de una base, igual
            bool wasAttached = ClimberTransitions.RidesSurface(previous);
            bool attached = ClimberTransitions.RidesSurface(next);

            // Fin de la escalada, por la causa que sea: en modo alternar el agarre se apaga (B6, issue #35). El salto
            // en la pared no la termina (B9, issue #44); fallarlo y caer, sí.
            if (ClimberTransitions.IsAttached(previous) && !ClimberTransitions.IsAttached(next)) grip.Cancel();
            // Correr en modo alternar se apaga al pararse o al agarrarse (B10, issue #45).
            if (next is ClimberState.Rest or ClimberState.Climb) sprint.Cancel();
            bool turned = (jumpedBack && climbTuning.backJumpStays) || ChargingBack; // de espaldas a la pared
            charge.Cancel(); // la carga solo vive mientras escala; si sale un salto, ya está preparado
            backReleased = false;
            backTime = 0f;

            switch (next)
            {
                case ClimberState.Walk:
                    if (previous == ClimberState.Climb)
                    {
                        transform.SetPositionAndRotation(exitFeet, Upright(exitForward));
                        velocity = Vector3.zero;
                        if (climbExit == ClimbExit.Ground) gripNeedsRelease = true; // no volver a agarrarse en el acto
                    }
                    else if (previous == ClimberState.Mantle) FinishMantle(now);
                    else if (ontoShelf) gripNeedsRelease = true; // llegó a la cima de un salto: se queda de pie
                    if (onWalkableGround) groundedAt = now;
                    break;

                case ClimberState.Mantle:
                    StartMantle();
                    break;

                case ClimberState.Fall:
                    jumpCuttable = false; // Jump() lo enciende si este cambio es un salto desde el suelo
                    if (wasAttached)
                    {
                        // Se endereza girando sobre el pecho, no sobre los pies: en un voladizo, girar sobre los pies
                        // metería la cabeza en la pared.
                        Vector3 wallNormal = -transform.forward;
                        Vector3 chest = transform.position + transform.up * climbTuning.gripHeight;
                        Vector3 feet = chest - Vector3.up * climbTuning.gripHeight;
                        // Tumbado sobre un suelo escalable, los pies no pueden quedar dentro de lo que hay bajo el pecho.
                        if (ClimbProbe.TryRaycast(chest, Vector3.down, climbTuning.gripHeight, climbTuning.surfaceLayers,
                                                  transform, out RaycastHit below)) feet = below.point;
                        // De espaldas a la pared, lo que antes era saltar hacia atrás sale de frente.
                        transform.SetPositionAndRotation(feet,
                            Upright(turned ? wallNormal : ClimbFrame.ReleaseForward(wallNormal, transform.up, body.slopeLimit)));
                        // Tras un salto en la pared que no se agarró cae desde parado y puede agarrarse en cuanto
                        // encuentre algo; al soltarse espera regrabDelay para no engancharse en el acto.
                        bool released = previous == ClimberState.Climb;
                        Vector3 leap = velocity;
                        velocity = released && jumped ? wallNormal * climbTuning.releasePushSpeed : Vector3.zero;
                        if (previous == ClimberState.WallJump && climbTuning.wallJumpArc > 0f)
                        {
                            // Se acabó la pared: la curva sigue en el aire con lo que llevaba.
                            velocity = leap;
                            airLaunchSpeed = new Vector2(leap.x, leap.z).magnitude;
                            shelfHeight = flightShelf;
                            if (flightShelf == float.PositiveInfinity) regrabAt = now + flightLeft;
                        }
                        if (released && jumpedBack)
                        {
                            velocity = LaunchBack(wallNormal);
                            leapingBack = climbTuning.backJumpStays;
                            recoveringOnLanding = true;
                        }
                        jumpPressedAt = float.NegativeInfinity;
                        if (released) regrabAt = now + climbTuning.regrabDelay;
                        airSprint = false;
                    }
                    else
                    {
                        airSprint = sprinting; // saltar o salir de un borde corriendo conserva la velocidad en el aire
                        if (jumped) Jump();
                        else velocity.y = 0f;
                    }
                    // Al salir de un borde RememberBase ya no tiene apoyo. Conservar la inercia una sola vez.
                    if (!wasAttached && !basePoint.IsSet) baseVelocity = edgeVelocity;
                    InheritBaseVelocity();
                    if (!wasAttached) airCarry += slip.Velocity;
                    break;

                case ClimberState.Climb:
                    recentGrip = default;
                    climbHeldUntil = 0f;
                    if (previous == ClimberState.WallJump || recoveringOnLanding)
                        jumpReadyAt = now + tuning.jumpRecovery;
                    recoveringOnLanding = steepGround = onWalkableGround = false;
                    groundedAt = float.NegativeInfinity;
                    // Tras un salto en la pared ya está agarrado: el vuelo dejó el agarre puesto al terminar.
                    if (previous != ClimberState.WallJump)
                    {
                        // Al agarrarse se orienta con lo que mira: en una pared, cabeza arriba; en un suelo, hacia
                        // delante.
                        GripAt(gripCandidate, transform.forward);
                        // Bajo un techo la tecla que ya llevaba pulsada sigue llevándole a donde iba, hasta que la suelte
                        // (Joel, 25 dic 2026): si no, llegar corriendo hacia la cámara le haría retroceder.
                        Vector3 face = -transform.forward;
                        moveTwist = ClimbFrame.IsRoof(face, body.slopeLimit)
                            ? ClimbFrame.StickTwist(face, transform.up, input.Move, WishDirection(input.Move)) : 0f;
                    }
                    velocity = Vector3.zero;
                    jumpPressedAt = float.NegativeInfinity;
                    break;

                case ClimberState.WallJump:
                    StartWallJump();
                    break;

                case ClimberState.Rest:
                    break; // Caminar sin entrada: el CharacterController sigue encendido (ADR-008)
            }

            if (!attached) anchor = default;
            climbExit = ClimbExit.None;
            body.enabled = !attached;
            SetState(next);
        }

        void Jump()
        {
            recoveringOnLanding = true;
            velocity.y = Mathf.Sqrt(2f * tuning.gravity * tuning.jumpHeight);
            jumpPressedAt = float.NegativeInfinity;
            groundedAt = float.NegativeInfinity;
            jumpCuttable = true;
            jumpBaseRise = 0f; // InheritBaseVelocity la pone si sale de algo que sube
            if (!airSprint) return;
            // Salto con carrera (pedido por Joel el 21 dic 2026): sale con un impulso extra hacia donde corre, en proporción
            // a lo rápido que iba, así que la misma altura llega más lejos.
            runJump = true;
            velocity += tuning.RunJumpBoost(new Vector3(velocity.x, 0f, velocity.z));
        }

        void SetState(ClimberState next)
        {
            if (next == State) return;
            if (ClimberTransitions.RidesSurface(next) || next == ClimberState.Hang) impactPush = default;
            if (next is not (ClimberState.Walk or ClimberState.Rest))
            {
                input.UnlockActions();
                slip = default;
                edgeVelocity = Vector3.zero;
            }
            if (next != ClimberState.Fall) jumpCuttable = false;
            ClimberState previous = State;
            State = next;
            if (logStateChanges) Debug.Log($"[{nameof(ClimberMotor)} {OwnerClientId}] {previous} → {next}", this);
            StateChanged?.Invoke(previous, next);
        }

        // ---------------------------------------------------------------------------------------------------------
        // Caminar, Descansar y Caer: CharacterController.

        // El anfitrión confirma el resbalón. El dueño conserva el stick, el salto y la posibilidad de agarrarse.
        internal void Slip(Vector3 speed)
        {
            if (IsOwner && StandingSurface != null) slip.Start(speed, climbTuning.balanceSlideSeconds);
        }

        // Recién agarrado desde el aire: el stick espera para que se vea el rebote. Saltar y soltarse no esperan.
        internal void HoldClimb(float seconds)
        {
            if (IsOwner) climbHeldUntil = Time.time + seconds;
        }

        // Reacción en curso (tropiezo o derribo): bloquea las acciones del dueño y olvida las que tenía pulsadas.
        internal void SetReactionLock(bool locked)
        {
            if (!IsOwner || input == null) return;
            if (!locked)
            {
                input.UnlockActions();
                return;
            }
            input.LockActions();
            jumpPressedAt = float.NegativeInfinity;
            grip.Cancel();
            sprint.Cancel();
        }

        // Caminar (o correr, con su velocidad), y Descansar con wish = cero: frena hasta pararse y se pega al suelo.
        void TickGround(Vector3 wish, float speed, float dt, float now)
        {
            Vector3 normal = onWalkableGround ? groundNormal : Vector3.up;
            Vector3 target = BaseMotion.GroundVelocity(wish, normal, speed, body.slopeLimit, tuning.uphillSpeedFraction);
            target.y = 0f;
            Vector3 horizontal = Accelerate(target, tuning.groundAcceleration, dt);
            // El controlador sube por colisión. Al bajar, seguir el plano evita perder contacto al correr.
            float descent = Mathf.Min(0f, -Vector3.Dot(horizontal, normal) / normal.y);
            velocity = horizontal + Vector3.up * (descent - tuning.groundSnapSpeed);
            Face(wish, dt);

            Vector3 slide = slip.Advance(dt);
            // Seguir también el descenso del plano al resbalar cuesta abajo, sin despegar por la inclinación.
            slide.y = Mathf.Min(0f, -Vector3.Dot(slide, normal) / normal.y);
            MoveBody(dt, CarryOnGround() + slide);
            // Una pendiente que cambia bajo la cápsula puede dejar una separación menor que un
            // escalón. Confirmar el mismo suelo bajo los pies, sin salvar un borde ni atraer al saltar.
            if ((!body.isGrounded || !onWalkableGround) && StandingSurface != null && baseCarry != Vector3.zero &&
                ClimbProbe.TryRaycast(transform.position + Vector3.up * body.radius, Vector3.down,
                                      body.radius + body.stepOffset, climbTuning.surfaceLayers, transform,
                                      out RaycastHit support) &&
                support.collider.GetComponentInParent<IClimbSurface>() == StandingSurface &&
                ClimbProbe.IsWalkableSlope(support.normal, body.slopeLimit))
                body.Move(Vector3.down * body.stepOffset);

            edgeVelocity = !onWalkableGround && StandingSurface != null && !double.IsNaN(StandingSurface.BalanceStart)
                ? baseVelocity : Vector3.zero;
            if (onWalkableGround && groundSurface != StandingSurface) slip = default;
            baseCarry = Vector3.zero;
            UpdateSupport(now);
        }

        void TickFall(float dt, float now)
        {
            Vector3 wish = WishDirection(input.Move);
            if (steepGround && !onWalkableGround && velocity.y <= 0f)
            {
                // La entrada lateral permite dirigir la caída, nunca frenar cuesta arriba ni correr por la pared.
                Vector3 side = Vector3.Cross(Vector3.up, steepNormal).normalized;
                float slope = Vector3.Angle(steepNormal, Vector3.up);
                float cap = Mathf.Lerp(tuning.slideSpeedLimit, tuning.maxFallSpeed,
                                       Mathf.InverseLerp(body.slopeLimit, 90f, slope));
                cap = Mathf.Min(cap, tuning.maxFallSpeed);
                Vector3 slide = BaseMotion.Slide(velocity + airCarry, steepNormal, tuning.gravity, dt,
                                                 cap, tuning.slideStartSpeed);
                airCarry = Vector3.zero;
                float lateral = Vector3.Dot(slide, side);
                float desired = Vector3.Dot(wish, side) * tuning.walkSpeed;
                float change = Mathf.MoveTowards(lateral, desired, tuning.airAcceleration * dt) - lateral;
                velocity = Vector3.ClampMagnitude(slide + side * change, cap);
                Face(velocity - Vector3.up * velocity.y, dt);
                MoveBody(dt, Vector3.down * (tuning.groundSnapSpeed * dt));
                UpdateSupport(now);
                return;
            }
            float speed = !airSprint ? tuning.walkSpeed : runJump ? tuning.RunJumpSpeed : tuning.sprintSpeed;
            // Tras un salto hacia atrás conserva el impulso: sin entrada no frena, y dirigiendo no se le recorta.
            bool coasting = airLaunchSpeed > 0f && wish.sqrMagnitude < 1e-4f;
            Vector3 horizontal = coasting
                ? new Vector3(velocity.x, 0f, velocity.z)
                : Accelerate(wish * Mathf.Max(speed, airLaunchSpeed), tuning.airAcceleration, dt);
            CutJumpOnRelease();
            float vertical = Mathf.Max(velocity.y - tuning.gravity * dt, -tuning.maxFallSpeed);
            velocity = new Vector3(horizontal.x, vertical, horizontal.z);
            if (!leapingBack) Face(wish, dt);

            CollisionFlags hits = MoveBody(dt, airCarry * dt);
            if ((hits & CollisionFlags.Above) != 0 && velocity.y > 0f) velocity.y = 0f;
            UpdateSupport(now);
        }

        void UpdateSupport(float now)
        {
            if (steepGround && !onWalkableGround) groundedAt = float.NegativeInfinity;
            if (!body.isGrounded || !onWalkableGround || velocity.y > 0f) return;
            groundedAt = now;
            // Salir de un borde sin saltar conserva el búfer de aterrizaje. Un salto sí exige recuperarse.
            if (!recoveringOnLanding) return;
            recoveringOnLanding = false;
            jumpReadyAt = now + tuning.jumpRecovery;
            if (tuning.jumpRecovery > 0f) jumpPressedAt = float.NegativeInfinity;
        }

        // Salto variable (ADR-024): mientras el salto desde el suelo sube, soltar saltar recorta la subida que queda a la
        // del salto mínimo (JumpCut). Una vez recortado, o pasado el punto más alto, ya no cambia nada.
        void CutJumpOnRelease()
        {
            if (!jumpCuttable) return;
            float rise = velocity.y - jumpBaseRise;
            if (rise <= 0f)
            {
                jumpCuttable = false;
                return;
            }
            if (!input.VariableJump || input.JumpHeld) return;
            velocity.y = jumpBaseRise + JumpCut.Cut(rise, tuning.minJumpHeight, tuning.gravity);
            jumpCuttable = false;
        }

        CollisionFlags MoveBody(float dt, Vector3 extra = default)
        {
            // Lo rellena OnControllerColliderHit durante Move.
            onWalkableGround = false;
            steepGround = false;
            groundSurface = null;
            if (StandingSurface != null) impactPush = default;
            return body.Move(velocity * dt + extra + impactPush.Advance(dt));
        }

        void OnControllerColliderHit(ControllerColliderHit hit)
        {
            if (State == ClimberState.Hang) StopAgainst(hit.normal); // colgado, el choque solo frena hacia la superficie
            bool below = hit.normal.y > 0.1f; // algo bajo los pies, no una pared ni un techo
            if (!below) return;
            IClimbSurface surface = hit.collider.GetComponentInParent<IClimbSurface>();
            if (ClimbProbe.IsWalkableSlope(hit.normal, body.slopeLimit))
            {
                groundNormal = hit.normal;
                onWalkableGround = true;
                groundSurface = surface; // lo pisable manda sobre lo empinado
                return;
            }
            steepGround = true;
            steepNormal = hit.normal;
            if (!onWalkableGround) groundSurface = surface;
        }

        // ---------------------------------------------------------------------------------------------------------
        // Base que se mueve (S2-3, issue #50; ADR-008 y ADR-015).

        // Al empezar el frame: cuánto movió la base el punto donde estaba. De pie, se arrastra con ella (antes de mover
        // los pies) y gira lo que giró sobre la vertical; agarrado, TickClimb ya sale del agarre. La superficie ya
        // está en su sitio: MovingBody se mueve antes (orden -1000).
        void FollowBase(float dt)
        {
            baseVelocity = Vector3.zero;
            baseCarry = Vector3.zero;
            if (!basePoint.IsSet) return;

            Vector3 displacement = basePoint.Displacement();
            baseVelocity = displacement / dt;
            if (State == ClimberState.Hang)
            {
                baseCarry = displacement; // colgado, el ancla lo lleva con la parte en que está clavada (TickHang)
                return;
            }
            if (State is not (ClimberState.Walk or ClimberState.Rest)) return;

            baseCarry = displacement;
            transform.rotation = basePoint.Turn() * transform.rotation;
        }

        // El coloso ya se movió. Arrastrar la cápsula desde dentro de la base con Move produce
        // una segunda expulsión de PhysX y se pierde el contacto. Transportar primero en el marco
        // del apoyo, salvo que el barrido encuentre un obstáculo. En ese caso Move resuelve el choque.
        Vector3 CarryOnGround()
        {
            if (baseCarry == Vector3.zero) return Vector3.zero;
            Vector3 center = transform.TransformPoint(body.center);
            Vector3 half = Vector3.up * (body.height * 0.5f - body.radius);
            if (Physics.CapsuleCast(center - half, center + half, body.radius, baseCarry.normalized,
                                    out RaycastHit hit, baseCarry.magnitude, Physics.DefaultRaycastLayers,
                                    QueryTriggerInteraction.Ignore) &&
                (hit.collider.GetComponentInParent<IClimbSurface>() != StandingSurface ||
                 !ClimbProbe.IsWalkableSlope(hit.normal, body.slopeLimit)))
                return baseCarry;

            transform.position += baseCarry;
            Physics.SyncTransforms();
            return Vector3.zero;
        }

        // Si algo que se mueve se metió en él (la losa o la pared barriendo a quien está de pie en el suelo), sale por el
        // camino más corto. Solo con el CharacterController activo: agarrado, la pose sale del agarre. Se coloca a mano y
        // se sincroniza la física para que el Move del frame siguiente parta de ahí.
        void Depenetrate()
        {
            if (!body.enabled) return;
            Vector3 push = Depenetration.Push(body, overlaps, Physics.DefaultRaycastLayers);
            if (push.sqrMagnitude < 1e-8f) return;
            transform.position += push;
            Physics.SyncTransforms();
        }

        // Al terminar el frame: la base para el siguiente. De pie, solo si toca suelo y lo que pisa es escalable.
        void RememberBase()
        {
            IClimbSurface surface = null;
            if (ClimberTransitions.RidesSurface(State))
            {
                if (anchor.IsValid) surface = anchor.Surface;
            }
            else if (State is ClimberState.Walk or ClimberState.Rest && body.isGrounded)
            {
                surface = groundSurface;
            }
            else if (State == ClimberState.Hang)
            {
                surface = HangSurface; // la parte del último apoyo de la cuerda, o la del ancla
            }
            basePoint = surface.IsUsable() ? BasePoint.On(surface, transform.position) : default;
        }

        // Dejar la base (saltar, salir de un borde, soltarse) conserva su velocidad: la horizontal se lleva aparte para que
        // el control en el aire no la frene; la vertical se suma a la propia.
        void InheritBaseVelocity()
        {
            if (!tuning.inheritBaseVelocity) return;
            airCarry = new Vector3(baseVelocity.x, 0f, baseVelocity.z);
            velocity.y += baseVelocity.y;
            if (jumpCuttable) jumpBaseRise = baseVelocity.y; // el salto variable recorta solo la subida propia
        }

        Vector3 Accelerate(Vector3 target, float acceleration, float dt)
        {
            var current = new Vector3(velocity.x, 0f, velocity.z);
            return Vector3.MoveTowards(current, target, acceleration * dt);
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
            if (gripSlip != 0) TickGripSlip(dt); // un tirón le soltó una mano: baja un poco
            // Se mira antes de las esperas: soltar la tecla durante el rebote también cuenta.
            Vector2 move = input.Move;
            if (move.sqrMagnitude <= MoveEpsilonSqr) moveTwist = 0f; // stick suelto: «arriba» vuelve a ser el del cuerpo
            if (bracing) return; // aferrándose durante la Sacudida (S3 · B4): no trepa
            if (Time.time < climbHeldUntil) return; // el rebote de agarrarse (HoldClimb)

            // Cargando un salto se queda donde empezó y el stick solo apunta (Joel, 25 dic 2026). Sin chargeStays, como
            // el 12 nov 2026: sigue trepando mientras carga y lo que se puede pagar al soltar baja con lo que se mueve.
            if (ChargingBack || (climbTuning.chargeStays && charge.Charging)) return;
            if (move.sqrMagnitude <= MoveEpsilonSqr) return; // colgar quieto

            float pace = PullSpeed; // lo que se agarra se mueve: más despacio o, en un tirón, nada
            if (pace <= 0f) return;
            ClimbTuning t = climbTuning;
            Vector3 normal = rotation * Vector3.back; // la cara agarrada mira hacia el escalador
            Vector3 bodyUp = rotation * Vector3.up;
            Vector3 moveUp = Quaternion.AngleAxis(moveTwist, normal) * bodyUp;
            Vector3 moveRight = ClimbFrame.Right(normal, moveUp);
            bool steep = ClimbFrame.IsSteep(normal, body.slopeLimit);
            Vector3 chest = position + bodyUp * t.gripHeight;
            Vector3 step = (moveRight * move.x + moveUp * move.y) * (t.climbSpeed * pace * dt);
            float stepLength = step.magnitude;
            if (stepLength < 1e-6f) return;
            Vector3 stepDirection = step / stepLength;

            // 1. Bajando por una pared hasta que los pies tocan suelo pisable: si no es escalable, se suelta y camina;
            //    si lo es, se queda con los pies apoyados (para ponerse de pie, se suelta). En un suelo o un techo no
            //    cuenta: ahí los pies no van por debajo.
            if (steep && step.y < 0f && TryFindGroundBelow(position + step, 0f, out RaycastHit ground))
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

            // La cima es una repisa plana, escalable o no: se pone de pie en ella (Joel, 25 dic 2026).
            if (steep && step.y > 0f && t.ledgeMaxSlope > 0f && t.mantleSeconds > 0f &&
                TryFindTop(chest, normal, out Vector3 shelf, t.ledgeMaxSlope))
            {
                SetClimbExit(ClimbExit.Top, shelf, -normal);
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

        // ---------------------------------------------------------------------------------------------------------
        // Salto en la pared (B9, issue #44; ADR-014): un tramo recto por la cara, en el espacio local de la superficie.

        // Salto hacia atrás (B9, issue #44; decidido por Joel el 12 nov 2026): paga como el salto en la pared y sale
        // separándose de la pared, en horizontal, y algo hacia arriba. Más carga, más velocidad. Las velocidades están
        // en ClimbTuning; con la gravedad de MovementTuning dan unos 2 m (toque) y 4 m (carga máxima) a la altura de
        // salida.
        Vector3 LaunchBack(Vector3 wallNormal)
        {
            ClimbTuning t = climbTuning;
            breath.TrySpend(jumpCost);

            Vector3 away = Vector3.ProjectOnPlane(wallNormal, Vector3.up);
            away = away.sqrMagnitude > 1e-4f ? away.normalized : transform.forward * (climbTuning.backJumpStays ? 1f : -1f);
            airLaunchSpeed = BackJump.AwaySpeedFor(jumpCharge, t.backJumpAwaySpeed, t.backJumpChargedAwaySpeed);
            return away * airLaunchSpeed + Vector3.up * t.backJumpUpSpeed;
        }

        // Paga el salto y lo lanza por la cara en la dirección del stick, con el mismo «arriba» que usa trepar. La
        // dirección se guarda relativa al cuerpo, que no gira durante el vuelo: así el salto va en el espacio local de
        // la superficie y la acompaña si se mueve (ADR-006).
        void StartWallJump()
        {
            breath.TrySpend(jumpCost);

            Quaternion rotation = anchor.WorldRotation;
            Vector3 normal = rotation * Vector3.back;
            Vector3 direction = LeapDirection();

            flightDirection = Quaternion.Inverse(rotation) * direction;
            flight.Start(jumpDistance, climbTuning.WallJumpRates.Speed);
            flightAlong = flightDirection * jumpDistance;
            flightUp = Quaternion.Inverse(rotation) * Vector3.ProjectOnPlane(Vector3.up, normal);
            flightPath = Vector3.zero;
            flightLeft = 0f;
            flightShelf = float.PositiveInfinity;
            flightEnded = false;
            flightLanded = false;
            velocity = Vector3.zero;
        }

        // El vuelo no sigue la superficie: va recto, a la distancia a la que colgaba, así que cruza un hueco sin
        // agarre. Lo corta lo que encuentre el pecho por el camino, o el suelo bajo los pies si baja por una pared. Al
        // terminar se agarra a lo que tenga delante si mantiene el agarre y le queda aliento; si no, la decisión del
        // frame siguiente lo deja caer desde ahí.
        void TickWallJump(float dt)
        {
            // Como al Escalar, la pose sale del agarre: si la superficie se movió, el escalador va con ella.
            Vector3 position = anchor.WorldPosition;
            Quaternion rotation = anchor.WorldRotation;
            transform.SetPositionAndRotation(position, rotation);
            velocity = Vector3.zero;
            if (flightEnded) return;

            ClimbTuning t = climbTuning;
            Vector3 normal = rotation * Vector3.back;
            Vector3 bodyUp = rotation * Vector3.up;
            Vector3 moveUp = Quaternion.AngleAxis(moveTwist, normal) * bodyUp;
            Vector3 direction = rotation * flightDirection;
            Vector3 chest = position + bodyUp * t.gripHeight;
            bool canGrip = grip.Wanted && breath.CanExert;

            float stepLength = flight.Advance(dt);
            Vector3 step = direction * stepLength;
            bool curved = t.wallJumpArc > 0f;
            if (curved)
            {
                Vector3 path = WallJumpArc.At(flightAlong, flightUp, Vector3.back, t.wallJumpArc, t.wallJumpBulge, flight.Progress);
                step = rotation * (path - flightPath);
                flightPath = path;
                stepLength = step.magnitude;
                if (stepLength > 1e-6f) direction = step / stepLength;
            }
            if (stepLength > 1e-6f)
            {
                if (ClimbFrame.IsSteep(normal, body.slopeLimit) && step.y < 0f &&
                    TryFindGroundBelow(position + step, -step.y, out _))
                {
                    // Los pies llegan al suelo: el salto acaba aquí y la escalada decide si se queda o camina.
                    flightEnded = true;
                }
                else if (ClimbProbe.TrySphereCast(chest, direction, t.grabProbeRadius, stepLength, t.surfaceLayers,
                                                  transform, out RaycastHit block))
                {
                    // Algo en el camino: si es escalable (esquina interior, voladizo, techo, suelo) se agarra a ello.
                    flightEnded = true;
                    if (canGrip && ClimbProbe.TryAsGrip(block, out ClimbContact corner))
                    {
                        MoveGripTo(corner, normal, bodyUp, moveUp);
                        flightLanded = true;
                        return;
                    }
                }
                else
                {
                    position += step;
                    chest += step;
                    transform.position = position;
                    anchor = ClimbAnchor.FromWorld(anchor.Surface, position, rotation);
                    velocity = step / dt;
                }
            }

            if (flight.Finished) flightEnded = true;
            // Ya no hay pared ni aquí ni donde iba a llegar: no espera a terminar para caer.
            if (curved && !flightEnded && !HasWallAhead(chest, rotation, normal))
            {
                flightEnded = true;
                LeaveWall(chest, normal);
                return;
            }
            if (!flightEnded || !canGrip) return;

            // Fin del vuelo: se agarra a la superficie que tenga delante del pecho, si la hay.
            if (ClimbProbe.TryFollowSurface(chest, -normal, t.grabReach, t.surfaceLayers, transform,
                                            out ClimbContact landing))
            {
                MoveGripTo(landing, normal, bodyUp, moveUp);
                flightLanded = true;
            }
            else if (curved) LeaveWall(chest, normal);
        }

        // Queda dónde agarrarse: bajo el pecho, donde termina el salto o por el camino.
        bool HasWallAhead(Vector3 chest, Quaternion rotation, Vector3 normal)
        {
            ClimbTuning t = climbTuning;
            float reach = t.grabReach + flightAlong.magnitude * t.wallJumpBulge;
            if (ClimbProbe.TryFollowSurface(chest, -normal, reach, t.surfaceLayers, transform, out _)) return true;
            Vector3 rest = rotation * (flightAlong - flightPath);
            if (ClimbProbe.TryFollowSurface(chest + rest, -normal, t.grabReach, t.surfaceLayers, transform, out _)) return true;
            return ClimbProbe.TrySphereCast(chest, rest.normalized, t.grabProbeRadius, rest.magnitude, t.surfaceLayers, transform,
                                            out RaycastHit block) && ClimbProbe.TryAsGrip(block, out _);
        }

        void LeaveWall(Vector3 chest, Vector3 normal)
        {
            flightLeft = Mathf.Max(0f, flight.Duration - flight.Elapsed);
            if (climbTuning.ledgeMaxSlope > 0f && ClimbFrame.IsSteep(normal, body.slopeLimit) &&
                TryFindTop(chest, normal, out Vector3 shelf, climbTuning.ledgeMaxSlope)) flightShelf = shelf.y;
            // Sin pared no vuela más que con ella: sube lo que le faltaba y avanza a la velocidad media del salto.
            ClimbTuning t = climbTuning;
            float rise = WallJumpArc.RiseLeft(flightAlong, flightUp, Vector3.back, t.wallJumpArc, t.wallJumpBulge, flight.Progress,
                                              Quaternion.Inverse(anchor.WorldRotation) * Vector3.up);
            Vector3 flat = Vector3.ClampMagnitude(new Vector3(velocity.x, 0f, velocity.z), t.WallJumpRates.Speed);
            velocity = new Vector3(flat.x, Mathf.Min(velocity.y, Mathf.Sqrt(2f * tuning.gravity * rise)), flat.z);
        }

        // ---------------------------------------------------------------------------------------------------------
        // Agarre: colocar el cuerpo sobre la superficie y buscar dónde ponerse de pie.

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

        // Suelo pisable a no más de climbGroundDistance de los pies. «drop» son los metros que los pies acaban de
        // bajar en un solo paso (el salto en la pared va rápido): se mira también ese tramo para no atravesarlo.
        bool TryFindGroundBelow(Vector3 feet, float drop, out RaycastHit hit)
        {
            float reach = climbTuning.climbGroundDistance;
            if (!ClimbProbe.TryRaycast(feet + Vector3.up * (reach + drop), Vector3.down, 2f * reach + drop,
                                       climbTuning.surfaceLayers, transform, out hit)) return false;
            return ClimbProbe.IsWalkableSlope(hit.normal, body.slopeLimit);
        }

        // Al acabarse la superficie por arriba sin cara escalable siguiente: busca suelo pisable al otro lado del borde
        // con sitio para estar de pie. Con «maxSlope», solo una repisa así de plana y que empiece junto al pecho: a un costado,
        // el borde de arriba puede quedar aún lejos.
        bool TryFindTop(Vector3 chest, Vector3 normal, out Vector3 feet, float maxSlope = -1f)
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
            if (maxSlope >= 0f && (!ClimbProbe.IsWalkableSlope(hit.normal, maxSlope) ||
                                   Mathf.Abs(hit.point.y - chest.y) > ShelfTolerance)) return false;
            if (!ClimbProbe.HasRoomToStand(hit.point, body.height, body.radius, t.surfaceLayers, transform)) return false;

            feet = hit.point;
            return true;
        }

        const float ShelfTolerance = 0.3f;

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
