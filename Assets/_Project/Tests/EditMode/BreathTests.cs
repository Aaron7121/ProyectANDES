using ANDES.Player;
using NUnit.Framework;

namespace ANDES.Tests
{
    /// <summary>
    /// B5 (issue #31): el aliento se gasta al trepar y al colgar, se recupera de pie en superficie pisable y a cero el
    /// agarre falla hasta recuperar lo bastante (GDD 4.1). Correr (B10, issue #45) lo gasta por segundo y el salto en
    /// la pared (B9, issue #44), de golpe; aferrarse durante la Sacudida del coloso (S3 · B4, issue #70), por segundo. Los números son los iniciales del GDD 4.6, pero se pasan a mano: las pruebas
    /// no dependen del asset ClimbTuning.
    /// </summary>
    public class BreathTests
    {
        const float Max = 100f;
        const float ClimbCost = 10f;
        const float HangCost = 3f;
        const float Recovery = 30f;
        const float SprintCost = 5f;
        const float BraceCost = 25f;
        const float Tolerance = 1e-3f;

        static BreathRates Rates(float recoveryFraction = 1f) =>
            new(Max, ClimbCost, HangCost, Recovery, recoveryFraction, SprintCost, BraceCost);

        static Breath Full(float recoveryFraction = 1f) => new(Rates(recoveryFraction));

        // Avanza en pasos de 1/60 s, como un juego a 60 fps.
        static void Run(Breath breath, BreathUse use, float seconds)
        {
            const int Fps = 60;
            int frames = (int)System.Math.Round(seconds * Fps);
            for (int i = 0; i < frames; i++) breath.Tick(use, 1f / Fps);
        }

        // Deja el aliento en cero colgando el tiempo justo.
        static Breath Depleted(float recoveryFraction = 1f)
        {
            Breath breath = Full(recoveryFraction);
            breath.Tick(BreathUse.Hang, Max / HangCost + 1f);
            return breath;
        }

        // Estado inicial

        [Test]
        public void EmpiezaLlenoYPuedeGastarAliento()
        {
            Breath breath = Full();
            Assert.AreEqual(Max, breath.Current, Tolerance);
            Assert.AreEqual(1f, breath.Normalized, Tolerance);
            Assert.IsFalse(breath.Exhausted);
            Assert.IsTrue(breath.CanExert);
        }

        // Gasto

        [Test]
        public void Trepar_GastaSuCostoPorSegundo()
        {
            Breath breath = Full();
            Run(breath, BreathUse.Climb, 2f);
            Assert.AreEqual(Max - 2f * ClimbCost, breath.Current, Tolerance);
        }

        [Test]
        public void Colgar_GastaSuCostoPorSegundo()
        {
            Breath breath = Full();
            Run(breath, BreathUse.Hang, 2f);
            Assert.AreEqual(Max - 2f * HangCost, breath.Current, Tolerance);
        }

        [Test]
        public void Colgar_GastaMenosQueTrepar()
        {
            Breath hanging = Full();
            Breath climbing = Full();
            Run(hanging, BreathUse.Hang, 1f);
            Run(climbing, BreathUse.Climb, 1f);
            Assert.Greater(hanging.Current, climbing.Current);
        }

        [Test]
        public void EnElAire_NiGastaNiRecupera()
        {
            Breath breath = Full();
            Run(breath, BreathUse.Climb, 1f);
            float before = breath.Current;
            Run(breath, BreathUse.None, 3f);
            Assert.AreEqual(before, breath.Current, Tolerance);
        }

        [Test]
        public void TiempoCeroONegativo_NoCambiaNada()
        {
            Breath breath = Full();
            breath.Tick(BreathUse.Climb, 0f);
            breath.Tick(BreathUse.Climb, -1f);
            Assert.AreEqual(Max, breath.Current, Tolerance);
        }

        // Recuperación

        [Test]
        public void DePieEnSuperficiePisable_Recupera()
        {
            Breath breath = Full();
            Run(breath, BreathUse.Climb, 5f); // 50
            Run(breath, BreathUse.Recover, 1f);
            Assert.AreEqual(Max - 5f * ClimbCost + Recovery, breath.Current, Tolerance);
        }

        [Test]
        public void Recuperar_NoPasaDelMaximo()
        {
            Breath breath = Full();
            Run(breath, BreathUse.Climb, 1f);
            Run(breath, BreathUse.Recover, 10f);
            Assert.AreEqual(Max, breath.Current, Tolerance);
        }

