using ANDES.Player;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>Escalar por debajo (<see cref="RoofPose"/>).</summary>
    public class RoofPoseTests
    {
        static float Toward(float degrees) => Mathf.Sin(degrees * Mathf.Deg2Rad);

        static Vector3 Rotate(Quaternion q, Vector3 v)
        {
            var u = new Vector3(q.x, q.y, q.z);
            Vector3 t = 2f * Vector3.Cross(u, v);
            return v + q.w * t + Vector3.Cross(u, t);
        }

        [TestCase(-40f, 0f)]
        [TestCase(0f, 0f)]
        [TestCase(15f, 0f)]
        [TestCase(30f, 0.5f)]
        [TestCase(45f, 1f)]
        [TestCase(90f, 1f)]
        public void PesoSegunElAngulo(float degrees, float expected) =>
            Assert.AreEqual(expected, RoofPose.Weight(Toward(degrees), 15f, 45f), 0.001f);

        [TestCase(0.3f, 0.42f)]
        [TestCase(0.2f, 0.35f)]
        [TestCase(0.5f, 0.6f)]
        public void EnElTope_LaCabezaTocaSinEntrar(float ahead, float below)
        {
            const float surface = 0.05f, radius = 0.25f;
            float pitch = RoofPose.MaxPitch(ahead, below, surface, radius);
            Assert.Greater(pitch, 0f);
            float depth = below * Mathf.Cos(pitch) - ahead * Mathf.Sin(pitch) + surface;
            Assert.AreEqual(radius, depth, 0.001f);
        }

        [Test]
        public void SinSitio_NoCae() => Assert.AreEqual(0f, RoofPose.MaxPitch(0.5f, 0.1f, 0.05f, 0.25f));

        [TestCase(30f)]
        [TestCase(144f)]
        public void ElGiroNoDaTironNiSePasa(float fps)
        {
            float value = 1f, speed = 0f, dt = 1f / fps, last = 1f;
            for (float t = 0f; t < 0.4f - 0.5f * dt; t += dt)
            {
                value = RoofPose.Settle(value, ref speed, 0.4f, dt);
                Assert.LessOrEqual(value, last);
                Assert.GreaterOrEqual(value, 0f);
                if (t == 0f) Assert.Greater(value, 0.9f); // sale parado, no de golpe
                last = value;
            }
            Assert.AreEqual(0.05f, value, 0.005f);
        }

        // De pie mirando a +Z a tumbado bajo el techo con la cabeza hacia +Z: media vuelta entera.
        static readonly Quaternion HalfTurn = new(0f, 0.70710678f, 0.70710678f, 0f);

        [TestCase(1f)]
        [TestCase(-1f)]
        public void MediaVuelta_VaPorElLadoQueSePide(float side)
        {
            Quaternion turn = RoofPose.Choose(HalfTurn, side);
            Vector3 half = Rotate(RoofPose.Partial(turn, 0.5f), Vector3.up);
            Assert.Greater(half.x * side, 0.5f);
            Vector3 full = Rotate(RoofPose.Partial(turn, 1f), Vector3.up);
            Assert.AreEqual(1f, full.z, 0.001f);
            Assert.AreEqual(1f, Rotate(RoofPose.Partial(turn, 0f), Vector3.up).y, 0.001f);
        }
    }
}
