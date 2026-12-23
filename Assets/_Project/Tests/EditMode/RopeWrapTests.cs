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

        [Test]
        public void Sweep_StopsAPointOfTheDrawnRopeAtTheSurface()
        {
            Box(O);
            Vector3 above = O + new Vector3(0f, 1.5f, 0f);
            Vector3 inside = O + new Vector3(0f, 0.5f, 0f);
            Assert.IsTrue(RopeWrap.Sweep(above, inside, Settings, null, out RaycastHit hit), "baja contra la cara de arriba");
            Assert.AreEqual(O.y + 1f, hit.point.y, 1e-3f);
            Assert.That(Vector3.Dot(hit.normal, Vector3.up), Is.GreaterThan(0.99f));
            Assert.IsFalse(RopeWrap.Sweep(above, above + Vector3.right, Settings, null, out _), "por fuera no toca");
        }

        [Test]
        public void Sweep_IgnoresTheClimberAndTriggers()
        {
            var climber = new GameObject("Escalador");
            created.Add(climber);
            Box(O, climber.transform);
            Vector3 above = O + new Vector3(0f, 1.5f, 0f);
            Vector3 inside = O + new Vector3(0f, 0.5f, 0f);
            Assert.IsFalse(RopeWrap.Sweep(above, inside, Settings, climber.transform, out _), "su cuerpo no la para");

            GameObject trigger = Box(O + new Vector3(10f, 0f, 0f));
            trigger.GetComponent<Collider>().isTrigger = true;
            Physics.SyncTransforms();
            Vector3 offset = new(10f, 0f, 0f);
            Assert.IsFalse(RopeWrap.Sweep(above + offset, inside + offset, Settings, null, out _), "ni un disparador");
        }

        // -------------------------------------------------------------------------------------------------------------
        // Entre compañeros se mueven los dos extremos (GDD 4.2, 21 dic 2026): cada uno cae por su lado de una cornisa.

        const float Tolerance = 0.6f;

        // Mueve los dos extremos en línea recta, en pasos de frame, poniendo al día la cuerda en cada uno.
        static void Move(RopeWrap wrap, ref Vector3 a, ref Vector3 b, Vector3 toA, Vector3 toB, int frames = 40)
        {
            Vector3 fromA = a, fromB = b;
            for (int f = 1; f <= frames; f++)
            {
                Vector3 nextA = Vector3.Lerp(fromA, toA, f / (float)frames);
                Vector3 nextB = Vector3.Lerp(fromB, toB, f / (float)frames);
                wrap.Update(nextA, a, nextB, b, Settings, null, null);
                a = nextA;
                b = nextB;
            }
        }

        static Vector3 At(float x, float y, float z = 0f) => O + new Vector3(x, y, z);

        [Test]
        public void BothEnds_FallingOnEachSide_RestOnTheLedge()
        {
            Box(O); // arista de arriba a 1 m, de -1 a 1 m de ancho
            var wrap = new RopeWrap();
            Vector3 a = At(1.6f, 2.2f), b = At(-1.6f, 2.2f);
            Move(wrap, ref a, ref b, At(1.6f, -1.2f), At(-1.6f, -0.8f));
            Assert.AreEqual(2, wrap.Count, "un apoyo en cada arista");
            Assert.That(Vector3.Distance(wrap.PointAt(0), At(1f, 1f)), Is.LessThan(0.35f), "el primero, por donde cae el ancla");
            Assert.That(Vector3.Distance(wrap.PointAt(1), At(-1f, 1f)), Is.LessThan(0.35f), "el último, por donde cae él");
            Assert.IsTrue(wrap.Rests(a, b, Tolerance), "la cornisa sostiene a los dos");
            Assert.Greater(wrap.PathLength(a, b), 2f + 1.8f + 1.8f, "el largo va por encima de la cornisa, no a través");
        }

        [Test]
        public void BothEnds_OneAfterTheOther_RestOnTheLedge()
        {
            Box(O);
            var wrap = new RopeWrap();
            Vector3 a = At(0.5f, 2.2f), b = At(-0.5f, 2.2f);
            Move(wrap, ref a, ref b, a, At(-1.6f, 2.2f));
            Move(wrap, ref a, ref b, a, At(-1.6f, -1f));
            Assert.IsFalse(wrap.Rests(a, b, Tolerance), "con uno de pie arriba no es contrapeso");
            Move(wrap, ref a, ref b, At(1.6f, 2.2f), b);
            Move(wrap, ref a, ref b, At(1.6f, -1f), b);
            Assert.AreEqual(2, wrap.Count);
            Assert.IsTrue(wrap.Rests(a, b, Tolerance));
        }

        [Test]
        public void ThinPlatform_StaysHookedThoughTheySeeEachOtherBelow()
        {
            GameObject platform = Box(O);
            platform.transform.localScale = new Vector3(2f, 0.2f, 2f); // arriba a 0,1 m
            Physics.SyncTransforms();
            var wrap = new RopeWrap();
            Vector3 a = At(1.5f, 1.3f), b = At(-1.5f, 1.3f);
            Move(wrap, ref a, ref b, At(1.5f, -2.5f), At(-1.5f, -2.5f));
            Assert.IsFalse(Physics.Linecast(a, b), "por debajo se ven");
            Assert.AreEqual(2, wrap.Count, "pero la cuerda pasa por encima de la plataforma");
            Assert.IsTrue(wrap.Rests(a, b, Tolerance));

            Move(wrap, ref a, ref b, a, At(-1.5f, 1.3f));
            Move(wrap, ref a, ref b, a, At(0f, 1.3f)); // vuelve a estar de pie encima
            Assert.AreEqual(1, wrap.Count, "su lado se suelta; el del que cuelga sigue en la arista");
            Assert.IsFalse(wrap.Rests(a, b, Tolerance));
        }

        [Test]
        public void VerticalPole_DoesNotHoldThem()
        {
            GameObject pole = Box(O);
            pole.transform.localScale = new Vector3(0.6f, 20f, 0.6f);
            Physics.SyncTransforms();
            var wrap = new RopeWrap();
            Vector3 a = At(1.5f, 0f, 0.6f), b = At(-1.5f, 0f, 0.6f);
            Move(wrap, ref a, ref b, At(1.5f, 0f, -0.6f), At(-1.5f, 0f, -0.6f));
            Assert.Greater(wrap.Count, 0, "la cuerda rodea el poste");
            Move(wrap, ref a, ref b, a + Vector3.down, b + Vector3.down);
            Assert.IsFalse(wrap.Rests(a, b, Tolerance), "por un poste la cuerda resbala");
        }

        [Test]
        public void CopyReversed_IsTheSameRopeFromTheOtherEnd()
        {
            Box(O);
            var wrap = new RopeWrap();
            Vector3 a = At(1.6f, 2.2f), b = At(-1.6f, 2.2f);
            Move(wrap, ref a, ref b, At(1.6f, -1.2f), At(-1.6f, -0.8f));
            var other = new RopeWrap();
            other.CopyFrom(wrap, reversed: true);
            Assert.AreEqual(wrap.PathLength(a, b), other.PathLength(b, a), 1e-4f);
            Assert.That(Vector3.Distance(wrap.PointAt(0), other.PointAt(1)), Is.LessThan(1e-4f));
            Assert.IsTrue(other.Rests(b, a, Tolerance));
        }
    }

    /// <summary>
    /// S4 · B5 (issue #88; GDD 4.2, propuesto): el ancla recoge la cuerda sola (<see cref="RopeCatch"/>). Apoyado no
    /// cuenta la que sobra; cayendo, se bloquea al bajar la holgura por debajo de donde se soltó.
    /// </summary>
    public class RopeCatchTests
    {
        const float Slack = 0.5f;
        const float Rope = 8f;

        [Test]
        public void Letting_Go_HangsJustBelowWhereItLetGo()
        {
            var c = new RopeCatch();
            c.Track(false, 10f, 2f, Slack); // trepando, el pecho a 10 m y a 2 m del ancla
            c.Track(true, 9.7f, 2.3f, Slack);
            Assert.IsFalse(c.Locked, "aún dentro de la holgura");
            Assert.AreEqual(Rope, c.Length(Rope), "sin bloquear, la cuerda da todo su largo");
            c.Track(true, 9.45f, 2.55f, Slack);
            Assert.IsTrue(c.Locked);
            Assert.AreEqual(2.55f, c.Length(Rope), 1e-5f, "lo para con lo que hay entre el ancla y él");
            c.Track(true, 9f, 3f, Slack);
            Assert.AreEqual(2.55f, c.Length(Rope), 1e-5f, "bloqueada, no suelta más");
        }

        [Test]
        public void Jump_ThatComesBackToItsHeightDoesNotLock()
        {
            var c = new RopeCatch();
            c.Track(false, 5f, 3f, Slack); // de pie
            c.Track(true, 6f, 4f, Slack);  // sube
            c.Track(true, 5f, 5f, Slack);  // vuelve a su altura, más lejos del ancla
            Assert.IsFalse(c.Locked, "un salto que vuelve a su altura no la bloquea");
            Assert.AreEqual(Rope, c.Length(Rope));
        }

        [Test]
        public void Grabbing_AgainStartsOver()
        {
            var c = new RopeCatch();
            c.Track(false, 10f, 2f, Slack);
            c.Track(true, 9f, 3f, Slack);
            Assert.IsTrue(c.Locked);
            c.Track(false, 9f, 3f, Slack); // se agarra
            Assert.IsFalse(c.Locked);
            Assert.AreEqual(9f, c.TakeoffY);
            c.Track(true, 8.6f, 3.4f, Slack);
            Assert.IsFalse(c.Locked, "la holgura cuenta desde el nuevo apoyo");
        }

        [Test]
        public void Slack_AsLongAsTheRopeFallsToItsEnd()
        {
            var c = new RopeCatch();
            c.Track(false, 10f, 0.5f, Rope);
            c.Track(true, 5f, 5.5f, Rope);
            Assert.IsFalse(c.Locked);
            Assert.AreEqual(Rope, c.Length(Rope), "como la cuerda larga de antes");
            c.Track(true, 1.9f, 8.6f, Rope);
            Assert.AreEqual(Rope, c.Length(Rope), "nunca más que el largo de la cuerda");
        }
    }
}
