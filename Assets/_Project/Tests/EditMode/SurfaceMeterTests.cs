using System.Collections.Generic;
using System.Linq;
using ANDES.Bench;
using ANDES.Colossus;
using ANDES.Player;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace ANDES.Tests
{
    /// <summary>
    /// S3 · C1 (issue #64): la sonda del banco mide cualquier base móvil pieza por pieza (cada pared de la superficie del
    /// S2, cada hueso del coloso) y separa los saltos de la superficie y los de la hora del servidor.
    /// </summary>
    public class SurfaceMeterTests
    {
        const float Dt = 1f / 60f;
        const string PlatformPath = "Assets/_Project/Prefabs/Level/MovingPlatform.prefab";

        [Test]
        public void Desplazamiento_EsElDeLaEsquinaMasLejana()
        {
            var corners = new[] { Vector3.zero, new Vector3(2f, 0f, 0f) };
            Matrix4x4 after = Matrix4x4.TRS(new Vector3(0f, 0f, 1f), Quaternion.Euler(0f, 90f, 0f), Vector3.one);
            // El origen avanza 1 m; la esquina (2, 0, 0) gira hasta (0, 0, -2) y avanza hasta (0, 0, -1): √5.
            Assert.AreEqual(Mathf.Sqrt(5f), SurfaceMeter.MaxDisplacement(Matrix4x4.identity, after, corners), 1e-5f);
        }

        [Test]
        public void Salto_MasDelDobleDelTopeMasUnCentimetro()
        {
            float limit = 2f * 1.5f * Dt + 0.01f;
            Assert.AreEqual(limit, SurfaceMeter.JumpThreshold(1.5f, Dt), 1e-6f);
            Assert.IsFalse(SurfaceMeter.IsJump(limit - 1e-4f, 1.5f, Dt));
            Assert.IsTrue(SurfaceMeter.IsJump(limit + 1e-4f, 1.5f, Dt));
            Assert.IsFalse(SurfaceMeter.IsJump(1f, 1.5f, 0f), "sin tiempo no hay salto");
        }

        [Test]
        public void Hora_QueSeCorrigePocoAPoco_NoSalta()
        {
            Assert.IsFalse(SurfaceMeter.IsClockJump(Dt, Dt));
            Assert.IsFalse(SurfaceMeter.IsClockJump(Dt * 1.01, Dt), "ajuste del 1 % (clockAdjustmentRatio)");
            Assert.IsFalse(SurfaceMeter.IsClockJump(Dt * 0.99, Dt));
            Assert.IsFalse(SurfaceMeter.IsClockJump(0.505, 0.5f), "atasco de esta máquina: la hora avanza con él");
        }

        [Test]
        public void Hora_QueSeCorrigeDeGolpe_Salta()
        {
            // Los saltos de la corrida por Relay del 14 nov 2026 (issue #57): de 0,15 a 1,05 s, adelante y atrás.
            Assert.IsTrue(SurfaceMeter.IsClockJump(Dt + 0.15, Dt));
            Assert.IsTrue(SurfaceMeter.IsClockJump(Dt - 0.15, Dt));
            Assert.IsTrue(SurfaceMeter.IsClockJump(Dt - 1.05, Dt));
        }

        [Test]
        public void TopeDeUnPunto_SuperficieDelS2_SumaLosTresGiros()
        {
            var l = new MotionLimits { MaxLinearSpeed = 1.5f, MaxAngularSpeed = 15f };
            Assert.AreEqual(1.5f, BodyMotion.PointSpeedCap(l, 0f), 1e-6f);
            Assert.AreEqual(1.5f + 3f * 15f * Mathf.Deg2Rad * 4f, BodyMotion.PointSpeedCap(l, 4f), 1e-5f);
        }

        [Test]
        public void SuperficieDelS2_UnaPiezaPorParedYElTopeCreceConLaDistancia()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PlatformPath);
            Assert.IsNotNull(prefab, PlatformPath);
            Scene preview = EditorSceneManager.NewPreviewScene();
            try
            {
                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, preview);
                var body = go.GetComponent<MovingBody>();
                Assert.IsNotNull(body.Tuning, "el prefab trae su MotionTuning");
                var frames = new HashSet<Transform>(go.GetComponentsInChildren<IClimbSurface>(true).Select(s => s.Frame));

                List<SurfacePart> parts = SurfaceMeter.Discover(body);

                Assert.AreEqual(frames.Count, parts.Count);
                foreach (SurfacePart p in parts)
                {
                    Assert.IsTrue(frames.Contains(p.Frame), p.Name);
                    Assert.GreaterOrEqual(p.Corners.Length, 8, $"{p.Name}: sin cajas");
                    Assert.Greater(p.Cap, body.Tuning.maxLinearSpeed, $"{p.Name}: lejos del centro, los giros suman");
                }
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(preview);
            }
        }

        [Test]
        public void Coloso_UnaPiezaPorHuesoConElTopeDelColoso()
        {
            ColossusWalkTests.WithColossus((body, _) =>
            {
                List<SurfacePart> parts = SurfaceMeter.Discover(body);

                // El gólem incorpora los dos huesos centrales adicionales fuera del enum del greybox.
                var frames = body.GetComponentsInChildren<IClimbSurface>(true).Select(s => s.Frame).Distinct().ToList();
                CollectionAssert.AreEquivalent(frames, parts.Select(p => p.Frame));
                Assert.IsTrue(parts.All(p => p.Cap == body.Tuning.maxLinearSpeed && p.Corners.Length >= 8));
                for (int i = 0; i < ColossusSkeleton.Count; i++)
                {
                    Transform bone = body.Bone((ColossusBone)i);
                    SurfacePart part = parts.SingleOrDefault(p => p.Frame == bone);
                    Assert.IsNotNull(part, $"falta la pieza de {(ColossusBone)i}");
                    Assert.GreaterOrEqual(part.Corners.Length, 8, $"{part.Name}: sin cajas");
                    Assert.AreEqual(body.Tuning.maxLinearSpeed, part.Cap, 1e-6f, part.Name);
                }
            });
        }

        [Test]
        public void Coloso_UnaVueltaA60fps_SinSaltosYCadaHuesoDentroDeSuTope()
        {
            ColossusWalkTests.WithColossus((body, _) =>
            {
                List<SurfacePart> parts = SurfaceMeter.Discover(body);
                var state = new ColossusState { Phase = ColossusPhase.Walk, StartTime = 100.0 };
                double lap = ColossusWalk.LapSeconds(body.Walk, body.Circuit.Length);
                int frames = (int)System.Math.Ceiling(lap / Dt);
                var peak = new float[parts.Count];
                int jumps = 0;
                for (int f = 0; f <= frames; f++)
                {
                    body.ApplyPose(state, state.StartTime + f * (double)Dt);
                    for (int i = 0; i < parts.Count; i++)
                    {
                        if (!parts[i].Step(out float d)) continue;
                        if (SurfaceMeter.IsJump(d, parts[i].Cap, Dt)) jumps++;
                        peak[i] = Mathf.Max(peak[i], d / Dt);
                    }
                }

                int worst = System.Array.IndexOf(peak, peak.Max());
                Debug.Log($"[C1] Vuelta de {lap:F0} s a 60 fps: {jumps} saltos; pieza más rápida {parts[worst].Name} a " +
                          $"{peak[worst]:F2} m/s (tope {parts[worst].Cap:F2}).");
                Assert.AreEqual(0, jumps);
                for (int i = 0; i < parts.Count; i++)
                    Assert.LessOrEqual(peak[i], parts[i].Cap * 1.01f, parts[i].Name);
            });
        }

        [Test]
        public void Coloso_LaHoraSaltaAlCaminar_LaSondaVeElSalto()
        {
            ColossusWalkTests.WithColossus((body, _) =>
            {
                List<SurfacePart> parts = SurfaceMeter.Discover(body);
                ColossusWalkParams w = body.Walk;
                var state = new ColossusState { Phase = ColossusPhase.Walk };

                // Un momento de crucero, ya pasada la primera pausa y el arranque.
                double lap = ColossusWalk.LapSeconds(w, body.Circuit.Length);
                double t = ColossusWalk.PauseSeconds(w);
                while (t < lap && ColossusWalk.Sample(w, body.Circuit.Length, t).Speed < 0.99f * w.CruiseSpeed) t += 0.25;
                Assert.Less(t, lap, "la vuelta no llega a la velocidad de crucero");

                // Un frame normal, y luego el menor salto de la hora visto por Relay el 14 nov 2026: 0,15 s.
                Assert.AreEqual(0, JumpsBetween(body, parts, state, t, t + Dt), "un frame normal");
                Assert.Greater(JumpsBetween(body, parts, state, t, t + Dt + 0.15), 0, "la hora salta 0,15 s");
            });
        }

        static int JumpsBetween(ColossusBody body, List<SurfacePart> parts, ColossusState state, double from, double to)
        {
            body.ApplyPose(state, from);
            foreach (SurfacePart p in parts) p.Step(out _);
            body.ApplyPose(state, to);
            int jumps = 0;
            foreach (SurfacePart p in parts)
                if (p.Step(out float d) && SurfaceMeter.IsJump(d, p.Cap, Dt)) jumps++;
            return jumps;
        }
    }
}
