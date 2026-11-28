using ANDES.Colossus;
using ANDES.Encounter;
using NUnit.Framework;

namespace ANDES.Tests
{
    /// <summary>
    /// S4 · B2 (issue #83): ventana de sincronía, enganche y victoria en la lógica del anfitrión
    /// (<see cref="WeakPointHost"/>), con los valores del GDD 4.4: 2 s de carga, 3 s de ventana y 30 s de enganche. Un
    /// punto activado a la hora a está activo desde a hasta justo antes de a + 3. Los bordes se miden con las horas
    /// exactas de cada activación, no con el frame que las ve. La prueba de anfitrión en red, que pasa el coloso a
    /// Resolución, está en el ensamblado PlayMode.
    /// </summary>
    public class SyncWindowTests
    {
        const float Charge = 2f;
        const float Window = 3f;
        const float Engage = 30f;
        const ulong Ana = 1, Beto = 2, Caro = 3;
        const int Pata = 0, Lomo = 1, Cabeza = 2;

        static readonly WeakPointTimes Times = new(Charge, Window, Engage);

        static WeakPointBlock Allow(ulong climber, int point) => WeakPointBlock.None;

        static void Tick(WeakPointHost host, double now, int climbers = 3) =>
            host.Tick(now, true, Times, climbers, Allow);

        // El escalador pide el punto y su carga empieza a esa hora: queda activo a start + 2 s.
        static void StartCharge(WeakPointHost host, ulong climber, int point, double start, int climbers = 3)
        {
            host.Request(climber, point);
            Tick(host, start, climbers);
            Assert.That(host[point].Stage, Is.EqualTo(WeakPointStage.Charging), $"carga de {point} a t={start}");
        }

        // -------------------------------------------------------------------------------------------------------------
        // Ventana de sincronía y victoria

        [Test]
        public void Victory_ThreeActivationsInsideTheWindowWin()
        {
            var host = new WeakPointHost(3);
            StartCharge(host, Ana, Pata, 0.0);    // activa de 2 a 5
            StartCharge(host, Beto, Lomo, 1.0);   // de 3 a 6
            Tick(host, 2.5);
            StartCharge(host, Caro, Cabeza, 2.5); // a 4,5: los tres a la vez
            Tick(host, 3.0);
            Assert.That(host.Won, Is.False, "aún falta la cabeza");

            Assert.That(host.Tick(4.6, true, Times, 3, Allow), Is.True);
            Assert.That(host.Won, Is.True);
            Assert.That(host.WonAt, Is.EqualTo(4.5));
            Assert.That(host.Activations, Is.EqualTo(3));
            Assert.That(host.FailedWindows, Is.Zero);
        }

        [Test]
        public void Victory_OneActivationOutsideTheWindowDoesNotWin()
        {
            var host = new WeakPointHost(3);
            StartCharge(host, Ana, Pata, 0.0);    // de 2 a 5
            StartCharge(host, Beto, Lomo, 1.0);   // de 3 a 6
            Tick(host, 3.0);
            StartCharge(host, Caro, Cabeza, 3.5); // a 5,5: la pata ya se apagó
            Tick(host, 6.0);

            Assert.That(host.Won, Is.False);
            Assert.That(host[Pata].Stage, Is.EqualTo(WeakPointStage.Idle));
            Assert.That(host[Lomo].Stage, Is.EqualTo(WeakPointStage.Idle));
            Assert.That(host[Cabeza].Stage, Is.EqualTo(WeakPointStage.Active));
            Assert.That(host.FailedWindows, Is.EqualTo(2), "la pata y el lomo se apagaron sin victoria");
        }

