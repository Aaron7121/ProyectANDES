using UnityEngine;

namespace ANDES.Player
{
    /// <summary>Permite que un movimiento de prueba active el equilibrio sin imitar un ataque del coloso.</summary>
    public interface IBalanceSource
    {
        double BalanceStart { get; }
    }

    /// <summary>
    /// Superficie a la que el escalador puede agarrarse (S1 · B4, issue #30; ADR-006, decisión 2). La implementa
    /// <c>Climbable</c> del módulo Climb. Player no puede referenciar Climb (Climb depende de Player en la tabla del
    /// README), así que el escalador solo conoce esta interfaz.
    /// </summary>
    public interface IClimbSurface
    {
        /// <summary>Transform en cuyo espacio local se guarda el agarre: la pared, la plataforma o el hueso.</summary>
        Transform Frame { get; }

        /// <summary>False si ahora no se puede usar (componente apagado o sin spawnear en red).</summary>
        bool IsGrippable { get; }

        /// <summary>
        /// Sacudida de lo que lleva esta superficie, este frame (S3 · B4, issue #70; ADR-020): el coloso avisa y se
        /// sacude; la pared y la plataforma, nunca. Con ella el dueño aplica la regla a su escalador.
        /// </summary>
        SurfaceShake Shake { get; }

        /// <summary>Identificador temporal del vaivén activo. NaN fuera de la Sacudida o del banco de equilibrio.</summary>
        double BalanceStart { get; }
    }

    /// <summary>Sacudida de una superficie, vista desde el escalador (S3 · B4, issue #70).</summary>
    public enum SurfaceShake : byte
    {
        /// <summary>Quieta, o el coloso se está enderezando: no hay regla.</summary>
        None,

        /// <summary>Aviso: el coloso se agacha y tiembla. Aún no hay regla; es el momento de aferrarse.</summary>
        Warning,

        /// <summary>
        /// En plena Sacudida: quien está de pie puede resbalar; quien se aferra no puede trepar ni saltar y gasta
        /// aliento más rápido (<see cref="ClimbTuning.shakeGripCostPerSecond"/>).
        /// </summary>
        Shaking,

        /// <summary>
        /// Respiro entre dos latigazos de la misma Sacudida: quien se aferra puede avanzar una brazada, con el gasto
        /// normal. Los puntos débiles siguen sin poder cargarse.
        /// </summary>
        Lull,
    }

    public static class ClimbSurfaceExtensions
    {
        /// <summary>True si la superficie existe y se puede usar ahora. Admite una referencia null.</summary>
        public static bool IsUsable(this IClimbSurface surface) => surface switch
        {
            null => false,
            // Un componente destruido no es null para C#; el operador de Unity sí lo detecta.
            Object component when component == null => false,
            _ => surface.IsGrippable,
        };
    }
}
