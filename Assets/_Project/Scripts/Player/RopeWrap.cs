using System.Collections.Generic;
using UnityEngine;

namespace ANDES.Player
{
    /// <summary>Cómo se enrolla la cuerda en lo que toca (S4 · B5, issue #88). Sale de <see cref="ClimbTuning"/>.</summary>
    public readonly struct RopeWrapSettings
    {
        public readonly LayerMask Layers;
        public readonly float Offset;
        public readonly float UnwrapRadius;

        public RopeWrapSettings(LayerMask layers, float offset, float unwrapRadius)
        {
            Layers = layers;
            Offset = Mathf.Max(0.01f, offset);
            UnwrapRadius = Mathf.Max(0f, unwrapRadius);
        }
    }

    /// <summary>
    /// La cuerda de un ancla rodeando lo que se interpone entre el ancla y el escalador (S4 · B5, issue #88; ADR-023):
    /// el coloso, una pared o el suelo. Es la técnica clásica de la cuerda que se enrolla (la ninja rope de Worms): una
    /// pila de puntos de apoyo. Cada frame se quita el último apoyo si desde el anterior ya se ve al escalador, y se añade
    /// uno donde la línea del último apoyo al escalador choca con algo.
    /// <list type="bullet">
    /// <item>Los apoyos se guardan en el espacio local del collider que tocan, así que van con el hueso del coloso cuando
    /// se mueve.</item>
    /// <item>El punto de choque se busca barriendo entre la posición del frame anterior y la de este (bisección): así cae
    /// cerca de la arista que la cuerda dobla y no en la cara por la que entró. El apoyo sale de la cara y de la arista
    /// (hacia la línea que aún pasaba libre) para que el tramo siguiente no corte la esquina.</item>
    /// <item>Para soltar un apoyo, la línea al anterior debe estar libre con un grosor (<see cref="RopeWrapSettings.UnwrapRadius"/>);
    /// para añadirlo basta un rayo. Esa diferencia evita que la cuerda se enrolle y desenrolle en frames alternos.</item>
    /// </list>
    /// Entre compañeros (GDD 4.2, 21 dic 2026) se mueven los dos extremos y la cuerda se enrolla y se suelta por los dos.
    /// Ahí, además, un apoyo solo se suelta si la cuerda puede salir de él sin atravesar nada: en una viga o una
    /// plataforma fina los dos se ven por debajo, pero la cuerda sigue pasando por encima. Si un apoyo que mira hacia
    /// arriba queda por encima de los dos, la arista los sostiene (<see cref="Rests"/>).
    /// La usan el motor del dueño (la regla de la cuerda) y la cuerda dibujada en cada máquina, que la calcula con lo
    /// que ve: no viaja por la red.
    /// </summary>
    public sealed class RopeWrap
    {
        /// <summary>Apoyos como mucho. Más no se añaden: la cuerda pasa a través.</summary>
        public const int MaxPivots = 12;

        const float StartMargin = 0.05f; // el rayo no empieza pegado al apoyo, que está sobre una superficie
        const float EndMargin = 0.1f;    // ni llega al pecho, que está dentro del propio cuerpo
        const float MinSegment = 0.05f;  // un apoyo nuevo a menos de esto del anterior no se añade
        const int SweepSteps = 6;
        const int HookSteps = 8;            // rayos por lado al mirar si la cuerda está enganchada en algo fino
        const float SupportSlope = 0.25f;   // cuánto debe mirar hacia arriba un apoyo para aguantar peso (0 = pared)

        struct Pivot
        {
            public Transform Frame;
            public Vector3 Local;
            public Vector3 Out; // hacia fuera de lo que toca, en el espacio de Frame (sin escala)
            public IClimbSurface Surface;
        }

        readonly List<Pivot> pivots = new();
        readonly RaycastHit[] hits = new RaycastHit[16];

        /// <summary>Apoyos entre el ancla y el escalador.</summary>
        public int Count => pivots.Count;

