using ANDES.Rope;
using NUnit.Framework;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>
    /// S4 · B5 (issue #88): lo que decide el anfitrión sobre las anclas (<see cref="PitonHost"/>), sin red ni escena. El
    /// contador por encuentro, que quien clava queda atado, la cordada (varios atados a una, GDD 4.2) y su duración, que
    /// se gasta n veces más rápido con n atados, soltarse, agotarse y el reinicio.
    /// </summary>
    public class PitonHostTests
    {
        const float Lifetime = 60f;
        static readonly NetworkBehaviourReference Surface = default;

        static PitonState Place(PitonHost host, ulong climber, double now)
        {
            Assert.AreEqual(PitonResult.Ok, host.TryPlace(climber, Surface, Vector3.up, now, Lifetime, out PitonState p));
            return p;
        }

        static PitonState Get(PitonHost host, ushort id) => host.Pitons[host.IndexOf(id)];

        [Test]
        public void Place_TiesThePlacerAndCountsAgainstTheEncounter()
        {
            var host = new PitonHost(3);
            PitonState p = Place(host, 1, 10.0);
            Assert.AreEqual(1ul, p.Placer);
            Assert.AreEqual(1, host.TiesOn(p.Id));
            Assert.AreEqual(1ul, host.Ties[0].Climber);
            Assert.IsTrue(host.Ties[0].ByPlacing, "clavar la propia no cuesta aliento");
            Assert.AreEqual(60.0, p.Remaining(10.0), 1e-9);
            Assert.AreEqual(1, host.Placed);
            Assert.AreEqual(2, host.Left);
            Assert.AreEqual(0, host.TetheredTo(1));
        }

        [Test]
        public void Place_TheFourthIsRejectedEvenIfTheOthersExpired()
        {
            var host = new PitonHost(3);
            for (ulong c = 1; c <= 3; c++) Place(host, c, 0.0);
            Assert.IsTrue(host.Tick(Lifetime), "las tres se agotan a los 60 s");
            Assert.AreEqual(0, host.Pitons.Count);
            Assert.AreEqual(0, host.Ties.Count, "al agotarse, sus atados quedan sueltos");
            Assert.AreEqual(PitonResult.NoneLeft, host.TryPlace(4, Surface, Vector3.zero, 61.0, Lifetime, out _));
            Assert.AreEqual(0, host.Left, "el contador es por encuentro, no por anclas vivas");
        }

        [Test]
        public void Place_WhileTetheredIsRejected()
        {
            var host = new PitonHost(3);
            Place(host, 1, 0.0);
            Assert.AreEqual(PitonResult.AlreadyTethered, host.TryPlace(1, Surface, Vector3.zero, 1.0, Lifetime, out _));
            Assert.AreEqual(1, host.Placed, "un rechazo no gasta ancla");
        }

        [Test]
        public void Tether_ToAnAnchorThatAlreadyHasSomeone()
        {
            var host = new PitonHost(3);
            PitonState p = Place(host, 1, 0.0);
            Assert.AreEqual(PitonResult.TooFar, host.TryTether(2, p.Id, 1.6f, 1.5f, 0.0));
            Assert.AreEqual(PitonResult.Ok, host.TryTether(2, p.Id, 1.5f, 1.5f, 0.0), "1,5 m justos valen, aunque haya otro");
            Assert.AreEqual(2, host.TiesOn(p.Id), "la cordada: dos atados a la misma ancla");
            Assert.AreEqual(0, host.TetheredTo(2));
            Assert.IsFalse(host.Ties[1].ByPlacing, "atarse a una ajena cuesta aliento");
            Assert.AreEqual(1, host.Placed, "atarse no gasta ancla");
            Assert.AreEqual(PitonResult.AlreadyTethered, host.TryTether(2, p.Id, 0f, 1.5f, 0.0));
            Assert.AreEqual(PitonResult.Ok, host.TryTether(3, p.Id, 0f, 1.5f, 0.0));
            Assert.AreEqual(PitonResult.Ok, host.TryTether(4, p.Id, 0f, 1.5f, 0.0));
            Assert.AreEqual(4, host.TiesOn(p.Id), "los cuatro escaladores pueden atarse a una");
        }

        [Test]
        public void Lifetime_DrainsNTimesFasterWithNTied()
        {
            var host = new PitonHost(3);
            PitonState p = Place(host, 1, 0.0);
            Assert.AreEqual(50.0, Get(host, p.Id).Remaining(10.0), 1e-9, "uno atado: a ritmo 1");

            Assert.AreEqual(PitonResult.Ok, host.TryTether(2, p.Id, 0f, 1.5f, 10.0));
            Assert.AreEqual(50.0, Get(host, p.Id).Remaining(10.0), 1e-9, "atarse no le quita lo que le quedaba");
            Assert.AreEqual(30.0, Get(host, p.Id).Remaining(20.0), 1e-9, "con dos atados, ×2");

            Assert.AreEqual(PitonResult.Ok, host.TryTether(3, p.Id, 0f, 1.5f, 20.0));
            Assert.AreEqual(PitonResult.Ok, host.TryTether(4, p.Id, 0f, 1.5f, 20.0));
            Assert.AreEqual(10.0, Get(host, p.Id).Remaining(25.0), 1e-9, "con cuatro, ×4");

            Assert.IsTrue(host.Untether(2, 25.0));
            Assert.IsTrue(host.Untether(3, 25.0));
            Assert.IsTrue(host.Untether(4, 25.0));
            Assert.AreEqual(5.0, Get(host, p.Id).Remaining(30.0), 1e-9, "al soltarse vuelve a ritmo 1");

            Assert.IsTrue(host.Untether(1, 30.0));
            Assert.AreEqual(1.0, Get(host, p.Id).Remaining(34.0), 1e-9, "sin nadie atado sigue gastándose a ritmo 1");
            Assert.IsFalse(host.Tick(34.9));
            Assert.IsTrue(host.Tick(35.0));
        }

        [Test]
        public void Lifetime_FourTiedFromTheStartLastFifteenSeconds()
        {
            var host = new PitonHost(3);
            PitonState p = Place(host, 1, 0.0);
            for (ulong c = 2; c <= 4; c++) host.TryTether(c, p.Id, 0f, 1.5f, 0.0);
            Assert.IsFalse(host.Tick(14.9));
            Assert.IsTrue(host.Tick(15.0), "GDD 4.2: con 4, 15 s");
            Assert.AreEqual(-1, host.TetheredTo(3), "al agotarse, todos quedan sueltos");
        }

        [Test]
        public void Tether_ToAnExpiredAnchorIsGone()
        {
            var host = new PitonHost(3);
            PitonState p = Place(host, 1, 0.0);
            Assert.IsTrue(host.Untether(1, 0.0));
            Assert.IsFalse(host.Tick(59.9));
            Assert.IsTrue(host.Tick(60.0));
            Assert.AreEqual(PitonResult.Gone, host.TryTether(2, p.Id, 0f, 1.5f, 60.0));
            Assert.AreEqual(-1, host.TetheredTo(1));
        }

        [Test]
        public void Untether_OnlyWhoIsTethered()
        {
            var host = new PitonHost(3);
            PitonState p = Place(host, 1, 0.0);
            host.TryTether(2, p.Id, 0f, 1.5f, 0.0);
            Assert.IsFalse(host.Untether(3, 1.0));
            Assert.IsTrue(host.Untether(1, 1.0));
            Assert.IsFalse(host.Untether(1, 1.0), "ya suelto");
            Assert.AreEqual(1, host.Pitons.Count, "soltarse no quita el ancla");
            Assert.AreEqual(1, host.TiesOn(p.Id), "el otro sigue atado");
            Assert.AreEqual(0, host.TetheredTo(2));
        }

        [Test]
        public void Reset_GivesTheAnchorsBackAndNeverReusesAnId()
        {
            var host = new PitonHost(2);
            PitonState a = Place(host, 1, 0.0);
            PitonState b = Place(host, 2, 0.0);
            Assert.AreNotEqual(a.Id, b.Id);
            host.Reset();
            Assert.AreEqual(0, host.Pitons.Count);
            Assert.AreEqual(0, host.Ties.Count);
            Assert.AreEqual(2, host.Left);
            Assert.AreEqual(-1, host.TetheredTo(1), "el reinicio suelta a todos");
            PitonState c = Place(host, 1, 100.0);
            Assert.AreNotEqual(a.Id, c.Id, "un ancla nueva no se confunde con una vieja en las copias");
            Assert.AreNotEqual(b.Id, c.Id);
        }

        [Test]
        public void Remaining_CountsDownToZero()
        {
            var host = new PitonHost(3);
            PitonState p = Place(host, 1, 20.0);
            Assert.AreEqual(60.0, p.Remaining(20.0), 1e-9);
            Assert.AreEqual(15.0, p.Remaining(65.0), 1e-9);
            Assert.AreEqual(0.0, p.Remaining(200.0));
        }

        [Test]
        public void Describe_EveryRejectionHasText()
        {
            foreach (PitonResult r in System.Enum.GetValues(typeof(PitonResult)))
                if (r != PitonResult.Ok)
                    Assert.IsNotEmpty(PitonHost.Describe(r), r.ToString());
        }

        // -------------------------------------------------------------------------------------------------------------
        // Cordada entre compañeros, en línea A–B–C–D (GDD 4.2, pedida por Joel el 21 dic 2026).

        const float Resistance = 15f;

        static void TiePartners(PitonHost host, ulong a, ulong b, double now) =>
            Assert.AreEqual(PitonResult.Ok, host.TryTiePartner(a, b, 1f, 2f, Resistance, now));

        static ulong[] NeighborsOf(PitonHost host, ulong climber)
        {
            var list = new System.Collections.Generic.List<ulong>();
            host.NeighborsOf(climber, list);
            list.Sort();
            return list.ToArray();
        }

        [Test]
        public void Partner_TiesBothEndsWithoutSpendingAnAnchor()
        {
            var host = new PitonHost(3);
            Assert.AreEqual(PitonResult.TooFar, host.TryTiePartner(1, 2, 2.1f, 2f, Resistance, 0.0));
            TiePartners(host, 1, 2, 0.0);
            CollectionAssert.AreEqual(new ulong[] { 2 }, NeighborsOf(host, 1));
            CollectionAssert.AreEqual(new ulong[] { 1 }, NeighborsOf(host, 2), "cada uno hace de ancla del otro");
            Assert.AreEqual(1ul, host.Partners[0].A, "quien ata paga el aliento");
            Assert.IsTrue(host.IsRoped(1) && host.IsRoped(2));
            Assert.IsFalse(host.IsRoped(3));
            Assert.AreEqual(0, host.Placed, "atarse a un compañero no gasta ancla del contador");
            Assert.AreEqual(3, host.Left);
        }

        [Test]
        public void Partner_FourInALine()
        {
            var host = new PitonHost(3);
            TiePartners(host, 2, 1, 0.0); // B se ata a A
            TiePartners(host, 3, 2, 0.0); // C se ata a B, por su extremo libre
            TiePartners(host, 4, 3, 0.0); // D se ata a C
            Assert.AreEqual(3, host.Partners.Count);
            Assert.AreEqual(1, host.PartnerCountOf(1), "A va en un extremo");
            Assert.AreEqual(2, host.PartnerCountOf(2), "B va en medio");
            Assert.AreEqual(2, host.PartnerCountOf(3));
            Assert.AreEqual(1, host.PartnerCountOf(4), "D va en el otro extremo");
            CollectionAssert.AreEqual(new ulong[] { 1, 3 }, NeighborsOf(host, 2));
            Assert.IsTrue(host.SameRope(1, 4), "los 4 en la misma cordada");
            var rope = new System.Collections.Generic.List<ulong>();
            PitonHost.RopeOf(host.Partners, 4, rope);
            Assert.AreEqual(4, rope.Count);
        }

        [Test]
        public void Partner_OnlyAtFreeEndsAndNeverInACircle()
        {
            var host = new PitonHost(3);
            TiePartners(host, 2, 1, 0.0);
            TiePartners(host, 3, 2, 0.0); // A–B–C
            Assert.AreEqual(PitonResult.PartnerBusy, host.TryTiePartner(4, 2, 0f, 2f, Resistance, 0.0),
                            "B, en medio, no tiene un extremo libre");
            Assert.AreEqual(PitonResult.SameRope, host.TryTiePartner(1, 3, 0f, 2f, Resistance, 0.0),
                            "atar los dos extremos de la misma cordada cerraría un círculo");
            Assert.AreEqual(PitonResult.AlreadyTethered, host.TryTiePartner(2, 4, 0f, 2f, Resistance, 0.0),
                            "quien ya lleva un tramo a cada lado no ata más");
            Assert.AreEqual(PitonResult.PartnerBusy, host.TryTiePartner(4, 4, 0f, 2f, Resistance, 0.0), "ni a sí mismo");
            TiePartners(host, 4, 1, 0.0); // D por el extremo de A: D–A–B–C
            Assert.IsTrue(host.SameRope(4, 3));
        }

        [Test]
        public void Partner_AnchorOrRopeButNotBoth()
        {
            var host = new PitonHost(3);
            PitonState p = Place(host, 1, 0.0);
            Assert.AreEqual(PitonResult.AlreadyTethered, host.TryTiePartner(1, 2, 0f, 2f, Resistance, 0.0),
                            "atado a un ancla no se ata a un compañero");
            Assert.AreEqual(PitonResult.PartnerBusy, host.TryTiePartner(2, 1, 0f, 2f, Resistance, 0.0),
                            "ni se ata a quien va atado a un ancla");
            TiePartners(host, 2, 3, 0.0);
            Assert.AreEqual(PitonResult.AlreadyTethered, host.TryTether(2, p.Id, 0f, 1.5f, 0.0),
                            "en cordada no se ata a un ancla");
            Assert.AreEqual(PitonResult.AlreadyTethered,
                            host.TryPlace(3, Surface, Vector3.zero, 0.0, Lifetime, out _), "ni la clava");
            Assert.AreEqual(1, host.Placed, "los rechazos no gastan ancla");
        }

        [Test]
        public void Partner_UntieFromTheMiddleSplitsTheRope()
        {
            var host = new PitonHost(3);
            TiePartners(host, 2, 1, 0.0);
            TiePartners(host, 3, 2, 0.0);
            TiePartners(host, 4, 3, 0.0); // A–B–C–D
            Assert.IsTrue(host.Untether(2, 1.0), "B se desata");
            Assert.IsFalse(host.IsRoped(2), "B se desata de los dos lados");
            Assert.IsFalse(host.IsRoped(1), "A queda sin cordada");
            Assert.IsTrue(host.SameRope(3, 4), "C–D sigue atada");
            Assert.AreEqual(1, host.Partners.Count);
            Assert.IsFalse(host.Untether(1, 1.0));
        }

        [Test]
        public void Partner_UntieSegmentLeavesTheRest()
        {
            var host = new PitonHost(3);
            TiePartners(host, 2, 1, 0.0);
            TiePartners(host, 3, 2, 0.0); // A–B–C
            Assert.IsTrue(host.UntieSegment(3, 2), "se suelta solo el tramo B–C");
            Assert.IsFalse(host.UntieSegment(3, 2));
            Assert.IsTrue(host.SameRope(1, 2), "A–B sigue atada");
            Assert.IsFalse(host.IsRoped(3));
        }

        [Test]
        public void Partner_ResistanceDrainsOnlyWhileLoaded()
        {
            var host = new PitonHost(3);
            TiePartners(host, 1, 2, 10.0);
            Assert.AreEqual(15.0, host.Partners[0].Remaining(100.0), 1e-9, "sin carga no se gasta");
            Assert.IsTrue(host.SetLoaded(0, true, 100.0), "uno empieza a colgar");
            Assert.IsFalse(host.SetLoaded(0, true, 101.0), "sin cambio no hay que publicar");
            Assert.AreEqual(11.0, host.Partners[0].Remaining(104.0), 1e-9);
            Assert.IsTrue(host.SetLoaded(0, false, 104.0), "deja de colgar");
            Assert.AreEqual(11.0, host.Partners[0].Remaining(500.0), 1e-9, "sin carga se queda quieta, no se recupera");
            host.SetLoaded(0, true, 500.0);
            Assert.AreEqual(1.0, host.Partners[0].Remaining(510.0), 1e-9);
        }

        [Test]
        public void Partner_EachSegmentBreaksOnItsOwn()
        {
            var host = new PitonHost(3);
            TiePartners(host, 2, 1, 0.0);
            TiePartners(host, 3, 2, 0.0); // A–B–C
            host.SetLoaded(host.PartnerTieIndex(2, 3), true, 0.0); // C cuelga de B
            var broken = new System.Collections.Generic.List<PartnerTie>();
            Assert.IsFalse(host.BreakWorn(14.9, broken));
            Assert.IsTrue(host.BreakWorn(15.0, broken), "a los 15 s con carga se rompe ese tramo");
            Assert.AreEqual(1, broken.Count);
            Assert.IsTrue(broken[0].Joins(2, 3));
            Assert.IsTrue(host.SameRope(1, 2), "el tramo A–B, sin carga, sigue atado");
            Assert.IsFalse(host.IsRoped(3));
            TiePartners(host, 3, 2, 20.0);
            Assert.AreEqual(15.0, host.Partners[host.PartnerTieIndex(2, 3)].Remaining(20.0), 1e-9,
                            "atarse de nuevo da un tramo nuevo");
        }

        [Test]
        public void Partner_ResetUntiesEveryone()
        {
            var host = new PitonHost(3);
            TiePartners(host, 1, 2, 0.0);
            TiePartners(host, 3, 2, 0.0);
            host.Reset();
            Assert.AreEqual(0, host.Partners.Count);
            Assert.IsFalse(host.IsRoped(1) || host.IsRoped(2) || host.IsRoped(3));
        }
    }
}
