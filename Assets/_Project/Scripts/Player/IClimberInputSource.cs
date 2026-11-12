using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Entrada alternativa a las acciones del Input System (S2 · S2-2, issue #55): los bots del banco de medición la
    /// implementan para que una sola persona lance corridas repetibles de 4 jugadores. Da el estado crudo de cada botón,
    /// igual que <see cref="ClimberInput"/>; con una fuente asignada, el modo alternar no se aplica (todo se mantiene).
    /// </summary>
    public interface IClimberInputSource
    {
        /// <summary>Dirección del stick, magnitud de 0 a 1 (x = derecha, y = adelante, o arriba al escalar).</summary>
        Vector2 Move { get; }

        bool JumpHeld { get; }
        bool JumpPressedThisFrame { get; }
        bool GrabHeld { get; }
        bool GrabPressedThisFrame { get; }
        bool SprintHeld { get; }
        bool SprintPressedThisFrame { get; }
    }
}
