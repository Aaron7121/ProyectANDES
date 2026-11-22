using System;
using Unity.Netcode;

namespace ANDES.Colossus
{
    /// <summary>
    /// Fases del coloso: reposo y pose de prueba (B1, issue #67), caminata (B2, issue #68) y la máquina de estados del
    /// encuentro (B3, issue #69): Calma, Despertar, Caos y Resolución. Los valores no se reordenan: viajan por la red.
    /// </summary>
    public enum ColossusPhase : byte
    {
        /// <summary>Quieto en la pose del prefab.</summary>
        Rest = 0,

        /// <summary>Pose de prueba del B1: pasos en el sitio para escalar una pata que se mueve.</summary>
        TestPose = 1,

        /// <summary>Caminata en circuito con pausas de reposo, sin encuentro (B2, issue #68).</summary>
        Walk = 2,

        /// <summary>Tumbado en el inicio del circuito, respirando. Se puede subir.</summary>
        Calm = 3,

        /// <summary>Avisa levantando el cuello y se pone de pie. Al acabar pasa solo a Caos.</summary>
        Awaken = 4,

        /// <summary>La caminata del B2, que empieza en la espera de su primera pausa. Aquí programa la Sacudida el B4.</summary>
        Chaos = 5,

        /// <summary>Frena, apoya las patas y se tumba donde esté (placeholder del GDD 5.1).</summary>
        Resolution = 6,
    }

    /// <summary>
    /// Lo único que el anfitrión replica del coloso (ADR-002, TDD 4.2; ADR-017): fase, hora del servidor en que empieza y
    /// semilla, más la fase anterior y su inicio. Cada máquina calcula la pose a partir de esto y de la hora del servidor;
    /// nunca se envían huesos.
    /// <para>La fase anterior sirve para dos cosas, como el <c>MotionState</c> de la superficie móvil del S2: cada
    /// transición empieza en la pose exacta en que estaba el coloso, sin saltos, y el anfitrión puede programar el cambio
    /// un poco por delante (<see cref="StartTime"/> en el futuro) para que todas las máquinas cambien a la misma hora.
    /// Hasta entonces se ve la fase anterior. Quien entra tarde recibe solo este estado y ve la misma pose que los
    /// demás.</para>
    /// </summary>
    public struct ColossusState : INetworkSerializable, IEquatable<ColossusState>
    {
        public ColossusPhase Phase;

        /// <summary>Hora del servidor en que empieza la fase.</summary>
        public double StartTime;

        /// <summary>Semilla de lo que varía de un encuentro a otro: los intervalos entre Sacudidas (B4, issue #70).</summary>
        public uint Seed;

        /// <summary>Fase anterior: la que se ve antes de <see cref="StartTime"/> y de la que parte la transición.</summary>
        public ColossusPhase FromPhase;

        /// <summary>Hora del servidor en que empezó la fase anterior.</summary>
        public double FromStartTime;

        /// <summary>
        /// Sacudida (S3 · B4, issue #70; ADR-020): hora del servidor en que empieza el aviso de la primera Sacudida de la
        /// serie. Las siguientes salen de la semilla (<see cref="ColossusShake.Interval"/>). La pone el anfitrión al pasar a
        /// Caos y al lanzar una Sacudida con la tecla de depuración; la Resolución la conserva. Solo cuenta en Caos.
        /// </summary>
        public double ShakeTime;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Phase);
            serializer.SerializeValue(ref StartTime);
            serializer.SerializeValue(ref Seed);
            serializer.SerializeValue(ref FromPhase);
            serializer.SerializeValue(ref FromStartTime);
            serializer.SerializeValue(ref ShakeTime);
        }

        public bool Equals(ColossusState o) => Phase == o.Phase && StartTime.Equals(o.StartTime) && Seed == o.Seed &&
                                               FromPhase == o.FromPhase && FromStartTime.Equals(o.FromStartTime) &&
                                               ShakeTime.Equals(o.ShakeTime);

        public override bool Equals(object obj) => obj is ColossusState o && Equals(o);

        public override int GetHashCode() =>
            HashCode.Combine(Phase, StartTime, Seed, FromPhase, FromStartTime, ShakeTime);
    }
}