        /// <summary>El apoyo <paramref name="index"/> en mundo, con la pose de este frame (0 = el más cercano al ancla).</summary>
        public Vector3 PointAt(int index)
        {
            Pivot p = pivots[index];
            return p.Frame != null ? p.Frame.TransformPoint(p.Local) : p.Local;
        }

        /// <summary>La superficie escalable del último apoyo, si la tiene (la que lo lleva al colgar).</summary>
        public IClimbSurface LastSurface => pivots.Count > 0 ? pivots[^1].Surface : null;

        /// <summary>El último punto fijo de la cuerda: el último apoyo, o el ancla si no hay.</summary>
        public Vector3 Last(Vector3 anchor) => pivots.Count > 0 ? PointAt(pivots.Count - 1) : anchor;

        /// <summary>El punto fijo anterior al último: el penúltimo apoyo, o el ancla. Sin apoyos, el ancla.</summary>
        public Vector3 BeforeLast(Vector3 anchor) => pivots.Count > 1 ? PointAt(pivots.Count - 2) : anchor;

        /// <summary>Metros de cuerda entre el ancla y el último apoyo, por todos los apoyos.</summary>
        public float FixedLength(Vector3 anchor)
        {
            float sum = 0f;
            Vector3 from = anchor;
            for (int i = 0; i < pivots.Count; i++)
            {
                Vector3 to = PointAt(i);
                sum += Vector3.Distance(from, to);
                from = to;
            }
            return sum;
        }

        /// <summary>Largo total de la cuerda hasta <paramref name="end"/>, rodeando los apoyos.</summary>
        public float PathLength(Vector3 anchor, Vector3 end) => FixedLength(anchor) + Vector3.Distance(Last(anchor), end);

        public void Clear() => pivots.Clear();

        /// <summary>
        /// Copia los apoyos de <paramref name="other"/>; con <paramref name="reversed"/>, vistos desde el otro extremo. Para
        /// cambiar de ancla en una cordada sin perder las aristas por las que ya pasa la cuerda.
        /// </summary>
        public void CopyFrom(RopeWrap other, bool reversed)
        {
            pivots.Clear();
            pivots.AddRange(other.pivots);
            if (reversed) pivots.Reverse();
        }

        /// <summary>Los mismos apoyos, vistos desde el otro extremo.</summary>
        public void Reverse() => pivots.Reverse();

        /// <summary>
        /// La cuerda descansa en una arista que aguanta el peso de los dos extremos: algún apoyo mira hacia arriba y el más
        /// cercano a cada extremo no queda más de <paramref name="tolerance"/> metros por debajo de él. En un poste vertical
        /// (apoyos que miran de lado) no: la cuerda resbalaría.
        /// </summary>
        public bool Rests(Vector3 anchor, Vector3 end, float tolerance)
        {
            if (pivots.Count == 0) return false;
            if (PointAt(0).y + tolerance < anchor.y || PointAt(pivots.Count - 1).y + tolerance < end.y) return false;
            foreach (Pivot p in pivots)
                if (p.Frame != null && p.Frame.TransformDirection(p.Out).y > SupportSlope)
                    return true;
            return false;
        }

        /// <summary>
        /// Pone al día los apoyos para el extremo en <paramref name="end"/>, que el frame anterior estaba en
        /// <paramref name="previousEnd"/>. <paramref name="ignore"/>: el escalador, para que su propio cuerpo no cuente.
        /// </summary>
        public void Update(Vector3 anchor, Vector3 end, Vector3 previousEnd, in RopeWrapSettings settings, Transform ignore)
        {
            ForgetLost();
            Follow(false, false, anchor, end, previousEnd, settings, ignore, null);
        }

