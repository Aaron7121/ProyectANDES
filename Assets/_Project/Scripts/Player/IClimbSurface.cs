using UnityEngine;

namespace ANDES.Player
{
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
