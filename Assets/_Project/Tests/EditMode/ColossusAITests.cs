using System.Collections.Generic;
using ANDES.Colossus;
using ANDES.Encounter;
using NUnit.Framework;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>
    /// IA del coloso (ADR-026): los sentidos (<see cref="ColossusSenses"/>) y el cerebro (<see cref="ColossusBrain"/>) del
    /// ciclo sensar → pensar → actuar. Los valores se pasan a mano (los del asset EncounterTuning: 10 m de despertar, vista
    /// de 20 m y 60°, 5 m de alerta, umbral 2, 4 s para agitarse, 8 para calmarse, 20 s entre Sacudidas y 6 de margen),
    /// así que las pruebas no dependen del asset. Cabeza en el origen mirando a +Z, un punto débil a (0, 0, -10).
    /// </summary>
    public class ColossusAITests
    {
        const float Dt = 0.1f;

        static ColossusMindParams Mind(bool vision = false, bool reactive = true) => new ColossusMindParams
        {
            AwakenRadius = 10f, UseVision = vision, VisionRadius = 20f, VisionHalfAngle = 60f, ReactiveShake = reactive,
            WeakPointAlertRadius = 5f, PressureThreshold = 2f, WeakPointWeight = 1f, AgitationSeconds = 4f,
            CalmDownSeconds = 8f, MinSecondsBetweenShakes = 20f, MinAdvanceSeconds = 6f,
        };

        static SenseOrigin Origin => new SenseOrigin
        {
            Head = Vector3.zero, HeadForward = new Vector3(0f, 0f, 1f),
            WeakPoints = new List<Vector3> { new Vector3(0f, 0f, -10f) },
        };

        static ClimberSample At(float x, float y, float z, bool onColossus = false, bool down = false) =>
            new ClimberSample { Center = new Vector3(x, y, z), OnColossus = onColossus, Down = down };

        static ColossusPerception Sense(ColossusMindParams m, params ClimberSample[] climbers) =>
            ColossusSenses.Sense(climbers, Origin, m);

        // ---- Sentidos ----

        [Test]
        public void Cercania_CuentaSoloDentroDelRadioDeLaCabeza()
        {
            ColossusPerception p = Sense(Mind(), At(0f, 0f, 9.9f), At(0f, 0f, -10.1f), At(30f, 0f, 0f));
            Assert.AreEqual(3, p.Climbers);
            Assert.AreEqual(1, p.NearHead);
            Assert.AreEqual(9.9f, p.ClosestToHead, 1e-3f);
        }

        [Test]
        public void Incapacitados_NoSeSienten()
        {
            ColossusPerception p = Sense(Mind(), At(0f, 0f, 1f, onColossus: true, down: true));
            Assert.AreEqual(0, p.Climbers);
            Assert.AreEqual(0, p.NearHead);
            Assert.AreEqual(0, p.OnBody);
        }

        [Test]
        public void Vista_SoloEncendida_YSoloDentroDelCono()
        {
            ClimberSample delante = At(0f, 0f, 15f), detras = At(0f, 0f, -15f), lado = At(15f, 0f, 1f);
            Assert.AreEqual(0, Sense(Mind(vision: false), delante).Seen, "apagada no ve");
            ColossusPerception p = Sense(Mind(vision: true), delante, detras, lado);
            Assert.AreEqual(1, p.Seen, "delante sí; detrás y a 86° no");
            Assert.AreEqual(0, Sense(Mind(vision: true), At(0f, 0f, 25f)).Seen, "más allá del alcance");
        }

        [Test]
        public void Tacto_CuentaAgarradosYJuntoAPuntos_UnaVezCadaUno()
        {
            ColossusPerception p = Sense(Mind(),
                At(0f, 0f, -12f, onColossus: true),   // encima y junto al punto
                At(0f, 0f, 30f, onColossus: true),    // encima, lejos de puntos
                At(0f, 0f, -11f, onColossus: false)); // junto al punto pero en el suelo: no cuenta
            Assert.AreEqual(2, p.OnBody);
            Assert.AreEqual(1, p.NearWeakPoint);
        }

        // ---- Cerebro: Calma ----

        [Test]
        public void Calma_DespiertaPorCercania()
        {
            var brain = new ColossusBrain();
            ColossusDecision d = brain.Think(Sense(Mind(), At(0f, 0f, 5f)), ColossusPhase.Calm, 0, Dt, false,
                double.PositiveInfinity, Mind());
            Assert.AreEqual(ColossusIntent.Awaken, d.Intent);
        }

        [Test]
        public void Calma_SinNadieCerca_Duerme()
        {
            var brain = new ColossusBrain();
            ColossusDecision d = brain.Think(Sense(Mind(), At(0f, 0f, 15f)), ColossusPhase.Calm, 0, Dt, false,
                double.PositiveInfinity, Mind());
            Assert.AreEqual(ColossusIntent.None, d.Intent);
        }

        [Test]
        public void Calma_ConVista_DespiertaSiTeVe()
        {
            var brain = new ColossusBrain();
            ColossusDecision d = brain.Think(Sense(Mind(vision: true), At(0f, 0f, 15f)), ColossusPhase.Calm, 0, Dt,
                false, double.PositiveInfinity, Mind(vision: true));
            Assert.AreEqual(ColossusIntent.Awaken, d.Intent);
        }

        // ---- Cerebro: Caos ----

        // Piensa cada Dt desde t0 durante seconds con la misma percepción; devuelve la hora de la primera Sacudida o -1.
        static double RunChaos(ColossusBrain brain, ColossusPerception p, double t0, float seconds,
            ColossusMindParams m, double nextShake = double.PositiveInfinity)
        {
            for (double t = t0; t < t0 + seconds; t += Dt)
                if (brain.Think(p, ColossusPhase.Chaos, t, Dt, false, nextShake, m).Intent == ColossusIntent.Shake)
                    return t;
            return -1;
        }

        [Test]
        public void Caos_SinNadieEncimaNoSeSacudeNiConPresion()
        {
            var brain = new ColossusBrain();
            var perceived = new ColossusPerception { NearWeakPoint = 3 };
            Assert.AreEqual(-1.0, RunChaos(brain, perceived, 0, 60f, Mind()));
            Assert.AreEqual(0f, brain.Agitation);
        }

        [Test]
        public void Caos_DosEncima_SeAgitaYSeSacudeTrasDescansar()
        {
            var brain = new ColossusBrain();
            ColossusPerception two = Sense(Mind(), At(0f, 5f, 30f, true), At(0f, 5f, 31f, true));
            double t = RunChaos(brain, two, 0, 40f, Mind());
            // Se agita en 4 s, pero no puede antes de 20 s desde que empezó el Caos.
            Assert.AreEqual(20.0, t, Dt + 1e-6);
        }

        [Test]
        public void Caos_UnoSoloLejosDeLosPuntos_NoBasta()
        {
            var brain = new ColossusBrain();
            ColossusPerception one = Sense(Mind(), At(0f, 5f, 30f, true));
            Assert.AreEqual(-1.0, RunChaos(brain, one, 0, 60f, Mind()));
            Assert.AreEqual(0f, brain.Agitation, 1e-4f);
        }

        [Test]
        public void Caos_UnoJuntoAUnPunto_PesaComoDos()
        {
            var brain = new ColossusBrain();
            ColossusPerception one = Sense(Mind(), At(0f, 0f, -12f, true));
            Assert.AreEqual(2f, ColossusBrain.Pressure(one, Mind()), 1e-4f);
            Assert.Greater((float)RunChaos(brain, one, 0, 40f, Mind()), 0f);
        }

        [Test]
        public void Caos_RespetaElDescansoTrasCadaSacudida()
        {
            var brain = new ColossusBrain();
            ColossusPerception two = Sense(Mind(), At(0f, 5f, 30f, true), At(0f, 5f, 31f, true));
            RunChaos(brain, two, 0, 5f, Mind()); // empieza el Caos y se agita
            brain.RememberShake(10.0);           // una Sacudida de la semilla a los 10 s lo calma
            Assert.AreEqual(0f, brain.Agitation, 1e-4f);
            double t = RunChaos(brain, two, 10.0, 40f, Mind());
            Assert.AreEqual(30.0, t, Dt + 1e-6); // 20 s después del aviso de la última
        }

        [Test]
        public void Caos_SiLaDeLaSemillaEstaAlLlegar_NoLaAdelanta()
        {
            var brain = new ColossusBrain();
            ColossusPerception two = Sense(Mind(), At(0f, 5f, 30f, true), At(0f, 5f, 31f, true));
            Assert.AreEqual(-1.0, RunChaos(brain, two, 0, 25f, Mind(), nextShake: 25.0),
                "a menos de 6 s de la de la semilla, espera");
        }

        [Test]
        public void Caos_ConUnaSacudidaEnCurso_NoLanzaOtra()
        {
            var brain = new ColossusBrain();
            ColossusPerception two = Sense(Mind(), At(0f, 5f, 30f, true), At(0f, 5f, 31f, true));
            for (double t = 0; t < 40; t += Dt)
                Assert.AreEqual(ColossusIntent.None,
                    brain.Think(two, ColossusPhase.Chaos, t, Dt, true, double.PositiveInfinity, Mind()).Intent);
        }

        [Test]
        public void Caos_ReactivaApagada_NuncaSeSacudePorSuCuenta()
        {
            var brain = new ColossusBrain();
            ColossusPerception two = Sense(Mind(), At(0f, 5f, 30f, true), At(0f, 5f, 31f, true));
            Assert.AreEqual(-1.0, RunChaos(brain, two, 0, 60f, Mind(reactive: false), double.PositiveInfinity));
        }

        [Test]
        public void SinPresion_LaAgitacionBaja()
        {
            var brain = new ColossusBrain();
            ColossusPerception two = Sense(Mind(), At(0f, 5f, 30f, true), At(0f, 5f, 31f, true));
            ColossusPerception none = Sense(Mind());
            RunChaos(brain, two, 0, 2f, Mind());  // medio agitado
            float half = brain.Agitation;
            RunChaos(brain, none, 2, 2f, Mind()); // 2 s sin nadie: baja 2/8
            Assert.AreEqual(half - 0.25f, brain.Agitation, 0.02f);
        }

        [Test]
        public void Olvidar_VuelveAEmpezar()
        {
            var brain = new ColossusBrain();
            brain.RememberShake(5.0);
            brain.Forget();
            Assert.IsTrue(double.IsNegativeInfinity(brain.LastShakeStart));
            Assert.AreEqual(0f, brain.Agitation, 1e-4f);
        }
    }
}
