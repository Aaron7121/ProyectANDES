using ANDES.Player;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>
    /// B8 (issue #49, ADR-010): orientación del escalador sobre caras de cualquier ángulo. En una pared manda la vertical;
    /// en un suelo o un techo se conserva la orientación con que se llega, trasladada por el borde. Las normales apuntan
    /// hacia el escalador: la cara delantera de un bloque mira a -Z (Vector3.back).
    /// </summary>
    public class ClimbFrameTests
    {
        const float Limit = 45f; // walkableSlopeLimit inicial de MovementTuning
        const float Tolerance = 1f; // grados

        static void AssertDirection(Vector3 expected, Vector3 actual, string message = null) =>
            Assert.That(Vector3.Angle(expected, actual), Is.LessThan(Tolerance), message);

        // Empinada o no

        [TestCase(0f, false)]
        [TestCase(45f, false)]
        [TestCase(46f, true)]
        [TestCase(90f, true)]
        [TestCase(134f, true)]
        [TestCase(135f, false)]
        [TestCase(180f, false)]
        public void EsEmpinada(float slopeDegrees, bool steep)
        {
            Vector3 normal = Quaternion.Euler(slopeDegrees, 0f, 0f) * Vector3.up;
            Assert.AreEqual(steep, ClimbFrame.IsSteep(normal, Limit));
        }

        // Arriba del cuerpo

        [Test]
        public void EnUnaPared_ArribaEsLaVertical()
        {
            // Aunque llegue de lado (por ejemplo, tras doblar un costado), en la pared se endereza.
            Vector3 up = ClimbFrame.BodyUp(Vector3.back, Vector3.right, Vector3.forward, Limit);
            AssertDirection(Vector3.up, up);
        }

        [Test]
        public void EnUnVoladizo_ArribaEsLaVerticalProyectada()
        {
            Vector3 normal = Quaternion.Euler(-20f, 0f, 0f) * Vector3.back; // cara que mira 20° hacia abajo
            Vector3 up = ClimbFrame.BodyUp(normal, Vector3.zero, Vector3.forward, Limit);
            Assert.That(Vector3.Dot(up, Vector3.up), Is.GreaterThan(0.9f));
            Assert.That(Vector3.Dot(up, normal), Is.EqualTo(0f).Within(1e-4f), "En el plano de la cara.");
        }

        [Test]
        public void EnUnSuelo_ConservaLaOrientacionConQueLlega()
        {
            Vector3 up = ClimbFrame.BodyUp(Vector3.up, Vector3.right, Vector3.forward, Limit);
            AssertDirection(Vector3.right, up);
        }

        [Test]
        public void EnUnSuelo_SinOrientacion_UsaLaDeReserva()
        {
            // Al agarrar un suelo estando de pie: la cabeza hacia donde miraba.
            Vector3 up = ClimbFrame.BodyUp(Vector3.up, Vector3.up, Vector3.forward, Limit);
            AssertDirection(Vector3.forward, up);
        }

        [Test]
        public void EnUnTecho_ConservaLaOrientacionConQueLlega()
        {
            Vector3 up = ClimbFrame.BodyUp(Vector3.down, Vector3.forward, Vector3.right, Limit);
            AssertDirection(Vector3.forward, up);
        }

        // Se agarre mirando a donde se agarre, en el techo la cabeza va hacia allí, y al soltarse sigue mirando igual.
        [TestCase(0f, 0f)]
        [TestCase(90f, 0f)]
        [TestCase(180f, 0f)]
        [TestCase(225f, 0f)]
        [TestCase(0f, 30f)]
        [TestCase(90f, 30f)]
        [TestCase(180f, 30f)]
        [TestCase(225f, 30f)]
        public void BajoUnTecho_SigueLaDireccionDelPersonaje(float heading, float tilt)
        {
            float h = heading * Mathf.Deg2Rad, s = tilt * Mathf.Deg2Rad;
            var facing = new Vector3(Mathf.Sin(h), 0f, Mathf.Cos(h));
            var normal = new Vector3(0f, -Mathf.Cos(s), Mathf.Sin(s));
            Vector3 up = ClimbFrame.BodyUp(normal, facing, facing, Limit);
            Vector3 after = ClimbFrame.ReleaseForward(normal, up, Limit);
            foreach (Vector3 seen in new[] { up, after })
            {
                Vector3 flat = new Vector3(seen.x, 0f, seen.z).normalized;
                Assert.Greater(Vector3.Dot(flat, facing), 0.98f);
            }
        }

        // Con la tecla que sea, mire a donde mire el cuerpo y esté como esté la cámara, el primer paso va a donde iba.
        [Test]
        public void BajoUnTecho_LaTeclaPulsadaSigueLlevandoAlMismoSitio()
        {
            var sticks = new[] { Vector2.up, Vector2.down, Vector2.left, Vector2.right, new Vector2(0.7f, -0.7f) };
            foreach (Vector2 stick in sticks)
            for (float going = 0f; going < 360f; going += 45f)
            for (float facing = 0f; facing < 360f; facing += 45f)
            for (float tilt = 0f; tilt <= 30f; tilt += 30f)
            {
                var normal = new Vector3(0f, -Mathf.Cos(tilt * Mathf.Deg2Rad), Mathf.Sin(tilt * Mathf.Deg2Rad));
                Vector3 direction = Flat(going), up = ClimbFrame.BodyUp(normal, Flat(facing), Vector3.zero, Limit);
                float twist = ClimbFrame.StickTwist(normal, up, stick, direction) * Mathf.Deg2Rad;
                Vector3 moveUp = up * Mathf.Cos(twist) + Vector3.Cross(normal, up) * Mathf.Sin(twist);
                Vector3 step = ClimbFrame.Right(normal, moveUp) * stick.x + moveUp * stick.y;
                AssertDirection(ClimbFrame.OnPlane(direction, normal), step.normalized);
            }

            static Vector3 Flat(float degrees) =>
                new(Mathf.Sin(degrees * Mathf.Deg2Rad), 0f, Mathf.Cos(degrees * Mathf.Deg2Rad));
        }

        [Test]
        public void BajoUnTecho_SinTecla_LosControlesVanConElCuerpo() =>
            Assert.AreEqual(0f, ClimbFrame.StickTwist(Vector3.down, Vector3.forward, Vector2.zero, Vector3.back));

        [Test]
        public void EnUnaPared_AlSoltarseSigueMirandoLaPared() =>
            AssertDirection(Vector3.forward, ClimbFrame.ReleaseForward(Vector3.back, Vector3.up, Limit));

        // Traslado por el borde

        [Test]
        public void AlCoronar_ArribaPasaASerHaciaDentro()
        {
            // De la cara delantera (mira a -Z) al techo del bloque: «arriba» pasa a apuntar hacia dentro (+Z).
            Vector3 carried = ClimbFrame.Transport(Vector3.up, Vector3.back, Vector3.up);
            AssertDirection(Vector3.forward, carried);
        }

        [Test]
        public void AlBajarPorElOtroLado_HaciaElBordePasaASerHaciaAbajo()
        {
            // Del techo a la cara trasera (mira a +Z), yendo hacia +Z: el movimiento sigue hacia abajo.
            Vector3 carried = ClimbFrame.Transport(Vector3.forward, Vector3.up, Vector3.forward);
            AssertDirection(Vector3.down, carried);
        }

        [Test]
        public void AlRodearUnCostado_ArribaSigueSiendoArriba()
        {
            // De la cara delantera a la derecha (mira a +X): la arista es vertical y «arriba» no cambia.
            Vector3 carried = ClimbFrame.Transport(Vector3.up, Vector3.back, Vector3.right);
            AssertDirection(Vector3.up, carried);
        }

        [Test]
        public void AlRodearUnCostado_LaDireccionDelPasoSigueAlrededor()
        {
            // Yendo a la derecha por la cara delantera, en la cara derecha se sigue hacia el fondo (+Z).
            Vector3 carried = ClimbFrame.Transport(Vector3.right, Vector3.back, Vector3.right);
            AssertDirection(Vector3.forward, carried);
        }

        [Test]
        public void Trasladar_EnLaMismaCara_NoCambiaLaDireccion()
        {
            AssertDirection(Vector3.right, ClimbFrame.Transport(Vector3.right, Vector3.back, Vector3.back));
        }

        // Derecha

        [Test]
        public void Derecha_MirandoUnaPared_EsLaDerechaDelEscalador()
        {
            // Frente a la cara delantera (mira a -Z), el escalador mira a +Z y su derecha es +X.
            AssertDirection(Vector3.right, ClimbFrame.Right(Vector3.back, Vector3.up));
        }

        [Test]
        public void Derecha_CoincideConLaRotacionDelCuerpo()
        {
            // El cuerpo se orienta con LookRotation(-normal, up): su derecha debe ser la misma que da ClimbFrame.
            Vector3 normal = Quaternion.Euler(30f, 20f, 0f) * Vector3.back;
            Vector3 up = ClimbFrame.BodyUp(normal, Vector3.zero, Vector3.forward, Limit);
            Quaternion body = Quaternion.LookRotation(-normal, up);
            AssertDirection(body * Vector3.right, ClimbFrame.Right(normal, up));
        }

        // Proyección

        [Test]
        public void Proyectar_UnaDireccionCasiNormal_DaCero()
        {
            Assert.AreEqual(Vector3.zero, ClimbFrame.OnPlane(Vector3.up + Vector3.right * 0.01f, Vector3.up));
        }
    }
}
