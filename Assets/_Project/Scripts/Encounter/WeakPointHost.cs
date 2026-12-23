using System;
using System.Collections.Generic;

namespace ANDES.Encounter
{
    /// <summary>Segundos del encuentro que usa <see cref="WeakPointHost"/> (vienen de <see cref="EncounterTuning"/>).</summary>
    public readonly struct WeakPointTimes
    {
        /// <summary>Segundos de carga hasta que el punto queda activo.</summary>
        public readonly float Charge;

        /// <summary>Ventana de sincronía: segundos que un punto sigue activo (GDD 4.4, 3 s).</summary>
        public readonly float Window;

        /// <summary>Lapso del enganche: segundos que sigue activo un punto enganchado (GDD 4.4, 30 s).</summary>
        public readonly float Engage;

        public WeakPointTimes(float charge, float window, float engage)
        {
            Charge = Math.Max(charge, 0f);
            Window = Math.Max(window, 0f);
            Engage = Math.Max(engage, 0f);
        }
    }

    /// <summary>
    /// Lo que decide el anfitrión sobre los puntos débiles (S4 · B1, issue #82; B2, issue #83; ADR-002 y ADR-021), sin red
    /// ni escena para las pruebas EditMode. Los clientes piden cargar un punto y dejan de pedirlo; cada frame
    /// <see cref="Tick"/> valida a cada uno con las reglas (<see cref="WeakPointRules"/>), empieza, corta o completa
    /// cargas, apaga los puntos activos al acabar su ventana y declara la victoria. <c>WeakPoints</c> publica el
    /// resultado en red.
    /// <para>Un escalador pide un solo punto a la vez y un punto lo carga un solo escalador: el primero que lo pidió. Una
    /// petición que aún no puede empezar espera; el cliente la retira si no ve su carga empezar a tiempo. Una carga cortada
    /// retira su petición, así que no vuelve a empezar sola.</para>
    /// <para>Ventana de sincronía y victoria (GDD 4.4): un punto activado a la hora a sigue activo desde a hasta justo
    /// antes de a + ventana. El coloso cae en el instante en que todos los puntos están activos a la vez. Todo se mide con
    /// las horas exactas de cada activación (inicio de la carga + segundos de carga), no con el frame que lo ve, así que
    /// los bordes no dependen de los frames.</para>
    /// <para>Enganche (GDD 4.4): con menos escaladores que puntos pueden quedar enganchados tantos puntos como escaladores
    /// falten. El primer punto que se activa con un enganche libre dura el lapso del enganche en vez de la ventana; al
    /// vencer se apaga y el enganche se libera. Cuenta quien está conectado al activar.</para>
    /// </summary>
    public sealed class WeakPointHost
    {
        struct Pending
        {
            public ulong Climber;
            public int Point;
        }

        readonly WeakPointState[] points;
        readonly WeakPointBlock[] cuts;
        readonly bool[] cutMask;
        readonly List<Pending> requests = new(); // en orden de llegada
        readonly List<int> completed = new();
        readonly Comparison<int> byActivation;

        public WeakPointHost(int count)
        {
            points = new WeakPointState[Math.Max(0, count)];
            cuts = new WeakPointBlock[points.Length];
            cutMask = new bool[points.Length];
            byActivation = (a, b) =>
            {
                int order = points[a].Until.CompareTo(points[b].Until);
                return order != 0 ? order : a.CompareTo(b);
            };
        }

        public int Count => points.Length;

        public WeakPointState this[int index] => points[index];

        /// <summary>
        /// Todos los puntos estuvieron activos a la vez: el encuentro está ganado. Desde entonces nada cambia hasta salir de
        /// Caos (<see cref="Reset"/>), que es cuando empieza la Resolución.
        /// </summary>
        public bool Won { get; private set; }

        /// <summary>Hora del servidor de la activación que completó la victoria (solo si <see cref="Won"/>).</summary>
        public double WonAt { get; private set; }

        /// <summary>Puntos activados desde el último <see cref="Reset"/> (datos del playtest).</summary>
        public int Activations { get; private set; }

        /// <summary>Cuántas de esas activaciones quedaron enganchadas.</summary>
        public int Engages { get; private set; }

