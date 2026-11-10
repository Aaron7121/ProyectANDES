using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Agarre del escalador: superficie + pose local del cuerpo en el espacio de esa superficie (ADR-006). Al Escalar
    /// la pose de mundo se reconstruye cada frame desde aquí, así que si la superficie se mueve el escalador se mueve
    /// con ella. <see cref="ClimberSync"/> lo envía a los demás jugadores (C2, issue #32).
    /// </summary>
    public readonly struct ClimbAnchor
    {
        /// <summary>Superficie agarrada.</summary>
        public readonly IClimbSurface Surface;

        /// <summary>Posición de los pies en el espacio local de <see cref="IClimbSurface.Frame"/>.</summary>
        public readonly Vector3 LocalPosition;

        /// <summary>Rotación del cuerpo relativa a <see cref="IClimbSurface.Frame"/>.</summary>
        public readonly Quaternion LocalRotation;

        public ClimbAnchor(IClimbSurface surface, Vector3 localPosition, Quaternion localRotation)
        {
            Surface = surface;
            LocalPosition = localPosition;
            LocalRotation = localRotation;
        }

        /// <summary>Guarda una pose de mundo en el espacio local de la superficie.</summary>
        public static ClimbAnchor FromWorld(IClimbSurface surface, Vector3 position, Quaternion rotation)
        {
            ClimbSpace.ToLocal(surface.Frame, position, rotation, out Vector3 localPosition,
                               out Quaternion localRotation);
            return new ClimbAnchor(surface, localPosition, localRotation);
        }

        /// <summary>True mientras la superficie existe y se puede usar. Falso en el valor por defecto.</summary>
        public bool IsValid => Surface.IsUsable();

        /// <summary>Posición de los pies en el mundo, ahora.</summary>
        public Vector3 WorldPosition => Surface.Frame.TransformPoint(LocalPosition);

        /// <summary>Rotación del cuerpo en el mundo, ahora.</summary>
        public Quaternion WorldRotation => Surface.Frame.rotation * LocalRotation;
    }
}
