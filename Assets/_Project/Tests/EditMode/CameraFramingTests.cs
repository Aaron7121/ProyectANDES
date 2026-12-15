using ANDES.Player;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    public class CameraFramingTests
    {
        MovementTuning tuning;
        CameraFraming camera;

        [SetUp]
        public void SetUp()
        {
            tuning = ScriptableObject.CreateInstance<MovementTuning>();
            camera = new CameraFraming(0f, tuning.cameraPitch.x);
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(tuning);

        [TestCase(30)]
        [TestCase(144)]
        public void LaAnticipacionLateralEsSuaveSinGirarLaMarcha(int fps)
        {
            Vector3 velocity = Vector3.right * tuning.sprintSpeed + Vector3.down * 10f;
            for (int i = 0; i < fps; ++i)
                camera.Advance(tuning, ClimberState.Walk, velocity, Vector3.right, Vector2.zero, 1f / fps);

            float expected = tuning.cameraLead * (1f - Mathf.Pow(0.5f, 1f / tuning.cameraHalfLife));
            Assert.That(camera.Lead.x, Is.EqualTo(expected).Within(1e-5f));
            Assert.That(camera.Lead.y, Is.Zero);
            Assert.That(camera.Yaw, Is.Zero);
        }

        [TestCase(ClimberState.Rest)]
        [TestCase(ClimberState.Fall)]
        [TestCase(ClimberState.Climb)]
        [TestCase(ClimberState.WallJump)]
        [TestCase(ClimberState.Hang)]
        public void AlDejarDeCaminarRecuperaElCentroAunqueSeMuevaLaBase(ClimberState state)
        {
            Vector3 run = Vector3.right * tuning.sprintSpeed;
            camera.Advance(tuning, ClimberState.Walk, run, Vector3.forward, Vector2.zero, 3f);
            Assert.That(camera.Lead.x, Is.EqualTo(tuning.cameraLead).Within(0.001f));
            camera.Advance(tuning, state, run, Vector3.forward, Vector2.zero, tuning.cameraHalfLife);
            Assert.That(camera.Lead.x, Is.EqualTo(tuning.cameraLead / 2f).Within(0.001f));
            camera.Advance(tuning, state, run, Vector3.forward, Vector2.zero, 2f);
            Assert.That(camera.Lead.magnitude, Is.LessThan(0.001f));
        }

        [Test]
        public void LaMiradaManualTienePrioridadYLaParedSeRecuperaPorElCaminoCorto()
        {
            Vector3 wall = Quaternion.Euler(0f, -170f, 0f) * Vector3.forward;
            camera.Advance(tuning, ClimberState.Climb, Vector3.zero, wall, new Vector2(175f, 90f), 0.1f);
            camera.Advance(tuning, ClimberState.Climb, Vector3.zero, wall, Vector2.zero, tuning.cameraLookHold / 2f);
            Assert.That(camera.Yaw, Is.EqualTo(175f).Within(0.02f));
            Assert.That(camera.Pitch, Is.EqualTo(tuning.pitchRange.y));
            for (int i = 0; i < 120; ++i)
            {
                float yaw = camera.Yaw;
                camera.Advance(tuning, ClimberState.Climb, Vector3.zero, wall, Vector2.zero, 1f / 30f);
                Assert.That(Mathf.DeltaAngle(yaw, camera.Yaw), Is.InRange(-0.001f, tuning.cameraReturnSpeed / 30f + 0.001f));
            }
            Assert.That(camera.Yaw, Is.EqualTo(-170f).Within(0.01f));
            Assert.That(camera.Pitch, Is.EqualTo(tuning.cameraPitch.y).Within(0.01f));
        }

        [TestCase(0f, 17.5f)]
        [TestCase(93f, -20f)]
        [TestCase(-173f, 70f)]
        public void AnticiparNoModificaLaProfundidadAlInvertirLaMarcha(float yaw, float pitch)
        {
            camera = new CameraFraming(yaw, pitch);
            tuning.cameraPitch.x = pitch;
            Vector3 axis = Quaternion.Euler(pitch, yaw, 0f) * Vector3.forward;
            Vector3 toward = -Vector3.ProjectOnPlane(axis, Vector3.up).normalized;
            for (int i = 0; i < 180; i++)
            {
                Vector3 run = toward * (i < 90 ? tuning.sprintSpeed : -tuning.sprintSpeed);
                camera.Advance(tuning, ClimberState.Walk, run, toward, Vector2.zero, 1f / 60f);
                Assert.That(Vector3.Dot(camera.Lead, axis), Is.EqualTo(0f).Within(1e-5f));
                Assert.That(camera.ExtraDistance, Is.Zero);
            }
        }

        [TestCase(30)]
        [TestCase(144)]
        public void LaOrbitaSeAbreSoloAlEscalarYSeCierraSinRebote(int fps)
        {
            float dt = 1f / fps;
            float max = tuning.cameraClimbExtraDistance;
            camera.Advance(tuning, ClimberState.Climb, Vector3.zero, Vector3.forward, Vector2.right, dt);
            Assert.That(camera.ExtraDistance, Is.InRange(0.0001f, max * 0.1f));
            for (int i = 0; i < fps * 3; ++i)
            {
                float previous = camera.ExtraDistance;
                var state = i < fps ? ClimberState.Climb : ClimberState.WallJump;
                camera.Advance(tuning, state, Vector3.zero, Vector3.forward, Vector2.zero, dt);
                Assert.That(camera.ExtraDistance, Is.InRange(previous, max));
            }
            Assert.That(camera.ExtraDistance, Is.EqualTo(max).Within(0.001f));
            for (int i = 0; i < fps * 3; ++i)
            {
                float previous = camera.ExtraDistance;
                var state = i < fps ? ClimberState.Fall : ClimberState.Rest;
                camera.Advance(tuning, state, Vector3.zero, Vector3.forward, Vector2.zero, dt);
                Assert.That(camera.ExtraDistance, Is.InRange(0f, previous));
            }
            Assert.That(camera.ExtraDistance, Is.LessThan(0.001f));
        }

        [TestCase(30)]
        [TestCase(144)]
        public void ElGiroSeDeslizaYConservaLosGradosSolicitados(int fps)
        {
            float dt = 1f / fps;
            camera.Advance(tuning, ClimberState.Rest, Vector3.zero, Vector3.forward, Vector2.right * 45f, dt);
            float first = camera.Yaw;
            Assert.That(first, Is.InRange(0.01f, 44.99f));
            for (int i = 0; i < fps; i++)
                camera.Advance(tuning, ClimberState.Rest, Vector3.zero, Vector3.forward, Vector2.zero, dt);
            Assert.That(camera.Yaw, Is.EqualTo(45f).Within(0.001f));
        }

        [Test]
        public void ModoManualConservaLaOrbitaAlEscalar()
        {
            tuning.automaticFraming = false;
            tuning.cameraLookSmoothing = 0f;
            camera.Advance(tuning, ClimberState.Walk, Vector3.right, Vector3.right, new Vector2(50f, -10f), 0.1f);
            camera.Advance(tuning, ClimberState.Climb, Vector3.up, Vector3.forward, Vector2.zero, 5f);
            Assert.That(camera.Lead, Is.EqualTo(Vector3.zero));
            Assert.That(camera.Yaw, Is.EqualTo(50f));
            Assert.That(camera.Pitch, Is.EqualTo(tuning.cameraPitch.x - 10f));
        }
    }
}