        /// <summary>Puntos activos que se apagaron sin victoria: ventanas fallidas.</summary>
        public int FailedWindows { get; private set; }

        /// <summary>
        /// Segundos que llevaba enganchado el punto enganchado más antiguo cuando llegó la victoria, para ajustar el lapso
        /// del enganche en playtest; negativo si se ganó sin enganche o aún no se ganó.
        /// </summary>
        public double EngageHeldSeconds { get; private set; } = -1.0;

        /// <summary>
        /// Si en el último <see cref="Tick"/> se cortó la carga del punto, la regla que la cortó; si la cortó dejar de
        /// pedirla o cambiar de punto, <see cref="WeakPointBlock.None"/>. Solo tiene sentido si <see cref="WasCut"/>.
        /// </summary>
        public WeakPointBlock CutReason(int index) => cuts[index];

        /// <summary>En el último <see cref="Tick"/> se cortó la carga del punto.</summary>
        public bool WasCut(int index) => cutMask[index];

        /// <summary>Peticiones pendientes o en curso.</summary>
        public int RequestCount => requests.Count;

        /// <summary>
        /// Puntos que pueden quedar enganchados con tantos escaladores: los que faltan para igualar los puntos. Con 3
        /// puntos, 2 escaladores enganchan uno y 3 o más, ninguno.
        /// </summary>
        public static int EngageSlots(int points, int climbers) => Math.Max(0, points - Math.Max(0, climbers));

        /// <summary>El escalador pide cargar el punto. Pedir otro punto sustituye a la petición anterior.</summary>
        public void Request(ulong climber, int point)
        {
            if (point < 0 || point >= points.Length) return;
            for (int i = 0; i < requests.Count; i++)
            {
                if (requests[i].Climber != climber) continue;
                if (requests[i].Point == point) return; // ya lo pedía: la carga sigue
                requests.RemoveAt(i);
                break;
            }
            requests.Add(new Pending { Climber = climber, Point = point });
        }

        /// <summary>El escalador deja de pedir (suelta el botón, se desconecta). Su carga se corta en el siguiente Tick.</summary>
        public void Release(ulong climber)
        {
            for (int i = requests.Count - 1; i >= 0; i--)
                if (requests[i].Climber == climber)
                    requests.RemoveAt(i);
        }

        /// <summary>
        /// Corta ya la carga que el escalador tuviera en curso y retira su petición (empujón de un esbirro del cuerpo,
        /// GDD 4.4). Devuelve true si había un punto cargándose. El punto vuelve a reposo sin contar como ventana fallida.
        /// </summary>
        public bool Interrupt(ulong climber)
        {
            Release(climber);
            bool interrupted = false;
            for (int i = 0; i < points.Length; i++)
            {
                if (points[i].Stage != WeakPointStage.Charging || points[i].Climber != climber) continue;
                points[i] = default;
                interrupted = true;
            }
            return interrupted;
        }

        /// <summary>Qué punto pide el escalador, si pide alguno.</summary>
        public bool IsRequesting(ulong climber, out int point)
        {
            foreach (Pending request in requests)
            {
                if (request.Climber != climber) continue;
                point = request.Point;
                return true;
            }
            point = -1;
            return false;
        }

        /// <summary>Todo en reposo, sin peticiones ni victoria, y los datos a cero (al salir de Caos).</summary>
        public void Reset()
        {
            Array.Clear(points, 0, points.Length);
            requests.Clear();
            Won = false;
            WonAt = 0.0;
            Activations = 0;
            Engages = 0;
            FailedWindows = 0;
            EngageHeldSeconds = -1.0;
        }

        /// <summary>
        /// Como <see cref="Tick(double, bool, in WeakPointTimes, int, Func{ulong, int, WeakPointBlock})"/> sin enganche:
        /// tantos escaladores como puntos.
        /// </summary>
        public bool Tick(double now, bool chaos, float chargeSeconds, float activeSeconds,
                         Func<ulong, int, WeakPointBlock> check) =>
            Tick(now, chaos, new WeakPointTimes(chargeSeconds, activeSeconds, activeSeconds), points.Length, check);

