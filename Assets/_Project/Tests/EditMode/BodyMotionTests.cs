using ANDES.Colossus;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>S2-1 (issue #54): movimiento determinista de una superficie (ADR-002) y sus topes (ADR-006).</summary>
    public class BodyMotionTests
    {
        const float Tolerance = 1e-4f;

        static MotionParams Sample() => new()
        {
            Moving = true, Axis = Vector3.right, Amplitude = 6f, Period = 26f,
            YawAmplitude = 45f, YawPeriod = 20f, PitchAmplitude = 20f, PitchPeriod = 30f,
            RollAmplitude = 10f, RollPeriod = 22f,
        };

        static MotionLimits Limits() => new()
        {
            MaxLinearSpeed = 1.5f, MaxLinearAcceleration = 1f,
            MaxAngularSpeed = 15f, MaxAngularAcceleration = 10f, MaxTilt = 30f,
        };

        [Test]
        public void MismaHora_MismaPose()
        {
            BodyMotion.Evaluate(Sample(), 1234.567, out Vector3 o1, out Quaternion r1);
            BodyMotion.Evaluate(Sample(), 1234.567, out Vector3 o2, out Quaternion r2);
            Assert.AreEqual(o1, o2);
            Assert.AreEqual(r1, r2);
        }

        [Test]
        public void Quieta_PoseDeOrigen()
        {
            BodyMotion.Evaluate(MotionParams.Still, 50.0, out Vector3 offset, out Quaternion rotation);
            Assert.AreEqual(Vector3.zero, offset);
            Assert.AreEqual(Quaternion.identity, rotation);
        }

        [Test]
        public void HoraGrande_NoPierdePrecision()
        {
            // Tras horas de partida, un periodo después debe dar la misma pose que al principio.
            MotionParams p = Sample();
            p.YawAmplitude = p.PitchAmplitude = p.RollAmplitude = 0f;
            BodyMotion.Evaluate(p, 3.0, out Vector3 early, out _);
            BodyMotion.Evaluate(p, 3.0 + 26.0 * 10000, out Vector3 late, out _);
            Assert.AreEqual(early.x, late.x, Tolerance);
        }

        [Test]
        public void Limit_RespetaVelocidadYAceleracion()
        {
            MotionParams p = Sample();
            p.Period = 5f;    // 6 m en 5 s: 7,5 m/s, muy por encima del tope
            p.YawPeriod = 2f; // 141 °/s
            MotionParams l = BodyMotion.Limit(p, Limits());
            Assert.LessOrEqual(BodyMotion.PeakSpeed(l.Amplitude, l.Period), 1.5f + Tolerance);
            Assert.LessOrEqual(BodyMotion.PeakAcceleration(l.Amplitude, l.Period), 1f + Tolerance);
            Assert.LessOrEqual(BodyMotion.PeakSpeed(l.YawAmplitude, l.YawPeriod), 15f + Tolerance);
            Assert.LessOrEqual(BodyMotion.PeakAcceleration(l.YawAmplitude, l.YawPeriod), 10f + Tolerance);
        }

        [Test]
        public void Limit_ReparteLaInclinacion()
        {
            MotionParams p = Sample();
            p.PitchAmplitude = 40f;
            p.RollAmplitude = 20f;
            MotionParams l = BodyMotion.Limit(p, Limits());
            Assert.AreEqual(30f, l.PitchAmplitude + l.RollAmplitude, Tolerance);
            Assert.AreEqual(2f, l.PitchAmplitude / l.RollAmplitude, Tolerance);
        }

        [Test]
        public void Limit_DentroDeTopes_NoCambiaNada()
        {
            MotionParams p = Sample();
            p.Amplitude = 1f;
            p.Period = 30f;
            MotionParams l = BodyMotion.Limit(p, Limits());
            Assert.AreEqual(30f, l.Period, Tolerance);
        }

        [Test]
        public void Mezcla_EmpiezaEnFromYTerminaEnTo()
        {
            MotionParams to = Sample();
            to.Amplitude = 2f;
            var s = new MotionState { From = Sample(), To = to, ChangeTime = 100.0, BlendSeconds = 2f };

            BodyMotion.Evaluate(s, 100.0, out Vector3 atStart, out _);
            BodyMotion.Evaluate(Sample(), 100.0, out Vector3 from, out _);
            Assert.AreEqual(from.x, atStart.x, Tolerance);

            BodyMotion.Evaluate(s, 102.0, out Vector3 atEnd, out _);
            BodyMotion.Evaluate(to, 102.0, out Vector3 target, out _);
            Assert.AreEqual(target.x, atEnd.x, Tolerance);
        }

        [Test]
        public void Mezcla_SinSaltos()
        {
            // De quieta a moverse a 1,45 m/s: con la duración segura, ningún paso de 10 ms pasa del doble del tope
            // (3 cm) más medio centímetro de margen.
            float seconds = BodyMotion.SafeBlendSeconds(MotionParams.Still, Sample(), Limits(), 2f);
            Assert.Greater(seconds, 2f);
            var s = new MotionState { From = MotionParams.Still, To = Sample(), ChangeTime = 7.3, BlendSeconds = seconds };
            BodyMotion.Evaluate(s, 7.0, out Vector3 previous, out _);
            for (double t = 7.01; t < 7.3 + seconds + 1.0; t += 0.01)
            {
                BodyMotion.Evaluate(s, t, out Vector3 offset, out _);
                Assert.Less(Vector3.Distance(previous, offset), 0.035f, $"salto en t = {t:F2}");
                previous = offset;
            }
        }

        [Test]
        public void SerializaYCompara()
        {
            var a = new MotionState { From = Sample(), To = Sample(), ChangeTime = 1.0, BlendSeconds = 2f };
            var b = a;
            Assert.IsTrue(a.Equals(b));
            b.To.Amplitude = 1f;
            Assert.IsFalse(a.Equals(b));
            Assert.IsTrue(a.IsBlending(2.5));
            Assert.IsFalse(a.IsBlending(3.5));
        }
    }
}