        // La pata y el lomo, activos de 2 a 5. La cabeza se activa a start + 2: a 5 exactos ya no coincide con ellos.
        [TestCase(2.999, true)]
        [TestCase(3.0, false)]
        public void Victory_WindowEdgeIsExactAndDoesNotDependOnFrames(double cabezaStart, bool wins)
        {
            var host = new WeakPointHost(3);
            host.Request(Ana, Pata);
            host.Request(Beto, Lomo);
            Tick(host, 0.0);
            Tick(host, 2.5);
            StartCharge(host, Caro, Cabeza, cabezaStart);

            // Un frame muy tardío ve todo a la vez: decide la hora de cada activación, no la del frame.
            Tick(host, 10.0);
            Assert.That(host.Won, Is.EqualTo(wins));
            if (wins) Assert.That(host.WonAt, Is.EqualTo(cabezaStart + Charge).Within(1e-9));
        }

        [Test]
        public void Victory_SimultaneousActivationsWin()
        {
            var host = new WeakPointHost(3);
            host.Request(Ana, Pata);
            host.Request(Beto, Lomo);
            host.Request(Caro, Cabeza);
            Tick(host, 0.0);
            Tick(host, 2.0);
            Assert.That(host.Won, Is.True);
            Assert.That(host.WonAt, Is.EqualTo(2.0));
        }

        [Test]
        public void Victory_FreezesThePointsUntilLeavingChaos()
        {
            var host = new WeakPointHost(3);
            host.Request(Ana, Pata);
            host.Request(Beto, Lomo);
            host.Request(Caro, Cabeza);
            Tick(host, 0.0);
            Tick(host, 2.0);
            Assert.That(host.Won, Is.True);

            // Ganado: ni se apagan ni aceptan cargas mientras llega la Resolución.
            host.Request(Ana, Pata);
            Assert.That(host.Tick(50.0, true, Times, 3, Allow), Is.False);
            for (int i = 0; i < 3; i++) Assert.That(host[i].Stage, Is.EqualTo(WeakPointStage.Active));

            // La Resolución saca de Caos: todo a cero para el siguiente encuentro.
            Assert.That(host.Tick(51.0, false, Times, 3, Allow), Is.True);
            Assert.That(host.Won, Is.False);
            Assert.That(host.Activations, Is.Zero);
            Assert.That(host.RequestCount, Is.Zero);
            for (int i = 0; i < 3; i++) Assert.That(host[i].Stage, Is.EqualTo(WeakPointStage.Idle));
        }

        // -------------------------------------------------------------------------------------------------------------
        // Enganche

        [TestCase(0, 3)]
        [TestCase(1, 2)]
        [TestCase(2, 1)]
        [TestCase(3, 0)]
        [TestCase(4, 0)]
        public void Engage_SlotsAreTheClimbersMissingToMatchThePoints(int climbers, int slots)
        {
            Assert.That(WeakPointHost.EngageSlots(3, climbers), Is.EqualTo(slots));
        }

        [Test]
        public void Engage_WithTwoClimbersTheFirstActivatedPointLastsTheEngageTime()
        {
            var host = new WeakPointHost(3);
            StartCharge(host, Ana, Pata, 0.0, climbers: 2);
            StartCharge(host, Beto, Lomo, 1.0, climbers: 2);
            Tick(host, 3.0, climbers: 2);

            Assert.That(host[Pata].Engaged, Is.True);
            Assert.That(host[Pata].Until, Is.EqualTo(32.0));
            Assert.That(host[Lomo].Engaged, Is.False, "un solo enganche con 2 escaladores");
            Assert.That(host[Lomo].Until, Is.EqualTo(6.0));
            Assert.That(host.Engages, Is.EqualTo(1));
        }

        [Test]
        public void Engage_NoSecondEngageWhileTheFirstLasts()
        {
            var host = new WeakPointHost(3);
            StartCharge(host, Ana, Pata, 0.0, climbers: 2); // enganchada de 2 a 32
            Tick(host, 2.0, climbers: 2);
            StartCharge(host, Beto, Lomo, 10.0, climbers: 2);
            Tick(host, 12.0, climbers: 2);
            Assert.That(host[Lomo].Engaged, Is.False);
            Tick(host, 15.0, climbers: 2);
            Assert.That(host[Lomo].Stage, Is.EqualTo(WeakPointStage.Idle), "se apaga a los 3 s");

            StartCharge(host, Beto, Cabeza, 20.0, climbers: 2);
            Tick(host, 22.0, climbers: 2);
            Assert.That(host[Cabeza].Engaged, Is.False, "la pata sigue enganchada");
        }

