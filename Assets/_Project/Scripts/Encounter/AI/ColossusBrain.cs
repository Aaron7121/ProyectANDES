using System;
using ANDES.Colossus;

namespace ANDES.Encounter
{
    /// <summary>Qué decide hacer el coloso en un frame (ADR-026).</summary>
    public enum ColossusIntent : byte
    {
        /// <summary>Nada nuevo: sigue con lo que hace (dormir, caminar o la serie de Sacudidas de la semilla).</summary>
        None,

        /// <summary>Despertar: alguien se acercó a la cabeza (o lo vio).</summary>
        Awaken,

        /// <summary>Sacudida reactiva: lleva un rato sintiendo demasiados escaladores encima o junto a sus puntos.</summary>
        Shake,
    }

    /// <summary>Una decisión y por qué: se ve en el rótulo de depuración y viaja por el EventBus.</summary>
    public struct ColossusDecision
    {
        public ColossusIntent Intent;
        public string Reason;

        public static ColossusDecision Wait(string reason) => new ColossusDecision { Intent = ColossusIntent.None, Reason = reason };
    }

    /// <summary>
    /// Ajustes de la IA del coloso (ADR-026), sacados de <see cref="EncounterTuning"/>. Los valores son iniciales: se
    /// afinan en playtest (GDD 4.6).
    /// </summary>
    public struct ColossusMindParams
    {
        public float AwakenRadius;
        public bool UseVision;
        public float VisionRadius, VisionHalfAngle;
        public bool ReactiveShake;
        public float WeakPointAlertRadius;
        public float PressureThreshold, WeakPointWeight;
        public float AgitationSeconds, CalmDownSeconds;
        public float MinSecondsBetweenShakes, MinAdvanceSeconds;
    }

    /// <summary>
    /// Cerebro del coloso (ADR-026): el «pensar» del ciclo sensar → pensar → actuar. Matemática pura con memoria, sin
    /// Unity, para probarla en EditMode; la usa el anfitrión, dueño del coloso (ADR-002), a través de
    /// <see cref="ColossusAgent"/>. Es una máquina de estados por fase del coloso:
    /// <list type="bullet">
    /// <item><b>Calma:</b> duerme. Despierta si alguien entra en el radio de su cabeza (GDD 5.1) o, con la vista
    /// encendida (alternativa del GDD 13), si alguien entra en su cono de visión.</item>
    /// <item><b>Caos:</b> la <b>agitación</b> (de 0 a 1) sube mientras la presión de los escaladores encima pasa del
    /// umbral y baja cuando no. La presión es cuántos están agarrados al coloso más un peso extra por cada uno junto a un
    /// punto débil. Con la agitación llena lanza una Sacudida, siempre con su aviso de 3 s (GDD 5.1), salvo que haya una en
    /// curso, que la última sea demasiado reciente o que la próxima de la semilla ya esté al llegar. Cualquier Sacudida,
    /// reactiva o de la semilla, la calma.</item>
    /// <item><b>Otras fases:</b> no decide nada y se calma.</item>
    /// </list>
    /// La Sacudida reactiva cambia la regla del GDD 4.1 (solo semilla): es una propuesta pendiente de playtest y se apaga
    /// con <see cref="EncounterTuning.reactiveShake"/>.
    /// </summary>
    public sealed class ColossusBrain
    {
        double lastShakeStart = double.NegativeInfinity;
        double chaosSince = double.NaN;

        /// <summary>De 0 (tranquilo) a 1 (lanza una Sacudida en cuanto pueda).</summary>
        public float Agitation { get; private set; }

        /// <summary>Memoria: hora del servidor en que empezó el aviso de la última Sacudida que vio.</summary>
        public double LastShakeStart => lastShakeStart;

        /// <summary>La última decisión, para el rótulo.</summary>
        public ColossusDecision Last { get; private set; } = ColossusDecision.Wait("sin datos");

        /// <summary>Recuerda una Sacudida que empezó (reactiva o de la semilla) y se calma.</summary>
        public void RememberShake(double start)
        {
            if (double.IsNaN(start)) return;
            lastShakeStart = Math.Max(lastShakeStart, start);
            Agitation = 0f;
        }

