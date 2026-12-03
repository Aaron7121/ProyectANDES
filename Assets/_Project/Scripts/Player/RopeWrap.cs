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

        struct Pivot
        {
            public Transform Frame;
            public Vector3 Local;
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
        /// Pone al día los apoyos para el extremo en <paramref name="end"/>, que el frame anterior estaba en
        /// <paramref name="previousEnd"/>. <paramref name="ignore"/>: el escalador, para que su propio cuerpo no cuente.
        /// </summary>
        public void Update(Vector3 anchor, Vector3 end, Vector3 previousEnd, in RopeWrapSettings settings, Transform ignore)
        {
            // Un apoyo cuyo collider desapareció ya no sujeta.
            for (int i = pivots.Count - 1; i >= 0; i--)
                if (pivots[i].Frame == null)
                    pivots.RemoveAt(i);

            // Desenrollar: si desde el punto anterior ya se ve el extremo, el último apoyo sobra.
            while (pivots.Count > 0 &&
                   !Blocked(BeforeLast(anchor), end, settings.UnwrapRadius, settings.Layers, ignore, out _))
                pivots.RemoveAt(pivots.Count - 1);

            // Enrollar: hasta dos apoyos por frame (una esquina y la siguiente).
            for (int k = 0; k < 2 && pivots.Count < MaxPivots; k++)
            {
                Vector3 from = Last(anchor);
                if (!Blocked(from, end, 0f, settings.Layers, ignore, out RaycastHit hit)) break;

                // Barrido: el primer punto entre el extremo anterior y el de ahora en que la línea se tapa.
                bool swept = !Blocked(from, previousEnd, 0f, settings.Layers, ignore, out _);
                float clear = 0f;
                if (swept)
                {
                    float blocked = 1f;
                    for (int s = 0; s < SweepSteps; s++)
                    {
                        float mid = 0.5f * (clear + blocked);
                        if (Blocked(from, Vector3.Lerp(previousEnd, end, mid), 0f, settings.Layers, ignore,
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
                pivots.Add(new Pivot
                {
                    Frame = frame,
                    Local = frame.InverseTransformPoint(point),
                    Surface = hit.collider.GetComponentInParent<IClimbSurface>(),
                });
            }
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
        bool Blocked(Vector3 from, Vector3 to, float radius, LayerMask layers, Transform ignore, out RaycastHit nearest)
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
