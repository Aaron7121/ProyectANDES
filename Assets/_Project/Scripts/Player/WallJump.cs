using System;

namespace ANDES.Player
{
    /// <summary>
    /// Números del salto en la pared (S1 · B9, issue #44; GDD 4.1 y 4.6), en metros, segundos y fracción del aliento
    /// máximo. Salen de <see cref="ClimbTuning.WallJumpRates"/>; las pruebas los construyen a mano. La carga va de 0
    /// (un toque: salto corto) a 1 (carga máxima), y la distancia y el costo crecen en proporción a ella.
    /// </summary>
    public readonly struct WallJumpRates
    {
        /// <summary>Distancia del salto corto, en metros.</summary>
        public readonly float Distance;

        /// <summary>Fracción del aliento máximo (0 a 1) que cuesta el salto corto.</summary>
        public readonly float Cost;

        /// <summary>Distancia del salto cargado al máximo, en metros. Nunca menor que la del corto.</summary>
        public readonly float ChargedDistance;

        /// <summary>Fracción del aliento máximo que cuesta el salto cargado al máximo. Nunca menor que la del corto.</summary>
        public readonly float ChargedCost;

        /// <summary>Segundos de pulsación hasta la carga máxima.</summary>
        public readonly float ChargeTime;

        /// <summary>Segundos por debajo de los cuales la pulsación es un toque, sin carga. Nunca mayor que ChargeTime.</summary>
        public readonly float TapTime;

        /// <summary>Velocidad media del salto, en m/s.</summary>
        public readonly float Speed;

        public WallJumpRates(float distance, float cost, float chargedDistance, float chargedCost, float chargeTime,
                             float tapTime, float speed)
        {
            Distance = Math.Max(distance, 0f);
            Cost = Math.Clamp(cost, 0f, 1f);
            ChargedDistance = Math.Max(chargedDistance, Distance); // cargar nunca acorta el salto
            ChargedCost = Math.Clamp(Math.Max(chargedCost, Cost), 0f, 1f); // ni lo abarata
            ChargeTime = Math.Max(chargeTime, 0f);
            TapTime = Math.Clamp(tapTime, 0f, ChargeTime);
            Speed = Math.Max(speed, 0.01f);
        }

        /// <summary>
        /// Carga (0 a 1) tras <paramref name="seconds"/> de pulsación: 0 hasta <see cref="TapTime"/> (un toque) y de
        /// ahí crece en línea recta hasta 1 en <see cref="ChargeTime"/>.
        /// </summary>
        public float ChargeAfter(float seconds)
        {
            if (seconds <= TapTime) return 0f;
            float span = ChargeTime - TapTime;
            return span <= 0f ? 1f : Math.Clamp((seconds - TapTime) / span, 0f, 1f);
        }

        /// <summary>Metros que recorre el salto con esa carga.</summary>
        public float DistanceFor(float charge) =>
            Distance + (ChargedDistance - Distance) * Math.Clamp(charge, 0f, 1f);

        /// <summary>
        /// La mayor carga, no mayor que <paramref name="charge"/>, con la que el salto no pasa de
        /// <paramref name="maxDistance"/> metros: lo que no va a saltar no se paga.
        /// </summary>
        public float ChargeWithin(float charge, float maxDistance)
        {
            charge = Math.Clamp(charge, 0f, 1f);
            float span = ChargedDistance - Distance;
            if (span <= 0f || DistanceFor(charge) <= maxDistance) return charge;
            return Math.Clamp((maxDistance - Distance) / span, 0f, charge);
        }

        /// <summary>Aliento que cuesta el salto con esa carga, para un aliento máximo de <paramref name="maxBreath"/>.</summary>
        public float CostFor(float charge, float maxBreath) =>
            (Cost + (ChargedCost - Cost) * Math.Clamp(charge, 0f, 1f)) * Math.Max(maxBreath, 0f);

        /// <summary>
        /// La mayor carga, no mayor que la pedida, que <paramref name="breath"/> puede pagar (GDD 4.1: «si al soltar
        /// el aliento no alcanza, salta con la carga que puede pagar»). Devuelve false si no alcanza ni para el salto
        /// corto: entonces no salta.
        /// </summary>
        public bool TryAfford(float charge, float breath, float maxBreath, out float affordable)
        {
            affordable = 0f;
            float shortCost = CostFor(0f, maxBreath);
            if (breath < shortCost) return false;

            charge = Math.Clamp(charge, 0f, 1f);
            float fullSpan = CostFor(1f, maxBreath) - shortCost;
            float paid = breath - shortCost; // lo que sobra tras pagar el salto corto
            affordable = fullSpan <= 0f || paid >= fullSpan * charge ? charge : paid / fullSpan;
            return true;
        }
    }

    /// <summary>
    /// Salto hacia atrás (S1 · B9, issue #44; decidido por Joel el 12 nov 2026): en una pared, saltar con el stick hacia
    /// abajo no baja por la superficie sino que separa al escalador de ella, hacia atrás, con un impulso. Se carga y
    /// cuesta como el salto en la pared (<see cref="WallJumpRates"/>). Sin Unity, para probarlo en EditMode.
    /// </summary>
    public static class BackJump
    {
        /// <summary>
        /// True si el stick (x = derecha, y = arriba) apunta hacia abajo con no más de <paramref name="maxAngle"/>
        /// grados de desvío. Con 30°, las diagonales hacia abajo (45°) siguen siendo saltos por la pared.
        /// </summary>
        public static bool IsAimedBack(float x, float y, float maxAngle)
        {
            float length = (float)Math.Sqrt(x * x + y * y);
            if (length < 1e-4f || y >= 0f) return false;
            double angle = Math.Acos(Math.Clamp(-y / length, -1f, 1f)) * (180.0 / Math.PI);
            return angle <= maxAngle;
        }

