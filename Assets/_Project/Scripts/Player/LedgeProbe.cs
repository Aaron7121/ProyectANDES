using UnityEngine;

namespace ANDES.Player
{
    /// <summary>Borde al que se puede subir sin agarrarse, encontrado por <see cref="LedgeProbe"/>.</summary>
    public struct Ledge
    {
        /// <summary>Metros del borde por encima de los pies.</summary>
        public float Height;

        /// <summary>Metros en horizontal de los pies a la cara, y hacia dónde queda (unitario, horizontal).</summary>
        public float Distance;
        public Vector3 Inward;

        /// <summary>Dónde quedarán los pies.</summary>
        public Vector3 Feet;

        /// <summary>Lo que se pisa arriba y, si es escalable, su superficie.</summary>
        public Collider Top;
        public IClimbSurface Surface;

        /// <summary>La cara de delante se puede agarrar.</summary>
        public bool FaceGrips;
    }

    /// <summary>
    /// Busca un borde delante de quien corre o salta (Joel, 25 dic 2026): una cara empinada, a la altura de las manos o
    /// más abajo, con una repisa casi horizontal encima y sitio para estar de pie. Vale cualquier cosa sólida, sea o no
    /// escalable. No cuentan las zonas lisas, los demás escaladores, lo que se puede empujar ni los peldaños de una escalera.
    /// </summary>
    public static class LedgeProbe
    {
        const int MaxHits = 16;
        const float Thin = 0.08f;         // radio de la cápsula con que se busca la cara
        const float EdgeInside = 0.06f;   // cuánto se entra desde la cara para medir la altura del borde
        const float EdgeOutside = 0.12f;  // y cuánto se sale para ver desde dónde se sube
        const float TopTolerance = 0.35f; // desnivel admitido entre el borde y donde se pisa
        const float FacingDot = 0.5f;     // de frente, a no más de 60°
        static readonly RaycastHit[] Hits = new RaycastHit[MaxHits];

        /// <param name="feet">Pies del escalador.</param>
        /// <param name="direction">Hacia dónde va (unitario, horizontal).</param>
        /// <param name="reach">Metros desde los pies hasta la cara, como mucho.</param>
        /// <param name="inside">Metros hacia dentro del borde donde quedará de pie.</param>
        /// <param name="standoff">Distancia a la cara desde la que sube: ahí también debe caber.</param>
        public static bool TryFind(Vector3 feet, Vector3 direction, float reach, float minHeight, float maxHeight, float maxSlope,
                                   float inside, float standoff, CharacterController body, LayerMask layers, out Ledge ledge)
        {
            ledge = default;
            Transform self = body.transform;
            Vector3 low = feet + Vector3.up * (minHeight + Thin);
            Vector3 high = feet + Vector3.up * Mathf.Max(maxHeight - Thin, minHeight + Thin);
            if (!TryFace(low, high, direction, reach - Thin, layers, self, out RaycastHit face)) return false;
            if (!Solid(face.collider) || ClimbProbe.IsWalkableSlope(face.normal, body.slopeLimit)) return false;

            Vector3 inward = new(-face.normal.x, 0f, -face.normal.z);
            if (inward.sqrMagnitude < 0.04f) return false; // un techo o el canto de abajo de una losa
            inward.Normalize();
            if (Vector3.Dot(direction, inward) < FacingDot) return false;

            // El borde, justo detrás de la cara.
            var edge = new Vector3(face.point.x, feet.y, face.point.z);
            Vector3 above = edge + inward * EdgeInside + Vector3.up * (maxHeight + 0.1f);
            if (!ClimbProbe.TryRaycast(above, Vector3.down, maxHeight + 0.1f - minHeight, layers, self, out RaycastHit lip) ||
                lip.point.y - feet.y > maxHeight || !Flat(lip, maxSlope)) return false;

            // Lo que hay que subir de verdad: en una escalera, el peldaño de delante ya está casi a esa altura.
            float height = lip.point.y - feet.y;
            Vector3 before = edge - inward * EdgeOutside + Vector3.up * (height + 0.02f);
            if (ClimbProbe.TryRaycast(before, Vector3.down, height + 0.02f, layers, self, out RaycastHit step) &&
                lip.point.y - step.point.y < minHeight) return false;

            // Dónde se queda de pie, y el hueco para llegar: por encima del borde y junto a la cara.
            Vector3 over = edge + inward * inside + Vector3.up * (height + TopTolerance);
            if (!ClimbProbe.TryRaycast(over, Vector3.down, 2f * TopTolerance, layers, self, out RaycastHit top) ||
                !Flat(top, maxSlope)) return false;
            float distance = Vector3.Dot(edge - feet, inward);
            Vector3 beside = edge - inward * Mathf.Max(standoff, body.radius + body.skinWidth);
            if (ClimbProbe.TryRaycast(beside + Vector3.up * (height + TopTolerance), inward, standoff + inside, layers, self, out _) ||
                !ClimbProbe.HasRoomToStand(top.point, body.height, body.radius, layers, self) ||
                !ClimbProbe.HasRoomToStand(beside + Vector3.up * height, body.height, body.radius, layers, self)) return false;

            IClimbSurface surface = top.collider.GetComponentInParent<IClimbSurface>();
            if (!surface.IsUsable()) surface = null;
            if (surface != null && surface.Shake == SurfaceShake.Shaking) return false; // en plena Sacudida no se sube

            ledge = new Ledge
            {
                Height = height, Distance = distance, Inward = inward, Feet = top.point, Top = top.collider,
                Surface = surface, FaceGrips = ClimbProbe.TryAsGrip(face, out _),
            };
            return true;
        }

        static bool Flat(RaycastHit hit, float maxSlope) =>
            Solid(hit.collider) && Vector3.Angle(hit.normal, Vector3.up) <= maxSlope;

        static bool Solid(Collider collider) =>
            collider is not CharacterController && !collider.TryGetComponent(out ISmoothSurface _) &&
            (collider.attachedRigidbody == null || collider.attachedRigidbody.isKinematic);

        static bool TryFace(Vector3 low, Vector3 high, Vector3 direction, float distance, LayerMask layers, Transform self,
                            out RaycastHit nearest)
        {
            nearest = default;
            if (distance <= 0f) return false;
            int count = Physics.CapsuleCastNonAlloc(low, high, Thin, direction, Hits, distance, layers,
                                                    QueryTriggerInteraction.Ignore);
            float best = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = Hits[i];
                // Distancia 0: ya lo tocaba al salir y Unity no da ni punto ni normal.
                if (hit.distance <= 0f || hit.distance >= best || hit.collider.transform.IsChildOf(self)) continue;
                best = hit.distance;
                nearest = hit;
            }
            return best < float.PositiveInfinity;
        }
    }

    /// <summary>
    /// Lo que se pisa al coronar algo que no es escalable: el recorrido va en su espacio local, por si se mueve. No es una
    /// superficie en red, así que a los demás les llega la pose en el mundo.
    /// </summary>
    sealed class LedgeSurface : IClimbSurface
    {
        readonly Collider collider;

        public LedgeSurface(Collider collider) => this.collider = collider;

        public Transform Frame => collider.transform;
        public bool IsGrippable => collider != null && collider.enabled && collider.gameObject.activeInHierarchy;
        public SurfaceShake Shake => SurfaceShake.None;
        public double BalanceStart => double.NaN;
    }
}
