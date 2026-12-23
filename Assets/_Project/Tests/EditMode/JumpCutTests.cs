using ANDES.Player;
using NUnit.Framework;
using UnityEngine;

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

    /// <summary>Salto con carrera (pedido por Joel el 21 dic 2026): el impulso extra hacia donde se corre.</summary>
    public class RunJumpTests
    {
        MovementTuning tuning;

        [SetUp]
        public void SetUp()
        {
            tuning = ScriptableObject.CreateInstance<MovementTuning>();
            tuning.sprintSpeed = 7f;
            tuning.sprintJumpBoost = 2f;
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(tuning);

        [Test]
        public void FullRun_AddsTheWholeBoostAlongTheRun()
        {
            Vector3 run = new Vector3(3f, 0f, 4f).normalized * 7f;
            Vector3 after = run + tuning.RunJumpBoost(run);
            Assert.AreEqual(tuning.RunJumpSpeed, after.magnitude, 1e-4f);
            Assert.That(Vector3.Angle(run, after), Is.LessThan(0.01f), "no cambia de dirección");
        }

        [Test]
        public void SlowerStart_GetsLessAndStandingGetsNothing()
        {
            Assert.AreEqual(1f, tuning.RunJumpBoost(Vector3.right * 3.5f).magnitude, 1e-4f, "a media carrera, la mitad");
            Assert.AreEqual(2f, tuning.RunJumpBoost(Vector3.right * 12f).magnitude, 1e-4f, "nunca más que el ajuste");
            Assert.AreEqual(Vector3.zero, tuning.RunJumpBoost(Vector3.zero));
        }

        [Test]
        public void SpeedLimits_AllowIt()
        {
            var climb = ScriptableObject.CreateInstance<ClimbTuning>();
            climb.backJumpChargedAwaySpeed = 0f;
            tuning.maxFallSpeed = 0f;
            climb.backJumpUpSpeed = 0f;
            Assert.GreaterOrEqual(SpeedLimits.From(tuning, climb).For(ClimberState.Fall), tuning.RunJumpSpeed,
                                  "un salto con carrera no cuenta como tirón en el banco");
            Object.DestroyImmediate(climb);
        }
    }
}
