using ANDES.Player;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    public class GroundBalanceTests
    {
        ClimbTuning tuning;

        [SetUp]
        public void SetUp() => tuning = ScriptableObject.CreateInstance<ClimbTuning>();

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(tuning);

        static void Sample(ref GroundBalance balance, double time, Vector3 position, Quaternion rotation,
                           Vector3 feet, ClimbTuning settings)
        {
            var frame = Matrix4x4.TRS(position, rotation, Vector3.one);
            balance.Sample(time, frame, rotation, feet, rotation * Vector3.up, 16.5f, settings);
        }

        [Test]
        public void AndarSobrePendienteConVelocidadConstanteNoGeneraInercia()
        {
            GroundBalance balance = default;
            Quaternion slope = Quaternion.AngleAxis(30f, Vector3.right);
            for (int i = 0; i < 50; ++i)
                Sample(ref balance, i * 0.05, Vector3.right * (i * 0.1f), slope,
                       new Vector3(0, 0, Mathf.Sin(i)), tuning);
            Assert.Less(balance.Load.magnitude, 0.001f);
        }

        [TestCase(30)]
        [TestCase(60)]
        [TestCase(120)]
        public void AceleracionLateralDaLaMismaRespuestaConDistintosFPS(int fps)
        {
            GroundBalance balance = default;
            for (int i = 0; i <= fps; ++i)
            {
                float t = (float)i / fps;
                Sample(ref balance, (double)i / fps, Vector3.right * (8f * t * t), Quaternion.identity,
                       Vector3.zero, tuning);
            }
            Assert.AreEqual(-16f, balance.Load.x, 0.1f);
            Assert.AreEqual(BalanceReaction.Forward, Decide(balance.Load, Vector3.left));
            Assert.AreEqual(BalanceReaction.Backward, Decide(balance.Load, Vector3.right));
            Assert.AreEqual(BalanceReaction.Slip, Decide(balance.Load, Vector3.forward));
            Assert.Less((balance.Lean(tuning) * Vector3.up).x, 0f);
        }

        [Test]
        public void InclinarDeGolpeSinTrasladarseProvocaResbalonYSeEstabiliza()
        {
            GroundBalance balance = default;
            Sample(ref balance, 0, Vector3.zero, Quaternion.identity, Vector3.zero, tuning);
            Quaternion tilt = Quaternion.AngleAxis(25f, Vector3.forward);
            Sample(ref balance, 0.05, Vector3.zero, tilt, Vector3.zero, tuning);
            Assert.Less(balance.Load.x, -tuning.balanceSlipThreshold);
            Assert.AreEqual(BalanceReaction.Slip, Decide(balance.Load, Vector3.left));
            for (int i = 2; i < 50; i++)
                Sample(ref balance, i * 0.05, Vector3.zero, tilt, Vector3.zero, tuning);
            Assert.Less(balance.Load.magnitude, 0.001f);
        }

        [Test]
        public void HuecoDeRelojNoConvierteElSaltoDePoseEnUnGolpe()
        {
            GroundBalance balance = default;
            for (int i = 0; i < 3; i++)
                Sample(ref balance, i * 0.05, Vector3.zero, Quaternion.identity, Vector3.zero, tuning);
            for (int i = 0; i < 3; i++)
                Sample(ref balance, 2 + i * 0.05, Vector3.forward * 200f, Quaternion.identity, Vector3.zero, tuning);
            Assert.AreEqual(Vector3.zero, balance.Load);
        }

        [Test]
        public void ElMismoVaivenPuedeSubirDeNivelUnaVez()
        {
            Vector3 medium = Vector3.forward * tuning.balanceSlipThreshold;
            Vector3 strong = Vector3.forward * tuning.balanceFallThreshold;
            Assert.AreEqual(BalanceReaction.None, Decide(medium * 0.5f, Vector3.forward));
            Assert.AreEqual(BalanceReaction.Slip, Decide(medium, Vector3.forward));
            Assert.AreEqual(BalanceReaction.None, Decide(medium, Vector3.forward, BalanceReaction.Slip));
            Assert.AreEqual(BalanceReaction.Forward, Decide(strong, Vector3.forward, BalanceReaction.Slip));
            Assert.AreEqual(BalanceReaction.None, Decide(-strong, Vector3.forward, BalanceReaction.Forward));
            Assert.AreEqual(BalanceReaction.None, Decide(strong, Vector3.forward, BalanceReaction.Backward));
        }

        BalanceReaction Decide(Vector3 load, Vector3 forward, BalanceReaction last = BalanceReaction.None) =>
            GroundBalance.Decide(load, forward, last, tuning);
    }
}
