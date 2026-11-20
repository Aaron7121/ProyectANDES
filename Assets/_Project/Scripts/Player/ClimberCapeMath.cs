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
        /// atrás poco a poco.
        /// </summary>
        public static Vector3 LimitStep(Vector3 next, Vector3 carried, float maxStep)
        {
            Vector3 delta = next - carried;
            float sqr = delta.sqrMagnitude;
            if (sqr <= maxStep * maxStep) return next;
            return carried + delta * (maxStep / Mathf.Sqrt(sqr));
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
