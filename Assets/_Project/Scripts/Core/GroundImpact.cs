using UnityEngine;

namespace ANDES.Core
{
    // El anfitrión usa la última muestra de red, sin el retraso visual de interpolación.
    public interface IImpactTarget : IClimberView
    {
        bool OnGround { get; }
        Vector3 ImpactCenter { get; }
        bool Riding(Transform root);
    }

    public enum ImpactStage : byte { Warn, Hit, Cancel }

    // Presentación local. Se reconstruye a partir de la acción y de la hora de servidor.
    public struct GroundImpact
    {
        public ulong Source;
        public uint Id;
        public Vector3 Point;
        public float CoreRadius, Radius, Strength, Duration;
        public double ContactTime;
        public float WaveSpeed;
        public bool HasEcho, IsEcho;
        public float FrontAt(double now) =>
            Mathf.Min(Radius, CoreRadius + Mathf.Max(0, (float)(now - ContactTime)) * WaveSpeed);
        public float TravelSeconds => WaveSpeed > 0 ? (Radius - CoreRadius) / WaveSpeed : 0;
        public ImpactStage Stage;
    }

    // Solo en el anfitrión. Player escribe la vida y envía al dueño el impulso en m/s.
    public struct ClimberHit
    {
        public ulong ClientId;
        public float Damage;
        public Vector3 Push;

        /// <summary>Desengancha al escalador aunque esté agarrado (empujón de los esbirros del cuerpo; GDD 4.4).</summary>
        public bool Detach;

        /// <summary>Segundos en los que no puede volver a agarrarse tras el empujón (si <see cref="Detach"/>).</summary>
        public float RegrabBlock;
    }
}
