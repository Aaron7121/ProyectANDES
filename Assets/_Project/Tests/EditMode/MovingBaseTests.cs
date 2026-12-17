using ANDES.Player;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>
    /// S2-3 (issue #50; ADR-008 y ADR-015): de pie sobre algo que se mueve, el escalador va con ello, gira solo con su
    /// guiñada, hereda su velocidad al dejarlo, resbala por lo empinado y mide las caídas respecto a lo que dejó.
    /// </summary>
    public class MovingBaseTests
    {
        const float Tolerance = 1e-4f;

        GameObject surfaceObject;
        TestClimbSurface surface;

        [SetUp]
        public void SetUp()
        {
            surfaceObject = new GameObject("Base");
            surface = surfaceObject.AddComponent<TestClimbSurface>();
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(surfaceObject);

        [Test]
        public void BaseQuieta_NoMueveNiGira()
        {
            surfaceObject.transform.SetPositionAndRotation(new Vector3(3f, 1f, 2f), Quaternion.Euler(0f, 20f, 0f));
            BasePoint point = BasePoint.On(surface, new Vector3(4f, 1.5f, 2f));
            AssertNear(Vector3.zero, point.Displacement());
            Assert.AreEqual(0f, Quaternion.Angle(Quaternion.identity, point.Turn()), 1e-3f);
        }

        [Test]
        public void BaseTrasladada_ArrastraLoMismo()
        {
            BasePoint point = BasePoint.On(surface, new Vector3(1f, 0.5f, 0f));
            surfaceObject.transform.position += new Vector3(0.025f, 0.01f, -0.02f);
            AssertNear(new Vector3(0.025f, 0.01f, -0.02f), point.Displacement());
        }

        [Test]
        public void BaseQueGira_ArrastraPorElArcoYGiraIgual()
        {
            // De pie a 2 m del eje de una base que gira 90° sobre la vertical: acaba a 2 m en la otra dirección.
            BasePoint point = BasePoint.On(surface, new Vector3(2f, 0f, 0f));
            surfaceObject.transform.rotation = Quaternion.Euler(0f, 90f, 0f);
            AssertNear(new Vector3(-2f, 0f, -2f), point.Displacement());
            Assert.AreEqual(90f, Quaternion.Angle(Quaternion.identity, point.Turn()), 1e-2f);
            AssertNear(Quaternion.Euler(0f, 90f, 0f) * Vector3.forward, point.Turn() * Vector3.forward);
        }

        [Test]
        public void BaseQueSeInclina_ArrastraPeroNoInclinaAlEscalador()
        {
            BasePoint point = BasePoint.On(surface, new Vector3(0f, 0f, 2f));
            surfaceObject.transform.rotation = Quaternion.Euler(10f, 0f, 0f); // cabeceo
            Assert.Greater(point.Displacement().magnitude, 0.1f);
            Assert.AreEqual(0f, Quaternion.Angle(Quaternion.identity, point.Turn()), 1e-2f);
        }

        [Test]
        public void BaseConEscala_ElPuntoSigueEnSuSitio()
        {
            // La losa de la plataforma tiene escala no uniforme (18 × 0,5 × 10).
            surfaceObject.transform.localScale = new Vector3(18f, 0.5f, 10f);
            BasePoint point = BasePoint.On(surface, new Vector3(3f, 0.25f, -1f));
            surfaceObject.transform.position += Vector3.right;
            AssertNear(Vector3.right, point.Displacement());
        }

        [Test]
        public void BaseDestruida_NoEstaPuesta()
        {
            BasePoint point = BasePoint.On(surface, Vector3.zero);
            Assert.IsTrue(point.IsSet);
            surface.Grippable = false;
            Assert.IsFalse(point.IsSet);
            Assert.IsFalse(default(BasePoint).IsSet);
        }

        [Test]
        public void Torsion_SoloLaGuinada()
        {
            Quaternion yaw = Quaternion.Euler(0f, 35f, 0f);
            AssertNear(yaw * Vector3.forward, BaseMotion.Twist(yaw, Vector3.up) * Vector3.forward);
            Assert.AreEqual(0f, Quaternion.Angle(Quaternion.identity,
                                                 BaseMotion.Twist(Quaternion.Euler(0f, 0f, 25f), Vector3.up)), 1e-2f);
            Assert.AreEqual(Quaternion.identity, BaseMotion.Twist(Quaternion.identity, Vector3.up));
        }

        [Test]
        public void Subir_FrenaProgresivamenteSinPenalizarAlCruzar([Values(4f, 7f)] float speed)
        {
            Vector3 Along(float slope, Vector3 wish) => BaseMotion.GroundVelocity(wish,
                Quaternion.AngleAxis(slope, Vector3.forward) * Vector3.up, speed, 40f, 0.55f);
            Vector3 gentle = Along(20f, Vector3.right);
            Vector3 steep = Along(40f, Vector3.right);
            Assert.Greater(gentle.y, 0f);
            Assert.That(gentle.magnitude, Is.InRange(steep.magnitude, speed));
            Assert.AreEqual(speed * 0.55f, steep.magnitude, Tolerance);
            Assert.AreEqual(speed, Along(40f, Vector3.left).magnitude, Tolerance);
            AssertNear(Vector3.forward * speed, Along(40f, Vector3.forward));
            AssertNear(Vector3.zero, Along(40f, Vector3.zero));
        }

        [Test]
        public void Deslizar_NoSeDetieneConImpulsoCuestaArriba()
        {
            Vector3 normal = Quaternion.AngleAxis(55f, Vector3.forward) * Vector3.up;
            Vector3 slide = BaseMotion.Slide(Vector3.right * 7f, normal, 20f, 1f / 120f, 25f, 1.8f);
            Assert.AreEqual(1.8f, slide.magnitude, Tolerance);
            Assert.Less(slide.y, 0f);
            Assert.AreEqual(0f, Vector3.Dot(normal, slide), Tolerance);
        }

        [Test]
        public void Resbalar_EnLlanoNoAcelera()
        {
            Assert.AreEqual(Vector3.zero, BaseMotion.Slide(Vector3.zero, Vector3.up, 20f, 0.1f, 30f));
        }

        [Test]
        public void Resbalar_CuestaAbajoConGravedadPorSeno()
        {
            // Pendiente de 60°: acelera g · sen 60° a lo largo del plano, hacia abajo.
            Vector3 normal = Quaternion.Euler(0f, 0f, 60f) * Vector3.up;
            Vector3 v = BaseMotion.Slide(Vector3.zero, normal, 20f, 0.1f, 30f);
            Assert.AreEqual(20f * Mathf.Sin(60f * Mathf.Deg2Rad) * 0.1f, v.magnitude, 1e-3f);
            Assert.Less(v.y, 0f);
            Assert.AreEqual(0f, Vector3.Dot(v, normal), 1e-4f);
        }

        [Test]
        public void Resbalar_NoPasaDelTope()
        {
            Vector3 normal = Quaternion.Euler(0f, 0f, 80f) * Vector3.up;
            Vector3 v = Vector3.zero;
            for (int i = 0; i < 1000; i++) v = BaseMotion.Slide(v, normal, 20f, 0.1f, 30f);
            Assert.AreEqual(30f, v.magnitude, 1e-3f);
        }

        [Test]
        public void Caida_SinBase_EnMundo()
        {
            var fall = new FallMeter();
            fall.Begin(new Vector3(0f, 10f, 0f), null);
            fall.Sample(new Vector3(0f, 11f, 0f)); // subió un poco al saltar
            Assert.AreEqual(8f, fall.End(new Vector3(0f, 3f, 0f), landedOnDeparture: false), Tolerance);
            Assert.IsFalse(fall.Active);
        }

        [Test]
        public void Caida_SobreLaMismaBaseQueSube_NoCuentaLoQueSubio()
        {
            // Salta 1 m sobre una base que sube 2 m durante el vuelo y aterriza donde salió: la caída es solo el metro
            // del salto, no los 2 m que subió la base.
            var fall = new FallMeter();
            fall.Begin(new Vector3(0f, 5f, 0f), surfaceObject.transform);
            surfaceObject.transform.position += Vector3.up * 1f;
            fall.Sample(new Vector3(0f, 7f, 0f));
            surfaceObject.transform.position += Vector3.up * 1f;
            Assert.AreEqual(1f, fall.End(new Vector3(0f, 7f, 0f), landedOnDeparture: true), Tolerance);
        }

        [Test]
        public void Caida_SobreLaMismaBaseQueBaja_CuentaSoloLaPropia()
        {
            // Se suelta de la pared a 3 m de la losa mientras la plataforma baja 2 m: cae 3 m, no 5.
            var fall = new FallMeter();
            fall.Begin(new Vector3(0f, 13f, 0f), surfaceObject.transform);
            surfaceObject.transform.position += Vector3.down * 2f;
            Assert.AreEqual(3f, fall.End(new Vector3(0f, 8f, 0f), landedOnDeparture: true), Tolerance);
        }

        [Test]
        public void Caida_AOtroSitio_EnMundo()
        {
            var fall = new FallMeter();
            fall.Begin(new Vector3(0f, 13f, 0f), surfaceObject.transform);
            surfaceObject.transform.position += Vector3.down * 2f;
            Assert.AreEqual(13f, fall.End(Vector3.zero, landedOnDeparture: false), Tolerance);
        }

        [Test]
        public void Caida_Cancelada_NoQuedaActiva()
        {
            var fall = new FallMeter();
            fall.Begin(Vector3.up, null);
            fall.Cancel();
            Assert.IsFalse(fall.Active);
        }

        static void AssertNear(Vector3 expected, Vector3 actual) =>
            Assert.Less(Vector3.Distance(expected, actual), 1e-3f, $"esperado {expected}, obtenido {actual}");
    }

    /// <summary>
    /// S2-3 (issue #50; ADR-015): lo que se mueve no empuja al CharacterController, así que el motor lo saca de lo que lo
    /// atraviesa (la losa o la pared barriendo a quien está de pie en el suelo; fallo visto al probar #60).
    /// </summary>
    public class DepenetrationTests
    {
        readonly System.Collections.Generic.List<GameObject> created = new();
        readonly Collider[] buffer = new Collider[16];
        CharacterController body;

        [SetUp]
        public void SetUp()
        {
            // Las medidas del prefab Climber: 1,8 m de alto, 0,35 de radio, piel de 8 cm.
            var player = Track(new GameObject("Escalador"));
            body = player.AddComponent<CharacterController>();
            body.height = 1.8f;
            body.radius = 0.35f;
            body.skinWidth = 0.08f;
            body.center = new Vector3(0f, 0.9f, 0f);
        }

        [TearDown]
        public void TearDown()
        {
            // Al revés y saltando lo ya destruido: los hijos se van con su padre.
            for (int i = created.Count - 1; i >= 0; i--)
                if (created[i] != null) Object.DestroyImmediate(created[i]);
            created.Clear();
        }

        GameObject Track(GameObject go)
        {
            created.Add(go);
            return go;
        }

        GameObject Block(Vector3 position)
        {
            GameObject cube = Track(GameObject.CreatePrimitive(PrimitiveType.Cube));
            cube.transform.position = position;
            Physics.SyncTransforms();
            return cube;
        }

        [Test]
        public void ParedQueEntra_LoSacaHaciaFuera()
        {
            // Cara izquierda del cubo en x = 0,1: dentro de la cápsula.
            GameObject wall = Block(new Vector3(0.6f, 0.9f, 0f));
            Vector3 push = Depenetration.Push(body, buffer, Physics.DefaultRaycastLayers);

            Assert.Less(push.x, -0.05f, $"empuje {push}");
            Assert.AreEqual(0f, push.y, 1e-3f);
            Assert.AreEqual(0f, push.z, 1e-3f);

            body.transform.position += push;
            Physics.SyncTransforms();
            bool still = Physics.ComputePenetration(body, body.transform.position, body.transform.rotation,
                wall.GetComponent<Collider>(), wall.transform.position, wall.transform.rotation, out _, out float left);
            Assert.IsTrue(!still || left < 1e-3f, $"sigue dentro {left:0.000} m");
        }

        [Test]
        public void SinSolapar_NoEmpuja()
        {
            Block(new Vector3(3f, 0.9f, 0f));
            Assert.AreEqual(Vector3.zero, Depenetration.Push(body, buffer, Physics.DefaultRaycastLayers));
        }

        [Test]
        public void OtroJugador_NoEmpuja()
        {
            // Los jugadores se apartan entre ellos con sus Move; no se empujan por solapar.
            var other = Track(new GameObject("Compañero"));
            var otherBody = other.AddComponent<CharacterController>();
            otherBody.center = new Vector3(0f, 0.9f, 0f);
            other.transform.position = new Vector3(0.3f, 0f, 0f);
            Physics.SyncTransforms();
            Assert.AreEqual(Vector3.zero, Depenetration.Push(body, buffer, Physics.DefaultRaycastLayers));
        }

        [Test]
        public void SusPropiosColliders_NoEmpujan()
        {
            GameObject child = Track(GameObject.CreatePrimitive(PrimitiveType.Capsule));
            child.transform.SetParent(body.transform, false);
            child.transform.localPosition = new Vector3(0f, 0.9f, 0f);
            Physics.SyncTransforms();
            Assert.AreEqual(Vector3.zero, Depenetration.Push(body, buffer, Physics.DefaultRaycastLayers));
        }
    }
}
