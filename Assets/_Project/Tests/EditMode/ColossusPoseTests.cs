using System;
using System.Collections.Generic;
using ANDES.Colossus;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>S3 · B1 (issue #67): esqueleto del coloso, pose determinista (ADR-002, ADR-017) y sus topes (ADR-006).</summary>
    public class ColossusPoseTests
    {
        const float Tolerance = 1e-3f;

        static ColossusPoseParams Sample() => new()
        {
            Moving = true, StepPeriod = 12f, HipSwing = 15f, KneeBend = 20f,
            NeckNod = 5f, NeckPeriod = 9f, HeadNod = 6f, HeadPeriod = 7f,
        };

        // Palancas del prefab greybox: pata de 8,5 m, pierna de 4,25 m, cuello y cabeza de unos 11 m y 5 m.
        static ColossusLevers Levers() => new() { Hip = 8.6f, Knee = 4.4f, Neck = 11.5f, Head = 5f };

        static MotionLimits Limits() => new()
        {
            MaxLinearSpeed = 1.5f, MaxLinearAcceleration = 1f,
            MaxAngularSpeed = 15f, MaxAngularAcceleration = 10f, MaxTilt = 90f,
        };

        static Quaternion[] Pose(in ColossusPoseParams p, double elapsed)
        {
            var offsets = new Quaternion[ColossusSkeleton.Count];
            ColossusPose.Evaluate(p, elapsed, offsets);
            return offsets;
        }

        // Ángulo entre dos giros en double: Quaternion.Angle usa acos en float y a pasos de ~0,2° pierde
        // precisión y sobreestima un ~0,9 %, justo lo que el tope del 0,1 % no tolera.
        static float Angle(Quaternion a, Quaternion b)
        {
            Quaternion q = b * Quaternion.Inverse(a);
            double w = Math.Abs(q.w), x = q.x, y = q.y, z = q.z;
            double s = Math.Sqrt(x * x + y * y + z * z);
            return (float)(2.0 * Math.Atan2(s, w) * (180.0 / Math.PI));
        }

        [Test]
        public void Esqueleto_IdsConsecutivosYPadresAntesQueHijos()
        {
            var values = (ColossusBone[])Enum.GetValues(typeof(ColossusBone));
            Assert.AreEqual(ColossusSkeleton.Count, values.Length);
            for (int i = 0; i < values.Length; i++)
            {
                Assert.AreEqual(i, (int)values[i], "ids consecutivos desde 0");
                Assert.Less(ColossusSkeleton.Parent(values[i]), i, $"el padre de {values[i]} va antes");
            }
        }

        [Test]
        public void Esqueleto_CadaPataEsMusloYPiernaColgandoDelTronco()
        {
            var seen = new HashSet<ColossusBone>();
            for (int leg = 0; leg < ColossusSkeleton.LegCount; leg++)
            {
                ColossusBone upper = ColossusSkeleton.Upper((ColossusLeg)leg);
                ColossusBone lower = ColossusSkeleton.Lower((ColossusLeg)leg);
                Assert.AreEqual((int)upper, ColossusSkeleton.Parent(lower), $"{lower} cuelga de {upper}");
                int trunk = ColossusSkeleton.Parent(upper);
                Assert.IsTrue(trunk == (int)ColossusBone.Chest || trunk == (int)ColossusBone.Pelvis);
                Assert.IsTrue(seen.Add(upper) && seen.Add(lower), "cada hueso pertenece a una sola pata");
            }
            Assert.AreEqual(ColossusBone.Chest, (ColossusBone)ColossusSkeleton.Parent(ColossusBone.FrontLeftUpper));
            Assert.AreEqual(ColossusBone.Pelvis, (ColossusBone)ColossusSkeleton.Parent(ColossusBone.HindRightUpper));
        }

        [Test]
        public void MismaHora_MismaPose()
        {
            Quaternion[] a = Pose(Sample(), 1234.567);
            Quaternion[] b = Pose(Sample(), 1234.567);
            for (int i = 0; i < a.Length; i++) Assert.AreEqual(a[i], b[i], $"hueso {(ColossusBone)i}");
        }

        [Test]
        public void Quieto_Reposo()
        {
            foreach (Quaternion q in Pose(default, 50.0)) Assert.AreEqual(Quaternion.identity, q);
        }

        [Test]
        public void HoraGrande_NoPierdePrecision()
        {
            // Tras horas de partida, un número entero de ciclos después la pata debe estar igual que al principio.
            ColossusPoseParams p = Sample();
            Quaternion early = Pose(p, 3.0)[(int)ColossusBone.FrontLeftUpper];
            Quaternion late = Pose(p, 3.0 + 12.0 * 10000)[(int)ColossusBone.FrontLeftUpper];
            Assert.Less(Quaternion.Angle(early, late), 0.01f);
        }

        [Test]
        public void PatasDesfasadas_UnCuartoDeCiclo()
        {
            // Paso lateral: nunca se mueven todas a la vez. A mitad de amplitud, cada pata está en un ángulo distinto.
            Quaternion[] pose = Pose(Sample(), 1.0);
            var angles = new HashSet<int>();
            for (int leg = 0; leg < ColossusSkeleton.LegCount; leg++)
            {
                Quaternion hip = pose[(int)ColossusSkeleton.Upper((ColossusLeg)leg)];
                hip.ToAngleAxis(out float degrees, out Vector3 axis);
                angles.Add(Mathf.RoundToInt(degrees * Mathf.Sign(axis.x) * 100f));
            }
            Assert.AreEqual(ColossusSkeleton.LegCount, angles.Count);
        }

        [Test]
        public void Limit_CadaGiroCumpleLosTopesEnSuPunta()
        {
            // Valores exagerados: el límite debe alargar los periodos hasta cumplir los topes del ADR-006.
            var wild = new ColossusPoseParams
            {
                Moving = true, StepPeriod = 2f, HipSwing = 30f, KneeBend = 60f,
                NeckNod = 20f, NeckPeriod = 2f, HeadNod = 20f, HeadPeriod = 2f,
            };
            ColossusLevers levers = Levers();
            MotionLimits l = Limits();
            ColossusPoseParams p = ColossusPose.Limit(wild, levers, l);

            var lever = new float[ColossusSkeleton.Count];
            for (int leg = 0; leg < ColossusSkeleton.LegCount; leg++)
            {
                lever[(int)ColossusSkeleton.Upper((ColossusLeg)leg)] = levers.Hip;
                lever[(int)ColossusSkeleton.Lower((ColossusLeg)leg)] = levers.Knee;
            }
            lever[(int)ColossusBone.Neck] = levers.Neck;
            lever[(int)ColossusBone.Head] = levers.Head;

            const double dt = 0.02;
            double window = Mathf.Max(p.StepPeriod, p.NeckPeriod, p.HeadPeriod) * 2.0;
            Quaternion[] previous = Pose(p, 0.0);
            float worstAngular = 0f, worstLinear = 0f;
            int worstAngularBone = -1, worstLinearBone = -1;
            for (double t = dt; t <= window; t += dt)
            {
                Quaternion[] current = Pose(p, t);
                for (int i = 0; i < ColossusSkeleton.Count; i++)
                {
                    float angular = Angle(previous[i], current[i]) / (float)dt;
                    if (angular > worstAngular) { worstAngular = angular; worstAngularBone = i; }
                    float linear = angular * Mathf.Deg2Rad * lever[i];
                    if (linear > worstLinear) { worstLinear = linear; worstLinearBone = i; }
                }
                previous = current;
            }
            Assert.LessOrEqual(worstAngular, l.MaxAngularSpeed * (1f + Tolerance),
                $"angular en {(ColossusBone)worstAngularBone}");
            Assert.LessOrEqual(worstLinear, l.MaxLinearSpeed * (1f + Tolerance),
                $"lineal en {(ColossusBone)worstLinearBone}");
        }

        [Test]
        public void Limit_ConValoresSuaves_NoCambiaLosPeriodos()
        {
            ColossusPoseParams gentle = Sample();
            gentle.StepPeriod = 60f;
            gentle.NeckPeriod = 60f;
            gentle.HeadPeriod = 60f;
            ColossusPoseParams p = ColossusPose.Limit(gentle, Levers(), Limits());
            Assert.AreEqual(60f, p.StepPeriod, Tolerance);
            Assert.AreEqual(60f, p.NeckPeriod, Tolerance);
            Assert.AreEqual(60f, p.HeadPeriod, Tolerance);
        }
    }
}
