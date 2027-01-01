using System;
using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Viento del entorno para la capa (ADR-018): una dirección con ráfagas calculadas de la hora del servidor y una
    /// semilla. Solo depende de la hora, la posición y estos números, así que cada máquina ve la misma ráfaga sin enviar
    /// nada (ADR-002).
    /// </summary>
    public struct CapeWind
    {
        /// <summary>Hacia dónde sopla (unitario).</summary>
        public Vector3 Direction;
        /// <summary>m/s sin ráfaga.</summary>
        public float BaseSpeed;
        /// <summary>m/s que suma una ráfaga en su punto más fuerte.</summary>
        public float GustSpeed;
        /// <summary>Segundos entre valores de ráfaga.</summary>
        public float GustSeconds;
        /// <summary>m/s de flameo, arriba y abajo.</summary>
        public float FlutterSpeed;
        /// <summary>Segundos entre valores de flameo.</summary>
        public float FlutterSeconds;
        /// <summary>m/s a los que la ráfaga cruza el mundo; 0 = llega a todos a la vez.</summary>
        public float TravelSpeed;
        public int Seed;

        public static CapeWind From(ClimberCapeTuning t) => new()
        {
            Direction = t.windDirection.sqrMagnitude > 1e-8f ? t.windDirection.normalized : Vector3.zero,
            BaseSpeed = t.windSpeed,
            GustSpeed = t.gustSpeed,
            GustSeconds = Mathf.Max(0.1f, t.gustSeconds),
            FlutterSpeed = t.flutterSpeed,
            FlutterSeconds = Mathf.Max(0.02f, t.flutterSeconds),
            TravelSpeed = t.gustTravelSpeed,
            Seed = t.windSeed,
        };
    }

    public enum CapeShapeKind : byte { Sphere, Capsule, Box }

    /// <summary>Un colisionador de la capa, en mundo.</summary>
    public struct CapeShape
    {
        public CapeShapeKind Kind;
        /// <summary>Esfera: centro en A. Cápsula: de A a B. Caja: centro en A.</summary>
        public Vector3 A, B;
        public float Radius;
        /// <summary>Solo caja.</summary>
        public Quaternion Rotation;
        /// <summary>Solo caja.</summary>
        public Vector3 HalfExtents;
    }

    /// <summary>Posición y giro de un marco (el pecho, real o suavizado).</summary>
    public readonly struct CapeFrame
    {
        public readonly Vector3 Position;
        public readonly Quaternion Rotation;

        public CapeFrame(Vector3 position, Quaternion rotation)
        {
            Position = position;
            Rotation = rotation;
        }

        public static CapeFrame Of(Transform t) => new(t.position, t.rotation);
    }

    /// <summary>
    /// La parte pura de <see cref="ClimberCape"/> (ADR-018): paso de Verlet con arrastre hacia el aire, uniones entre
    /// cadenas, largo de los huesos, choques con esfera, cápsula y caja, tope por frame y viento. Sin estado ni
    /// transforms, para probarla en EditMode.
    /// </summary>
    public static class ClimberCapeMath
    {
        const float Epsilon = 1e-6f;

        /// <summary>
        /// Un paso de Verlet en espacio de mundo, al estilo de SpringBone de VRM. La velocidad es lo que se movió el
        /// frame anterior (escalada por <paramref name="dtRatio"/> si el frame dura distinto) y se frena hacia la del
        /// aire con <paramref name="drag"/> (1/s): con aire quieto, al moverse el escalador la tela se queda atrás (el
        /// viento del movimiento); con viento, la tela lo sigue. Después se suma la aceleración (gravedad, rigidez).
        /// </summary>
        public static Vector3 VerletStep(Vector3 current, Vector3 previous, float dtRatio, Vector3 airVelocity,
                                         float drag, Vector3 acceleration, float dt)
        {
            Vector3 air = airVelocity * dt;
            Vector3 moved = (current - previous) * dtRatio;
            float keep = Mathf.Exp(-Mathf.Max(0f, drag) * dt);
            return current + air + (moved - air) * keep + acceleration * (dt * dt);
        }

        /// <summary>
        /// Une dos puntos de cadenas vecinas para que se muevan como una tela: corrige una fracción del error de
        /// distancia, repartida a partes iguales (el punto medio no se mueve). Estirada usa <paramref name="stretch"/>;
        /// junta, <paramref name="compression"/> (baja: la tela se pliega en vez de empujar).
        /// </summary>
        public static void SolveDistance(ref Vector3 a, ref Vector3 b, float rest, float stretch, float compression)
        {
            Vector3 delta = b - a;
            float length = delta.magnitude;
            if (length < Epsilon) return;
            float error = length - rest;
            float stiffness = error > 0f ? stretch : compression;
            if (stiffness <= 0f) return;
            Vector3 correction = delta * (0.5f * Mathf.Clamp01(stiffness) * error / length);
            a += correction;
            b -= correction;
        }

        /// <summary>
        /// Deja la punta de un hueso a su largo desde la cabeza, en la misma dirección. Si coinciden, la deja en
        /// <paramref name="fallback"/>.
        /// </summary>
        public static Vector3 KeepLength(Vector3 head, Vector3 tail, float length, Vector3 fallback)
        {
            Vector3 delta = tail - head;
            float current = delta.magnitude;
            return current < Epsilon ? fallback : head + delta * (length / current);
        }

        /// <summary>Pesos (baricéntricas) del punto del triángulo ABC más cercano a <paramref name="p"/>.</summary>
        public static Vector3 ClosestOnTriangle(Vector3 p, Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 ab = b - a, ac = c - a, ap = p - a;
            float d1 = Vector3.Dot(ab, ap), d2 = Vector3.Dot(ac, ap);
            if (d1 <= 0f && d2 <= 0f) return new Vector3(1f, 0f, 0f);
            Vector3 bp = p - b;
            float d3 = Vector3.Dot(ab, bp), d4 = Vector3.Dot(ac, bp);
            if (d3 >= 0f && d4 <= d3) return new Vector3(0f, 1f, 0f);
            float vc = d1 * d4 - d3 * d2;
            if (vc <= 0f && d1 >= 0f && d3 <= 0f)
            {
                float v = d1 / (d1 - d3);
                return new Vector3(1f - v, v, 0f);
            }
            Vector3 cp = p - c;
            float d5 = Vector3.Dot(ab, cp), d6 = Vector3.Dot(ac, cp);
            if (d6 >= 0f && d5 <= d6) return new Vector3(0f, 0f, 1f);
            float vb = d5 * d2 - d1 * d6;
            if (vb <= 0f && d2 >= 0f && d6 <= 0f)
            {
                float w = d2 / (d2 - d6);
                return new Vector3(1f - w, 0f, w);
            }
            float va = d3 * d6 - d5 * d4;
            if (va <= 0f && d4 >= d3 && d5 >= d6)
            {
                float w = (d4 - d3) / (d4 - d3 + (d5 - d6));
                return new Vector3(0f, 1f - w, w);
            }
            float k = 1f / (va + vb + vc);
            return new Vector3(1f - vb * k - vc * k, vb * k, vc * k);
        }

        /// <summary>
        /// Hacia dónde miran los triángulos de la malla de cadenas: 1 si su normal sale del cuerpo, −1 si entra. Los
        /// puntos van por cadena, de la raíz al borde, y <paramref name="stride"/> es cuántos tiene cada una.
        /// </summary>
        public static float Outward(Vector3[] points, int chains, int stride)
        {
            Vector3 center = Vector3.zero;
            foreach (Vector3 p in points) center += p / points.Length;
            float sum = 0f;
            for (int k = 0; k < chains; k++)
                for (int j = 0; j + 1 < stride; j++)
                {
                    Vector3 a = points[k * stride + j], b = points[k * stride + j + 1];
                    Vector3 c = points[(k + 1) % chains * stride + j];
                    sum += Vector3.Dot(Vector3.Cross(b - a, c - a), a - center);
                }
            return sum < 0f ? -1f : 1f;
        }

        /// <summary>Saca un punto de radio <paramref name="radius"/> de una esfera. True si lo movió.</summary>
        public static bool CollideSphere(ref Vector3 point, float radius, Vector3 center, float sphereRadius)
        {
            Vector3 delta = point - center;
            float min = radius + sphereRadius;
            float sqr = delta.sqrMagnitude;
            if (sqr >= min * min) return false;
            float distance = Mathf.Sqrt(sqr);
            point = center + (distance < Epsilon ? Vector3.up : delta / distance) * min;
            return true;
        }

        /// <summary>Punto del segmento AB más cercano a <paramref name="point"/>.</summary>
        public static Vector3 ClosestOnSegment(Vector3 point, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float sqr = ab.sqrMagnitude;
            if (sqr < Epsilon * Epsilon) return a;
            float t = Mathf.Clamp01(Vector3.Dot(point - a, ab) / sqr);
            return a + ab * t;
        }

        /// <summary>
        /// Saca un punto de una cápsula (segmento AB con radio): como una esfera centrada en el punto del eje más
        /// cercano. True si lo movió.
        /// </summary>
        public static bool CollideCapsule(ref Vector3 point, float radius, Vector3 a, Vector3 b, float capsuleRadius) =>
            CollideSphere(ref point, radius, ClosestOnSegment(point, a, b), capsuleRadius);

        /// <summary>Saca un punto de radio <paramref name="radius"/> de un colisionador.</summary>
        public static void Collide(ref Vector3 point, float radius, in CapeShape shape)
        {
            switch (shape.Kind)
            {
                case CapeShapeKind.Sphere:
                    CollideSphere(ref point, radius, shape.A, shape.Radius);
                    break;
                case CapeShapeKind.Capsule:
                    CollideCapsule(ref point, radius, shape.A, shape.B, shape.Radius);
                    break;
                default:
                    CollideBox(ref point, radius, shape.A, shape.Rotation, shape.HalfExtents);
                    break;
            }
        }

        /// <summary>
        /// Saca un punto de una caja orientada (centro, giro y medias medidas). Fuera de la caja, lo aparta hasta su
        /// radio de la superficie más cercana; dentro, sale por la cara más cercana. True si lo movió.
        /// </summary>
        public static bool CollideBox(ref Vector3 point, float radius, Vector3 center, Quaternion rotation,
                                      Vector3 halfExtents)
        {
            Quaternion inverse = Quaternion.Inverse(rotation);
            Vector3 local = inverse * (point - center);
            Vector3 clamped = new(Mathf.Clamp(local.x, -halfExtents.x, halfExtents.x),
                                  Mathf.Clamp(local.y, -halfExtents.y, halfExtents.y),
                                  Mathf.Clamp(local.z, -halfExtents.z, halfExtents.z));
            Vector3 outside = local - clamped;
            float sqr = outside.sqrMagnitude;
            if (sqr > Epsilon * Epsilon)
            {
                if (sqr >= radius * radius) return false;
                local = clamped + outside * (radius / Mathf.Sqrt(sqr));
            }
            else
            {
                // Dentro (o justo en la superficie): sale por la cara más cercana.
                float dx = halfExtents.x - Mathf.Abs(local.x);
                float dy = halfExtents.y - Mathf.Abs(local.y);
                float dz = halfExtents.z - Mathf.Abs(local.z);
                if (dx <= dy && dx <= dz) local.x = Sign(local.x) * (halfExtents.x + radius);
                else if (dy <= dz) local.y = Sign(local.y) * (halfExtents.y + radius);
                else local.z = Sign(local.z) * (halfExtents.z + radius);
            }
            point = center + rotation * local;
            return true;

            static float Sign(float v) => v < 0f ? -1f : 1f;
        }

        /// <summary>
        /// Tope por frame: el punto no se aparta más de <paramref name="maxStep"/> de donde estaría si siguiera rígido
        /// al pecho (<paramref name="carried"/>). Así una sacudida no dispara la capa, pero al caer o correr se queda
        /// atrás poco a poco. Hasta <paramref name="knee"/> veces el tope pasa tal cual; por encima se comprime con una
        /// tangente hiperbólica que nunca pasa del tope, sin el quiebro de un corte seco (la pendiente vale 1 a ambos
        /// lados de la rodilla). Rodilla 1 = corte seco en el tope; 0 = todo se comprime.
        /// </summary>
        public static Vector3 LimitStep(Vector3 next, Vector3 carried, float maxStep, float knee)
        {
            Vector3 delta = next - carried;
            float length = delta.magnitude;
            float start = maxStep * Mathf.Clamp01(knee);
            if (length <= start) return next;
            float room = maxStep - start;
            float limited = room > Epsilon ? start + room * Tanh((length - start) / room) : maxStep;
            return carried + delta * (limited / length);
        }

        static float Tanh(float x) => (float)Math.Tanh(x);

        /// <summary>
        /// Lleva un punto pegado al marco <paramref name="from"/> a donde queda pegado a <paramref name="to"/> (movimiento
        /// rígido).
        /// </summary>
        public static Vector3 Follow(Vector3 point, in CapeFrame from, in CapeFrame to) =>
            to.Position + to.Rotation * (Quaternion.Inverse(from.Rotation) * (point - from.Position));

        /// <summary>
        /// Marco suavizado: se acerca al real con una constante de tiempo de <paramref name="seconds"/> (exponencial,
        /// igual a cualquier frame rate). 0 segundos = el real.
        /// </summary>
        public static CapeFrame Smooth(in CapeFrame smoothed, in CapeFrame actual, float dt, float seconds)
        {
            if (seconds <= 0f) return actual;
            float t = 1f - Mathf.Exp(-dt / seconds);
            return new CapeFrame(Vector3.Lerp(smoothed.Position, actual.Position, t),
                                 Quaternion.Slerp(smoothed.Rotation, actual.Rotation, t));
        }

        /// <summary>
        /// Lo que la capa siente como inercia de un paso del pecho de <paramref name="from"/> a <paramref name="to"/>:
        /// una fracción del desplazamiento (<paramref name="movement"/>) y otra del giro (<paramref name="rotation"/>).
        /// </summary>
        public static CapeFrame Partial(in CapeFrame from, in CapeFrame to, float movement, float rotation) =>
            new(Vector3.Lerp(from.Position, to.Position, Mathf.Clamp01(movement)),
                Quaternion.Slerp(from.Rotation, to.Rotation, Mathf.Clamp01(rotation)));

        /// <summary>
        /// La parte del paso del pecho (de <paramref name="chestBefore"/> a <paramref name="chestNow"/>) que la capa no
        /// siente como inercia: se le aplica rígida, a la posición y a la anterior, así que no le da velocidad. La que
        /// sí siente es el desplazamiento y el giro de <paramref name="feltBefore"/> a <paramref name="feltNow"/>; el
        /// giro se toma siempre alrededor del pecho real, no del marco suavizado (que va retrasado), así que girar no
        /// desplaza la capa de lado. Si ambos pasos coinciden, el punto no se mueve (inercia completa); si no se siente
        /// nada, sigue rígido al pecho.
        /// </summary>
        public static Vector3 CarryUnfelt(Vector3 point, in CapeFrame feltBefore, in CapeFrame feltNow,
                                          in CapeFrame chestBefore, in CapeFrame chestNow)
        {
            Quaternion chestTurn = chestNow.Rotation * Quaternion.Inverse(chestBefore.Rotation);
            Quaternion feltTurn = feltNow.Rotation * Quaternion.Inverse(feltBefore.Rotation);
            Vector3 feltMove = feltNow.Position - feltBefore.Position;
            return chestNow.Position - feltMove +
                   Quaternion.Inverse(feltTurn) * (chestTurn * (point - chestBefore.Position));
        }

        /// <summary>
        /// Velocidad del viento del entorno (m/s) a la hora del servidor <paramref name="serverTime"/>, para un punto
        /// que está <paramref name="along"/> metros en la dirección del viento: la ráfaga le llega
        /// along / TravelSpeed segundos más tarde. Ruido de valores con un hash entero de la hora y la semilla: la misma
        /// hora da la misma ráfaga en todas las máquinas, y la fase se calcula en double para no perder precisión tras
        /// horas de partida (como el coloso, ADR-017).
        /// </summary>
        public static float WindSpeed(double serverTime, float along, in CapeWind wind)
        {
            double time = wind.TravelSpeed > Epsilon ? serverTime - along / wind.TravelSpeed : serverTime;
            float gust = ValueNoise(time / wind.GustSeconds, wind.Seed);
            float flutter = ValueNoise(time / wind.FlutterSeconds, unchecked(wind.Seed * 31 + 7919)) * 2f - 1f;
            return Mathf.Max(0f, wind.BaseSpeed + wind.GustSpeed * gust * gust + wind.FlutterSpeed * flutter);
        }

        /// <summary>Ruido de valores entre 0 y 1, continuo, con un valor por entero y smoothstep entre ellos.</summary>
        public static float ValueNoise(double x, int seed)
        {
            double cell = Math.Floor(x);
            long index = (long)cell;
            float u = (float)(x - cell);
            float a = Hash01(index, seed);
            float b = Hash01(index + 1, seed);
            return a + (b - a) * (u * u * (3f - 2f * u));
        }

        /// <summary>Hash entero de 64 bits (finalizador de MurmurHash3) a [0, 1). Igual en cualquier máquina.</summary>
        public static float Hash01(long index, int seed)
        {
            unchecked
            {
                ulong h = (ulong)index * 0x9E3779B97F4A7C15UL ^ (ulong)(uint)seed * 0xC2B2AE3D27D4EB4FUL;
                h ^= h >> 33;
                h *= 0xFF51AFD7ED558CCDUL;
                h ^= h >> 33;
                h *= 0xC4CEB9FE1A85EC53UL;
                h ^= h >> 33;
                return (h >> 40) / 16777216f;
            }
        }
    }
}
