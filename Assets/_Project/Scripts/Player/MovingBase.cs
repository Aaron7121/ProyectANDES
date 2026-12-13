using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Un punto pegado a una superficie que se mueve (S2-3, issue #50; ADR-008): dónde estaba el escalador en el espacio
    /// de su base al terminar el frame. En el frame siguiente dice cuánto lo movió la base (el arrastre de pie y la
    /// velocidad que hereda al dejarla) y cuánto giró sobre la vertical. Es la «base» de Unreal
    /// (<c>FBasedMovementInfo</c>, ADR-006) para Caminar, Descansar y Escalar.
    /// </summary>
    public readonly struct BasePoint
    {
        public readonly IClimbSurface Surface;

        /// <summary>Posición en el espacio de la base (con su escala, como el agarre).</summary>
        public readonly Vector3 Local;

        /// <summary>Dónde estaba en mundo cuando se guardó.</summary>
        public readonly Vector3 World;

        /// <summary>Rotación de la base cuando se guardó.</summary>
        public readonly Quaternion FrameRotation;

        BasePoint(IClimbSurface surface, Vector3 local, Vector3 world, Quaternion frameRotation)
        {
            Surface = surface;
            Local = local;
            World = world;
            FrameRotation = frameRotation;
        }

        /// <summary>La base existe y se puede usar (no se destruyó ni se desactivó).</summary>
        public bool IsSet => Surface.IsUsable();

        public static BasePoint On(IClimbSurface surface, Vector3 world)
        {
            Transform frame = surface.Frame;
            return new BasePoint(surface, frame.InverseTransformPoint(world), world, frame.rotation);
        }

        /// <summary>Cuánto se movió el punto desde que se guardó, en mundo.</summary>
        public Vector3 Displacement() => Surface.Frame.TransformPoint(Local) - World;

        /// <summary>Giro de la base sobre la vertical desde que se guardó: lo que debe girar quien va de pie en ella.</summary>
        public Quaternion Turn() =>
            BaseMotion.Twist(Surface.Frame.rotation * Quaternion.Inverse(FrameRotation), Vector3.up);
    }

    /// <summary>Matemática pura de ir sobre algo que se mueve (S2-3, issue #50).</summary>
    public static class BaseMotion
    {
        /// <summary>
        /// Parte de <paramref name="rotation"/> que gira alrededor de <paramref name="axis"/> (descomposición giro-torsión).
        /// De pie solo se sigue la guiñada de la base: si se inclina, el escalador sigue derecho, como en Unreal con la
        /// rotación de la base.
        /// </summary>
        public static Quaternion Twist(Quaternion rotation, Vector3 axis)
        {
            axis.Normalize();
            var r = new Vector3(rotation.x, rotation.y, rotation.z);
            Vector3 p = Vector3.Project(r, axis);
            var twist = new Quaternion(p.x, p.y, p.z, rotation.w);
            float length = Mathf.Sqrt(twist.x * twist.x + twist.y * twist.y + twist.z * twist.z + twist.w * twist.w);
            if (length < 1e-6f) return Quaternion.identity; // giro de 180° perpendicular al eje: sin torsión
            return new Quaternion(twist.x / length, twist.y / length, twist.z / length, twist.w / length);
        }

        /// <summary>Velocidad tangente al suelo conservando el rumbo del stick. Solo penaliza la subida.</summary>
        public static Vector3 GroundVelocity(Vector3 wish, Vector3 normal, float speed, float limit, float uphillFraction)
        {
            if (normal.y <= 0f) return wish * speed;
            Vector3 tangent = wish - Vector3.up * (Vector3.Dot(wish, normal) / normal.y);
            Vector3 direction = tangent.normalized;
            float grade = Mathf.InverseLerp(0f, Mathf.Sin(limit * Mathf.Deg2Rad), direction.y);
            return direction * (wish.magnitude * speed * Mathf.Lerp(1f, uphillFraction, grade));
        }

        /// <summary>Gravedad sobre el plano. El impulso cuesta arriba no puede anular el deslizamiento.</summary>
        public static Vector3 Slide(Vector3 current, Vector3 normal, float gravity, float dt, float maxSpeed,
                                    float minSpeed = 0f)
        {
            if (normal.sqrMagnitude < 1e-8f) return current;
            normal.Normalize();
            Vector3 along = Vector3.ProjectOnPlane(Vector3.down * gravity, normal);
            Vector3 next = Vector3.ProjectOnPlane(current, normal) + along * dt;
            Vector3 downhill = along.normalized;
            next += downhill * Mathf.Max(0f, minSpeed - Vector3.Dot(next, downhill));
            return Vector3.ClampMagnitude(next, maxSpeed);
        }
    }

    /// <summary>
    /// Sacar al escalador de lo que lo atraviesa (S2-3, issue #50; ADR-015). El CharacterController de Unity solo se mueve
    /// con <c>Move</c>: nada que se mueva lo empuja, así que la plataforma (o el coloso) puede meterse en él, sobre todo
    /// si está de pie en el suelo y algo le barre por encima. Es el patrón que propone la documentación de
    /// <c>Physics.ComputePenetration</c> para un controlador propio: buscar lo que solapa y salir por el camino más corto.
    /// </summary>
    public static class Depenetration
    {
        /// <summary>
        /// Desplazamiento que separa a <paramref name="body"/> de todo lo que solapa en <paramref name="layers"/>, sin
        /// contar sus propios colliders ni a otros jugadores (otros CharacterController). Cero si no solapa nada.
        /// </summary>
        public static Vector3 Push(CharacterController body, Collider[] buffer, int layers)
        {
            Transform t = body.transform;
            Vector3 scale = t.lossyScale;
            float radius = body.radius * Mathf.Max(Mathf.Abs(scale.x), Mathf.Abs(scale.z));
            float half = Mathf.Max(0f, body.height * Mathf.Abs(scale.y) * 0.5f - radius);
            Vector3 center = t.TransformPoint(body.center);
            Vector3 axis = t.up * half;
            int count = Physics.OverlapCapsuleNonAlloc(center + axis, center - axis, radius, buffer, layers,
                                                       QueryTriggerInteraction.Ignore);

            Vector3 push = Vector3.zero;
            for (int i = 0; i < count; i++)
            {
                Collider other = buffer[i];
                if (other == null || other == body || other is CharacterController || other.transform.IsChildOf(t))
                    continue;
                // Cada uno desde donde dejó al escalador el anterior.
                if (Physics.ComputePenetration(body, t.position + push, t.rotation, other, other.transform.position,
                                               other.transform.rotation, out Vector3 direction, out float distance))
                    push += direction * distance;
            }
            return push;
        }
    }

    /// <summary>
    /// Altura de una caída (S2-3, issue #50; ADR-011): del punto más alto a donde aterriza. Si aterriza sobre el mismo
    /// cuerpo del que salió (la plataforma, el coloso), se mide en el espacio de la superficie de salida, así que lo
    /// que subió o bajó ese cuerpo durante la caída no cuenta; si no, en mundo.
    /// </summary>
    public sealed class FallMeter
    {
        Transform departure;
        Vector3 departureLocal;
        float peakWorld;
        float peakRelative;

        public bool Active { get; private set; }

        public void Begin(Vector3 position, Transform departureFrame)
        {
            Active = true;
            departure = departureFrame;
            departureLocal = departure != null ? departure.InverseTransformPoint(position) : Vector3.zero;
            peakWorld = position.y;
            peakRelative = 0f;
        }

        public void Sample(Vector3 position)
        {
            if (!Active) return;
            peakWorld = Mathf.Max(peakWorld, position.y);
            if (departure != null) peakRelative = Mathf.Max(peakRelative, Relative(position));
        }

        /// <summary>Termina la caída y devuelve su altura en metros (0 o más).</summary>
        public float End(Vector3 position, bool landedOnDeparture)
        {
            Sample(position);
            Active = false;
            float height = landedOnDeparture && departure != null
                ? peakRelative - Relative(position)
                : peakWorld - position.y;
            return Mathf.Max(0f, height);
        }

        /// <summary>Cancela sin medir (se agarró en el aire).</summary>
        public void Cancel() => Active = false;

        // Altura sobre el punto de salida, que viaja con la superficie.
        float Relative(Vector3 position) => position.y - departure.TransformPoint(departureLocal).y;
    }
}
