using ANDES.Colossus;

namespace ANDES.Encounter
{
    public enum MusicTrack
    {
        Tutorial,
        Forest,
        Boss,
    }

    /// <summary>Elige la pista local según la fase del jefe y la zona del escalador propio.</summary>
    public static class MusicSelector
    {
        public static MusicTrack Select(bool bossStarted, bool inForest) =>
            bossStarted ? MusicTrack.Boss : inForest ? MusicTrack.Forest : MusicTrack.Tutorial;

        public static bool NextBossStarted(bool bossStarted, ColossusPhase to) => to switch
        {
            ColossusPhase.Calm => false,
            ColossusPhase.Awaken or ColossusPhase.Chaos => true,
            _ => bossStarted,
        };
    }
}
