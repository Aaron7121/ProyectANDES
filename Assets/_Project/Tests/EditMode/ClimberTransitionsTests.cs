using ANDES.Player;
using NUnit.Framework;

namespace ANDES.Tests
{
    /// <summary>
    /// B4 (issue #30) y B8 (issue #49): máquina de estados explícita Caminar, Escalar, Descansar y Caer. Descansar es
    /// estar de pie y quieto sobre cualquier superficie pisable (ADR-008); soltarse sobre algo pisable pone de pie.
    /// B9 (issue #44) añade el salto en la pared, que no termina la escalada, y B10 (issue #45) cuándo se corre. La
    /// Sacudida del coloso (S3 · B4, issue #70) respeta el apoyo de quien está de pie y deja aferrarse a quien está agarrado.
    /// </summary>
    public class ClimberTransitionsTests
    {
        const ClimberState Walk = ClimberState.Walk;
        const ClimberState Fall = ClimberState.Fall;
        const ClimberState Climb = ClimberState.Climb;
        const ClimberState Rest = ClimberState.Rest;
        const ClimberState WallJump = ClimberState.WallJump;

        // Punto de partida de cada caso: de pie en suelo pisable, con un agarre válido y sin pedir nada.
        static ClimberSignals Calm => new()
        {
            Grounded = true,
            OnWalkableGround = true,
            AnchorValid = true,
            GripHeld = true,
        };

        static ClimberState Next(ClimberState from, ClimberSignals s) => ClimberTransitions.Next(from, s);

        // Caminar

        [Test]
        public void Caminar_MoviendoseEnSueloPisable_SigueCaminando()
        {
            ClimberSignals s = Calm;
            s.HasMoveInput = true;
            Assert.AreEqual(Walk, Next(Walk, s));
        }

        [Test] public void Caminar_QuietoEnSueloPisable_Descansa() => Assert.AreEqual(Rest, Next(Walk, Calm));

        [Test]
        public void PendienteNoPisable_CaeSinDescansarNiAterrizar([Values(Walk, Rest, Fall)] ClimberState from)
        {
            ClimberSignals s = Calm;
            s.OnWalkableGround = false;
            Assert.AreEqual(Fall, Next(from, s));
        }

        [Test]
        public void Caminar_Salta_Cae()
        {
            ClimberSignals s = Calm;
            s.Jump = true;
            Assert.AreEqual(Fall, Next(Walk, s));
        }

        [Test]
        public void Caminar_PierdeElSuelo_Cae()
        {
            ClimberSignals s = Calm;
            s.Grounded = false;
            Assert.AreEqual(Fall, Next(Walk, s));
        }

        [Test]
        public void Caminar_ConAgarreYClimbableAlAlcance_Escala()
        {
            ClimberSignals s = Calm;
            s.HasMoveInput = true;
            s.GripReachable = true;
            Assert.AreEqual(Climb, Next(Walk, s));
        }

        [Test]
        public void Caminar_SaltarGanaAAgarrarse()
        {
            ClimberSignals s = Calm;
            s.Jump = true;
            s.GripReachable = true;
            Assert.AreEqual(Fall, Next(Walk, s));
        }

        // Caer

        [Test]
        public void Caer_EnElAire_SigueCayendo()
        {
            ClimberSignals s = Calm;
            s.Grounded = false;
            Assert.AreEqual(Fall, Next(Fall, s));
        }

        [Test] public void Caer_TocaSuelo_Camina() => Assert.AreEqual(Walk, Next(Fall, Calm));

        [Test]
        public void Caer_TocaSueloSubiendo_SigueCayendo()
        {
            ClimberSignals s = Calm;
            s.Rising = true;
            Assert.AreEqual(Fall, Next(Fall, s));
        }

        [Test]
        public void Caer_ConAgarreYClimbableAlAlcance_Escala()
        {
            ClimberSignals s = Calm;
            s.Grounded = false;
            s.GripReachable = true;
            Assert.AreEqual(Climb, Next(Fall, s));
        }

        [Test]
        public void Caer_SaltoEnTiempoCoyote_SigueCayendo()
        {
            ClimberSignals s = Calm;
            s.Grounded = false;
            s.Jump = true;
            s.GripReachable = true;
            Assert.AreEqual(Fall, Next(Fall, s));
        }

