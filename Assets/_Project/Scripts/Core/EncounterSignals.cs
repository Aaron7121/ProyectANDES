using System;
using UnityEngine;

namespace ANDES.Core
{
    /// <summary>
    /// Avisos del encuentro entre módulos que no se conocen (S4 · B3 y B5, issues #84 y #88), solo en el anfitrión. Player
    /// avisa de las caídas que hieren y de las reapariciones; Encounter cuenta las caídas y avisa del reinicio, que
    /// Player (vida, aliento y punto de aparición) y Rope (anclas) aplican. Así la tabla de dependencias del README no
    /// cambia: los tres ya dependen de Core.
    /// </summary>
    public static class EncounterSignals
    {
        /// <summary>Un escalador cayó y la caída lo hirió (id del cliente dueño).</summary>
        public static event Action<ulong> FallHurt;

        /// <summary>Un escalador se quedó sin vida y reaparece en su punto de aparición (id del cliente dueño).</summary>
        public static event Action<ulong> Respawned;

        /// <summary>
        /// El anfitrión reinició el encuentro: el coloso vuelve a Calma, los escaladores a su punto de aparición con la
        /// vida y el aliento llenos, y las anclas a 3 (GDD 4.4).
        /// </summary>
        public static event Action Restarted;

        public static void RaiseFallHurt(ulong clientId) => FallHurt?.Invoke(clientId);

        public static void RaiseRespawned(ulong clientId) => Respawned?.Invoke(clientId);

        public static void RaiseRestarted() => Restarted?.Invoke();

        // Con la recarga de dominio desactivada al entrar en Play, lo estático sobrevive entre partidas.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetOnPlay()
        {
            FallHurt = null;
            Respawned = null;
            Restarted = null;
        }
    }
}
