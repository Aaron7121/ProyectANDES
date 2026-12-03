namespace ANDES.Colossus
{
    // Eventos del coloso por el EventBus de Core (ADR-025). Se publican en TODAS las máquinas: cada una los saca del estado
    // replicado y de la hora del servidor con que coloca la pose (ADR-002), así que todas los ven a la misma hora del
    // servidor sin que viaje nada más. Sirven para lo que reacciona al coloso sin ser el coloso: la interfaz, el audio, los
    // efectos, la telemetría y la IA del anfitrión. Los publica ColossusBody al colocar la pose de cada frame.

    /// <summary>En todas las máquinas: la fase visible del coloso cambió (por ejemplo, Calma → Despertar).</summary>
    public struct ColossusPhaseChanged
    {
        public ColossusPhase From, To;

        /// <summary>Hora del servidor del frame en que se vio el cambio.</summary>
        public double Time;

        public override string ToString() => $"{From} → {To} a t={Time:0.00}";
    }

    /// <summary>
    /// En todas las máquinas: la Sacudida cambió de etapa (Aviso, Sacudida, Levantarse o ninguna). El Aviso llega al menos
    /// 1,5 s antes de la Sacudida (GDD 5.1).
    /// </summary>
    public struct ColossusShakeStageChanged
    {
        public ColossusShakeStage From, To;

        /// <summary>Hora del servidor en que empezó el aviso de esta Sacudida (sin Sacudida, NaN).</summary>
        public double Start;

        /// <summary>Hora del servidor del frame en que se vio el cambio.</summary>
        public double Time;

        public override string ToString() => $"{From} → {To} a t={Time:0.00}";
    }
}
