using System;

namespace ANDES.Player
{
    /// <summary>Qué hace el escalador con su aliento en un frame (GDD 4.1).</summary>
    public enum BreathUse
    {
        /// <summary>Ni gasta ni recupera: en el aire, o de pie en una pendiente que no es pisable.</summary>
        None,

        /// <summary>Colgar: agarrado y quieto. Gasta menos que trepar.</summary>
        Hang,

        /// <summary>Trepar: moverse agarrado.</summary>
        Climb,

        /// <summary>De pie sobre una superficie pisable, quieto o caminando (y en un ancla, cuando existan).</summary>
        Recover,

        /// <summary>Correr (B10, issue #45): gasta por segundo y, mientras corre, no recupera.</summary>
        Sprint,

        /// <summary>
        /// Aferrarse durante la Sacudida (S3 · B4, issue #70): agarrado a algo que se sacude. Gasta más que trepar, se
        /// mueva o no (GDD 4.6).
        /// </summary>
        Brace,
    }

    /// <summary>
    /// Números que usa <see cref="Breath"/>, en unidades de aliento y segundos. Salen de
    /// <see cref="ClimbTuning.BreathRates"/>; las pruebas los construyen a mano.
    /// </summary>
    public readonly struct BreathRates
    {
        /// <summary>Aliento máximo.</summary>
        public readonly float Max;

        /// <summary>Aliento por segundo que gasta trepar.</summary>
        public readonly float ClimbCost;

        /// <summary>Aliento por segundo que gasta colgar quieto.</summary>
        public readonly float HangCost;

        /// <summary>Aliento por segundo que se recupera de pie en superficie pisable.</summary>
        public readonly float Recovery;

        /// <summary>
        /// Fracción del máximo (0 a 1) que hay que recuperar tras agotarse para volver a hacer acciones que gastan
        /// aliento. El GDD 4.1 pide 1, la barra llena; con 0 bastaría con recuperar algo.
        /// </summary>
        public readonly float RecoveryFraction;

        /// <summary>Aliento por segundo que gasta correr (B10, issue #45).</summary>
        public readonly float SprintCost;

        /// <summary>Aliento por segundo que gasta aferrarse durante la Sacudida (S3 · B4, issue #70).</summary>
        public readonly float BraceCost;

        public BreathRates(float max, float climbCost, float hangCost, float recovery, float recoveryFraction,
                           float sprintCost = 0f, float braceCost = 0f)
        {
            Max = Math.Max(max, 0f);
            ClimbCost = Math.Max(climbCost, 0f);
            HangCost = Math.Max(hangCost, 0f);
            Recovery = Math.Max(recovery, 0f);
            RecoveryFraction = Math.Clamp(recoveryFraction, 0f, 1f);
            SprintCost = Math.Max(sprintCost, 0f);
            BraceCost = Math.Max(braceCost, 0f);
        }
    }

    /// <summary>
    /// Aliento del escalador (S1 · B5, issue #31): una estamina que se gasta al trepar, al colgar, al correr (B10,
    /// issue #45), al aferrarse durante la Sacudida (S3 · B4, issue #70) y de golpe al saltar en la pared (B9,
    /// issue #44), y se recupera de pie sobre cualquier superficie
    /// pisable (GDD 4.1, ADR-008). A cero el escalador queda <see cref="Exhausted"/>: el agarre falla y ninguna acción
    /// que gaste aliento (agarrarse, correr, saltar en la pared) vuelve a estar disponible hasta recuperar
    /// <see cref="BreathRates.RecoveryFraction"/> del máximo, la barra llena según el GDD, como el agotamiento de
    /// Breath of the Wild. Clase C# pura: no depende de Unity y la prueban las pruebas EditMode. Cada cliente es dueño
    /// de la suya (ADR-002); la replica C2 (issue #32).
    /// </summary>
    public sealed class Breath
    {
        BreathRates rates;

        public Breath(in BreathRates rates)
        {
            this.rates = rates;
            Current = rates.Max;
            Exhausted = Current <= 0f;
        }

        /// <summary>
        /// Números actuales. Se pueden cambiar en juego (el motor los relee del ScriptableObject cada frame); si baja el
        /// máximo, el aliento actual se recorta.
        /// </summary>
        public BreathRates Rates
        {
            get => rates;
            set
            {
                rates = value;
                if (Current > rates.Max) Current = rates.Max;
            }
        }

        /// <summary>Aliento actual, entre 0 y <see cref="BreathRates.Max"/>.</summary>
        public float Current { get; private set; }

        /// <summary>Aliento actual entre 0 (vacío) y 1 (lleno).</summary>
        public float Normalized => rates.Max > 0f ? Current / rates.Max : 0f;

