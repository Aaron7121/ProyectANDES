using System;
using System.Collections.Generic;
using UnityEngine;

namespace ANDES.World
{
    /// <summary>Vértices, colores y triángulos de una capa, listos para un Mesh (ADR-028).</summary>
    public sealed class HorizonMeshData
    {
        public readonly List<Vector3> Vertices = new List<Vector3>();
        public readonly List<Color> Colors = new List<Color>();
        public readonly List<int> Triangles = new List<int>();
    }

    /// <summary>
    /// Genera una capa de montañas low poly (ADR-028): un anillo de picos facetados alrededor del origen. Cada pico es una
    /// base de <see cref="HorizonLayer.sides"/> lados, un anillo intermedio torcido y una cima desplazada, con picos más
    /// pequeños pegados (hombros) para que se lea como cordillera. Sombreado plano: cada triángulo lleva sus propios
    /// vértices y un color horneado según hacia dónde mira respecto del sol, fundido con el color del horizonte según la
    /// bruma de la capa, como en la referencia. Así no hace falta luz en tiempo real y se ve igual en todas las máquinas.
    /// Determinista: la misma semilla da la misma cordillera.
    /// </summary>
    public static class HorizonMountains
    {
        public static HorizonMeshData Build(HorizonLayer layer, HorizonTuning t, Color hazeColor)
        {
            var data = new HorizonMeshData();
            var random = new System.Random(layer.seed);
            Vector3 sun = t.sunDirection.sqrMagnitude > 1e-6f ? t.sunDirection.normalized : Vector3.up;
            int peaks = Math.Max(1, layer.peaks);
            for (int i = 0; i < peaks; i++)
            {
                float angle = (i + Range(random, -0.35f, 0.35f)) / peaks * Mathf.PI * 2f;
                float radius = layer.distance * (1f + Range(random, -layer.distanceJitter, layer.distanceJitter));
                var center = new Vector3(Mathf.Sin(angle) * radius, -t.baseSink, Mathf.Cos(angle) * radius);
                float height = Range(random, layer.height.x, layer.height.y);
                float width = Range(random, layer.width.x, layer.width.y);
                AddPeak(data, random, center, height + t.baseSink, width, layer, t, sun, hazeColor);

                // Hombros: picos más bajos a los lados, a lo largo del anillo.
                var along = new Vector3(Mathf.Cos(angle), 0f, -Mathf.Sin(angle));
                for (int s = 0; s < layer.shoulders; s++)
                {
                    float side = (s % 2 == 0 ? 1f : -1f) * Range(random, 0.35f, 0.6f) * width;
                    float h = height * Range(random, 0.35f, 0.7f);
                    AddPeak(data, random, center + along * side, h + t.baseSink, width * Range(random, 0.5f, 0.8f), layer,
                        t, sun, hazeColor);
                }
            }
            return data;
        }

        static void AddPeak(HorizonMeshData data, System.Random random, Vector3 center, float height, float width,
            HorizonLayer layer, HorizonTuning t, Vector3 sun, Color haze)
        {
            int n = Math.Max(3, layer.sides);
            float twist = Range(random, 0f, Mathf.PI * 2f);
            var top = center + new Vector3(Range(random, -0.12f, 0.12f) * width, height,
                Range(random, -0.12f, 0.12f) * width);
            var baseRing = new Vector3[n];
            var midRing = new Vector3[n];
            float midHeight = height * Range(random, 0.38f, 0.55f);
            for (int k = 0; k < n; k++)
            {
                float a = twist + k * Mathf.PI * 2f / n;
                float r = 0.5f * width * Range(random, 0.8f, 1.15f);
                baseRing[k] = center + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r);
                float a2 = a + Range(random, -0.25f, 0.25f);
                float r2 = r * Range(random, 0.45f, 0.65f);
                Vector3 mid = center + new Vector3(Mathf.Cos(a2) * r2, midHeight * Range(random, 0.85f, 1.15f),
                    Mathf.Sin(a2) * r2);
                midRing[k] = Vector3.Lerp(mid, new Vector3(top.x, mid.y, top.z), 0.25f); // se inclina hacia la cima
            }
            Vector3 axis = center + Vector3.up * (height * 0.5f);
            for (int k = 0; k < n; k++)
            {
                int j = (k + 1) % n;
                AddFace(data, random, baseRing[k], baseRing[j], midRing[j], axis, t, sun, layer.haze, haze);
                AddFace(data, random, baseRing[k], midRing[j], midRing[k], axis, t, sun, layer.haze, haze);
                AddFace(data, random, midRing[k], midRing[j], top, axis, t, sun, layer.haze, haze);
            }
        }

        // Un triángulo con sus tres vértices propios (sombreado plano), orientado hacia fuera del pico.
        static void AddFace(HorizonMeshData data, System.Random random, Vector3 a, Vector3 b, Vector3 c, Vector3 axis,
            HorizonTuning t, Vector3 sun, float hazeAmount, Color haze)
        {
            Vector3 normal = Vector3.Cross(b - a, c - a);
            Vector3 outward = (a + b + c) / 3f - axis;
            if (Vector3.Dot(normal, outward) < 0f)
            {
                (b, c) = (c, b);
                normal = -normal;
            }
            normal = normal.sqrMagnitude > 1e-8f ? normal.normalized : Vector3.up;
            Color color = FaceColor(normal, sun, t, hazeAmount, haze, Range(random, -t.faceJitter, t.faceJitter));
            int start = data.Vertices.Count;
            data.Vertices.Add(a);
            data.Vertices.Add(b);
            data.Vertices.Add(c);
            data.Colors.Add(color);
            data.Colors.Add(color);
            data.Colors.Add(color);
            data.Triangles.Add(start);
            data.Triangles.Add(start + 1);
            data.Triangles.Add(start + 2);
        }

        /// <summary>
        /// Color de una cara: de la sombra a la luz según cuánto mira al sol, con una variación pequeña por cara, y
        /// fundido con el color del horizonte según la bruma.
        /// </summary>
        public static Color FaceColor(Vector3 normal, Vector3 sun, HorizonTuning t, float hazeAmount, Color haze,
            float jitter = 0f)
        {
            float light = Mathf.Clamp01(Vector3.Dot(normal, sun) * 0.5f + 0.5f + jitter);
            light = light * light * (3f - 2f * light); // más contraste entre caras, como en la referencia
            Color shaded = Color.Lerp(t.shadowColor, t.litColor, light);
            Color result = Color.Lerp(shaded, haze, Mathf.Clamp01(hazeAmount));
            result.a = 1f;
            return result;
        }

        static float Range(System.Random random, float min, float max) => min + (float)random.NextDouble() * (max - min);
    }
}
