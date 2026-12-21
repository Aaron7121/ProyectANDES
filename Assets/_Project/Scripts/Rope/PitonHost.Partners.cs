using System;
using System.Collections.Generic;
using Unity.Netcode;

namespace ANDES.Rope
{
    /// <summary>
    /// Un tramo de la cuerda entre compañeros (GDD 4.2, cuerda entre compañeros; pedido por Joel el 21 dic 2026), tal como
    /// lo replica el anfitrión. La cordada va en línea (A–B–C–D, decidido por Joel el 21 dic 2026): cada tramo une a dos
    /// vecinos, y cada uno hace de ancla del otro mientras lo sostienen. De la cuerda solo viajan los tramos (quiénes) y
    /// su resistencia; cada máquina la dibuja.
    /// <para>Resistencia: cada tramo aguanta <see cref="Resistance"/> segundos con alguien colgado de él y entonces se
    /// rompe. Sin carga no se gasta ni se recupera. Se guarda como lo que le quedaba a la hora <see cref="Since"/> y si
    /// desde entonces tiene carga: el anfitrión lo rehace cada vez que cambia, y cada máquina calcula el resto con la hora
    /// del servidor, como la duración de un ancla (<see cref="PitonState"/>).</para>
    /// </summary>
    public struct PartnerTie : INetworkSerializable, IEquatable<PartnerTie>
    {
        /// <summary>Quien ató este tramo: paga el aliento de atarse.</summary>
        public ulong A;

        /// <summary>El compañero al que se ató.</summary>
        public ulong B;

        /// <summary>Segundos que aguanta con carga desde que se ata. El indicador se mide contra esto.</summary>
        public float Resistance;

        /// <summary>Segundos de resistencia que le quedaban a la hora del servidor <see cref="Since"/>.</summary>
        public double Left;

        public double Since;

        /// <summary>Desde <see cref="Since"/> alguien cuelga de este tramo y la resistencia se gasta.</summary>
        public bool Loaded;

        /// <summary>Segundos de resistencia que le quedan a la hora del servidor <paramref name="now"/>.</summary>
        public readonly double Remaining(double now) =>
            Math.Max(0.0, Loaded ? Left - Math.Max(0.0, now - Since) : Left);

        /// <summary>Ese escalador es uno de los dos extremos del tramo.</summary>
        public readonly bool Has(ulong climber) => A == climber || B == climber;

        /// <summary>El otro extremo, visto desde <paramref name="climber"/> (que debe ser uno de los dos).</summary>
        public readonly ulong Other(ulong climber) => climber == A ? B : A;