        // Escalar

        [Test] public void Escalar_ConAgarre_SigueEscalando() => Assert.AreEqual(Climb, Next(Climb, Calm));

        [Test]
        public void Escalar_SueltaElAgarre_Cae()
        {
            ClimberSignals s = Calm;
            s.GripHeld = false;
            Assert.AreEqual(Fall, Next(Climb, s));
        }

        [Test]
        public void Escalar_Salta_SeSueltaYCae()
        {
            ClimberSignals s = Calm;
            s.Jump = true;
            Assert.AreEqual(Fall, Next(Climb, s));
        }

        [Test]
        public void Escalar_LaSuperficieDesaparece_Cae()
        {
            ClimberSignals s = Calm;
            s.AnchorValid = false;
            s.ReachedTop = true;
            Assert.AreEqual(Fall, Next(Climb, s));
        }

        [Test]
        public void Escalar_CoronaAlgoPisableNoEscalable_Camina()
        {
            // Si lo de arriba es escalable el motor no marca ReachedTop: pasa por el borde agarrado (B8, #49).
            ClimberSignals s = Calm;
            s.ReachedTop = true;
            Assert.AreEqual(Walk, Next(Climb, s));
        }

        // Escalar: soltarse sobre algo pisable (B8, issue #49)

        [Test]
        public void Escalar_SueltaElAgarreConAlgoPisableDebajo_SePoneDePie()
        {
            ClimberSignals s = Calm;
            s.GripHeld = false;
            s.CanStandUp = true;
            Assert.AreEqual(Walk, Next(Climb, s));
        }

        [Test]
        public void Escalar_SinAlientoConAlgoPisableDebajo_SePoneDePie()
        {
            ClimberSignals s = Calm;
            s.OutOfBreath = true;
            s.CanStandUp = true;
            Assert.AreEqual(Walk, Next(Climb, s));
        }

        [Test]
        public void Escalar_SaltaConAlgoPisableDebajo_SeSueltaYCae()
        {
            // Saltar siempre suelta con impulso, aunque pudiera ponerse de pie.
            ClimberSignals s = Calm;
            s.Jump = true;
            s.CanStandUp = true;
            Assert.AreEqual(Fall, Next(Climb, s));
        }

        [Test]
        public void Escalar_ConAgarre_NoSePoneDePieAunqueHayaSueloDebajo()
        {
            // Agarrado sobre un suelo escalable no se levanta solo: hay que soltar.
            ClimberSignals s = Calm;
            s.CanStandUp = true;
            Assert.AreEqual(Climb, Next(Climb, s));
        }

        [Test]
        public void Escalar_BajaHastaElSuelo_Camina()
        {
            ClimberSignals s = Calm;
            s.ReachedGround = true;
            Assert.AreEqual(Walk, Next(Climb, s));
        }

        [Test]
        public void Escalar_ColgadoCercaDelSuelo_SigueEscalando()
        {
            // Solo baja a Caminar si trepa hacia abajo hasta tocar suelo, no por tenerlo cerca.
            Assert.AreEqual(Climb, Next(Climb, Calm));
        }

        // Escalar y aliento (B5, issue #31)

        [Test]
        public void Escalar_SinAliento_Cae()
        {
            ClimberSignals s = Calm;
            s.OutOfBreath = true;
            Assert.AreEqual(Fall, Next(Climb, s));
        }

        [Test]
        public void Escalar_SinAlientoAlCoronar_Camina()
        {
            // Si el aliento se acaba en el mismo movimiento que corona, el jugador ya llegó.
            ClimberSignals s = Calm;
            s.OutOfBreath = true;
            s.ReachedTop = true;
            Assert.AreEqual(Walk, Next(Climb, s));
        }

        [Test]
        public void Escalar_SinAlientoAlTocarSuelo_Camina()
        {
            ClimberSignals s = Calm;
            s.OutOfBreath = true;
            s.ReachedGround = true;
            Assert.AreEqual(Walk, Next(Climb, s));
        }

        [Test]
        public void Descansar_Agotado_SigueDescansando()
        {
            // Agotado solo impide agarrarse; de pie no cambia nada.
            ClimberSignals s = Calm;
            s.OutOfBreath = true;
            Assert.AreEqual(Rest, Next(Rest, s));
        }

