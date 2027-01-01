using ANDES.Player;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>Recorrido de la raíz al coronar y al levantarse de un lomo (fase 5 del plan de animación).</summary>
    public class MantlePathTests
    {
        const float Seconds = 0.7f, ExitSpeed = 1.5f, Wall = 0.45f;
        static readonly Vector3 From = new(2f, 1f, -3f), To = new(2f, 2.3f, -1.95f); // mira hacia +Z

        static Vector3 At(float u, bool lying = false) => MantlePath.Evaluate(From, To, u, lying, ExitSpeed, Seconds, out _);

        [TestCase(false)]
        [TestCase(true)]
        public void EmpiezaYTerminaEnSuSitio(bool lying)
        {
            Assert.Less((At(0f, lying) - From).magnitude, 1e-4f);
            Assert.Less((At(1f, lying) - To).magnitude, 1e-4f);
            MantlePath.Evaluate(From, To, 0f, lying, ExitSpeed, Seconds, out float start);
            MantlePath.Evaluate(From, To, 1f, lying, ExitSpeed, Seconds, out float end);
            Assert.AreEqual(0f, start);
            Assert.AreEqual(1f, end);
        }

        [Test]
        public void NoPasaPorEncimaHastaHaberSubido()
        {
            for (float u = 0f; u <= 1f; u += 0.01f)
            {
                Vector3 p = At(u);
                if (p.z - From.z > Wall) Assert.Greater(p.y, To.y - 0.02f, $"A {u:0.00} atraviesa la esquina.");
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void NuncaRetrocedeNiSePasa(bool lying)
        {
            Vector3 last = At(0f, lying);
            for (float u = 0.01f; u <= 1f; u += 0.01f)
            {
                Vector3 p = At(u, lying);
                Assert.GreaterOrEqual(p.y, last.y - 1e-5f);
                Assert.GreaterOrEqual(p.z, last.z - 1e-5f);
                Assert.LessOrEqual(p.y, To.y + 1e-4f);
                Assert.LessOrEqual(p.z, To.z + 1e-4f);
                last = p;
            }
        }

        [Test]
        public void SaleConVelocidad_ParaSeguirAndando()
        {
            const float step = 0.005f;
            float speed = (At(1f) - At(1f - step)).magnitude / (step * Seconds);
            Assert.AreEqual(ExitSpeed, speed, 0.1f);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Bordes bajos: se empieza con el movimiento ya avanzado (Joel, 25 dic 2026).

        [Test]
        public void UnBordeBajo_EmpiezaMasAdelante()
        {
            Assert.AreEqual(0f, MantlePath.StartFor(MantlePath.ClipRise));
            Assert.AreEqual(0f, MantlePath.StartFor(1.5f));
            float last = 0f;
            for (float height = 1.25f; height >= 0.3f; height -= 0.05f)
            {
                float start = MantlePath.StartFor(height);
                Assert.Greater(start, last);
                last = start;
            }
            Assert.Less(last, 0.62f, "Aún con las manos en el borde.");
        }

        [TestCase(0.5f)]
        [TestCase(0.9f)]
        [TestCase(1.2f)]
        public void EmpezandoMasAdelante_LeQuedaPorSubirLoMismoQueAlClip(float height)
        {
            float start = MantlePath.StartFor(height);
            Vector3 low = To - new Vector3(0f, height, To.z - From.z), full = To - new Vector3(0f, MantlePath.ClipRise, To.z - From.z);
            Assert.Less((MantlePath.Evaluate(low, To, start, false, ExitSpeed, Seconds, out _, start) - low).magnitude, 1e-4f);
            Assert.Less((MantlePath.Evaluate(low, To, 1f, false, ExitSpeed, Seconds, out _, start) - To).magnitude, 1e-4f);
            for (float u = start; u <= 1f; u += 0.02f)
            {
                float now = MantlePath.Evaluate(low, To, u, false, ExitSpeed, Seconds, out _, start).y;
                float clip = MantlePath.Evaluate(full, To, u, false, ExitSpeed, Seconds, out _).y;
                Assert.AreEqual(clip, now, 0.005f);
            }
        }

        [Test]
        public void LlegaALaCaraConLaVelocidadQueTraia_YSePara()
        {
            const float speed = 3.1f, seconds = 0.18f, gap = speed * seconds / 2f, step = 0.001f;
            Assert.AreEqual(speed, gap * (1f - MantlePath.Remaining(step, seconds)) / step, 0.05f);
            Assert.AreEqual(0f, MantlePath.Remaining(seconds, seconds));
            Assert.AreEqual(0f, MantlePath.Remaining(2f * seconds, seconds));
        }

        [Test]
        public void AlSujetarseCayendo_CedePocoYVuelve()
        {
            float lowest = 0f;
            for (float t = 0f; t <= 0.3f; t += 0.005f) lowest = Mathf.Min(lowest, MantlePath.Give(-7f, t, 0.16f));
            Assert.Less(lowest, -0.1f);
            Assert.Greater(lowest, -0.2f);
            Assert.AreEqual(0f, MantlePath.Give(-7f, 0.16f, 0.16f));
        }
    }
}