        /// <summary>
        /// Llegó a cero y aún no recuperó lo bastante para volver a gastar aliento. Se activa al llegar a cero y se
        /// apaga al recuperar <see cref="BreathRates.RecoveryFraction"/> del máximo.
        /// </summary>
        public bool Exhausted { get; private set; }

        /// <summary>Puede empezar una acción que gasta aliento (agarrarse, correr, saltar en la pared): no está agotado.</summary>
        public bool CanExert => !Exhausted;

        /// <summary>Avanza <paramref name="deltaTime"/> segundos haciendo <paramref name="use"/>.</summary>
        public void Tick(BreathUse use, float deltaTime)
        {
            if (deltaTime <= 0f) return;

            switch (use)
            {
                case BreathUse.Climb: Spend(rates.ClimbCost * deltaTime); break;
                case BreathUse.Hang: Spend(rates.HangCost * deltaTime); break;
                case BreathUse.Sprint: Spend(rates.SprintCost * deltaTime); break;
                case BreathUse.Brace: Spend(rates.BraceCost * deltaTime); break;
                case BreathUse.Recover: Recover(rates.Recovery * deltaTime); break;
            }
        }

        /// <summary>
        /// Gasta <paramref name="amount"/> de golpe (el salto en la pared, B9, issue #44) si puede pagarlo. Devuelve
        /// false, sin gastar nada, si está agotado o si no le alcanza. Pagar con todo lo que queda deja el aliento a
        /// cero y al escalador agotado.
        /// </summary>
        public bool TrySpend(float amount)
        {
            if (!CanPay(amount)) return false;
            if (amount > 0f) Spend(amount);
            return true;
        }

        /// <summary>
        /// Pierde <paramref name="amount"/> aunque no le alcance o esté agotado: lo que le cuesta a quien sostiene a un
        /// compañero colgado (el tirón y la tensión, GDD 4.2). Al llegar a cero queda agotado y, agarrado, se suelta.
        /// </summary>
        public void Drain(float amount)
        {
            if (amount > 0f) Spend(amount);
        }

        /// <summary>True si no está agotado y el aliento actual alcanza para pagar <paramref name="amount"/> de golpe.</summary>
        public bool CanPay(float amount) => !Exhausted && amount <= Current;

        /// <summary>
        /// Recupera a <paramref name="perSecond"/> durante <paramref name="deltaTime"/>, con la misma regla del agotamiento
        /// que <see cref="Tick"/>. Lo usa colgar de la cuerda de un ancla (S4 · B5, issue #88), que recupera más rápido
        /// que estar de pie.
        /// </summary>
        public void RecoverAt(float perSecond, float deltaTime)
        {
            if (perSecond > 0f && deltaTime > 0f) Recover(perSecond * deltaTime);
        }

        /// <summary>Llena el aliento y quita el agotamiento.</summary>
        public void Refill()
        {
            Current = rates.Max;
            Exhausted = Current <= 0f;
        }

        /// <summary>
        /// Qué hace con el aliento un escalador en <paramref name="state"/> (GDD 4.1): agarrado gasta, trepando si se
        /// movió y colgando si no, y aferrándose si lo agarrado se sacude (S3 · B4); de pie recupera solo sobre suelo
        /// pisable, salvo que corra, que gasta; en el aire, nada, y tampoco durante el salto en la pared, que se paga de
        /// golpe al saltar.
        /// </summary>
        /// <param name="state">Estado al terminar el frame.</param>
        /// <param name="moved">Al escalar, si se movió este frame.</param>
        /// <param name="onWalkableGround">De pie, si lo que pisa no supera el límite de pendiente.</param>
        /// <param name="sprinting">Caminando, si corrió este frame (<see cref="ClimberTransitions.IsSprinting"/>).</param>
        /// <param name="bracing">Al escalar, si lo agarrado está en plena Sacudida
        /// (<see cref="ClimberSignals.Bracing"/>).</param>
        public static BreathUse UseFor(ClimberState state, bool moved, bool onWalkableGround, bool sprinting = false,
                                       bool bracing = false) =>
            state switch
            {
                ClimberState.Climb when bracing => BreathUse.Brace,
                ClimberState.Climb => moved ? BreathUse.Climb : BreathUse.Hang,
                ClimberState.Walk when sprinting => BreathUse.Sprint,
                ClimberState.Walk or ClimberState.Rest => onWalkableGround ? BreathUse.Recover : BreathUse.None,
                _ => BreathUse.None,
            };

        void Spend(float amount)
        {
            Current -= amount;
            if (Current > 0f) return;
            Current = 0f;
            Exhausted = true;
        }

        void Recover(float amount)
        {
            Current = Math.Min(Current + amount, rates.Max);
            if (Exhausted && Current > 0f && Current >= rates.RecoveryFraction * rates.Max) Exhausted = false;
        }
    }
}
