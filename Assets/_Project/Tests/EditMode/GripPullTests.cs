using ANDES.Player;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>El tirón de lo que se agarra (<see cref="GripPull"/>) y el muelle de los brazos.</summary>
    public class GripPullTests
    {
        static readonly GripPullSettings Settings = new()
        {
            Calm = 2.5f, Hold = 9f, Max = 21f, FadeSeconds = 0.3f, MinSpeed = 0.45f, MaxHoldSeconds = 0.9f, RespiteSeconds = 0.7f,
        };

        static Matrix4x4 At(float x)
        {
            Matrix4x4 m = Matrix4x4.identity;
            m.m03 = x;
            return m;
        }

        // Vaivén de lado con esa aceleración máxima; devuelve cuántos metros se treparía a 1 m/s.
        static float Climb(ref GripPull pull, float acceleration, float seconds, float fps, in GripPullSettings s, double from = 10.0)
        {
            const float w = 2f * Mathf.PI * 1.2f;
            float dt = 1f / fps, climbed = 0f;
            for (float t = 0f; t < seconds; t += dt)
            {
                pull.Step(from + t, dt, At(acceleration / (w * w) * Mathf.Sin(w * t)), Vector3.zero, s);
                climbed += pull.SpeedFactor(s) * dt;
            }
            return climbed;
        }

        [Test]
        public void Quieto_SeTrepaNormal()
        {
            var pull = new GripPull();
            Assert.AreEqual(2f, Climb(ref pull, 0f, 2f, 60f, Settings), 0.02f);
            Assert.AreEqual(PullLevel.Calm, pull.Level);
        }

        [TestCase(30f)]
        [TestCase(60f)]
        [TestCase(144f)]
        public void Moviendose_CuestaMasPeroSeAvanza(float fps)
        {
            var pull = new GripPull();
            float climbed = Climb(ref pull, 6f, 4f, fps, Settings) / 4f;
            Assert.Less(climbed, 0.9f);
            Assert.Greater(climbed, Settings.MinSpeed);
        }

        [Test]
        public void TironFuerte_SoloAguantaYLuegoSuelta()
        {
            var pull = new GripPull();
            Climb(ref pull, 20f, 0.6f, 60f, Settings);
            Assert.AreEqual(PullLevel.Hold, pull.Level);
            Assert.AreEqual(0f, pull.SpeedFactor(Settings));

            Climb(ref pull, 0f, 1.5f, 60f, Settings, 11.0);
            Assert.AreEqual(PullLevel.Calm, pull.Level);
        }

        [Test]
        public void MovimientoQueNoPara_SiempreDejaAvanzar()
        {
            var pull = new GripPull();
            Assert.Greater(Climb(ref pull, 20f, 10f, 60f, Settings) / 10f, 0.1f);
        }

        [Test]
        public void Apagado_NoFrena()
        {
            GripPullSettings off = Settings;
            off.MinSpeed = 1f;
            var pull = new GripPull();
            Assert.IsFalse(off.Enabled);
            Assert.AreEqual(1f, Climb(ref pull, 20f, 1f, 60f, off), 0.03f);
        }

        [Test]
        public void CambiarDeSuperficie_NoEsUnTiron()
        {
            var pull = new GripPull();
            Climb(ref pull, 0f, 0.5f, 60f, Settings);
            pull.Forget();
            for (int i = 0; i < 10; i++) pull.Step(10.6 + i / 60.0, 1f / 60f, At(50f), Vector3.zero, Settings);
            Assert.AreEqual(PullLevel.Calm, pull.Level);
        }

        [TestCase(30f)]
        [TestCase(144f)]
        public void Muelle_LlegaAlEquilibrioYVuelve(float fps)
        {
            Vector3 position = Vector3.zero, speed = Vector3.zero;
            const float frequency = 1.8f;
            float w = 2f * Mathf.PI * frequency;
            for (float t = 0f; t < 3f; t += 1f / fps)
                position = ClimberSwingMath.StepSpring(position, ref speed, Vector3.right * 10f, frequency, 0.45f, 1f / 120f, 1f / fps);
            Assert.AreEqual(10f / (w * w), position.x, 0.002f);
            for (float t = 0f; t < 3f; t += 1f / fps)
                position = ClimberSwingMath.StepSpring(position, ref speed, Vector3.zero, frequency, 0.45f, 1f / 120f, 1f / fps);
            Assert.AreEqual(0f, position.magnitude, 0.002f);
        }
    }
}
