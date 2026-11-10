using System.Collections.Generic;
using ANDES.Climb;
using ANDES.Player;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>
    /// B4 (issue #30): solo se agarra lo marcado como escalable. La geometría se crea lejos del origen para no tocar
    /// la escena que esté abierta en el editor.
    /// </summary>
    public class ClimbProbeTests
    {
        const float Radius = 0.2f;
        const float Reach = 0.8f;
        const float MinClimbAngle = 45f;
        static readonly Vector3 Chest = new(1000f, 1000f, 1000f);

        readonly List<GameObject> created = new();

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject go in created) Object.DestroyImmediate(go);
            created.Clear();
        }

        [Test]
        public void Agarra_UnaParedConClimbable()
        {
            GameObject wall = Wall(frontZ: 0.6f, climbable: true);

            Assert.IsTrue(GripForward(out ClimbContact grip));
            Assert.AreSame(wall.GetComponent<TestClimbSurface>(), grip.Surface);
            Assert.That(grip.Point.z - Chest.z, Is.EqualTo(0.6f).Within(1e-3f));
            Assert.That(Vector3.Angle(grip.Normal, Vector3.back), Is.LessThan(1f));
        }

        [Test]
        public void NoAgarra_UnaParedSinClimbable()
        {
            Wall(frontZ: 0.6f, climbable: false);
            Assert.IsFalse(GripForward(out _));
        }

        [Test]
        public void NoAgarra_UnClimbableQueNoSePuedeAgarrar()
        {
            GameObject wall = Wall(frontZ: 0.6f, climbable: true);
            wall.GetComponent<TestClimbSurface>().Grippable = false;
            Assert.IsFalse(GripForward(out _));
        }

        [Test]
        public void NoAgarra_UnClimbableDeRedSinSpawnear()
        {
            // El Climbable real exige estar spawneado (ADR-006); sin NetworkManager nunca lo está.
            GameObject wall = Wall(frontZ: 0.6f, climbable: false);
            wall.AddComponent<Climbable>();
            Assert.IsFalse(GripForward(out _));
        }

        [Test]
        public void NoAgarra_FueraDeAlcance()
        {
            Wall(frontZ: Reach + 0.1f, climbable: true);
            Assert.IsFalse(GripForward(out _));
        }

        [Test]
        public void NoAgarra_UnSueloPlanoAunqueSeaClimbable()
        {
            Box("Suelo", Chest + new Vector3(0f, -0.6f, 0f), new Vector3(4f, 0.2f, 4f), Quaternion.identity, true);
            Assert.IsFalse(Grip(Vector3.down, null, out _));
        }

        [Test]
        public void Agarra_UnVoladizo()
        {
            // Inclinada 30° sobre el escalador: la normal apunta hacia abajo.
            Box("Voladizo", Chest + new Vector3(0f, 0f, 0.7f), new Vector3(4f, 4f, 0.2f), Quaternion.Euler(-30f, 0f, 0f),
                true);

            Assert.IsTrue(GripForward(out ClimbContact grip));
            Assert.That(Vector3.Angle(grip.Normal, Vector3.up), Is.GreaterThan(90f));
        }

        [Test]
        public void NoAgarra_SiDelanteHayAlgoNoEscalable()
        {
            Wall(frontZ: 0.6f, climbable: true);
            Box("Obstáculo", Chest + new Vector3(0f, 0f, 0.35f), new Vector3(1f, 1f, 0.1f), Quaternion.identity, false);
            Assert.IsFalse(GripForward(out _));
        }

        [Test]
        public void IgnoraLosCollidersDelPropioEscalador()
        {
            GameObject wall = Wall(frontZ: 0.6f, climbable: true);
            var climber = new GameObject("Escalador");
            created.Add(climber);
            GameObject nose = Box("Nariz", Chest + new Vector3(0f, 0f, 0.35f), new Vector3(0.2f, 0.2f, 0.2f),
                                  Quaternion.identity, false);
            nose.transform.SetParent(climber.transform, worldPositionStays: true);
            Physics.SyncTransforms();

            Assert.IsTrue(Grip(Vector3.forward, climber.transform, out ClimbContact grip));
            Assert.AreSame(wall.GetComponent<TestClimbSurface>(), grip.Surface);
        }

        [Test]
        public void Agarra_UnColliderHijoDeUnClimbable()
        {
            var parent = new GameObject("Pared compuesta");
            created.Add(parent);
            var surface = parent.AddComponent<TestClimbSurface>();
            GameObject piece = Wall(frontZ: 0.6f, climbable: false);
            piece.transform.SetParent(parent.transform, worldPositionStays: true);
            Physics.SyncTransforms();

            Assert.IsTrue(GripForward(out ClimbContact grip));
            Assert.AreSame(surface, grip.Surface);
        }

        [Test]
        public void HayHueco_SiNadaOcupaLaCapsula()
        {
            Box("Suelo", Chest, new Vector3(4f, 0.2f, 4f), Quaternion.identity, false);
            Vector3 feet = Chest + Vector3.up * 0.1f;
            Assert.IsTrue(ClimbProbe.HasRoomToStand(feet, 1.8f, 0.35f, Physics.DefaultRaycastLayers, null));
        }

        [Test]
        public void NoHayHueco_SiAlgoOcupaLaCapsula()
        {
            Box("Suelo", Chest, new Vector3(4f, 0.2f, 4f), Quaternion.identity, false);
            Box("Techo bajo", Chest + Vector3.up * 1.2f, new Vector3(4f, 0.2f, 4f), Quaternion.identity, false);
            Vector3 feet = Chest + Vector3.up * 0.1f;
            Assert.IsFalse(ClimbProbe.HasRoomToStand(feet, 1.8f, 0.35f, Physics.DefaultRaycastLayers, null));
        }

        [TestCase(0f, false)]
        [TestCase(44f, false)]
        [TestCase(45f, true)]
        [TestCase(90f, true)]
        [TestCase(150f, true)]
        public void InclinacionEscalable(float slopeDegrees, bool climbable)
        {
            Vector3 normal = Quaternion.Euler(slopeDegrees, 0f, 0f) * Vector3.up;
            Assert.AreEqual(climbable, ClimbProbe.IsClimbableSlope(normal, MinClimbAngle));
        }

        bool GripForward(out ClimbContact grip) => Grip(Vector3.forward, null, out grip);

        static bool Grip(Vector3 direction, Transform self, out ClimbContact grip) =>
            ClimbProbe.TryFindGrip(Chest, direction, Radius, Reach, MinClimbAngle, Physics.DefaultRaycastLayers, self,
                                   out grip);

        // Pared de 4 × 4 m frente al pecho, con la cara delantera a «frontZ» metros.
        GameObject Wall(float frontZ, bool climbable) =>
            Box("Pared", Chest + new Vector3(0f, 0f, frontZ + 0.1f), new Vector3(4f, 4f, 0.2f), Quaternion.identity,
                climbable);

        GameObject Box(string name, Vector3 center, Vector3 size, Quaternion rotation, bool climbable)
        {
            var go = new GameObject(name);
            go.transform.SetPositionAndRotation(center, rotation);
            go.AddComponent<BoxCollider>().size = size;
            if (climbable) go.AddComponent<TestClimbSurface>();
            created.Add(go);
            Physics.SyncTransforms();
            return go;
        }
    }
}
