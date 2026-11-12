using ANDES.Player;
using NUnit.Framework;

namespace ANDES.Tests
{
    /// <summary>
    /// B9 (issue #44): el salto en la pared. Un toque de saltar con el stick inclinado da el salto corto; mantenerlo
    /// carga uno más largo y más caro, en proporción a la carga, que sale al soltar (GDD 4.1). Si el aliento no alcanza
    /// salta con la carga que puede pagar y, si no alcanza ni para el corto, no salta. En modo alternar un toque empieza
    /// la carga y otro la suelta (GDD 8). Los números son los iniciales del GDD 4.6, pero se pasan a mano: las pruebas
    /// no dependen del asset ClimbTuning. Las transiciones del estado están en <see cref="ClimberTransitionsTests"/>.
    /// </summary>
    public class WallJumpTests
    {
        const float Tolerance = 1e-4f;
        const float MaxBreath = 100f;
        const float Dt = 1f / 60f;

        // GDD 4.6: 2 m por el 20 % del aliento; al máximo (1 s de carga), 4 m por el 40 %. Toque: hasta 0,2 s. 6 m/s.
        static WallJumpRates Rates => new(distance: 2f, cost: 0.2f, chargedDistance: 4f, chargedCost: 0.4f,
                                          chargeTime: 1f, tapTime: 0.2f, speed: 6f);

        // Un frame pulsando saltar (flanco), uno manteniéndolo y uno con el botón suelto.
        static bool Press(WallJumpCharge charge, PressMode mode, bool canStart = true) =>
            charge.Tick(mode, held: true, pressedThisFrame: true, canStart, Dt);

        static bool Keep(WallJumpCharge charge, PressMode mode) =>
            charge.Tick(mode, held: true, pressedThisFrame: false, canStart: true, Dt);

        static bool Idle(WallJumpCharge charge, PressMode mode) =>
            charge.Tick(mode, held: false, pressedThisFrame: false, canStart: true, Dt);

        // Carga y cuánto vale

        [Test]
        public void Carga_HastaElTiempoDeToque_EsCero()
        {
            Assert.AreEqual(0f, Rates.ChargeAfter(0f), Tolerance);
            Assert.AreEqual(0f, Rates.ChargeAfter(0.1f), Tolerance);
            Assert.AreEqual(0f, Rates.ChargeAfter(0.2f), Tolerance);
        }

        [Test]
        public void Carga_CreceEnLineaRectaHastaElMaximo()
        {
            Assert.AreEqual(0.5f, Rates.ChargeAfter(0.6f), Tolerance);
            Assert.AreEqual(1f, Rates.ChargeAfter(1f), Tolerance);
        }

        [Test]
        public void Carga_PasadoElTiempoMaximo_NoPasaDeUno() => Assert.AreEqual(1f, Rates.ChargeAfter(5f), Tolerance);

        [Test]
        public void SaltoCorto_Son2MetrosPorEl20PorCiento()
        {
            Assert.AreEqual(2f, Rates.DistanceFor(0f), Tolerance);
            Assert.AreEqual(20f, Rates.CostFor(0f, MaxBreath), Tolerance);
        }

        [Test]
        public void SaltoCargadoAlMaximo_Son4MetrosPorEl40PorCiento()
        {
            Assert.AreEqual(4f, Rates.DistanceFor(1f), Tolerance);
            Assert.AreEqual(40f, Rates.CostFor(1f, MaxBreath), Tolerance);
        }

        [Test]
        public void DistanciaYCosto_CrecenEnProporcionALaCarga()
        {
            Assert.AreEqual(3f, Rates.DistanceFor(0.5f), Tolerance);
            Assert.AreEqual(30f, Rates.CostFor(0.5f, MaxBreath), Tolerance);
        }

        [Test]
        public void ElCosto_EsUnaFraccionDelAlientoMaximo() =>
            Assert.AreEqual(40f, Rates.CostFor(0f, 200f), Tolerance);

        [Test]
        public void CargaFueraDeRango_SeRecorta()
        {
            Assert.AreEqual(2f, Rates.DistanceFor(-1f), Tolerance);
            Assert.AreEqual(4f, Rates.DistanceFor(3f), Tolerance);
            Assert.AreEqual(40f, Rates.CostFor(3f, MaxBreath), Tolerance);
        }

