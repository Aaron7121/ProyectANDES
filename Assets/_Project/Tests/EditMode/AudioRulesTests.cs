using ANDES.Colossus;
using ANDES.Encounter;
using ANDES.Player;
using NUnit.Framework;

namespace ANDES.Tests
{
    public class AudioRulesTests
    {
        [Test]
        public void Musica_SinJefeNiBosque_EsTutorial()
        {
            Assert.AreEqual(MusicTrack.Tutorial, MusicSelector.Select(false, false));
        }

        [Test]
        public void Musica_EnBosqueSinJefe_EsAmbiental()
        {
            Assert.AreEqual(MusicTrack.Forest, MusicSelector.Select(false, true));
        }

        [Test]
        public void Musica_JefeMandaSobreBosque()
        {
            Assert.AreEqual(MusicTrack.Boss, MusicSelector.Select(true, true));
        }

        [Test]
        public void Musica_JefeMandaSobreTutorial()
        {
            Assert.AreEqual(MusicTrack.Boss, MusicSelector.Select(true, false));
        }

        [TestCase(ColossusPhase.Awaken, false, true)]
        [TestCase(ColossusPhase.Chaos, false, true)]
        [TestCase(ColossusPhase.Resolution, true, true)]
        [TestCase(ColossusPhase.Calm, true, false)]
        [TestCase(ColossusPhase.Calm, false, false)]
        public void Musica_JefeEmpiezaAlDespertarYSoloTerminaAlVolverACalma(
            ColossusPhase phase, bool wasBoss, bool expected)
        {
            Assert.AreEqual(expected, MusicSelector.NextBossStarted(wasBoss, phase));
        }

        [TestCase(ClimberState.Hang, true)]
        [TestCase(ClimberState.Walk, false)]
        [TestCase(ClimberState.Rest, false)]
        [TestCase(ClimberState.Fall, false)]
        [TestCase(ClimberState.Climb, false)]
        [TestCase(ClimberState.WallJump, false)]
        public void Cuerda_SoloSuenaColgado(ClimberState state, bool expected)
        {
            Assert.AreEqual(expected, ClimberAudioRules.ShouldLoopRope(state));
        }

        [Test]
        public void Pico_SuenaTrepandoConMovimiento()
        {
            Assert.IsTrue(ClimberAudioRules.ShouldPlayPickaxe(ClimberState.Climb, 0.1f, 0.05f));
        }

        [Test]
        public void Pico_NoSuenaTrepandoQuieto()
        {
            Assert.IsFalse(ClimberAudioRules.ShouldPlayPickaxe(ClimberState.Climb, 0.01f, 0.05f));
        }

        [Test]
        public void Pico_NoSuenaCaminandoAunqueSeMueva()
        {
            Assert.IsFalse(ClimberAudioRules.ShouldPlayPickaxe(ClimberState.Walk, 5f, 0.05f));
        }

        [TestCase(ClimberState.Fall, ClimberState.Walk, true)]
        [TestCase(ClimberState.Fall, ClimberState.Rest, true)]
        [TestCase(ClimberState.WallJump, ClimberState.Walk, true)]
        [TestCase(ClimberState.WallJump, ClimberState.Rest, true)]
        [TestCase(ClimberState.Hang, ClimberState.Walk, false)]
        [TestCase(ClimberState.Walk, ClimberState.Rest, false)]
        [TestCase(ClimberState.Fall, ClimberState.Fall, false)]
        public void Caida_SoloAterrizaDesdeElAire(ClimberState from, ClimberState to, bool expected)
        {
            Assert.AreEqual(expected, ClimberAudioRules.IsLanding(from, to));
        }

        [Test]
        public void Caida_SuenaSiLaVelocidadSuperaElMinimo()
        {
            Assert.IsTrue(ClimberAudioRules.ShouldPlayLanding(ClimberState.Fall, ClimberState.Walk, 3f, 2f));
        }

        [Test]
        public void Caida_NoSuenaSiEsSuave()
        {
            Assert.IsFalse(ClimberAudioRules.ShouldPlayLanding(ClimberState.Fall, ClimberState.Walk, 1f, 2f));
        }
    }
}
