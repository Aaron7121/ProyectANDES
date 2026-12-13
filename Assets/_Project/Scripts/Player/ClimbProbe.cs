using UnityEngine;

namespace ANDES.Player
{
    /// <summary>Superficie encontrada por <see cref="ClimbProbe"/>: qué es, dónde y hacia dónde mira.</summary>
    public readonly struct ClimbContact
    {
        public readonly IClimbSurface Surface;
        public readonly Collider Collider;
        public readonly Vector3 Point;
        public readonly Vector3 Normal;

        public ClimbContact(IClimbSurface surface, Collider collider, Vector3 point, Vector3 normal)
        {
            Surface = surface;
            Collider = collider;
            Point = point;
            Normal = normal;
        }
    }

    /// <summary>
    /// Consultas físicas del agarre (S1 · B4, issue #30; ADR-006, decisión 2). Solo se agarra lo que tiene un
    /// <see cref="IClimbSurface"/> (el componente Climbable) en su collider o en un padre, con cualquier ángulo: pared,
    /// voladizo, techo o suelo (B8, issue #49; ADR-010). Toda consulta ignora los colliders del propio escalador y los
    /// triggers, y se queda con el primer obstáculo: si delante hay algo no escalable, no se agarra lo que haya detrás.
    /// </summary>
    public static class ClimbProbe
    {
        const int MaxHits = 16;
        static readonly RaycastHit[] Hits = new RaycastHit[MaxHits];
        static readonly Collider[] Overlaps = new Collider[MaxHits];

        // Profundidades, detrás del plano de la cara, desde las que se busca la cara siguiente al doblar una esquina
        // exterior: justo detrás del borde y un poco más adentro, por si la cara siguiente está inclinada.
        static readonly float[] WrapDepths = { 0.05f, 0.25f };

        /// <summary>
        /// Busca agarre con una esfera lanzada desde <paramref name="origin"/> (el pecho) hacia
        /// <paramref name="direction"/>; <paramref name="reach"/> es la distancia máxima del origen a la superficie.
        /// Devuelve false si lo primero que toca no es una superficie escalable.
        /// </summary>
        public static bool TryFindGrip(Vector3 origin, Vector3 direction, float radius, float reach, LayerMask layers,
                                       Transform self, out ClimbContact grip)
        {
            grip = default;
            float sweep = Mathf.Max(0f, reach - radius); // la esfera toca la superficie a «radius» de su centro
            if (!TrySphereCast(origin, direction, radius, sweep, layers, self, out RaycastHit hit)) return false;
            return TryAsGrip(hit, out grip);
        }

        /// <summary>Prioriza la intención frontal y luego el contacto visible más cercano alrededor del pecho.
        /// Los barridos también funcionan sobre las mallas no convexas del coloso.</summary>
        public static bool TryFindGripAround(Vector3 chest, Vector3 forward, float radius, float reach,
                                             LayerMask layers, Transform self, out ClimbContact grip)
        {
            grip = default;
            int count = Physics.OverlapSphereNonAlloc(chest, reach, Overlaps, layers, QueryTriggerInteraction.Ignore);
            bool hasMesh = false;
            bool checkedFront = false;
            float best = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                Collider c = Overlaps[i];
                if (IsSelf(c, self) || c.TryGetComponent(out ISmoothSurface _)) continue;
                if (!c.GetComponentInParent<IClimbSurface>().IsUsable()) continue;
                if (!checkedFront)
                {
                    checkedFront = true;
                    if (TryFindGrip(chest, forward, radius, reach, layers, self, out grip)) return true;
                }

                // ClosestPoint solo admite primitivas y mallas convexas. Comprobar siempre el primer obstáculo.
                if (c is not (BoxCollider or SphereCollider or CapsuleCollider or MeshCollider { convex: true }))
                {
                    hasMesh = true;
                    continue;
                }
                Vector3 toSurface = c.ClosestPoint(chest) - chest;
                if (toSurface.sqrMagnitude >= best ||
                    !TryFollowSurface(chest, toSurface.normalized, reach, layers, self, out ClimbContact contact)) continue;
                best = (contact.Point - chest).sqrMagnitude;
                grip = contact;
            }
            if (!hasMesh) return best < float.PositiveInfinity;

