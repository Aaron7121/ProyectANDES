using System;
using ANDES.Player;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>
    /// ADR-018: el poncho de una sola tela (<see cref="ClimberCapeCloth"/>) sobre un cono de 12 cadenas, parecido al del
    /// escalador nuevo. Quieto conserva su forma; un brazo que sube queda tapado sin arrastrar el pecho ni inflar la tela;
    /// no se estira a lo largo; se mece y se asienta; y se comporta igual a cualquier fps.
    /// </summary>
    public class ClimberCapeClothTests
    {
        const int Chains = 12, Stride = 5;
        static readonly Vector3 Shoulder = new(-0.14f, 0.16f, -0.02f);
        static readonly Vector3 RestElbow = new(-0.25f, -0.01f, -0.03f), RestWrist = new(-0.34f, -0.17f, -0.02f);

        // La cadena 00 delante (+Z) y creciendo hacia la izquierda (−X), como en el modelo.
        static Vector3[] Rest()
        {
            var points = new Vector3[Chains * Stride];
            for (int k = 0; k < Chains; k++)
                for (int j = 0; j < Stride; j++)
                {
                    float angle = k * 30f * Mathf.Deg2Rad, side = Mathf.Abs(Mathf.Sin(angle));
                    float radius = Mathf.Lerp(0.17f, 0.24f, side) + Mathf.Lerp(0.015f, 0.045f, side) * j;
                    points[k * Stride + j] = new Vector3(-Mathf.Sin(angle) * radius,
                                                         0.21f - Mathf.Lerp(0.145f, 0.1f, side * side) * j,
                                                         Mathf.Cos(angle) * radius);
                }
            return points;
        }

        static Vector3 Mirror(Vector3 v) => new(-v.x, v.y, v.z);

        static readonly CapeShape[] Torso =
        {
            new() { Kind = CapeShapeKind.Capsule, A = new Vector3(0f, -0.35f, 0f), B = new Vector3(0f, 0.2f, 0f), Radius = 0.13f },
        };

        sealed class Rig
        {
            public readonly ClimberCapeCloth Cloth = new(Rest(), Chains, Stride);
            public Vector3 Chest, Elbow = RestElbow, Wrist = RestWrist;

            public void Step(float dt)
            {
                Vector3[] arms =
                {
                    Chest + Shoulder, Chest + Elbow, Chest + Wrist,
                    Chest + Mirror(Shoulder), Chest + Mirror(RestElbow), Chest + Mirror(RestWrist),
                };
                CapeShape torso = Torso[0];
                torso.A += Chest;
                torso.B += Chest;
                Cloth.Step(CapeClothSettings.Default, dt, Chest, Quaternion.identity, Vector3.zero, 0.35f, 0.3f, 0.12f,
                           arms, new[] { torso }, 1, 0.03f);
            }

            public Vector3 Point(int chain, int level) => Cloth.Shown[chain * Stride + level] - Chest;

            // Levanta el brazo izquierdo hasta ponerlo horizontal en `seconds`.
            public void RaiseArm(float seconds, float dt, Action afterStep = null)
            {
                int frames = Mathf.CeilToInt(seconds / dt);
                for (int f = 1; f <= frames; f++)
                {
                    float angle = Mathf.Lerp(-57f, 0f, f / (float)frames) * Mathf.Deg2Rad;
                    Vector3 along = new(-Mathf.Cos(angle), Mathf.Sin(angle), 0f);
                    Elbow = Shoulder + along * 0.2f;
                    Wrist = Elbow + along * 0.19f;
                    Step(dt);
                    afterStep?.Invoke();
                }
            }

            public void Run(float seconds, float dt)
            {
                for (float t = 0f; t < seconds; t += dt) Step(dt);
            }
        }

        // Metros de tela por encima de un punto: positivo = el punto queda debajo de ella.
        static float ClothAbove(Rig rig, Vector3 p)
        {
            float best = float.MaxValue, above = 0f;
            for (int k = 0; k < Chains; k++)
                for (int j = 0; j + 1 < Stride; j++)
                {
                    int n = (k + 1) % Chains;
                    Check(rig.Point(k, j), rig.Point(k, j + 1), rig.Point(n, j));
                    Check(rig.Point(n, j), rig.Point(k, j + 1), rig.Point(n, j + 1));
                }
            return above;

            void Check(Vector3 a, Vector3 b, Vector3 c)
            {
                Vector3 w = ClimberCapeMath.ClosestOnTriangle(p, a, b, c);
                Vector3 delta = a * w.x + b * w.y + c * w.z - p;
                if (delta.magnitude >= best) return;
                best = delta.magnitude;
                above = delta.y;
            }
        }

        [Test]
        public void Quieto_ConservaSuForma()
        {
            var rig = new Rig();
            rig.Run(2f, 1f / 60f);
            Vector3[] rest = Rest();
            for (int k = 0; k < Chains; k++)
                for (int j = 0; j < Stride; j++)
                    Assert.Less(Vector3.Distance(rest[k * Stride + j], rig.Point(k, j)), 0.06f, $"cadena {k}, punto {j}");
        }

        [Test]
        public void UnBrazoQueSube_QuedaTapado()
        {
            var rig = new Rig();
            rig.Step(1f / 60f);
            rig.RaiseArm(0.3f, 1f / 60f);
            rig.Run(0.3f, 1f / 60f);
            Assert.Greater(ClothAbove(rig, rig.Elbow), 0.02f, "codo");
            Assert.Greater(ClothAbove(rig, Vector3.Lerp(rig.Elbow, rig.Wrist, 0.5f)), 0.02f, "antebrazo");
        }

        [Test]
        public void UnBrazoQueSube_NoArrastraElPechoNiElOtroLado()
        {
            var rig = new Rig();
            rig.Step(1f / 60f);
            Vector3 front = rig.Point(0, 4), other = rig.Point(9, 4);
            rig.RaiseArm(0.3f, 1f / 60f);
            rig.Run(0.5f, 1f / 60f);
            Assert.Less(Vector3.Distance(front, rig.Point(0, 4)), 0.08f, "borde del pecho");
            Assert.Less(Vector3.Distance(other, rig.Point(9, 4)), 0.08f, "borde del otro lado");
        }

        [Test]
        public void LaTelaCuelgaDelBrazo_NoSeInflaASuAlrededor()
        {
            var rig = new Rig();
            rig.Step(1f / 60f);
            rig.RaiseArm(0.3f, 1f / 60f);
            rig.Run(0.5f, 1f / 60f);
            float arm = rig.Elbow.y;
            for (int j = 1; j < Stride; j++)
                Assert.Less(rig.Point(3, j).y - arm, 0.12f, $"encima del brazo, punto {j}");
            Assert.Less(rig.Point(2, 4).y, arm - 0.08f, "el borde de delante cuelga");
            Assert.Less(rig.Point(4, 4).y, arm - 0.08f, "el borde de detrás cuelga");
        }

        [Test]
        public void NoSeEstiraALoLargo()
        {
            var rig = new Rig();
            Vector3[] rest = Rest();
            rig.Step(1f / 60f);
            rig.RaiseArm(0.15f, 1f / 60f);
            rig.Run(0.3f, 1f / 60f);
            for (int k = 0; k < Chains; k++)
            {
                float length = 0f, modelled = 0f;
                for (int j = 0; j + 1 < Stride; j++)
                {
                    length += Vector3.Distance(rig.Point(k, j), rig.Point(k, j + 1));
                    modelled += Vector3.Distance(rest[k * Stride + j], rest[k * Stride + j + 1]);
                }
                Assert.Less(length, modelled * 1.25f, $"cadena {k}");
            }
        }

        [Test]
        public void UnBraceoRapido_NoDaLatigazos()
        {
            var rig = new Rig();
            rig.Step(1f / 60f);
            var before = new Vector3[Chains * Stride];
            Array.Copy(rig.Cloth.Shown, before, before.Length);
            rig.RaiseArm(0.12f, 1f / 60f, () =>
            {
                for (int i = 0; i < before.Length; i++)
                {
                    Assert.Less(Vector3.Distance(before[i], rig.Cloth.Shown[i]), 0.2f, $"punto {i}");
                    before[i] = rig.Cloth.Shown[i];
                }
            });
        }

        [Test]
        public void AlArrancar_SeQuedaAtras_YAlPararSeAsienta()
        {
            var rig = new Rig();
            rig.Run(0.5f, 1f / 60f);
            float still = rig.Point(6, 4).z, back = still;
            for (int f = 0; f < 60; f++)
            {
                rig.Chest += Vector3.forward * (5f / 60f);
                rig.Step(1f / 60f);
                back = Mathf.Min(back, rig.Point(6, 4).z);
            }
            Assert.Less(back, still - 0.02f, "la espalda se queda atrás");
            rig.Run(3f, 1f / 60f);
            Assert.AreEqual(still, rig.Point(6, 4).z, 0.01f, "y vuelve");
        }

        [Test]
        public void A30YA240Fps_QuedaIgual()
        {
            Vector3[] reference = Raised(1f / 60f);
            foreach (float dt in new[] { 1f / 30f, 1f / 144f, 1f / 240f })
            {
                Vector3[] other = Raised(dt);
                for (int i = 0; i < reference.Length; i++)
                    Assert.Less(Vector3.Distance(reference[i], other[i]), 0.05f, $"{1f / dt:0} fps, punto {i}");
            }

            static Vector3[] Raised(float dt)
            {
                var rig = new Rig();
                rig.Step(dt);
                rig.RaiseArm(0.3f, dt);
                rig.Run(1f, dt);
                return rig.Cloth.Shown;
            }
        }

        [Test]
        public void TrasReset_EmpiezaEnSuSitioSinVelocidad()
        {
            var rig = new Rig();
            rig.Run(0.3f, 1f / 60f);
            rig.Chest = new Vector3(40f, 12f, -7f);
            rig.Cloth.Reset();
            rig.Step(1f / 60f);
            Vector3[] rest = Rest();
            for (int i = 0; i < rest.Length; i++)
                Assert.Less(Vector3.Distance(rest[i], rig.Cloth.Shown[i] - rig.Chest), 0.06f, $"punto {i}");
        }

        [Test]
        public void UnTironBrusco_NoRompeLaTela()
        {
            var rig = new Rig();
            rig.Run(0.2f, 1f / 60f);
            rig.Chest += new Vector3(2f, 1f, 0f);
            rig.Step(1f / 60f);
            rig.Run(1.5f, 1f / 60f);
            Vector3[] rest = Rest();
            for (int i = 0; i < rest.Length; i++)
                Assert.Less(Vector3.Distance(rest[i], rig.Cloth.Shown[i] - rig.Chest), 0.08f, $"punto {i}");
        }
    }
}
