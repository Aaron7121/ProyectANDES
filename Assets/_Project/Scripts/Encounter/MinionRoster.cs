namespace ANDES.Encounter
{
    /// <summary>
    /// Qué esbirros toca liberar en cada momento, sin red ni escena (pruebas EditMode). El anfitrión lo consulta cada
    /// frame: cada puesto se libera una sola vez cuando se cumple su condición, respetando los cupos de la opción B.
    /// Si el cupo no lo permite cuando llega la condición, el puesto queda omitido (2 jugadores omiten el 2.º de tierra
    /// y el 2.º del cuerpo; 3 jugadores omiten el 2.º de tierra). Un esbirro derrotado no vuelve a aparecer porque su
    /// puesto ya está liberado; <see cref="Reset"/> lo limpia todo al volver a Calma o reiniciar.
    /// </summary>
    public sealed class MinionRoster
    {
        readonly bool[] spent = new bool[MinionRules.SlotCount];

        public bool IsSpent(MinionSlot slot) => spent[(int)slot];

        public void Reset() => System.Array.Clear(spent, 0, spent.Length);

        /// <summary>
        /// Avanza el calendario y escribe en <paramref name="spawns"/> los puestos que hay que crear en este paso,
        /// devolviendo cuántos son. <paramref name="awake"/>: el encuentro ya está en Despertar o Caos.
        /// <paramref name="everGripped"/>: alguien se ha agarrado al coloso en este encuentro.
        /// <paramref name="everActivePoints"/>: puntos débiles distintos que ya estuvieron activos.
        /// </summary>
        public int Step(bool awake, bool everGripped, int everActivePoints, int players, MinionSlot[] spawns)
        {
            if (!awake || spawns == null) return 0;
            int count = 0;

            // 1.º de tierra: al despertar el coloso.
            if (Take(MinionSlot.GroundOne, true, MinionRules.GroundCap(players) >= 1)) spawns[count++] = MinionSlot.GroundOne;

            // 1.º del cuerpo: en el primer agarre/escalada.
            if (Take(MinionSlot.BodyOne, everGripped, MinionRules.BodyCap(players) >= 1))
                spawns[count++] = MinionSlot.BodyOne;

            // 2.º de tierra: al completarse el primer punto débil (solo con 4 jugadores).
            if (Take(MinionSlot.GroundTwo, everActivePoints >= 1, MinionRules.GroundCap(players) >= 2))
                spawns[count++] = MinionSlot.GroundTwo;

            // 2.º del cuerpo: al completarse el segundo punto débil (con 3 o más jugadores).
            if (Take(MinionSlot.BodyTwo, everActivePoints >= 2, MinionRules.BodyCap(players) >= 2))
                spawns[count++] = MinionSlot.BodyTwo;

            return count;
        }

        bool Take(MinionSlot slot, bool condition, bool allowed)
        {
            int index = (int)slot;
            if (!condition || spent[index]) return false;
            spent[index] = true; // la condición ya llegó: este puesto no se repite aunque el cupo cambie después
            return allowed;
        }
    }
}
