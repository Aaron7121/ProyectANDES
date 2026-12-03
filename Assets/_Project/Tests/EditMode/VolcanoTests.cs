using ANDES.World;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;

namespace ANDES.Tests
{
    public class VolcanoLookTests
    {
        [Test]
        public void Value_EsDeterministaYEnRango()
        {
            for (int seed = -3; seed <= 3; seed++)
            {
                for (int x = -4; x <= 4; x++)
                {
                    for (int y = -4; y <= 4; y++)
                    {
                        float a = VolcanoLook.Value(seed, x, y);
                        float b = VolcanoLook.Value(seed, x, y);
                        Assert.That(a, Is.EqualTo(b));
                        Assert.That(a, Is.InRange(0f, 1f));
                    }
                }
            }
        }

        [Test]
        public void SmoothNoise_EsDeterministaYEnRango()
        {
            for (int i = 0; i < 200; i++)
            {
                float x = i * 0.37f;
                float y = i * -0.61f;
                float a = VolcanoLook.SmoothNoise(7, x, y);
                float b = VolcanoLook.SmoothNoise(7, x, y);
                Assert.That(a, Is.EqualTo(b));
                Assert.That(a, Is.InRange(0f, 1f));
            }
        }

        [Test]
        public void FractalNoise_EsDeterministaYEnRango()
        {
            for (int i = 0; i < 100; i++)
            {
                float a = VolcanoLook.FractalNoise(19, i * 0.2f, i * 0.13f);
                float b = VolcanoLook.FractalNoise(19, i * 0.2f, i * 0.13f);
                Assert.That(a, Is.EqualTo(b));
                Assert.That(a, Is.InRange(0f, 1f));
            }
        }

        [Test]
        public void BuildRockPixels_MismaSemillaMismosPixeles()
        {
            Color32[] a = VolcanoLook.BuildRockPixels(7, 32, Color.black, Color.white);
            Color32[] b = VolcanoLook.BuildRockPixels(7, 32, Color.black, Color.white);
            CollectionAssert.AreEqual(a, b);
            Assert.That(a.Length, Is.EqualTo(32 * 32));
        }

        [Test]
        public void BuildLavaPixels_TienePixelesCalientesYSombra()
        {
            Color32[] pixels = VolcanoLook.BuildLavaPixels(19, 32, Color.black, Color.white, 0.45f);
            int hot = 0;
            int dark = 0;
            int minValue = int.MaxValue;
            int maxValue = 0;
            foreach (Color32 p in pixels)
            {
                int value = p.r + p.g + p.b;
                if (value > 300) hot++;
                if (value < 60) dark++;
                if (value < minValue) minValue = value;
                if (value > maxValue) maxValue = value;
            }
            Assert.That(hot, Is.GreaterThan(0), $"hot={hot} dark={dark} min={minValue} max={maxValue}");
            Assert.That(dark, Is.GreaterThan(0), $"hot={hot} dark={dark} min={minValue} max={maxValue}");
        }

        [Test]
        public void BuildParticlePixels_CentroOpacoBordeTransparente()
        {
            Color32[] pixels = VolcanoLook.BuildParticlePixels(16);
            int center = 8 * 16 + 8;
            Assert.That(pixels[center].a, Is.GreaterThan(200));
            Assert.That(pixels[0].a, Is.LessThan(50));
        }

        [Test]
        public void ToTexture_RespetaTamanoYFiltro()
        {
            Texture2D tex = VolcanoLook.ToTexture(VolcanoLook.BuildParticlePixels(8), 8, "prueba", false);
            Assert.That(tex.width, Is.EqualTo(8));
            Assert.That(tex.height, Is.EqualTo(8));
            Assert.That(tex.wrapMode, Is.EqualTo(TextureWrapMode.Clamp));
            Object.DestroyImmediate(tex);
        }
    }

    public class VolcanoEnvironmentTests
    {
        GameObject root;
        VolcanoEnvironment environment;
        VolcanoTuning tuning;

        [SetUp]
        public void SetUp()
        {
            root = new GameObject("PruebaVolcan");
            tuning = ScriptableObject.CreateInstance<VolcanoTuning>();
            tuning.textureSize = 8;
            tuning.emberRate = 10;
            tuning.ashRate = 10;
            environment = root.AddComponent<VolcanoEnvironment>();
            environment.Tuning = tuning;
        }

        [TearDown]
        public void TearDown()
        {
            if (environment != null) environment.Restore();
            if (root != null) Object.DestroyImmediate(root);
            if (tuning != null) Object.DestroyImmediate(tuning);
        }

        [Test]
        public void Apply_CreaPostProcesoYParticulas()
        {
            environment.Apply();
            Assert.That(environment.Applied, Is.True);

            Transform post = root.transform.Find("Volcan (post)");
            Assert.That(post, Is.Not.Null);
            var volume = post.GetComponent<Volume>();
            Assert.That(volume, Is.Not.Null);
            Assert.That(volume.isGlobal, Is.True);
            Assert.That(volume.sharedProfile, Is.Not.Null);
            Assert.That(volume.sharedProfile.components.Count, Is.GreaterThanOrEqualTo(4));

            Assert.That(root.transform.Find("Brasas"), Is.Not.Null);
            Assert.That(root.transform.Find("Ceniza"), Is.Not.Null);
        }

        [Test]
        public void Restore_LimpiaTodoLoGenerado()
        {
            environment.Apply();
            Assert.That(environment.Applied, Is.True);

            environment.Restore();
            Assert.That(environment.Applied, Is.False);
            Assert.That(root.transform.Find("Volcan (post)"), Is.Null);
            Assert.That(root.transform.Find("Brasas"), Is.Null);
            Assert.That(root.transform.Find("Ceniza"), Is.Null);
        }

        [Test]
        public void Apply_EsIdempotente()
        {
            environment.Apply();
            environment.Apply();
            Assert.That(root.transform.Find("Volcan (post)"), Is.Not.Null);
            Assert.That(root.transform.Find("Brasas"), Is.Not.Null);
            int postCount = 0;
            for (int i = 0; i < root.transform.childCount; i++)
                if (root.transform.GetChild(i).name == "Volcan (post)") postCount++;
            Assert.That(postCount, Is.EqualTo(1));
        }
    }

    public class VolcanoTuningTests
    {
        [Test]
        public void PorDefecto_LosValoresEstanEnRango()
        {
            var tuning = ScriptableObject.CreateInstance<VolcanoTuning>();
            Assert.That(tuning.textureSize, Is.GreaterThanOrEqualTo(8));
            Assert.That(tuning.emberRate, Is.InRange(0, 2000));
            Assert.That(tuning.ashRate, Is.InRange(0, 4000));
            Assert.That(tuning.vfxRadius, Is.GreaterThan(0f));
            Assert.That(tuning.lavaCoverage, Is.InRange(0f, 1f));
            Assert.That(tuning.bloomThreshold, Is.InRange(0f, 2f));
            Assert.That(tuning.vignetteIntensity, Is.InRange(0f, 1f));
            Object.DestroyImmediate(tuning);
        }
    }
}