        // Pagar el salto

        [Test]
        public void ConAlientoDeSobra_SaltaConLoQueCargo()
        {
            Assert.IsTrue(Rates.TryAfford(1f, MaxBreath, MaxBreath, out float affordable));
            Assert.AreEqual(1f, affordable, Tolerance);
        }

        [Test]
        public void SiNoAlcanzaParaLaCarga_SaltaConLaQuePuedePagar()
        {
            // Cargó al máximo (40) con 30 de aliento: sale la carga que cuesta 30, la mitad.
            Assert.IsTrue(Rates.TryAfford(1f, 30f, MaxBreath, out float affordable));
            Assert.AreEqual(0.5f, affordable, Tolerance);
            Assert.AreEqual(30f, Rates.CostFor(affordable, MaxBreath), Tolerance);
            Assert.AreEqual(3f, Rates.DistanceFor(affordable), Tolerance);
        }

        [Test]
        public void SiAlcanzaParaLaCarga_NoLaRecorta()
        {
            Assert.IsTrue(Rates.TryAfford(0.25f, 30f, MaxBreath, out float affordable));
            Assert.AreEqual(0.25f, affordable, Tolerance);
        }

        [Test]
        public void ConLoJustoParaElSaltoCorto_SaltaSinCarga()
        {
            Assert.IsTrue(Rates.TryAfford(1f, 20f, MaxBreath, out float affordable));
            Assert.AreEqual(0f, affordable, Tolerance);
        }

        [Test]
        public void SiNoAlcanzaNiParaElSaltoCorto_NoSalta()
        {
            Assert.IsFalse(Rates.TryAfford(0f, 19.9f, MaxBreath, out _));
            Assert.IsFalse(Rates.TryAfford(1f, 19.9f, MaxBreath, out _));
        }

        [Test]
        public void SiCargarNoCuestaMas_LaCargaNoSeRecorta()
        {
            var flat = new WallJumpRates(2f, 0.2f, 4f, 0.2f, 1f, 0.2f, 6f);
            Assert.IsTrue(flat.TryAfford(1f, 20f, MaxBreath, out float affordable));
            Assert.AreEqual(1f, affordable, Tolerance);
        }

        [Test]
        public void ValoresFueraDeRango_SeRecortan()
        {
            var rates = new WallJumpRates(distance: 2f, cost: 0.5f, chargedDistance: 1f, chargedCost: 0.2f,
                                          chargeTime: 1f, tapTime: 3f, speed: 0f);
            Assert.AreEqual(2f, rates.ChargedDistance, Tolerance, "Cargar nunca acorta el salto.");
            Assert.AreEqual(0.5f, rates.ChargedCost, Tolerance, "Ni lo abarata.");
            Assert.AreEqual(1f, rates.TapTime, Tolerance, "El toque no dura más que la carga máxima.");
            Assert.Greater(rates.Speed, 0f);
        }

        // Cargar manteniendo el botón

        [Test]
        public void EmpiezaSinCargar()
        {
            var charge = new WallJumpCharge();
            Assert.IsFalse(charge.Charging);
            Assert.AreEqual(0f, charge.Seconds, Tolerance);
        }

        [Test]
        public void Mantener_PulsarEmpiezaLaCargaSinSaltar()
        {
            var charge = new WallJumpCharge();
            Assert.IsFalse(Press(charge, PressMode.Hold));
            Assert.IsTrue(charge.Charging);
            Assert.AreEqual(0f, charge.Seconds, Tolerance);
        }

        [Test]
        public void Mantener_CargaMientrasSeMantieneYSaleAlSoltar()
        {
            var charge = new WallJumpCharge();
            Press(charge, PressMode.Hold);
            for (int i = 0; i < 30; i++) Assert.IsFalse(Keep(charge, PressMode.Hold));
            Assert.AreEqual(30 * Dt, charge.Seconds, Tolerance);

            Assert.IsTrue(Idle(charge, PressMode.Hold), "Al soltar el botón sale el salto.");
            Assert.IsFalse(charge.Charging);
            Assert.AreEqual(30 * Dt, charge.Seconds, Tolerance, "La carga con la que salió sigue disponible.");
            Assert.IsFalse(Idle(charge, PressMode.Hold), "Solo sale una vez.");
        }

