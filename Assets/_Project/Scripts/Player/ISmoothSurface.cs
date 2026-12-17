namespace ANDES.Player
{
    /// <summary>
    /// Marca de un collider que no se agarra aunque cuelgue de una superficie escalable (GDD 5.2, ADR-029: zona lisa del
    /// coloso). La implementa <c>SmoothSurface</c> del módulo Climb, en el mismo GameObject que el collider. Solo cambia
    /// el agarre: lo liso se pisa y lleva al escalador con el coloso como el resto, porque el hueso conserva su
    /// <see cref="IClimbSurface"/>.
    /// </summary>
    public interface ISmoothSurface
    {
    }
}
