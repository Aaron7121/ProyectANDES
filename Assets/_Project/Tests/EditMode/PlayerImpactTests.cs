using ANDES.Player;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    public class PlayerImpactTests
    {
        [TestCase(1)]
        [TestCase(30)]
        [TestCase(144)]
        public void Empuje_FrenaSinLevantarAlEscalador_A_CualquierFrecuencia(int fps)
        {
            var push = new ImpactPush();
            push.Start(new Vector3(8f, 5f, -4f), 0.45f);
            Vector3 travel = Vector3.zero;
            for (int i = 0; i < fps; i++) travel += push.Advance(1f / fps);
            Assert.That(travel.x, Is.EqualTo(1.8f).Within(1e-4f));
            Assert.That(travel.y, Is.Zero);
            Assert.That(travel.z, Is.EqualTo(-0.9f).Within(1e-4f));
            Assert.AreEqual(Vector3.zero, push.Advance(1f));
        }

        [Test]
        public void Empuje_NoSeAcumulaConUnPasoMenorNiSobreviveAlReinicio()
        {
            var push = new ImpactPush();
            push.Start(Vector3.right * 6f, 1f);
            push.Start(Vector3.left * 2f, 1f);
            Assert.AreEqual(Vector3.right * 3f, push.Advance(1f));
            push.Start(Vector3.right * 4f, 1f);
            push = default;
            Assert.AreEqual(Vector3.zero, push.Advance(1f));
        }

        [Test]
        public void Retumbo_AtenuaPorDistanciaYAgarre_SePuedeApagar()
        {
            var tuning = ScriptableObject.CreateInstance<MovementTuning>();
            try
            {
                tuning.impactRange = 40f;
                tuning.gripFeedback = 0.5f;
                tuning.impactSeconds = 0.4f;
                Assert.AreEqual(1f, tuning.ImpactIntensity(1f, 0f, false));
                Assert.AreEqual(0.25f, tuning.ImpactIntensity(1f, 20f, false));
                Assert.AreEqual(0.125f, tuning.ImpactIntensity(1f, 20f, true));
                Assert.AreEqual(0f, tuning.ImpactIntensity(1f, 41f, false));
                tuning.impactRange = 0f;
                Assert.AreEqual(0f, tuning.ImpactIntensity(1f, 0f, false));
            }
            finally { Object.DestroyImmediate(tuning); }
        }
    }
}