        // Agotamiento

        [Test]
        public void AlLlegarACero_SeAgotaYNoBajaDeCero()
        {
            Breath breath = Full();
            Run(breath, BreathUse.Climb, Max / ClimbCost + 2f);
            Assert.AreEqual(0f, breath.Current, Tolerance);
            Assert.IsTrue(breath.Exhausted);
            Assert.IsFalse(breath.CanExert);
        }

        [Test]
        public void JustoAntesDeCero_AunPuedeGastarAliento()
        {
            Breath breath = Full();
            breath.Tick(BreathUse.Climb, Max / ClimbCost - 0.1f);
            Assert.Greater(breath.Current, 0f);
            Assert.IsTrue(breath.CanExert);
        }

        [Test]
        public void Agotado_EnElAire_SigueAgotado()
        {
            Breath breath = Depleted();
            Run(breath, BreathUse.None, 5f);
            Assert.IsTrue(breath.Exhausted);
        }

        [Test]
        public void Agotado_PorDebajoDelUmbral_SigueSinPoderGastarAliento()
        {
            Breath breath = Depleted(recoveryFraction: 0.5f);
            breath.Tick(BreathUse.Recover, 0.4f * Max / Recovery); // 40 de 50
            Assert.IsTrue(breath.Exhausted);
            Assert.IsFalse(breath.CanExert);
        }

        [Test]
        public void Agotado_AlRecuperarElUmbral_PuedeGastarAlientoOtraVez()
        {
            Breath breath = Depleted(recoveryFraction: 0.5f);
            breath.Tick(BreathUse.Recover, 0.51f * Max / Recovery); // 51 de 50
            Assert.IsFalse(breath.Exhausted);
            Assert.IsTrue(breath.CanExert);
        }

        [Test]
        public void Agotado_ConUmbralLleno_EsperaAQueSeLlene()
        {
            Breath breath = Depleted(recoveryFraction: 1f);
            breath.Tick(BreathUse.Recover, 0.99f * Max / Recovery);
            Assert.IsTrue(breath.Exhausted);
            breath.Tick(BreathUse.Recover, 1f);
            Assert.AreEqual(Max, breath.Current, Tolerance);
            Assert.IsFalse(breath.Exhausted);
        }

        [Test]
        public void Agotado_ConUmbralCero_BastaConRecuperarAlgo()
        {
            Breath breath = Depleted(recoveryFraction: 0f);
            breath.Tick(BreathUse.Recover, 1f / 60f);
            Assert.IsFalse(breath.Exhausted);
        }

        [Test]
        public void Rellenar_LlenaYQuitaElAgotamiento()
        {
            Breath breath = Depleted();
            breath.Refill();
            Assert.AreEqual(Max, breath.Current, Tolerance);
            Assert.IsFalse(breath.Exhausted);
        }

        // Correr (B10, issue #45)

        static bool CanSprint(Breath breath) => ClimberTransitions.IsSprinting(
            ClimberState.Walk, sprintWanted: true, hasMoveInput: true, onWalkableGround: true, canExert: breath.CanExert);

        [Test]
        public void Correr_GastaSuCostoPorSegundo()
        {
            Breath breath = Full();
            Run(breath, BreathUse.Sprint, 2f);
            Assert.AreEqual(Max - 2f * SprintCost, breath.Current, Tolerance);
        }

        [Test]
        public void Correr_NoRecupera()
        {
            Breath breath = Full();
            Run(breath, BreathUse.Climb, 5f); // 50
            float before = breath.Current;
            Run(breath, BreathUse.Sprint, 1f);
            Assert.Less(breath.Current, before);
        }

        [Test]
        public void Correr_HastaCero_Agota()
        {
            Breath breath = Full();
            Run(breath, BreathUse.Sprint, Max / SprintCost + 1f);
            Assert.AreEqual(0f, breath.Current, Tolerance);
            Assert.IsTrue(breath.Exhausted);
        }

        [Test]
        public void Agotado_NoPuedeCorrerHastaQueLaBarraSeLlene()
        {
            Breath breath = Depleted(recoveryFraction: 1f);
            Assert.IsFalse(CanSprint(breath));

            breath.Tick(BreathUse.Recover, 0.99f * Max / Recovery);
            Assert.IsFalse(CanSprint(breath), "Con la barra casi llena sigue agotado.");

            breath.Tick(BreathUse.Recover, 1f);
            Assert.IsTrue(CanSprint(breath));
        }