        /// <summary>Velocidad con que se separa de la pared con esa carga, entre la del toque y la de carga máxima.</summary>
        public static float AwaySpeedFor(float charge, float shortSpeed, float chargedSpeed)
        {
            shortSpeed = Math.Max(shortSpeed, 0f);
            chargedSpeed = Math.Max(chargedSpeed, shortSpeed); // cargar nunca lo acorta
            return shortSpeed + (chargedSpeed - shortSpeed) * Math.Clamp(charge, 0f, 1f);
        }
    }

    /// <summary>
    /// Carga del salto en la pared (S1 · B9, issue #44): cuánto tiempo lleva pulsado saltar y cuándo se suelta. En
    /// <see cref="PressMode.Hold"/> carga mientras se mantiene el botón y sale al soltarlo; en
    /// <see cref="PressMode.Toggle"/> un toque empieza la carga y otro la suelta, así que nunca hay que mantener el
    /// botón (GDD 8). Solo mide el tiempo: qué carga es y si se puede pagar lo dice <see cref="WallJumpRates"/>. Sin
    /// Unity, para probarla en EditMode.
    /// </summary>
    public sealed class WallJumpCharge
    {
        PressMode mode = PressMode.Hold;

        /// <summary>True mientras se está cargando un salto.</summary>
        public bool Charging { get; private set; }

        /// <summary>
        /// Segundos que lleva la carga en curso o, tras soltarla, los que duró. Vuelve a cero al empezar otra o al
        /// cancelar.
        /// </summary>
        public float Seconds { get; private set; }

        /// <summary>
        /// Una vez por frame mientras el escalador escala. Devuelve true en el frame en que la carga se suelta: el
        /// salto sale con <see cref="Seconds"/> de carga.
        /// </summary>
        /// <param name="mode">Mantener o alternar. Si cambia a mitad de una carga, la carga se cancela.</param>
        /// <param name="held">El botón de saltar está pulsado.</param>
        /// <param name="pressedThisFrame">El botón de saltar se pulsó en este frame.</param>
        /// <param name="canStart">Una pulsación puede empezar una carga: hay dirección y aliento para el salto corto.</param>
        /// <param name="deltaTime">Segundos de este frame.</param>
        public bool Tick(PressMode mode, bool held, bool pressedThisFrame, bool canStart, float deltaTime)
        {
            if (mode != this.mode)
            {
                this.mode = mode;
                Cancel(); // nada sale sin que el jugador lo pida en el modo nuevo
            }

            if (!Charging)
            {
                if (pressedThisFrame && canStart)
                {
                    Charging = true;
                    Seconds = 0f;
                }
                return false;
            }

            bool released = mode == PressMode.Toggle ? pressedThisFrame : !held;
            if (released)
            {
                Charging = false;
                return true;
            }

            Seconds += Math.Max(deltaTime, 0f);
            return false;
        }

        /// <summary>Olvida la carga en curso sin saltar (al dejar de escalar o al teletransportarse).</summary>
        public void Cancel()
        {
            Charging = false;
            Seconds = 0f;
        }
    }

    /// <summary>
    /// Vuelo de un salto en la pared (S1 · B9, issue #44): cuánto avanza cada frame. Recorre la distancia en
    /// <c>distancia / velocidad media</c> segundos, saliendo al doble de la velocidad media y frenando hasta parar al
    /// llegar, así que al final el escalador está quieto: o se agarra o empieza a caer desde ahí. Sin Unity, para
    /// probarlo en EditMode; el motor aplica el avance sobre la superficie, en su espacio local (ADR-006).
    /// </summary>
    public sealed class WallJumpFlight
    {
        /// <summary>Metros del salto completo.</summary>
        public float Distance { get; private set; }

        /// <summary>Segundos que dura el salto completo.</summary>
        public float Duration { get; private set; }

        /// <summary>Segundos transcurridos.</summary>
        public float Elapsed { get; private set; }

        /// <summary>Metros recorridos.</summary>
        public float Travelled { get; private set; }

        /// <summary>Parte del tiempo del salto que ha pasado, de 0 a 1.</summary>
        public float Progress => Duration > 0f ? Math.Min(Elapsed / Duration, 1f) : 1f;

        /// <summary>True cuando ya recorrió toda la distancia (o nunca empezó).</summary>
        public bool Finished => Elapsed >= Duration;

        /// <summary>Empieza un salto de <paramref name="distance"/> metros a <paramref name="speed"/> m/s de media.</summary>
        public void Start(float distance, float speed)
        {
            Distance = Math.Max(distance, 0f);
            Duration = speed > 0f ? Distance / speed : 0f;
            Elapsed = 0f;
            Travelled = 0f;
        }

        /// <summary>Avanza <paramref name="deltaTime"/> segundos y devuelve los metros que toca recorrer en este frame.</summary>
        public float Advance(float deltaTime)
        {
            if (Finished || deltaTime <= 0f) return 0f;

            Elapsed = Math.Min(Elapsed + deltaTime, Duration);
            float remaining = 1f - Elapsed / Duration; // Duration > 0: si no, ya habría terminado
            float target = Distance * (1f - remaining * remaining);
            float step = target - Travelled;
            Travelled = target;
            return step;
        }
    }
}
