using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ANDES.Colossus
{
    /// <summary>Recursos del greybox compartidos por todas las huellas de esta instancia.</summary>
    sealed class ImpactMedia : System.IDisposable
    {
        public readonly Mesh Core, Wave, Clock, Earth, Front;
        public readonly AudioClip Thud;
        readonly Material solid, smoke, shockwave;
        readonly Texture2D cloud;
        readonly Mesh stone;

        public ImpactMedia(ImpactFeedbackProfile p)
        {
            // El shader de sprites incluido en GraphicsSettings admite color de vértice, alfa y dos caras.
            var shader = Shader.Find("Sprites/Default");
            solid = new Material(shader) { name = "Suelo y avisos" };
            cloud = DustTexture();
            smoke = new Material(shader) { name = "Polvo", mainTexture = cloud };
            Core = Ring("Huella", p.warning, 0.08f, false);
            Wave = Ring("Límite de onda", p.warning, 0.025f, true);
            Clock = Ring("Tiempo restante", p.countdown, 0.015f, false);
            if (p.shockwaveShader != null && p.shockwaveShader.isSupported)
            {
                shockwave = new Material(p.shockwaveShader);
                shockwave.SetFloat("_Width", p.trailWidth);
                shockwave.SetFloat("_Height", p.slashHeight);
                shockwave.SetColor("_Tint", p.waveColor);
                Front = ShockwaveMesh();
            }
            else Front = Ring("Frente de onda", p.waveColor, 0.045f, false);
            Earth = Fracture(p.soil);
            stone = Fragment();
            Thud = ImpactSound();
        }

        public void Dispose()
        {
            Object.Destroy(solid);
            Object.Destroy(smoke);
            Object.Destroy(cloud);
            Object.Destroy(Core);
            Object.Destroy(Wave);
            Object.Destroy(Clock);
            Object.Destroy(Front);
            if (shockwave != null) Object.Destroy(shockwave);
            Object.Destroy(Earth);
            Object.Destroy(stone);
            Object.Destroy(Thud);
        }

        public Transform Shape(GameObject root, Mesh shape)
        {
            var go = new GameObject(shape.name);
            go.transform.SetParent(root.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = shape;
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = shape == Front && shockwave != null ? shockwave : solid;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            return go.transform;
        }

        public ParticleSystem Particles(GameObject root, bool dust)
        {
            var go = new GameObject(dust ? "Polvo" : "Piedras");
            go.transform.SetParent(root.transform, false);
            var system = go.AddComponent<ParticleSystem>();
            var main = system.main;
            main.playOnAwake = main.loop = false;
            main.gravityModifier = dust ? 0f : 1f;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            main.maxParticles = 128;
            var emission = system.emission;
            emission.enabled = false;
            var shape = system.shape;
            shape.enabled = false;
            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = dust ? smoke : solid;
            if (dust)
            {
                var size = system.sizeOverLifetime;
                size.enabled = true;
                size.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.3f, 1f, 1f));
                var fade = system.colorOverLifetime;
                fade.enabled = true;
                var gradient = new Gradient();
                gradient.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                    new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0f, 1f) });
                fade.color = gradient;
            }
            else
            {
                renderer.renderMode = ParticleSystemRenderMode.Mesh;
                renderer.mesh = stone;
            }
            return system;
        }

        static Texture2D DustTexture()
        {
            const int n = 48;
            var texture = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
            for (int i = 0; i < n; i++)
            for (int j = 0; j < n; j++)
            {
                float u = (i + 0.5f) / n, v = (j + 0.5f) / n;
                float d = new Vector2(u - 0.5f, v - 0.5f).magnitude;
                float alpha = Mathf.SmoothStep(0f, 1f, 1f - 2f * d) * Mathf.PerlinNoise(u * 5f, v * 5f);
                texture.SetPixel(i, j, new Color(1f, 1f, 1f, alpha));
            }
            texture.Apply(true, true);
            return texture;
        }

        static Vector3 Radial(float turns)
        {
            float angle = turns * Mathf.PI * 2f;
            return new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
        }

        static Mesh Ring(string name, Color color, float width, bool dashed)
        {
            var mesh = new Faces();
            const int n = 96;
            for (int i = 0; i < n; i++)
            {
                if (dashed && i % 4 == 3) continue;
                Vector3 a = Radial((float)i / n), b = Radial((i + 1f) / n);
                float inner = 1f - width, edge = inner - width * 0.5f;
                mesh.Quad(a, b, b * inner, a * inner, color);
                mesh.Quad(a * inner, b * inner, b * edge, a * edge, Color.black);
            }
            return mesh.Build(name);
        }

        // Disco y cuatro planos verticales en una sola llamada. El canal rojo identifica los filos.
        static Mesh ShockwaveMesh()
        {
            var mesh = new Faces();
            const int segments = 192;
            for (int i = 0; i < segments; i++)
            {
                Vector3 a = Radial((float)i / segments), b = Radial((i + 1f) / segments);
                mesh.Triangle(Vector3.zero, a, b, Color.black);
            }
            for (int i = 0; i < 4; i++)
            {
                Vector3 tip = Radial((i + 0.5f) / 4f);
                mesh.Quad(tip * 0.5f, tip, tip + Vector3.up, tip * 0.5f + Vector3.up, Color.red);
            }
            return mesh.Build("Frente de onda");
        }

        static Mesh Fracture(Color soil)
        {
            var mesh = new Faces();
            var random = new System.Random(37); // no altera la semilla de juego
            float Noise() => (float)random.NextDouble();
            const int n = 15;
            for (int i = 0; i < n; i++)
            {
                Vector3 a = Radial((float)i / n), b = Radial((i + 0.84f) / n);
                Vector3 lip = (a + b).normalized * (1f + Noise() * 0.18f) + Vector3.up * (0.3f + Noise() * 0.7f);
                Vector3 baseA = a * 0.74f, baseB = b * 0.74f, edge = (a + b).normalized * (1.3f + Noise() * 0.4f);
                mesh.Triangle(baseA, lip, baseB, soil * 0.62f);
                mesh.Triangle(baseA, lip, edge, soil);
                mesh.Triangle(baseB, lip, edge, Color.Lerp(soil, Color.white, Noise() * 0.18f));
                Vector3 kink = a * 1.38f, offset = (a - b) * 0.11f;
                mesh.Quad(baseA, baseA + offset, kink + offset, kink, Color.black);
                mesh.Triangle(kink, kink + offset, Radial((i - Noise()) / n) * (1.7f + Noise()), Color.black);
            }
            return mesh.Build("Suelo levantado");
        }

        static Mesh Fragment()
        {
            var mesh = new Faces();
            for (int i = 0; i < 4; i++)
            {
                Vector3 a = Radial(i / 4f) * 0.5f, b = Radial((i + 1) / 4f) * 0.5f;
                mesh.Triangle(a, b, Vector3.up * 0.46f, i % 2 == 0 ? Color.white : Color.gray);
                mesh.Triangle(a, b, Vector3.down * 0.32f, Color.gray);
            }
            return mesh.Build("Esquirla");
        }

        sealed class Faces
        {
            readonly List<Vector3> positions = new();
            readonly List<Color32> colors = new();

            public void Triangle(Vector3 a, Vector3 b, Vector3 c, Color color)
            {
                positions.Add(a); positions.Add(b); positions.Add(c);
                colors.Add(color); colors.Add(color); colors.Add(color);
            }

            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color color)
            {
                Triangle(a, b, c, color);
                Triangle(a, c, d, color);
            }

            public Mesh Build(string name)
            {
                var indices = new int[positions.Count];
                for (int i = 0; i < indices.Length; i++) indices[i] = i;
                var mesh = new Mesh { name = name };
                mesh.SetVertices(positions);
                mesh.SetColors(colors);
                mesh.SetTriangles(indices, 0);
                return mesh;
            }
        }

        // Transitorio de roca, grave descendente y cola de ruido filtrado. Un solo clip mono por coloso.
        static AudioClip ImpactSound()
        {
            const int rate = 22050;
            var samples = new float[rate * 2];
            var random = new System.Random(113);
            float low = 0f, phase = 0f;
            for (int i = 0; i < samples.Length; i++)
            {
                float t = (float)i / rate;
                float noise = (float)random.NextDouble() * 2f - 1f;
                low = Mathf.Lerp(low, noise, 0.06f);
                phase += 2f * Mathf.PI * (46f + 67f * Mathf.Exp(-20f * t)) / rate;
                float sample = 0.62f * Mathf.Sin(phase) * Mathf.Exp(-6f * t)
                    + 0.28f * noise * Mathf.Exp(-32f * t) + 1.3f * low * Mathf.Exp(-3f * t);
                samples[i] = Mathf.Clamp(sample, -1f, 1f) * Mathf.Min(1f, t * 400f) * Mathf.Min(1f, (2f - t) * 10f);
            }
            AudioClip clip = AudioClip.Create("Golpe de roca", samples.Length, 1, rate, false);
            clip.SetData(samples, 0);
            return clip;
        }
    }
}