        [Test]
        public void Engage_TurnsOffWhenItEndsAndFreesTheEngage()
        {
            var host = new WeakPointHost(3);
            StartCharge(host, Ana, Pata, 0.0, climbers: 2); // enganchada de 2 a 32
            Tick(host, 31.999, climbers: 2);
            Assert.That(host[Pata].Stage, Is.EqualTo(WeakPointStage.Active));
            Tick(host, 32.0, climbers: 2);
            Assert.That(host[Pata].Stage, Is.EqualTo(WeakPointStage.Idle));
            Assert.That(host.FailedWindows, Is.EqualTo(1));

            StartCharge(host, Beto, Cabeza, 33.0, climbers: 2);
            Tick(host, 35.0, climbers: 2);
            Assert.That(host[Cabeza].Engaged, Is.True, "el enganche quedó libre");
        }

        [Test]
        public void Engage_TwoClimbersWinWithTheEngagedPoint()
        {
            // La jugada del GDD 4.4: Ana engancha la pata y trepa al lomo mientras Beto espera en la cabeza.
            var host = new WeakPointHost(3);
            StartCharge(host, Ana, Pata, 0.0, climbers: 2);    // enganchada de 2 a 32
            Tick(host, 2.0, climbers: 2);
            StartCharge(host, Ana, Lomo, 20.0, climbers: 2);   // de 22 a 25
            StartCharge(host, Beto, Cabeza, 21.0, climbers: 2); // a 23: los tres a la vez
            Tick(host, 23.5, climbers: 2);

            Assert.That(host.Won, Is.True);
            Assert.That(host.WonAt, Is.EqualTo(23.0));
            Assert.That(host.Engages, Is.EqualTo(1));
            Assert.That(host.EngageHeldSeconds, Is.EqualTo(21.0), "de 30 s de enganche se usaron 21");
        }

        [TestCase(3)]
        [TestCase(4)]
        public void Engage_ThreeOrFourClimbersNeverEngage(int climbers)
        {
            var host = new WeakPointHost(3);
            StartCharge(host, Ana, Pata, 0.0, climbers);
            Tick(host, 2.0, climbers);
            Assert.That(host[Pata].Engaged, Is.False);
            Assert.That(host[Pata].Until, Is.EqualTo(5.0));
            Assert.That(host.Engages, Is.Zero);
        }

        [Test]
        public void Engage_OneClimberEngagesTwoPoints()
        {
            var host = new WeakPointHost(3);
            // Pedir otro punto corta la carga en curso: cada carga se completa antes de pedir la siguiente.
            StartCharge(host, Ana, Pata, 0.0, climbers: 1);
            Tick(host, 2.0, climbers: 1);
            StartCharge(host, Ana, Lomo, 2.0, climbers: 1);
            Tick(host, 4.0, climbers: 1);
            StartCharge(host, Ana, Cabeza, 4.0, climbers: 1);
            Tick(host, 6.0, climbers: 1);

            Assert.That(host[Pata].Engaged, Is.True);
            Assert.That(host[Lomo].Engaged, Is.True);
            Assert.That(host[Cabeza].Engaged, Is.False);
            Assert.That(host.Won, Is.True, "solo también se gana, con dos enganches");
        }

        [Test]
        public void Engage_CountsWhoIsConnectedWhenThePointActivates()
        {
            var host = new WeakPointHost(3);
            StartCharge(host, Ana, Pata, 0.0, climbers: 3);
            Tick(host, 2.0, climbers: 2); // alguien se fue durante la carga
            Assert.That(host[Pata].Engaged, Is.True);
        }

