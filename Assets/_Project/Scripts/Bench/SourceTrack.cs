using UnityEngine;

namespace ANDES.Bench
{
    /// <summary>
    /// Últimas poses que envió el dueño de un escalador, tal como llegan a un observador (S2-2, issue #55). Sirve para
    /// saber si un tirón ya venía en los datos del dueño. Las poses van en el espacio de su base; un cambio de base o un
    /// teletransporte abre otra época y no se calcula velocidad entre épocas distintas.
    /// </summary>
    public sealed class SourceTrack
    {
        readonly double[] times;
        readonly Vector3[] positions;
        readonly int[] epochs;
        int head;  // índice del más reciente
        int count;

        public SourceTrack(int capacity = 64)
        {
            capacity = Mathf.Max(2, capacity);
            times = new double[capacity];
            positions = new Vector3[capacity];
            epochs = new int[capacity];
        }

        public int Count => count;

        public void Clear() => count = 0;

        /// <summary>
        /// Añade una pose. Las que no son más nuevas que la última se ignoran. El dueño no envía mientras está quieto: si
        /// en la misma época pasa más de <paramref name="idleGap"/> desde la anterior, antes se añade la pose anterior un
        /// <paramref name="sendInterval"/> antes de la nueva (como el búfer de la copia). Si no, un salto al coronar tras
        /// colgar quieto en el borde se repartiría entre todo el rato quieto y no contaría como del dueño (corrida del
        /// 13 nov 2026).
        /// </summary>
        public void Add(double time, Vector3 position, int epoch, double sendInterval = 0.0,
                        double idleGap = double.PositiveInfinity)
        {
            if (count > 0 && time <= times[head]) return;
            if (count > 0 && epochs[head] == epoch && time - times[head] > idleGap && time - sendInterval > times[head])
                Push(time - sendInterval, positions[head], epoch);
            Push(time, position, epoch);
        }

        void Push(double time, Vector3 position, int epoch)
        {
            head = count == 0 ? 0 : (head + 1) % times.Length;
            times[head] = time;
            positions[head] = position;
            epochs[head] = epoch;
            if (count < times.Length) count++;
        }

        /// <summary>
        /// Velocidad máxima, en m/s, de los tramos entre poses seguidas de la misma época que se solapan con
        /// [<paramref name="from"/>, <paramref name="to"/>]. 0 si no hay ninguno.
        /// </summary>
        public float MaxSpeed(double from, double to)
        {
            float max = 0f;
            for (int i = 1; i < count; i++)
            {
                int newer = Index(i - 1);
                int older = Index(i);
                if (epochs[newer] != epochs[older]) continue;
                double start = times[older], end = times[newer];
                if (end < from) break; // lo que queda es más antiguo
                if (start > to) continue;
                double dt = end - start;
                if (dt <= 0.0) continue;
                float speed = (float)(Vector3.Distance(positions[newer], positions[older]) / dt);
                if (speed > max) max = speed;
            }
            return max;
        }

        // 0 = el más reciente, 1 = el anterior...
        int Index(int age) => (head - age + times.Length) % times.Length;
    }
}