        [Test]
        public void SinCostoDeCorrer_CorrerNoGasta()
        {
            // BreathRates sin el último parámetro: correr cuesta 0.
            var breath = new Breath(new BreathRates(Max, ClimbCost, HangCost, Recovery, 1f));
            Run(breath, BreathUse.Sprint, 2f);
            Assert.AreEqual(Max, breath.Current, Tolerance);
        }

        // Gasto de golpe: el salto en la pared (B9, issue #44)

        [Test]
        public void GastoDeGolpe_SiAlcanza_LoResta()
        {
            Breath breath = Full();
            Assert.IsTrue(breath.CanPay(20f));
            Assert.IsTrue(breath.TrySpend(20f));
            Assert.AreEqual(Max - 20f, breath.Current, Tolerance);
            Assert.IsFalse(breath.Exhausted);
        }

        [Test]
        public void GastoDeGolpe_SiNoAlcanza_NoGastaNada()
        {
            Breath breath = Full();
            Run(breath, BreathUse.Climb, 9f); // quedan 10
            float before = breath.Current;

            Assert.IsFalse(breath.CanPay(20f));
            Assert.IsFalse(breath.TrySpend(20f));
            Assert.AreEqual(before, breath.Current, Tolerance);
            Assert.IsFalse(breath.Exhausted);
        }

        [Test]
        public void GastoDeGolpe_ConTodoLoQueQueda_Agota()
        {
            Breath breath = Full();
            Assert.IsTrue(breath.TrySpend(Max));
            Assert.AreEqual(0f, breath.Current, Tolerance);
            Assert.IsTrue(breath.Exhausted);
        }

        [Test]
        public void GastoDeGolpe_Agotado_NoPuedeAunqueTengaAliento()
        {
            Breath breath = Depleted(recoveryFraction: 1f);
            breath.Tick(BreathUse.Recover, 0.5f * Max / Recovery); // 50, pero sigue agotado hasta llenarse

            Assert.IsFalse(breath.CanPay(20f));
            Assert.IsFalse(breath.TrySpend(20f));
            Assert.AreEqual(0.5f * Max, breath.Current, Tolerance);
        }

        // Ajuste en juego

        [Test]
        public void BajarElMaximo_RecortaElAlientoActual()
        {
            Breath breath = Full();
            breath.Rates = new BreathRates(60f, ClimbCost, HangCost, Recovery, 1f);
            Assert.AreEqual(60f, breath.Current, Tolerance);
            Assert.AreEqual(1f, breath.Normalized, Tolerance);
        }

        [Test]
        public void SubirElMaximo_NoRellena()
        {
            Breath breath = Full();
            breath.Rates = new BreathRates(200f, ClimbCost, HangCost, Recovery, 1f);
            Assert.AreEqual(Max, breath.Current, Tolerance);
            Assert.AreEqual(0.5f, breath.Normalized, Tolerance);
        }

        [Test]
        public void ValoresFueraDeRango_SeRecortan()
        {
            var rates = new BreathRates(100f, -5f, -1f, -2f, 3f);
            Assert.AreEqual(0f, rates.ClimbCost);
            Assert.AreEqual(0f, rates.HangCost);
            Assert.AreEqual(0f, rates.Recovery);
            Assert.AreEqual(1f, rates.RecoveryFraction);
        }

        // Qué hace cada estado con el aliento

        [Test]
        public void Escalar_MoviendoseTrepa() =>
            Assert.AreEqual(BreathUse.Climb, Breath.UseFor(ClimberState.Climb, moved: true, onWalkableGround: false));

        [Test]
        public void Escalar_QuietoCuelga() =>
            Assert.AreEqual(BreathUse.Hang, Breath.UseFor(ClimberState.Climb, moved: false, onWalkableGround: false));

        [Test]
        public void Caminar_EnSueloPisable_Recupera() =>
            Assert.AreEqual(BreathUse.Recover, Breath.UseFor(ClimberState.Walk, moved: true, onWalkableGround: true));

        [Test]
        public void Descansar_EnSueloPisable_Recupera() =>
            Assert.AreEqual(BreathUse.Recover, Breath.UseFor(ClimberState.Rest, moved: false, onWalkableGround: true));