        /// <summary>Olvida todo: al reiniciar el encuentro.</summary>
        public void Forget()
        {
            lastShakeStart = double.NegativeInfinity;
            chaosSince = double.NaN;
            Agitation = 0f;
            Last = ColossusDecision.Wait("reinicio");
        }

        /// <summary>
        /// Presión de los escaladores sobre el coloso: los agarrados a él más un peso por cada uno junto a un punto débil.
        /// </summary>
        public static float Pressure(in ColossusPerception p, in ColossusMindParams m) =>
            p.OnBody + m.WeakPointWeight * p.NearWeakPoint;

        /// <param name="phase">Fase visible del coloso a <paramref name="now"/>.</param>
        /// <param name="shakeBusy">Hay una Sacudida en curso (aviso, Sacudida o levantarse).</param>
        /// <param name="nextShake">Hora del servidor del aviso de la próxima Sacudida de la semilla (infinito si no hay).</param>
        public ColossusDecision Think(in ColossusPerception p, ColossusPhase phase, double now, float dt, bool shakeBusy,
            double nextShake, in ColossusMindParams m)
        {
            ColossusDecision d;
            switch (phase)
            {
                case ColossusPhase.Calm: d = ThinkCalm(p, m); break;
                case ColossusPhase.Chaos: d = ThinkChaos(p, now, dt, shakeBusy, nextShake, m); break;
                default: d = Idle(dt, m); break;
            }
            if (phase != ColossusPhase.Chaos) chaosSince = double.NaN;
            Last = d;
            return d;
        }

        ColossusDecision ThinkCalm(in ColossusPerception p, in ColossusMindParams m)
        {
            Agitation = 0f;
            if (p.NearHead > 0) return new ColossusDecision { Intent = ColossusIntent.Awaken, Reason = "cercanía a la cabeza" };
            if (m.UseVision && p.Seen > 0) return new ColossusDecision { Intent = ColossusIntent.Awaken, Reason = "te vio" };
            return ColossusDecision.Wait("duerme");
        }

        ColossusDecision ThinkChaos(in ColossusPerception p, double now, float dt, bool shakeBusy, double nextShake,
            in ColossusMindParams m)
        {
            if (double.IsNaN(chaosSince)) chaosSince = now;
            if (!m.ReactiveShake) return Idle(dt, m, "Sacudida reactiva apagada");
            if (p.OnBody == 0) return Idle(dt, m, "nadie encima");

            bool pressed = Pressure(p, m) >= m.PressureThreshold;
            float rise = m.AgitationSeconds > 0f ? dt / m.AgitationSeconds : 1f;
            float fall = m.CalmDownSeconds > 0f ? dt / m.CalmDownSeconds : 1f;
            Agitation = Math.Max(0f, Math.Min(1f, Agitation + (pressed ? rise : -fall)));
            if (Agitation < 1f) return ColossusDecision.Wait(pressed ? "se agita" : "camina");

            if (shakeBusy) return ColossusDecision.Wait("ya se sacude");
            double rested = Math.Max(lastShakeStart, chaosSince);
            if (now - rested < m.MinSecondsBetweenShakes) return ColossusDecision.Wait("agitado, pero aún descansa");
            if (nextShake - now <= m.MinAdvanceSeconds) return ColossusDecision.Wait("agitado; la Sacudida ya llega");
            return new ColossusDecision
            {
                Intent = ColossusIntent.Shake,
                Reason = p.NearWeakPoint > 0 ? "siente a alguien junto a un punto débil" : "siente demasiado peso encima",
            };
        }

        ColossusDecision Idle(float dt, in ColossusMindParams m, string reason = "sin decisión en esta fase")
        {
            float fall = m.CalmDownSeconds > 0f ? dt / m.CalmDownSeconds : 1f;
            Agitation = Math.Max(0f, Agitation - fall);
            return ColossusDecision.Wait(reason);
        }
    }
}
