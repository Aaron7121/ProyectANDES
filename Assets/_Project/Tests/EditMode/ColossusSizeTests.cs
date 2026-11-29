using System;
using ANDES.Colossus;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>
    /// Tamaño del coloso (<see cref="ColossusTuning.size"/>; Joel pidió el 28 nov 2026 un coloso más grande). El prefab
    /// real escalado al inicializarse: huesos más lejos y cajas más grandes, los huesos sin escala (ADR-017) y la vuelta
    /// dentro de los mismos topes de velocidad (ADR-006).
    /// </summary>
    public class ColossusSizeTests
    {
        const float Big = 1.5f;

        [Test]
        public void Size_MovesTheBonesAndGrowsTheBoxesButBonesKeepNoScale()
        {
            Vector3 pelvis = default, chest = default;
            Vector3[] extents = null;
            float legs = 0f;
            ColossusWalkTests.WithColossus((body, cols) =>
            {
                pelvis = body.Bone(ColossusBone.Pelvis).localPosition;
                chest = body.Bone(ColossusBone.Chest).localPosition;
                legs = body.Levers.UpperLeg + body.Levers.LowerLeg;
                extents = new Vector3[cols.Length];
                for (int i = 0; i < cols.Length; i++) extents[i] = cols[i].bounds.size;
            });

            ColossusWalkTests.WithColossus((body, cols) =>
            {
                Assert.AreEqual(Big, body.Size, 1e-6f);
                AssertClose(pelvis * Big, body.Bone(ColossusBone.Pelvis).localPosition, "pelvis");
                AssertClose(chest * Big, body.Bone(ColossusBone.Chest).localPosition, "pecho");
                for (int b = 0; b < ColossusSkeleton.Count; b++)
                    AssertClose(Vector3.one, body.Bone((ColossusBone)b).lossyScale, ((ColossusBone)b).ToString());
                Assert.AreEqual(extents.Length, cols.Length);
                for (int i = 0; i < cols.Length; i++) AssertClose(extents[i] * Big, cols[i].bounds.size, cols[i].name);
                Assert.AreEqual(legs * Big, body.Levers.UpperLeg + body.Levers.LowerLeg, 1e-3f, "largo de las patas");
            }, Big);
        }

        [Test]
        public void Size_TheWholeLapStaysUnderTheSameCaps()
        {
            ColossusWalkTests.WithColossus((body, cols) =>
            {
                MotionLimits l = body.Tuning.Limits;
                double lap = ColossusWalk.LapSeconds(body.Walk, body.Circuit.Length);
                var state = new ColossusState { Phase = ColossusPhase.Walk, StartTime = 100.0 };
                const double dt = 0.1;
                var prev = new Vector3[cols.Length * 8];
                var prevRotation = new Quaternion[ColossusSkeleton.Count];
                float speed = 0f, turn = 0f;
                int steps = (int)Math.Ceiling(lap / dt);
                for (int step = 0; step <= steps; step++)
                {
                    body.ApplyPose(state, state.StartTime + step * dt);
                    for (int ci = 0; ci < cols.Length; ci++)
                    {
                        for (int k = 0; k < 8; k++)
                        {
                            Vector3 p = ColossusStatesTests.Corner(cols[ci], k);
                            if (step > 0) speed = Mathf.Max(speed, (p - prev[ci * 8 + k]).magnitude / (float)dt);
                            prev[ci * 8 + k] = p;
                        }
                    }
                    for (int b = 0; b < ColossusSkeleton.Count; b++)
                    {
                        Quaternion r = body.Bone((ColossusBone)b).rotation;
                        if (step > 0) turn = Mathf.Max(turn, Quaternion.Angle(prevRotation[b], r) / (float)dt);
                        prevRotation[b] = r;
                    }
                }
                Assert.LessOrEqual(speed, l.MaxLinearSpeed * 1.01f, $"velocidad {speed:F2} m/s");
                Assert.LessOrEqual(turn, l.MaxAngularSpeed * 1.01f, $"giro {turn:F2} °/s");
                Debug.Log($"[ColossusSizeTests] Tamaño {Big}: vuelta de {body.Circuit.Length:F0} m en {lap:F0} s, " +
                          $"peor punto {speed:F2} m/s, peor giro {turn:F2} °/s");
            }, Big);
        }

        static void AssertClose(Vector3 expected, Vector3 actual, string what) =>
            Assert.Less(Vector3.Distance(expected, actual), 1e-3f, $"{what}: {expected} frente a {actual}");
    }
}
