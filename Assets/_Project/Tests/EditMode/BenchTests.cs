using System.Collections.Generic;
using ANDES.Bench;
using ANDES.Player;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>
    /// S2-2 (issue #55): el criterio del hito del S2 tal como lo aplica el banco de medición. Tirón = frame en que el
    /// compañero, en el espacio de su base, se mueve más del doble de lo que el dueño puede moverse en ese estado.
    /// </summary>
    public class JerkMeterTests
    {
        static FrameSample Climbing(float displacement, bool remote = true, float sourceSpeed = 0f, bool stall = false) =>
            new()
            {
                Displacement = displacement, Dt = 1f / 60f, SpeedLimit = 1.5f, Remote = remote,
                SourceSpeed = sourceSpeed, Stall = stall,
            };

        [Test]
        public void Umbral_EsElDobleDeLoQuePuedeMoverseMasUnMilimetro()
        {
            // Trepar a 1,5 m/s en un frame de 1/60 s: 2,5 cm; el doble, 5 cm, más 1 mm.
            Assert.AreEqual(0.051f, JerkMeter.Threshold(1.5f, 1f / 60f), 1e-5f);
        }

        [Test]
        public void MoverseAlDoble_NoEsTiron()
        {
            Assert.AreEqual(JerkCause.None, JerkMeter.Classify(Climbing(0.05f)));
        }

        [Test]
        public void CopiaRemota_DuenoSuave_EsRed()
        {
            Assert.AreEqual(JerkCause.Network, JerkMeter.Classify(Climbing(0.2f, sourceSpeed: 1.5f)));
        }

        [Test]
        public void CopiaRemota_ElSaltoVeniaDelDueno_EsDueno()
        {
            // El dueño se colocó de golpe al agarrarse: sus propios datos van a 40 m/s.
            Assert.AreEqual(JerkCause.Owner, JerkMeter.Classify(Climbing(0.2f, sourceSpeed: 40f)));
        }

        [Test]
        public void CopiaRemota_AtascoLocal_EsOtra()
        {
            Assert.AreEqual(JerkCause.Other, JerkMeter.Classify(Climbing(0.2f, stall: true)));
        }

        [Test]
        public void EscaladorPropio_EsPropio()
        {
            Assert.AreEqual(JerkCause.Own, JerkMeter.Classify(Climbing(0.2f, remote: false)));
        }

        [Test]
        public void SinTiempo_NoEsTiron()
        {
            FrameSample s = Climbing(1f);
            s.Dt = 0f;
            Assert.AreEqual(JerkCause.None, JerkMeter.Classify(s));
        }

        [Test]
        public void Atasco_FrameLargoFrenteAlTipico()
        {
            Assert.IsFalse(JerkMeter.IsStall(0.05f, 1f / 60f)); // 3× el típico, pero por debajo de 0,1 s
            Assert.IsTrue(JerkMeter.IsStall(0.12f, 1f / 60f));
            Assert.IsFalse(JerkMeter.IsStall(0.12f, 0.05f));   // a 20 fps, 120 ms no es raro
        }

        [Test]
        public void Topes_SalenDeLosAjustesPorEstado()
        {
            var movement = ScriptableObject.CreateInstance<MovementTuning>();
            var climb = ScriptableObject.CreateInstance<ClimbTuning>();
            try
            {
                SpeedLimits limits = SpeedLimits.From(movement, climb);
                Assert.AreEqual(climb.climbSpeed, limits.For(ClimberState.Climb));
                Assert.AreEqual(climb.wallJumpSpeed, limits.For(ClimberState.WallJump));
                Assert.GreaterOrEqual(limits.For(ClimberState.Walk), movement.sprintSpeed);
                Assert.AreEqual(limits.For(ClimberState.Walk), limits.For(ClimberState.Rest));
                Assert.GreaterOrEqual(limits.For(ClimberState.Fall), movement.maxFallSpeed);
                // En un cambio de estado vale el mayor.
                Assert.AreEqual(limits.For(ClimberState.WallJump),
                                limits.For(ClimberState.Climb, ClimberState.WallJump));
            }
            finally
            {
                Object.DestroyImmediate(movement);
                Object.DestroyImmediate(climb);
            }
        }
    }

    /// <summary>S2-2 (issue #55): los datos del dueño que llegan al observador.</summary>
    public class SourceTrackTests
    {
        [Test]
        public void VelocidadMaxima_EnLaVentana()
        {
            var track = new SourceTrack();
            track.Add(1.0, Vector3.zero, 1);
            track.Add(1.1, new Vector3(0.1f, 0f, 0f), 1);  // 1 m/s
            track.Add(1.2, new Vector3(0.6f, 0f, 0f), 1);  // 5 m/s
            track.Add(1.3, new Vector3(0.7f, 0f, 0f), 1);  // 1 m/s
            Assert.AreEqual(1f, track.MaxSpeed(1.0, 1.05), 1e-3f);
            Assert.AreEqual(5f, track.MaxSpeed(1.0, 1.25), 1e-3f);
            Assert.AreEqual(5f, track.MaxSpeed(1.15, 1.16), 1e-3f);
            Assert.AreEqual(1f, track.MaxSpeed(1.25, 2.0), 1e-3f);
        }

        [Test]
        public void CambioDeEpoca_NoCuentaComoVelocidad()
        {
            // Cambió la base: la pose salta de espacio, no se movió.
            var track = new SourceTrack();
            track.Add(1.0, Vector3.zero, 1);
            track.Add(1.1, new Vector3(30f, 0f, 0f), 2);
            Assert.AreEqual(0f, track.MaxSpeed(0.0, 2.0));
        }

        [Test]
        public void FueraDeOrden_SeIgnora()
        {
            var track = new SourceTrack();
            track.Add(1.0, Vector3.zero, 1);
            track.Add(1.1, new Vector3(0.1f, 0f, 0f), 1);
            track.Add(1.05, new Vector3(50f, 0f, 0f), 1);
            Assert.AreEqual(2, track.Count);
            Assert.AreEqual(1f, track.MaxSpeed(0.0, 2.0), 1e-3f);
        }

        [Test]
        public void Lleno_GuardaLoMasReciente()
        {
            var track = new SourceTrack(4);
            for (int i = 0; i < 10; i++) track.Add(i, new Vector3(i, 0f, 0f), 1);
            Assert.AreEqual(4, track.Count);
            Assert.AreEqual(1f, track.MaxSpeed(7.5, 9.0), 1e-3f);
            Assert.AreEqual(0f, track.MaxSpeed(0.0, 2.0)); // lo antiguo ya no está
        }

        [Test]
        public void Vacio_DaCero()
        {
            Assert.AreEqual(0f, new SourceTrack().MaxSpeed(0.0, 10.0));
        }
    }

    /// <summary>S2-2 (issue #55): configuración por línea de comandos.</summary>
    public class BenchArgsTests
    {
        [Test]
        public void SinBandera_NoMide()
        {
            Assert.IsFalse(BenchArgs.Parse(new[] { "ANDES-Bench.exe", "-andes-role", "client" }).enabled);
        }

        [Test]
        public void LeeTodo()
        {
            BenchArgs a = BenchArgs.Parse(new[]
            {
                "x.exe", "-andes-bench", "-andes-role", "client", "-andes-latency", "150", "-andes-bot", "climb",
                "-andes-duration", "90.5", "-andes-players", "3", "-andes-out", @"C:\runs\a b", "-andes-still",
                "-andes-port", "7800", "-andes-fps", "30", "-andes-run", "r1", "-andes-warmup", "5",
            });
            Assert.IsTrue(a.enabled);
            Assert.IsFalse(a.host);
            Assert.AreEqual(150, a.latencyMs);
            Assert.AreEqual(BotPattern.Climb, a.bot);
            Assert.AreEqual(90.5f, a.duration);
            Assert.AreEqual(3, a.players);
            Assert.AreEqual(@"C:\runs\a b", a.outDir);
            Assert.IsTrue(a.still);
            Assert.AreEqual(7800, a.port);
            Assert.AreEqual(30, a.fps);
            Assert.AreEqual("r1", a.run);
            Assert.AreEqual(5f, a.warmup);
        }

        [Test]
        public void ValoresRaros_UsanLosDeSiempre()
        {
            BenchArgs a = BenchArgs.Parse(new[] { "-andes-bench", "-andes-latency", "mucho", "-andes-bot", "volar",
                                                  "-andes-players", "9" });
            Assert.AreEqual(100, a.latencyMs);
            Assert.AreEqual(BotPattern.Mix, a.bot);
            Assert.AreEqual(4, a.players);
            Assert.IsTrue(a.host);
        }

        [Test]
        public void Mezcla_UnPatronPorJugador()
        {
            Assert.AreEqual(BotPattern.Hang, BenchBot.Resolve(BotPattern.Mix, 0));
            Assert.AreEqual(BotPattern.Climb, BenchBot.Resolve(BotPattern.Mix, 1));
            Assert.AreEqual(BotPattern.Jump, BenchBot.Resolve(BotPattern.Mix, 2));
            Assert.AreEqual(BotPattern.Walk, BenchBot.Resolve(BotPattern.Mix, 3));
            Assert.AreEqual(BotPattern.Climb, BenchBot.Resolve(BotPattern.Climb, 0));
        }
    }

    /// <summary>S2-2 (issue #55): el veredicto de una corrida contra el criterio del hito.</summary>
    public class BenchReportTests
    {
        // 4 instancias que se ven entre sí 2 minutos, cada par con los tirones de red indicados.
        static List<InstanceSummary> Run(int networkJerksPerPair, int gripLossesObserved = 0, int ownNetworkLosses = 0)
        {
            var list = new List<InstanceSummary>();
            for (int observer = 0; observer < 4; observer++)
            {
                var s = new InstanceSummary { run = "prueba", role = observer == 0 ? "host" : "client", clientId = observer,
                                              latencyMs = 100, windowSeconds = 120f };
                for (int target = 0; target < 4; target++)
                {
                    s.pairs.Add(new PairSummary
                    {
                        target = target, remote = target != observer, seconds = 120f,
                        jerksNetwork = target != observer ? networkJerksPerPair : 0,
                        gripLossesObserved = target != observer && observer == 1 && target == 2 ? gripLossesObserved : 0,
                    });
                }
                if (observer == 3) s.ownGripLossesNetwork = ownNetworkLosses;
                list.Add(s);
            }
            return list;
        }

        [Test]
        public void UnTironPorMinuto_Pasa()
        {
            Assert.AreEqual(BenchVerdict.Pass, BenchReport.Evaluate(Run(2), 4)); // 2 en 2 min = 1/min
        }

        [Test]
        public void MasDeUnoPorMinuto_NoPasa()
        {
            Assert.AreEqual(BenchVerdict.Fail, BenchReport.Evaluate(Run(3), 4));
        }

        [Test]
        public void UnAgarrePerdidoVisto_NoPasa()
        {
            Assert.AreEqual(BenchVerdict.Fail, BenchReport.Evaluate(Run(0, gripLossesObserved: 1), 4));
        }

        [Test]
        public void UnAgarrePerdidoPropioPorRed_NoPasa()
        {
            Assert.AreEqual(BenchVerdict.Fail, BenchReport.Evaluate(Run(0, ownNetworkLosses: 1), 4));
        }

        [Test]
        public void FaltaUnaInstancia_Incompleta()
        {
            List<InstanceSummary> run = Run(0);
            run.RemoveAt(3);
            Assert.AreEqual(BenchVerdict.Incomplete, BenchReport.Evaluate(run, 4));
        }

        [Test]
        public void UnCompaneroSinVer_Incompleta()
        {
            List<InstanceSummary> run = Run(0);
            run[2].pairs.RemoveAll(p => p.target == 0);
            Assert.AreEqual(BenchVerdict.Incomplete, BenchReport.Evaluate(run, 4));
        }

        [Test]
        public void Informe_DiceElResultadoYCadaPar()
        {
            string md = BenchReport.ToMarkdown(Run(3), 4);
            StringAssert.Contains("NO PASA", md);
            StringAssert.Contains("| J1 | J0 (anfitrión) |", md);
            StringAssert.Contains("1.5", md); // 3 tirones en 2 min
        }

        [Test]
        public void Percentil_RangoMasCercano()
        {
            var values = new List<float> { 5f, 1f, 4f, 2f, 3f };
            Assert.AreEqual(5f, BenchStats.Percentile(values, 0.99f));
            Assert.AreEqual(3f, BenchStats.Percentile(values, 0.5f));
            Assert.AreEqual(3f, BenchStats.Mean(values));
            Assert.AreEqual(0f, BenchStats.Percentile(new List<float>(), 0.5f));
        }
    }

    /// <summary>S2-2 (issue #55): qué cuenta como agarre perdido en el dueño (decidido por Joel el 12 nov 2026).</summary>
    public class GripLossTests
    {
        static ClimberSignals Signals(bool anchorValid) => new() { AnchorValid = anchorValid, GripHeld = true };

        [Test]
        public void SuperficieInvalida_EsAgarrePerdido()
        {
            Assert.IsTrue(ClimberTransitions.IsGripLoss(ClimberState.Climb, ClimberState.Fall, Signals(false)));
            Assert.IsTrue(ClimberTransitions.IsGripLoss(ClimberState.WallJump, ClimberState.Fall, Signals(false)));
        }

        [Test]
        public void SoltarOSaltar_NoEsAgarrePerdido()
        {
            // Con la superficie válida, caer es soltarse, agotarse o saltar: lo pidió el jugador o su aliento.
            Assert.IsFalse(ClimberTransitions.IsGripLoss(ClimberState.Climb, ClimberState.Fall, Signals(true)));
        }

        [Test]
        public void SinEstarAgarrado_NoEsAgarrePerdido()
        {
            Assert.IsFalse(ClimberTransitions.IsGripLoss(ClimberState.Walk, ClimberState.Fall, Signals(false)));
            Assert.IsFalse(ClimberTransitions.IsGripLoss(ClimberState.Climb, ClimberState.Walk, Signals(false)));
        }
    }
}
