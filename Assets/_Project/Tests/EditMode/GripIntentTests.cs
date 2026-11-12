using ANDES.Player;
using NUnit.Framework;

namespace ANDES.Tests
{
    /// <summary>
    /// B6 (issue #35): el agarre en modo alternar. Un toque lo enciende y otro lo apaga; se apaga solo al terminar la
    /// escalada (GDD 4.1, decidido por Joel el 10 nov 2026). En modo mantener manda el botón.
    /// </summary>
    public class GripIntentTests
    {
        // Un frame con el botón suelto, uno pulsándolo (flanco) y uno manteniéndolo.
        static void Idle(GripIntent grip, GripMode mode) => grip.Tick(mode, held: false, pressedThisFrame: false);
        static void Press(GripIntent grip, GripMode mode) => grip.Tick(mode, held: true, pressedThisFrame: true);
        static void Keep(GripIntent grip, GripMode mode) => grip.Tick(mode, held: true, pressedThisFrame: false);

        // Un toque completo en alternar: pulsar y soltar.
        static void Tap(GripIntent grip)
        {
            Press(grip, GripMode.Toggle);
            Idle(grip, GripMode.Toggle);
        }

        [Test]
        public void StartsReleased()
        {
            var grip = new GripIntent();
            Assert.That(grip.Wanted, Is.False);
            Assert.That(grip.Mode, Is.EqualTo(GripMode.Hold));
        }

        // Mantener

        [Test]
        public void Hold_FollowsTheButton()
        {
            var grip = new GripIntent();

            Press(grip, GripMode.Hold);
            Assert.That(grip.Wanted, Is.True);
            Keep(grip, GripMode.Hold);
            Assert.That(grip.Wanted, Is.True);
            Idle(grip, GripMode.Hold);
            Assert.That(grip.Wanted, Is.False);
        }

        [Test]
        public void Hold_EndClimbDoesNotOverrideTheButton()
        {
            var grip = new GripIntent();
            Keep(grip, GripMode.Hold);

            grip.EndClimb();
            Assert.That(grip.Wanted, Is.True, "En mantener, terminar la escalada no suelta el botón.");

            Keep(grip, GripMode.Hold);
            Assert.That(grip.Wanted, Is.True);
        }

        // Alternar

        [Test]
        public void Toggle_TapTurnsOnAndStaysOnWithoutHolding()
        {
            var grip = new GripIntent();

            Tap(grip);
            Assert.That(grip.Wanted, Is.True);

            for (int i = 0; i < 120; i++) Idle(grip, GripMode.Toggle);
            Assert.That(grip.Wanted, Is.True, "Encendido no exige mantener el botón.");
        }

        [Test]
        public void Toggle_SecondTapTurnsOff()
        {
            var grip = new GripIntent();
            Tap(grip);

            Tap(grip);
            Assert.That(grip.Wanted, Is.False);
        }

        [Test]
        public void Toggle_HoldingTheButtonCountsAsOneTap()
        {
            var grip = new GripIntent();
            Press(grip, GripMode.Toggle);

            for (int i = 0; i < 60; i++) Keep(grip, GripMode.Toggle);
            Assert.That(grip.Wanted, Is.True, "Mantener pulsado no vuelve a alternar.");
        }

        [Test]
        public void Toggle_EndClimbTurnsOffAndNextTapTurnsOnAgain()
        {
            var grip = new GripIntent();
            Tap(grip);

            grip.EndClimb();
            Assert.That(grip.Wanted, Is.False, "Al terminar la escalada se apaga en el acto.");
            Idle(grip, GripMode.Toggle);
            Assert.That(grip.Wanted, Is.False, "Y sigue apagado sin otro toque.");

            Tap(grip);
            Assert.That(grip.Wanted, Is.True, "Cada escalada empieza con un toque.");
        }

        // Cambio de modo

        [Test]
        public void SwitchingMode_StartsReleased()
        {
            var grip = new GripIntent();
            Tap(grip);

            Idle(grip, GripMode.Hold);
            Assert.That(grip.Wanted, Is.False);

            Idle(grip, GripMode.Toggle);
            Assert.That(grip.Wanted, Is.False, "Volver a alternar no recupera el estado anterior.");
        }

        [Test]
        public void SwitchingToToggleWhileHolding_NeedsANewTap()
        {
            var grip = new GripIntent();
            Keep(grip, GripMode.Hold);

            Keep(grip, GripMode.Toggle);
            Assert.That(grip.Wanted, Is.False, "Mantener no es un toque.");
        }
    }
}
