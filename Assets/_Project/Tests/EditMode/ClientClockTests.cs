using System;
using ANDES.Player;
using NUnit.Framework;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>
    /// Issue #57: la hora del servidor en un cliente, con la clase de NGO tal cual. Por Relay, un mensaje de hora que
    /// llegaba más de 0,2 s tarde la hacía saltar, y con ella el coloso y los compañeros (corrida del 14 nov 2026: 47
    /// saltos en 4 min, de 0,15 a 1,05 s). Con <see cref="ReplicationTuning.ApplyClock"/> se corrige poco a poco.
    /// </summary>
    public class ClientClockTests
    {
        const double Dt = 1.0 / 60.0;
        const double Rtt = 0.18;
        const double OneWay = Rtt / 2.0;

        /// <summary>
        /// Un cliente de NGO: avanza frame a frame como <c>NetworkTimeSystem.UpdateTime</c> y recibe un mensaje de hora
        /// por segundo (<c>TimeSyncMessage</c>).
        /// </summary>
        sealed class Client
        {
            public readonly NetworkTimeSystem Time = new(1.0 / 30.0);
            public double MinStep = double.MaxValue;
            public double MaxStep = double.MinValue;
            double real;     // reloj de esta máquina
            double lastSent; // hora del último mensaje, avanzada frame a frame como hace NGO

            // La hora real del servidor va 100 s por delante del reloj de esta máquina.
            static double ServerAt(double real) => real + 100.0;

            public Client()
            {
                lastSent = ServerAt(0.0) - OneWay;
                Time.Reset(lastSent, Rtt); // como ConnectionApprovedMessage: el ajuste inicial, de golpe
            }

            /// <summary>Hora del servidor de este cliente menos la real: constante si el reloj va bien.</summary>
            public double Offset => Time.ServerTime - ServerAt(real);

            /// <summary>Un segundo de juego; al empezarlo llega un mensaje de hora que tardó <paramref name="delay"/> s.</summary>
            public void Second(double delay)
            {
                lastSent = ServerAt(real) - delay;
                Time.Sync(lastSent, Rtt);
                for (int i = 0; i < 60; i++) Frame();
            }

            void Frame()
            {
                double before = Time.ServerTime;
                real += Dt;
                Time.Advance(Dt);
                lastSent += Dt;
                Time.Sync(lastSent, Rtt);
                double step = Time.ServerTime - before;
                MinStep = Math.Min(MinStep, step);
                MaxStep = Math.Max(MaxStep, step);
            }
        }

        static void WithTuning(Action<ReplicationTuning> test)
        {
            var tuning = ScriptableObject.CreateInstance<ReplicationTuning>();
            try
            {
                test(tuning);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tuning);
            }
        }

        [Test]
        public void DeFabrica_UnMensajeTardioHaceSaltarLaHora()
        {
            // Lo que pasaba en la corrida por Relay: un mensaje 0,3 s tarde echa la hora atrás y el siguiente, adelante.
            var client = new Client();
            client.Second(OneWay);
            client.Second(OneWay + 0.3);
            client.Second(OneWay);

            Assert.Less(client.MinStep, -0.2, "la hora debería saltar atrás con el mensaje tardío");
            Assert.Greater(client.MaxStep, 0.25, "y adelante con el siguiente a tiempo");
        }

        [Test]
        public void ConElAjuste_UnMensajeTardioNoHaceSaltarLaHora()
        {
            WithTuning(tuning =>
            {
                var client = new Client();
                tuning.ApplyClock(client.Time);
                client.Second(OneWay);
                double before = client.Offset;

                // El peor pico medido (1,05 s) y uno típico (0,27 s), cada uno seguido de mensajes a tiempo.
                client.Second(OneWay + 1.05);
                client.Second(OneWay);
                client.Second(OneWay + 0.27);
                client.Second(OneWay);

                // Cada frame avanza un frame, como mucho un 1 % más rápido o más lento.
                double ratio = tuning.clockAdjustmentRatio;
                Assert.GreaterOrEqual(client.MinStep, Dt * (1.0 - ratio) - 1e-9);
                Assert.LessOrEqual(client.MaxStep, Dt * (1.0 + ratio) + 1e-9);
                // Y cada mensaje tardío movió la hora como mucho un segundo al 1 %: 10 ms.
                Assert.AreEqual(before, client.Offset, 2.0 * ratio + 1e-6);
            });
        }

        [Test]
        public void ConElAjuste_UnCambioDuraderoSeCorrigePocoAPoco()
        {
            WithTuning(tuning =>
            {
                // La ruta de red cambia y los mensajes pasan a tardar 0,5 s más, para siempre.
                var client = new Client();
                tuning.ApplyClock(client.Time);
                client.Second(OneWay);
                double before = client.Offset;
                for (int s = 0; s < 10; s++) client.Second(OneWay + 0.5);

                // Sin saltos: 10 s al 1 % son 0,1 s de los 0,5 que faltan (los 0,4 restantes, en 40 s más).
                Assert.GreaterOrEqual(client.MinStep, Dt * (1.0 - tuning.clockAdjustmentRatio) - 1e-9);
                Assert.AreEqual(before - 10.0 * tuning.clockAdjustmentRatio, client.Offset, 0.005);
            });
        }

        [Test]
        public void ConElAjuste_UnDesfaseEnormeSeCorrigeDeGolpe()
        {
            WithTuning(tuning =>
            {
                var client = new Client();
                tuning.ApplyClock(client.Time);
                client.Second(OneWay);
                client.Second(OneWay + tuning.clockHardResetSeconds + 1.0);

                Assert.Less(client.MinStep, -tuning.clockHardResetSeconds, "por encima del umbral, de golpe como antes");
            });
        }
    }
}
