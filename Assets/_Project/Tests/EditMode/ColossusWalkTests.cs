using System;
using ANDES.Colossus;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace ANDES.Tests
{
    /// <summary>
    /// S3 · B2 (issue #68): caminata del coloso en circuito con pausas (ADR-017). La vuelta entera se comprueba con el
    /// prefab real y los valores por defecto de <see cref="ColossusTuning"/> (no con los del asset, que se tocan al
    /// probar), con los topes del ADR-006.
    /// </summary>
    public class ColossusWalkTests
    {
        const string PrefabPath = "Assets/_Project/Prefabs/Colossus/Colossus.prefab";

        static ColossusCircuitParams Stadium() => new()
        {
            StraightLength = 8f, TurnRadius = 12f, TransitionLength = 6f, TurnRight = true,
        };

        static ColossusWalkParams Walk(float speed) => new()
        {
            Circuit = Stadium(), CruiseSpeed = speed, RampSeconds = 6f, PausesPerLap = 2, HoldSeconds = 15f,
            SettleSeconds = 10f, HipSwing = 12f, KneeBend = 20f, StrideLength = 11f, NeckLower = 80f, HeadLower = -20f,
            NeckNod = 1f, NeckPeriod = 8f, HeadNod = 2f, HeadPeriod = 6f,
        };

        static double YawGap(float a, float b) => Math.Abs(Mathf.DeltaAngle(a, b));

        // ---- Circuito ----

        [Test]
        public void Circuito_ArrancaEnElOrigenMirandoAZ()
        {
            var c = new ColossusCircuit(Stadium());
            c.Sample(0.0, out Vector3 p0, out float yaw0);
            c.Sample(1.0, out Vector3 p1, out _);
            Assert.Less(p0.magnitude, 1e-5f);
            Assert.Less(YawGap(yaw0, 0f), 1e-4);
            Assert.Less(Vector3.Distance(p1, new Vector3(0f, 0f, 1f)), 1e-4f, "el primer metro es recto hacia +Z");
        }

        [Test]
        public void Circuito_CierraTrasUnaVuelta()
        {
            foreach (bool right in new[] { true, false })
            {
                ColossusCircuitParams p = Stadium();
                p.TurnRight = right;
                var c = new ColossusCircuit(p);
                c.Sample(0.0, out Vector3 start, out float yawStart);
                c.Sample(c.Length - 1e-6, out Vector3 end, out float yawEnd);
                Assert.Less(Vector3.Distance(start, end), 1e-3f, right ? "a la derecha" : "a la izquierda");
                Assert.Less(YawGap(yawStart, yawEnd), 1e-3);
            }
        }

        [Test]
        public void Circuito_SinSaltos_PasosIgualesYGiroDentroDeLaCurvatura()
        {
            var c = new ColossusCircuit(Stadium());
            const double ds = 0.05;
            c.Sample(0.0, out Vector3 prev, out float prevYaw);
            for (double s = ds; s <= c.Length; s += ds)
            {
                c.Sample(s, out Vector3 p, out float yaw);
                Assert.AreEqual(ds, Vector3.Distance(prev, p), 1e-3, $"paso en s = {s:F2}");
                Assert.LessOrEqual(YawGap(prevYaw, yaw),
                    c.MaxCurvature * ds * Mathf.Rad2Deg * 1.01 + 1e-3, $"giro en s = {s:F2}");
                prev = p;
                prevYaw = yaw;
            }
        }

        [Test]
        public void DosCircuitosConLosMismosAjustes_MismoRecorrido()
        {
            var a = new ColossusCircuit(Stadium());
            var b = new ColossusCircuit(Stadium());
            Assert.AreEqual(a.Length, b.Length);
            for (double s = 0.0; s < a.Length * 3.0; s += 0.73)
            {
                a.Sample(s, out Vector3 pa, out float ya);
                b.Sample(s, out Vector3 pb, out float yb);
                Assert.AreEqual(pa, pb, $"s = {s:F2}");
                Assert.AreEqual(ya, yb, $"s = {s:F2}");
            }
        }

        // ---- Caminata ----

        [Test]
        public void Caminata_MismaHora_MismaPose()
        {
            ColossusWalkParams p = Walk(0.5f);
            var c = new ColossusCircuit(p.Circuit);
            var a = new Quaternion[ColossusSkeleton.Count];
            var b = new Quaternion[ColossusSkeleton.Count];
            foreach (double t in new[] { 0.0, 12.3, 77.7, 401.9, 3600.25 })
            {
                ColossusPose.EvaluateWalk(p, c, t, a, out Vector3 pa, out float ya);
                ColossusPose.EvaluateWalk(p, c, t, b, out Vector3 pb, out float yb);
                Assert.AreEqual(pa, pb);
                Assert.AreEqual(ya, yb);
                for (int i = 0; i < a.Length; i++) Assert.AreEqual(a[i], b[i], $"t = {t}, {(ColossusBone)i}");
            }
        }

        [Test]
        public void Caminata_EmpiezaConPausa_PatasApoyadasYCabezaBaja()
        {
            ColossusWalkParams p = Walk(0.5f);
            p.NeckNod = p.HeadNod = 0f; // sin respiración, para comparar la cabeza exacta
            var c = new ColossusCircuit(p.Circuit);
            var offsets = new Quaternion[ColossusSkeleton.Count];
            double hold = p.SettleSeconds + p.HoldSeconds * 0.5;
            ColossusWalkSample w = ColossusPose.EvaluateWalk(p, c, hold, offsets, out Vector3 position, out _);

            Assert.AreEqual(0f, w.Speed);
            Assert.AreEqual(1f, w.Rest);
            Assert.Less(position.magnitude, 1e-5f, "la primera pausa es donde se colocó");
            for (int leg = 0; leg < ColossusSkeleton.LegCount; leg++)
            {
                Assert.Less(Quaternion.Angle(Quaternion.identity, offsets[(int)ColossusSkeleton.Upper((ColossusLeg)leg)]),
                    1e-3f, "muslo en reposo");
                Assert.Less(Quaternion.Angle(Quaternion.identity, offsets[(int)ColossusSkeleton.Lower((ColossusLeg)leg)]),
                    1e-3f, "pierna en reposo");
            }
            Assert.AreEqual(p.NeckLower, Quaternion.Angle(Quaternion.identity, offsets[(int)ColossusBone.Neck]), 1e-2f);
            Assert.AreEqual(Mathf.Abs(p.HeadLower),
                Quaternion.Angle(Quaternion.identity, offsets[(int)ColossusBone.Head]), 1e-2f);
        }

        [Test]
        public void Caminata_CadaTramoAcabaQuietoEnLaSiguientePausa()
        {
            ColossusWalkParams p = Walk(0.5f);
            var c = new ColossusCircuit(p.Circuit);
            double lap = ColossusWalk.LapSeconds(p, c.Length);
            double segment = lap / p.PausesPerLap;
            for (int k = 1; k <= p.PausesPerLap * 2; k++)
            {
                // Mitad de la pausa k: quieto, justo a k tramos del inicio.
                ColossusWalkSample w = ColossusWalk.Sample(p, c.Length, k * segment + p.SettleSeconds);
                Assert.AreEqual(0f, w.Speed, 1e-5f);
                Assert.AreEqual(k * c.Length / p.PausesPerLap, w.Distance, 1e-6);
            }
        }

        [Test]
        public void Caminata_CicloDePasoLigadoALaDistancia()
        {
            // A la mitad de velocidad, la misma pata llega a la misma pose en el mismo punto del circuito, no a la misma
            // hora.
            ColossusWalkParams fast = Walk(0.6f), slow = Walk(0.3f);
            var c = new ColossusCircuit(fast.Circuit);
            const double distance = 20.0;
            double tFast = TimeAtDistance(fast, c, distance), tSlow = TimeAtDistance(slow, c, distance);
            Assert.Greater(tSlow, tFast + 1.0);

            var a = new Quaternion[ColossusSkeleton.Count];
            var b = new Quaternion[ColossusSkeleton.Count];
            ColossusPose.EvaluateWalk(fast, c, tFast, a, out _, out _);
            ColossusPose.EvaluateWalk(slow, c, tSlow, b, out _, out _);
            for (int leg = 0; leg < ColossusSkeleton.LegCount; leg++)
            {
                int upper = (int)ColossusSkeleton.Upper((ColossusLeg)leg);
                Assert.Less(Quaternion.Angle(a[upper], b[upper]), 0.01f, $"{(ColossusBone)upper}");
            }
        }

        [Test]
        public void Caminata_HorasDespues_MismaPausaMismaPose()
        {
            ColossusWalkParams p = Walk(0.5f);
            p.NeckNod = p.HeadNod = 0f; // la respiración va con la hora, no con la vuelta
            var c = new ColossusCircuit(p.Circuit);
            double lap = ColossusWalk.LapSeconds(p, c.Length);
            double t = p.SettleSeconds + 1.0;
            var a = new Quaternion[ColossusSkeleton.Count];
            var b = new Quaternion[ColossusSkeleton.Count];
            ColossusPose.EvaluateWalk(p, c, t, a, out Vector3 pa, out float ya);
            ColossusPose.EvaluateWalk(p, c, t + lap * 30.0, b, out Vector3 pb, out float yb);
            Assert.Less(Vector3.Distance(pa, pb), 1e-3f);
            Assert.Less(YawGap(ya, yb), 1e-3);
            // En la pausa las patas están en reposo, así que coinciden aunque el ciclo de paso vaya por otro sitio.
            for (int i = 0; i < a.Length; i++)
                Assert.Less(Quaternion.Angle(a[i], b[i]), 0.05f, $"{(ColossusBone)i}");
        }

        [Test]
        public void Limit_UnCircuitoMasCerradoBajaLaVelocidad()
        {
            var levers = new ColossusLevers
            {
                Hip = 8.6f, Knee = 4.5f, Neck = 12.7f, Head = 4.9f, TrunkReach = 11f, LegReach = 9f, HeadReach = 21f,
            };
            MotionLimits l = DefaultLimits();
            ColossusWalkParams p = Walk(5f);
            ColossusWalkParams wide = ColossusWalk.Limit(p, levers, 1f / 30f, 0f, l);
            ColossusWalkParams tight = ColossusWalk.Limit(p, levers, 1f / 8f, 0f, l);
            Assert.Less(wide.CruiseSpeed, 5f, "la velocidad pedida no cabe en los topes");
            Assert.Less(tight.CruiseSpeed, wide.CruiseSpeed);

            ColossusWalkParams gentle = ColossusWalk.Limit(Walk(0.05f), levers, 1f / 30f, 0f, l);
            Assert.AreEqual(0.05f, gentle.CruiseSpeed, 1e-6f, "si cabe, no la toca");
        }

        // ---- Vuelta entera con el prefab ----

        [Test]
        public void Vuelta_NingunPuntoPasaDeLosTopes()
        {
            WithColossus((body, cols) =>
            {
                MotionLimits l = body.Tuning.Limits;
                ColossusWalkParams w = body.Walk;
                double lap = ColossusWalk.LapSeconds(w, body.Circuit.Length);
                var state = new ColossusState { Phase = ColossusPhase.Walk, StartTime = 100.0 };

                // Velocidad y aceleración lineales de las esquinas de cada caja, y velocidad angular de cada hueso.
                const double dt = 0.1;
                int points = cols.Length * 8;
                var prev = new Vector3[points];
                var prevVelocity = new Vector3[points];
                var prevRotation = new Quaternion[ColossusSkeleton.Count];
                float speed = 0f, accel = 0f, turn = 0f;
                int steps = (int)Math.Ceiling(lap / dt);
                for (int step = 0; step <= steps; step++)
                {
                    body.ApplyPose(state, state.StartTime + step * dt);
                    for (int ci = 0; ci < cols.Length; ci++)
                    {
                        for (int k = 0; k < 8; k++)
                        {
                            int i = ci * 8 + k;
                            Vector3 p = Corner(cols[ci], k);
                            if (step > 0)
                            {
                                Vector3 v = (p - prev[i]) / (float)dt;
                                speed = Mathf.Max(speed, v.magnitude);
                                if (step > 1) accel = Mathf.Max(accel, ((v - prevVelocity[i]) / (float)dt).magnitude);
                                prevVelocity[i] = v;
                            }
                            prev[i] = p;
                        }
                    }
                    for (int b = 0; b < ColossusSkeleton.Count; b++)
                    {
                        Quaternion r = body.Bone((ColossusBone)b).rotation;
                        if (step > 0) turn = Mathf.Max(turn, Quaternion.Angle(prevRotation[b], r) / (float)dt);
                        prevRotation[b] = r;
                    }
                }

                // Lo que pide el issue: entre dos muestras nada pasa del doble del tope (el criterio de salto del S2).
                Assert.LessOrEqual(speed, 2f * l.MaxLinearSpeed, "doble del tope de velocidad");
                Assert.LessOrEqual(turn, 2f * l.MaxAngularSpeed, "doble del tope de giro");
                // Lo que garantiza el límite: dentro de los topes.
                Assert.LessOrEqual(speed, l.MaxLinearSpeed * 1.01f, $"velocidad {speed:F2} m/s");
                Assert.LessOrEqual(accel, l.MaxLinearAcceleration * 1.01f, $"aceleración {accel:F2} m/s²");
                Assert.LessOrEqual(turn, l.MaxAngularSpeed * 1.01f, $"giro {turn:F2} °/s");
                Debug.Log($"[ColossusWalkTests] Vuelta de {body.Circuit.Length:F0} m en {lap:F0} s a " +
                          $"{w.CruiseSpeed:F2} m/s: peor punto {speed:F2} m/s y {accel:F2} m/s², peor giro {turn:F2} °/s");
            });
        }

        [Test]
        public void Vuelta_AceleracionAngularDentroDelTope()
        {
            // Con pasos de 0,5 s: en float, un giro de menos de unos 0,04° no se distingue, y con pasos cortos ese ruido
            // pesa más que la aceleración real.
            WithColossus((body, _) =>
            {
                MotionLimits l = body.Tuning.Limits;
                double lap = ColossusWalk.LapSeconds(body.Walk, body.Circuit.Length);
                var state = new ColossusState { Phase = ColossusPhase.Walk };
                const double dt = 0.5;
                var prevRotation = new Quaternion[ColossusSkeleton.Count];
                var prevSpin = new Vector3[ColossusSkeleton.Count];
                float worst = 0f;
                int steps = (int)Math.Ceiling(lap / dt);
                for (int step = 0; step <= steps; step++)
                {
                    body.ApplyPose(state, step * dt);
                    for (int b = 0; b < ColossusSkeleton.Count; b++)
                    {
                        Quaternion r = body.Bone((ColossusBone)b).rotation;
                        if (step > 0)
                        {
                            (r * Quaternion.Inverse(prevRotation[b])).ToAngleAxis(out float angle, out Vector3 axis);
                            if (angle > 180f) angle -= 360f;
                            Vector3 spin = angle == 0f || float.IsNaN(axis.x) ? Vector3.zero : axis * (angle / (float)dt);
                            if (step > 1) worst = Mathf.Max(worst, (spin - prevSpin[b]).magnitude / (float)dt);
                            prevSpin[b] = spin;
                        }
                        prevRotation[b] = r;
                    }
                }
                Assert.LessOrEqual(worst, l.MaxAngularAcceleration, $"aceleración angular {worst:F2} °/s²");
            });
        }

        [Test]
        public void Vuelta_LaPelvisVuelveAlPuntoDeSalida()
        {
            WithColossus((body, _) =>
            {
                var state = new ColossusState { Phase = ColossusPhase.Walk };
                double lap = ColossusWalk.LapSeconds(body.Walk, body.Circuit.Length);
                Transform pelvis = body.Bone(ColossusBone.Pelvis);
                body.ApplyPose(state, 0.0);
                Vector3 start = pelvis.position;
                Quaternion startRotation = pelvis.rotation;
                body.ApplyPose(state, lap * 0.5 + 3.0);
                Assert.Greater(Vector3.Distance(start, pelvis.position), 5f, "a media vuelta está lejos");
                body.ApplyPose(state, lap);
                Assert.Less(Vector3.Distance(start, pelvis.position), 1e-3f);
                Assert.Less(Quaternion.Angle(startRotation, pelvis.rotation), 0.01f);
            });
        }

        // ---- Utilidades ----

        static MotionLimits DefaultLimits() => new()
        {
            MaxLinearSpeed = 1.5f, MaxLinearAcceleration = 1f, MaxAngularSpeed = 15f, MaxAngularAcceleration = 10f,
            MaxTilt = 90f,
        };

        // Hora del primer tramo en que la caminata lleva `distance` metros (la distancia solo crece).
        static double TimeAtDistance(in ColossusWalkParams p, ColossusCircuit c, double distance)
        {
            double lo = 0.0, hi = ColossusWalk.LapSeconds(p, c.Length) / p.PausesPerLap;
            for (int i = 0; i < 80; i++)
            {
                double mid = 0.5 * (lo + hi);
                if (ColossusWalk.Sample(p, c.Length, mid).Distance < distance) lo = mid;
                else hi = mid;
            }
            return 0.5 * (lo + hi);
        }

        static Vector3 Corner(BoxCollider box, int k)
        {
            Vector3 h = box.size * 0.5f;
            var local = new Vector3((k & 1) == 0 ? -h.x : h.x, (k & 2) == 0 ? -h.y : h.y, (k & 4) == 0 ? -h.z : h.z);
            return box.transform.TransformPoint(box.center + local);
        }

        // Instancia el prefab en una escena de vista previa (no toca la escena abierta), con un ColossusTuning nuevo. Lo
        // usan también las pruebas de la sonda (SurfaceMeterTests).
        internal static void WithColossus(Action<ColossusBody, BoxCollider[]> test, float size = 1f)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.IsNotNull(prefab, PrefabPath);
            Scene preview = EditorSceneManager.NewPreviewScene();
            var tuning = ScriptableObject.CreateInstance<ColossusTuning>();
            tuning.size = size;
            try
            {
                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, preview);
                var body = go.GetComponent<ColossusBody>();
                var so = new SerializedObject(body);
                so.FindProperty("tuning").objectReferenceValue = tuning;
                so.ApplyModifiedPropertiesWithoutUndo();
                body.EnsureInitialized();
                test(body, go.GetComponentsInChildren<BoxCollider>(true));
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(preview);
                Object.DestroyImmediate(tuning);
            }
        }
    }
}
