using UnityEngine;

namespace ANDES.Colossus
{
    /// <summary>
    /// Base móvil: algo que se coloca cada frame a partir de la hora del servidor (ADR-002) y lleva superficies a las que
    /// el escalador se agarra. La implementan la superficie del S2 (<see cref="MovingBody"/>) y el coloso
    /// (<see cref="ColossusBody"/>). La sonda del banco la usa para medir cualquier base sin saber de qué tipo es
    /// (S3 · C1, issue #64).
    /// </summary>
    public interface IMovingBase
    {
        /// <summary>Transform raíz: las superficies de la base cuelgan de él.</summary>
        Transform Root { get; }

        /// <summary>Hora del servidor con la que se colocó este frame (0 sin conexión).</summary>
        double SampleTime { get; }

        /// <summary>Se está moviendo. Si no, la corrida es de control, con la base quieta.</summary>
        bool IsMoving { get; }

        /// <summary>
        /// Lo más rápido que los topes de la base (ADR-006) dejan ir al punto <paramref name="worldPoint"/>, que va pegado
        /// a ella, en m/s.
        /// </summary>
        float PointSpeedCap(Vector3 worldPoint);
    }
}
