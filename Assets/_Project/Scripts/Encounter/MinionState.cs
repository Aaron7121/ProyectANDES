using System;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Encounter
{
    /// <summary>Tipo de esbirro: el que camina por el suelo o el que vive en el cuerpo del coloso.</summary>
    public enum MinionKind : byte
    {
        None = 0,
        Ground = 1,
        Body = 2,
    }

    /// <summary>Etapa visible de un esbirro. Los valores viajan por red: no se reordenan.</summary>
    public enum MinionPhase : byte
    {
        Inactive = 0,
        Emerging = 1,
        Chase = 2,
        Telegraph = 3,
        Recover = 4,
        Stagger = 5,
        Falling = 6,
        Rolling = 7,
    }

    /// <summary>Los cuatro puestos fijos de esbirro, en el orden de aparición aprobado.</summary>
    public enum MinionSlot : byte
    {
        GroundOne = 0,
        GroundTwo = 1,
        BodyOne = 2,
        BodyTwo = 3,
    }

    /// <summary>
    /// Un esbirro tal como lo publica el anfitrión. La posición es de mundo; <see cref="Since"/> y <see cref="Until"/> son
    /// horas del servidor para que cada máquina reproduzca la etapa con su propio reloj.
    /// </summary>
    public struct MinionSnapshot : INetworkSerializable, IEquatable<MinionSnapshot>
    {
        public MinionKind Kind;
        public MinionPhase Phase;
        public Vector3 Position;
        public float Yaw;
        public float WalkMeters;
        public double Since;
        public double Until;
        public ulong Target;
        public byte Variant;

        public bool Active => Kind != MinionKind.None && Phase != MinionPhase.Inactive;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Kind);
            serializer.SerializeValue(ref Phase);
            serializer.SerializeValue(ref Position);
            serializer.SerializeValue(ref Yaw);
            serializer.SerializeValue(ref WalkMeters);
            serializer.SerializeValue(ref Since);
            serializer.SerializeValue(ref Until);
            serializer.SerializeValue(ref Target);
            serializer.SerializeValue(ref Variant);
        }

        public bool Equals(MinionSnapshot other) =>
            Kind == other.Kind && Phase == other.Phase && Position.Equals(other.Position) &&
            Yaw.Equals(other.Yaw) && Since.Equals(other.Since) && Until.Equals(other.Until) &&
            WalkMeters.Equals(other.WalkMeters) && Target == other.Target && Variant == other.Variant;

        public override bool Equals(object obj) => obj is MinionSnapshot other && Equals(other);

        public override int GetHashCode() =>
            HashCode.Combine(Kind, Phase, Position, Yaw, Since, Until, Target, (Variant, WalkMeters));
    }
}
