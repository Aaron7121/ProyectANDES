using ANDES.World;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>
    /// Horizonte por capas (ADR-028): la cordillera es determinista (misma semilla, mismas montañas en todas las
    /// máquinas), tiene la forma pedida y la bruma la funde con el horizonte. El paralaje hace que una capa parezca más
    /// lejos de lo que está.
    /// </summary>
    public class HorizonTests
    {
        static HorizonTuning NewTuning() => ScriptableObject.CreateInstance<HorizonTuning>();

        static HorizonLayer Layer(int seed = 7, int peaks = 10, int sides = 5, int shoulders = 1) => new HorizonLayer
        {
            name = "Prueba", distance = 500f, distanceJitter = 0.1f, peaks = peaks, height = new Vector2(50f, 100f),
            width = new Vector2(60f, 120f), sides = sides, shoulders = shoulders, parallax = 0.5f, haze = 0.3f, seed = seed,
        };

        [Test]
        public void MismaSemilla_MismaCordillera()
        {
            HorizonTuning t = NewTuning();
            HorizonMeshData a = HorizonMountains.Build(Layer(), t, Color.white);
            HorizonMeshData b = HorizonMountains.Build(Layer(), t, Color.white);
            Assert.AreEqual(a.Vertices.Count, b.Vertices.Count);
            for (int i = 0; i < a.Vertices.Count; i++) Assert.AreEqual(a.Vertices[i], b.Vertices[i]);
            Object.DestroyImmediate(t);
        }

        [Test]
        public void OtraSemilla_OtraCordillera()
        {
            HorizonTuning t = NewTuning();
            HorizonMeshData a = HorizonMountains.Build(Layer(seed: 1), t, Color.white);
            HorizonMeshData b = HorizonMountains.Build(Layer(seed: 2), t, Color.white);
            Assert.AreNotEqual(a.Vertices[0], b.Vertices[0]);
            Object.DestroyImmediate(t);
        }

        [Test]
        public void SombreadoPlano_TresVerticesYUnColorPorTriangulo()
        {
            HorizonTuning t = NewTuning();
            HorizonLayer layer = Layer(peaks: 10, sides: 5, shoulders: 1);
            HorizonMeshData d = HorizonMountains.Build(layer, t, Color.white);
            int peaks = layer.peaks * (1 + layer.shoulders);
            int triangles = peaks * layer.sides * 3; // por lado: dos de la base al anillo medio y uno a la cima
            Assert.AreEqual(triangles * 3, d.Triangles.Count);
            Assert.AreEqual(d.Vertices.Count, d.Triangles.Count);
            Assert.AreEqual(d.Vertices.Count, d.Colors.Count);
            for (int i = 0; i < d.Colors.Count; i += 3)
                Assert.IsTrue(d.Colors[i] == d.Colors[i + 1] && d.Colors[i] == d.Colors[i + 2]);
            Object.DestroyImmediate(t);
        }

        [Test]
        public void LosPicosQuedanCercaDeSuAnilloYDentroDeSuAltura()
        {
            HorizonTuning t = NewTuning();
            HorizonLayer layer = Layer(shoulders: 0);
            HorizonMeshData d = HorizonMountains.Build(layer, t, Color.white);
            foreach (Vector3 v in d.Vertices)
            {
                float r = new Vector2(v.x, v.z).magnitude;
                Assert.Greater(r, layer.distance * 0.7f);
                Assert.Less(r, layer.distance * 1.3f);
                Assert.LessOrEqual(v.y, layer.height.y + 1e-3f);
                Assert.GreaterOrEqual(v.y, -t.baseSink - 1e-3f);
            }
            Object.DestroyImmediate(t);
        }

        [Test]
        public void Bruma_FundeElColorConElHorizonte()
        {
            HorizonTuning t = NewTuning();
            Color haze = new Color(1f, 0.5f, 0.5f);
            Color clear = HorizonMountains.FaceColor(Vector3.up, Vector3.up, t, 0f, haze);
            Color full = HorizonMountains.FaceColor(Vector3.up, Vector3.up, t, 1f, haze);
            Assert.AreEqual(t.litColor.r, clear.r, 1e-3f, "sin bruma, la cara al sol tiene el color de luz");
            Assert.AreEqual(haze.r, full.r, 1e-3f);
            Assert.AreEqual(haze.g, full.g, 1e-3f);
            Object.DestroyImmediate(t);
        }

        [Test]
        public void CaraAlSol_MasClaraQueDeEspaldas()
        {
            HorizonTuning t = NewTuning();
            Color lit = HorizonMountains.FaceColor(Vector3.up, Vector3.up, t, 0f, Color.white);
            Color dark = HorizonMountains.FaceColor(Vector3.down, Vector3.up, t, 0f, Color.white);
            Assert.Greater(lit.r + lit.g + lit.b, dark.r + dark.g + dark.b);
            Object.DestroyImmediate(t);
        }

        [Test]
        public void Paralaje_LaCapaPareceMasLejos()
        {
            var layer = new HorizonLayer { distance = 900f, parallax = 0.8f };
            Assert.AreEqual(4500f, layer.ApparentDistance, 1f);
            layer.parallax = 0f;
            Assert.AreEqual(900f, layer.ApparentDistance, 1e-3f);
        }

        [Test]
        public void CapasIniciales_DeCercaALejos_ConMasBrumaYParalaje()
        {
            HorizonLayer[] layers = HorizonTuning.DefaultLayers();
            for (int i = 1; i < layers.Length; i++)
            {
                Assert.Greater(layers[i].distance, layers[i - 1].distance);
                Assert.GreaterOrEqual(layers[i].haze, layers[i - 1].haze);
                Assert.GreaterOrEqual(layers[i].parallax, layers[i - 1].parallax);
            }
        }

        [TestCase(180f, 12f)]
        [TestCase(90f, 45f)]
        [TestCase(0f, 5f)]
        public void Sol_QuedaDondeDicenAzimutYElevacion(float azimuth, float elevation)
        {
            HorizonTuning t = NewTuning();
            t.sunAzimuth = azimuth;
            t.sunElevation = elevation;
            Vector3 toSun = t.SunRotation * Vector3.back; // la luz avanza hacia delante; el sol queda detrás
            Assert.AreEqual(Mathf.Sin(elevation * Mathf.Deg2Rad), toSun.y, 1e-3f);
            Assert.AreEqual(Mathf.Sin(azimuth * Mathf.Deg2Rad) * Mathf.Cos(elevation * Mathf.Deg2Rad), toSun.x, 1e-3f);
            Assert.AreEqual(Mathf.Cos(azimuth * Mathf.Deg2Rad) * Mathf.Cos(elevation * Mathf.Deg2Rad), toSun.z, 1e-3f);
            Object.DestroyImmediate(t);
        }

        [Test]
        public void Atmosfera_DevuelveElSolYRespetaLoMovidoAMano()
        {
            HorizonTuning t = NewTuning();
            t.applySun = true;
            var go = new GameObject("SolDePrueba");
            Light light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 0.7f;
            Quaternion before = Quaternion.Euler(60f, 10f, 0f);
            go.transform.rotation = before;
            var atmosphere = new HorizonAtmosphere();
            try
            {
                atmosphere.Apply(t, go.transform, light, null);
                Assert.AreEqual(t.sunIntensity, light.intensity, 1e-3f);
                atmosphere.Restore();
                Assert.AreEqual(0.7f, light.intensity, 1e-3f);
                Assert.Less(Quaternion.Angle(before, go.transform.rotation), 0.1f);

                Quaternion byHand = Quaternion.Euler(25f, 80f, 0f);
                atmosphere.Apply(t, go.transform, light, null);
                go.transform.rotation = byHand;
                atmosphere.Restore();
                Assert.Less(Quaternion.Angle(byHand, go.transform.rotation), 0.1f, "el giro hecho a mano se conserva");
            }
            finally
            {
                atmosphere.Restore();
                Object.DestroyImmediate(go);
                Object.DestroyImmediate(t);
            }
        }

        [Test]
        public void Atmosfera_ConTodoApagado_NoTocaNada()
        {
            HorizonTuning t = NewTuning();
            var go = new GameObject("SolDePrueba");
            Light light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 0.7f;
            Color ambient = RenderSettings.ambientSkyColor;
            var atmosphere = new HorizonAtmosphere();
            atmosphere.Apply(t, go.transform, light, null);
            Assert.AreEqual(0.7f, light.intensity, 1e-3f);
            Assert.AreEqual(ambient, RenderSettings.ambientSkyColor);
            Assert.AreEqual(0, go.transform.childCount);
            atmosphere.Restore();
            Object.DestroyImmediate(go);
            Object.DestroyImmediate(t);
        }
    }
}