            for (int y = -1; y <= 1; y++)
            for (int x = -1; x <= 1; x++)
            for (int z = -1; z <= 1; z++)
            {
                if (x == 0 && y == 0 && z == 0) continue;
                Vector3 direction = new Vector3(x, y, z).normalized;
                if (!TrySphereCast(chest, direction, radius, reach, layers, self, out RaycastHit hit) ||
                    !TryAsGrip(hit, out ClimbContact candidate)) continue;
                // Un barrido oblicuo puede tocar fuera del radio aunque la misma cara esté al alcance.
                if ((candidate.Point - chest).sqrMagnitude > reach * reach &&
                    !TryFollowSurface(chest, -hit.normal, reach, layers, self, out candidate)) continue;
                float d = (candidate.Point - chest).sqrMagnitude;
                if (d >= best) continue;
                best = d;
                grip = candidate;
            }
            return best < float.PositiveInfinity;
        }

        /// <summary>Recupera el punto que viaja con la superficie solo si aún es el primer contacto visible.</summary>
        public static bool TryRecoverGrip(Vector3 chest, BasePoint recent, Collider collider, float reach,
                                          LayerMask layers, Transform self, out ClimbContact grip)
        {
            grip = default;
            if (!recent.IsSet || collider == null) return false;
            Vector3 delta = recent.Surface.Frame.TransformPoint(recent.Local) - chest;
            if (delta.sqrMagnitude > reach * reach ||
                !TryRaycast(chest, delta.normalized, reach, layers, self, out RaycastHit hit) ||
                hit.collider != collider || !TryAsGrip(hit, out grip)) return false;
            return grip.Surface == recent.Surface;
        }

        /// <summary>
        /// Busca agarre bajo el escalador con un rayo hacia abajo desde <paramref name="origin"/> (el pecho), hasta
        /// <paramref name="reach"/>: el suelo escalable que pisa o al que está a punto de caer (B8, issue #49).
        /// </summary>
        public static bool TryFindGripBelow(Vector3 origin, float reach, LayerMask layers, Transform self,
                                            out ClimbContact grip)
        {
            grip = default;
            if (!TryRaycast(origin, Vector3.down, reach, layers, self, out RaycastHit hit)) return false;
            return TryAsGrip(hit, out grip);
        }

        /// <summary>
        /// Igual que <see cref="TryFindGrip"/> pero con un rayo: la normal sale exacta de la cara tocada, sin el
        /// redondeo de la esfera en las aristas. Se usa para seguir la superficie mientras se trepa.
        /// </summary>
        public static bool TryFollowSurface(Vector3 origin, Vector3 direction, float reach, LayerMask layers,
                                            Transform self, out ClimbContact grip)
        {
            grip = default;
            if (!TryRaycast(origin, direction, reach, layers, self, out RaycastHit hit)) return false;
            return TryAsGrip(hit, out grip);
        }

        /// <summary>
        /// Dobla una esquina exterior (B8, issue #49): la cara agarrada se acabó en la dirección del paso. Busca la cara
        /// siguiente con rayos que salen de un punto pasado el borde y justo detrás del plano de la cara actual, y
        /// vuelven en contra del paso, hacia el borde. Sirve igual para rodear un costado, pasar por encima de una
        /// pared al lomo o bajar por el otro lado. Como el resto, devuelve false si lo que toca no es escalable.
        /// </summary>
        /// <param name="chest">Pecho del escalador antes del paso, a <paramref name="surfaceOffset"/> de la cara.</param>
        /// <param name="stepDirection">Dirección del paso, en el plano de la cara (unitaria).</param>
        /// <param name="stepLength">Largo del paso, en metros.</param>
        /// <param name="normal">Normal de la cara actual, hacia el escalador.</param>
        public static bool TryWrapOuterCorner(Vector3 chest, Vector3 stepDirection, float stepLength, Vector3 normal,
                                              float surfaceOffset, float reach, LayerMask layers, Transform self,
                                              out ClimbContact grip)
        {
            grip = default;
            Vector3 ahead = chest + stepDirection * stepLength;
            float distance = stepLength + surfaceOffset + reach;
            foreach (float depth in WrapDepths)
            {
                Vector3 origin = ahead - normal * (surfaceOffset + depth);
                if (TryRaycast(origin, -stepDirection, distance, layers, self, out RaycastHit hit))
                    return TryAsGrip(hit, out grip);
            }
            return false;
        }

