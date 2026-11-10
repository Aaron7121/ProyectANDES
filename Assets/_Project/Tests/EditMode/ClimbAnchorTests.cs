using ANDES.Player;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>B4 (issue #30): el agarre guarda superficie + pose local y la pose de mundo sigue a la superficie.</summary>
    public class ClimbAnchorTests
    {
        GameObject surfaceObject;
        TestClimbSurface surface;

        [SetUp]
        public void SetUp()
        {
            surfaceObject = new GameObject("Superficie");
            surface = surfaceObject.AddComponent<TestClimbSurface>();
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(surfaceObject);

        [Test]
        public void GuardaLaPoseEnElEspacioLocalDeLaSuperficie()
        {
            surfaceObject.transform.SetPositionAndRotation(new Vector3(2f, 1f, 0f), Quaternion.Euler(0f, 30f, 0f));
            var feet = new Vector3(3f, 2f, -0.5f);
            Quaternion facing = Quaternion.LookRotation(Vector3.forward);

            var anchor = ClimbAnchor.FromWorld(surface, feet, facing);

            Assert.AreSame(surface, anchor.Surface);
            AssertNear(surfaceObject.transform.InverseTransformPoint(feet), anchor.LocalPosition);
            AssertNear(Quaternion.Inverse(surfaceObject.transform.rotation) * facing, anchor.LocalRotation);
        }

        [Test]
        public void SinMoverLaSuperficie_DevuelveLaMismaPose()
        {
            surfaceObject.transform.SetPositionAndRotation(new Vector3(-4f, 0f, 7f), Quaternion.Euler(10f, 45f, 0f));
            var feet = new Vector3(1f, 3f, 2f);
            Quaternion facing = Quaternion.Euler(0f, 200f, 0f);

            var anchor = ClimbAnchor.FromWorld(surface, feet, facing);

            AssertNear(feet, anchor.WorldPosition);
            AssertNear(facing, anchor.WorldRotation);
        }

        [Test]
        public void SiLaSuperficieSeMueveYGira_ElCuerpoLaSigue()
        {
            surfaceObject.transform.SetPositionAndRotation(new Vector3(2f, 0f, 0f), Quaternion.identity);
            Quaternion facing = Quaternion.LookRotation(Vector3.forward);
            var anchor = ClimbAnchor.FromWorld(surface, new Vector3(3f, 2f, -0.5f), facing);

            Quaternion turn = Quaternion.Euler(0f, 90f, 0f);
            surfaceObject.transform.SetPositionAndRotation(new Vector3(5f, 0f, 3f), turn);

            // Local (1, 2, -0,5) girado 90° en Y es (-0,5, 2, -1); más la nueva posición (5, 0, 3).
            AssertNear(new Vector3(4.5f, 2f, 2f), anchor.WorldPosition);
            AssertNear(turn * facing, anchor.WorldRotation);
        }

        [Test]
        public void NoEsValido_PorDefecto() => Assert.IsFalse(default(ClimbAnchor).IsValid);

        [Test]
        public void EsValido_MientrasLaSuperficieSePuedeAgarrar()
        {
            var anchor = ClimbAnchor.FromWorld(surface, Vector3.zero, Quaternion.identity);
            Assert.IsTrue(anchor.IsValid);

            surface.Grippable = false;
            Assert.IsFalse(anchor.IsValid);
        }

        [Test]
        public void NoEsValido_SiLaSuperficieSeDestruye()
        {
            var anchor = ClimbAnchor.FromWorld(surface, Vector3.zero, Quaternion.identity);
            Object.DestroyImmediate(surface);
            Assert.IsFalse(anchor.IsValid);
        }

        static void AssertNear(Vector3 expected, Vector3 actual) =>
            Assert.That(Vector3.Distance(expected, actual), Is.LessThan(1e-4f), $"esperado {expected}, real {actual}");

        static void AssertNear(Quaternion expected, Quaternion actual) =>
            Assert.That(Quaternion.Angle(expected, actual), Is.LessThan(0.01f), $"esperado {expected}, real {actual}");
    }
}
