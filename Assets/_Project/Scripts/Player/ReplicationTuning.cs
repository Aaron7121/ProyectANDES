using Unity.Netcode;
using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Números de ajuste de cómo se ven los compañeros (S2-4, issue #56; ADR-006, decisión 3, y ADR-009): el búfer de
    /// interpolación de <see cref="ClimberSync"/> y la capa visual de <see cref="ClimberVisual"/>. Valores iniciales a
    /// partir de la línea base del 12 nov 2026 (comentario en #56): con unos 50 ms de margen el búfer se quedaba sin
    /// muestras; Source usa 100 ms (<c>cl_interp</c>) y Fiedler recomienda 2 a 3 envíos de margen.
    /// </summary>
    [CreateAssetMenu(fileName = "ReplicationTuning", menuName = "ANDES/Jugador/Replication Tuning")]
    public class ReplicationTuning : ScriptableObject
    {
        [Header("Búfer de interpolación")]
        [Tooltip("Segundos que se muestran por detrás de lo que llega, además del retraso medido. Más = menos tirones y " +
                 "más retraso visible. 0,1 s son 3 envíos a 30 Hz.")]
        [Min(0f)] public float interpolationMargin = 0.1f;

        [Tooltip("Un hueco entre dos poses de más de este número de envíos significa que el dueño estaba quieto (solo " +
                 "envía cuando cambia): la copia sigue quieta hasta un envío antes de la nueva.")]
        [Min(1f)] public float idleGapSends = 2f;

        [Tooltip("Peso de cada medida nueva en la media del retraso de red (0 a 1). Bajo = estable ante picos sueltos.")]
        [Range(0.01f, 1f)] public float lagSmoothing = 0.1f;

        [Header("Reloj de reproducción")]
        [Tooltip("Velocidad máxima a la que la copia alcanza al dueño cuando se queda atrás. Por debajo de 2 no hay " +
                 "tirones según el criterio del hito.")]
        [Range(1f, 1.9f)] public float maxCatchUpRate = 1.25f;

        [Tooltip("Velocidad mínima cuando va por delante (el retraso de red creció).")]
        [Range(0.1f, 1f)] public float minPlaybackRate = 0.75f;

        [Tooltip("Segundos en que se corrige el desfase del reloj.")]
        [Min(0.05f)] public float catchUpSeconds = 0.5f;

        [Tooltip("Si se queda más atrás que esto (un atasco largo), salta en vez de alcanzar poco a poco.")]
        [Min(0.1f)] public float maxBehindSeconds = 0.5f;

        [Header("Capa visual (ClimberVisual)")]
        [Tooltip("Segundos en que la capa visual absorbe un salto de pose (agarrarse, doblar una esquina). Solo cosmético.")]
        [Min(0.01f)] public float visualSmoothingSeconds = 0.1f;

        [Header("Hora del servidor en el cliente (issue #57)")]
        [Tooltip("Un desfase del reloj mayor que esto, en segundos, se corrige de golpe; uno menor, poco a poco. NGO trae " +
                 "0,2 s: por Relay, cada mensaje de hora que llegaba más de 0,2 s tarde hacía saltar el reloj, y con él el " +
                 "coloso y los compañeros (47 saltos en 4 min el 14 nov 2026). El mayor pico medido fue 1,05 s.")]
        [Min(0.2f)] public float clockHardResetSeconds = 2f;

        [Tooltip("Cuánto más rápido o más lento corre el reloj mientras corrige un desfase menor (0,01 = 1 %, 10 ms por " +
                 "segundo; el de NGO). Más alto corrige antes, pero un mensaje suelto tardío mueve más el reloj.")]
        [Range(0.001f, 0.1f)] public float clockAdjustmentRatio = 0.01f;

        public PlaybackRates Rates => new()
        {
            MaxRate = maxCatchUpRate,
            MinRate = minPlaybackRate,
            CatchUpSeconds = catchUpSeconds,
            MaxBehindSeconds = maxBehindSeconds,
        };

        /// <summary>
        /// Ajusta la hora del servidor de un cliente para que un mensaje de hora suelto que llega tarde no la haga saltar.
        /// De ella salen el coloso (animación determinista a partir de la hora, ADR-002) y el búfer de los compañeros.
        /// Se aplica después del ajuste inicial de la conexión, que sigue siendo de golpe. No en el anfitrión: su hora no
        /// se corrige.
        /// </summary>
        public void ApplyClock(NetworkTimeSystem time)
        {
            if (time == null) return;
            time.HardResetThresholdSec = clockHardResetSeconds;
            time.AdjustmentRatio = clockAdjustmentRatio;
        }
    }
}
