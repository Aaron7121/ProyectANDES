namespace ANDES.Player
{
    /// <summary>
    /// Cómo se activa el agarre (S1 · B6, issue #35). Alternar es la opción de accesibilidad motora del GDD (secciones
    /// 4.1 y 8; Game Accessibility Guidelines, «Avoid / provide alternatives to requiring buttons to be held down»).
    /// </summary>
    public enum GripMode
    {
        /// <summary>Agarrado mientras se mantiene el botón.</summary>
        Hold,

        /// <summary>Un toque activa el agarre y otro lo suelta; se apaga solo al terminar la escalada.</summary>
        Toggle,
    }

    /// <summary>
    /// Si el jugador quiere estar agarrado este frame, a partir del botón y del <see cref="GripMode"/> (B6, issue #35).
    /// En alternar, un toque la enciende y otro la apaga, y <see cref="EndClimb"/> la apaga al terminar la escalada
    /// (soltarse con salto, agotarse, coronar o bajar al suelo), así que cada escalada empieza con un toque y encendida
    /// equivale a colgado (decidido por Joel el 10 nov 2026, GDD 4.1). Encendida lejos de una pared sigue buscando, como
    /// si se mantuviera el botón, hasta agarrarse o hasta otro toque. Sin Unity, para probarla en EditMode.
    /// </summary>
    public sealed class GripIntent
    {
        bool toggledOn;

        /// <summary>Modo con el que se evaluó el último <see cref="Tick"/>.</summary>
        public GripMode Mode { get; private set; } = GripMode.Hold;

        /// <summary>True si el jugador quiere estar agarrado (lo que el motor trata como «agarre mantenido»).</summary>
        public bool Wanted { get; private set; }

        /// <summary>Una vez por frame, antes de que el motor decida, con el estado del botón.</summary>
        public void Tick(GripMode mode, bool held, bool pressedThisFrame)
        {
            if (mode != Mode)
            {
                Mode = mode;
                toggledOn = false; // al cambiar de modo se empieza suelto: nada queda encendido sin un toque nuevo
            }

            if (mode == GripMode.Toggle)
            {
                if (pressedThisFrame) toggledOn = !toggledOn;
                Wanted = toggledOn;
            }
            else
            {
                Wanted = held;
            }
        }

        /// <summary>
        /// La escalada terminó (por cualquier motivo) o el escalador se teletransportó. En alternar apaga el agarre; en
        /// mantener no hace nada, porque manda el botón. El salto en la pared del S2 no termina la escalada: no debe
        /// llamarlo.
        /// </summary>
        public void EndClimb()
        {
            toggledOn = false;
            if (Mode == GripMode.Toggle) Wanted = false;
        }
    }
}