        /// <summary>
        /// Un paso del anfitrión a la hora del servidor <paramref name="now"/>. <paramref name="check"/> valida a un
        /// escalador frente a un punto con las reglas del D1 (fase, Sacudida, agarre, distancia, incapacitado); el
        /// <paramref name="chaos"/> de aquí manda sobre la fase: fuera de Caos todo vuelve a reposo.
        /// <paramref name="climbers"/> son los escaladores conectados ahora, para el enganche. Devuelve true si algún
        /// punto cambió o se ganó.
        /// </summary>
        public bool Tick(double now, bool chaos, in WeakPointTimes times, int climbers,
                         Func<ulong, int, WeakPointBlock> check)
        {
            Array.Clear(cutMask, 0, cutMask.Length);
            Array.Clear(cuts, 0, cuts.Length);

            bool changed = false;
            if (!chaos)
            {
                for (int i = 0; i < points.Length; i++)
                {
                    if (points[i].Stage == WeakPointStage.Idle) continue;
                    if (points[i].Stage == WeakPointStage.Charging)
                    {
                        cutMask[i] = true;
                        cuts[i] = WeakPointBlock.NotChaos;
                    }
                    changed = true;
                }
                changed |= Won;
                Reset();
                return changed;
            }
            if (Won) return false; // ganado: quieto hasta que empiece la Resolución

            // Cargas: se cortan si dejan de pedirlas o rompen una regla; las completas esperan a activarse en orden.
            completed.Clear();
            for (int i = 0; i < points.Length; i++)
            {
                WeakPointState s = points[i];
                if (s.Stage != WeakPointStage.Charging) continue;

                WeakPointBlock block = WeakPointBlock.None;
                bool keeps = IsRequesting(s.Climber, out int wanted) && wanted == i &&
                             (block = check(s.Climber, i)) == WeakPointBlock.None;
                if (!keeps)
                {
                    // Cortada: se retira su petición para que no empiece sola otra vez.
                    if (wanted == i) Release(s.Climber);
                    points[i] = default;
                    cutMask[i] = true;
                    cuts[i] = block;
                    changed = true;
                }
                else if (now >= s.Until)
                {
                    completed.Add(i);
                }
            }

            // Activaciones por orden de hora: cada una con su ventana o con el enganche, y la victoria en ese instante.
            if (completed.Count > 1) completed.Sort(byActivation);
            int slots = EngageSlots(points.Length, climbers);
            foreach (int i in completed)
            {
                WeakPointState s = points[i];
                double at = s.Until;
                bool engage = EngagedAt(at) < slots;
                points[i] = WeakPointState.Active(s.Climber, at, engage ? times.Engage : times.Window, engage);
                Release(s.Climber);
                Activations++;
                if (engage) Engages++;
                changed = true;
                if (!Won && AllActiveAt(at))
                {
                    Won = true;
                    WonAt = at;
                    foreach (WeakPointState p in points)
                        if (p.Engaged && p.IsActiveAt(at))
                            EngageHeldSeconds = Math.Max(EngageHeldSeconds, at - p.Since);
                }
            }
            if (Won)
            {
                requests.Clear();
                return true;
            }

            // Puntos activos que acaban su ventana o su enganche sin victoria.
            for (int i = 0; i < points.Length; i++)
            {
                if (points[i].Stage != WeakPointStage.Active || now < points[i].Until) continue;
                points[i] = default;
                FailedWindows++;
                changed = true;
            }

            // Peticiones que pueden empezar, por orden de llegada: un punto libre y las reglas cumplidas.
            foreach (Pending request in requests)
            {
                WeakPointState s = points[request.Point];
                if (s.Stage != WeakPointStage.Idle) continue; // la suya en curso, de otro o activo: espera
                if (check(request.Climber, request.Point) != WeakPointBlock.None) continue;
                points[request.Point] = WeakPointState.Charging(request.Climber, now, times.Charge);
                changed = true;
            }
            return changed;
        }

        // Puntos enganchados y activos a esa hora: ocupan enganche.
        int EngagedAt(double time)
        {
            int count = 0;
            foreach (WeakPointState s in points)
                if (s.Engaged && s.IsActiveAt(time))
                    count++;
            return count;
        }

        bool AllActiveAt(double time)
        {
            if (points.Length == 0) return false;
            foreach (WeakPointState s in points)
                if (!s.IsActiveAt(time))
                    return false;
            return true;
        }
    }
}
