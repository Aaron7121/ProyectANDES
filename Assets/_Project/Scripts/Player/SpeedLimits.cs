using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Velocidad máxima a la que el dueño puede moverse en cada estado, en el espacio de su base (m/s). Es la mitad del
    /// criterio de tirón: lo que se mueva más del doble no lo pudo hacer el jugador.
    /// </summary>
    public readonly struct SpeedLimits
    {
        public readonly float Climb, WallJump, Ground, Fall;

        public SpeedLimits(float climb, float wallJump, float ground, float fall)
        {
            Climb = climb;
            WallJump = wallJump;
            Ground = ground;
            Fall = fall;
        }

        /// <summary>Los topes que salen de los ajustes del escalador.</summary>
        public static SpeedLimits From(MovementTuning movement, ClimbTuning climb)
        {
            float run = Mathf.Max(movement.walkSpeed, movement.sprintSpeed);
            float ground = new Vector2(run, movement.groundSnapSpeed).magnitude;
            float air = Mathf.Max(run, movement.RunJumpSpeed, climb.backJumpChargedAwaySpeed, climb.releasePushSpeed);
            float fall = new Vector2(air, Mathf.Max(movement.maxFallSpeed, climb.backJumpUpSpeed)).magnitude;
            // wallJumpSpeed es la media: el salto sale al doble y frena hasta parar (WallJumpFlight). Con la media, el
            // arranque de cada salto contaba como tirón (corrida por Relay del 14 nov 2026, issue #57). Con curva, sale según ella.
            return new SpeedLimits(climb.FastestClimb, 
                                   WallJumpArc.PeakSpeed(climb.wallJumpArc, climb.wallJumpBulge) * climb.wallJumpSpeed, ground, fall);
        }

        public float For(ClimberState state) => state switch
        {
            ClimberState.Climb => Climb,
            ClimberState.WallJump => WallJump,
            ClimberState.Walk or ClimberState.Rest => Ground,
            _ => Fall,
        };

        /// <summary>En un frame de cambio de estado vale el tope mayor de los dos.</summary>
        public float For(ClimberState previous, ClimberState current) => Mathf.Max(For(previous), For(current));
    }
}
