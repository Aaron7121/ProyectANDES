using ANDES.Player;
using NUnit.Framework;

namespace ANDES.Tests
{
    /// <summary>
    /// Salto variable desde el suelo (ADR-024, rúbrica de la Evaluación Sumativa I): un toque da el salto mínimo,
    /// mantener da el completo y soltar a mitad, una altura intermedia. Los valores se pasan a mano (1,2 m, 0,5 m y
    /// 20 m/s², los del asset), así que las pruebas no dependen de MovementTuning.
    /// </summary>
    public class JumpCutTests
    {
        const float Full = 1.2f, Min = 0.5f, Gravity = 20f, Tolerance = 1e-3f;

        [Test]
        public void Toque_AlcanzaElSaltoMinimo() =>
            Assert.AreEqual(Min, JumpCut.ApexHeight(Full, Min, Gravity, releaseAfter: 0f), Tolerance);

        [Test]
        public void Mantenido_AlcanzaElSaltoCompleto() =>
            Assert.AreEqual(Full, JumpCut.ApexHeight(Full, Min, Gravity, float.PositiveInfinity), Tolerance);

        [Test]
        public void SoltarAMitad_DaUnaAlturaIntermedia()
        {
            float apex = JumpCut.ApexHeight(Full, Min, Gravity, releaseAfter: 0.12f);
            Assert.Greater(apex, Min);
            Assert.Less(apex, Full);
        }

        [Test]
        public void MasTiempoPulsado_NuncaSaltaMenos()
        {
            float previous = 0f;
            for (float t = 0f; t <= 0.5f; t += 0.01f)
            {
                float apex = JumpCut.ApexHeight(Full, Min, Gravity, t);
                Assert.GreaterOrEqual(apex, previous - Tolerance, $"a {t:0.00} s");
                previous = apex;
            }
        }

        [Test]
        public void SoltarPasadoElPuntoMasAlto_NoCambiaNada() =>
            Assert.AreEqual(Full, JumpCut.ApexHeight(Full, Min, Gravity, releaseAfter: 1f), Tolerance);

        [Test]
        public void MinimoIgualOMayorQueElCompleto_NoRecorta()
        {
            float v = JumpCut.RiseSpeed(Full, Gravity);
            Assert.AreEqual(v, JumpCut.Cut(v, Full, Gravity), Tolerance);
            Assert.AreEqual(v, JumpCut.Cut(v, 2f * Full, Gravity), Tolerance);
        }

        [Test]
        public void Bajando_NoSeRecorta() => Assert.AreEqual(-3f, JumpCut.Cut(-3f, Min, Gravity), Tolerance);

        [Test]
        public void ConPasosDeFrame_ElToqueSeQuedaCercaDelMinimo()
        {
            // Lo que hace ClimberMotor: recorta en el primer frame del aire y luego integra con la gravedad.
            const float dt = 1f / 60f;
            float v = JumpCut.Cut(JumpCut.RiseSpeed(Full, Gravity), Min, Gravity), h = 0f, top = 0f;
            for (int i = 0; i < 600 && (v > 0f || h > 0f); i++)
            {
                v -= Gravity * dt;
                h += v * dt;
                if (h > top) top = h;
            }
            Assert.AreEqual(Min, top, 0.05f);
        }
    }
}
