using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Rope
{
    /// <summary>
    /// Un ancla clavada (S4 · B5, issue #88), tal como la replica el anfitrión: dónde está, en el espacio local de la parte
    /// en que se clavó (como el agarre, ADR-002), y cuánto le queda. Quién está atado va aparte (<see cref="RopeTie"/>):
    /// en cordada puede haber varios (GDD 4.2). De la cuerda solo viajan sus extremos; se dibuja en cada máquina.
    /// <para>Duración (GDD 4.2): <see cref="Lifetime"/> segundos con uno atado o ninguno, y con n atados se gasta n veces
    /// más rápido. Se guarda como lo que le quedaba a la hora <see cref="Since"/> y el ritmo desde entonces: el anfitrión
    /// lo rehace cada vez que alguien se ata o se suelta, y cada máquina calcula el resto con la hora del servidor.</para>
    /// </summary>
    public struct PitonState : INetworkSerializable, IEquatable<PitonState>
    {
        /// <summary>Único en la partida: un ancla nueva nunca reutiliza el de otra.</summary>
        public ushort Id;

        /// <summary>El <c>Climbable</c> en que se clavó.</summary>
        public NetworkBehaviourReference Surface;

        /// <summary>Punto del ancla en el espacio local de <see cref="Surface"/>.</summary>
        public Vector3 LocalPosition;

        /// <summary>Quién la clavó.</summary>
        public ulong Placer;

        /// <summary>Segundos que dura desde que se clava, a ritmo 1. El anillo del tiempo se mide contra esto.</summary>
        public float Lifetime;

        /// <summary>Segundos que le quedaban a la hora del servidor <see cref="Since"/>.</summary>
        public double Left;

        public double Since;

        /// <summary>Cuántas veces más rápido se gasta desde <see cref="Since"/>: los atados, como mínimo 1.</summary>
        public byte Rate;

        /// <summary>Segundos que le quedan a la hora del servidor <paramref name="now"/>.</summary>
        public double Remaining(double now) => Math.Max(0.0, Left - Math.Max(0.0, now - Since) * Math.Max(1, (int)Rate));

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Id);
            serializer.SerializeValue(ref Surface);
            serializer.SerializeValue(ref LocalPosition);
            serializer.SerializeValue(ref Placer);
            serializer.SerializeValue(ref Lifetime);
            serializer.SerializeValue(ref Left);
            serializer.SerializeValue(ref Since);
            serializer.SerializeValue(ref Rate);
        }

        public bool Equals(PitonState o) =>
            Id == o.Id && Surface.Equals(o.Surface) && LocalPosition == o.LocalPosition && Placer == o.Placer &&
            Lifetime.Equals(o.Lifetime) && Left.Equals(o.Left) && Since.Equals(o.Since) && Rate == o.Rate;

        public override bool Equals(object obj) => obj is PitonState other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Id, LocalPosition, Left, Since, Rate);
    }

    /// <summary>
    /// Un escalador atado a un ancla (S4 · B5, issue #88; cordada, GDD 4.2). Cada escalador está atado a una como mucho;
    /// a un ancla pueden atarse varios.
    /// </summary>
    public struct RopeTie : INetworkSerializable, IEquatable<RopeTie>
    {
        public ulong Climber;

        /// <summary><see cref="PitonState.Id"/> del ancla.</summary>
        public ushort Piton;

        /// <summary>Se ató al clavarla: no paga el aliento de atarse.</summary>
        public bool ByPlacing;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Climber);
            serializer.SerializeValue(ref Piton);
            serializer.SerializeValue(ref ByPlacing);
        }

        public bool Equals(RopeTie o) => Climber == o.Climber && Piton == o.Piton && ByPlacing == o.ByPlacing;

        public override bool Equals(object obj) => obj is RopeTie other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Climber, Piton, ByPlacing);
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
        /// <summary>El ancla o el compañero están más lejos que el radio para atarse.</summary>
        TooFar = 4,
        /// <summary>Ya no existe: se agotó.</summary>
        Gone = 5,
        /// <summary>El compañero no tiene un extremo libre: va atado a un ancla o ya lleva un tramo a cada lado.</summary>
        PartnerBusy = 6,
        /// <summary>Para atarse a un compañero hay que estar agarrado o de pie.</summary>
        NotSteady = 7,
        /// <summary>El compañero está fuera de juego.</summary>
        PartnerDown = 8,
        /// <summary>Ya están en la misma cordada: atarse cerraría un círculo.</summary>
        SameRope = 9,
    }

    /// <summary>
    /// Lo que decide el anfitrión sobre las anclas (S4 · B5, issue #88; GDD 4.2 y 4.5; ADR-002), sin red ni escena para las
    /// pruebas EditMode: el contador por encuentro, clavar (quien clava queda atado), atarse a una cercana aunque ya tenga
    /// atados (la cordada), soltarse y agotarse, más rápido cuantos más atados. <c>Pitons</c> lo publica en red y valida
    /// antes lo que pide cada cliente (agarre y distancia).
    /// </summary>
    public sealed partial class PitonHost
    {
        /// <summary>Nadie atado.</summary>
        public const ulong Nobody = ulong.MaxValue;

        readonly List<PitonState> pitons = new();
        readonly List<RopeTie> ties = new();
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

        /// <summary>Quién está atado a cuál.</summary>
        public IReadOnlyList<RopeTie> Ties => ties;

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
            int t = TieOf(climber);
            return t >= 0 ? IndexOf(ties[t].Piton) : -1;
        }

        /// <summary>Cuántos están atados a esa ancla.</summary>
        public int TiesOn(ushort id)
        {
            int n = 0;
            foreach (RopeTie t in ties)
                if (t.Piton == id)
                    n++;
            return n;
        }

        /// <summary>Clava un ancla nueva y ata a quien la clavó. Ya validados el agarre y el punto.</summary>
        public PitonResult TryPlace(ulong climber, NetworkBehaviourReference surface, Vector3 localPosition, double now,
                                    float lifetimeSeconds, out PitonState placed)
        {
            placed = default;
            if (IsRoped(climber)) return PitonResult.AlreadyTethered;
            if (Placed >= Max) return PitonResult.NoneLeft;
            float lifetime = Math.Max(0f, lifetimeSeconds);
            placed = new PitonState
            {
                Id = nextId, Surface = surface, LocalPosition = localPosition, Placer = climber, Lifetime = lifetime,
                Left = lifetime, Since = now, Rate = 1,
            };
            nextId = (ushort)(nextId == ushort.MaxValue ? 1 : nextId + 1);
            pitons.Add(placed);
            ties.Add(new RopeTie { Climber = climber, Piton = placed.Id, ByPlacing = true });
            Placed++;
            return PitonResult.Ok;
        }

        /// <summary>
        /// Ata al escalador a un ancla ya clavada a no más de <paramref name="radius"/>, tenga o no otros atados (la cordada,
        /// GDD 4.2). Desde ahí se gasta más rápido. El aliento lo paga el dueño del escalador al ver su atado (ADR-002: el
        /// aliento es suyo).
        /// </summary>
        public PitonResult TryTether(ulong climber, ushort id, float distance, float radius, double now)
        {
            if (IsRoped(climber)) return PitonResult.AlreadyTethered;
            int i = IndexOf(id);
            if (i < 0) return PitonResult.Gone;
            if (distance > radius) return PitonResult.TooFar;
            ties.Add(new RopeTie { Climber = climber, Piton = id, ByPlacing = false });
            Retime(i, now);
            return PitonResult.Ok;
        }

        /// <summary>
        /// Lo suelta de su ancla o de sus tramos de cordada (acción deliberada, reaparición o desconexión): cada tramo se
        /// desata para los dos, y si iba en medio la cordada queda partida en dos. True si estaba atado.
        /// </summary>
        public bool Untether(ulong climber, double now)
        {
            if (UntiePartner(climber)) return true;
            int t = TieOf(climber);
            if (t < 0) return false;
            ushort id = ties[t].Piton;
            ties.RemoveAt(t);
            int i = IndexOf(id);
            if (i >= 0) Retime(i, now);
            return true;
        }

        /// <summary>
        /// Quita las que se agotaron a la hora <paramref name="now"/>, y con ellas sus atados: quien colgaba cae y quien
        /// estaba agarrado sigue agarrado. True si quitó alguna.
        /// </summary>
        public bool Tick(double now)
        {
            bool removed = false;
            for (int i = pitons.Count - 1; i >= 0; i--)
            {
                if (pitons[i].Remaining(now) > 0.0) continue;
                ushort id = pitons[i].Id;
                ties.RemoveAll(t => t.Piton == id);
                pitons.RemoveAt(i);
                removed = true;
            }
            return removed;
        }

        /// <summary>Reinicio del encuentro: sin anclas ni atados y el contador lleno. Los ids siguen creciendo.</summary>
        public void Reset()
        {
            pitons.Clear();
            ties.Clear();
            partners.Clear();
            Placed = 0;
        }

        /// <summary>El aviso que se ve en pantalla (GDD 8: en texto, no solo con un sonido).</summary>
        public static string Describe(PitonResult result) => result switch
        {
            PitonResult.NoneLeft => "No quedan anclas en este encuentro",
            PitonResult.AlreadyTethered => "Ya estás atado: suéltate primero",
            PitonResult.NotGripping => "Agárrate a la pared para clavar un ancla",
            PitonResult.TooFar => "Demasiado lejos para atarte",
            PitonResult.Gone => "Esa ancla ya se soltó",
            PitonResult.PartnerBusy => "Ese compañero no tiene un extremo libre de la cuerda",
            PitonResult.SameRope => "Ya estáis en la misma cordada",
            PitonResult.NotSteady => "Agárrate o ponte de pie para atarte a un compañero",
            PitonResult.PartnerDown => "Tu compañero está fuera de juego",
            _ => "",
        };

        int TieOf(ulong climber)
        {
            for (int t = 0; t < ties.Count; t++)
                if (ties[t].Climber == climber)
                    return t;
            return -1;
        }

        // Lo que le queda, contado al ritmo de hasta ahora (aún guardado en el ancla), y el ritmo desde ahora: uno por
        // atado, como mínimo 1. Se llama justo después de cambiar los atados de esa ancla.
        void Retime(int i, double now)
        {
            PitonState p = pitons[i];
            p.Left = p.Remaining(now);
            p.Since = now;
            p.Rate = (byte)Math.Clamp(TiesOn(p.Id), 1, byte.MaxValue);
            pitons[i] = p;
        }
    }
}
