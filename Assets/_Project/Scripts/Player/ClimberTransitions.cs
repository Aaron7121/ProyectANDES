namespace ANDES.Player
{
    /// <summary>
    /// Estados de locomoción del escalador (S1 · B2, issue #28, y B4, issue #30). Escalar y el salto en la pared
    /// apagan el CharacterController y sacan la pose del agarre en espacio local (ADR-006, decisión 1, corregida por
    /// el ADR-008; <see cref="ClimberTransitions.IsAttached"/>). Las transiciones están todas en
    /// <see cref="ClimberTransitions.Next"/>. Los valores viajan por red (<see cref="ClimbSnapshot"/>): los nuevos se
    /// añaden al final.
    /// </summary>
    public enum ClimberState
    {
        /// <summary>Caminar: moviéndose de pie, con CharacterController. Sobre suelo pisable recupera aliento.</summary>
        Walk,

        /// <summary>Caer: en el aire o deslizándose por una pendiente no pisable. Ni gasta ni recupera aliento.</summary>
        Fall,

        /// <summary>Escalar: agarrado a un Climbable empinado, quieto (colgar) o moviéndose (trepar). Gasta aliento.</summary>
        Climb,

        /// <summary>
        /// Descansar: de pie y quieto sobre cualquier superficie pisable (no más inclinada que
        /// <see cref="MovementTuning.walkableSlopeLimit"/>, umbral provisional hasta que el GDD 4.1 defina el
        /// deslizamiento según la pendiente): suelo, repisa o lomo del coloso. Recupera aliento.
        /// </summary>
        Rest,

        /// <summary>
        /// Salto en la pared (B9, issue #44): lanzado por la superficie en una dirección, en el espacio local de la
        /// superficie de la que salió. No termina la escalada: al acabar se agarra si puede y, si no, cae. El aliento
        /// se paga de golpe al saltar; en el vuelo ni se gasta ni se recupera.
        /// </summary>
        WallJump,

        /// <summary>
        /// Colgado de la cuerda de un ancla (S4 · B5, issue #88; GDD 4.2): cayó atado y la cuerda se tensó. Se balancea
        /// bajo el ancla sin herirse, recupera aliento y puede subir por la cuerda o agarrarse a lo que tenga delante. Lo
        /// lleva el motor, no <see cref="ClimberTransitions.Next"/>: sin cuerda vuelve a caer. Va al final porque el valor
        /// viaja por la red.
        /// </summary>
        Hang,

        /// <summary>
        /// Coronar: pasa por encima de un borde, o se levanta de algo pisable a lo que iba agarrado. Dura
        /// <see cref="ClimbTuning.mantleSeconds"/> (o <see cref="ClimbTuning.standUpSeconds"/>) y la pose va en el espacio local
        /// de lo que agarraba. Ni gasta ni recupera aliento. Va al final porque el valor viaja por la red.
        /// </summary>
        Mantle,
    }

    /// <summary>
    /// Lo que el motor observa en un frame y decide el siguiente estado. Lo rellena <c>ClimberMotor</c>; solo cuenta lo
    /// que le importa al estado actual (ver <see cref="ClimberTransitions.Next"/>).
    /// </summary>
    public struct ClimberSignals
    {
        /// <summary>
        /// Se pidió saltar y se puede: en Caminar, Caer y Descansar, pulsación en el búfer y suelo reciente (coyote);
        /// en Escalar, pulsación en este frame sin dirección (soltarse con impulso hacia atrás).
        /// </summary>
        public bool Jump;

        /// <summary>El CharacterController tocó suelo en su último movimiento.</summary>
        public bool Grounded;

        /// <summary>Lo que se pisó en el último movimiento no supera <see cref="MovementTuning.walkableSlopeLimit"/>.</summary>
        public bool OnWalkableGround;

        /// <summary>La velocidad vertical es positiva (subiendo en un salto).</summary>
        public bool Rising;

        /// <summary>El jugador mantiene el agarre.</summary>
        public bool GripHeld;

        /// <summary>
        /// Agarre activo, sin bloqueo tras soltarse, sin estar agotado y con una superficie al alcance.
        /// </summary>
        public bool GripReachable;

        /// <summary>Hay entrada de movimiento.</summary>
        public bool HasMoveInput;

        /// <summary>La superficie del agarre sigue existiendo y se puede usar.</summary>
        public bool AnchorValid;

        /// <summary>
        /// Trepando hacia arriba se acabó la superficie, lo de arriba no es escalable y hay sitio para ponerse de pie
        /// encima. Si lo de arriba es escalable, el escalador pasa por el borde sin soltarse (B8, issue #49).
        /// </summary>
        public bool ReachedTop;

        /// <summary>Trepando hacia abajo por una pared, los pies llegaron a un suelo que no es escalable.</summary>
        public bool ReachedGround;

        /// <summary>El aliento llegó a cero (<see cref="Breath.Exhausted"/>): el agarre falla (B5, issue #31).</summary>
        public bool OutOfBreath;

        /// <summary>
        /// Al dejar de agarrarse (suelta o se agota), bajo el pecho hay algo pisable a no más del largo del cuerpo y
        /// con sitio: se pone de pie en vez de caer (B8, issue #49). Solo se calcula en Escalar.
        /// </summary>
        public bool CanStandUp;

        /// <summary>Ponerse de pie, arriba o al soltar, dura un momento: va por Coronar en vez de directo a Caminar.</summary>
        public bool StandTakesTime;

        /// <summary>Caminando o en el aire, va hacia un borde al que puede subir sin agarrarse.</summary>
        public bool LedgeAhead;

        /// <summary>En Coronar, el movimiento termina en este frame.</summary>
        public bool MantleEnded;

        /// <summary>
        /// En Escalar, se soltó la carga de un salto con dirección y el aliento alcanza para pagarlo (B9, issue #44).
        /// </summary>
        public bool WallJump;

        /// <summary>
        /// En Escalar sobre una pared, se soltó la carga de un salto con el stick hacia abajo y el aliento alcanza: sale
        /// hacia atrás, separándose de la pared (B9, issue #44; decidido por Joel el 12 nov 2026).
        /// </summary>
        public bool BackJump;

        /// <summary>En el salto en la pared, el vuelo terminó: recorrió su distancia o algo lo cortó.</summary>
        public bool WallJumpEnded;

        /// <summary>
        /// En el salto en la pared, al terminar el vuelo se agarró: mantenía el agarre, no estaba agotado y había una
        /// superficie escalable al alcance.
        /// </summary>
        public bool WallJumpLanded;

        /// <summary>
        /// En Escalar, agarrado a algo en plena Sacudida: aguanta. No puede trepar ni saltar (ni soltarse con un salto,
        /// ni saltar en la pared) y gasta aliento más rápido; sin aliento, o soltando el agarre, se suelta.
        /// </summary>
        public bool Bracing;
    }

    /// <summary>
    /// Máquina de estados explícita del escalador (S1 · B4, issue #30). Función pura: dado el estado y las señales del
    /// frame, devuelve el siguiente. El motor aplica después los efectos de cada cambio. En cada estado las
    /// condiciones se evalúan en este orden y gana la primera:
    /// <code>
    /// Caminar   → Caer       salta
    ///           → Coronar    va hacia un borde al alcance de las manos
    ///           → Escalar    agarre y Climbable al alcance
    ///           → Caer       pierde el apoyo pisable
    ///           → Descansar  quieto sobre suelo pisable
    /// Caer      → Caer       salta en el tiempo coyote (el motor aplica el salto)
    ///           → Coronar    va hacia un borde al alcance de las manos
    ///           → Escalar    agarre y Climbable al alcance
    ///           → Caminar    toca suelo pisable y no sube
    /// Escalar   → Caer       la superficie desaparece, o salta sin dirección (soltarse; no aferrándose)
    ///           → Caminar    corona algo pisable no escalable, o baja hasta un suelo no escalable
    ///           → Caminar    suelta el agarre o se queda sin aliento con algo pisable bajo el pecho (de pie)
    ///           → Caer       suelta el agarre o se queda sin aliento sin nada donde ponerse de pie
    ///           → Salto      suelta la carga de un salto con dirección y puede pagarlo (B9, issue #44; no aferrándose)
    ///           → Caer       suelta la carga de un salto hacia abajo en una pared: sale hacia atrás (no aferrándose)
    /// Descansar → Caer       salta
    ///           → Escalar    agarre y Climbable al alcance
    ///           → Caer       pierde el apoyo pisable
    ///           → Caminar    se mueve sobre suelo pisable
    /// Salto     → Caer       la superficie desaparece
    ///           → Escalar    termina el vuelo agarrado
    ///           → Caer       termina el vuelo sin agarrarse (sin agarre, agotado o sin superficie al alcance)
    /// Coronar   → Caer       la superficie desaparece
    ///           → Caminar    termina el movimiento
    /// </code>
    /// Si ponerse de pie dura (<see cref="ClimberSignals.StandTakesTime"/>), Escalar pasa a Coronar donde pone «Caminar» al
    /// coronar o al soltar el agarre; bajar a un suelo es siempre directo.
    /// «Salto» es el salto en la pared (<see cref="ClimberState.WallJump"/>). «Aferrándose» es estar agarrado a algo en
    /// plena Sacudida (<see cref="ClimberSignals.Bracing"/>; S3 · B4, issue #70): ahí saltar no hace nada.
    /// </summary>
    public static class ClimberTransitions
    {
        public static ClimberState Next(ClimberState current, in ClimberSignals s)
        {
            switch (current)
            {
                case ClimberState.Walk:
                case ClimberState.Rest:
                    if (s.Jump) return ClimberState.Fall;
                    if (s.LedgeAhead) return ClimberState.Mantle;
                    if (s.GripReachable) return ClimberState.Climb;
                    if (!s.Grounded || !s.OnWalkableGround) return ClimberState.Fall;
                    return s.HasMoveInput ? ClimberState.Walk : ClimberState.Rest;

                case ClimberState.Fall:
                    if (s.Jump) return ClimberState.Fall;
                    if (s.LedgeAhead) return ClimberState.Mantle;
                    if (s.GripReachable) return ClimberState.Climb;
                    if (s.Grounded && s.OnWalkableGround && !s.Rising) return ClimberState.Walk;
                    return ClimberState.Fall;

                case ClimberState.Climb:
                    bool canJump = !s.Bracing; // aferrándose durante la Sacudida, saltar no hace nada
                    if (!s.AnchorValid || (s.Jump && canJump)) return ClimberState.Fall;
                    ClimberState upright = s.StandTakesTime ? ClimberState.Mantle : ClimberState.Walk;
                    if (s.ReachedTop) return upright;
                    if (s.ReachedGround) return ClimberState.Walk;
                    if (!s.GripHeld || s.OutOfBreath) return s.CanStandUp ? upright : ClimberState.Fall;
                    if (s.WallJump && canJump) return ClimberState.WallJump;
                    if (s.BackJump && canJump) return ClimberState.Fall;
                    return ClimberState.Climb;

                case ClimberState.WallJump:
                    if (!s.AnchorValid) return ClimberState.Fall;
                    if (s.WallJumpEnded) return s.WallJumpLanded ? ClimberState.Climb : ClimberState.Fall;
                    return ClimberState.WallJump;

                case ClimberState.Mantle:
                    if (!s.AnchorValid) return ClimberState.Fall;
                    return s.MantleEnded ? ClimberState.Walk : ClimberState.Mantle;

                default:
                    return current;
            }
        }

        /// <summary>
        /// True si el escalador va sujeto a una superficie: Escalar o salto en la pared. Entonces no lleva
        /// CharacterController, su pose sale del agarre en el espacio local de la superficie (ADR-006) y así se
        /// replica (<see cref="ClimberSync"/>). Dejar de estarlo es terminar la escalada.
        /// </summary>
        public static bool IsAttached(ClimberState state) => state is ClimberState.Climb or ClimberState.WallJump;

        /// <summary>
        /// True si la pose va en el espacio local de una superficie y sin CharacterController: sujeto a ella
        /// (<see cref="IsAttached"/>) o coronando. Coronar ya no es estar sujeto: la cámara y el agarre lo tratan como haber
        /// llegado arriba.
        /// </summary>
        public static bool RidesSurface(ClimberState state) => IsAttached(state) || state == ClimberState.Mantle;

        /// <summary>
        /// Agarre perdido sin que el jugador lo pida (S2-2, issue #55; criterio del hito del S2): sujeto a una superficie,
        /// pasa a Caer porque el agarre dejó de valer (la superficie desapareció o dejó de ser agarrable), no por soltar,
        /// agotarse ni saltar.
        /// </summary>
        public static bool IsGripLoss(ClimberState current, ClimberState next, in ClimberSignals s) =>
            RidesSurface(current) && next == ClimberState.Fall && !s.AnchorValid;

        /// <summary>
        /// True si corre este frame (B10, issue #45; GDD 4.1): camina con entrada de movimiento sobre suelo pisable,
        /// quiere correr y no está agotado. Corriendo va más rápido, gasta aliento y no lo recupera.
        /// </summary>
        public static bool IsSprinting(ClimberState state, bool sprintWanted, bool hasMoveInput, bool onWalkableGround,
                                       bool canExert) =>
            state == ClimberState.Walk && sprintWanted && hasMoveInput && onWalkableGround && canExert;
    }
}
