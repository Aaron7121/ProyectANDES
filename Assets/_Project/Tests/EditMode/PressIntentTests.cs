using ANDES.Player;
using NUnit.Framework;

namespace ANDES.Tests
{
    /// <summary>
    /// B6 (issue #35): el agarre en modo alternar. Un toque lo enciende y otro lo apaga; se apaga solo al terminar la
    /// escalada (GDD 4.1, decidido por Joel el 10 nov 2026). En modo mantener manda el botón. Desde B10 (issue #45) la
    /// misma clase lleva correr, que se cancela al pararse, agarrarse o agotarse.
    /// </summary>
    public class PressIntentTests
    {
        // Un frame con el botón suelto, uno pulsándolo (flanco) y uno manteniéndolo.
        static void Idle(PressIntent grip, PressMode mode) => grip.Tick(mode, held: false, pressedThisFrame: false);
        static void Press(PressIntent grip, PressMode mode) => grip.Tick(mode, held: true, pressedThisFrame: true);
        static void Keep(PressIntent grip, PressMode mode) => grip.Tick(mode, held: true, pressedThisFrame: false);

        // Un toque completo en alternar: pulsar y soltar.
        static void Tap(PressIntent grip)
        {
            Press(grip, PressMode.Toggle);
            Idle(grip, PressMode.Toggle);
        }

        [Test]
        public void StartsReleased()
        {
            var grip = new PressIntent();
            Assert.That(grip.Wanted, Is.False);
            Assert.That(grip.Mode, Is.EqualTo(PressMode.Hold));
        }

        // Mantener

        [Test]
        public void Hold_FollowsTheButton()
        {
            var grip = new PressIntent();

            Press(grip, PressMode.Hold);
            Assert.That(grip.Wanted, Is.True);
            Keep(grip, PressMode.Hold);
            Assert.That(grip.Wanted, Is.True);
            Idle(grip, PressMode.Hold);
            Assert.That(grip.Wanted, Is.False);
        }

        [Test]
        public void Hold_CancelDoesNotOverrideTheButton()
        {
            var grip = new PressIntent();
            Keep(grip, PressMode.Hold);

            grip.Cancel();
            Assert.That(grip.Wanted, Is.True, "En mantener, terminar la escalada no suelta el botón.");

            Keep(grip, PressMode.Hold);
            Assert.That(grip.Wanted, Is.True);
        }

        // Alternar

        [Test]
        public void Toggle_TapTurnsOnAndStaysOnWithoutHolding()
        {
            var grip = new PressIntent();

            Tap(grip);
            Assert.That(grip.Wanted, Is.True);

            for (int i = 0; i < 120; i++) Idle(grip, PressMode.Toggle);
            Assert.That(grip.Wanted, Is.True, "Encendido no exige mantener el botón.");
        }

        [Test]
        public void Toggle_SecondTapTurnsOff()
        {
            var grip = new PressIntent();
            Tap(grip);

            Tap(grip);
            Assert.That(grip.Wanted, Is.False);
        }

        [Test]
        public void Toggle_HoldingTheButtonCountsAsOneTap()
        {
            var grip = new PressIntent();
            Press(grip, PressMode.Toggle);

            for (int i = 0; i < 60; i++) Keep(grip, PressMode.Toggle);
            Assert.That(grip.Wanted, Is.True, "Mantener pulsado no vuelve a alternar.");
        }

        [Test]
        public void Toggle_CancelTurnsOffAndNextTapTurnsOnAgain()
        {
            var grip = new PressIntent();
            Tap(grip);

            grip.Cancel();
            Assert.That(grip.Wanted, Is.False, "Al terminar la escalada se apaga en el acto.");
            Idle(grip, PressMode.Toggle);
            Assert.That(grip.Wanted, Is.False, "Y sigue apagado sin otro toque.");

            Tap(grip);
            Assert.That(grip.Wanted, Is.True, "Cada escalada empieza con un toque.");
        }

        // Cambio de modo

        [Test]
        public void SwitchingMode_StartsReleased()
        {
            var grip = new PressIntent();
            Tap(grip);

            Idle(grip, PressMode.Hold);
            Assert.That(grip.Wanted, Is.False);

            Idle(grip, PressMode.Toggle);
            Assert.That(grip.Wanted, Is.False, "Volver a alternar no recupera el estado anterior.");
        }

        [Test]
        public void SwitchingToToggleWhileHolding_NeedsANewTap()
        {
            var grip = new PressIntent();
            Keep(grip, PressMode.Hold);

            Keep(grip, PressMode.Toggle);
            Assert.That(grip.Wanted, Is.False, "Mantener no es un toque.");
        }
    }
}
