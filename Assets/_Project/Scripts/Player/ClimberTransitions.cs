namespace ANDES.Player
{
    /// <summary>
    /// Estados de locomoción del escalador (S1 · B2, issue #28, y B4, issue #30). Solo Escalar apaga el
    /// CharacterController y saca la pose del agarre en espacio local (ADR-006, decisión 1, corregida por el ADR-008).
    /// Las transiciones están todas en <see cref="ClimberTransitions.Next"/>.
    /// </summary>
    public enum ClimberState
    {
        /// <summary>Caminar: moviéndose de pie, con CharacterController. Sobre suelo pisable recupera aliento.</summary>
        Walk,

        /// <summary>Caer: en el aire tras saltar, soltarse o salir de un borde. Ni gasta ni recupera aliento.</summary>
        Fall,

        /// <summary>Escalar: agarrado a un Climbable empinado, quieto (colgar) o moviéndose (trepar). Gasta aliento.</summary>
        Climb,

        /// <summary>
        /// Descansar: de pie y quieto sobre cualquier superficie pisable (no más inclinada que
        /// <see cref="MovementTuning.walkableSlopeLimit"/>, umbral provisional hasta que el GDD 4.1 defina el
        /// deslizamiento según la pendiente): suelo, repisa o lomo del coloso. Recupera aliento.
        /// </summary>
        Rest,
    }

    /// <summary>
    /// Lo que el motor observa en un frame y decide el siguiente estado. Lo rellena <c>ClimberMotor</c>; solo cuenta lo
    /// que le importa al estado actual (ver <see cref="ClimberTransitions.Next"/>).
    /// </summary>
    public struct ClimberSignals
    {
        /// <summary>
        /// Se pidió saltar y se puede: en Caminar, Caer y Descansar, pulsación en el búfer y suelo reciente (coyote);
        /// en Escalar, pulsación en este frame (soltarse).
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
        /// Agarre activo, sin bloqueo tras soltarse, sin estar agotado, y hay un Climbable escalable al alcance delante
        /// del pecho.
        /// </summary>
        public bool GripReachable;

        /// <summary>Hay entrada de movimiento.</summary>
        public bool HasMoveInput;

        /// <summary>La superficie del agarre sigue existiendo y se puede usar.</summary>
        public bool AnchorValid;

        /// <summary>Trepando hacia arriba se acabó la superficie y hay sitio para ponerse de pie encima.</summary>
        public bool ReachedTop;

        /// <summary>Trepando hacia abajo, los pies llegaron al suelo.</summary>
        public bool ReachedGround;

        /// <summary>El aliento llegó a cero (<see cref="Breath.Exhausted"/>): el agarre falla (B5, issue #31).</summary>
        public bool OutOfBreath;
    }

    /// <summary>
    /// Máquina de estados explícita del escalador (S1 · B4, issue #30). Función pura: dado el estado y las señales del
    /// frame, devuelve el siguiente. El motor aplica después los efectos de cada cambio. En cada estado las
    /// condiciones se evalúan en este orden y gana la primera:
    /// <code>
    /// Caminar   → Caer       salta, o deja de tocar suelo
    ///           → Escalar    agarre y Climbable al alcance
    ///           → Descansar  quieto sobre suelo pisable
    /// Caer      → Caer       salta en el tiempo coyote (el motor aplica el salto)
    ///           → Escalar    agarre y Climbable al alcance
    ///           → Caminar    toca suelo y no sube
    /// Escalar   → Caer       la superficie desaparece, salta (soltarse) o suelta el agarre
    ///           → Caminar    corona algo pisable, o baja hasta el suelo
    ///           → Caer       se queda sin aliento (si en el mismo movimiento coronó o tocó suelo, gana eso)
    /// Descansar → Caer       salta, o deja de tocar suelo
    ///           → Escalar    agarre y Climbable al alcance
    ///           → Caminar    se mueve, o el suelo deja de ser pisable
    /// </code>
    /// </summary>
    public static class ClimberTransitions
    {
        public static ClimberState Next(ClimberState current, in ClimberSignals s)
        {
            switch (current)
            {
                case ClimberState.Walk:
                    if (s.Jump || !s.Grounded) return ClimberState.Fall;
                    if (s.GripReachable) return ClimberState.Climb;
                    if (s.OnWalkableGround && !s.HasMoveInput) return ClimberState.Rest;
                    return ClimberState.Walk;

                case ClimberState.Fall:
                    if (s.Jump) return ClimberState.Fall;
                    if (s.GripReachable) return ClimberState.Climb;
                    if (s.Grounded && !s.Rising) return ClimberState.Walk;
                    return ClimberState.Fall;

                case ClimberState.Climb:
                    if (!s.AnchorValid || s.Jump || !s.GripHeld) return ClimberState.Fall;
                    if (s.ReachedTop || s.ReachedGround) return ClimberState.Walk;
                    if (s.OutOfBreath) return ClimberState.Fall;
                    return ClimberState.Climb;

                case ClimberState.Rest:
                    if (s.Jump || !s.Grounded) return ClimberState.Fall;
                    if (s.GripReachable) return ClimberState.Climb;
                    if (s.HasMoveInput || !s.OnWalkableGround) return ClimberState.Walk;
                    return ClimberState.Rest;

                default:
                    return current;
            }
        }
    }
}