        [Test]
        public void Mantener_UnToqueDaElSaltoCorto()
        {
            var charge = new WallJumpCharge();
            Press(charge, PressMode.Hold);
            for (int i = 0; i < 5; i++) Keep(charge, PressMode.Hold); // 83 ms: menos que el tiempo de toque
            Assert.IsTrue(Idle(charge, PressMode.Hold));

            float amount = Rates.ChargeAfter(charge.Seconds);
            Assert.AreEqual(2f, Rates.DistanceFor(amount), Tolerance);
            Assert.AreEqual(20f, Rates.CostFor(amount, MaxBreath), Tolerance);
        }

        [Test]
        public void Mantener_UnSegundoDaElSaltoMaximo()
        {
            var charge = new WallJumpCharge();
            Press(charge, PressMode.Hold);
            for (int i = 0; i < 61; i++) Keep(charge, PressMode.Hold);
            Assert.IsTrue(Idle(charge, PressMode.Hold));

            float amount = Rates.ChargeAfter(charge.Seconds);
            Assert.AreEqual(4f, Rates.DistanceFor(amount), Tolerance);
            Assert.AreEqual(40f, Rates.CostFor(amount, MaxBreath), Tolerance);
        }

        [Test]
        public void Mantener_PulsarYSoltarEnElMismoFrame_SaleAlSiguiente()
        {
            var charge = new WallJumpCharge();
            Assert.IsFalse(charge.Tick(PressMode.Hold, held: false, pressedThisFrame: true, canStart: true, Dt));
            Assert.IsTrue(charge.Charging);
            Assert.IsTrue(Idle(charge, PressMode.Hold));
            Assert.AreEqual(0f, charge.Seconds, Tolerance);
        }

        [Test]
        public void SinDireccionOSinAliento_PulsarNoEmpiezaLaCarga()
        {
            var charge = new WallJumpCharge();
            Assert.IsFalse(Press(charge, PressMode.Hold, canStart: false));
            Assert.IsFalse(charge.Charging);

            // Seguir manteniendo no la empieza después: hace falta otra pulsación.
            for (int i = 0; i < 10; i++) Assert.IsFalse(Keep(charge, PressMode.Hold));
            Assert.IsFalse(charge.Charging);
            Assert.IsFalse(Idle(charge, PressMode.Hold), "Y soltar no lanza ningún salto.");
        }

        [Test]
        public void OtraCarga_EmpiezaDeCero()
        {
            var charge = new WallJumpCharge();
            Press(charge, PressMode.Hold);
            for (int i = 0; i < 30; i++) Keep(charge, PressMode.Hold);
            Idle(charge, PressMode.Hold);

            Press(charge, PressMode.Hold);
            Assert.IsTrue(charge.Charging);
            Assert.AreEqual(0f, charge.Seconds, Tolerance);
        }

        // Cargar en modo alternar (GDD 8)

        [Test]
        public void Alternar_UnToqueEmpiezaYSigueCargandoSinMantener()
        {
            var charge = new WallJumpCharge();
            Assert.IsFalse(Press(charge, PressMode.Toggle));
            for (int i = 0; i < 30; i++) Assert.IsFalse(Idle(charge, PressMode.Toggle));
            Assert.IsTrue(charge.Charging, "Cargar no exige mantener el botón.");
            Assert.AreEqual(30 * Dt, charge.Seconds, Tolerance);
        }

        [Test]
        public void Alternar_OtroToqueSueltaLaCarga()
        {
            var charge = new WallJumpCharge();
            Press(charge, PressMode.Toggle);
            for (int i = 0; i < 30; i++) Idle(charge, PressMode.Toggle);

            Assert.IsTrue(Press(charge, PressMode.Toggle));
            Assert.IsFalse(charge.Charging);
            Assert.AreEqual(30 * Dt, charge.Seconds, Tolerance);
        }

