using ANDES.Player;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>
    /// ADR-018: la parte pura de <see cref="ClimberCape"/>, el poncho del escalador. El paso de Verlet sigue la
    /// velocidad, suma la aceleración y el arrastre lo lleva hacia el aire; las uniones entre cadenas vecinas corrigen el
    /// estiramiento y dejan plegarse; los choques sacan cada punto de esferas, cápsulas y cajas; el tope por frame no
    /// deja que se aparte de seguir al pecho más de lo permitido; y el viento sale igual en cualquier máquina de la hora
    /// y la semilla. Los números se calculan a mano.
    /// </summary>
    public class ClimberCapeTests
    {
        const float Dt = 0.1f;
        const float Tolerance = 1e-4f;

        static void AreEqual(Vector3 expected, Vector3 actual, float tolerance = Tolerance)
        {
            Assert.That(Vector3.Distance(expected, actual), Is.LessThan(tolerance),
                        $"esperado {expected:F4}, obtenido {actual:F4}");
        }

        // Paso de Verlet

        [Test]
        public void SinFuerzasNiArrastre_SigueConLaVelocidadDelFrameAnterior()
        {
            Vector3 next = ClimberCapeMath.VerletStep(Vector3.zero, new Vector3(-0.1f, 0f, 0f), 1f, Vector3.zero, 0f,
                                                      Vector3.zero, Dt);
            AreEqual(new Vector3(0.1f, 0f, 0f), next);
        }

        [Test]
        public void LaAceleracionSumaAceleracionPorDtAlCuadrado()
        {
            // Quieto con gravedad 10: 10 · 0,1² = 0,1 m hacia abajo.
            Vector3 next = ClimberCapeMath.VerletStep(Vector3.zero, Vector3.zero, 1f, Vector3.zero, 0f,
                                                      new Vector3(0f, -10f, 0f), Dt);
            AreEqual(new Vector3(0f, -0.1f, 0f), next);
        }

        [Test]
        public void ElArrastreFrenaRespectoAlAireQuieto()
        {
            // Arrastre ln 2 / 0,1 s: en un paso queda exp(-ln 2) = la mitad de lo que se movía (0,1 → 0,05).
            Vector3 next = ClimberCapeMath.VerletStep(Vector3.zero, new Vector3(-0.1f, 0f, 0f), 1f, Vector3.zero,
                                                      Mathf.Log(2f) / Dt, Vector3.zero, Dt);
            AreEqual(new Vector3(0.05f, 0f, 0f), next);
        }

        [Test]
        public void ConMuchoArrastre_VaConElAire()
        {
            // Aire a 2 m/s y arrastre 1000/s: lo propio se pierde y avanza 2 · 0,1 = 0,2 m con el viento.
            Vector3 next = ClimberCapeMath.VerletStep(Vector3.zero, new Vector3(0f, 0.3f, 0f), 1f,
                                                      new Vector3(2f, 0f, 0f), 1000f, Vector3.zero, Dt);
            AreEqual(new Vector3(0.2f, 0f, 0f), next);
        }

        [Test]
        public void UnFrameQueDuraElDoble_AvanzaElDoble()
        {
            Vector3 next = ClimberCapeMath.VerletStep(Vector3.zero, new Vector3(-0.1f, 0f, 0f), 2f, Vector3.zero, 0f,
                                                      Vector3.zero, Dt);
            AreEqual(new Vector3(0.2f, 0f, 0f), next);
        }

        // Uniones entre cadenas vecinas

        [Test]
        public void EstiradaConRigidez1_QuedaASuDistanciaSinMoverElPuntoMedio()
        {
            Vector3 a = Vector3.zero, b = new(2f, 0f, 0f);
            ClimberCapeMath.SolveDistance(ref a, ref b, 1f, 1f, 0f);
            AreEqual(new Vector3(0.5f, 0f, 0f), a);
            AreEqual(new Vector3(1.5f, 0f, 0f), b);
        }

        [Test]
        public void EstiradaConRigidezMedia_CorrigeLaMitad()
        {
            // Sobra 1 m; con 0,5 se corrige 0,5 m, 0,25 por lado.
            Vector3 a = Vector3.zero, b = new(2f, 0f, 0f);
            ClimberCapeMath.SolveDistance(ref a, ref b, 1f, 0.5f, 0f);
            AreEqual(new Vector3(0.25f, 0f, 0f), a);
            AreEqual(new Vector3(1.75f, 0f, 0f), b);
        }

        [Test]
        public void JuntaSinRigidezDeCompresion_SePliegaSinEmpujar()
        {
            Vector3 a = Vector3.zero, b = new(0.5f, 0f, 0f);
            ClimberCapeMath.SolveDistance(ref a, ref b, 1f, 1f, 0f);
            AreEqual(Vector3.zero, a);
            AreEqual(new Vector3(0.5f, 0f, 0f), b);
        }

        [Test]
        public void JuntaConRigidezDeCompresion1_SeSeparaASuDistancia()
        {
            Vector3 a = Vector3.zero, b = new(0.5f, 0f, 0f);
            ClimberCapeMath.SolveDistance(ref a, ref b, 1f, 0f, 1f);
            AreEqual(new Vector3(-0.25f, 0f, 0f), a);
            AreEqual(new Vector3(0.75f, 0f, 0f), b);
        }

        [Test]
        public void UnAnilloEstiradoVuelveASuDistanciaConVariasPasadas()
        {
            // 12 puntos en un círculo de radio 1,2 cuyo reposo es el de radio 1: la tela se recoge.
            const int count = 12;
            float rest = 2f * Mathf.Sin(Mathf.PI / count);
            var ring = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                float angle = 2f * Mathf.PI * i / count;
                ring[i] = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * 1.2f;
            }
            for (int pass = 0; pass < 50; pass++)
                for (int i = 0; i < count; i++)
                    ClimberCapeMath.SolveDistance(ref ring[i], ref ring[(i + 1) % count], rest, 1f, 0f);
            for (int i = 0; i < count; i++)
                Assert.That(Vector3.Distance(ring[i], ring[(i + 1) % count]), Is.EqualTo(rest).Within(1e-3f));
        }

        [Test]
        public void ElLargoDelHuesoSeMantieneEnLaMismaDireccion()
        {
            Vector3 tail = ClimberCapeMath.KeepLength(Vector3.zero, new Vector3(0f, -3f, 0f), 0.2f, Vector3.one);
            AreEqual(new Vector3(0f, -0.2f, 0f), tail);
            // Cabeza y punta en el mismo sitio: no hay dirección y se usa la de reserva.
            AreEqual(Vector3.one, ClimberCapeMath.KeepLength(Vector3.zero, Vector3.zero, 0.2f, Vector3.one));
        }

        // Choques

        [Test]
        public void DentroDeUnaEsfera_SaleASuRadioMasElDelPunto()
        {
            Vector3 point = new(0.5f, 0f, 0f);
            Assert.IsTrue(ClimberCapeMath.CollideSphere(ref point, 0.1f, Vector3.zero, 1f));
            AreEqual(new Vector3(1.1f, 0f, 0f), point);
        }

        [Test]
        public void FueraDeUnaEsfera_NoSeMueve()
        {
            Vector3 point = new(1.2f, 0f, 0f);
            Assert.IsFalse(ClimberCapeMath.CollideSphere(ref point, 0.1f, Vector3.zero, 1f));
            AreEqual(new Vector3(1.2f, 0f, 0f), point);
        }

        [Test]
        public void EnElCentroDeUnaEsfera_SalePorArriba()
        {
            Vector3 point = Vector3.zero;
            ClimberCapeMath.CollideSphere(ref point, 0.1f, Vector3.zero, 1f);
            AreEqual(new Vector3(0f, 1.1f, 0f), point);
        }

        [Test]
        public void DentroDeUnaCapsula_SaleEnPerpendicularAlEje()
        {
            // Eje de (0,0,0) a (0,2,0) con radio 0,5; punto de radio 0,1 a 0,2 del eje: sale a 0,6.
            Vector3 point = new(0.2f, 1f, 0f);
            Assert.IsTrue(ClimberCapeMath.CollideCapsule(ref point, 0.1f, Vector3.zero, new Vector3(0f, 2f, 0f), 0.5f));
            AreEqual(new Vector3(0.6f, 1f, 0f), point);
        }

        [Test]
        public void PasadoElExtremoDeUnaCapsula_SalePorLaSemiesfera()
        {
            Vector3 point = new(0f, 2.3f, 0f);
            Assert.IsTrue(ClimberCapeMath.CollideCapsule(ref point, 0.1f, Vector3.zero, new Vector3(0f, 2f, 0f), 0.5f));
            AreEqual(new Vector3(0f, 2.6f, 0f), point);
        }

        [Test]
        public void FueraDeUnaCapsula_NoSeMueve()
        {
            Vector3 point = new(1f, 1f, 0f);
            Assert.IsFalse(ClimberCapeMath.CollideCapsule(ref point, 0.1f, Vector3.zero, new Vector3(0f, 2f, 0f), 0.5f));
            AreEqual(new Vector3(1f, 1f, 0f), point);
        }

        [Test]
        public void DentroDeUnaCaja_SalePorLaCaraMasCercana()
        {
            Vector3 point = new(0.9f, 0.2f, 0f);
            Assert.IsTrue(ClimberCapeMath.CollideBox(ref point, 0.1f, Vector3.zero, Quaternion.identity, Vector3.one));
            AreEqual(new Vector3(1.1f, 0.2f, 0f), point);
        }

        [Test]
        public void JuntoAUnaCaja_SeApartaHastaSuRadio()
        {
            Vector3 point = new(1.05f, 0f, 0f);
            Assert.IsTrue(ClimberCapeMath.CollideBox(ref point, 0.1f, Vector3.zero, Quaternion.identity, Vector3.one));
            AreEqual(new Vector3(1.1f, 0f, 0f), point);
        }

        [Test]
        public void UnaCajaGirada_UsaSusPropiosEjes()
        {
            // Girada 90° en Y, su eje Z local apunta a +X del mundo: la cara de media medida 0,5 queda en x = 0,5.
            Vector3 point = new(0.4f, 0f, 0f);
            Assert.IsTrue(ClimberCapeMath.CollideBox(ref point, 0.1f, Vector3.zero, Quaternion.Euler(0f, 90f, 0f),
                                                     new Vector3(2f, 1f, 0.5f)));
            AreEqual(new Vector3(0.6f, 0f, 0f), point);
        }

        // Tope por frame

        [Test]
        public void ElTopePorFrame_RecortaLoQueSeAparteDeSeguirAlPecho()
        {
            Vector3 carried = new(0f, 1f, 0f);
            Vector3 limited = ClimberCapeMath.LimitStep(new Vector3(1f, 1f, 0f), carried, 0.25f);
            AreEqual(new Vector3(0.25f, 1f, 0f), limited);
        }

        [Test]
        public void DentroDelTope_NoSeToca()
        {
            Vector3 next = new(0.2f, 1f, 0f);
            AreEqual(next, ClimberCapeMath.LimitStep(next, new Vector3(0f, 1f, 0f), 0.25f));
        }

        // Viento del entorno

        static CapeWind Wind(float gust = 3f, float flutter = 0.6f, float travel = 6f, int seed = 1234) => new()
        {
            Direction = Vector3.right,
            BaseSpeed = 1.5f,
            GustSpeed = gust,
            GustSeconds = 2.5f,
            FlutterSpeed = flutter,
            FlutterSeconds = 0.25f,
            TravelSpeed = travel,
            Seed = seed,
        };

        [Test]
        public void LaMismaHoraYSemilla_DanLaMismaRafaga()
        {
            CapeWind wind = Wind();
            for (double t = 0.0; t < 60.0; t += 0.37)
                Assert.AreEqual(ClimberCapeMath.WindSpeed(t, 0f, wind), ClimberCapeMath.WindSpeed(t, 0f, wind));
        }

        [Test]
        public void OtraSemilla_DaOtrasRafagas()
        {
            bool differs = false;
            for (double t = 0.0; t < 60.0 && !differs; t += 0.5)
                differs = Mathf.Abs(ClimberCapeMath.WindSpeed(t, 0f, Wind(seed: 1)) -
                                    ClimberCapeMath.WindSpeed(t, 0f, Wind(seed: 2))) > 0.01f;
            Assert.IsTrue(differs);
        }

        [Test]
        public void SinRafagaNiFlameo_SoplaALaVelocidadBase()
        {
            Assert.AreEqual(1.5f, ClimberCapeMath.WindSpeed(123.4, 0f, Wind(gust: 0f, flutter: 0f)), Tolerance);
        }

        [Test]
        public void LaRafagaNuncaBajaDeCeroNiPasaDelMaximo()
        {
            CapeWind wind = Wind();
            for (double t = 0.0; t < 300.0; t += 0.05)
            {
                float speed = ClimberCapeMath.WindSpeed(t, 0f, wind);
                Assert.That(speed, Is.InRange(0f, 1.5f + 3f + 0.6f));
            }
        }

        [Test]
        public void LaRafagaCambiaSinSaltos_AunTrasHorasDePartida()
        {
            // En 1 ms el flameo (lo más rápido, un valor cada 0,25 s) cambia como mucho 0,6 · 2 · 1,5 · 0,001/0,25 ≈
            // 0,007 m/s; la ráfaga, menos. 10 h después la hora en double sigue dando la misma suavidad.
            CapeWind wind = Wind();
            foreach (double start in new[] { 0.0, 36000.0 })
                for (double t = start; t < start + 10.0; t += 0.001)
                    Assert.That(Mathf.Abs(ClimberCapeMath.WindSpeed(t + 0.001, 0f, wind) -
                                          ClimberCapeMath.WindSpeed(t, 0f, wind)), Is.LessThan(0.02f));
        }

        [Test]
        public void LaRafagaLlegaAntesABarlovento()
        {
            // A 6 m/s, quien está 6 m más allá en la dirección del viento la recibe 1 s más tarde.
            CapeWind wind = Wind();
            Assert.AreEqual(ClimberCapeMath.WindSpeed(41.0, 0f, wind), ClimberCapeMath.WindSpeed(42.0, 6f, wind),
                            Tolerance);
        }
    }
}
