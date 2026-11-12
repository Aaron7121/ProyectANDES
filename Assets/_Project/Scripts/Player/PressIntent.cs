namespace ANDES.Player
{
    /// <summary>
    /// Cómo se activa una acción que se sostiene: el agarre (S1 · B6, issue #35), correr (B10, issue #45) y la carga
    /// del salto en la pared (B9, issue #44). Alternar es la opción de accesibilidad motora del GDD (secciones 4.1 y
    /// 8; Game Accessibility Guidelines, «Avoid / provide alternatives to requiring buttons to be held down»). Cada
    /// acción tiene su modo en <see cref="ControlPreferences"/>.
    /// </summary>
    public enum PressMode
    {
        /// <summary>Activa mientras se mantiene el botón.</summary>
        Hold,

        /// <summary>Un toque la activa y otro la apaga; nunca hay que mantener el botón.</summary>
        Toggle,
    }

    /// <summary>
    /// Si el jugador quiere una acción sostenida este frame, a partir del botón y del <see cref="PressMode"/>. La usan
    /// el agarre (B6, issue #35) y correr (B10, issue #45). En alternar, un toque la enciende y otro la apaga, y
    /// <see cref="Cancel"/> la apaga cuando la acción termina sola.
    /// <para>Agarre: se cancela al terminar la escalada (soltarse con salto, agotarse o bajar al suelo), así que cada
    /// escalada empieza con un toque y encendido equivale a colgado (decidido por Joel el 10 nov 2026, GDD 4.1).
    /// Encendido lejos de una pared sigue buscando, como si se mantuviera el botón, hasta agarrarse o hasta otro
    /// toque. El salto en la pared no termina la escalada: no lo cancela.</para>
    /// <para>Correr: se cancela al pararse, al agarrarse o al agotarse.</para>
    /// Sin Unity, para probarla en EditMode.
    /// </summary>
    public sealed class PressIntent
    {
        bool toggledOn;

        /// <summary>Modo con el que se evaluó el último <see cref="Tick"/>.</summary>
        public PressMode Mode { get; private set; } = PressMode.Hold;

        /// <summary>True si el jugador quiere la acción (lo que el motor trata como «botón mantenido»).</summary>
        public bool Wanted { get; private set; }

        /// <summary>Una vez por frame, antes de que el motor decida, con el estado del botón.</summary>
        public void Tick(PressMode mode, bool held, bool pressedThisFrame)
        {
            if (mode != Mode)
            {
                Mode = mode;
                toggledOn = false; // al cambiar de modo se empieza suelto: nada queda encendido sin un toque nuevo
            }

            if (mode == PressMode.Toggle)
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
        /// La acción terminó sola (por ejemplo, la escalada, por cualquier motivo, o un teletransporte). En alternar la
        /// apaga; en mantener no hace nada, porque manda el botón.
        /// </summary>
        public void Cancel()
        {
            toggledOn = false;
            if (Mode == PressMode.Toggle) Wanted = false;
        }
    }
}