        [Test]
        public void Alternar_MantenerElBotonNoSueltaLaCarga()
        {
            var charge = new WallJumpCharge();
            Press(charge, PressMode.Toggle);
            for (int i = 0; i < 30; i++) Assert.IsFalse(Keep(charge, PressMode.Toggle));
            Assert.IsFalse(Idle(charge, PressMode.Toggle), "Soltar el botón tampoco: hace falta otro toque.");
            Assert.IsTrue(charge.Charging);
        }

        [Test]
        public void Alternar_DosToquesSeguidosDanElSaltoCorto()
        {
            var charge = new WallJumpCharge();
            Press(charge, PressMode.Toggle);
            for (int i = 0; i < 6; i++) Idle(charge, PressMode.Toggle); // 100 ms entre toques
            Assert.IsTrue(Press(charge, PressMode.Toggle));
            Assert.AreEqual(0f, Rates.ChargeAfter(charge.Seconds), Tolerance);
        }

        [Test]
        public void Alternar_ElSegundoToqueSueltaAunqueYaNoPuedaEmpezarOtra()
        {
            // Durante la carga el stick puede estar suelto: el segundo toque suelta igual.
            var charge = new WallJumpCharge();
            Press(charge, PressMode.Toggle);
            Assert.IsTrue(Press(charge, PressMode.Toggle, canStart: false));
        }

        // Cancelar

        [Test]
        public void CambiarDeModoAMitadDeLaCarga_LaCancela()
        {
            var charge = new WallJumpCharge();
            Press(charge, PressMode.Hold);
            for (int i = 0; i < 10; i++) Keep(charge, PressMode.Hold);

            Assert.IsFalse(Keep(charge, PressMode.Toggle), "No sale ningún salto que el jugador no pidió.");
            Assert.IsFalse(charge.Charging);
            Assert.AreEqual(0f, charge.Seconds, Tolerance);
        }

        [Test]
        public void Cancelar_OlvidaLaCarga()
        {
            var charge = new WallJumpCharge();
            Press(charge, PressMode.Hold);
            for (int i = 0; i < 10; i++) Keep(charge, PressMode.Hold);

            charge.Cancel();
            Assert.IsFalse(charge.Charging);
            Assert.AreEqual(0f, charge.Seconds, Tolerance);
            Assert.IsFalse(Idle(charge, PressMode.Hold), "Soltar el botón después no lanza nada.");
        }

        // Salto hacia atrás: el stick hacia abajo (decidido por Joel el 12 nov 2026)

        const float BackAngle = 30f;

        [Test] public void Atras_StickAbajo_EsSaltoHaciaAtras() => Assert.IsTrue(BackJump.IsAimedBack(0f, -1f, BackAngle));

        [Test]
        public void Atras_AbajoUnPocoTorcido_SigueSiendoHaciaAtras() =>
            Assert.IsTrue(BackJump.IsAimedBack(0.3f, -1f, BackAngle)); // unos 17°

        [Test]
        public void Atras_DiagonalHaciaAbajo_EsSaltoPorLaPared()
        {
            Assert.IsFalse(BackJump.IsAimedBack(-0.7071f, -0.7071f, BackAngle));
            Assert.IsFalse(BackJump.IsAimedBack(0.7071f, -0.7071f, BackAngle));
        }

        [Test]
        public void Atras_OtrasDirecciones_NoSonHaciaAtras()
        {
            Assert.IsFalse(BackJump.IsAimedBack(0f, 1f, BackAngle));
            Assert.IsFalse(BackJump.IsAimedBack(1f, 0f, BackAngle));
            Assert.IsFalse(BackJump.IsAimedBack(-1f, 0f, BackAngle));
            Assert.IsFalse(BackJump.IsAimedBack(0f, 0f, BackAngle), "Sin dirección es soltarse, no saltar.");
        }

        [Test]
        public void Atras_SoloCuentaLaDireccionNoLaInclinacion() =>
            Assert.IsTrue(BackJump.IsAimedBack(0f, -0.3f, BackAngle));

