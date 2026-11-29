using System;
using System.Collections.Generic;

namespace ANDES.Encounter
{
    /// <summary>
    /// Lo que decide el anfitrión sobre los puntos débiles (S4 · B1, issue #82; ADR-002 y ADR-021), sin red ni escena para
    /// las pruebas EditMode. Los clientes piden cargar un punto y dejan de pedirlo; cada frame <see cref="Tick"/> valida a
    /// cada uno con las reglas (<see cref="WeakPointRules"/>), empieza, corta o completa cargas y apaga los puntos activos
    /// al acabar su ventana. <c>WeakPoints</c> publica el resultado en red.
    /// <para>Un escalador pide un solo punto a la vez y un punto lo carga un solo escalador: el primero que lo pidió. Una
    /// petición que aún no puede empezar espera; el cliente la retira si no ve su carga empezar a tiempo. Una carga cortada
    /// retira su petición, así que no vuelve a empezar sola.</para>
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

        public WeakPointHost(int count)
        {
            points = new WeakPointState[Math.Max(0, count)];
            cuts = new WeakPointBlock[points.Length];
            cutMask = new bool[points.Length];
        }

        public int Count => points.Length;

        public WeakPointState this[int index] => points[index];

        /// <summary>
        /// Si en el último <see cref="Tick"/> se cortó la carga del punto, la regla que la cortó; si la cortó dejar de
        /// pedirla o cambiar de punto, <see cref="WeakPointBlock.None"/>. Solo tiene sentido si <see cref="WasCut"/>.
        /// </summary>
        public WeakPointBlock CutReason(int index) => cuts[index];

        /// <summary>En el último <see cref="Tick"/> se cortó la carga del punto.</summary>
        public bool WasCut(int index) => cutMask[index];

        /// <summary>Peticiones pendientes o en curso.</summary>
        public int RequestCount => requests.Count;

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

        /// <summary>Todo en reposo y sin peticiones (al salir de Caos).</summary>
        public void Reset()
        {
            Array.Clear(points, 0, points.Length);
            requests.Clear();
        }

        /// <summary>
        /// Un paso del anfitrión a la hora del servidor <paramref name="now"/>. <paramref name="check"/> valida a un
        /// escalador frente a un punto con las reglas del D1 (fase, Sacudida, agarre, distancia, incapacitado); el
        /// <paramref name="chaos"/> de aquí manda sobre la fase: fuera de Caos todo vuelve a reposo. La carga se completa
        /// a la hora exacta (inicio + segundos de carga), no al frame que la ve, para que el borde de la ventana del B2 no
        /// dependa de los frames. Devuelve true si algún punto cambió.
        /// </summary>
        public bool Tick(double now, bool chaos, float chargeSeconds, float activeSeconds,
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
                Reset();
                return changed;
            }

            for (int i = 0; i < points.Length; i++)
            {
                WeakPointState s = points[i];
                switch (s.Stage)
                {
                    case WeakPointStage.Active:
                        if (now >= s.Until)
                        {
                            points[i] = default;
                            changed = true;
                        }
                        break;

                    case WeakPointStage.Charging:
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
                            points[i] = WeakPointState.Active(s.Climber, s.Until, activeSeconds);
                            Release(s.Climber);
                            changed = true;
                        }
                        break;
                }
            }

            // Peticiones que pueden empezar, por orden de llegada: un punto libre y las reglas cumplidas.
            foreach (Pending request in requests)
            {
                WeakPointState s = points[request.Point];
                if (s.Stage != WeakPointStage.Idle) continue; // la suya en curso, de otro o activo: espera
                if (check(request.Climber, request.Point) != WeakPointBlock.None) continue;
                points[request.Point] = WeakPointState.Charging(request.Climber, now, chargeSeconds);
                changed = true;
            }
            return changed;
        }
    }
}
