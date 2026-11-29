using System.Collections.Generic;
using ANDES.Player;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>
    /// S4 · B5 (issue #88; ADR-023): la cuerda rodea lo que se interpone en vez de atravesarlo (<see cref="RopeWrap"/>).
    /// Una caja de 2 m hace de coloso; el ancla está sobre ella y el extremo baja por su lado derecho, así que la cuerda
    /// tiene que doblar la arista de arriba a la derecha. La geometría va lejos del origen para no tocar la escena abierta.
    /// </summary>
    public class RopeWrapTests
    {
        static readonly Vector3 O = new(2000f, 2000f, 2000f);
        static readonly Vector3 Anchor = O + new Vector3(-0.5f, 1.3f, 0f);
        static readonly Vector3 Beside = O + new Vector3(2f, 1.3f, 0f); // a la derecha, a la altura del ancla: se ve
        static readonly Vector3 Below = O + new Vector3(2f, -1.5f, 0f); // abajo a la derecha: la caja tapa
        static readonly Vector3 Corner = O + new Vector3(1f, 1f, 0f);
        static readonly RopeWrapSettings Settings = new(Physics.DefaultRaycastLayers, 0.12f, 0.08f);

        readonly List<GameObject> created = new();

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject go in created)
                if (go != null) Object.DestroyImmediate(go);
            created.Clear();
        }

        GameObject Box(Vector3 center, Transform parent = null)
        {
            GameObject box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            created.Add(box);
            box.name = "Coloso de prueba";
            box.transform.position = center;
            box.transform.localScale = Vector3.one * 2f;
            if (parent != null) box.transform.SetParent(parent, worldPositionStays: true);
            Physics.SyncTransforms();
            return box;
        }

        static RopeWrap WrapBelow(Transform ignore = null)
        {
            var wrap = new RopeWrap();
            wrap.Update(Anchor, Beside, Beside, Settings, ignore);
            Assert.AreEqual(0, wrap.Count, "con la línea libre, la cuerda va recta");
            wrap.Update(Anchor, Below, Beside, Settings, ignore);
            return wrap;
        }

        [Test]
        public void Wraps_AtTheEdgeItBends()
        {
            Box(O);
            RopeWrap wrap = WrapBelow();
            Assert.AreEqual(1, wrap.Count, "un apoyo en la arista");
            Assert.That(Vector3.Distance(wrap.PointAt(0), Corner), Is.LessThan(0.3f),
                        $"el apoyo cae cerca de la arista que dobla, no en la cara: {wrap.PointAt(0) - O}");
            Assert.IsFalse(Physics.Linecast(wrap.PointAt(0), Below), "del apoyo al extremo la cuerda ya no atraviesa");
        }

        [Test]
        public void Length_GoesAroundThePivots()
        {
            Box(O);
            RopeWrap wrap = WrapBelow();
            float fixedLength = Vector3.Distance(Anchor, wrap.PointAt(0));
            Assert.AreEqual(fixedLength, wrap.FixedLength(Anchor), 1e-4f);
            Assert.AreEqual(fixedLength + Vector3.Distance(wrap.PointAt(0), Below), wrap.PathLength(Anchor, Below), 1e-4f);
            Assert.Greater(wrap.PathLength(Anchor, Below), Vector3.Distance(Anchor, Below), "rodear es más largo que atravesar");
        }

        [Test]
        public void Unwraps_WhenTheLineIsClearAgain()
        {
            Box(O);
            RopeWrap wrap = WrapBelow();
            Assert.AreEqual(1, wrap.Count);
            wrap.Update(Anchor, Beside, Below, Settings, null);
            Assert.AreEqual(0, wrap.Count, "de vuelta arriba, la cuerda se desenrolla");
        }

        [Test]
        public void Pivot_MovesWithThePartItTouches()
        {
            GameObject box = Box(O);
            RopeWrap wrap = WrapBelow();
            Vector3 before = wrap.PointAt(0);
            box.transform.position += new Vector3(0f, 0f, 0.5f);
            Physics.SyncTransforms();
            Assert.That(Vector3.Distance(wrap.PointAt(0), before + new Vector3(0f, 0f, 0.5f)), Is.LessThan(1e-4f),
                        "el apoyo va en el espacio de la parte, como el agarre (ADR-002)");
        }

        [Test]
        public void Pivot_GoesAwayWithItsCollider()
        {
            GameObject box = Box(O);
            RopeWrap wrap = WrapBelow();
            Object.DestroyImmediate(box);
            Physics.SyncTransforms();
            wrap.Update(Anchor, Below, Below, Settings, null);
            Assert.AreEqual(0, wrap.Count, "sin lo que la sujetaba, la cuerda vuelve a ir recta");
        }

        [Test]
        public void Ignores_TheClimbersOwnBody()
        {
            var climber = new GameObject("Escalador");
            created.Add(climber);
            Box(O, climber.transform);
            RopeWrap wrap = WrapBelow(climber.transform);
            Assert.AreEqual(0, wrap.Count, "su propio cuerpo no enrolla la cuerda");
        }

        [Test]
        public void Ignores_Triggers()
        {
            GameObject box = Box(O);
            box.GetComponent<Collider>().isTrigger = true;
            Physics.SyncTransforms();
            RopeWrap wrap = WrapBelow();
            Assert.AreEqual(0, wrap.Count, "un disparador (un punto débil) no es pared");
        }
    }
}
