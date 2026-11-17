using System;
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

        /// <summary>
        /// Veredicto de una o varias instancias. <paramref name="expectedInstances"/> es cuántos informes se juntan (1 para
        /// el de una sola instancia); cada una tiene que haber visto al menos a un compañero, y a todos los demás si se
        /// juntan varias.
        /// </summary>
        public static BenchVerdict Evaluate(IReadOnlyList<InstanceSummary> instances, int expectedInstances)
        {
            if (instances == null || instances.Count == 0 || instances.Count < expectedInstances)
                return BenchVerdict.Incomplete;
            int teammates = Math.Max(1, expectedInstances - 1);
            foreach (InstanceSummary i in instances)
                if (i.pairs.Count(p => p.remote && p.seconds > 0f) < teammates) return BenchVerdict.Incomplete;

            bool jerksOk = instances.SelectMany(i => i.pairs).Where(p => p.remote)
                .All(p => p.NetworkJerksPerMinute <= BenchCriteria.MaxNetworkJerksPerMinute);
            bool gripsOk = NetworkGripLosses(instances) <= BenchCriteria.MaxNetworkGripLosses;
            return jerksOk && gripsOk ? BenchVerdict.Pass : BenchVerdict.Fail;
        }

        public static string ToMarkdown(IReadOnlyList<InstanceSummary> instances, int expectedInstances)
        {
            var sb = new StringBuilder();
            var ordered = instances.OrderBy(i => i.clientId).ToList();
            InstanceSummary first = ordered.FirstOrDefault();
            BenchVerdict verdict = Evaluate(ordered, expectedInstances);
            string verdictText = verdict switch
            {
                BenchVerdict.Pass => "PASA",
                BenchVerdict.Fail => "NO PASA",
                _ => "INCOMPLETA (no se vio a ningún compañero; no vale para decidir)",
            };

            sb.AppendLine($"# Banco de medición · {first?.run}");
            sb.AppendLine();
            sb.AppendLine($"**Resultado: {verdictText}.** Criterio del hito del S2: ≤ {F(BenchCriteria.MaxNetworkJerksPerMinute)} " +
                          $"tirón de red por minuto y compañero y {BenchCriteria.MaxNetworkGripLosses} agarres perdidos por red.");
            sb.AppendLine();
            if (first != null)
                sb.AppendLine($"Latencia añadida en esta máquina {first.latencyMs} ms de RTT · base móvil " +
                              $"{(first.platformMoving ? "en movimiento" : "quieta (control)")} · " +
                              $"{ordered.Count} instancia(s) · ventana {F(first.windowSeconds)} s.");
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
                          "Peor frame: desplazamiento entre el umbral de tirón, sin contar los saltos del dueño ni los " +
                          "atascos. No se mide el paso de una base a otra (un envío al agarrarse o caer sobre la losa).");
            sb.AppendLine();

            sb.AppendLine("## Por instancia");
            sb.AppendLine();
            sb.AppendLine("| Instancia | FPS medio | FPS 1 % bajo | RTT medio ms | RTT p95 ms | Saltos de la superficie | Saltos de la hora (mayor ms) | Agarres perdidos propios (red) | Tirones propios |");
            sb.AppendLine("| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |");
            foreach (InstanceSummary i in ordered)
            {
                int own = i.pairs.Where(p => !p.remote).Sum(p => p.jerksOwn);
                sb.AppendLine($"| {Name(i.clientId)} | {F(i.fpsMean)} | {F(i.fpsLow1)} | {F(i.rttMeanMs)} | {F(i.rttP95Ms)} | " +
                              $"{i.surfaceJumps} | {i.clockJumps} ({F(i.clockJumpMaxMs)}) | " +
                              $"{i.ownGripLosses} ({i.ownGripLossesNetwork}) | {own} |");
            }
            sb.AppendLine();
            sb.AppendLine($"Agarres perdidos por red en total: {NetworkGripLosses(ordered)}.");
            sb.AppendLine();
            sb.AppendLine("Saltos de la superficie: frames en que alguna pieza de una base móvil se movió más del doble de " +
                          "su tope (si saltan varias a la vez, cuenta uno). Saltos de la hora: frames en que la hora del " +
                          "servidor avanzó más del doble de lo que pasó en esta máquina, o retrocedió; el anfitrión no " +
                          "corrige su hora. Cada salto queda en events-*.csv.");

            if (ordered.Any(i => i.parts.Count > 0))
            {
                sb.AppendLine();
                sb.AppendLine("## Superficie por pieza");
                sb.AppendLine();
                sb.AppendLine("| Instancia | Pieza | Tope m/s | Pico m/s | Saltos |");
                sb.AppendLine("| --- | --- | ---: | ---: | ---: |");
                foreach (InstanceSummary i in ordered)
                foreach (SurfacePartSummary p in i.parts.OrderBy(p => p.part, StringComparer.Ordinal))
                    sb.AppendLine($"| {Name(i.clientId)} | {p.part} | {F(p.cap)} | " +
                                  $"{(p.peakSpeed > p.cap ? $"**{F(p.peakSpeed)}**" : F(p.peakSpeed))} | {p.jumps} |");
                sb.AppendLine();
                sb.AppendLine("Tope: lo más rápido que los topes de la base (ADR-006) dejan ir a la esquina más rápida de la " +
                              "pieza. Pico: su mayor velocidad en un frame, sin los frames de salto; en negrita si pasa " +
                              "del tope. Saltos: frames en que se movió más del doble del tope, más 1 cm.");
            }
            return sb.ToString();
        }

        static string Name(int clientId) => clientId == 0 ? "J0 (anfitrión)" : $"J{clientId}";

        static string F(float v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
