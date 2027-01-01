using System;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Pose del escalador tal como la envía su dueño (S1 · C2, issue #32; ADR-006, decisión 3), con la forma del
    /// <c>FBasedMovementInfo</c> de Unreal: base + pose relativa a la base. La base es la superficie agarrada
    /// (<see cref="NetworkBehaviourReference"/> a un <c>Climbable</c>); vacía, la pose está en espacio de mundo
    /// (al caer, o de pie en un suelo sin Climbable). De pie sobre algo escalable, la base es lo que pisa (S2-3, ADR-008).
    /// </summary>
    public struct ClimbSnapshot : INetworkSerializable, IEquatable<ClimbSnapshot>
    {
        /// <summary>
        /// Base «mundo»: la referencia nula de NGO. Ojo: <c>default(NetworkBehaviourReference)</c> no es nula, apunta al
        /// id 0.
        /// </summary>
        public static readonly NetworkBehaviourReference WorldBase = new((NetworkBehaviour)null);

        /// <summary>Superficie agarrada, o <see cref="WorldBase"/> para espacio de mundo.</summary>
        public NetworkBehaviourReference Base;

        /// <summary>Posición de los pies en el espacio de <see cref="Base"/>.</summary>
        public Vector3 Position;

        /// <summary>Rotación del cuerpo relativa a <see cref="Base"/>.</summary>
        public Quaternion Rotation;

        /// <summary>Estado de locomoción del dueño.</summary>
        public ClimberState State;

        /// <summary>
        /// Cambia cada vez que el dueño se teletransporta: los demás saltan a la pose nueva en vez de interpolar.
        /// Nunca vale 0, así que 0 significa «el dueño aún no escribió nada».
        /// </summary>
        public byte TeleportCount;

        /// <summary>
        /// Colgado de la cuerda de un ancla (S4 · B5): +1 si sube por ella, −1 si baja, 0 si no. Solo para que los demás
        /// animen la subida: con la posición no se distingue de un vaivén. Escalando, la mano que se le está soltando
        /// (<see cref="ClimberMotor.GripSlip"/>): estos estados nunca coinciden, así que no hace falta otro dato.
        /// También escalando, <see cref="BackCharge"/>. Coronando, por dónde empezó el movimiento, en centésimas (<see cref="ClimberMotor.MantleStart"/>). En
        /// el salto en la pared, hacia dónde va (<see cref="PackAim"/>).
        /// </summary>
        public sbyte RopeClimb;

        /// <summary>
        /// Hora de servidor (segundos, <c>NetworkManager.ServerTime</c>) en que el dueño produjo la pose: marca de tiempo
        /// para interpolar. Continua y no por tick, para que dos envíos seguidos nunca compartan marca.
        /// </summary>
        public double Time;

        /// <summary>En <see cref="RopeClimb"/>, escalando: prepara un salto hacia atrás, de espaldas a la pared.</summary>
        public const sbyte BackCharge = 2;

        /// <summary>Dirección en el plano del cuerpo como un byte: el ángulo desde «arriba», a la derecha positivo.</summary>
        public static sbyte PackAim(Vector2 aim) => (sbyte)Mathf.RoundToInt(Mathf.Atan2(aim.x, aim.y) / Mathf.PI * 127f);

        public static Vector2 UnpackAim(sbyte packed)
        {
            float angle = packed / 127f * Mathf.PI;
            return new Vector2(Mathf.Sin(angle), Mathf.Cos(angle));
        }

        /// <summary>El dueño ya escribió al menos una vez.</summary>
        public bool IsSet => TeleportCount != 0;

        /// <summary>Misma pose, base, estado y teletransporte, sin mirar la hora: no hace falta reenviarla.</summary>
        public bool SamePose(in ClimbSnapshot other) =>
            Base.Equals(other.Base) && Position == other.Position && Rotation == other.Rotation &&
            State == other.State && TeleportCount == other.TeleportCount && RopeClimb == other.RopeClimb;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Base);
            serializer.SerializeValue(ref Position);
            serializer.SerializeValue(ref Rotation);
            serializer.SerializeValue(ref State);
            serializer.SerializeValue(ref TeleportCount);
            serializer.SerializeValue(ref RopeClimb);
            serializer.SerializeValue(ref Time);
        }

        public bool Equals(ClimbSnapshot other) => SamePose(other) && Time.Equals(other.Time);
        public override bool Equals(object obj) => obj is ClimbSnapshot other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Base, Position, Rotation, State, TeleportCount, Time);

        /// <summary>
        /// Cómo debe aplicar un observador el snapshot <paramref name="next"/> si el último que aplicó fue
        /// <paramref name="previous"/>.
        /// </summary>
        public static SnapshotChange Compare(in ClimbSnapshot previous, in ClimbSnapshot next)
        {
            if (!next.IsSet) return SnapshotChange.Ignore;
            if (!previous.IsSet || previous.TeleportCount != next.TeleportCount) return SnapshotChange.Teleport;
            if (!previous.Base.Equals(next.Base)) return SnapshotChange.Rebase;
            return SnapshotChange.Continue;
        }
    }

    /// <summary>Qué hace un observador con un snapshot nuevo (<see cref="ClimbSnapshot.Compare"/>).</summary>
    public enum SnapshotChange
    {
        /// <summary>El dueño aún no escribió: no hay nada que mostrar.</summary>
        Ignore,

        /// <summary>Misma base: se añade al interpolador.</summary>
        Continue,

        /// <summary>
        /// Cambió la base (otra cara en una esquina, soltarse, coronar): la pose que se ve ahora se pasa al espacio de
        /// la base nueva y se interpola desde ahí, sin salto.
        /// </summary>
        Rebase,

        /// <summary>Primer snapshot o teletransporte: se salta a la pose nueva.</summary>
        Teleport,
    }

    /// <summary>
    /// Aliento tal como lo ven los compañeros (C2, issue #32; ADR-006, decisión 3): en por ciento, para no reenviarlo
    /// cada frame por cambios que no se notan.
    /// </summary>
    public struct BreathSnapshot : INetworkSerializable, IEquatable<BreathSnapshot>
    {
        /// <summary>Aliento de 0 a 100 % del máximo.</summary>
        public byte Percent;

        /// <summary>Agotado (<see cref="Breath.Exhausted"/>).</summary>
        public bool Exhausted;

        /// <summary>Aliento entre 0 y 1.</summary>
        public float Normalized => Percent / 100f;

        /// <summary>
        /// Redondea al por ciento más cercano, pero nunca muestra 0 % con algo de aliento ni 100 % sin estar lleno: el
        /// indicador se oculta con la barra llena y «vacío» debe querer decir vacío.
        /// </summary>
        public static BreathSnapshot From(float normalized, bool exhausted)
        {
            float clamped = Math.Clamp(normalized, 0f, 1f);
            int percent = (int)Math.Round(clamped * 100f, MidpointRounding.AwayFromZero);
            if (percent == 0 && clamped > 0f) percent = 1;
            if (percent == 100 && clamped < 1f) percent = 99;
            return new BreathSnapshot { Percent = (byte)percent, Exhausted = exhausted };
        }

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Percent);
            serializer.SerializeValue(ref Exhausted);
        }

        public bool Equals(BreathSnapshot other) => Percent == other.Percent && Exhausted == other.Exhausted;
        public override bool Equals(object obj) => obj is BreathSnapshot other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(Percent, Exhausted);
    }

    /// <summary>
    /// Pasa poses entre espacio de mundo y el espacio local de una base (C2, issue #32). Base null = mundo: la pose no
    /// cambia.
    /// </summary>
    public static class ClimbSpace
    {
        public static void ToLocal(Transform frame, Vector3 position, Quaternion rotation,
                                   out Vector3 localPosition, out Quaternion localRotation)
        {
            if (frame == null)
            {
                localPosition = position;
                localRotation = rotation;
                return;
            }
            localPosition = frame.InverseTransformPoint(position);
            localRotation = Quaternion.Inverse(frame.rotation) * rotation;
        }

        public static void ToWorld(Transform frame, Vector3 localPosition, Quaternion localRotation,
                                   out Vector3 position, out Quaternion rotation)
        {
            if (frame == null)
            {
                position = localPosition;
                rotation = localRotation;
                return;
            }
            position = frame.TransformPoint(localPosition);
            rotation = frame.rotation * localRotation;
        }
    }
}
