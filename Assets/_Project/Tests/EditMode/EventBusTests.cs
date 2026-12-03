using System;
using System.Collections.Generic;
using ANDES.Core;
using NUnit.Framework;

namespace ANDES.Tests
{
    /// <summary>
    /// El bus de eventos de Core (ADR-025): entrega local, por tipo, sin duplicados, tolerante a que un suscriptor falle o
    /// se borre mientras se reparte.
    /// </summary>
    public class EventBusTests
    {
        struct Ping
        {
            public int Value;
        }

        struct Pong
        {
        }

        [SetUp]
        public void SetUp() => EventBus.Clear();

        [TearDown]
        public void TearDown() => EventBus.Clear();

        [Test]
        public void Publicar_LlegaATodosLosSuscritos()
        {
            var got = new List<int>();
            Action<Ping> a = e => got.Add(e.Value);
            Action<Ping> b = e => got.Add(e.Value * 10);
            EventBus.Subscribe(a);
            EventBus.Subscribe(b);
            EventBus.Publish(new Ping { Value = 2 });
            Assert.AreEqual(2, got.Count);
            Assert.IsTrue(got.Contains(2) && got.Contains(20));
        }

        [Test]
        public void ElTipoEsLaClave_UnEventoNoLlegaALosDeOtroTipo()
        {
            int pings = 0, pongs = 0;
            EventBus.Subscribe<Ping>(_ => pings++);
            EventBus.Subscribe<Pong>(_ => pongs++);
            EventBus.Publish(new Pong());
            Assert.AreEqual(0, pings);
            Assert.AreEqual(1, pongs);
        }

        [Test]
        public void SuscribirseDosVeces_NoDuplica()
        {
            int calls = 0;
            Action<Ping> h = _ => calls++;
            EventBus.Subscribe(h);
            EventBus.Subscribe(h);
            EventBus.Publish(new Ping());
            Assert.AreEqual(1, calls);
            Assert.AreEqual(1, EventBus.SubscriberCount<Ping>());
        }

        [Test]
        public void Borrarse_DejaDeRecibir()
        {
            int calls = 0;
            Action<Ping> h = _ => calls++;
            EventBus.Subscribe(h);
            EventBus.Unsubscribe(h);
            EventBus.Unsubscribe(h); // sin suscripción no hace nada
            EventBus.Publish(new Ping());
            Assert.AreEqual(0, calls);
        }

        [Test]
        public void BorrarseMientrasSeReparte_ValeDesdeElSiguiente()
        {
            int first = 0, second = 0;
            Action<Ping> b = _ => second++;
            Action<Ping> a = null;
            a = _ =>
            {
                first++;
                EventBus.Unsubscribe(b);
                EventBus.Unsubscribe(a);
            };
            EventBus.Subscribe(a);
            EventBus.Subscribe(b);
            EventBus.Publish(new Ping());
            Assert.AreEqual(1, first);
            Assert.AreEqual(1, second); // este reparto ya tenía a b
            EventBus.Publish(new Ping());
            Assert.AreEqual(1, first);
            Assert.AreEqual(1, second);
        }

        [Test]
        public void Clear_BorraTodasLasSuscripciones()
        {
            EventBus.Subscribe<Ping>(_ => { });
            EventBus.Subscribe<Pong>(_ => { });
            EventBus.Clear();
            Assert.AreEqual(0, EventBus.SubscriberCount<Ping>());
            Assert.AreEqual(0, EventBus.SubscriberCount<Pong>());
        }

        [Test]
        public void EventosDelEncuentro_SeRepartenComoCualquierOtro()
        {
            ulong fell = 0;
            int restarts = 0;
            EventBus.Subscribe<ClimberFellHurt>(e => fell = e.ClientId);
            EventBus.Subscribe<EncounterRestarted>(_ => restarts++);
            EventBus.Publish(new ClimberFellHurt { ClientId = 7 });
            EventBus.Publish(new EncounterRestarted());
            Assert.AreEqual(7UL, fell);
            Assert.AreEqual(1, restarts);
        }
    }
}