        [Test]
        public void Engage_GoesToTheFirstActivationEvenIfAFrameSeesTwo()
        {
            var host = new WeakPointHost(3);
            StartCharge(host, Ana, Lomo, 0.5, climbers: 2);  // activa a 2,5
            StartCharge(host, Beto, Pata, 1.0, climbers: 2); // activa a 3
            Tick(host, 5.0, climbers: 2);                     // un frame ve las dos

            Assert.That(host[Lomo].Engaged, Is.True, "el lomo se activó antes");
            Assert.That(host[Pata].Engaged, Is.False);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Registro del encuentro (GDD 4.4: datos para decidir con playtests)

        [Test]
        public void Log_RowHasOneColumnPerHeaderAndADecimalPoint()
        {
            var won = new EncounterRecord
            {
                Climbers = 2, Points = 3, Won = true, Seconds = 81.256, Activations = 5, Engages = 1, FailedWindows = 2,
                EngageHeldSeconds = 21.0,
            };
            var when = new System.DateTime(2026, 11, 28, 18, 5, 0);
            Assert.That(EncounterLog.Row(won, when), Is.EqualTo("2026-11-28 18:05:00,2,3,si,81.26,5,1,2,21.00"));

            var lost = new EncounterRecord { Climbers = 4, Points = 3, Seconds = 10.0, EngageHeldSeconds = -1.0 };
            string row = EncounterLog.Row(lost, when);
            Assert.That(row, Does.EndWith(",no,10.00,0,0,0,"), "sin enganche en la victoria, la última columna vacía");
            Assert.That(row.Split(',').Length, Is.EqualTo(EncounterLog.Header.Split(',').Length));
        }

        // -------------------------------------------------------------------------------------------------------------
        // Lo que corta la carga (D1, GDD 4.4)

        public enum Cause
        {
            Shake,
            LetGo,
            Incapacitated,
        }

        [Test]
        public void Cuts_ShakeLettingGoAndIncapacitationCutTheCharge([Values] Cause cause)
        {
            var host = new WeakPointHost(3);
            bool broken = false;
            WeakPointBlock Rules(ulong climber, int point) => WeakPointRules.Check(ColossusPhase.Chaos,
                broken && cause == Cause.Shake ? ColossusShakeStage.Shake : ColossusShakeStage.None,
                incapacitated: broken && cause == Cause.Incapacitated,
                gripping: !(broken && cause == Cause.LetGo), onPart: true, distance: 1f, radius: 1.5f);

            host.Request(Ana, Pata);
            host.Tick(0.0, true, Times, 3, Rules);
            Assert.That(host[Pata].Stage, Is.EqualTo(WeakPointStage.Charging));

            broken = true;
            host.Tick(1.0, true, Times, 3, Rules);
            WeakPointBlock expected = cause switch
            {
                Cause.Shake => WeakPointBlock.Shake,
                Cause.LetGo => WeakPointBlock.NotGripping,
                _ => WeakPointBlock.Incapacitated,
            };
            Assert.That(host[Pata].Stage, Is.EqualTo(WeakPointStage.Idle));
            Assert.That(host.WasCut(Pata), Is.True);
            Assert.That(host.CutReason(Pata), Is.EqualTo(expected));
            Assert.That(host.Activations, Is.Zero);
        }

        [Test]
        public void Cuts_TheShakeWarningDoesNotCut()
        {
            var host = new WeakPointHost(3);
            WeakPointBlock Warning(ulong climber, int point) => WeakPointRules.Check(ColossusPhase.Chaos,
                ColossusShakeStage.Telegraph, false, true, true, 1f, 1.5f);
            host.Request(Ana, Pata);
            host.Tick(0.0, true, Times, 3, Warning);
            host.Tick(2.0, true, Times, 3, Warning);
            Assert.That(host[Pata].Stage, Is.EqualTo(WeakPointStage.Active));
        }
    }
}
