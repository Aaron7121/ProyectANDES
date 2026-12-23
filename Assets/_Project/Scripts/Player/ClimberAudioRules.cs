namespace ANDES.Player
{
    /// <summary>Reglas puras de los SFX locales del escalador.</summary>
    public static class ClimberAudioRules
    {
        public static bool ShouldLoopRope(ClimberState state) => state == ClimberState.Hang;

        public static bool ShouldPlayPickaxe(ClimberState state, float speed, float minSpeed) =>
            state == ClimberState.Climb && speed >= minSpeed;

        public static bool IsLanding(ClimberState from, ClimberState to) =>
            (to is ClimberState.Walk or ClimberState.Rest) && (from is ClimberState.Fall or ClimberState.WallJump);

        public static bool ShouldPlayLanding(ClimberState from, ClimberState to, float fallSpeed, float minFallSpeed) =>
            IsLanding(from, to) && fallSpeed >= minFallSpeed;
    }
}
