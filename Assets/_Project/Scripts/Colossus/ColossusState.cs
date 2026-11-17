using System;
using Unity.Netcode;

namespace ANDES.Colossus
{
    /// <summary>
    /// Fases del coloso: reposo y pose de prueba (B1, issue #67) y caminata (B2, issue #68). La máquina de estados del B3
    /// (issue #69) añade Calma, Despertar, Caos y Resolución. Los valores no se reordenan: viajan por la red.
    /// </summary>
    public enum ColossusPhase : byte
    {
        /// <summary>Quieto en la pose del prefab.</summary>
        Rest = 0,

        /// <summary>Pose de prueba del B1: pasos en el sitio para escalar una pata que se mueve.</summary>
        TestPose = 1,

        /// <summary>Caminata en circuito con pausas de reposo (B2, issue #68).</summary>
        Walk = 2,
    }

    /// <summary>
    /// Lo único que el anfitrión replica del coloso (ADR-002, TDD 4.2; ADR-017): fase, hora del servidor en que empezó y
    /// semilla. Cada máquina calcula la pose a partir de esto y de la hora del servidor; nunca se envían huesos.
    /// </summary>
    public struct ColossusState : INetworkSerializable, IEquatable<ColossusState>
    {
        public ColossusPhase Phase;

        /// <summary>Hora del servidor en que empezó la fase.</summary>
        public double StartTime;

        /// <summary>Semilla de lo que varía de un encuentro a otro (la usarán B3 y B4, issues #69 y #70).</summary>
        public uint Seed;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Phase);
            serializer.SerializeValue(ref StartTime);
            serializer.SerializeValue(ref Seed);
        }

        public bool Equals(ColossusState o) => Phase == o.Phase && StartTime.Equals(o.StartTime) && Seed == o.Seed;
        public override bool Equals(object obj) => obj is ColossusState o && Equals(o);
        public override int GetHashCode() => HashCode.Combine(Phase, StartTime, Seed);
    }
}
