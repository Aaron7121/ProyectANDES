using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace ANDES.Bench
{
    /// <summary>Veredicto de una corrida contra el criterio del hito.</summary>
    public enum BenchVerdict
    {
        Pass,
        Fail,

        /// <summary>Faltan instancias o pares de compañeros: la corrida no vale para decidir.</summary>
        Incomplete,
    }

    /// <summary>
    /// Junta los resúmenes de todas las instancias de una corrida y aplica el criterio del hito del S2 (issues #55 y
    /// #57): como mucho <see cref="BenchCriteria.MaxNetworkJerksPerMinute"/> tirones de red por minuto en cada par
    /// observador → compañero, y <see cref="BenchCriteria.MaxNetworkGripLosses"/> agarres perdidos por red en total.
    /// </summary>
    public static class BenchReport
    {
        public static int NetworkGripLosses(IReadOnlyList<InstanceSummary> instances) =>
            instances.Sum(i => i.ownGripLossesNetwork + i.pairs.Where(p => p.remote).Sum(p => p.gripLossesObserved));

        public static BenchVerdict Evaluate(IReadOnlyList<InstanceSummary> instances, int expectedPlayers)
        {
            if (instances == null || instances.Count < expectedPlayers) return BenchVerdict.Incomplete;
            foreach (InstanceSummary i in instances)
                if (i.pairs.Count(p => p.remote && p.seconds > 0f) < expectedPlayers - 1) return BenchVerdict.Incomplete;

            bool jerksOk = instances.SelectMany(i => i.pairs).Where(p => p.remote)
                .All(p => p.NetworkJerksPerMinute <= BenchCriteria.MaxNetworkJerksPerMinute);
            bool gripsOk = NetworkGripLosses(instances) <= BenchCriteria.MaxNetworkGripLosses;
            return jerksOk && gripsOk ? BenchVerdict.Pass : BenchVerdict.Fail;
        }

        public static string ToMarkdown(IReadOnlyList<InstanceSummary> instances, int expectedPlayers)
        {
            var sb = new StringBuilder();
            var ordered = instances.OrderBy(i => i.clientId).ToList();
            InstanceSummary first = ordered.FirstOrDefault();
            BenchVerdict verdict = Evaluate(ordered, expectedPlayers);
            string verdictText = verdict switch
            {
                BenchVerdict.Pass => "PASA",
                BenchVerdict.Fail => "NO PASA",
                _ => "INCOMPLETA (faltan instancias o compañeros; no vale para decidir)",
            };

            sb.AppendLine($"# Banco de medición · {first?.run}");
            sb.AppendLine();
            sb.AppendLine($"**Resultado: {verdictText}.** Criterio del hito del S2: ≤ {F(BenchCriteria.MaxNetworkJerksPerMinute)} " +
                          $"tirón de red por minuto y compañero y {BenchCriteria.MaxNetworkGripLosses} agarres perdidos por red.");
            sb.AppendLine();
            if (first != null)
                sb.AppendLine($"Latencia añadida {first.latencyMs} ms de RTT · superficie " +
                              $"{(first.platformMoving ? "en movimiento" : "quieta (control)")} · {ordered.Count} de " +
                              $"{expectedPlayers} instancias · ventana {F(first.windowSeconds)} s.");
            sb.AppendLine();

            sb.AppendLine("## Por observador y compañero");
            sb.AppendLine();
            sb.AppendLine("| Observador | Compañero | Min | Tirones red/min | Red | Dueño | Otra | Agarres perdidos | Peor frame | Resultado |");
            sb.AppendLine("| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |");
            foreach (InstanceSummary i in ordered)
            foreach (PairSummary p in i.pairs.Where(p => p.remote).OrderBy(p => p.target))
            {
                bool ok = p.NetworkJerksPerMinute <= BenchCriteria.MaxNetworkJerksPerMinute && p.gripLossesObserved == 0;
                sb.AppendLine($"| {Name(i.clientId)} | {Name(p.target)} | {F(p.Minutes)} | {F(p.NetworkJerksPerMinute)} | " +
                              $"{p.jerksNetwork} | {p.jerksOwner} | {p.jerksOther} | {p.gripLossesObserved} | " +
                              $"{F(p.worstRatio)}× | {(ok ? "pasa" : "**no pasa**")} |");
            }
            sb.AppendLine();
            sb.AppendLine("Red: el dueño se movió suave y la copia saltó. Dueño: el salto ya venía en sus datos (agarrarse, " +
                          "doblar una esquina; lo suaviza la capa visual). Otra: esta máquina se atascó ese frame. " +
                          "Peor frame: desplazamiento entre el umbral de tirón.");
            sb.AppendLine();

            sb.AppendLine("## Por instancia");
            sb.AppendLine();
            sb.AppendLine("| Instancia | FPS medio | FPS 1 % bajo | RTT medio ms | RTT p95 ms | Saltos de la superficie | Agarres perdidos propios (red) | Tirones propios |");
            sb.AppendLine("| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");
            foreach (InstanceSummary i in ordered)
            {
                int own = i.pairs.Where(p => !p.remote).Sum(p => p.jerksOwn);
                sb.AppendLine($"| {Name(i.clientId)} | {F(i.fpsMean)} | {F(i.fpsLow1)} | {F(i.rttMeanMs)} | {F(i.rttP95Ms)} | " +
                              $"{i.surfaceJumps} | {i.ownGripLosses} ({i.ownGripLossesNetwork}) | {own} |");
            }
            sb.AppendLine();
            sb.AppendLine($"Agarres perdidos por red en total: {NetworkGripLosses(ordered)}.");
            return sb.ToString();
        }

        static string Name(int clientId) => clientId == 0 ? "J0 (anfitrión)" : $"J{clientId}";

        static string F(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