        [Test]
        public void Atras_LaVelocidadCreceConLaCarga()
        {
            Assert.AreEqual(5f, BackJump.AwaySpeedFor(0f, 5f, 10f), Tolerance);
            Assert.AreEqual(7.5f, BackJump.AwaySpeedFor(0.5f, 5f, 10f), Tolerance);
            Assert.AreEqual(10f, BackJump.AwaySpeedFor(1f, 5f, 10f), Tolerance);
            Assert.AreEqual(10f, BackJump.AwaySpeedFor(3f, 5f, 10f), Tolerance);
        }

        [Test]
        public void Atras_CargarNuncaLoAcorta() =>
            Assert.AreEqual(5f, BackJump.AwaySpeedFor(1f, 5f, 2f), Tolerance);

        // Vuelo

        static float Fly(WallJumpFlight flight, out float first, out float last)
        {
            float total = 0f;
            first = last = 0f;
            for (int i = 0; i < 600 && !flight.Finished; i++)
            {
                float step = flight.Advance(Dt);
                if (i == 0) first = step;
                last = step;
                total += step;
            }
            return total;
        }

        [Test]
        public void Vuelo_RecorreJustoSuDistancia()
        {
            var flight = new WallJumpFlight();
            flight.Start(2f, 6f);
            Assert.IsFalse(flight.Finished);

            float total = Fly(flight, out _, out _);
            Assert.IsTrue(flight.Finished);
            Assert.AreEqual(2f, total, Tolerance);
            Assert.AreEqual(2f, flight.Travelled, Tolerance);
        }

        [Test]
        public void Vuelo_DuraDistanciaEntreVelocidadMedia()
        {
            var flight = new WallJumpFlight();
            flight.Start(4f, 6f);
            Assert.AreEqual(4f / 6f, flight.Duration, Tolerance);
        }

        [Test]
        public void Vuelo_SaleRapidoYFrenaHastaParar()
        {
            var flight = new WallJumpFlight();
            flight.Start(4f, 6f);
            Fly(flight, out float first, out float last);
            Assert.Greater(first, 6f * Dt, "Sale más rápido que la velocidad media.");
            Assert.Less(last, first * 0.25f, "Y llega casi parado.");
        }

        [Test]
        public void Vuelo_Terminado_NoAvanzaMas()
        {
            var flight = new WallJumpFlight();
            flight.Start(2f, 6f);
            Fly(flight, out _, out _);
            Assert.AreEqual(0f, flight.Advance(Dt), Tolerance);
            Assert.AreEqual(2f, flight.Travelled, Tolerance);
        }

        [Test]
        public void Vuelo_UnFrameMuyLargo_NoSePasaDeLaDistancia()
        {
            var flight = new WallJumpFlight();
            flight.Start(2f, 6f);
            Assert.AreEqual(2f, flight.Advance(10f), Tolerance);
            Assert.IsTrue(flight.Finished);
        }

        [Test]
        public void Vuelo_TiempoCeroONegativo_NoAvanza()
        {
            var flight = new WallJumpFlight();
            flight.Start(2f, 6f);
            Assert.AreEqual(0f, flight.Advance(0f), Tolerance);
            Assert.AreEqual(0f, flight.Advance(-1f), Tolerance);
            Assert.AreEqual(0f, flight.Travelled, Tolerance);
            Assert.IsFalse(flight.Finished);
        }

        [Test]
        public void Vuelo_SinDistancia_TerminaEnElActo()
        {
            var flight = new WallJumpFlight();
            Assert.IsTrue(flight.Finished, "Sin empezar no hay vuelo.");

            flight.Start(0f, 6f);
            Assert.IsTrue(flight.Finished);
            Assert.AreEqual(0f, flight.Advance(Dt), Tolerance);
        }

        [Test]
        public void Vuelo_EmpezarOtro_LoReinicia()
        {
            var flight = new WallJumpFlight();
            flight.Start(2f, 6f);
            Fly(flight, out _, out _);

            flight.Start(4f, 6f);
            Assert.IsFalse(flight.Finished);
            Assert.AreEqual(0f, flight.Travelled, Tolerance);
            Assert.AreEqual(4f, Fly(flight, out _, out _), Tolerance);
        }
    }
}
