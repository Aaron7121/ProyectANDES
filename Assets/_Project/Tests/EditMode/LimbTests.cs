using System;
using ANDES.Player;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>
    /// Contactos de manos y pies (ADR-009, capa 3): el IK de dos huesos llega al objetivo sin cambiar el largo de los
    /// huesos ni invertir la articulación y no se estira de golpe; al trepar nunca van por el aire las dos manos y el
    /// ritmo sale de la distancia, no de los fps; el paso sale y llega a sus apoyos; y la cadera se hunde lo previsto al
    /// aterrizar. Medidas del brazo del cuy.
    /// </summary>
    public class LimbTests
    {
        const float Upper = 0.23f, Lower = 0.245f, Soft = 0.95f;

        static readonly LimbGaitSettings Gait = new()
        {
            StrideLength = 0.7f, SwingFraction = 0.4f, MinSwingSeconds = 0.12f, MaxSwingSeconds = 0.4f,
        };

        // Aplica los giros como ClimberLimbRig: primero el hueso medio y después el de arriba.
        static void Apply(Vector3 root, Vector3 mid, Vector3 tip, Vector3 target, Vector3 hint, out Vector3 newMid,
                          out Vector3 newTip)
        {
            Assert.IsTrue(LimbSolver.Solve(root, mid, tip, target, hint, Soft, out Quaternion rootTurn,
                                           out Quaternion midTurn));
            newMid = root + rootTurn * (mid - root);
            newTip = root + rootTurn * (mid - root + midTurn * (tip - mid));
        }

        static void Near(Vector3 expected, Vector3 actual, float tolerance = 1e-3f) =>
            Assert.Less((expected - actual).magnitude, tolerance, $"esperado {expected}, fue {actual}");

        // Codo doblado hacia -Z.
        static readonly Vector3 Root = new(1f, 2f, 3f);
        static readonly Vector3 Mid = Root + new Vector3(0f, -0.8f, -0.6f) * Upper;
        static readonly Vector3 Tip = Mid + new Vector3(0f, -0.6f, 0.8f) * Lower;

        [TestCase(0.1f, -0.2f, 0.3f)]
        [TestCase(0f, 0.4f, 0.1f)]
        [TestCase(-0.3f, 0.05f, -0.1f)]
        [TestCase(0f, 0.06f, 0f)]
        public void LaManoLlegaYLosHuesosConservanSuLargo(float x, float y, float z)
        {
            Vector3 target = Root + new Vector3(x, y, z);
            Apply(Root, Mid, Tip, target, Vector3.back, out Vector3 mid, out Vector3 tip);
            Near(target, tip);
            Assert.AreEqual(Upper, (mid - Root).magnitude, 1e-4f);
            Assert.AreEqual(Lower, (tip - mid).magnitude, 1e-4f);
        }

        [Test]
        public void ElCodoConservaElLadoDelClip()
        {
            Apply(Root, Mid, Tip, Root + new Vector3(0f, -0.3f, 0f), Vector3.forward, out Vector3 mid, out _);
            Assert.Less(mid.z, Root.z - 0.05f); // la pista dice lo contrario: manda el clip
        }

        [Test]
        public void RectaSeDoblaHaciaLaPista()
        {
            Vector3 mid = Root + Vector3.down * Upper, tip = mid + Vector3.down * Lower;
            Vector3 target = Root + Vector3.down * 0.35f;
            Apply(Root, mid, tip, target, Vector3.forward, out Vector3 bent, out Vector3 reached);
            Near(target, reached);
            Assert.Greater(bent.z, Root.z + 0.05f);
        }

        [Test]
        public void FueraDeAlcanceApuntaSinEstirarseDeGolpe()
        {
            float length = Upper + Lower;
            Apply(Root, Mid, Tip, Root + Vector3.up * 2f, Vector3.back, out _, out Vector3 tip);
            Assert.Less((tip - Root).magnitude, length + 1e-4f);
            Assert.Greater((tip - Root).normalized.y, 0.999f);

            float previous = 0f;
            for (float d = 0.01f; d < 1f; d += 0.01f)
            {
                float reach = LimbSolver.SoftReach(d, length, Soft);
                Assert.GreaterOrEqual(reach, previous);
                Assert.LessOrEqual(reach - previous, 0.0101f);
                previous = reach;
            }
            Assert.AreEqual(0.3f, LimbSolver.SoftReach(0.3f, length, Soft));
        }

        [TestCase(30)]
        [TestCase(60)]
        [TestCase(144)]
        public void AlTreparSiempreQuedaUnaManoYElRitmoNoDependeDeLosFps(int fps)
        {
            const float speed = 0.8f, seconds = 7f;
            float dt = 1f / fps, phase = 0f;
            float swing = LimbGait.SwingSeconds(speed, Gait);
            var left = new float[ClimberLimbRig.Count]; // segundos que le quedan en el aire
            var lifts = new int[ClimberLimbRig.Count];
            for (int frame = 0; frame < Mathf.RoundToInt(seconds * fps); frame++)
            {
                float next = LimbGait.Advance(phase, speed * dt, Gait.StrideLength);
                for (int limb = 0; limb < left.Length; limb++)
                {
                    left[limb] -= dt;
                    if (!LimbGait.Crossed(phase, next, LimbGait.LiftPhase(limb))) continue;
                    lifts[limb]++;
                    left[limb] = swing;
                }
                phase = next;
                Assert.IsFalse(left[ClimberLimbRig.LeftHand] > 0f && left[ClimberLimbRig.RightHand] > 0f);
            }
            foreach (int count in lifts) Assert.AreEqual(8, count, 1); // 5,6 m a 0,7 m por ciclo
        }

        [Test]
        public void LaFaseSeCruzaUnaVezYTambienAlDarLaVuelta()
        {
            Assert.IsTrue(LimbGait.Crossed(0.4f, 0.5f, 0.5f));
            Assert.IsFalse(LimbGait.Crossed(0.5f, 0.6f, 0.5f));
            Assert.IsTrue(LimbGait.Crossed(0.95f, 0.02f, 0f));
            Assert.IsFalse(LimbGait.Crossed(0.95f, 0.02f, 0.5f));
            Assert.IsFalse(LimbGait.Crossed(0.3f, 0.3f, 0.3f));
        }

        [Test]
        public void ElPasoSaleDeUnApoyoLlegaAlOtroYSeSeparaDeLaPared()
        {
            Vector3 from = Vector3.zero, to = new(0f, 0.6f, 0f);
            Near(from, LimbGait.Arc(from, to, Vector3.back, 0.09f, 0f));
            Near(to, LimbGait.Arc(from, to, Vector3.back, 0.09f, 1f));
            Near(new Vector3(0f, 0.3f, -0.09f), LimbGait.Arc(from, to, Vector3.back, 0.09f, 0.5f));
        }

        [TestCase(30)]
        [TestCase(144)]
        public void ElHundimientoAlAterrizarEsElPrevistoACualquierFps(int fps)
        {
            const float frequency = 14f, dip = 0.11f;
            float offset = 0f, velocity = -dip * frequency * (float)Math.E, lowest = 0f;
            for (int frame = 0; frame < fps; frame++)
            {
                LimbGait.Settle(ref offset, ref velocity, frequency, 1f / fps);
                lowest = Mathf.Min(lowest, offset);
                Assert.LessOrEqual(offset, 1e-5f); // no rebota por encima
            }
            Assert.AreEqual(-dip, lowest, 0.003f);
            Assert.AreEqual(0f, offset, 1e-3f);
        }
    }
}