        /// <summary>
        /// True si un golpe es una superficie escalable: tiene un IClimbSurface usable, con cualquier ángulo, y su collider
        /// no está marcado como liso (<see cref="ISmoothSurface"/>, GDD 5.2).
        /// </summary>
        public static bool TryAsGrip(RaycastHit hit, out ClimbContact grip)
        {
            grip = default;
            if (hit.collider.TryGetComponent(out ISmoothSurface _)) return false;
            var surface = hit.collider.GetComponentInParent<IClimbSurface>();
            if (!surface.IsUsable()) return false;

            grip = new ClimbContact(surface, hit.collider, hit.point, hit.normal);
            return true;
        }

        /// <summary>True si la superficie con esta normal se pisa: su inclinación no pasa del límite.</summary>
        public static bool IsWalkableSlope(Vector3 normal, float slopeLimit) =>
            Vector3.Angle(normal, Vector3.up) <= slopeLimit;

        /// <summary>Rayo que devuelve el primer collider sólido que no es del escalador.</summary>
        public static bool TryRaycast(Vector3 origin, Vector3 direction, float distance, LayerMask layers,
                                      Transform self, out RaycastHit hit)
        {
            int count = Physics.RaycastNonAlloc(origin, direction, Hits, distance, layers, QueryTriggerInteraction.Ignore);
            return TryNearest(count, self, out hit);
        }

        /// <summary>
        /// Esfera lanzada que devuelve el primer collider sólido que no es del escalador. Si la esfera ya lo toca al
        /// salir, el punto y la normal salen de un rayo por su centro; si ese rayo no lo toca, no cuenta.
        /// </summary>
        public static bool TrySphereCast(Vector3 origin, Vector3 direction, float radius, float distance,
                                         LayerMask layers, Transform self, out RaycastHit hit)
        {
            int count = Physics.SphereCastNonAlloc(origin, radius, direction, Hits, distance, layers,
                                                   QueryTriggerInteraction.Ignore);
            if (!TryNearest(count, self, out hit)) return false;
            if (hit.distance > 0f) return true;

            // Solape inicial: Unity no da punto ni normal útiles.
            Collider overlapped = hit.collider;
            return overlapped.Raycast(new Ray(origin, direction), out hit, distance + radius);
        }

        /// <summary>True si una cápsula de pie con estas medidas cabe sobre <paramref name="feet"/>.</summary>
        public static bool HasRoomToStand(Vector3 feet, float height, float radius, LayerMask layers, Transform self)
        {
            // Se despega un poco del suelo para no contar como obstáculo la superficie que se pisa.
            const float lift = 0.05f;
            Vector3 bottom = feet + Vector3.up * (radius + lift);
            Vector3 top = feet + Vector3.up * Mathf.Max(height - radius, radius + lift);
            int count = Physics.OverlapCapsuleNonAlloc(bottom, top, radius, Overlaps, layers,
                                                       QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                if (!IsSelf(Overlaps[i], self)) return false;
            return true;
        }

        static bool TryNearest(int count, Transform self, out RaycastHit nearest)
        {
            nearest = default;
            float best = float.PositiveInfinity;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = Hits[i];
                if (IsSelf(hit.collider, self) || hit.distance >= best) continue;
                best = hit.distance;
                nearest = hit;
            }
            return best < float.PositiveInfinity;
        }

        static bool IsSelf(Collider collider, Transform self) =>
            self != null && collider.transform.IsChildOf(self);
    }
}
