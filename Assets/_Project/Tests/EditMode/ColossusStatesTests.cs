using System;
using System.Collections.Generic;
using System.Linq;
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
    /// S3 · B3 (issue #69): máquina de estados del coloso (Calma, Despertar, Caos y Resolución; ADR-017). Las reglas y la
    /// pose se prueban con parámetros fijos; la secuencia entera, con el prefab real y los valores por defecto de
    /// <see cref="ColossusTuning"/> (no con los del asset), con los topes del ADR-006 fuera de las Sacudidas y con los
    /// suyos dentro (B4, ADR-020). Las utilidades son internas porque las usa también <see cref="ColossusShakeTests"/>.
    /// </summary>
    public class ColossusStatesTests
    {
        // float, como SwitchLeadSeconds en el código: 0.3f no es 0.3 exacto y las comparaciones a 1e-9 fallarían.
        const float Lead = 0.3f;

        internal static ColossusWalkParams Walk() => new()
        {
            Circuit = new ColossusCircuitParams
            {
                StraightLength = 8f, TurnRadius = 12f, TransitionLength = 6f, TurnRight = true,
            },
            CruiseSpeed = 0.5f, RampSeconds = 6f, PausesPerLap = 2, HoldSeconds = 15f, SettleSeconds = 10f,
            HipSwing = 12f, KneeBend = 20f, StrideLength = 11f, NeckLower = 80f, HeadLower = -20f,
            NeckNod = 1f, NeckPeriod = 8f, HeadNod = 2f, HeadPeriod = 6f,
        };

        internal static ColossusLieParams Lie(float upper = 4.25f, float lower = 4.25f, float hipHeight = 2.5f) =>
            ColossusStates.Limit(new ColossusLieParams
            {
                HipHeight = hipHeight, NeckLie = 55f, HeadLie = -50f, AlertLift = 20f, TelegraphSeconds = 6f,
                RiseSeconds = 15f, LieSeconds = 12f, SwitchLeadSeconds = (float)Lead,
            }, new ColossusLevers { UpperLeg = upper, LowerLeg = lower });

        static ColossusStates States()
        {
            ColossusWalkParams w = Walk();
            return new ColossusStates(w, new ColossusCircuit(w.Circuit), Lie());
        }

        internal static ColossusState Calm(double start = 0.0) => new()
        {
            Phase = ColossusPhase.Calm, StartTime = start, Seed = 42, FromPhase = ColossusPhase.Calm,
            FromStartTime = start,
        };

        internal static ColossusState Awakened(ColossusStates st, double calmStart, double at)
        {
            Assert.IsTrue(st.TryAwaken(Calm(calmStart), at, out ColossusState s));
            return s;
        }

        internal static ColossusState Chaos(ColossusStates st, double awakenAt)
        {
            ColossusState a = Awakened(st, 0.0, awakenAt);
            Assert.IsTrue(st.TryAdvance(a, a.StartTime + st.AwakenSeconds, out ColossusState c));
            return c;
        }

        internal static float MaxAngle(Quaternion[] a, Quaternion[] b)
        {
            float worst = 0f;
            for (int i = 0; i < a.Length; i++) worst = Mathf.Max(worst, Angle(a[i], b[i]));
            return worst;
        }

        // Giro de `from` a `to` como vector (eje por grados), calculado en double. Quaternion.Angle devuelve 0 por debajo
        // de unos 0,16°, así que no sirve para comparar poses casi iguales ni para diferencias finitas.
        internal static Vector3 Spin(Quaternion from, Quaternion to)
        {
            Quaternion q = to * Quaternion.Inverse(from);
            double w = q.w, x = q.x, y = q.y, z = q.z;
            if (w < 0.0)
            {
                w = -w;
                x = -x;
                y = -y;
                z = -z;
            }
            double s = Math.Sqrt(x * x + y * y + z * z);
            if (s < 1e-12) return Vector3.zero;
            double k = 2.0 * Math.Atan2(s, w) * (180.0 / Math.PI) / s;
            return new Vector3((float)(x * k), (float)(y * k), (float)(z * k));
        }

        internal static float Angle(Quaternion a, Quaternion b) => Spin(a, b).magnitude;

        internal static void Pose(ColossusStates st, in ColossusState s, double t, out Quaternion[] offsets,
            out Vector3 position, out float yaw)
        {
            offsets = new Quaternion[ColossusSkeleton.Count];
            st.Evaluate(s, t, offsets, out position, out yaw, out _);
        }

        // ---- Patas dobladas ----

        [Test]
        public void Fold_LaPezunaSeQuedaBajoLaCaderaYEnElSuelo()
        {
            foreach ((float upper, float lower) in new[] { (4.25f, 4.25f), (4f, 5f), (5f, 4f) })
            {
                ColossusLieParams p = Lie(upper, lower);
                for (float u = 0f; u <= 1.0001f; u += 0.05f)
                {
                    ColossusStates.Fold(p, u, out float hip, out float knee, out float drop);
                    Vector3 kneeAt = Quaternion.Euler(hip, 0f, 0f) * Vector3.down * upper;
                    Vector3 foot = kneeAt + Quaternion.Euler(hip, 0f, 0f) * Quaternion.Euler(knee, 0f, 0f) *
                        Vector3.down * lower;
                    // Respecto de la cadera, que bajó `drop`: la pezuña sigue en el suelo y justo debajo.
                    Assert.Less(Vector3.Distance(foot, new Vector3(0f, -(upper + lower - drop), 0f)), 1e-3f,
                        $"muslo {upper}, pierna {lower}, u = {u:F2}");
                    Assert.LessOrEqual(hip, 0f, "la rodilla va hacia delante");
                    Assert.GreaterOrEqual(knee, 0f);
                }
                ColossusStates.Fold(p, 1f, out _, out _, out float full);
                Assert.AreEqual(p.HipHeight, upper + lower - full, 1e-3f, $"muslo {upper}, pierna {lower}: tumbado");
            }
        }

        [Test]
        public void Limit_LaAlturaTumbadoQuedaEntreLoQuePermitenLasPatasYDePie()
        {
            Assert.AreEqual(2.5f, Lie().HipHeight, 1e-4f, "cabe: no la toca");
            Assert.Greater(Lie().FoldAngle, 60f);

            ColossusLieParams high = Lie(hipHeight: 20f);
            Assert.AreEqual(8.5f, high.HipHeight, 1e-4f, "más alta que de pie: de pie");
            Assert.AreEqual(0f, high.FoldAngle, 0.01f);

            // Con el muslo más largo, la pezuña deja de llegar bajo la cadera a 53° (sen = 4/5): de ahí no baja.
            ColossusLieParams longThigh = Lie(5f, 4f, 0.5f);
            Assert.AreEqual(3f, longThigh.HipHeight, 1e-3f);
        }

        // ---- Pose de cada estado ----

        [Test]
        public void Calma_TumbadoEnElOrigenYRespirando()
        {
            ColossusStates st = States();
            ColossusStates.Fold(st.Lie, 1f, out float hip, out _, out float drop);
            var necks = new List<float>();
            st.Circuit.Sample(0.0, out Vector3 start, out float startYaw);
            foreach (double t in new[] { 0.0, 1.7, 2.5, 4.1, 7.0, 3600.3 })
            {
                Pose(st, Calm(), t, out Quaternion[] o, out Vector3 position, out float yaw);
                Assert.Less(Vector3.Distance(position, start + new Vector3(0f, -drop, 0f)), 1e-4f, $"t = {t}");
                Assert.AreEqual(startYaw, yaw, 1e-4f, "en el inicio del circuito");
                Assert.Less(Angle(o[(int)ColossusBone.HindLeftUpper], Quaternion.Euler(hip, 0f, 0f)), 1e-3f);
                float neck = Quaternion.Angle(Quaternion.identity, o[(int)ColossusBone.Neck]);
                Assert.AreEqual(st.Lie.NeckLie, neck, st.Walk.NeckNod + 1e-3f, "respira alrededor del cuello tumbado");
                necks.Add(neck);
            }
            Assert.Greater(necks.Max() - necks.Min(), 0.5f, "la respiración se ve");
        }

        [Test]
        public void Despertar_ElAvisoSoloMueveCuelloYCabeza()
        {
            ColossusStates st = States();
            var tuning = ScriptableObject.CreateInstance<ColossusTuning>();
            try
            {
                Assert.GreaterOrEqual(tuning.awakenTelegraphSeconds, 1.5f,
                    "GDD 5.1: toda amenaza se avisa al menos 1,5 s antes");
            }
            finally
            {
                Object.DestroyImmediate(tuning);
            }
            ColossusState a = Awakened(st, 0.0, 20.0);
            double t0 = a.StartTime, telegraph = st.Lie.TelegraphSeconds;
            Pose(st, Calm(), t0, out Quaternion[] calm, out Vector3 calmPosition, out _);
            for (double t = t0; t < t0 + telegraph; t += 0.25)
            {
                Pose(st, a, t, out Quaternion[] o, out Vector3 position, out _);
                Assert.Less(Vector3.Distance(position, calmPosition), 1e-5f, $"el cuerpo no se mueve (t = {t - t0:F2})");
                for (int i = 0; i < o.Length; i++)
                {
                    if (i == (int)ColossusBone.Neck || i == (int)ColossusBone.Head) continue;
                    Assert.Less(Angle(o[i], calm[i]), 1e-3f, $"{(ColossusBone)i} quieto (t = {t - t0:F2})");
                }
            }
            Pose(st, a, t0 + telegraph, out Quaternion[] end, out _, out _);
            Assert.AreEqual(st.Lie.NeckLie - st.Lie.AlertLift,
                Quaternion.Angle(Quaternion.identity, end[(int)ColossusBone.Neck]), 1e-2f, "cuello alzado y sin respirar");
        }

        [Test]
        public void Despertar_AcabaEnLaEsperaDeLaPrimeraPausaYSigueCaminando()
        {
            ColossusStates st = States();
            ColossusState a = Awakened(st, 0.0, 20.0);
            double end = a.StartTime + st.AwakenSeconds;
            Assert.IsTrue(st.TryAdvance(a, end + 0.37, out ColossusState chaos));

            // Al acabar, la pose es la de la caminata del B2 al empezar la espera de la primera pausa.
            ColossusWalkSample w = ColossusWalk.Sample(st.Walk, st.Circuit.Length, st.ChaosWalkOffset);
            Assert.AreEqual(1f, w.Rest, 1e-6f);
            Assert.AreEqual(0f, w.Speed, 1e-6f);
            Pose(st, a, end, out Quaternion[] awake, out Vector3 pa, out _);
            var walk = new Quaternion[ColossusSkeleton.Count];
            ColossusPose.EvaluateWalk(st.Walk, st.Circuit, st.ChaosWalkOffset, walk, out Vector3 pw, out _);
            Assert.Less(MaxAngle(awake, walk), 1e-3f);
            Assert.Less(Vector3.Distance(pa, pw), 1e-4f);

            // Despertar y Caos dan la misma pose a cualquier hora: no importa cuándo llegue el cambio.
            foreach (double dt in new[] { -1.0, -0.01, 0.0, 0.5, 20.0, 90.0 })
            {
                Pose(st, a, end + dt, out Quaternion[] x, out Vector3 px, out float yx);
                Pose(st, chaos, end + dt, out Quaternion[] y, out Vector3 py, out float yy);
                Assert.Less(MaxAngle(x, y), 1e-3f, $"{dt} s del final");
                Assert.Less(Vector3.Distance(px, py), 1e-4f, $"{dt} s del final");
                Assert.AreEqual(yx, yy, 1e-3f);
            }
        }

        [Test]
        public void Resolucion_FrenaApoyaYSeTumbaDondeEsta()
        {
            ColossusStates st = States();
            ColossusWalkParams w = st.Walk;
            ColossusState chaos = Chaos(st, 20.0);
            double origin = chaos.StartTime - st.ChaosWalkOffset;
            double cruise = origin + ColossusWalk.PauseSeconds(w) + w.RampSeconds + 5.0;
            Assert.IsTrue(st.TryResolve(chaos, cruise, out ColossusState r));
            Assert.AreEqual(cruise + Lead, r.StartTime, 1e-6, "en crucero no espera");

            ColossusWalkSample from = ColossusWalk.Sample(w, st.Circuit.Length, r.StartTime - origin);
            Assert.Greater(from.Speed, 0f);
            double lying = r.StartTime + w.RampSeconds + w.SettleSeconds + st.Lie.LieSeconds;
            st.Circuit.Sample(from.Distance + from.Speed * w.RampSeconds * 0.5, out Vector3 stop, out float stopYaw);
            ColossusStates.Fold(st.Lie, 1f, out _, out _, out float drop);

            Pose(st, r, lying, out Quaternion[] a, out Vector3 pa, out float ya);
            Assert.Less(Vector3.Distance(pa, stop + new Vector3(0f, -drop, 0f)), 1e-3f, "tumbado donde frenó");
            Assert.AreEqual(stopYaw, ya, 1e-3f);
            foreach (double later in new[] { 10.0, 1000.0 })
            {
                Pose(st, r, lying + later, out Quaternion[] b, out Vector3 pb, out _);
                Assert.Less(MaxAngle(a, b), 1e-4f, "se queda quieto, sin respirar");
                Assert.Less(Vector3.Distance(pa, pb), 1e-5f);
            }
        }

        [Test]
        public void AntesDeEmpezar_SeVeLaFaseAnterior()
        {
            ColossusStates st = States();
            ColossusState a = Awakened(st, 3.0, 20.0);
            Assert.AreEqual(ColossusPhase.Calm, ColossusStates.PhaseAt(a, 20.1));
            Assert.AreEqual(ColossusPhase.Awaken, ColossusStates.PhaseAt(a, 20.0 + Lead));
            Pose(st, a, 20.1, out Quaternion[] x, out Vector3 px, out _);
            Pose(st, Calm(3.0), 20.1, out Quaternion[] y, out Vector3 py, out _);
            Assert.Less(MaxAngle(x, y), 1e-4f);
            Assert.Less(Vector3.Distance(px, py), 1e-5f);
        }

        [Test]
        public void CadaCambio_EmpiezaDondeEstabaYConLaMismaVelocidad()
        {
            // Segunda diferencia de la pose alrededor de cada cambio: si la pose o su velocidad saltaran, saldría enorme.
            ColossusStates st = States();
            ColossusState awaken = Awakened(st, 0.0, 20.0);
            ColossusState chaos = Chaos(st, 20.0);
            double origin = chaos.StartTime - st.ChaosWalkOffset;
            ColossusWalkParams w = st.Walk;
            double segment = ColossusWalk.LapSeconds(w, st.Circuit.Length) / w.PausesPerLap;
            var cases = new List<(string name, ColossusState state)>
            {
                ("Calma → Despertar", awaken),
                ("Despertar → Caos", chaos),
            };
            foreach ((string name, double at) in new[]
                     {
                         ("en la espera", chaos.StartTime + 2.0),
                         ("arrancando", origin + ColossusWalk.PauseSeconds(w) + 0.5 * w.RampSeconds),
                         ("en crucero", origin + ColossusWalk.PauseSeconds(w) + w.RampSeconds + 7.0),
                         ("frenando", origin + segment - 0.5 * w.RampSeconds),
                     })
            {
                Assert.IsTrue(st.TryResolve(chaos, at, out ColossusState r), name);
                cases.Add(("Caos → Resolución " + name, r));
            }

            const double h = 0.05;
            foreach ((string name, ColossusState s) in cases)
            {
                double t = s.StartTime;
                Pose(st, s, t - h, out Quaternion[] a, out Vector3 pa, out _);
                Pose(st, s, t, out Quaternion[] b, out Vector3 pb, out _);
                Pose(st, s, t + h, out Quaternion[] c, out Vector3 pc, out _);
                float bodyAccel = ((pc - pb) - (pb - pa)).magnitude / (float)(h * h);
                Assert.Less(bodyAccel, 1f, $"{name}: aceleración del centro {bodyAccel:F2} m/s²");
                for (int i = 0; i < ColossusSkeleton.Count; i++)
                {
                    float turnAccel = (Spin(b[i], c[i]) - Spin(a[i], b[i])).magnitude / (float)(h * h);
                    Assert.Less(turnAccel, 10f, $"{name}: {(ColossusBone)i} {turnAccel:F2} °/s²");
                }
            }
        }

        // ---- Reglas del anfitrión ----

        [Test]
        public void Anfitrion_SoloDespiertaDesdeLaCalma_YProgramaElCambioPorDelante()
        {
            ColossusStates st = States();
            Assert.IsTrue(st.TryAwaken(Calm(3.0), 20.0, out ColossusState a));
            Assert.AreEqual(ColossusPhase.Awaken, a.Phase);
            Assert.AreEqual(20.0 + Lead, a.StartTime, 1e-9);
            Assert.AreEqual(ColossusPhase.Calm, a.FromPhase);
            Assert.AreEqual(3.0, a.FromStartTime);
            Assert.AreEqual(42u, a.Seed, "la semilla no cambia");

            Assert.IsFalse(st.TryAwaken(a, 30.0, out _), "ya despierto");
            Assert.IsFalse(st.TryAwaken(Chaos(st, 20.0), 200.0, out _));
            Assert.IsFalse(st.TryAwaken(Calm(50.0), 20.0, out _), "la Calma aún no empezó");
            var walk = new ColossusState { Phase = ColossusPhase.Walk, FromPhase = ColossusPhase.Walk };
            Assert.IsFalse(st.TryAwaken(walk, 20.0, out _), "la caminata del B2 no tiene encuentro");
        }

        [Test]
        public void Anfitrion_ReiniciarVuelveALaCalmaDesdeCualquierFaseDelEncuentro()
        {
            ColossusStates st = States();
            ColossusState chaos = Chaos(st, 20.0);
            Assert.IsTrue(st.TryResolve(chaos, chaos.StartTime + 30.0, out ColossusState resolved));
            ColossusState[] from = { Calm(3.0), Awakened(st, 0.0, 20.0), chaos, resolved };
            foreach (ColossusState s in from)
            {
                Assert.IsTrue(st.TryRestart(s, 500.0, 7u, out ColossusState r), s.Phase.ToString());
                Assert.AreEqual(ColossusPhase.Calm, r.Phase);
                Assert.AreEqual(500.0, r.StartTime, "empieza ya");
                Assert.AreEqual(ColossusPhase.Calm, r.FromPhase, "corte, sin transición: antes de la hora también es Calma");
                Assert.AreEqual(500.0, r.FromStartTime);
                Assert.AreEqual(7u, r.Seed, "semilla nueva");
                Assert.AreEqual(ColossusPhase.Calm, ColossusStates.PhaseAt(r, 499.0));
                Assert.IsTrue(st.TryAwaken(r, 510.0, out _), "desde la Calma del reinicio se puede despertar otra vez");
            }

            var walk = new ColossusState { Phase = ColossusPhase.Walk, FromPhase = ColossusPhase.Walk };
            Assert.IsFalse(st.TryRestart(walk, 500.0, 7u, out ColossusState same), "la caminata del B2 no tiene encuentro");
            Assert.AreEqual(walk, same);
        }

        [Test]
        public void Anfitrion_DespertarPasaACaosALaHoraExactaDelFinal()
        {
            ColossusStates st = States();
            ColossusState a = Awakened(st, 0.0, 20.0);
            double end = a.StartTime + st.AwakenSeconds;
            Assert.GreaterOrEqual(st.AwakenSeconds, st.Lie.TelegraphSeconds + 1.0);
            Assert.IsFalse(st.TryAdvance(a, end - 0.01, out _));
            Assert.IsTrue(st.TryAdvance(a, end + 0.37, out ColossusState c));
            Assert.AreEqual(ColossusPhase.Chaos, c.Phase);
            Assert.AreEqual(end, c.StartTime, 1e-9, "la hora del final, no la del frame");
            Assert.AreEqual(ColossusPhase.Awaken, c.FromPhase);
            Assert.IsFalse(st.TryAdvance(c, end + 100.0, out _), "Caos no pasa solo a nada");
            Assert.IsFalse(st.TryAdvance(Calm(), 100.0, out _));
        }

        [Test]
        public void Anfitrion_ResolucionSoloDesdeUnaCaminataYaEmpezada()
        {
            ColossusStates st = States();
            ColossusState a = Awakened(st, 0.0, 20.0);
            ColossusState c = Chaos(st, 20.0);
            Assert.IsFalse(st.TryResolve(Calm(), 10.0, out _), "en Calma no hay nada que resolver");
            Assert.IsFalse(st.TryResolve(a, 25.0, out _), "durante el Despertar el anfitrión la guarda");
            Assert.IsFalse(st.TryResolve(c, c.StartTime - 0.1, out _), "Caos aún no empezó");

            // Recién empezado Caos está en la espera de la pausa: puede empezar ya.
            Assert.IsTrue(st.TryResolve(c, c.StartTime + 1.0, out ColossusState r));
            Assert.AreEqual(ColossusPhase.Resolution, r.Phase);
            Assert.AreEqual(c.StartTime + 1.0 + Lead, r.StartTime, 1e-6);
            Assert.AreEqual(ColossusPhase.Chaos, r.FromPhase);
            Assert.AreEqual(c.StartTime, r.FromStartTime);
            Assert.IsFalse(st.TryResolve(r, r.StartTime + 1.0, out _), "ya resuelto");
        }

        [Test]
        public void Resolucion_PedidaAMitadDeUnaMezcla_EsperaAQueAcabe()
        {
            ColossusStates st = States();
            ColossusWalkParams w = st.Walk;
            var walk = new ColossusState { Phase = ColossusPhase.Walk, StartTime = 100.0, FromPhase = ColossusPhase.Walk };
            double settle = w.SettleSeconds, hold = w.HoldSeconds, pause = ColossusWalk.PauseSeconds(w);
            double segment = ColossusWalk.LapSeconds(w, st.Circuit.Length) / w.PausesPerLap;

            // Apoyando las patas: empieza cuando ya está quieto en la espera.
            Assert.IsTrue(st.TryResolve(walk, 100.0 + 0.4 * settle, out ColossusState r));
            Assert.AreEqual(100.0 + settle, r.StartTime, 1e-6);
            // Levantando la cabeza: empieza al acabar la pausa.
            Assert.IsTrue(st.TryResolve(walk, 100.0 + settle + hold + 0.3 * settle, out r));
            Assert.AreEqual(100.0 + pause, r.StartTime, 1e-6);
            // En la segunda pausa, igual, un tramo después.
            Assert.IsTrue(st.TryResolve(walk, 100.0 + segment + 0.5 * settle, out r));
            Assert.AreEqual(100.0 + segment + settle, r.StartTime, 1e-6);
            // Andando o en plena espera, no espera.
            Assert.IsTrue(st.TryResolve(walk, 100.0 + settle + 1.0, out r));
            Assert.AreEqual(100.0 + settle + 1.0 + Lead, r.StartTime, 1e-6);
            Assert.IsTrue(st.TryResolve(walk, 100.0 + pause + w.RampSeconds + 3.0, out r));
            Assert.AreEqual(100.0 + pause + w.RampSeconds + 3.0 + Lead, r.StartTime, 1e-6);
        }

        // ---- Con el prefab ----

        [Test]
        public void Prefab_Calma_PezunasEnElSueloBajoLaCaderaYCabezaSobreElSuelo()
        {
            ColossusWalkTests.WithColossus((body, cols) =>
            {
                ColossusStates st = body.States;
                Assert.AreEqual(body.Tuning.lieHipHeight, st.Lie.HipHeight, 1e-3f);
                Assert.AreEqual(body.Levers.UpperLeg, st.Lie.UpperLeg);
                Assert.Greater(st.Lie.UpperLeg, 1f);
                Assert.Greater(st.Lie.LowerLeg, 1f);

                if (body.TryGetComponent(out ColossusClips clips))
                {
                    // El gólem descansa sobre el vientre según Despertar. La IK de cajas de cuatro
                    // patas solo describe el greybox procedural sin clips.
                    GolemContactTests.AssertGroundedRest(clips);
                    return;
                }

                var standing = new Vector3[ColossusSkeleton.LegCount];
                body.ApplyPose(new ColossusState { Phase = ColossusPhase.Rest }, 0.0);
                for (int leg = 0; leg < standing.Length; leg++) standing[leg] = Foot(body, leg, st.Lie.LowerLeg);

                body.ApplyPose(Calm(), 2.0);
                float headLowest = float.MaxValue, trunkLowest = float.MaxValue;
                for (int leg = 0; leg < standing.Length; leg++)
                {
                    Vector3 foot = Foot(body, leg, st.Lie.LowerLeg);
                    Assert.Less(Vector3.Distance(foot, standing[leg]), 0.01f,
                        $"pata {(ColossusLeg)leg}: la pezuña sigue donde estaba de pie");
                }
                foreach (BoxCollider c in cols)
                {
                    ColossusBone owner = Owner(body, c.transform);
                    for (int k = 0; k < 8; k++)
                    {
                        float y = body.transform.InverseTransformPoint(Corner(c, k)).y;
                        if (owner is ColossusBone.Neck or ColossusBone.Head) headLowest = Mathf.Min(headLowest, y);
                        else if (owner <= ColossusBone.Chest) trunkLowest = Mathf.Min(trunkLowest, y);
                    }
                }
                Assert.GreaterOrEqual(headLowest, 0f, "cuello y cabeza no se hunden en el suelo");
                Assert.AreEqual(st.Lie.HipHeight - 0.5f, trunkLowest, 0.05f, "el vientre, medio metro bajo la cadera");
                Debug.Log($"[ColossusStatesTests] Tumbado: cadera a {st.Lie.HipHeight:F2} m (flexión " +
                          $"{st.Lie.FoldAngle:F1}°), vientre a {trunkLowest:F2} m, cabeza desde {headLowest:F2} m");
            });
        }

        [Test]
        public void Prefab_Secuencia_NingunaEsquinaPasaDeLosTopesNiSaltaEnUnClienteConRetraso()
        {
            ColossusWalkTests.WithColossus((body, cols) =>
            {
                ColossusStates st = body.States;
                ColossusWalkParams w = st.Walk;
                MotionLimits l = body.Tuning.Limits;
                const double awakenAt = 5.0;
                double chaos = awakenAt + st.Lie.SwitchLeadSeconds + st.AwakenSeconds;
                double origin = chaos - st.ChaosWalkOffset;
                double pause = ColossusWalk.PauseSeconds(w);
                double segment = ColossusWalk.LapSeconds(w, st.Circuit.Length) / w.PausesPerLap;
                double cruise = segment - pause - 2.0 * w.RampSeconds;
                Debug.Log($"[ColossusStatesTests] Aviso {st.Lie.TelegraphSeconds:F1} s, levantarse " +
                          $"{st.Lie.RiseSeconds:F1} s (Despertar {st.AwakenSeconds:F1} s), tumbarse " +
                          $"{st.Lie.LieSeconds:F1} s");

                foreach ((string name, double at) in new[]
                         {
                             ("pedida durante el Despertar", awakenAt + 3.0),
                             ("en la espera", chaos + 2.0),
                             ("arrancando", origin + pause + 0.5 * w.RampSeconds),
                             ("en crucero", origin + pause + w.RampSeconds + 0.5 * cruise),
                             ("frenando", origin + segment - 0.5 * w.RampSeconds),
                             ("apoyando en la segunda pausa", origin + segment + 0.5 * w.SettleSeconds),
                         })
                {
                    Run run = Simulate(body, cols, awakenAt, at, 0.15);
                    string where = $"Resolución {name}";
                    Assert.AreEqual(ColossusPhase.Resolution, run.Final, where);
                    // Lo que pide el issue: entre dos muestras nada pasa del doble del tope (el criterio de salto del S2).
                    Assert.LessOrEqual(run.Speed, 2f * l.MaxLinearSpeed, where);
                    Assert.LessOrEqual(run.Turn, 2f * l.MaxAngularSpeed, where);
                    // Lo que garantizan los límites: dentro de los topes.
                    Assert.LessOrEqual(run.Speed, l.MaxLinearSpeed * 1.01f, $"{where}: velocidad {run.Speed:F2} m/s");
                    Assert.LessOrEqual(run.Accel, l.MaxLinearAcceleration * 1.01f, $"{where}: aceleración {run.Accel:F2}");
                    Assert.LessOrEqual(run.Turn, l.MaxAngularSpeed * 1.01f, $"{where}: giro {run.Turn:F2} °/s");
                    Assert.LessOrEqual(run.TurnAccel, l.MaxAngularAcceleration * 1.01f,
                        $"{where}: aceleración angular {run.TurnAccel:F2} °/s²");
                    // Un cliente que recibe cada estado 0,15 s tarde no ve ningún salto de la sonda (2·tope·dt + 1 cm).
                    float threshold = 2f * l.MaxLinearSpeed * (float)Dt + 0.01f;
                    Assert.LessOrEqual(run.ClientStep, threshold, $"{where}: paso del cliente {run.ClientStep:F3} m");
                    // En Caos el coloso se sacude (B4): ahí valen los topes propios de la Sacudida (ADR-020).
                    AssertShakeWithinLimits(st, run, where);
                    Debug.Log($"[ColossusStatesTests] {where}: empieza {run.Wait:F1} s después de pedirla; peor punto " +
                              $"{run.Speed:F2} m/s y {run.Accel:F2} m/s², giro {run.Turn:F1} °/s; cliente, paso " +
                              $"{run.ClientStep * 100f:F1} cm (umbral {threshold * 100f:F0} cm); {run.Shakes} Sacudidas, " +
                              $"peor punto en ellas {run.ShakeSpeed:F2} m/s y {run.ShakeAccel:F2} m/s²");
                }
            });
        }

        [Test]
        public void Prefab_QuienEntraTarde_VeLaMismaPose()
        {
            WithTwoColossi((host, late) =>
            {
                // El anfitrión pasa por toda la secuencia frame a frame; quien entra tarde solo recibe el último estado.
                ColossusStates st = host.States;
                List<(double at, ColossusState state)> published = Timeline(st, 5.0, 60.0);
                double end = published[published.Count - 1].state.StartTime + 80.0;
                var checks = new List<double> { 3.0, 9.0, 20.0, 40.0, 61.0, end - 30.0, end };
                for (double t = 0.0; t <= end; t += Dt)
                {
                    ColossusState s = Latest(published, t);
                    host.ApplyPose(s, t);
                    if (checks.Count == 0 || t < checks[0]) continue;
                    checks.RemoveAt(0);
                    late.ApplyPose(s, t);
                    for (int b = 0; b < ColossusSkeleton.Count; b++)
                    {
                        Transform x = host.Bone((ColossusBone)b), y = late.Bone((ColossusBone)b);
                        Assert.Less(Vector3.Distance(x.position, y.position), 1e-4f,
                            $"{(ColossusBone)b} a {t:F1} s ({ColossusStates.PhaseAt(s, t)})");
                        Assert.Less(Angle(x.rotation, y.rotation), 1e-3f, $"{(ColossusBone)b} a {t:F1} s");
                    }
                }
            });
        }

        // ---- Utilidades ----

        internal const double Dt = 0.1;

        internal struct Run
        {
            /// <summary>Peores valores fuera de las Sacudidas, que cumplen los topes del ADR-006.</summary>
            public float Speed, Accel, Turn, TurnAccel, ClientStep;

            /// <summary>Peores valores con alguna Sacudida en los instantes de la medida, que cumplen los suyos (ADR-020).
            /// </summary>
            public float ShakeSpeed, ShakeAccel, ShakeTurn, ShakeTurnAccel, ShakeClientStep;

            /// <summary>Sacudidas que vio el anfitrión.</summary>
            public int Shakes;

            public double Wait;
            public ColossusPhase Final;
        }

        // Lo medido en las Sacudidas, con los topes de la Sacudida y los mismos criterios que fuera de ellas.
        internal static void AssertShakeWithinLimits(ColossusStates st, in Run run, string where)
        {
            MotionLimits l = st.Shake.Limits;
            Assert.LessOrEqual(run.ShakeSpeed, l.MaxLinearSpeed * 1.01f,
                $"{where}: en la Sacudida, velocidad {run.ShakeSpeed:F2} m/s");
            Assert.LessOrEqual(run.ShakeAccel, l.MaxLinearAcceleration * 1.01f,
                $"{where}: en la Sacudida, aceleración {run.ShakeAccel:F2} m/s²");
            Assert.LessOrEqual(run.ShakeTurn, l.MaxAngularSpeed * 1.01f,
                $"{where}: en la Sacudida, giro {run.ShakeTurn:F2} °/s");
            Assert.LessOrEqual(run.ShakeTurnAccel, l.MaxAngularAcceleration * 1.01f,
                $"{where}: en la Sacudida, aceleración angular {run.ShakeTurnAccel:F2} °/s²");
            float threshold = 2f * l.MaxLinearSpeed * (float)Dt + 0.01f;
            Assert.LessOrEqual(run.ShakeClientStep, threshold,
                $"{where}: en la Sacudida, paso del cliente {run.ShakeClientStep:F3} m");
        }

        // Lo que publica el anfitrión, con la hora a la que lo publica: Calma desde 0, Despertar pedido en awakenAt,
        // Resolución pedida en resolveAt (la guarda mientras no pueda empezar) y, si se piden, Sacudidas ya (F7) a las
        // horas de shakeAt (las que no pueden empezar se descartan). Acaba en cuanto programa la Resolución.
        internal static List<(double at, ColossusState state)> Timeline(ColossusStates st, double awakenAt,
            double resolveAt, IReadOnlyList<double> shakeAt = null)
        {
            ColossusState s = Calm();
            var published = new List<(double, ColossusState)> { (0.0, s) };
            bool awake = false, pending = false;
            int nextShake = 0;
            for (int i = 0; i < 100000; i++)
            {
                double now = i * Dt;
                if (!awake && now >= awakenAt && st.TryAwaken(s, now, out ColossusState a))
                {
                    s = a;
                    awake = true;
                    published.Add((now, s));
                }
                if (st.TryAdvance(s, now, out ColossusState c))
                {
                    s = c;
                    published.Add((now, s));
                }
                if (shakeAt != null && nextShake < shakeAt.Count && now >= shakeAt[nextShake] - 1e-9)
                {
                    nextShake++;
                    if (st.TryShake(s, now, out ColossusState shaken))
                    {
                        s = shaken;
                        published.Add((now, s));
                    }
                }
                if (now >= resolveAt && s.Phase != ColossusPhase.Resolution) pending = true;
                if (pending && st.TryResolve(s, now, out ColossusState r))
                {
                    published.Add((now, r));
                    return published;
                }
            }
            Assert.Fail("la Resolución no empezó");
            return published;
        }

        internal static ColossusState Latest(List<(double at, ColossusState state)> published, double time)
        {
            ColossusState s = published[0].state;
            foreach ((double at, ColossusState state) in published)
                if (at <= time + 1e-9) s = state;
            return s;
        }

        // Si alguna Sacudida toca [from, to]. El intervalo es más corto que una Sacudida, así que basta con los extremos.
        internal static bool NearShake(ColossusStates st, in ColossusState s, double from, double to) =>
            st.ShakeAt(s, from).Stage != ColossusShakeStage.None || st.ShakeAt(s, to).Stage != ColossusShakeStage.None;

        internal static Run Simulate(ColossusBody body, BoxCollider[] cols, double awakenAt, double resolveAt,
            double latency, IReadOnlyList<double> shakeAt = null)
        {
            ColossusStates st = body.States;
            List<(double at, ColossusState state)> published = Timeline(st, awakenAt, resolveAt, shakeAt);
            ColossusState last = published[published.Count - 1].state;
            double end = last.StartTime + st.Walk.RampSeconds + st.Walk.SettleSeconds + st.Lie.LieSeconds + 10.0;
            var run = new Run { Wait = last.StartTime - resolveAt };

            int points = cols.Length * 8;
            var prev = new Vector3[points];
            var prevVelocity = new Vector3[points];
            var prevClient = new Vector3[points];
            var prevRotation = new Quaternion[ColossusSkeleton.Count];
            var prevSpin = new Vector3[ColossusSkeleton.Count];
            var coarseRotation = new Quaternion[ColossusSkeleton.Count];
            var coarseSpin = new Vector3[ColossusSkeleton.Count];
            double lastShake = double.NaN;
            int steps = (int)Math.Ceiling(end / Dt);
            for (int step = 0; step <= steps; step++)
            {
                double now = step * Dt;

                // Cliente: el estado le llega `latency` segundos tarde.
                ColossusState client = Latest(published, now - latency);
                body.ApplyPose(client, now);
                bool clientShaking = NearShake(st, client, now - Dt, now);
                for (int i = 0; i < points; i++)
                {
                    Vector3 p = Corner(cols[i / 8], i % 8);
                    if (step > 0)
                    {
                        float d = Vector3.Distance(p, prevClient[i]);
                        if (clientShaking) run.ShakeClientStep = Mathf.Max(run.ShakeClientStep, d);
                        else run.ClientStep = Mathf.Max(run.ClientStep, d);
                    }
                    prevClient[i] = p;
                }

                // Anfitrión. Una medida va con las Sacudidas si alguna toca los instantes que usa.
                ColossusState s = Latest(published, now);
                body.ApplyPose(s, now);
                ColossusShakeSample shake = st.ShakeAt(s, now);
                if (shake.Stage != ColossusShakeStage.None && shake.Start != lastShake)
                {
                    run.Shakes++;
                    lastShake = shake.Start;
                }
                bool shaking = NearShake(st, s, now - 2.0 * Dt, now);
                for (int i = 0; i < points; i++)
                {
                    Vector3 p = Corner(cols[i / 8], i % 8);
                    if (step > 0)
                    {
                        Vector3 v = (p - prev[i]) / (float)Dt;
                        if (shaking) run.ShakeSpeed = Mathf.Max(run.ShakeSpeed, v.magnitude);
                        else run.Speed = Mathf.Max(run.Speed, v.magnitude);
                        if (step > 1)
                        {
                            float a = ((v - prevVelocity[i]) / (float)Dt).magnitude;
                            if (shaking) run.ShakeAccel = Mathf.Max(run.ShakeAccel, a);
                            else run.Accel = Mathf.Max(run.Accel, a);
                        }
                        prevVelocity[i] = v;
                    }
                    prev[i] = p;
                }
                for (int b = 0; b < ColossusSkeleton.Count; b++)
                {
                    Quaternion r = body.Bone((ColossusBone)b).rotation;
                    if (step > 0)
                    {
                        Vector3 spin = Spin(prevRotation[b], r) / (float)Dt;
                        if (shaking)
                        {
                            run.ShakeTurn = Mathf.Max(run.ShakeTurn, spin.magnitude);
                            // En la Sacudida los giros son grandes: la aceleración angular también se mide a cada paso.
                            if (step > 1)
                                run.ShakeTurnAccel = Mathf.Max(run.ShakeTurnAccel, (spin - prevSpin[b]).magnitude / (float)Dt);
                        }
                        else run.Turn = Mathf.Max(run.Turn, spin.magnitude);
                        prevSpin[b] = spin;
                    }
                    prevRotation[b] = r;
                }

                // Aceleración angular cada 0,5 s: en float, un giro de menos de unos 0,04° no se distingue (B2).
                if (step % 5 != 0) continue;
                int coarse = step / 5;
                bool coarseShaking = NearShake(st, s, now - 1.0, now);
                for (int b = 0; b < ColossusSkeleton.Count; b++)
                {
                    Quaternion r = body.Bone((ColossusBone)b).rotation;
                    if (coarse > 0)
                    {
                        (r * Quaternion.Inverse(coarseRotation[b])).ToAngleAxis(out float angle, out Vector3 axis);
                        if (angle > 180f) angle -= 360f;
                        Vector3 spin = angle == 0f || float.IsNaN(axis.x) ? Vector3.zero : axis * (angle / 0.5f);
                        if (coarse > 1)
                        {
                            float a = (spin - coarseSpin[b]).magnitude / 0.5f;
                            if (coarseShaking) run.ShakeTurnAccel = Mathf.Max(run.ShakeTurnAccel, a);
                            else run.TurnAccel = Mathf.Max(run.TurnAccel, a);
                        }
                        coarseSpin[b] = spin;
                    }
                    coarseRotation[b] = r;
                }
            }
            run.Final = ColossusStates.PhaseAt(last, end);
            return run;
        }

        internal static Vector3 Foot(ColossusBody body, int leg, float lowerLeg)
        {
            Transform lower = body.Bone(ColossusSkeleton.Lower((ColossusLeg)leg));
            return body.transform.InverseTransformPoint(lower.position - lower.up * lowerLeg);
        }

        internal static ColossusBone Owner(ColossusBody body, Transform t)
        {
            for (; t != null; t = t.parent)
                for (int b = 0; b < ColossusSkeleton.Count; b++)
                    if (body.Bone((ColossusBone)b) == t) return (ColossusBone)b;
            return ColossusBone.Pelvis;
        }

        internal static Vector3 Corner(BoxCollider box, int k)
        {
            Vector3 h = box.size * 0.5f;
            var local = new Vector3((k & 1) == 0 ? -h.x : h.x, (k & 2) == 0 ? -h.y : h.y, (k & 4) == 0 ? -h.z : h.z);
            return box.transform.TransformPoint(box.center + local);
        }

        // Dos colosos en la misma escena de vista previa, con el mismo ColossusTuning nuevo.
        internal static void WithTwoColossi(Action<ColossusBody, ColossusBody> test)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Colossus/Colossus.prefab");
            Assert.IsNotNull(prefab);
            Scene preview = EditorSceneManager.NewPreviewScene();
            var tuning = ScriptableObject.CreateInstance<ColossusTuning>();
            try
            {
                var bodies = new ColossusBody[2];
                for (int i = 0; i < 2; i++)
                {
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, preview);
                    bodies[i] = go.GetComponent<ColossusBody>();
                    var so = new SerializedObject(bodies[i]);
                    so.FindProperty("tuning").objectReferenceValue = tuning;
                    so.ApplyModifiedPropertiesWithoutUndo();
                    bodies[i].EnsureInitialized();
                }
                test(bodies[0], bodies[1]);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(preview);
                Object.DestroyImmediate(tuning);
            }
        }
    }
}
