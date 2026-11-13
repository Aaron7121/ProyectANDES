using System;
using System.Collections.Generic;
using ANDES.Player;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>
    /// S2-4 (issue #56): búfer de interpolación y reloj de reproducción de los compañeros. La línea base del 12 nov 2026
    /// mostró la copia congelada unos 40 ms y luego saltando hasta 1,5 m cuando el búfer se quedaba sin muestras.
    /// </summary>
    public class PoseBufferTests
    {
        const double Send = 1.0 / 30.0;
        const double IdleGap = 2.0 * Send;

        static PoseSample At(double time, float x) => new(time, new Vector3(x, 0f, 0f), Quaternion.identity);

        [Test]
        public void Interpola_EntreLasDosMuestras()
        {
            var buffer = new PoseBuffer();
            buffer.Add(At(1.0, 0f), Send, IdleGap);
            buffer.Add(At(1.02, 2f), Send, IdleGap);
            buffer.Sample(1.01, out Vector3 p, out _);
            Assert.AreEqual(1f, p.x, 1e-4f);
        }

        [Test]
        public void FueraDelBufer_EsperaEnLosExtremos()
        {
            var buffer = new PoseBuffer();
            buffer.Add(At(1.0, 0f), Send, IdleGap);
            buffer.Add(At(1.02, 2f), Send, IdleGap);
            buffer.Sample(0.5, out Vector3 before, out _);
            buffer.Sample(9.0, out Vector3 after, out _);
            Assert.AreEqual(0f, before.x);
            Assert.AreEqual(2f, after.x, "después de la última muestra se espera, no se extrapola");
        }

        [Test]
        public void FueraDeOrden_SeIgnora()
        {
            var buffer = new PoseBuffer();
            buffer.Add(At(1.0, 0f), Send, IdleGap);
            Assert.IsFalse(buffer.Add(At(0.9, 5f), Send, IdleGap));
            Assert.IsFalse(buffer.Add(At(1.0, 5f), Send, IdleGap));
            Assert.AreEqual(1, buffer.Count);
        }

        [Test]
        public void TrasUnRatoQuieto_SigueQuietoHastaUnEnvioAntes()
        {
            // El dueño quieto en x = 0 desde 1,0 (no envía) y a los 3 s aparece en x = 0,05.
            var buffer = new PoseBuffer();
            buffer.Add(At(1.0, 0f), Send, IdleGap);
            buffer.Add(At(4.0, 0.05f), Send, IdleGap);
            Assert.AreEqual(3, buffer.Count);
            buffer.Sample(3.9, out Vector3 still, out _);
            Assert.AreEqual(0f, still.x, "durante el hueco sigue donde estaba");
            buffer.Sample(4.0 - Send / 2, out Vector3 half, out _);
            Assert.AreEqual(0.025f, half.x, 1e-4f, "recorre el tramo en un envío");
        }

        [Test]
        public void EnviosSeguidos_NoMetenEspera()
        {
            var buffer = new PoseBuffer();
            buffer.Add(At(1.0, 0f), Send, IdleGap);
            buffer.Add(At(1.0 + Send * 1.5, 0.05f), Send, IdleGap); // con fluctuación, pero sin hueco
            Assert.AreEqual(2, buffer.Count);
        }

        [Test]
        public void SaltarLoQuieto_HastaQueEmpiezaElMovimiento()
        {
            var buffer = new PoseBuffer();
            buffer.Add(At(1.0, 0f), Send, IdleGap);
            buffer.Add(At(4.0, 0.05f), Send, IdleGap); // espera en 4 − 1/30
            Assert.AreEqual(4.0 - Send, buffer.SkipStill(1.2, 10.0), 1e-9);
            Assert.AreEqual(2.0, buffer.SkipStill(1.2, 2.0), 1e-9, "sin pasar del límite");
            Assert.AreEqual(3.98, buffer.SkipStill(3.98, 10.0), 1e-9, "en el tramo que se mueve no salta");
        }

        [Test]
        public void Descartar_GuardaLaMuestraAnterior()
        {
            var buffer = new PoseBuffer();
            for (int i = 0; i < 10; i++) buffer.Add(At(i * Send, i), Send, IdleGap);
            buffer.DropBefore(5.5 * Send);
            Assert.AreEqual(5 * Send, buffer[0].Time, 1e-9);
            buffer.Sample(5.5 * Send, out Vector3 p, out _);
            Assert.AreEqual(5.5f, p.x, 1e-4f);
        }

        // Una pose en una base que no es el mundo (la referencia basta: el búfer no la usa para convertir).
        static PoseSample OnBase(double time, float x, Transform frame, ClimberState state) =>
            new(time, new Vector3(x, 0f, 0f), Quaternion.identity, frame, onWorld: false, state);

        [Test]
        public void EstadoYBase_LleganConLaPose()
        {
            // Cae en mundo y a 1,03 ya está de pie sobre la losa: hasta llegar ahí, la copia sigue cayendo en mundo.
            var losa = new GameObject("Losa").transform;
            try
            {
                var buffer = new PoseBuffer();
                buffer.Add(new PoseSample(1.0, Vector3.zero, Quaternion.identity, null, true, ClimberState.Fall), Send,
                           IdleGap);
                buffer.Add(OnBase(1.03, 1f, losa, ClimberState.Rest), Send, IdleGap);

                Assert.IsTrue(buffer.Segment(1.01, out PoseSample from, out PoseSample to, out float t));
                Assert.AreEqual(ClimberState.Fall, from.State);
                Assert.IsTrue(from.OnWorld);
                Assert.AreSame(losa, to.Frame);
                Assert.IsFalse(PoseSample.SameBase(from, to), "el tramo cruza de una base a otra");
                Assert.AreEqual(1f / 3f, t, 1e-4f);

                buffer.Segment(1.05, out from, out to, out _);
                Assert.AreEqual(ClimberState.Rest, from.State, "al llegar, ya de pie");
                Assert.AreSame(losa, from.Frame);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(losa.gameObject);
            }
        }

        [Test]
        public void MismaPoseEnOtraBase_NoEsUnTramoQuieto()
        {
            var losa = new GameObject("Losa").transform;
            try
            {
                var buffer = new PoseBuffer();
                buffer.Add(At(1.0, 0f), Send, IdleGap);
                buffer.Add(OnBase(1.03, 0f, losa, ClimberState.Rest), Send, IdleGap);
                Assert.AreEqual(1.01, buffer.SkipStill(1.01, 10.0), 1e-9, "el paso de base no se salta");
                Assert.IsFalse(PoseSample.SameBase(buffer[0], buffer[1]));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(losa.gameObject);
            }
        }

        [Test]
        public void TrasUnRatoQuieto_LaEsperaConservaBaseYEstado()
        {
            var pared = new GameObject("Pared").transform;
            try
            {
                var buffer = new PoseBuffer();
                buffer.Add(OnBase(1.0, 0f, pared, ClimberState.Climb), Send, IdleGap);
                buffer.Add(OnBase(4.0, 0.05f, pared, ClimberState.Climb), Send, IdleGap);
                Assert.AreEqual(3, buffer.Count);
                Assert.AreSame(pared, buffer[1].Frame);
                Assert.AreEqual(ClimberState.Climb, buffer[1].State);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(pared.gameObject);
            }
        }

        [Test]
        public void Lleno_DescartaLoMasViejo()
        {
            var buffer = new PoseBuffer(4);
            for (int i = 0; i < 10; i++) buffer.Add(At(i * Send, i), Send, IdleGap);
            Assert.AreEqual(4, buffer.Count);
            Assert.AreEqual(6 * Send, buffer[0].Time, 1e-9);
        }
    }

    /// <summary>S2-4 (issue #56): el reloj de reproducción nunca pasa de lo recibido y alcanza sin tirones.</summary>
    public class PlaybackClockTests
    {
        static PlaybackRates Rates() => new() { MaxRate = 1.25f, MinRate = 0.75f, CatchUpSeconds = 0.5f, MaxBehindSeconds = 0.5f };

        [Test]
        public void NuncaPasaDeLoRecibido()
        {
            var clock = new PlaybackClock();
            clock.Reset(1.0);
            double t = clock.Advance(1.0, 5.0, 1.2, Rates());
            Assert.AreEqual(1.2, t, 1e-9);
        }

        [Test]
        public void PorDetras_AlcanzaComoMuchoAlMaximo()
        {
            var clock = new PlaybackClock();
            clock.Reset(1.0);
            double t = clock.Advance(0.1, 1.3, 9.0, Rates()); // 0,3 s por detrás
            Assert.AreEqual(1.0 + 0.1 * 1.25, t, 1e-9);
        }

        [Test]
        public void PorDelante_Frena()
        {
            var clock = new PlaybackClock();
            clock.Reset(2.0);
            double t = clock.Advance(0.1, 1.5, 9.0, Rates());
            Assert.AreEqual(2.0 + 0.1 * 0.75, t, 1e-9);
        }

        [Test]
        public void MuyAtras_Salta()
        {
            var clock = new PlaybackClock();
            clock.Reset(1.0);
            double t = clock.Advance(0.0, 3.0, 9.0, Rates());
            Assert.AreEqual(2.5, t, 1e-9);
        }

        [Test]
        public void NoVaHaciaAtras()
        {
            var clock = new PlaybackClock();
            clock.Reset(2.0);
            Assert.AreEqual(2.0, clock.Advance(0.1, 2.5, 1.0, Rates()), 1e-9, "aunque lo recibido sea anterior");
        }

        [Test]
        public void Retraso_MediaMovil()
        {
            var lag = new LagEstimator();
            Assert.IsFalse(lag.HasValue);
            lag.Observe(0.1, 0.1f);
            Assert.AreEqual(0.1, lag.Seconds, 1e-9);
            lag.Observe(0.2, 0.1f);
            Assert.AreEqual(0.11, lag.Seconds, 1e-9);
        }
    }

    /// <summary>
    /// S2-4 (issue #56): el compañero, tal como lo vería un observador a 200 fps, con el dueño trepando a 1,5 m/s, envíos a
    /// 30 Hz con fluctuación, un rato quieto y un atasco de red de 120 ms. Con el criterio del hito, ningún frame puede
    /// moverse más del doble de lo que el dueño puede (2 × 1,5 m/s) más 1 mm.
    /// </summary>
    public class ReplicationSimulationTests
    {
        const double Tick = 1.0 / 30.0;
        const double ClimbSpeed = 1.5;
        const double IdleFrom = 2.0, IdleTo = 3.0;     // el dueño se para (no envía)
        const double StallFrom = 4.0, StallTo = 4.12;  // no llega nada

        static double OwnerX(double t)
        {
            if (t < IdleFrom) return ClimbSpeed * t;
            if (t < IdleTo) return ClimbSpeed * IdleFrom;
            return ClimbSpeed * (IdleFrom + t - IdleTo);
        }

        [TestCase(0.0)]
        [TestCase(0.05)]
        [TestCase(0.075)]
        public void SinTirones(double oneWayLatency)
        {
            var random = new System.Random(56);
            var tuning = ScriptableObject.CreateInstance<ReplicationTuning>();
            try
            {
                // Envíos: en cada tick, la última pose del dueño (producida dentro del tick); quieto, no envía.
                var sends = new List<(double produced, double arrives, float x)>();
                double lastArrival = 0.0;
                float lastSent = float.NaN;
                for (double tick = Tick; tick < 6.0; tick += Tick)
                {
                    double produced = tick - random.NextDouble() / 60.0;
                    float x = (float)OwnerX(produced);
                    if (x == lastSent) continue;
                    lastSent = x;
                    double arrives = produced + oneWayLatency + random.NextDouble() * 0.03;
                    if (arrives >= StallFrom && arrives < StallTo) arrives = StallTo; // atasco
                    arrives = Math.Max(arrives, lastArrival);                         // fiable y en orden
                    lastArrival = arrives;
                    sends.Add((produced, arrives, x));
                }

                var buffer = new PoseBuffer();
                var clock = new PlaybackClock();
                var lag = new LagEstimator();
                int next = 0;
                double worst = 0.0;
                float previous = float.NaN;
                const double Dt = 1.0 / 200.0;
                for (double now = 0.0; now < 6.0; now += Dt)
                {
                    while (next < sends.Count && sends[next].arrives <= now)
                    {
                        var (produced, _, x) = sends[next++];
                        lag.Observe(now - produced, tuning.lagSmoothing);
                        bool first = buffer.Count == 0;
                        buffer.Add(new PoseSample(produced, new Vector3(x, 0f, 0f), Quaternion.identity), Tick,
                                   Tick * tuning.idleGapSends);
                        if (first) clock.Reset(produced);
                    }
                    if (buffer.Count == 0) continue;

                    double target = now - lag.Seconds - tuning.interpolationMargin;
                    clock.SkipTo(buffer.SkipStill(clock.Time, target));
                    double render = clock.Advance(Dt, target, buffer.NewestTime, tuning.Rates);
                    buffer.Sample(render, out Vector3 p, out _);
                    buffer.DropBefore(render);

                    if (!float.IsNaN(previous))
                    {
                        double ratio = Math.Abs(p.x - previous) / (2.0 * ClimbSpeed * Dt + 0.001);
                        worst = Math.Max(worst, ratio);
                    }
                    previous = p.x;
                }

                Assert.Less(worst, 1.0, $"peor frame {worst:0.00} veces el umbral de tirón");
                Assert.That(previous, Is.InRange(OwnerX(6.0 - 0.4), OwnerX(6.0)), "la copia va como mucho 0,4 s por detrás");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tuning);
            }
        }
    }
}