        // Descansar

        [Test]
        public void Descansar_Quieto_SigueDescansandoSinAgarre()
        {
            ClimberSignals s = Calm;
            s.GripHeld = false;
            Assert.AreEqual(Rest, Next(Rest, s));
        }

        [Test]
        public void Descansar_SeMueve_Camina()
        {
            ClimberSignals s = Calm;
            s.HasMoveInput = true;
            Assert.AreEqual(Walk, Next(Rest, s));
        }

        [Test]
        public void Descansar_ElSueloDejaDeSerPisable_PuedeAgarrarse()
        {
            ClimberSignals s = Calm;
            s.OnWalkableGround = false;
            s.GripReachable = true;
            Assert.AreEqual(Climb, Next(Rest, s));
        }

        [Test]
        public void Descansar_Salta_Cae()
        {
            ClimberSignals s = Calm;
            s.Jump = true;
            Assert.AreEqual(Fall, Next(Rest, s));
        }

        [Test]
        public void Descansar_PierdeElSuelo_Cae()
        {
            ClimberSignals s = Calm;
            s.Grounded = false;
            Assert.AreEqual(Fall, Next(Rest, s));
        }

        [Test]
        public void Descansar_ConAgarreYClimbableAlAlcance_Escala()
        {
            ClimberSignals s = Calm;
            s.GripReachable = true;
            s.HasMoveInput = true;
            Assert.AreEqual(Climb, Next(Rest, s));
        }

        // Salto en la pared (B9, issue #44)

        [Test]
        public void Escalar_SueltaLaCargaDeUnSaltoConDireccion_SaltaPorLaPared()
        {
            ClimberSignals s = Calm;
            s.HasMoveInput = true;
            s.WallJump = true;
            Assert.AreEqual(WallJump, Next(Climb, s));
        }

        [Test]
        public void Escalar_SaltaSinDireccion_SeSueltaComoSiempre()
        {
            // Soltarse gana aunque en el mismo frame hubiera un salto en la pared preparado.
            ClimberSignals s = Calm;
            s.Jump = true;
            s.WallJump = true;
            Assert.AreEqual(Fall, Next(Climb, s));
        }

        [Test]
        public void Escalar_SueltaElAgarreAlSaltarPorLaPared_Cae()
        {
            ClimberSignals s = Calm;
            s.WallJump = true;
            s.GripHeld = false;
            Assert.AreEqual(Fall, Next(Climb, s));
        }

        [Test]
        public void Escalar_AgotadoAlSaltarPorLaPared_Cae()
        {
            ClimberSignals s = Calm;
            s.WallJump = true;
            s.OutOfBreath = true;
            Assert.AreEqual(Fall, Next(Climb, s));
        }

        [Test]
        public void Escalar_SueltaLaCargaDeUnSaltoHaciaAbajo_SaleHaciaAtrasYCae()
        {
            ClimberSignals s = Calm;
            s.HasMoveInput = true;
            s.BackJump = true;
            Assert.AreEqual(Fall, Next(Climb, s));
        }

        [Test]
        public void Escalar_SaltoHaciaAtrasConAlgoPisableDebajo_CaeIgual()
        {
            // Como soltarse con salto: sale con impulso aunque pudiera ponerse de pie.
            ClimberSignals s = Calm;
            s.BackJump = true;
            s.CanStandUp = true;
            Assert.AreEqual(Fall, Next(Climb, s));
        }

        [Test] public void Salto_EnVuelo_SigueSaltando() => Assert.AreEqual(WallJump, Next(WallJump, Calm));

        [Test]
        public void Salto_EnVueloSinAgarre_SigueSaltando()
        {
            // El agarre solo cuenta al terminar el vuelo (GDD 4.1).
            ClimberSignals s = Calm;
            s.GripHeld = false;
            Assert.AreEqual(WallJump, Next(WallJump, s));
        }

        [Test]
        public void Salto_EnVueloPulsaSaltar_NoSeSuelta()
        {
            ClimberSignals s = Calm;
            s.Jump = true;
            Assert.AreEqual(WallJump, Next(WallJump, s));
        }

        [Test]
        public void Salto_TerminaAgarrado_VuelveAEscalar()
        {
            ClimberSignals s = Calm;
            s.WallJumpEnded = true;
            s.WallJumpLanded = true;
            Assert.AreEqual(Climb, Next(WallJump, s));
        }

