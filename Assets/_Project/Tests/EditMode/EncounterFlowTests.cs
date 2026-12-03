using System.Collections.Generic;
using ANDES.Encounter;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>
    /// S4 · B3 (issue #84): transiciones del encuentro (<see cref="EncounterFlow"/>), sin red ni escena. Preparación →
    /// En curso → Victoria o Derrota → Fin, el reinicio, las caídas y el despertar por cercanía.
    /// </summary>
    public class EncounterFlowTests
    {
        static EncounterState InProgress(double began)
        {
            Assert.IsTrue(EncounterFlow.TryBegin(EncounterFlow.Prepare(0.0), began, out EncounterState s));
            return s;
        }

        [Test]
        public void Begin_OnlyFromPreparation()
        {
            EncounterState s = InProgress(12.0);
            Assert.AreEqual(EncounterPhase.InProgress, s.Phase);
            Assert.AreEqual(12.0, s.BeganAt);
            Assert.AreEqual(12.0, s.StartTime);
            Assert.AreEqual(0, s.Falls);
            Assert.IsFalse(EncounterFlow.TryBegin(s, 20.0, out EncounterState same));
            Assert.AreEqual(s, same, "sin cambio");
        }

        [TestCase(true, EncounterPhase.Victory)]
        [TestCase(false, EncounterPhase.Defeat)]
        public void Finish_KeepsTheResultAndTheSecondsSinceItBegan(bool victory, EncounterPhase result)
        {
            EncounterState s = InProgress(10.0);
            Assert.IsTrue(EncounterFlow.TryCountFall(s, out s));
            Assert.IsTrue(EncounterFlow.TryFinish(s, 95.5, victory, out EncounterState done));
            Assert.AreEqual(result, done.Phase);
            Assert.AreEqual(result, done.Result);
            Assert.AreEqual(95.5, done.StartTime, "la hora exacta del resultado, no la del frame");
            Assert.AreEqual(85.5f, done.Seconds, 1e-4f);
            Assert.AreEqual(1, done.Falls);
            Assert.AreEqual(victory, done.Won);
            Assert.IsFalse(EncounterFlow.TryFinish(done, 100.0, !victory, out _), "un solo resultado");
            Assert.IsFalse(EncounterFlow.TryFinish(EncounterFlow.Prepare(0.0), 5.0, true, out _), "sin empezar no hay resultado");
        }

        [Test]
        public void End_ArrivesAfterTheResultSecondsAndKeepsTheResult()
        {
            Assert.IsTrue(EncounterFlow.TryFinish(InProgress(0.0), 60.0, true, out EncounterState won));
            Assert.IsFalse(EncounterFlow.TryEnd(won, 65.999, 6f, out _));
            Assert.IsTrue(EncounterFlow.TryEnd(won, 70.0, 6f, out EncounterState end));
            Assert.AreEqual(EncounterPhase.End, end.Phase);
            Assert.AreEqual(66.0, end.StartTime, "a la hora exacta: resultado + segundos");
            Assert.AreEqual(EncounterPhase.Victory, end.Result);
            Assert.IsTrue(end.Won);
            Assert.AreEqual(60f, end.Seconds);
            Assert.IsFalse(EncounterFlow.TryEnd(end, 200.0, 6f, out _));
            Assert.IsFalse(EncounterFlow.TryEnd(InProgress(0.0), 200.0, 6f, out _), "En curso no termina solo");
        }

        [Test]
        public void Falls_CountOnlyWhileInProgress()
        {
            Assert.IsFalse(EncounterFlow.TryCountFall(EncounterFlow.Prepare(0.0), out _), "en Preparación no cuenta");
            EncounterState s = InProgress(0.0);
            for (int i = 0; i < 3; i++) Assert.IsTrue(EncounterFlow.TryCountFall(s, out s));
            Assert.AreEqual(3, s.Falls);
            Assert.IsTrue(EncounterFlow.TryFinish(s, 30.0, false, out EncounterState lost));
            Assert.IsFalse(EncounterFlow.TryCountFall(lost, out _), "tras el resultado no cuenta");
        }

        [Test]
        public void Restart_FromAnyPhaseButPreparationClearsEverything()
        {
            EncounterState s = InProgress(5.0);
            Assert.IsTrue(EncounterFlow.TryCountFall(s, out s));
            Assert.IsTrue(EncounterFlow.TryFinish(s, 50.0, true, out EncounterState won));
            Assert.IsTrue(EncounterFlow.TryEnd(won, 60.0, 6f, out EncounterState end));
            foreach (EncounterState from in new[] { s, won, end })
            {
                Assert.IsTrue(EncounterFlow.TryRestart(from, 100.0, out EncounterState r), from.Phase.ToString());
                Assert.AreEqual(EncounterFlow.Prepare(100.0), r);
                Assert.AreEqual(0, r.Falls);
                Assert.IsFalse(r.Won);
            }
            Assert.IsFalse(EncounterFlow.TryRestart(EncounterFlow.Prepare(3.0), 100.0, out _));
        }

        [Test]
        public void Elapsed_RunsInProgressAndStopsAtTheResult()
        {
            EncounterState s = InProgress(10.0);
            Assert.AreEqual(0f, EncounterFlow.Elapsed(EncounterFlow.Prepare(0.0), 50.0));
            Assert.AreEqual(25f, EncounterFlow.Elapsed(s, 35.0), 1e-4f);
            Assert.IsTrue(EncounterFlow.TryFinish(s, 40.0, false, out EncounterState lost));
            Assert.AreEqual(30f, EncounterFlow.Elapsed(lost, 500.0), 1e-4f, "parado en el resultado");
        }

        [Test]
        public void Awaken_WhenSomeoneIsWithinTheRadiusOfTheHead()
        {
            var head = new Vector3(0f, 2f, 20f);
            var points = new List<Vector3> { new(0f, 0f, 0f), new(0f, 1f, 30.5f) };
            Assert.IsFalse(EncounterFlow.AnyWithin(points, head, 10f), "a 10,55 m");
            points.Add(new Vector3(6f, 2f, 28f)); // a 10 m justos
            Assert.IsTrue(EncounterFlow.AnyWithin(points, head, 10f));
            Assert.IsFalse(EncounterFlow.AnyWithin(new List<Vector3>(), head, 10f), "sin escaladores no despierta");
        }

        [Test]
        public void Defeat_OnlyWhenThereAreClimbersAndAllAreDown()
        {
            Assert.IsFalse(EncounterFlow.AllDown(new List<bool>()), "sin escaladores no hay derrota");
            Assert.IsFalse(EncounterFlow.AllDown(new List<bool> { true, false }));
            Assert.IsTrue(EncounterFlow.AllDown(new List<bool> { true, true }));
        }

        [TestCase(0f, "0:00")]
        [TestCase(59.9f, "0:59")]
        [TestCase(83.4f, "1:23")]
        [TestCase(600f, "10:00")]
        public void Clock_MinutesAndSeconds(float seconds, string text) =>
            Assert.AreEqual(text, EncounterFlow.Clock(seconds));
    }
}
