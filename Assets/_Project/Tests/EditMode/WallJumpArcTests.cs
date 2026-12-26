using ANDES.Player;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>Curva de los saltos en la pared (Joel, 25 dic 2026). Ejes del cuerpo: x = derecha, y = arriba, −z = fuera.</summary>
    public class WallJumpArcTests
    {
        const float Arc = 0.22f, Bulge = 0.1f, Distance = 2f;

        static Vector3 At(Vector3 direction, float u, float up = 1f) =>
            WallJumpArc.At(direction.normalized * Distance, Vector3.up * up, Vector3.back, Arc, Bulge, u);

        [TestCase(0f, 1f)]
        [TestCase(1f, 0f)]
        [TestCase(-1f, 1f)]
        [TestCase(1f, -1f)]
        public void EmpiezaYTerminaDondeLaRecta(float x, float y)
        {
            var direction = new Vector3(x, y, 0f);
            Assert.Less(At(direction, 0f).magnitude, 1e-5f);
            Assert.Less((At(direction, 1f) - direction.normalized * Distance).magnitude, 1e-5f);
        }

        [Test]
        public void DeLado_SubeYCae()
        {
            float highest = 0f;
            for (float u = 0f; u <= 1f; u += 0.01f) highest = Mathf.Max(highest, At(Vector3.right, u).y);
            Assert.AreEqual(Arc * Distance, highest, 0.001f);
            Assert.Greater(At(Vector3.right, 0.1f).y, 0f);
            Assert.Less(At(Vector3.right, 1f).y - At(Vector3.right, 0.9f).y, -0.05f, "Llega cayendo.");
        }

        [Test]
        public void HaciaArriba_PierdeFuerzaYSePasaMuyPoco()
        {
            float highest = 0f;
            for (float u = 0f; u <= 1f; u += 0.01f) highest = Mathf.Max(highest, At(Vector3.up, u).y);
            Assert.Greater(highest, Distance);
            Assert.Less(highest, Distance * 1.05f);
            Assert.Greater(At(Vector3.up, 0.2f).y, At(Vector3.up, 1f).y - At(Vector3.up, 0.8f).y);
        }

        [Test]
        public void SeSeparaDeLaPared_YVuelve()
        {
            for (float u = 0.05f; u < 1f; u += 0.05f) Assert.Less(At(Vector3.up, u).z, 0f);
            Assert.AreEqual(-Bulge * Distance, At(Vector3.up, 0.5f).z, 1e-4f);
        }

        [Test]
        public void EnUnSuelo_SoloSeSepara() => Assert.AreEqual(0f, At(Vector3.right, 0.5f, up: 0f).y, 1e-5f);

        [Test]
        public void NingunaDireccionPasaDelTopeDeVelocidad()
        {
            const float step = 0.001f;
            float limit = WallJumpArc.PeakSpeed(Arc, Bulge) * Distance;
            for (int degrees = 0; degrees < 360; degrees += 15)
            {
                var direction = new Vector3(Mathf.Sin(degrees * Mathf.Deg2Rad), Mathf.Cos(degrees * Mathf.Deg2Rad), 0f);
                for (float u = 0f; u < 1f; u += 0.05f)
                    Assert.LessOrEqual((At(direction, u + step) - At(direction, u)).magnitude / step, limit * 1.001f);
            }
            Assert.AreEqual(2f, WallJumpArc.PeakSpeed(0f, 0f), "Sin curva, como antes.");
        }

        [Test]
        public void LoQueFaltaPorSubir_NoPasaDeLoQueSubiriaElSalto()
        {
            Vector3 along = Vector3.up * Distance;
            float Left(float u) => WallJumpArc.RiseLeft(along, Vector3.up, Vector3.back, Arc, Bulge, u, Vector3.up);
            Assert.AreEqual(Distance, Left(0f), 0.05f * Distance);
            Assert.AreEqual(0f, Left(1f), 1e-5f, "al final ya solo cae");
            for (float u = 0f; u < 1f; u += 0.1f) Assert.LessOrEqual(Left(u + 0.1f), Left(u) + 1e-4f);
            Assert.AreEqual(Arc * Distance,
                            WallJumpArc.RiseLeft(Vector3.right * Distance, Vector3.up, Vector3.back, Arc, Bulge, 0f, Vector3.up), 0.01f);
        }

        // Dos metros con un toque y cuatro con carga máxima.
        [TestCase(1f, 2.5f, 0.25f)]
        [TestCase(0.1f, 2.5f, 0.1f)]
        [TestCase(1f, 1f, 0f)]
        [TestCase(1f, float.PositiveInfinity, 1f)]
        public void ElTopeRecortaLaCarga_YNoSeCobraDeMas(float charge, float maxDistance, float expected)
        {
            var rates = new WallJumpRates(2f, 0.2f, 4f, 0.4f, 1f, 0.2f, 6f);
            Assert.AreEqual(expected, rates.ChargeWithin(charge, maxDistance), 1e-4f);
        }

        [Test]
        public void LaDireccionViajaEnUnByte()
        {
            for (int degrees = -180; degrees <= 180; degrees += 15)
            {
                var aim = new Vector2(Mathf.Sin(degrees * Mathf.Deg2Rad), Mathf.Cos(degrees * Mathf.Deg2Rad));
                Assert.Less((ClimbSnapshot.UnpackAim(ClimbSnapshot.PackAim(aim)) - aim).magnitude, 0.02f);
            }
        }
    }
}
