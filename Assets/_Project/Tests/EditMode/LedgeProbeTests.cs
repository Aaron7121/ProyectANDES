using System.Collections.Generic;
using ANDES.Climb;
using ANDES.Player;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>
    /// Bordes a los que se sube solo al correr o saltar (Joel, 25 dic 2026). La geometría va lejos del origen para no tocar la
    /// escena abierta en el editor.
    /// </summary>
    public class LedgeProbeTests
    {
        static readonly Vector3 Feet = new(1000f, 1000f, 1000f); // corre hacia +Z

        readonly List<GameObject> created = new();
        CharacterController body;

        [SetUp]
        public void SetUp()
        {
            var player = new GameObject("Escalador");
            created.Add(player);
            player.transform.position = Feet;
            body = player.AddComponent<CharacterController>(); // las medidas del prefab Climber
            body.height = 1.8f;
            body.radius = 0.35f;
            body.center = new Vector3(0f, 0.9f, 0f);
            body.slopeLimit = 50f;
            Box(new Vector3(0f, -0.5f, 0f), new Vector3(20f, 1f, 20f)); // el suelo
        }

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject go in created) Object.DestroyImmediate(go);
            created.Clear();
        }

        GameObject Box(Vector3 centre, Vector3 size)
        {
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            created.Add(box);
            box.transform.position = Feet + centre;
            box.transform.localScale = size;
            Physics.SyncTransforms();
            return box;
        }

        // Un bloque con la cara a «distance» metros y el borde a «height».
        GameObject Block(float height, float distance = 0.6f, float depth = 3f) =>
            Box(new Vector3(0f, height / 2f, distance + depth / 2f), new Vector3(4f, height, depth));

        bool Find(out Ledge ledge, Vector3? direction = null) =>
            LedgeProbe.TryFind(Feet, direction ?? Vector3.forward, 0.75f, 0.45f, 1.5f, 15f, 0.6f, 0.45f, body,
                               Physics.DefaultRaycastLayers, out ledge);

        [TestCase(0.5f)]
        [TestCase(1f)]
        [TestCase(1.45f)]
        public void EncuentraElBorde_AunqueNoSeaEscalable(float height)
        {
            Block(height);
            Assert.IsTrue(Find(out Ledge ledge));
            Assert.AreEqual(height, ledge.Height, 0.01f);
            Assert.AreEqual(0.6f, ledge.Distance, 0.02f);
            Assert.Less((ledge.Feet - (Feet + new Vector3(0f, height, 1.2f))).magnitude, 0.03f);
            Assert.IsNull(ledge.Surface);
            Assert.IsFalse(ledge.FaceGrips);
        }

        [Test]
        public void EscalableTambien_YDiceSuSuperficie()
        {
            var surface = Block(1f).AddComponent<TestClimbSurface>();
            Assert.IsTrue(Find(out Ledge ledge));
            Assert.AreSame(surface, ledge.Surface);
            Assert.IsTrue(ledge.FaceGrips);
        }

        [TestCase(0.3f)]
        [TestCase(2f)]
        public void NiMuyBajoNiMuyAlto(float height)
        {
            Block(height);
            Assert.IsFalse(Find(out _));
        }

        [Test]
        public void UnaEscalera_NoEsUnBorde()
        {
            for (int i = 0; i < 6; i++) Block(0.3f * (i + 1), 0.45f + 0.2f * i);
            Assert.IsFalse(Find(out _));
        }

        [Test]
        public void SinSitioArriba_NoSube()
        {
            Block(1f);
            Box(new Vector3(0f, 2.4f, 2f), new Vector3(4f, 0.2f, 4f)); // un techo a 1,3 m de la repisa
            Assert.IsFalse(Find(out _));
        }

        [Test]
        public void DeLado_NoCuenta()
        {
            Block(1f, 0.45f);
            Assert.IsFalse(Find(out _, new Vector3(0.95f, 0f, 0.31f).normalized));
        }

        [Test]
        public void UnaZonaLisa_NoCuenta()
        {
            Block(1f).AddComponent<SmoothSurface>();
            Assert.IsFalse(Find(out _));
        }

        [Test]
        public void UnaRepisaInclinada_NoCuenta()
        {
            GameObject block = Block(1f, 0.6f);
            block.transform.rotation = Quaternion.Euler(-25f, 0f, 0f);
            Physics.SyncTransforms();
            Assert.IsFalse(Find(out _));
        }
    }
}
