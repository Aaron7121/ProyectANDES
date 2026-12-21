using ANDES.Encounter;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    public class HuntPerceptionTests
    {
        HuntPerception hunt;
        HuntSettings settings;
        HuntView view;

        [SetUp]
        public void SetUp()
        {
            hunt = new HuntPerception();
            settings = new HuntSettings
            {
                sightRange = 30f, enragedSightRange = 50f, halfAngle = 60f, proximity = 8f,
                focusSeconds = 3f, switchMargin = 4f, memorySeconds = 5f, persistentPursuit = false,
            };
            view = new HuntView { Forward = Vector3.forward, Seed = 7, PointCount = 3 };
        }

        static HuntContact At(ulong id, float z, bool blocked = false, bool riding = false, bool down = false) =>
            new() { Id = id, Point = Vector3.forward * z, Blocked = blocked, Riding = riding, Down = down };

        HuntGoal Step(double now, params HuntContact[] contacts) => hunt.Choose(view, contacts, now, settings);

        [Test]
        public void BuscaAlMasCercanoSinAtacarACiegas()
        {
            settings.persistentPursuit = true;
            HuntGoal goal = Step(0, At(2, -55), At(1, -45), At(3, 1, riding: true), At(4, 2, down: true));
            Assert.AreEqual(HuntMode.Search, goal.Mode);
            Assert.AreEqual(1UL, goal.TargetId);
            Assert.IsFalse(goal.CanAttack);
            Assert.AreEqual(-60f, Step(1, At(1, -60)).Point.z);
            Assert.IsTrue(Step(2, At(1, 12)).CanAttack);
            Assert.AreEqual(HuntMode.Patrol, Step(3, At(1, 12, riding: true)).Mode);
        }

        [Test]
        public void Vision_SoloDelanteSinObstaculo()
        {
            Assert.AreEqual(HuntMode.Patrol, Step(0, At(0, -20), At(1, 15, blocked: true)).Mode);
            HuntGoal found = Step(1, At(0, -20), At(1, 15));
            Assert.IsTrue(found.Visible && found.CanAttack);
            Assert.AreEqual(1UL, found.TargetId);
        }

        [Test]
        public void OyeDetrasPeroNoAtacaATravesDeLaPared()
        {
            HuntGoal heard = Step(0, At(0, -5, blocked: true));
            Assert.IsTrue(heard.HasGoal);
            Assert.AreEqual(HuntMode.Track, heard.Mode);
            Assert.IsFalse(heard.Visible);
            Assert.IsFalse(heard.CanAttack);
        }

        [Test]
        public void ElEmpateNoDependeDelOrdenDeRegistro()
        {
            Assert.AreEqual(0UL, Step(0, At(2, 10), At(0, 10)).TargetId);
            hunt.Reset();
            Assert.AreEqual(0UL, Step(0, At(0, 10), At(2, 10)).TargetId);
        }

        [Test]
        public void MantieneAtencionYExigeVentajaParaCambiar()
        {
            Assert.AreEqual(1UL, Step(0, At(1, 15), At(2, 20)).TargetId);
            Assert.AreEqual(1UL, Step(2, At(2, 5), At(1, 15)).TargetId);
            Assert.AreEqual(1UL, Step(4, At(1, 15), At(2, 14)).TargetId);
            Assert.AreEqual(2UL, Step(5, At(1, 15), At(2, 10)).TargetId);
        }

        [Test]
        public void OtroJugadorCercanoPuedeDistraerloTrasUnaPersecucionLarga()
        {
            HuntContact first = At(1, 10), other = At(2, 12);
            Assert.AreEqual(1UL, Step(0, first, other).TargetId);
            Assert.AreEqual(1UL, Step(11, first, other).TargetId);
            Assert.AreEqual(2UL, Step(12, first, other).TargetId);
            Assert.AreEqual(2UL, Step(13, first, other).TargetId);
        }

        [Test]
        public void BuscaSoloEnLaUltimaPosicionYOlvida()
        {
            HuntGoal first = Step(1, At(3, 22));
            HuntGoal lost = Step(2, At(3, 19, blocked: true));
            Assert.AreEqual(HuntMode.Search, lost.Mode);
            Assert.AreEqual(first.Point, lost.Point);
            Assert.IsFalse(lost.CanAttack);
            Assert.AreEqual(HuntMode.Patrol, Step(6, At(3, 18, blocked: true)).Mode);
        }

        [Test]
        public void DescartaIncapacitadosDesconectadosYSubidosSinEsperar()
        {
            Step(0, At(0, 6));
            Assert.AreEqual(2UL, Step(1, At(0, 5, down: true), At(2, 12)).TargetId);
            Assert.AreEqual(HuntMode.Patrol, Step(2, At(2, 5, riding: true)).Mode);
            Step(3, At(2, 5));
            Assert.AreEqual(HuntMode.Patrol, Step(4).Mode);
        }

        [Test]
        public void PuntosYEscaladoresAumentanLaAlerta()
        {
            HuntContact far = At(1, 39);
            Assert.AreEqual(HuntMode.Patrol, Step(0, far).Mode);
            view.Activated = 1;
            HuntGoal alerted = Step(1, far);
            Assert.IsTrue(alerted.Visible);
            Assert.AreEqual(0.5f, alerted.Aggression);
            view.Charging = 1;
            Assert.Greater(Step(2, far, At(2, 5, riding: true)).Aggression, alerted.Aggression);
            view.Activated = 2;
            Assert.AreEqual(1f, Step(3, far).Aggression);
        }

        [Test]
        public void PatrullaConTodosEncimaYCambiaDestinoAlLlegar()
        {
            HuntContact rider = At(0, 2, riding: true);
            HuntGoal first = Step(0, rider);
            Assert.AreEqual(HuntMode.Patrol, first.Mode);
            Assert.IsFalse(first.CanAttack);
            Assert.AreEqual(first.Point, Step(1, rider).Point);
            view.Center = first.Point;
            Assert.AreNotEqual(first.Point, Step(2, rider).Point);
            hunt.Reset();
            Assert.AreEqual(first.Point, Step(3, rider).Point);
        }
    }
}
