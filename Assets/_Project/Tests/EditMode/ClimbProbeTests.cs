using System.Collections.Generic;
using ANDES.Climb;
using ANDES.Player;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>
    /// B4 (issue #30): solo se agarra lo marcado como escalable. B8 (issue #49): con cualquier ángulo, también bajo los
    /// pies, y doblando esquinas exteriores. La geometría se crea lejos del origen para no tocar la escena que esté
    /// abierta en el editor.
    /// </summary>
    public class ClimbProbeTests
    {
        const float Radius = 0.2f;
        const float Reach = 0.8f;
        const float Offset = 0.45f;
        static readonly Vector3 Chest = new(1000f, 1000f, 1000f);

        readonly List<GameObject> created = new();

        [TearDown]
        public void TearDown()
        {
            foreach (GameObject go in created) Object.DestroyImmediate(go);
            created.Clear();
        }

        [Test]
        public void AgarreAlrededor_AlcanzaDeLadoYDeEspaldas([Values(90f, 180f, 270f)] float yaw)
        {
            GameObject wall = Wall(0.95f, true);
            Vector3 forward = Quaternion.Euler(0f, yaw, 0f) * Vector3.forward;
            Assert.IsTrue(ClimbProbe.TryFindGripAround(Chest, forward, Radius, 1f, Physics.DefaultRaycastLayers,
                                                       null, out ClimbContact grip));
            Assert.AreSame(wall.GetComponent<Collider>(), grip.Collider);
        }

        [Test]
        public void AgarreAlrededor_MallaNoConvexaEnDiagonal()
        {
            var wall = GameObject.CreatePrimitive(PrimitiveType.Cube);
            created.Add(wall);
            Object.DestroyImmediate(wall.GetComponent<BoxCollider>());
            wall.AddComponent<MeshCollider>().sharedMesh = wall.GetComponent<MeshFilter>().sharedMesh;
            wall.AddComponent<TestClimbSurface>();
            Quaternion turn = Quaternion.Euler(0f, 112f, 0f);
            wall.transform.SetPositionAndRotation(Chest + turn * Vector3.forward * 1.48f, turn);
            Physics.SyncTransforms();
            Assert.IsTrue(ClimbProbe.TryFindGripAround(Chest, Vector3.forward, Radius, 1f,
                                                       Physics.DefaultRaycastLayers, null, out ClimbContact contact));
            Assert.LessOrEqual(Vector3.Distance(Chest, contact.Point), 1f);
        }

        [Test]
        public void AgarreAlrededor_NoCruzaUnaZonaLisa()
        {
            Wall(0.75f, true);
            Wall(0.4f, true).AddComponent<SmoothSurface>();
            Assert.IsFalse(ClimbProbe.TryFindGripAround(Chest, Vector3.back, Radius, 1f, Physics.DefaultRaycastLayers,
                                                        null, out _));
        }

        [Test]
        public void AgarreReciente_SigueLaBasePeroRespetaLimiteYObstaculos()
        {
            GameObject wall = Wall(0.7f, true);
            Assert.IsTrue(GripForward(out ClimbContact grip));
            var recent = BasePoint.On(grip.Surface, grip.Point);
            wall.transform.position += Vector3.forward * 0.4f;
            Physics.SyncTransforms();
            bool Recover(float reach) => ClimbProbe.TryRecoverGrip(Chest, recent, grip.Collider, reach,
                                                                   Physics.DefaultRaycastLayers, null, out _);
            Assert.IsFalse(Recover(1f));
            Assert.IsTrue(Recover(1.2f));
            Wall(0.5f, false);
            Assert.IsFalse(Recover(1.2f));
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
        public void Agarra_UnSueloPlanoClimbableBajoLosPies()
        {
            // De pie, el pecho está a 1,2 m del suelo: el rayo hacia abajo llega con su alcance.
            GameObject floor = Box("Suelo", Chest + new Vector3(0f, -1.3f, 0f), new Vector3(4f, 0.2f, 4f),
                                   Quaternion.identity, true);

            Assert.IsTrue(ClimbProbe.TryFindGripBelow(Chest, 1.4f, Physics.DefaultRaycastLayers, null,
                                                      out ClimbContact grip));
            Assert.AreSame(floor.GetComponent<TestClimbSurface>(), grip.Surface);
            Assert.That(Vector3.Angle(grip.Normal, Vector3.up), Is.LessThan(1f));
        }

        [Test]
        public void NoAgarra_UnSueloBajoLosPiesSinClimbable()
        {
            Box("Suelo", Chest + new Vector3(0f, -1.3f, 0f), new Vector3(4f, 0.2f, 4f), Quaternion.identity, false);
            Assert.IsFalse(ClimbProbe.TryFindGripBelow(Chest, 1.4f, Physics.DefaultRaycastLayers, null, out _));
        }

        [Test]
        public void Agarra_UnTechoClimbable()
        {
            Box("Techo", Chest + new Vector3(0f, 0.6f, 0f), new Vector3(4f, 0.2f, 4f), Quaternion.identity, true);

            Assert.IsTrue(Grip(Vector3.up, null, out ClimbContact grip));
            Assert.That(Vector3.Angle(grip.Normal, Vector3.down), Is.LessThan(1f));
        }

        // Esquinas exteriores (B8). Bloque de 2 × 2 × 2 m con la cara delantera en z = Chest.z + Offset, así que el
        // pecho cuelga a «Offset» de ella; su borde derecho está en x = Chest.x + 1 y el de arriba en y = Chest.y + 1.

        [Test]
        public void DoblaEsquinaExterior_HaciaUnCostado()
        {
            GameObject block = Block(climbable: true);
            Vector3 chest = Chest + new Vector3(0.95f, 0f, 0f); // a 5 cm del borde derecho

            Assert.IsTrue(Wrap(chest, Vector3.right, out ClimbContact grip));
            Assert.AreSame(block.GetComponent<TestClimbSurface>(), grip.Surface);
            Assert.That(Vector3.Angle(grip.Normal, Vector3.right), Is.LessThan(1f), "Pasa a la cara derecha.");
            Assert.That(grip.Point.x - Chest.x, Is.EqualTo(1f).Within(1e-3f));
        }

        [Test]
        public void DoblaEsquinaExterior_PorEncimaAlTecho()
        {
            Block(climbable: true);
            Vector3 chest = Chest + new Vector3(0f, 0.95f, 0f); // a 5 cm del borde de arriba

            Assert.IsTrue(Wrap(chest, Vector3.up, out ClimbContact grip));
            Assert.That(Vector3.Angle(grip.Normal, Vector3.up), Is.LessThan(1f), "Pasa a la cara de arriba.");
            Assert.That(grip.Point.z, Is.GreaterThan(Chest.z + Offset), "El agarre queda encima del bloque.");
        }

        [Test]
        public void NoDoblaEsquinaExterior_SiElBloqueNoEsEscalable()
        {
            Block(climbable: false);
            Assert.IsFalse(Wrap(Chest + new Vector3(0.95f, 0f, 0f), Vector3.right, out _));
        }

        [Test]
        public void NoDoblaEsquinaExterior_SinNadaPasadoElBorde()
        {
            // Sin bloque no hay cara a la que pasar: el escalador se queda en el borde.
            Assert.IsFalse(Wrap(Chest + new Vector3(0.95f, 0f, 0f), Vector3.right, out _));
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

        bool GripForward(out ClimbContact grip) => Grip(Vector3.forward, null, out grip);

        static bool Grip(Vector3 direction, Transform self, out ClimbContact grip) =>
            ClimbProbe.TryFindGrip(Chest, direction, Radius, Reach, Physics.DefaultRaycastLayers, self, out grip);

        // Un paso de 10 cm desde «chest» que se sale de la cara delantera (normal hacia -Z, hacia el escalador).
        static bool Wrap(Vector3 chest, Vector3 direction, out ClimbContact grip) =>
            ClimbProbe.TryWrapOuterCorner(chest, direction, 0.1f, Vector3.back, Offset, Reach,
                                          Physics.DefaultRaycastLayers, null, out grip);

        GameObject Block(bool climbable) =>
            Box("Bloque", Chest + new Vector3(0f, 0f, Offset + 1f), new Vector3(2f, 2f, 2f), Quaternion.identity,
                climbable);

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