        /// <summary>
        /// Lo mismo con los dos extremos en movimiento (la cuerda entre compañeros): primero el del ancla, que el frame
        /// anterior estaba en <paramref name="previousAnchor"/>, y luego el otro. Así cada uno deja un apoyo en la arista
        /// por la que cae. <paramref name="ignoreAnchor"/>: el cuerpo del compañero, que tampoco cuenta.
        /// </summary>
        public void Update(Vector3 anchor, Vector3 previousAnchor, Vector3 end, Vector3 previousEnd,
                           in RopeWrapSettings settings, Transform ignore, Transform ignoreAnchor)
        {
            ForgetLost();
            Follow(true, true, previousEnd, anchor, previousAnchor, settings, ignore, ignoreAnchor);
            Follow(false, true, anchor, end, previousEnd, settings, ignore, ignoreAnchor);
        }

        // Un apoyo cuyo collider desapareció ya no sujeta.
        void ForgetLost()
        {
            for (int i = pivots.Count - 1; i >= 0; i--)
                if (pivots[i].Frame == null)
                    pivots.RemoveAt(i);
        }

        // Un extremo se movió de previousEnd a end y el otro (fixedEnd) está quieto. front: el que se movió es el del ancla,
        // el principio de la lista. hooks: al soltar un apoyo, mira también si la cuerda sigue enganchada en algo fino.
        void Follow(bool front, bool hooks, Vector3 fixedEnd, Vector3 end, Vector3 previousEnd,
                    in RopeWrapSettings settings, Transform ignore, Transform ignoreAnchor)
        {
            // Desenrollar: si desde el punto anterior ya se ve el extremo, el último apoyo sobra.
            while (pivots.Count > 0)
            {
                Vector3 before = pivots.Count > 1 ? PointAt(front ? 1 : pivots.Count - 2) : fixedEnd;
                if (Blocked(before, end, settings.UnwrapRadius, settings.Layers, ignore, ignoreAnchor, out _)) break;
                int near = front ? 0 : pivots.Count - 1;
                if (hooks && Hooked(before, PointAt(near), end, settings.Layers, ignore, ignoreAnchor)) break;
                pivots.RemoveAt(near);
            }

            // Enrollar: hasta dos apoyos por frame (una esquina y la siguiente).
            for (int k = 0; k < 2 && pivots.Count < MaxPivots; k++)
            {
                Vector3 from = pivots.Count > 0 ? PointAt(front ? 0 : pivots.Count - 1) : fixedEnd;
                if (!Blocked(from, end, 0f, settings.Layers, ignore, ignoreAnchor, out RaycastHit hit)) break;

                // Barrido: el primer punto entre el extremo anterior y el de ahora en que la línea se tapa.
                bool swept = !Blocked(from, previousEnd, 0f, settings.Layers, ignore, ignoreAnchor, out _);
                float clear = 0f;
                if (swept)
                {
                    float blocked = 1f;
                    for (int s = 0; s < SweepSteps; s++)
                    {
                        float mid = 0.5f * (clear + blocked);
                        if (Blocked(from, Vector3.Lerp(previousEnd, end, mid), 0f, settings.Layers, ignore, ignoreAnchor,
                                    out RaycastHit h))
                        {
                            blocked = mid;
                            hit = h;
                        }
                        else clear = mid;
                    }
                }

                // Fuera de la cara que tocó y, en una arista, también hacia la línea que aún pasaba libre: así el tramo
                // siguiente no corta la esquina.
                Vector3 point = hit.point + hit.normal * settings.Offset;
                if (swept)
                {
                    Vector3 graze = ClosestOnSegment(from, Vector3.Lerp(previousEnd, end, clear), hit.point);
                    Vector3 outward = graze - hit.point;
                    if (outward.sqrMagnitude > 1e-8f) point += outward.normalized * settings.Offset;
                }
                if ((point - from).sqrMagnitude < MinSegment * MinSegment) break;
                Transform frame = hit.collider.transform;
                var pivot = new Pivot
                {
                    Frame = frame,
                    Local = frame.InverseTransformPoint(point),
                    Out = frame.InverseTransformDirection((point - hit.point).normalized),
                    Surface = hit.collider.GetComponentInParent<IClimbSurface>(),
                };
                if (front) pivots.Insert(0, pivot);
                else pivots.Add(pivot);
            }
        }

