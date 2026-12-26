using ANDES.Player;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    public class CameraFollowTests
    {
        MovementTuning tuning;

        [SetUp]
        public void SetUp()
        {
            tuning = ScriptableObject.CreateInstance<MovementTuning>();
            tuning.cameraFollowTime = new Vector2(0.15f, 0.2f);
            tuning.cameraPoseTime = 0.22f;
            tuning.cameraMaxLag = 1f;
            tuning.cameraDepthLag = 0.5f;
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(tuning);

        [Test]
        public void PorDefectoNoCambiaNada()
        {
            var plain = ScriptableObject.CreateInstance<MovementTuning>();
            Assert.IsFalse(plain.SmoothFollow);
            Assert.That(plain.cameraLeadTime, Is.Zero);
            Assert.That(plain.cameraReturnTime, Is.Zero);
            Object.DestroyImmediate(plain);
        }

        [TestCase(30)]
        [TestCase(60)]
        [TestCase(144)]
        public void UnCambioDePosturaNoSeVeDeGolpeYLlega(int fps)
        {
            float dt = 1f / fps;
            var follow = new CameraFollow();
            follow.Advance(tuning, Vector3.zero, 0.1f, 0f, dt);
            Vector3 grabbed = new(0f, 0.9f, 1.4f);
            follow.Advance(tuning, grabbed, 0.1f, 0f, dt);
            Assert.That(follow.Point.magnitude, Is.LessThan(0.15f), "Frame del agarre");
            float left = (grabbed - follow.Point).magnitude, fastest = 0f;
            for (int i = 0; i < fps * 2; i++)
            {
                Vector3 before = follow.Point;
                follow.Advance(tuning, grabbed, 0.1f, 0f, dt);
                float now = (grabbed - follow.Point).magnitude;
                Assert.That(now, Is.LessThanOrEqualTo(left + 1e-4f), "Sin rebote");
                left = now;
                fastest = Mathf.Max(fastest, (follow.Point - before).magnitude / dt);
            }
            Assert.That(left, Is.LessThan(0.005f));
            Assert.That(fastest, Is.LessThan(8f), "Metros por segundo");
        }

        [TestCase(30)]
        [TestCase(144)]
        public void ArrancaSuaveYNoSeQuedaMasAtrasQueElTope(int fps)
        {
            float dt = 1f / fps;
            var follow = new CameraFollow();
            follow.Advance(tuning, Vector3.zero, 10f, 0f, dt);
            Vector3 target = Vector3.right * (16f * dt);
            follow.Advance(tuning, target, 10f, 0f, dt);
            Assert.That(follow.Point.x, Is.LessThan(target.x * 0.5f), "Arranque");
            for (int i = 0; i < fps * 3; i++)
            {
                target += Vector3.right * (16f * dt);
                follow.Advance(tuning, target, 10f, 0f, dt);
                Assert.That((target - follow.Point).magnitude, Is.LessThan(tuning.cameraMaxLag * 1.25f));
            }
        }

        [TestCase(60)]
        [TestCase(144)]
        public void NiLoAltoDelSaltoNiElSueloFrenanEnSecoLaCamara(int fps)
        {
            float dt = 1f / fps, height = 0f, speed = 6.8f;
            var follow = new CameraFollow();
            follow.Advance(tuning, Vector3.zero, 1f, 0f, dt);
            Vector3 before = follow.Point;
            float last = 0f;
            for (int i = 0; i < fps * 2; i++)
            {
                height = Mathf.Max(0f, height + speed * dt);
                speed -= 16.5f * dt;
                follow.Advance(tuning, Vector3.up * height, 1f, 0f, dt);
                float now = (follow.Point.y - before.y) / dt;
                Assert.That(Mathf.Abs(now - last) / dt, Is.LessThan(60f), "Aceleración de la cámara, en m/s²");
                before = follow.Point;
                last = now;
            }
        }

        [Test]
        public void HaciaLaCamaraSeQuedaAtrasLaMitadQueDeLado()
        {
            tuning.cameraMaxLag = 0f;
            Assert.That(Lag(Vector3.forward), Is.EqualTo(Lag(Vector3.right) * 0.5f).Within(0.01f));
        }

        float Lag(Vector3 direction)
        {
            var follow = new CameraFollow();
            Vector3 target = Vector3.zero;
            for (int i = 0; i < 180; i++)
            {
                follow.Advance(tuning, target, 1f, 0f, 1f / 60f);
                target += direction * (5f / 60f);
            }
            return Vector3.Dot(target - direction * (5f / 60f) - follow.Point, direction);
        }

        [TestCase(30)]
        [TestCase(144)]
        public void ElEncuadreAutomaticoArrancaDespacioYLlegaAlMismoSitio(int fps)
        {
            float dt = 1f / fps;
            tuning.cameraReturnTime = 0.4f;
            var framing = new CameraFraming(0f, tuning.cameraPitch.x);
            framing.Advance(tuning, ClimberState.Climb, Vector3.zero, Vector3.right, Vector2.zero, dt);
            Assert.That(framing.Yaw / dt, Is.LessThan(tuning.cameraReturnSpeed * 0.4f), "Primer frame");
            for (int i = 0; i < fps * 4; i++)
            {
                float yaw = framing.Yaw;
                framing.Advance(tuning, ClimberState.Climb, Vector3.zero, Vector3.right, Vector2.zero, dt);
                Assert.That(framing.Yaw - yaw, Is.InRange(-0.001f, tuning.cameraReturnSpeed * dt + 0.001f));
            }
            Assert.That(framing.Yaw, Is.EqualTo(90f).Within(0.05f));
            Assert.That(framing.Pitch, Is.EqualTo(tuning.cameraPitch.y).Within(0.05f));
        }

        [Test]
        public void SaltarALaCarreraNoQuitaLaAnticipacion()
        {
            tuning.cameraLeadTime = 0.3f;
            Vector3 run = Vector3.right * tuning.sprintSpeed;
            var framing = new CameraFraming(0f, tuning.cameraPitch.x);
            for (int i = 0; i < 240; i++)
                framing.Advance(tuning, i < 180 ? ClimberState.Walk : ClimberState.Fall, run, Vector3.right, Vector2.zero, 1f / 60f);
            Assert.That(framing.Lead.x, Is.EqualTo(tuning.cameraLead).Within(0.01f));
            for (int i = 0; i < 180; i++)
                framing.Advance(tuning, ClimberState.Rest, Vector3.zero, Vector3.right, Vector2.zero, 1f / 60f);
            Assert.That(framing.Lead.magnitude, Is.LessThan(0.01f));
        }
    }
}
