using System;
using Unity.Netcode;

namespace ANDES.Encounter
{
    /// <summary>Etapa de un punto débil (S4 · B1, issue #82).</summary>
    public enum WeakPointStage : byte
    {
        /// <summary>Nadie lo carga.</summary>
        Idle,

        /// <summary>Un escalador mantiene la activación; se completa a los segundos de carga.</summary>
        Charging,

        /// <summary>
        /// Cargado: sigue activo hasta <see cref="WeakPointState.Until"/>, la ventana de sincronía, o el lapso del enganche
        /// si <see cref="WeakPointState.Engaged"/> (B2, issue #83).
        /// </summary>
        Active,
    }

    /// <summary>
    /// Estado de un punto débil tal como lo publica el anfitrión (ADR-002 y ADR-021). Las horas son del servidor, así
    /// que cada máquina dibuja el progreso con su propia hora sin más mensajes.
    /// </summary>
    public struct WeakPointState : INetworkSerializable, IEquatable<WeakPointState>
    {
        public WeakPointStage Stage;

        /// <summary>Cliente que lo carga o lo activó (sin uso en reposo).</summary>
        public ulong Climber;

        /// <summary>Hora del servidor en que empezó la etapa (la carga, o el momento en que quedó activo).</summary>
        public double Since;

        /// <summary>
        /// Hora del servidor en que acaba la etapa: se completa la carga o se apaga el punto activo. Un punto activo lo está
        /// desde <see cref="Since"/> hasta justo antes de esta hora: a esta hora exacta ya no cuenta (B2, issue #83).
        /// </summary>
        public double Until;

        /// <summary>
        /// Activo con el enganche (GDD 4.4; B2, issue #83): con menos escaladores que puntos, dura el lapso del enganche
        /// en vez de la ventana de sincronía.
        /// </summary>
        public bool Engaged;

        public static WeakPointState Charging(ulong climber, double since, float chargeSeconds) => new()
        {
            Stage = WeakPointStage.Charging, Climber = climber, Since = since, Until = since + chargeSeconds,
        };

        public static WeakPointState Active(ulong climber, double since, float activeSeconds, bool engaged = false) => new()
        {
            Stage = WeakPointStage.Active, Climber = climber, Since = since, Until = since + activeSeconds,
            Engaged = engaged,
        };

        /// <summary>Activo a esa hora del servidor: desde <see cref="Since"/> incluido hasta <see cref="Until"/> excluido.</summary>
        public bool IsActiveAt(double time) => Stage == WeakPointStage.Active && time >= Since && time < Until;

        /// <summary>De 0 a 1, cuánto de la etapa ha pasado a esa hora (0 en reposo).</summary>
        public float Progress(double time)
        {
            if (Stage == WeakPointStage.Idle || Until <= Since) return 0f;
            return (float)Math.Clamp((time - Since) / (Until - Since), 0.0, 1.0);
        }

        /// <summary>Segundos que le quedan a la etapa a esa hora (0 en reposo).</summary>
        public double Remaining(double time) => Stage == WeakPointStage.Idle ? 0.0 : Math.Max(0.0, Until - time);

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Stage);
            serializer.SerializeValue(ref Climber);
            serializer.SerializeValue(ref Since);
            serializer.SerializeValue(ref Until);
            serializer.SerializeValue(ref Engaged);
        }

        public bool Equals(WeakPointState other) =>
            Stage == other.Stage && Climber == other.Climber && Since.Equals(other.Since) &&
            Until.Equals(other.Until) && Engaged == other.Engaged;

        public override bool Equals(object obj) => obj is WeakPointState other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Stage, Climber, Since, Until, Engaged);
    }

    /// <summary>
    /// Por qué un escalador no puede cargar un punto ahora (D1, GDD 4.4). En orden de comprobación: lo primero que falla
    /// es lo que se dice al jugador.
    /// </summary>
    public enum WeakPointBlock : byte
    {
        /// <summary>Puede cargarlo.</summary>
        None,

        /// <summary>Fuera de juego (vida a cero).</summary>
        Incapacitated,

        /// <summary>Solo se activan en Caos.</summary>
        NotChaos,

        /// <summary>En plena Sacudida todos se aferran: se corta la carga (el aviso no la corta).</summary>
        Shake,

        /// <summary>No está agarrado (de pie, cayendo o en un salto en la pared).</summary>
        NotGripping,

        /// <summary>Agarrado a otra parte del coloso.</summary>
        OtherPart,

        /// <summary>Agarrado a su parte, pero más lejos que el radio de activación.</summary>
        TooFar,

        /// <summary>Otro escalador lo está cargando.</summary>
        Taken,

        /// <summary>Ya está activo.</summary>
        AlreadyActive,

        /// <summary>No hay ningún punto revelado cerca.</summary>
        NothingNear,

        /// <summary>Un esbirro del cuerpo lo ha empujado y ha soltado el agarre.</summary>
        Pushed,
    }
}