        // ¿Hay algo dentro del triángulo que barrería la cuerda al salir del apoyo hacia la línea recta? Se mira con rayos
        // desde los dos puntos vecinos. Entonces la cuerda pasa por encima de eso y no se puede soltar.
        bool Hooked(Vector3 before, Vector3 pivot, Vector3 end, LayerMask layers, Transform ignore, Transform ignoreAnchor)
        {
            for (int s = 1; s < HookSteps; s++)
            {
                float t = s / (float)HookSteps;
                if (Blocked(before, Vector3.Lerp(pivot, end, t), 0f, layers, ignore, ignoreAnchor, out _) ||
                    Blocked(end, Vector3.Lerp(pivot, before, t), 0f, layers, ignore, ignoreAnchor, out _))
                    return true;
            }
            return false;
        }

        static readonly RaycastHit[] sweepHits = new RaycastHit[8];

        /// <summary>
        /// Lo primero que toca un punto de la cuerda al ir de <paramref name="from"/> a <paramref name="to"/>: lo que la
        /// cuerda rodea según <paramref name="settings"/>, sin disparadores, escaladores ni el cuerpo de
        /// <paramref name="ignore"/>. Para que la cuerda dibujada se apoye en el coloso en vez de atravesarlo.
        /// </summary>
        public static bool Sweep(Vector3 from, Vector3 to, in RopeWrapSettings settings, Transform ignore,
                                 out RaycastHit hit)
        {
            hit = default;
            Vector3 delta = to - from;
            float length = delta.magnitude;
            if (length < 1e-5f) return false;
            int count = Physics.RaycastNonAlloc(from, delta / length, sweepHits, length, settings.Layers,
                                                QueryTriggerInteraction.Ignore);
            bool found = false;
            float best = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                RaycastHit h = sweepHits[i];
                if (h.collider is CharacterController) continue;
                if (ignore != null && h.collider.transform.IsChildOf(ignore)) continue;
                if (h.distance >= best) continue;
                best = h.distance;
                hit = h;
                found = true;
            }
            return found;
        }

        static Vector3 ClosestOnSegment(Vector3 a, Vector3 b, Vector3 p)
        {
            Vector3 ab = b - a;
            float lengthSq = ab.sqrMagnitude;
            if (lengthSq < 1e-8f) return a;
            return a + ab * Mathf.Clamp01(Vector3.Dot(p - a, ab) / lengthSq);
        }

        // ¿Algo entre los dos puntos? Ni disparadores, ni escaladores (su CharacterController), ni el propio cuerpo.
        bool Blocked(Vector3 from, Vector3 to, float radius, LayerMask layers, Transform ignore, Transform ignoreAnchor,
                     out RaycastHit nearest)
        {
            nearest = default;
            Vector3 delta = to - from;
            float length = delta.magnitude - StartMargin - EndMargin;
            if (length <= 0f) return false;
            Vector3 direction = delta.normalized;
            Vector3 origin = from + direction * StartMargin;
            int count = radius > 0f
                ? Physics.SphereCastNonAlloc(origin, radius, direction, hits, length, layers, QueryTriggerInteraction.Ignore)
                : Physics.RaycastNonAlloc(origin, direction, hits, length, layers, QueryTriggerInteraction.Ignore);

            bool found = false;
            float best = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                RaycastHit h = hits[i];
                if (h.collider is CharacterController) continue;
                if (ignore != null && h.collider.transform.IsChildOf(ignore)) continue;
                if (ignoreAnchor != null && h.collider.transform.IsChildOf(ignoreAnchor)) continue;
                if (radius > 0f && h.distance <= 0f) continue; // la esfera ya tocaba al empezar: no es lo que tapa
                if (h.distance >= best) continue;
                best = h.distance;
                nearest = h;
                found = true;
            }
            return found;
        }
    }
}
