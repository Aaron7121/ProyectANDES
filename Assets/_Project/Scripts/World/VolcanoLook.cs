using UnityEngine;
using UnityEngine.Rendering;

namespace ANDES.World
{
    public static class VolcanoLook
    {
        public const string LitShaderName = "Universal Render Pipeline/Lit";
        public const string ParticleShaderName = "Universal Render Pipeline/Particles/Unlit";

        public static float Value(int seed, int x, int y)
        {
            unchecked
            {
                uint h = (uint)seed;
                h ^= (uint)x * 0x85EBCA6Bu;
                h ^= (uint)y * 0xC2B2AE35u;
                h ^= h >> 16;
                h *= 0x7FEB352Du;
                h ^= h >> 15;
                h *= 0x846CA68Bu;
                h ^= h >> 16;
                return (h & 0xFFFFFFu) / 16777215f;
            }
        }

        public static float SmoothNoise(int seed, float x, float y)
        {
            int xi = Mathf.FloorToInt(x);
            int yi = Mathf.FloorToInt(y);
            float fx = x - xi;
            float fy = y - yi;
            float ux = fx * fx * (3f - 2f * fx);
            float uy = fy * fy * (3f - 2f * fy);
            float a = Value(seed, xi, yi);
            float b = Value(seed, xi + 1, yi);
            float c = Value(seed, xi, yi + 1);
            float d = Value(seed, xi + 1, yi + 1);
            return Mathf.Lerp(Mathf.Lerp(a, b, ux), Mathf.Lerp(c, d, ux), uy);
        }

        public static float SmoothStep01(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        public static float FractalNoise(int seed, float x, float y, int octaves = 4)
        {
            float sum = 0f;
            float amp = 0.5f;
            float freq = 1f;
            float norm = 0f;
            for (int i = 0; i < octaves; i++)
            {
                sum += SmoothNoise(seed + i * 101, x * freq, y * freq) * amp;
                norm += amp;
                amp *= 0.5f;
                freq *= 2f;
            }
            return norm > 0f ? sum / norm : 0f;
        }

        public static Color32[] BuildRockPixels(int seed, int size, Color dark, Color light)
        {
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float v = y / (float)size;
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size;
                    float n = FractalNoise(seed, u * 5f, v * 5f);
                    float streak = FractalNoise(seed + 977, u * 18f, v * 2f);
                    float t = Mathf.Clamp01(n * 0.75f + streak * 0.25f);
                    pixels[y * size + x] = Color.Lerp(dark, light, t);
                }
            }
            return pixels;
        }

        public static Color32[] BuildLavaPixels(int seed, int size, Color dark, Color hot, float coverage)
        {
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                float v = y / (float)size;
                for (int x = 0; x < size; x++)
                {
                    float u = x / (float)size;
                    float n = SmoothNoise(seed, u * 6f, v * 6f);
                    float other = SmoothNoise(seed + 311, u * 11f, v * 11f);
                    float veins = Mathf.Abs(n - other);
                    float cracks = 1f - SmoothStep01(0f, 0.12f, veins);
                    float threshold = 1f - Mathf.Clamp01(coverage);
                    float patches = SmoothStep01(threshold, threshold + 0.15f, n);
                    float t = Mathf.Clamp01(cracks * 0.8f + patches * 0.6f);
                    pixels[y * size + x] = Color.Lerp(dark, hot, t);
                }
            }
            return pixels;
        }

        public static Color32[] BuildParticlePixels(int size)
        {
            var pixels = new Color32[size * size];
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x - half) / half;
                    float dy = (y - half) / half;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(1f - d);
                    a = a * a * (3f - 2f * a);
                    pixels[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }
            return pixels;
        }

        public static Texture2D ToTexture(Color32[] pixels, int size, string name, bool repeat)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                name = name,
                wrapMode = repeat ? TextureWrapMode.Repeat : TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.DontSave,
            };
            tex.SetPixels32(pixels);
            tex.Apply(true, true);
            return tex;
        }

        public static Material CreateRockMaterial(Texture2D tex, float smoothness)
        {
            var mat = new Material(Shader.Find(LitShaderName))
            {
                name = "Roca volcanica (generado)",
                hideFlags = HideFlags.DontSave,
            };
            mat.SetTexture("_BaseMap", tex);
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_Smoothness", smoothness);
            mat.SetFloat("_Metallic", 0f);
            return mat;
        }

        public static Material CreateLavaMaterial(Texture2D tex, Color baseColor, Color emission, float smoothness)
        {
            var mat = new Material(Shader.Find(LitShaderName))
            {
                name = "Lava (generado)",
                hideFlags = HideFlags.DontSave,
            };
            mat.SetTexture("_BaseMap", tex);
            mat.SetColor("_BaseColor", baseColor);
            mat.SetFloat("_Smoothness", smoothness);
            mat.SetFloat("_Metallic", 0f);
            mat.SetTexture("_EmissionMap", tex);
            mat.SetColor("_EmissionColor", emission);
            mat.EnableKeyword("_EMISSION");
            mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            return mat;
        }

        public static Material CreateParticleMaterial(Texture2D tex, Color color, bool additive)
        {
            var mat = new Material(Shader.Find(ParticleShaderName))
            {
                name = additive ? "Brasas (generado)" : "Ceniza (generado)",
                hideFlags = HideFlags.DontSave,
            };
            mat.SetTexture("_BaseMap", tex);
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
            mat.SetFloat("_DstBlend", (float)(additive ? BlendMode.One : BlendMode.OneMinusSrcAlpha));
            mat.SetFloat("_ZWrite", 0f);
            mat.renderQueue = (int)RenderQueue.Transparent;
            return mat;
        }
    }
}
