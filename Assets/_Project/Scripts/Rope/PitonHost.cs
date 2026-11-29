using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Rope
{
    /// <summary>
    /// Un ancla clavada (S4 · B5, issue #88), tal como la replica el anfitrión: dónde está, en el espacio local de la parte
    /// en que se clavó (como el agarre, ADR-002), hasta cuándo dura y quién está atado. De la cuerda solo viajan sus
    /// extremos (este punto y el escalador atado); se dibuja en cada máquina.
    /// </summary>
    public struct PitonState : INetworkSerializable, IEquatable<PitonState>
    {
        /// <summary>Único en la partida: un ancla nueva nunca reutiliza el de otra.</summary>
        public ushort Id;

        /// <summary>El <c>Climbable</c> en que se clavó.</summary>
        public NetworkBehaviourReference Surface;

        /// <summary>Punto del ancla en el espacio local de <see cref="Surface"/>.</summary>
        public Vector3 LocalPosition;

        /// <summary>Horas del servidor en que se clavó y en que se agota.</summary>
        public double PlacedAt, ExpiresAt;

        /// <summary>Quién la clavó.</summary>
        public ulong Placer;

        /// <summary>Quién está atado, o <see cref="PitonHost.Nobody"/>. Un atado por ancla en el S4; la cordada, en el S5.</summary>
        public ulong Tethered;

        /// <summary>El atado actual es quien la clavó, al clavarla: no paga el aliento de atarse.</summary>
        public bool TetherByPlacing;

        public bool HasTether => Tethered != PitonHost.Nobody;

        /// <summary>Segundos que le quedan a la hora del servidor <paramref name="now"/>.</summary>
        public double Remaining(double now) => Math.Max(0.0, ExpiresAt - now);

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Id);
            serializer.SerializeValue(ref Surface);
            serializer.SerializeValue(ref LocalPosition);
            serializer.SerializeValue(ref PlacedAt);
            serializer.SerializeValue(ref ExpiresAt);
            serializer.SerializeValue(ref Placer);
            serializer.SerializeValue(ref Tethered);
            serializer.SerializeValue(ref TetherByPlacing);
        }

        public bool Equals(PitonState o) =>
            Id == o.Id && Surface.Equals(o.Surface) && LocalPosition == o.LocalPosition && PlacedAt.Equals(o.PlacedAt) &&
            ExpiresAt.Equals(o.ExpiresAt) && Placer == o.Placer && Tethered == o.Tethered &&
            TetherByPlacing == o.TetherByPlacing;

        public override bool Equals(object obj) => obj is PitonState other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Id, LocalPosition, PlacedAt, Tethered);
    }

    /// <summary>Por qué el anfitrión no dejó clavar o atarse. Se avisa en pantalla a quien lo pidió.</summary>
    public enum PitonResult : byte
    {
        Ok = 0,
        /// <summary>Ya se clavaron las del encuentro.</summary>
        NoneLeft = 1,
        /// <summary>Ya está atado a otra: primero hay que soltarse.</summary>
        AlreadyTethered = 2,
        /// <summary>Para clavar hay que estar agarrado a la parte donde se clava.</summary>
        NotGripping = 3,
        /// <summary>El ancla está más lejos que el radio para atarse.</summary>
        TooFar = 4,
        /// <summary>Otro ya está atado a ella (la cordada llega en el S5).</summary>
        Taken = 5,
        /// <summary>Ya no existe: se agotó.</summary>
        Gone = 6,
    }

    /// <summary>
    /// Lo que decide el anfitrión sobre las anclas (S4 · B5, issue #88; GDD 4.5; ADR-002), sin red ni escena para las
    /// pruebas EditMode: el contador por encuentro, clavar (quien clava queda atado), atarse a una cercana, soltarse y
    /// agotarse. <c>Pitons</c> lo publica en red y valida antes lo que pide cada cliente (agarre y distancia).
    /// </summary>
    public sealed class PitonHost
    {
        /// <summary>Nadie atado.</summary>
        public const ulong Nobody = ulong.MaxValue;

        readonly List<PitonState> pitons = new();
        ushort nextId = 1;

        public PitonHost(int max) => Max = Math.Max(0, max);

        /// <summary>Anclas por encuentro (se relee del ajuste).</summary>
        public int Max { get; set; }

        /// <summary>Anclas clavadas en este encuentro, se hayan agotado o no.</summary>
        public int Placed { get; private set; }

        /// <summary>Las que quedan por clavar.</summary>
        public int Left => Math.Max(0, Max - Placed);

        /// <summary>Las clavadas que aún duran.</summary>
        public IReadOnlyList<PitonState> Pitons => pitons;

        public int IndexOf(ushort id)
        {
            for (int i = 0; i < pitons.Count; i++)
                if (pitons[i].Id == id)
                    return i;
            return -1;
        }

        /// <summary>Índice del ancla a la que está atado el escalador, o -1.</summary>
        public int TetheredTo(ulong climber)
        {
            for (int i = 0; i < pitons.Count; i++)
                if (pitons[i].Tethered == climber)
                    return i;
            return -1;
        }

        /// <summary>Clava un ancla nueva y ata a quien la clavó. Ya validados el agarre y el punto.</summary>
        public PitonResult TryPlace(ulong climber, NetworkBehaviourReference surface, Vector3 localPosition, double now,
                                    float lifetimeSeconds, out PitonState placed)
        {
            placed = default;
            if (TetheredTo(climber) >= 0) return PitonResult.AlreadyTethered;
            if (Placed >= Max) return PitonResult.NoneLeft;
            placed = new PitonState
            {
                Id = nextId, Surface = surface, LocalPosition = localPosition, PlacedAt = now,
                ExpiresAt = now + Math.Max(0f, lifetimeSeconds), Placer = climber, Tethered = climber,
                TetherByPlacing = true,
            };
            nextId = (ushort)(nextId == ushort.MaxValue ? 1 : nextId + 1);
            pitons.Add(placed);
            Placed++;
            return PitonResult.Ok;
        }

        /// <summary>
        /// Ata al escalador a un ancla ya clavada, si está libre y a no más de <paramref name="radius"/>. El aliento lo paga
        /// el dueño del escalador al ver su atado (ADR-002: el aliento es suyo).
        /// </summary>
        public PitonResult TryTether(ulong climber, ushort id, float distance, float radius)
        {
            if (TetheredTo(climber) >= 0) return PitonResult.AlreadyTethered;
            int i = IndexOf(id);
            if (i < 0) return PitonResult.Gone;
            PitonState p = pitons[i];
            if (p.HasTether) return PitonResult.Taken;
            if (distance > radius) return PitonResult.TooFar;
            p.Tethered = climber;
            p.TetherByPlacing = false;
            pitons[i] = p;
            return PitonResult.Ok;
        }

        /// <summary>Lo suelta de su ancla (acción deliberada, reaparición o desconexión). True si estaba atado.</summary>
        public bool Untether(ulong climber)
        {
            int i = TetheredTo(climber);
            if (i < 0) return false;
            PitonState p = pitons[i];
            p.Tethered = Nobody;
            p.TetherByPlacing = false;
            pitons[i] = p;
            return true;
        }

        /// <summary>Quita las que se agotaron a la hora <paramref name="now"/>. True si quitó alguna.</summary>
        public bool Tick(double now)
        {
            int removed = pitons.RemoveAll(p => now >= p.ExpiresAt);
            return removed > 0;
        }

        /// <summary>Reinicio del encuentro: sin anclas y el contador lleno. Los ids siguen creciendo.</summary>
        public void Reset()
        {
            pitons.Clear();
            Placed = 0;
        }

        /// <summary>El aviso que se ve en pantalla (GDD 8: en texto, no solo con un sonido).</summary>
        public static string Describe(PitonResult result) => result switch
        {
            PitonResult.NoneLeft => "No quedan anclas en este encuentro",
            PitonResult.AlreadyTethered => "Ya estás atado: suéltate primero",
            PitonResult.NotGripping => "Agárrate a la pared para clavar un ancla",
            PitonResult.TooFar => "El ancla está demasiado lejos para atarte",
            PitonResult.Taken => "Esa ancla ya tiene a alguien atado",
            PitonResult.Gone => "Esa ancla ya se soltó",
            _ => "",
        };
    }
}