        [Test]
        public void Salto_TerminaSinAgarrarse_Cae()
        {
            ClimberSignals s = Calm;
            s.WallJumpEnded = true;
            Assert.AreEqual(Fall, Next(WallJump, s));
        }

        [Test]
        public void Salto_LaSuperficieDesaparece_Cae()
        {
            ClimberSignals s = Calm;
            s.AnchorValid = false;
            Assert.AreEqual(Fall, Next(WallJump, s));

            s.WallJumpEnded = true;
            s.WallJumpLanded = true;
            Assert.AreEqual(Fall, Next(WallJump, s), "Aunque acabara de agarrarse.");
        }

        [Test]
        public void SoloEscalarYElSaltoEnLaParedVanSujetosALaSuperficie()
        {
            Assert.IsTrue(ClimberTransitions.IsAttached(Climb));
            Assert.IsTrue(ClimberTransitions.IsAttached(WallJump));
            Assert.IsFalse(ClimberTransitions.IsAttached(Walk));
            Assert.IsFalse(ClimberTransitions.IsAttached(Rest));
            Assert.IsFalse(ClimberTransitions.IsAttached(Fall));
        }

        // Coronar con duración

        [Test]
        public void Coronar_SiDura_PasaPorCoronarAntesDeCaminar()
        {
            ClimberSignals s = Calm;
            s.ReachedTop = true;
            Assert.AreEqual(Walk, Next(Climb, s), "Sin duración, de golpe como antes.");
            s.StandTakesTime = true;
            Assert.AreEqual(ClimberState.Mantle, Next(Climb, s));
        }

        [Test]
        public void Coronar_SoltarseTumbadoSobreAlgoPisable_SeLevanta()
        {
            ClimberSignals s = Calm;
            s.GripHeld = false;
            s.CanStandUp = s.StandTakesTime = true;
            Assert.AreEqual(ClimberState.Mantle, Next(Climb, s));
        }

        [Test]
        public void Coronar_BajarAUnSuelo_NuncaTarda()
        {
            ClimberSignals s = Calm;
            s.ReachedGround = s.StandTakesTime = true;
            Assert.AreEqual(Walk, Next(Climb, s));
        }

        [Test]
        public void Coronar_SigueHastaTerminar_AunqueSuelteElAgarreOSalte()
        {
            ClimberSignals s = Calm;
            s.GripHeld = false;
            s.Jump = s.OutOfBreath = s.GripReachable = true;
            s.Grounded = s.OnWalkableGround = false;
            Assert.AreEqual(ClimberState.Mantle, Next(ClimberState.Mantle, s));
            s.MantleEnded = true;
            Assert.AreEqual(Walk, Next(ClimberState.Mantle, s));
        }

        [Test]
        public void Coronar_LaSuperficieDesaparece_CaeYCuentaComoAgarrePerdido()
        {
            ClimberSignals s = Calm;
            s.AnchorValid = false;
            s.MantleEnded = true;
            Assert.AreEqual(Fall, Next(ClimberState.Mantle, s));
            Assert.IsTrue(ClimberTransitions.IsGripLoss(ClimberState.Mantle, Fall, s));
        }

        [Test]
        public void Coronar_VaConLaSuperficiePeroYaNoEstaSujeto()
        {
            Assert.IsFalse(ClimberTransitions.IsAttached(ClimberState.Mantle));
            Assert.IsTrue(ClimberTransitions.RidesSurface(ClimberState.Mantle));
            Assert.IsTrue(ClimberTransitions.RidesSurface(Climb));
            Assert.IsFalse(ClimberTransitions.RidesSurface(Walk));
        }

        [Test]
        public void Coronar_VaElUltimo_PorqueSuValorViajaPorLaRed()
        {
            Assert.AreEqual((int)ClimberState.Hang + 1, (int)ClimberState.Mantle);
            Assert.AreEqual((int)ClimberState.Mantle + 1, System.Enum.GetValues(typeof(ClimberState)).Length);
        }

        // Correr (B10, issue #45)

        static bool Sprinting(ClimberState state = Walk, bool wanted = true, bool moving = true, bool walkable = true,
                              bool canExert = true) =>
            ClimberTransitions.IsSprinting(state, wanted, moving, walkable, canExert);

