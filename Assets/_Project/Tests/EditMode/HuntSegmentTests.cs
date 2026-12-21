using ANDES.Colossus;
using ANDES.Core;
using ANDES.Encounter;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    public class HuntSegmentTests
    {
        [Test]
        public void Wave_CrossesOnceEvenWhenAFrameSkipsTheFront()
        {
            var wave = new GroundImpact { Point = Vector3.forward, ContactTime = 12, CoreRadius = 4,
                Radius = 48, WaveSpeed = 18 };
            var crossings = new WaveCrossings();
            var player = wave.Point + Vector3.right * 22 + Vector3.up;
            Assert.IsFalse(crossings.Reached(wave, 11, 1, wave.Point));
            Assert.IsFalse(crossings.Reached(wave, 12.9, 1, player));
            Assert.AreEqual(22, wave.FrontAt(13));
            Assert.IsTrue(crossings.Reached(wave, 13.2, 1, player));
            Assert.IsFalse(crossings.Reached(wave, 13.4, 1, wave.Point));
            Assert.IsTrue(crossings.Reached(wave, 13.4, 2, player));
            Assert.IsFalse(crossings.Reached(wave, 20, 3, wave.Point + Vector3.left * 49));
            Assert.AreEqual(48, wave.FrontAt(20));
        }

        [Test]
        public void Massive_OnlyRepeatsWhenTheFullSweepFitsBeforeShake()
        {
            var c = new CombatSettings { doubleWaveChance = 1, waveGap = 0 };
            var leg = new HuntSegment { Sequence = 3, Start = 10, Massive = true };
            var attack = c.attacks[0];
            HuntPlanner.ScheduleWaves(ref leg, c, attack, 7, double.PositiveInfinity);
            Assert.GreaterOrEqual(leg.EchoDelay, CombatSettings.MinWarning);
            float sweep = (c.massive.radius - c.massive.coreRadius) / c.WaveSpeed;
            Assert.GreaterOrEqual(leg.Seconds, attack.Windup + leg.EchoDelay + sweep);
            double deadline = leg.End - 0.1;
            HuntPlanner.ScheduleWaves(ref leg, c, attack, 7, deadline);
            Assert.AreEqual(0f, leg.EchoDelay);
            Assert.Less(leg.End, deadline);
            leg.Massive = false;
            HuntPlanner.ScheduleWaves(ref leg, c, attack, 7, double.PositiveInfinity);
            Assert.AreEqual(0f, leg.EchoDelay);
        }

        [Test]
        public void Massive_VariesWithSequenceAndRepeatsWithSameSeed()
        {
            var c = new CombatSettings { doubleWaveChance = 0.5f };
            int doubles = 0;
            for (uint i = 1; i <= 64; i++)
            {
                var leg = new HuntSegment { Sequence = i, Massive = true };
                HuntPlanner.ScheduleWaves(ref leg, c, c.attacks[0], 123, double.PositiveInfinity);
                float delay = leg.EchoDelay;
                if (delay > 0) doubles++;
                HuntPlanner.ScheduleWaves(ref leg, c, c.attacks[0], 123, double.PositiveInfinity);
                Assert.AreEqual(delay, leg.EchoDelay);
            }
            Assert.That(doubles, Is.InRange(1, 63));
        }

        [Test]
        public void Approach_AimsFrontFootThenUsesRearFeetUnderBody()
        {
            var c = new CombatSettings();
            c.attacks[0].contact.center = Vector2.up * 5;
            c.feet = new[] { new FootContact("Rear", 0.5f, 0, -4) };
            Assert.AreEqual(20, HuntPlanner.ApproachDistance(c, 35, 3, true));
            Assert.AreEqual(15, HuntPlanner.ApproachDistance(c, 3, 3, true));
            Assert.AreEqual(12, HuntPlanner.ApproachDistance(c, 0, 3, true));
            Assert.AreEqual(0, HuntPlanner.ApproachDistance(c, 0, 3, false));
        }

        [Test]
        public void Stomp_PicksClosestContactEvenOnSecondCycle()
        {
            var c = new CombatSettings { feet = new[] { new FootContact("Foot", 0.25f, 0, 0) } };
            var leg = new HuntSegment { Travel = 8, To = Vector3.forward * 8, Seconds = 8 };
            double at = HuntPlanner.AimStomp(ref leg, c, Vector3.forward * 5, 4, 1, 0);
            Assert.AreEqual(5, at);
            Assert.AreEqual(1, leg.Stomp);
            Assert.AreEqual(1, leg.StompCycle);
        }

        [Test]
        public void Massive_InterceptsApproachAndRespectsItsOwnInterval()
        {
            var c = new CombatSettings();
            Assert.IsTrue(HuntPlanner.MassiveDue(c, 0, c.openingRange, 0, double.PositiveInfinity));
            Assert.IsFalse(HuntPlanner.MassiveDue(c, 0, 10, 0, double.PositiveInfinity));
            Assert.IsTrue(HuntPlanner.MassiveDue(c, 0, 10, c.firstMassiveDelay, double.PositiveInfinity));
            Assert.IsFalse(HuntPlanner.MassiveDue(c, 1, 50, 100, c.enragedMassiveInterval - 1));
            Assert.IsTrue(HuntPlanner.MassiveDue(c, 1, 50, 100, c.enragedMassiveInterval));
            Assert.IsFalse(HuntPlanner.MassiveDue(c, 0, 50, 100, c.massiveInterval - 1));
            Assert.IsTrue(HuntPlanner.MassiveDue(c, 0, 50, 100, c.massiveInterval));
        }
        [Test]
        public void CrossingTheLoopBoundary_ReportsEachStepOnce_EvenAtLowFrameRate()
        {
            var leg = new HuntSegment { Start = 100, Seconds = 8, WalkStart = 8, Travel = 10 };
            Assert.IsTrue(leg.TryStep(0, 9, 0, out double first));
            Assert.AreEqual(100.8, first, 0.0001);
            Assert.IsTrue(leg.TryStep(0, 9, 1, out double last));
            Assert.AreEqual(leg.End, last);
            Assert.IsFalse(leg.TryStep(0, 9, 2, out _));
            leg.WalkStart = leg.EndWalk;
            leg.Travel = 1;
            Assert.IsFalse(leg.TryStep(0, 9, 0, out _));
            leg.Travel = 0;
            Assert.IsFalse(leg.TryStep(0.2f, 9, 0, out _));
        }

        [Test]
        public void Contact_RotatesAndScalesAroundPlannedPosition()
        {
            var leg = new HuntSegment { Start = 8, Seconds = 4, Turn = 90, To = new Vector3(1, 0, 2) };
            var marker = new FootContact("Front", 0.5f, 0, 5);
            Assert.Less(Vector3.Distance(leg.Contact(marker, 12, 3), new Vector3(16, 0, 2)), 0.001f);
            Assert.AreEqual(leg.Contact(marker, 12, 3), leg.Contact(marker, 15, 3));
            Assert.AreEqual(45, leg.Yaw(10));
        }

        [Test]
        public void Timing_RejectsDangerousSettings()
        {
            var c = new CombatSettings { stepWarning = 0, segmentSeconds = 0 };
            Assert.GreaterOrEqual(c.Warning, 1.5f);
            Assert.Greater(c.Segment, c.Horizon);
            c.attacks[0].windup = 0;
            Assert.GreaterOrEqual(c.attacks[0].Windup, 1.5f);
        }
    }
}
