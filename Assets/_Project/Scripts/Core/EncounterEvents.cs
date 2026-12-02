namespace ANDES.Core
{
    // Eventos del encuentro entre Player, Encounter y Rope (S4 · B3 y B5, issues #84 y #88), por el EventBus (ADR-025).
    // Antes eran los eventos estáticos de EncounterSignals. Los tres se publican solo en el anfitrión, que es dueño de las
    // caídas, las anclas y el encuentro (ADR-002); en los clientes nunca llegan.

    /// <summary>
    /// Solo en el anfitrión: un escalador cayó y la caída lo hirió. Lo publica <c>ClimberLife</c>; lo escucha
    /// <c>EncounterDirector</c>, que cuenta las caídas para la pantalla de fin.
    /// </summary>
    public struct ClimberFellHurt
    {
        /// <summary>Id del cliente dueño del escalador.</summary>
        public ulong ClientId;

        public override string ToString() => $"cliente {ClientId}";
    }

    /// <summary>
    /// Solo en el anfitrión: un escalador se quedó sin vida y reaparece en su punto de aparición. Lo publica
    /// <c>ClimberLife</c>; lo escucha <c>Pitons</c>, que lo desata de su ancla.
    /// </summary>
    public struct ClimberRespawned
    {
        /// <summary>Id del cliente dueño del escalador.</summary>
        public ulong ClientId;

        public override string ToString() => $"cliente {ClientId}";
    }

    /// <summary>
    /// Solo en el anfitrión: se reinició el encuentro. El coloso vuelve a Calma, los escaladores a su punto de aparición
    /// con la vida y el aliento llenos, y las anclas al máximo (GDD 3). Lo publica <c>EncounterDirector</c>; lo escuchan
    /// <c>ClimberLife</c> (vida, aliento y aparición), <c>Pitons</c> (anclas) y la IA del coloso (olvida lo que sabía).
    /// </summary>
    public struct EncounterRestarted
    {
        public override string ToString() => "reinicio";
    }
}
