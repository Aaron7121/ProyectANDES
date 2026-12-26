using System;
using System.Collections.Generic;
using ANDES.Climb;
using ANDES.Colossus;
using ANDES.Player;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ANDES.Tests
{
    /// <summary>
    /// S3 · B4 (issue #70; ADR-020): la Sacudida del coloso. El horario sale de la semilla y de
    /// <see cref="ColossusState.ShakeTime"/>; la pose es una capa sobre la caminata. Las reglas y la capa se prueban con
    /// parámetros fijos; los topes, con el prefab real y los valores por defecto de <see cref="ColossusTuning"/> (no con los
    /// del asset). Lo que hace el escalador está en <see cref="ClimberTransitionsTests"/> y en <see cref="BreathTests"/>.
    /// </summary>
    public class ColossusShakeTests
    {
        // float, como SwitchLeadSeconds en el código: 0.3f no es 0.3 exacto y las comparaciones a 1e-9 fallarían.
        const float Lead = 0.3f;

        static ColossusShakeParams Shake(bool enabled = true)
        {
            var levers = new ColossusLevers { UpperLeg = 4.25f, LowerLeg = 4.25f, RollReach = 17f };
            ColossusShakeParams p = ColossusShake.Prepare(new ColossusShakeParams
            {
                Enabled = enabled, IntervalMin = 25f, IntervalMax = 40f, TelegraphSeconds = 3f, ShakeSeconds = 3f,
                RecoverySeconds = 3f, Crouch = 1.5f, Tremble = 0.02f, TrembleFrequency = 1.5f, Sway = 0.35f,
                SwayPeriod = 1.5f,
                Limits = new MotionLimits
                {
                    MaxLinearSpeed = 4f, MaxLinearAcceleration = 10f, MaxAngularSpeed = 45f, MaxAngularAcceleration = 90f,
                },
            }, levers);
            p.Roll = 1f; // sin prefab no hay Limit: un grado
            return p;
        }

        static ColossusStates States(bool shake = true)
        {
            ColossusWalkParams w = ColossusStatesTests.Walk();
            return new ColossusStates(w, new ColossusCircuit(w.Circuit), ColossusStatesTests.Lie(), Shake(shake));
        }

        static ColossusState ChaosWithSeed(ColossusStates st, uint seed, double awakenAt = 5.0)
        {
            ColossusState calm = ColossusStatesTests.Calm();
            calm.Seed = seed;
            Assert.IsTrue(st.TryAwaken(calm, awakenAt, out ColossusState a));
            Assert.IsTrue(st.TryAdvance(a, a.StartTime + st.AwakenSeconds, out ColossusState c));
            return c;
        }

        // ---- Respiros entre latigazos (Joel, 25 dic 2026) ----

        static ColossusShakeParams WithLulls()
        {
            ColossusShakeParams p = Shake();
            (p.LullSeconds, p.LullFirst, p.LullSecond) = (0.8f, 0.344f, 0.644f);
            return p;
        }

        [Test]
        public void Respiros_AlarganLaSacudidaYNoLosLatigazos()
        {
            ColossusShakeParams p = WithLulls();
            Assert.AreEqual(4.6f, p.SpanSeconds, 1e-4f);
            double lull = 0.0, previous = 0.0;
            const double dt = 0.001;
            for (double t = 0.0; t <= p.SpanSeconds; t += dt)
            {
                double played = ColossusShake.Played(p, t, out bool resting, out double _);
                Assert.GreaterOrEqual(played, previous, "el clip nunca va hacia atrás");
                Assert.LessOrEqual(played - previous, 1.02 * dt, "ni más deprisa de lo normal");
                previous = played;
                if (resting) lull += dt;
            }
            Assert.AreEqual(1.6, lull, 0.02);
            Assert.AreEqual(p.ShakeSeconds, ColossusShake.Played(p, p.SpanSeconds, out _, out _), 1e-3);
        }

        [Test]
        public void SinRespiros_LaSacudidaEsLaDeSiempre()
        {
            ColossusShakeParams p = Shake();
            Assert.AreEqual(p.ShakeSeconds, p.SpanSeconds);
            Assert.AreEqual(1.3, ColossusShake.Played(p, 1.3, out bool lull, out _), 1e-9);
            Assert.IsFalse(lull);
        }

        // ---- Horario ----

        [Test]
        public void Horario_LosIntervalosQuedanEntreElMinimoYElMaximoYSalenDeLaSemilla()
        {
            ColossusShakeParams p = Shake();
            double low = double.MaxValue, high = double.MinValue;
            for (uint seed = 0; seed < 100; seed++)
            for (int k = 0; k < 10; k++)
            {
                double i = ColossusShake.Interval(p, seed, k);
                Assert.GreaterOrEqual(i, p.IntervalMin);
                Assert.Less(i, p.IntervalMax);
                Assert.AreEqual(i, ColossusShake.Interval(p, seed, k), "misma semilla, mismo intervalo");
                low = Math.Min(low, i);
                high = Math.Max(high, i);
            }
            Assert.Less(low, p.IntervalMin + 1.0, "usa todo el rango");
            Assert.Greater(high, p.IntervalMax - 1.0, "usa todo el rango");
            Assert.AreNotEqual(ColossusShake.Interval(p, 1, 0), ColossusShake.Interval(p, 2, 0), "otra semilla, otro");
        }

        [Test]
        public void Horario_SinPasajerosCancelaAvisoYAlSubirReiniciaIntervalo()
        {
            var st = States();
            var c = ChaosWithSeed(st, 17);
            st.UpdateRiders(ref c, c.StartTime, false, ColossusShakeStage.None);
            Assert.IsTrue(double.IsPositiveInfinity(st.ShakeAt(c, c.StartTime + 200).Next));
            double board = c.StartTime + 230;
            st.UpdateRiders(ref c, board, true, ColossusShakeStage.None);
            double warning = c.ShakeTime;
            Assert.GreaterOrEqual(warning, board + st.Shake.IntervalMin);
            st.UpdateRiders(ref c, board + 1, true, ColossusShakeStage.None);
            Assert.AreEqual(warning, c.ShakeTime);
            Assert.AreEqual(ColossusShakeStage.Telegraph, st.ShakeAt(c, warning + 1).Stage);
            st.UpdateRiders(ref c, warning + 1, false, ColossusShakeStage.Telegraph);
            Assert.AreEqual(ColossusShakeStage.None, st.ShakeAt(c, warning + 4).Stage);
            st.UpdateRiders(ref c, warning + 2, true, ColossusShakeStage.None);
            Assert.GreaterOrEqual(c.ShakeTime, warning + 2 + st.Shake.IntervalMin);
        }

        [Test]
        public void Horario_LaPrimeraLlegaDe25A40sDespuesDeEmpezarCaos()
        {
            ColossusStates st = States();
            for (uint seed = 0; seed < 20; seed++)
            {
                ColossusState c = ChaosWithSeed(st, seed);
                double wait = c.ShakeTime - c.StartTime;
                Assert.GreaterOrEqual(wait, 25.0, $"semilla {seed}");
                Assert.Less(wait, 40.0, $"semilla {seed}");
                Assert.AreEqual(ColossusShakeStage.None, st.ShakeAt(c, c.ShakeTime - 0.01).Stage);
                Assert.AreEqual(c.ShakeTime, st.ShakeAt(c, c.StartTime).Next, 1e-9, "la próxima, en el rótulo");
                Assert.AreEqual(ColossusShakeStage.Telegraph, st.ShakeAt(c, c.ShakeTime).Stage);
            }
        }

        [Test]
        public void Horario_EtapasEnOrdenYLaSiguienteUnIntervaloDespues()
        {
            ColossusStates st = States();
            ColossusShakeParams p = st.Shake;
            ColossusState c = ChaosWithSeed(st, 42);
            double start = c.ShakeTime;
            Assert.AreEqual(ColossusShakeStage.Telegraph, st.ShakeAt(c, start + 0.5 * p.TelegraphSeconds).Stage);
            Assert.AreEqual(ColossusShakeStage.Shake, st.ShakeAt(c, start + p.TelegraphSeconds + 0.5 * p.ShakeSeconds).Stage);
            Assert.AreEqual(ColossusShakeStage.Recovery,
                st.ShakeAt(c, start + p.TelegraphSeconds + p.ShakeSeconds + 0.5 * p.RecoverySeconds).Stage);
            ColossusShakeSample after = st.ShakeAt(c, start + p.TotalSeconds + 0.01);
            Assert.AreEqual(ColossusShakeStage.None, after.Stage);
            double next = start + ColossusShake.Interval(p, c.Seed, 1);
            Assert.AreEqual(next, after.Next, 1e-9);
            Assert.AreEqual(ColossusShakeStage.Telegraph, st.ShakeAt(c, next + 0.01).Stage);
            Assert.AreEqual(next, st.ShakeAt(c, next + 0.01).Start, 1e-9);
        }

        [Test]
        public void Horario_SoloEnCaos()
        {
            ColossusStates st = States();
            ColossusState calm = ColossusStatesTests.Calm();
            calm.ShakeTime = 10.0; // aunque viniera puesto, en Calma no hay Sacudida
            for (double t = 0.0; t < 60.0; t += 0.5) Assert.AreEqual(ColossusShakeStage.None, st.ShakeAt(calm, t).Stage);

            ColossusState awaken = ColossusStatesTests.Awakened(st, 0.0, 5.0);
            for (double t = 0.0; t < awaken.StartTime + st.AwakenSeconds; t += 0.5)
                Assert.AreEqual(ColossusShakeStage.None, st.ShakeAt(awaken, t).Stage, $"{t} s");

            ColossusStates off = States(shake: false);
            ColossusState c = ColossusStatesTests.Chaos(off, 5.0);
            for (double t = c.StartTime; t < c.StartTime + 300.0; t += 0.5)
                Assert.AreEqual(ColossusShakeStage.None, off.ShakeAt(c, t).Stage, "apagada");
            Assert.IsFalse(off.TryShake(c, c.StartTime + 1.0, out _));
        }

        [Test]
        public void Aviso_DuraAlMenos1_5s()
        {
            var levers = new ColossusLevers { UpperLeg = 4.25f, LowerLeg = 4.25f, RollReach = 17f };
            ColossusShakeParams p = ColossusShake.Prepare(new ColossusShakeParams
            {
                Enabled = true, IntervalMin = 25f, IntervalMax = 40f, TelegraphSeconds = 0.5f, ShakeSeconds = 3f,
                RecoverySeconds = 3f,
            }, levers);
            Assert.AreEqual(1.5f, p.TelegraphSeconds, 1e-6f, "el límite lo sube al mínimo del GDD 5.1");

            var tuning = ScriptableObject.CreateInstance<ColossusTuning>();
            try
            {
                Assert.GreaterOrEqual(tuning.ShakeParams.TelegraphSeconds, ColossusShake.MinTelegraphSeconds,
                    "el valor por defecto");
            }
            finally
            {
                Object.DestroyImmediate(tuning);
            }

            // Medido como lo vería un jugador: desde que empieza el aviso hasta que empieza la Sacudida.
            ColossusStates st = States();
            ColossusState c = ChaosWithSeed(st, 7);
            double warned = double.NaN, shaken = double.NaN;
            for (double t = c.StartTime; t < c.ShakeTime + 20.0 && double.IsNaN(shaken); t += 0.01)
            {
                ColossusShakeStage stage = st.ShakeAt(c, t).Stage;
                if (stage == ColossusShakeStage.Telegraph && double.IsNaN(warned)) warned = t;
                if (stage == ColossusShakeStage.Shake) shaken = t;
            }
            Assert.GreaterOrEqual(shaken - warned, 1.5 - 0.011);
        }

        [Test]
        public void Preparar_NuncaSolapaDosSacudidas()
        {
            var levers = new ColossusLevers { UpperLeg = 4.25f, LowerLeg = 4.25f, RollReach = 17f };
            ColossusShakeParams p = ColossusShake.Prepare(new ColossusShakeParams
            {
                Enabled = true, IntervalMin = 2f, IntervalMax = 1f, TelegraphSeconds = 3f, ShakeSeconds = 3f,
                RecoverySeconds = 3f,
            }, levers);
            Assert.GreaterOrEqual(p.IntervalMin, (float)p.TotalSeconds);
            Assert.GreaterOrEqual(p.IntervalMax, p.IntervalMin);
        }

        [Test]
        public void Preparar_AgacharseBajaLaCaderaLoPedido()
        {
            ColossusShakeParams p = Shake();
            Assert.AreEqual(1.5f, p.Crouch, 1e-3f);
            ColossusStates.Fold(p.CrouchLegs, 1f, out _, out _, out float drop);
            Assert.AreEqual(p.Crouch, drop, 1e-4f);
        }

        // ---- Resolución y F7 ----

        [Test]
        public void Resolucion_EnPlenaSacudida_EsperaAQueSeEndereceYNoEmpiezaNingunaMas()
        {
            ColossusStates st = States();
            ColossusShakeParams p = st.Shake;
            ColossusState c = ChaosWithSeed(st, 42);
            double start = c.ShakeTime;
            foreach (double into in new[] { -0.1, 0.5, p.TelegraphSeconds + 1.0, p.TotalSeconds - 0.1 })
            {
                double now = start + into;
                Assert.IsTrue(st.TryResolve(c, now, out ColossusState r), $"{into} s");
                Assert.GreaterOrEqual(r.StartTime, start + p.TotalSeconds - 1e-9, $"pedida {into} s después del aviso");
                // Hasta que empieza, se ve la misma Sacudida con el estado nuevo que con el viejo.
                for (double t = now; t < r.StartTime; t += 0.05)
                {
                    ColossusShakeSample a = st.ShakeAt(c, t), b = st.ShakeAt(r, t);
                    Assert.AreEqual(a.Stage, b.Stage, $"{t - start:F2} s");
                }
                for (double t = r.StartTime; t < r.StartTime + 200.0; t += 0.5)
                    Assert.AreEqual(ColossusShakeStage.None, st.ShakeAt(r, t).Stage, "con la Resolución ya no hay más");
            }
        }

        [Test]
        public void F7_EnCaos_LaSacudidaEmpiezaConElMargenYLaSerieSigueDesdeElla()
        {
            ColossusStates st = States();
            ColossusShakeParams p = st.Shake;
            ColossusState c = ChaosWithSeed(st, 42);
            double now = c.StartTime + 1.0;
            Assert.IsTrue(st.TryShake(c, now, out ColossusState s));
            Assert.AreEqual(now + Lead, s.ShakeTime, 1e-9);
            Assert.AreEqual(c.Phase, s.Phase);
            Assert.AreEqual(c.StartTime, s.StartTime);
            Assert.AreEqual(ColossusShakeStage.None, st.ShakeAt(s, now + Lead - 0.01).Stage, "nadie la ve empezar antes");
            Assert.AreEqual(ColossusShakeStage.Telegraph, st.ShakeAt(s, now + Lead + 0.01).Stage);
            double next = s.ShakeTime + ColossusShake.Interval(p, s.Seed, 1);
            Assert.AreEqual(next, st.ShakeAt(s, s.ShakeTime + p.TotalSeconds + 1.0).Next, 1e-9);
        }

        [Test]
        public void F7_FueraDeCaosOConUnaSacudidaCerca_NoHaceNada()
        {
            ColossusStates st = States();
            ColossusShakeParams p = st.Shake;
            Assert.IsFalse(st.TryShake(ColossusStatesTests.Calm(), 10.0, out _), "en Calma");
            Assert.IsFalse(st.TryShake(ColossusStatesTests.Awakened(st, 0.0, 5.0), 6.0, out _), "en el Despertar");

            ColossusState c = ChaosWithSeed(st, 42);
            double start = c.ShakeTime;
            Assert.IsFalse(st.TryShake(c, c.StartTime - 0.1, out _), "Caos aún no empezó");
            Assert.IsFalse(st.TryShake(c, start - 0.1, out _), "a punto de empezar");
            Assert.IsFalse(st.TryShake(c, start + 1.0, out _), "en el aviso");
            Assert.IsFalse(st.TryShake(c, start + p.TelegraphSeconds + 1.0, out _), "en plena Sacudida");
            Assert.IsFalse(st.TryShake(c, start + p.TotalSeconds + 0.1, out _), "recién acabada: un cliente atrasado la ve");
            Assert.IsTrue(st.TryShake(c, start + p.TotalSeconds + Lead + 0.01, out _), "ya acabada");

            Assert.IsTrue(st.TryResolve(c, c.StartTime + 1.0, out ColossusState r));
            Assert.IsFalse(st.TryShake(r, c.StartTime + 1.0, out _), "con la Resolución programada");
        }

        // ---- Capa ----

        [Test]
        public void Capa_EmpiezaYAcabaQuietaYNuncaSalta()
        {
            ColossusShakeParams p = Shake();
            double total = p.TotalSeconds;
            ColossusShake.Layer(p, 0.0, out float c0, out float b0, out float r0);
            ColossusShake.Layer(p, total, out float c1, out float b1, out float r1);
            Assert.AreEqual(0f, c0);
            Assert.AreEqual(0f, b0);
            Assert.AreEqual(0f, r0);
            Assert.AreEqual(0f, c1);
            Assert.AreEqual(0f, b1);
            Assert.AreEqual(0f, r1);

            // Ningún paso de 1 ms cambia más de lo que permiten sus derivadas máximas.
            const double dt = 1e-3;
            double w = 2.0 * Math.PI * p.TrembleFrequency;
            double crouchRate = 1.5 / Math.Min(p.TelegraphSeconds, p.RecoverySeconds);
            double bounceRate = p.Tremble * (crouchRate + w);
            double rollRate = p.Roll * 2.0 * Math.PI * (p.SwayCycles + 1) / p.ShakeSeconds;
            ColossusShake.Layer(p, -1.0, out float pc, out float pb, out float pr);
            float peakCrouch = 0f, peakRoll = 0f;
            for (double t = -1.0 + dt; t < total + 1.0; t += dt)
            {
                ColossusShake.Layer(p, t, out float c, out float b, out float r);
                Assert.LessOrEqual(Math.Abs(c - pc), crouchRate * dt * 1.01 + 1e-6, $"agacharse a {t:F3} s");
                Assert.LessOrEqual(Math.Abs(b - pb), bounceRate * dt * 1.01 + 1e-6, $"temblor a {t:F3} s");
                Assert.LessOrEqual(Math.Abs(r - pr), rollRate * dt * 1.01 + 1e-6, $"vaivén a {t:F3} s");
                Assert.LessOrEqual(Math.Abs(r), p.Roll + 1e-6);
                peakCrouch = Mathf.Max(peakCrouch, c);
                peakRoll = Mathf.Max(peakRoll, Mathf.Abs(r));
                pc = c;
                pb = b;
                pr = r;
            }
            Assert.AreEqual(1f, peakCrouch, 1e-6f, "agachado del todo en la Sacudida");
            Assert.Greater(peakRoll, 0.5f * p.Roll, "se balancea");

            // Sin velocidad al empezar, al empezar el vaivén y al acabar.
            ColossusShake.Layer(p, 1e-3, out float cs, out _, out _);
            Assert.Less(cs, 1e-5f);
            ColossusShake.Layer(p, p.TelegraphSeconds + 1e-3, out _, out _, out float rs);
            Assert.Less(Math.Abs(rs), 1e-4f * p.Roll);
            ColossusShake.Layer(p, total - 1e-3, out float ce, out _, out _);
            Assert.Less(ce, 1e-5f);
        }

        [Test]
        public void Capa_EnElAvisoYEnLaSacudida_TiembloYAgachoSobreLaCaminata()
        {
            ColossusStates st = States(), off = States(shake: false);
            ColossusShakeParams p = st.Shake;
            ColossusState c = ChaosWithSeed(st, 42);
            ColossusState cOff = c;
            foreach (double tau in new[] { 0.4 * p.TelegraphSeconds, p.TelegraphSeconds + 0.37 * p.ShakeSeconds,
                         p.TotalSeconds - 0.3 * p.RecoverySeconds })
            {
                double t = c.ShakeTime + tau;
                var with = new Quaternion[ColossusSkeleton.Count];
                var without = new Quaternion[ColossusSkeleton.Count];
                st.Evaluate(c, t, with, out Vector3 pw, out float yw, out float rw);
                off.Evaluate(cOff, t, without, out Vector3 po, out float yo, out float ro);
                ColossusShake.Layer(p, tau, out float crouch, out float bounce, out float roll);
                ColossusStates.Fold(p.CrouchLegs, crouch, out _, out _, out float drop);

                Assert.AreEqual(0f, ro, "sin Sacudida no se ladea");
                Assert.AreEqual(yo, yw, 1e-4f, "el rumbo es el de la caminata");
                Assert.AreEqual(po.x, pw.x, 1e-4f, "sigue andando");
                Assert.AreEqual(po.z, pw.z, 1e-4f, "sigue andando");
                Assert.AreEqual(po.y - drop + bounce, pw.y, 1e-4f, "baja lo que se agacha, más el temblor");
                Assert.AreEqual(roll, rw, 1e-5f);
                Assert.AreEqual(ColossusStatesTests.Angle(Quaternion.identity, with[(int)ColossusBone.Neck]),
                    ColossusStatesTests.Angle(Quaternion.identity, without[(int)ColossusBone.Neck]), 1e-3f,
                    "el cuello no cambia");
                if (crouch > 0.1f)
                    Assert.Greater(ColossusStatesTests.MaxAngle(with, without), 1f, "las patas se doblan");
            }
        }

        [Test]
        public void Climbable_LoQueVeElEscalador()
        {
            Assert.AreEqual(SurfaceShake.None, Climbable.ToSurface(ColossusShakeStage.None));
            Assert.AreEqual(SurfaceShake.Warning, Climbable.ToSurface(ColossusShakeStage.Telegraph));
            Assert.AreEqual(SurfaceShake.Shaking, Climbable.ToSurface(ColossusShakeStage.Shake));
            Assert.AreEqual(SurfaceShake.None, Climbable.ToSurface(ColossusShakeStage.Recovery), "enderezándose, nada");
        }

        // ---- Con el prefab ----

        [Test]
        public void Prefab_ElLimiteDejaUnaSacudidaQueSeVe()
        {
            ColossusWalkTests.WithColossus((body, cols) =>
            {
                ColossusShakeParams p = body.States.Shake;
                ColossusTuning t = body.Tuning;
                Debug.Log($"[ColossusShakeTests] Sacudida: aviso {p.TelegraphSeconds:F1} s, Sacudida {p.ShakeSeconds:F1} s, " +
                          $"levantarse {p.RecoverySeconds:F1} s; se agacha {p.Crouch:F2} m de {t.shakeCrouch:F2} " +
                          $"(flexión {p.CrouchLegs.FoldAngle:F1}°), tiembla {p.Tremble * 100f:F1} cm a " +
                          $"{p.TrembleFrequency:F1} Hz, se ladea {p.Roll:F2}° = {p.Sway * 100f:F0} cm de " +
                          $"{t.shakeSway * 100f:F0} a {p.RollReach:F1} m del eje ({p.SwayCycles} vaivenes)");
                Assert.GreaterOrEqual(p.TelegraphSeconds, ColossusShake.MinTelegraphSeconds);
                Assert.LessOrEqual(p.Crouch, t.shakeCrouch + 1e-3f);
                Assert.LessOrEqual(p.Sway, t.shakeSway + 1e-3f);
                Assert.LessOrEqual(p.Tremble, t.shakeTremble + 1e-6f);
                // Lo que pidió Joel (unos 1,5 m, ±35 cm y unos centímetros) recortado por el límite: tiene que verse.
                // El descenso del FBX se mide en GolemContactTests a la escala de juego.
                if (!body.TryGetComponent<ColossusClips>(out _))
                    Assert.GreaterOrEqual(p.Crouch, 1f, "se agacha al menos un metro");
                Assert.GreaterOrEqual(p.Sway, 0.25f, "se balancea al menos 25 cm");
                Assert.GreaterOrEqual(p.Tremble, 0.01f, "tiembla al menos un centímetro");
                Assert.Greater(p.RollReach, 5f, "el eje queda lejos de lo alto del coloso");
            });
        }

        [Test]
        public void Prefab_Sacudidas_NingunaEsquinaPasaDeSusTopesNiSaltaEnUnClienteConRetraso()
        {
            ColossusWalkTests.WithColossus((body, cols) =>
            {
                ColossusStates st = body.States;
                ColossusWalkParams w = st.Walk;
                MotionLimits l = body.Tuning.Limits;
                const double awakenAt = 5.0;
                double chaos = awakenAt + st.Lie.SwitchLeadSeconds + st.AwakenSeconds;
                double lap = ColossusWalk.LapSeconds(w, st.Circuit.Length);

                // Una Sacudida (F7) cada 12 s durante una vuelta: en la espera, arrancando, en crucero, en las curvas,
                // frenando y apoyando. La serie de la semilla nunca llega a tiempo de meterse entre ellas.
                var shakeAt = new List<double>();
                for (double t = chaos + 1.0; t < chaos + lap; t += 12.0) shakeAt.Add(t);
                ColossusStatesTests.Run run = ColossusStatesTests.Simulate(body, cols, awakenAt,
                    shakeAt[shakeAt.Count - 1] + 1.0, 0.15, shakeAt);
                string where = "Sacudidas durante una vuelta";
                Assert.AreEqual(ColossusPhase.Resolution, run.Final, where);
                Assert.GreaterOrEqual(run.Shakes, shakeAt.Count, $"{where}: todas las pedidas");

                // Fuera de las Sacudidas, los topes del ADR-006; dentro, los suyos (ADR-020).
                Assert.LessOrEqual(run.Speed, l.MaxLinearSpeed * 1.01f, $"{where}: velocidad {run.Speed:F2} m/s");
                Assert.LessOrEqual(run.Accel, l.MaxLinearAcceleration * 1.01f, $"{where}: aceleración {run.Accel:F2}");
                Assert.LessOrEqual(run.Turn, l.MaxAngularSpeed * 1.01f, $"{where}: giro {run.Turn:F2} °/s");
                Assert.LessOrEqual(run.TurnAccel, l.MaxAngularAcceleration * 1.01f,
                    $"{where}: aceleración angular {run.TurnAccel:F2} °/s²");
                float threshold = 2f * l.MaxLinearSpeed * (float)ColossusStatesTests.Dt + 0.01f;
                Assert.LessOrEqual(run.ClientStep, threshold, $"{where}: paso del cliente {run.ClientStep:F3} m");
                ColossusStatesTests.AssertShakeWithinLimits(st, run, where);

                MotionLimits sl = st.Shake.Limits;
                Debug.Log($"[ColossusShakeTests] {where} ({run.Shakes}): peor punto {run.ShakeSpeed:F2} de " +
                          $"{sl.MaxLinearSpeed:F1} m/s y {run.ShakeAccel:F2} de {sl.MaxLinearAcceleration:F1} m/s², giro " +
                          $"{run.ShakeTurn:F1} de {sl.MaxAngularSpeed:F0} °/s y {run.ShakeTurnAccel:F1} de " +
                          $"{sl.MaxAngularAcceleration:F0} °/s²; cliente, paso {run.ShakeClientStep * 100f:F1} cm. Fuera: " +
                          $"{run.Speed:F2} m/s, {run.Accel:F2} m/s², {run.Turn:F1} °/s");
            });
        }

        [Test]
        public void Prefab_QuienEntraTarde_VeLaMismaSacudida()
        {
            ColossusStatesTests.WithTwoColossi((host, late) =>
            {
                ColossusStates st = host.States;
                ColossusShakeParams p = st.Shake;
                double chaos = 5.0 + st.Lie.SwitchLeadSeconds + st.AwakenSeconds;
                List<(double at, ColossusState state)> published =
                    ColossusStatesTests.Timeline(st, 5.0, chaos + 120.0, new[] { chaos + 3.0 });
                double start = chaos + 3.0 + st.Lie.SwitchLeadSeconds;
                var checks = new List<double>
                {
                    start + 0.5 * p.TelegraphSeconds, start + p.TelegraphSeconds + 0.3 * p.ShakeSeconds,
                    start + p.TelegraphSeconds + 0.8 * p.ShakeSeconds, start + p.TotalSeconds - 0.5 * p.RecoverySeconds,
                };
                double end = checks[checks.Count - 1] + 1.0;
                int seen = 0;
                for (double t = 0.0; t <= end; t += ColossusStatesTests.Dt)
                {
                    ColossusState s = ColossusStatesTests.Latest(published, t);
                    host.ApplyPose(s, t);
                    if (checks.Count == 0 || t < checks[0]) continue;
                    checks.RemoveAt(0);
                    late.ApplyPose(s, t);
                    Assert.AreNotEqual(ColossusShakeStage.None, host.CurrentShake.Stage, $"{t:F1} s");
                    Assert.AreEqual(host.CurrentShake.Stage, late.CurrentShake.Stage, $"{t:F1} s");
                    for (int b = 0; b < ColossusSkeleton.Count; b++)
                    {
                        Transform x = host.Bone((ColossusBone)b), y = late.Bone((ColossusBone)b);
                        Assert.Less(Vector3.Distance(x.position, y.position), 1e-4f, $"{(ColossusBone)b} a {t:F1} s");
                        Assert.Less(ColossusStatesTests.Angle(x.rotation, y.rotation), 1e-3f, $"{(ColossusBone)b} a {t:F1} s");
                    }
                    seen++;
                }
                Assert.AreEqual(4, seen);
            });
        }

        [Test]
        public void Prefab_CadaClimbableDelColosoDaLaEtapa()
        {
            ColossusWalkTests.WithColossus((body, cols) =>
            {
                Climbable[] surfaces = body.GetComponentsInChildren<Climbable>(true);
                Assert.Greater(surfaces.Length, 0);
                ColossusStates st = body.States;
                ColossusShakeParams p = st.Shake;
                ColossusState c = ColossusStatesTests.Chaos(st, 5.0);
                double start = c.ShakeTime;
                foreach ((double t, SurfaceShake expected) in new[]
                         {
                             (start - 1.0, SurfaceShake.None),
                             (start + 0.5 * p.TelegraphSeconds, SurfaceShake.Warning),
                             (start + p.TelegraphSeconds + 0.5 * p.ShakeSeconds, SurfaceShake.Shaking),
                             (start + p.TotalSeconds - 0.5 * p.RecoverySeconds, SurfaceShake.None),
                             (start + p.TotalSeconds + 1.0, SurfaceShake.None),
                         })
                {
                    body.ApplyPose(c, t);
                    foreach (Climbable surface in surfaces)
                        Assert.AreEqual(expected, surface.Shake, $"{surface.name} a {t - start:F1} s del aviso");
                }
            });
        }
    }
}
