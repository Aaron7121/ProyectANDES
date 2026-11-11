using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Números de ajuste de la vida y de las caídas (S1 · B7, issue #46). Valores propuestos en el GDD 4.6 (versión 0.9);
    /// se validan en el playtest.
    /// </summary>
    [CreateAssetMenu(fileName = "LifeTuning", menuName = "ANDES/Jugador/Life Tuning")]
    public class LifeTuning : ScriptableObject
    {
        [Tooltip("Vida máxima (GDD 4.6, 100 propuesto).")]
        [Min(1f)] public float maxLife = 100f;

        [Tooltip("Altura de caída, en metros, hasta la que no hay daño (GDD 4.6, 5 m propuesto). Se mide desde el punto " +
                 "más alto del vuelo hasta donde aterriza.")]
        [Min(0f)] public float safeFallHeight = 5f;

        [Tooltip("Altura de caída, en metros, a la que el daño llega al máximo (GDD 4.6, 25 m propuesto). Entre la altura " +
                 "segura y esta, crece en línea recta.")]
        [Min(0f)] public float maxDamageFallHeight = 25f;

        [Tooltip("Daño de una caída desde maxDamageFallHeight o más (GDD 4.6, 100 propuesto: toda la vida).")]
        [Min(0f)] public float maxFallDamage = 100f;

        /// <summary>Daño de una caída de esta altura, en metros.</summary>
        public float FallDamageFor(float height) =>
            FallDamage.For(height, safeFallHeight, maxDamageFallHeight, maxFallDamage);
    }
}
