using ANDES.Colossus;

namespace ANDES.Encounter
{
    /// <summary>
    /// Reglas para cargar un punto débil (S4 · B1, issue #82; GDD 4.4, D1 en el issue #81). Matemática pura, sin red ni
    /// escena, para las pruebas EditMode. El anfitrión las usa para validar y el cliente para avisar al jugador antes de
    /// pedir; manda el anfitrión.
    /// </summary>
    public static class WeakPointRules
    {
        /// <summary>
        /// Qué impide cargar el punto, o <see cref="WeakPointBlock.None"/>. <paramref name="onPart"/>: agarrado al hueso
        /// del punto. <paramref name="distance"/>: del centro del cuerpo al centro del punto, en el espacio de ese hueso
        /// (sin escala: igual que en mundo). El borde cuenta: a exactamente el radio, se puede.
        /// </summary>
        public static WeakPointBlock Check(ColossusPhase phase, ColossusShakeStage shake, bool incapacitated,
                                           bool gripping, bool onPart, float distance, float radius)
        {
            if (incapacitated) return WeakPointBlock.Incapacitated;
            if (phase != ColossusPhase.Chaos) return WeakPointBlock.NotChaos;
            if (shake == ColossusShakeStage.Shake) return WeakPointBlock.Shake;
            if (!gripping) return WeakPointBlock.NotGripping;
            if (!onPart) return WeakPointBlock.OtherPart;
            if (!(distance <= radius)) return WeakPointBlock.TooFar; // NaN también es lejos
            return WeakPointBlock.None;
        }

        /// <summary>Primero los que se pueden activar, luego el más cercano de la misma prioridad.</summary>
        public static bool PreferCandidate(WeakPointBlock candidate, float distanceSquared,
                                           WeakPointBlock current, float bestSquared)
        {
            bool available = candidate == WeakPointBlock.None;
            if (available != (current == WeakPointBlock.None)) return available;
            return distanceSquared < bestSquared;
        }

        /// <summary>Lo que ve el jugador, en texto (GDD 8: nada esencial solo por color o sonido).</summary>
        public static string Describe(WeakPointBlock block) => block switch
        {
            WeakPointBlock.None => "al alcance",
            WeakPointBlock.Incapacitated => "estás fuera de juego",
            WeakPointBlock.NotChaos => "solo en Caos",
            WeakPointBlock.Shake => "Sacudida: aférrate",
            WeakPointBlock.NotGripping => "agárrate a su parte",
            WeakPointBlock.OtherPart => "estás agarrado a otra parte del coloso",
            WeakPointBlock.TooFar => "acércate más",
            WeakPointBlock.Taken => "otro lo está activando",
            WeakPointBlock.AlreadyActive => "ya está activo",
            WeakPointBlock.NothingNear => "ningún punto débil cerca",
            WeakPointBlock.Pushed => "un esbirro te empujó",
            _ => block.ToString(),
        };
    }
}