        [Test]
        public void Caminar_EnPendienteNoPisable_NiGastaNiRecupera() =>
            Assert.AreEqual(BreathUse.None, Breath.UseFor(ClimberState.Walk, moved: true, onWalkableGround: false));

        [Test]
        public void Caer_NiGastaNiRecupera() =>
            Assert.AreEqual(BreathUse.None, Breath.UseFor(ClimberState.Fall, moved: true, onWalkableGround: true));

        [Test]
        public void Caminar_Corriendo_GastaEnVezDeRecuperar() =>
            Assert.AreEqual(BreathUse.Sprint,
                            Breath.UseFor(ClimberState.Walk, moved: true, onWalkableGround: true, sprinting: true));

        [Test]
        public void SaltoEnLaPared_NiGastaNiRecuperaEnElVuelo() =>
            Assert.AreEqual(BreathUse.None,
                            Breath.UseFor(ClimberState.WallJump, moved: true, onWalkableGround: false));

        // Aferrarse durante la Sacudida del coloso (S3 · B4, issue #70)

        [Test]
        public void Aferrarse_GastaSuCostoPorSegundo()
        {
            Breath breath = Full();
            Run(breath, BreathUse.Brace, 2f);
            Assert.AreEqual(Max - 2f * BraceCost, breath.Current, Tolerance);
        }

        [Test]
        public void Aferrarse_GastaMasQueTreparYQueColgar()
        {
            Assert.Greater(BraceCost, ClimbCost);
            Assert.Greater(BraceCost, HangCost);
        }

        [Test]
        public void Aferrarse_ConLaBarraLlena_AgotaEnCuatroSegundos()
        {
            Breath breath = Full();
            Run(breath, BreathUse.Brace, 3.9f);
            Assert.IsFalse(breath.Exhausted);
            Run(breath, BreathUse.Brace, 0.2f);
            Assert.IsTrue(breath.Exhausted);
        }

        [Test]
        public void SinCostoDeAferrarse_AferrarseNoGasta()
        {
            // BreathRates sin el último parámetro: aferrarse cuesta 0.
            var breath = new Breath(new BreathRates(Max, ClimbCost, HangCost, Recovery, 1f, SprintCost));
            Run(breath, BreathUse.Brace, 2f);
            Assert.AreEqual(Max, breath.Current, Tolerance);
        }

        [Test]
        public void Escalar_Aferrandose_GastaComoAferrarse()
        {
            Assert.AreEqual(BreathUse.Brace,
                            Breath.UseFor(ClimberState.Climb, moved: false, onWalkableGround: false, bracing: true));
            Assert.AreEqual(BreathUse.Brace,
                            Breath.UseFor(ClimberState.Climb, moved: true, onWalkableGround: false, bracing: true));
        }

        [Test]
        public void Aferrarse_SoloEscalando()
        {
            Assert.AreEqual(BreathUse.Recover,
                            Breath.UseFor(ClimberState.Rest, moved: false, onWalkableGround: true, bracing: true));
            Assert.AreEqual(BreathUse.None,
                            Breath.UseFor(ClimberState.Fall, moved: true, onWalkableGround: true, bracing: true));
        }

        [Test]
        public void ClimbTuning_PorDefecto_AferrarseGasta12PorSegundo()
        {
            var tuning = UnityEngine.ScriptableObject.CreateInstance<ClimbTuning>();
            try
            {
                // Joel pidió el 28 nov 2026 que aferrarse gastara mucho menos (12, no 25); ver el tooltip de
                // shakeGripCostPerSecond en ClimbTuning.
                Assert.AreEqual(12f, tuning.BreathRates.BraceCost, Tolerance);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tuning);
            }
        }

        // Sostener a un compañero colgado (GDD 4.2, 21 dic 2026): el tirón y la tensión se pierden aunque no alcance.
        [Test]
        public void Drain_TakesWhatItCanAndExhaustsAtZero()
        {
            Breath breath = Full();
            breath.Drain(15f);
            Assert.AreEqual(85f, breath.Current, Tolerance);
            Assert.IsFalse(breath.Exhausted);
            breath.Drain(-5f);
            Assert.AreEqual(85f, breath.Current, Tolerance, "una cantidad negativa no recupera");
            breath.Drain(200f);
            Assert.AreEqual(0f, breath.Current, Tolerance, "no baja de cero");
            Assert.IsTrue(breath.Exhausted, "sin aliento queda agotado y, agarrado, se suelta");
        }
    }
}
