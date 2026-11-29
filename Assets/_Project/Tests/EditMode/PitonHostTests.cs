using ANDES.Rope;
using NUnit.Framework;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>
    /// S4 · B5 (issue #88): lo que decide el anfitrión sobre las anclas (<see cref="PitonHost"/>), sin red ni escena. El
    /// contador por encuentro, que quien clava queda atado, atarse a una libre y cercana, soltarse, agotarse y el reinicio.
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

        [Test]
        public void Place_TiesThePlacerAndCountsAgainstTheEncounter()
        {
            var host = new PitonHost(3);
            PitonState p = Place(host, 1, 10.0);
            Assert.AreEqual(1ul, p.Tethered);
            Assert.AreEqual(1ul, p.Placer);
            Assert.IsTrue(p.TetherByPlacing, "clavar la propia no cuesta aliento");
            Assert.AreEqual(70.0, p.ExpiresAt);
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
        public void Tether_ToAFreeAnchorWithinTheRadius()
        {
            var host = new PitonHost(3);
            PitonState p = Place(host, 1, 0.0);
            Assert.AreEqual(PitonResult.Taken, host.TryTether(2, p.Id, 0.5f, 1.5f), "una persona por ancla en el S4");

            Assert.IsTrue(host.Untether(1));
            Assert.AreEqual(PitonResult.TooFar, host.TryTether(2, p.Id, 1.6f, 1.5f));
            Assert.AreEqual(PitonResult.Ok, host.TryTether(2, p.Id, 1.5f, 1.5f), "1,5 m justos valen");
            PitonState now = host.Pitons[host.IndexOf(p.Id)];
            Assert.AreEqual(2ul, now.Tethered);
            Assert.IsFalse(now.TetherByPlacing, "atarse a una ajena cuesta aliento");
            Assert.AreEqual(1ul, now.Placer);
            Assert.AreEqual(PitonResult.AlreadyTethered, host.TryTether(2, p.Id, 0f, 1.5f));
        }

        [Test]
        public void Tether_ToAnExpiredAnchorIsGone()
        {
            var host = new PitonHost(3);
            PitonState p = Place(host, 1, 0.0);
            Assert.IsTrue(host.Untether(1));
            Assert.IsFalse(host.Tick(59.9));
            Assert.IsTrue(host.Tick(60.0));
            Assert.AreEqual(PitonResult.Gone, host.TryTether(2, p.Id, 0f, 1.5f));
            Assert.AreEqual(-1, host.TetheredTo(1));
        }

        [Test]
        public void Untether_OnlyWhoIsTethered()
        {
            var host = new PitonHost(3);
            Place(host, 1, 0.0);
            Assert.IsFalse(host.Untether(2));
            Assert.IsTrue(host.Untether(1));
            Assert.IsFalse(host.Untether(1), "ya suelto");
            Assert.AreEqual(1, host.Pitons.Count, "soltarse no quita el ancla");
            Assert.IsFalse(host.Pitons[0].HasTether);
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
    }
}