        [Test] public void Correr_CaminandoConEntradaEnSueloPisable_Corre() => Assert.IsTrue(Sprinting());

        [Test] public void Correr_SinPedirlo_NoCorre() => Assert.IsFalse(Sprinting(wanted: false));

        [Test] public void Correr_SinEntradaDeMovimiento_NoCorre() => Assert.IsFalse(Sprinting(moving: false));

        [Test] public void Correr_EnPendienteNoPisable_NoCorre() => Assert.IsFalse(Sprinting(walkable: false));

        [Test] public void Correr_Agotado_NoCorre() => Assert.IsFalse(Sprinting(canExert: false));

        [Test]
        public void Correr_SoloCaminando()
        {
            Assert.IsFalse(Sprinting(Rest));
            Assert.IsFalse(Sprinting(Fall));
            Assert.IsFalse(Sprinting(Climb));
            Assert.IsFalse(Sprinting(WallJump));
        }

        // Sacudida del coloso (S3 · B4, issue #70; ADR-020)

        [Test]
        public void DePie_AgarrarseAlAlcanceGana()
        {
            ClimberSignals s = Calm;
            s.GripReachable = true;
            Assert.AreEqual(Climb, Next(Walk, s));
            Assert.AreEqual(Climb, Next(Rest, s));
        }

        [Test]
        public void Aferrandose_ConAgarre_SigueEscalando()
        {
            ClimberSignals s = Calm;
            s.Bracing = true;
            s.HasMoveInput = true;
            Assert.AreEqual(Climb, Next(Climb, s));
        }

        [Test]
        public void Aferrandose_Saltar_NoHaceNada()
        {
            ClimberSignals s = Calm;
            s.Bracing = true;
            s.Jump = true;
            Assert.AreEqual(Climb, Next(Climb, s), "soltarse con salto");

            s = Calm;
            s.Bracing = true;
            s.HasMoveInput = true;
            s.WallJump = true;
            Assert.AreEqual(Climb, Next(Climb, s), "salto en la pared");

            s = Calm;
            s.Bracing = true;
            s.HasMoveInput = true;
            s.BackJump = true;
            Assert.AreEqual(Climb, Next(Climb, s), "salto hacia atrás");
        }

        [Test]
        public void Aferrandose_SinAliento_SeSuelta()
        {
            ClimberSignals s = Calm;
            s.Bracing = true;
            s.OutOfBreath = true;
            Assert.AreEqual(Fall, Next(Climb, s));
            s.CanStandUp = true;
            Assert.AreEqual(Walk, Next(Climb, s), "con algo pisable debajo se pone de pie");
        }

        [Test]
        public void Aferrandose_SueltaElAgarre_Cae()
        {
            ClimberSignals s = Calm;
            s.Bracing = true;
            s.GripHeld = false;
            Assert.AreEqual(Fall, Next(Climb, s));
        }

        [Test]
        public void Aferrandose_LaSuperficieDesaparece_Cae()
        {
            ClimberSignals s = Calm;
            s.Bracing = true;
            s.AnchorValid = false;
            Assert.AreEqual(Fall, Next(Climb, s));
        }

        // Coronar sin agarrarse, al correr o saltar hacia un borde (Joel, 25 dic 2026).
        [TestCase(ClimberState.Walk)]
        [TestCase(ClimberState.Fall)]
        public void BordeDelante_CoronaSolo(ClimberState from)
        {
            ClimberSignals s = Calm;
            s.HasMoveInput = true;
            s.LedgeAhead = true;
            Assert.AreEqual(ClimberState.Mantle, Next(from, s));
            s.GripReachable = s.GripHeld = true;
            Assert.AreEqual(ClimberState.Mantle, Next(from, s), "El motor ya descarta el borde si prefiere agarrarse.");
            s.Jump = true;
            Assert.AreEqual(Fall, Next(from, s), "Saltar manda.");
        }

        [Test]
        public void Escalando_ElBordeDeDelanteNoCuenta()
        {
            ClimberSignals s = Calm;
            s.GripHeld = s.AnchorValid = s.LedgeAhead = true;
            Assert.AreEqual(Climb, Next(Climb, s));
        }
    }
}
