using ANDES.Player;
using NUnit.Framework;

namespace ANDES.Tests
{
    /// <summary>
    /// B7 (issue #46): vida aparte del aliento y daño por caída (GDD 4.7; valores propuestos en 4.6: vida 100, nada
    /// hasta 5 m, 100 de daño a 25 m). Los números se pasan a mano: las pruebas no dependen del asset LifeTuning.
    /// </summary>
    public class LifeTests
    {
        const float Safe = 5f;
        const float MaxHeight = 25f;
        const float MaxDamage = 100f;
        const float Tolerance = 1e-4f;

        static float Damage(float height) => FallDamage.For(height, Safe, MaxHeight, MaxDamage);

        // Daño por caída

        [TestCase(0f, 0f)]
        [TestCase(3f, 0f)]
        [TestCase(5f, 0f)]
        [TestCase(15f, 50f)]
        [TestCase(25f, 100f)]
        [TestCase(60f, 100f)]
        public void DanoPorCaida(float height, float expected) =>
            Assert.That(Damage(height), Is.EqualTo(expected).Within(Tolerance));

        [Test]
        public void DanoPorCaida_CreceConLaAltura()
        {
            Assert.That(Damage(10f), Is.LessThan(Damage(12f)));
            Assert.That(Damage(12f), Is.LessThan(Damage(20f)));
        }

        [Test]
        public void DanoPorCaida_SinTramoEntreAlturas_EsElMaximoPasadaLaSegura()
        {
            Assert.That(FallDamage.For(6f, 5f, 5f, 40f), Is.EqualTo(40f).Within(Tolerance));
        }

        // Vida

        [Test]
        public void Empieza_Llena()
        {
            var life = new Life(100f);
            Assert.That(life.Current, Is.EqualTo(100f));
            Assert.That(life.Normalized, Is.EqualTo(1f));
            Assert.IsFalse(life.IsDown);
        }

        [Test]
        public void Herida_RestaVida()
        {
            var life = new Life(100f);
            Assert.That(life.TakeDamage(30f), Is.EqualTo(30f));
            Assert.That(life.Current, Is.EqualTo(70f).Within(Tolerance));
        }

        [Test]
        public void Herida_NoBajaDeCero_YQuedaDerribado()
        {
            var life = new Life(100f);
            life.TakeDamage(70f);
            Assert.That(life.TakeDamage(50f), Is.EqualTo(30f), "Solo resta lo que quedaba.");
            Assert.That(life.Current, Is.EqualTo(0f));
            Assert.IsTrue(life.IsDown);
        }

        [Test]
        public void HeridaNegativa_NoCura()
        {
            var life = new Life(100f);
            life.TakeDamage(40f);
            Assert.That(life.TakeDamage(-20f), Is.EqualTo(0f));
            Assert.That(life.Current, Is.EqualTo(60f).Within(Tolerance));
        }

        [Test]
        public void Curar_NoPasaDelMaximo()
        {
            var life = new Life(100f);
            life.TakeDamage(40f);
            life.Heal(25f);
            Assert.That(life.Current, Is.EqualTo(85f).Within(Tolerance));
            life.Heal(100f);
            Assert.That(life.Current, Is.EqualTo(100f));
        }

        [Test]
        public void Rellenar_DejaLaVidaLlena()
        {
            var life = new Life(100f);
            life.TakeDamage(100f);
            life.Refill();
            Assert.That(life.Current, Is.EqualTo(100f));
            Assert.IsFalse(life.IsDown);
        }

        [Test]
        public void CambiarElMaximo_ConservaLaFraccion()
        {
            var life = new Life(100f);
            life.TakeDamage(50f);
            life.SetMax(200f);
            Assert.That(life.Max, Is.EqualTo(200f));
            Assert.That(life.Normalized, Is.EqualTo(0.5f).Within(Tolerance));
        }

        [Test]
        public void ElAlientoNoCambiaConLasHeridas()
        {
            // GDD 4.7, versión 0.9: las heridas restan vida, no aliento máximo.
            var breath = new Breath(new BreathRates(100f, 10f, 3f, 30f, 1f));
            var life = new Life(100f);
            life.TakeDamage(60f);
            Assert.That(breath.Rates.Max, Is.EqualTo(100f));
            Assert.That(breath.Normalized, Is.EqualTo(1f));
        }
    }
}
