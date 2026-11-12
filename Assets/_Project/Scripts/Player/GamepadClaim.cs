using System;
using System.Threading;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace ANDES.Player
{
    /// <summary>
    /// Asigna cada mando a un solo jugador del mismo PC (pedido por Joel el 12 nov 2026, antes del playtest #37). Con
    /// Multiplayer Play Mode, o con dos builds en un PC, cada instancia es un proceso que lee todos los mandos: sin esto,
    /// un mando movía a todos los jugadores a la vez. Regla: un mando libre se lo queda la instancia que tiene el foco
    /// cuando se pulsa cualquiera de sus botones; desde entonces solo esa lo usa, tenga o no el foco, y las demás lo
    /// ignoran. Cada instancia se queda como mucho con un mando. Se suelta al desconectarlo o al despawnear al jugador.
    /// <para>El reparto entre procesos usa un mutex con nombre de Windows por mando, en el espacio de la sesión
    /// (<c>Local\</c>): si el proceso termina, el sistema lo libera. Los mandos se identifican por su posición en
    /// <see cref="Gamepad.all"/>, que es la misma en todos los procesos del PC. En dos PCs cada uno tiene su propio
    /// espacio de nombres, así que cada jugador se queda con su mando sin interferir.</para>
    /// </summary>
    public sealed class GamepadClaim : IDisposable
    {
        const string MutexPrefix = @"Local\ANDES.Mando.";

        Mutex mutex;

        /// <summary>Mando asignado a este jugador, o null si usa solo teclado y ratón.</summary>
        public Gamepad Owned { get; private set; }

        /// <summary>Se dispara al asignar o soltar un mando.</summary>
        public event Action Changed;

        /// <summary>Una vez por frame, en el dueño del escalador.</summary>
        /// <param name="focused">Esta instancia tiene el foco (<see cref="Application.isFocused"/>).</param>
        public void Tick(bool focused)
        {
            if (Owned != null && !Owned.added) Release(); // se desconectó
            if (Owned != null || !focused) return;

            var pads = Gamepad.all;
            for (int i = 0; i < pads.Count; i++)
            {
                if (!AnyButtonPressed(pads[i])) continue;
                if (!TryAcquire(i)) continue; // ya es de otro jugador de este PC

                Owned = pads[i];
                Debug.Log($"[{nameof(GamepadClaim)}] Mando «{Owned.displayName}» asignado a este jugador.");
                Changed?.Invoke();
                return;
            }
        }

        /// <summary>Suelta el mando para que otra instancia pueda quedárselo.</summary>
        public void Release()
        {
            if (mutex != null)
            {
                try { mutex.ReleaseMutex(); }
                catch (ApplicationException) { } // no era de este hilo: el sistema lo liberará al cerrar el proceso
                mutex.Dispose();
                mutex = null;
            }

            if (Owned == null) return;
            Owned = null;
            Changed?.Invoke();
        }

        public void Dispose() => Release();

        bool TryAcquire(int index)
        {
            Mutex candidate = null;
            try
            {
                candidate = new Mutex(false, MutexPrefix + index);
                bool acquired;
                try { acquired = candidate.WaitOne(0); }
                catch (AbandonedMutexException) { acquired = true; } // el dueño anterior se cerró sin soltarlo

                if (!acquired)
                {
                    candidate.Dispose();
                    return false;
                }

                mutex = candidate;
                return true;
            }
            catch (Exception e)
            {
                // Sin mutex con nombre (otra plataforma): no hay con quién repartir, así que el mando es de este jugador.
                candidate?.Dispose();
                Debug.LogWarning($"[{nameof(GamepadClaim)}] No se pudo reservar el mando entre procesos: {e.Message}");
                return true;
            }
        }

        static bool AnyButtonPressed(Gamepad pad)
        {
            foreach (InputControl control in pad.allControls)
                if (control is ButtonControl button && button.wasPressedThisFrame) return true;
            return false;
        }
    }
}