        /// <summary>Une a esos dos, en cualquier orden.</summary>
        public readonly bool Joins(ulong a, ulong b) => (A == a && B == b) || (A == b && B == a);

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref A);
            serializer.SerializeValue(ref B);
            serializer.SerializeValue(ref Resistance);
            serializer.SerializeValue(ref Left);
            serializer.SerializeValue(ref Since);
            serializer.SerializeValue(ref Loaded);
        }

        public bool Equals(PartnerTie o) =>
            A == o.A && B == o.B && Resistance.Equals(o.Resistance) && Left.Equals(o.Left) && Since.Equals(o.Since) &&
            Loaded == o.Loaded;

        public override bool Equals(object obj) => obj is PartnerTie other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(A, B, Left, Since, Loaded);
    }

    /// <summary>
    /// Cordada entre compañeros en el anfitrión (GDD 4.2; ADR-002: el anfitrión es dueño de las cuerdas y las caídas), sin
    /// red ni escena para las pruebas EditMode. Va en línea: cada escalador lleva como mucho
    /// <see cref="MaxPartnerTies"/> tramos (uno a cada lado) y no se cierran círculos, así que con 4 jugadores cabe una
    /// cordada de los 4 (decidido por Joel el 21 dic 2026). Quien va atado a un ancla no se ata a compañeros, ni al revés.
    /// Atarse no gasta ancla del contador.
    /// </summary>
    public sealed partial class PitonHost
    {
        /// <summary>Tramos por escalador: uno a cada lado de la cordada.</summary>
        public const int MaxPartnerTies = 2;

        readonly List<PartnerTie> partners = new();
        readonly List<ulong> walk = new();

        /// <summary>Los tramos de cuerda entre compañeros que siguen atados.</summary>
        public IReadOnlyList<PartnerTie> Partners => partners;

        /// <summary>Lleva alguna cuerda: la de un ancla o algún tramo entre compañeros.</summary>
        public bool IsRoped(ulong climber) => TieOf(climber) >= 0 || PartnerCountOf(climber) > 0;

        /// <summary>Cuántos tramos lleva ese escalador (0, 1 en un extremo o 2 en medio).</summary>
        public int PartnerCountOf(ulong climber) => CountOf(partners, climber);

        /// <summary>Añade a <paramref name="into"/> los vecinos de cordada de ese escalador.</summary>
        public void NeighborsOf(ulong climber, List<ulong> into) => Neighbors(partners, climber, into);

        /// <summary>Índice del tramo entre esos dos, o -1.</summary>
        public int PartnerTieIndex(ulong a, ulong b)
        {
            for (int i = 0; i < partners.Count; i++)
                if (partners[i].Joins(a, b))
                    return i;
            return -1;
        }

        /// <summary>Están en la misma cordada (unidos por tramos, directa o indirectamente).</summary>
        public bool SameRope(ulong a, ulong b) => Connected(partners, a, b, walk);

        /// <summary>
        /// Ata a <paramref name="climber"/> con <paramref name="other"/>, a <paramref name="distance"/> metros: los dos con
        /// un extremo libre, sin ancla, en cordadas distintas y a no más de <paramref name="radius"/>. Que esté agarrado o
        /// de pie y que el otro no esté fuera de juego lo valida antes <c>Pitons</c>. El aliento lo paga el dueño de
        /// <paramref name="climber"/> al ver el tramo.
        /// </summary>
        public PitonResult TryTiePartner(ulong climber, ulong other, float distance, float radius,
                                         float resistanceSeconds, double now)
        {
            if (climber == other || other == Nobody) return PitonResult.PartnerBusy;
            if (TieOf(climber) >= 0 || PartnerCountOf(climber) >= MaxPartnerTies) return PitonResult.AlreadyTethered;
            if (TieOf(other) >= 0 || PartnerCountOf(other) >= MaxPartnerTies) return PitonResult.PartnerBusy;
            if (SameRope(climber, other)) return PitonResult.SameRope;
            if (distance > radius) return PitonResult.TooFar;
            float resistance = Math.Max(0f, resistanceSeconds);
            partners.Add(new PartnerTie
            {
                A = climber, B = other, Resistance = resistance, Left = resistance, Since = now, Loaded = false,
            });
            return PitonResult.Ok;
        }

        /// <summary>
        /// Alguien empieza o deja de colgar del tramo <paramref name="index"/>: desde ahora la resistencia se gasta o se
        /// queda quieta. True si cambió (hay que publicarlo).
        /// </summary>
        public bool SetLoaded(int index, bool loaded, double now)
        {
            if (index < 0 || index >= partners.Count) return false;
            PartnerTie tie = partners[index];
            if (tie.Loaded == loaded) return false;
            tie.Left = tie.Remaining(now); // lo gastado hasta ahora, al ritmo de antes
            tie.Since = now;
            tie.Loaded = loaded;
            partners[index] = tie;
            return true;
        }

        /// <summary>
        /// Rompe los tramos que se quedaron sin resistencia a la hora <paramref name="now"/>: quien colgaba de él cae (o
        /// lo para otro tramo) y quien estaba agarrado sigue agarrado. Los rotos se añaden a <paramref name="broken"/> si
        /// se da. True si rompió alguno.
        /// </summary>
        public bool BreakWorn(double now, List<PartnerTie> broken = null)
        {
            bool any = false;
            for (int i = partners.Count - 1; i >= 0; i--)
            {
                if (partners[i].Remaining(now) > 0.0) continue;
                broken?.Add(partners[i]);
                partners.RemoveAt(i);
                any = true;
            }
            return any;
        }

        /// <summary>
        /// Quita solo el tramo entre esos dos (se separaron demasiado cayendo con la cuerda floja). True si existía.
        /// </summary>
        public bool UntieSegment(ulong a, ulong b)
        {
            int i = PartnerTieIndex(a, b);
            if (i < 0) return false;
            partners.RemoveAt(i);
            return true;
        }

        // Desata todos los tramos de ese escalador: si iba en medio, la cordada queda partida en dos. True si tenía alguno.
        bool UntiePartner(ulong climber) => partners.RemoveAll(t => t.Has(climber)) > 0;

        // -------------------------------------------------------------------------------------------------------------
        // La forma de la cordada, sobre cualquier lista de tramos: la del anfitrión o la replicada en cada máquina.

        /// <summary>Cuántos tramos de <paramref name="ties"/> tocan a ese escalador.</summary>
        public static int CountOf(IReadOnlyList<PartnerTie> ties, ulong climber)
        {
            int n = 0;
            for (int i = 0; i < ties.Count; i++)
                if (ties[i].Has(climber))
                    n++;
            return n;
        }

        /// <summary>Añade a <paramref name="into"/> los vecinos de ese escalador en <paramref name="ties"/>.</summary>
        public static void Neighbors(IReadOnlyList<PartnerTie> ties, ulong climber, List<ulong> into)
        {
            for (int i = 0; i < ties.Count; i++)
                if (ties[i].Has(climber))
                    into.Add(ties[i].Other(climber));
        }

        /// <summary>
        /// Los escaladores de la cordada de <paramref name="climber"/>, él incluido, en <paramref name="into"/> (que se
        /// vacía antes).
        /// </summary>
        public static void RopeOf(IReadOnlyList<PartnerTie> ties, ulong climber, List<ulong> into)
        {
            into.Clear();
            into.Add(climber);
            for (int k = 0; k < into.Count; k++)
            {
                ulong at = into[k];
                for (int i = 0; i < ties.Count; i++)
                {
                    if (!ties[i].Has(at)) continue;
                    ulong next = ties[i].Other(at);
                    if (!into.Contains(next)) into.Add(next);
                }
            }
        }

        static bool Connected(IReadOnlyList<PartnerTie> ties, ulong a, ulong b, List<ulong> scratch)
        {
            RopeOf(ties, a, scratch);
            return scratch.Contains(b);
        }
    }
}
