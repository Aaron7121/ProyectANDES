using ANDES.Player;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>
    /// Doble de prueba de Climbable: sin red y agarrable a voluntad. Vive en un ensamblado que no es de editor porque
    /// Unity no deja añadir como componente un MonoBehaviour de un ensamblado solo de editor.
    /// </summary>
    public class TestClimbSurface : MonoBehaviour, IClimbSurface
    {
        public bool Grippable = true;
        public SurfaceShake Shaking = SurfaceShake.None;

        public Transform Frame => transform;
        public bool IsGrippable => Grippable;
        public SurfaceShake Shake => Shaking;
        public double BalanceStart { get; set; } = double.NaN;
    }
}
