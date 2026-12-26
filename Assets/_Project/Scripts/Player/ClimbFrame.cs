using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Orientación del escalador sobre una cara escalable de cualquier ángulo (S1 · B8, issue #49; ADR-010). Funciones
    /// puras para probarlas en EditMode. La cara se describe por su normal, que apunta hacia el escalador. Al escalar el
    /// cuerpo mira hacia la cara y su «arriba» queda en el plano de la cara:
    /// <list type="bullet">
    /// <item>En caras empinadas (paredes y voladizos) es la vertical proyectada: el escalador cuelga con la cabeza
    /// arriba, como hasta ahora.</item>
    /// <item>En caras planas (suelos y techos) no hay vertical que proyectar: se conserva la orientación con la que se
    /// llegó, trasladada a través del borde (<see cref="Transport"/>). Sobre un suelo el cuerpo queda tumbado, con la
    /// cabeza hacia donde avanzaba.</item>
    /// </list>
    /// </summary>
    public static class ClimbFrame
    {
        // Por debajo de esto (0,1 m de largo al cuadrado) una proyección no da una dirección fiable.
        const float MinSqr = 0.01f;

        /// <summary>
        /// True si la cara es una pared o un voladizo: más inclinada que lo pisable y menos que su simétrico por debajo
        /// (180° menos el límite), que ya es un techo.
        /// </summary>
        public static bool IsSteep(Vector3 normal, float walkableSlopeLimit)
        {
            float slope = Vector3.Angle(normal, Vector3.up);
            return slope > walkableSlopeLimit && slope < 180f - walkableSlopeLimit;
        }

        /// <summary>
        /// Lleva una dirección de una cara a la siguiente girándola lo mismo que gira la normal, como si se doblara la
        /// esquina que comparten. Por ejemplo, «arriba» en una pared pasa a ser «hacia dentro» al coronarla, y «hacia
        /// el borde» en un suelo pasa a ser «hacia abajo» al bajar por el otro lado. Devuelve cero si no queda dirección.
        /// </summary>
        public static Vector3 Transport(Vector3 direction, Vector3 fromNormal, Vector3 toNormal) =>
            OnPlane(Quaternion.FromToRotation(fromNormal, toNormal) * direction, toNormal);

        /// <summary>
        /// «Arriba» del cuerpo sobre una cara: la vertical proyectada si la cara es empinada; si no, o si la proyección
        /// no da dirección, <paramref name="carriedUp"/> (la orientación con que se llega) y por último
        /// <paramref name="fallback"/>. Siempre devuelve un vector unitario en el plano de la cara.
        /// </summary>
        public static Vector3 BodyUp(Vector3 normal, Vector3 carriedUp, Vector3 fallback, float walkableSlopeLimit)
        {
            if (IsSteep(normal, walkableSlopeLimit))
            {
                Vector3 vertical = OnPlane(Vector3.up, normal);
                if (vertical != Vector3.zero) return vertical;
            }

            Vector3 carried = OnPlane(carriedUp, normal);
            if (carried != Vector3.zero) return carried;

            Vector3 other = OnPlane(fallback, normal);
            if (other != Vector3.zero) return other;

            // Último recurso: cualquier dirección del plano.
            Vector3 any = OnPlane(Vector3.forward, normal);
            return any != Vector3.zero ? any : OnPlane(Vector3.right, normal);
        }

        /// <summary>
        /// Hacia dónde mira al soltarse: a la pared, o hacia donde apuntaba la cabeza si estaba bajo un techo, que es hacia donde
        /// miraba al agarrarse.
        /// </summary>
        public static Vector3 ReleaseForward(Vector3 normal, Vector3 bodyUp, float walkableSlopeLimit) =>
            IsRoof(normal, walkableSlopeLimit) ? bodyUp : -normal;

        /// <summary>True si la cara es un techo: mira hacia abajo y está demasiado tumbada para colgar cabeza arriba.</summary>
        public static bool IsRoof(Vector3 normal, float walkableSlopeLimit) =>
            normal.y < 0f && !IsSteep(normal, walkableSlopeLimit);

        /// <summary>True si, agarrado a esa cara, va tumbado encima: se puede pisar.</summary>
        public static bool LiesOn(Vector3 normal, float walkableSlopeLimit) =>
            normal.y > 0f && !IsSteep(normal, walkableSlopeLimit);

        /// <summary>
        /// Grados que hay que girar el «arriba» del stick, alrededor de la normal, para que <paramref name="stick"/> (x =
        /// derecha, y = arriba) lleve por la cara hacia <paramref name="direction"/>. Cero si no hay stick o dirección.
        /// </summary>
        public static float StickTwist(Vector3 normal, Vector3 bodyUp, Vector2 stick, Vector3 direction)
        {
            Vector3 along = OnPlane(direction, normal);
            if (along == Vector3.zero || stick.sqrMagnitude < 1e-6f) return 0f;
            float pushed = Mathf.Atan2(stick.x, stick.y) * Mathf.Rad2Deg;
            return Mathf.DeltaAngle(pushed, Vector3.SignedAngle(bodyUp, along, normal));
        }

        /// <summary>Derecha sobre la cara para un «arriba» dado, mirando hacia la cara.</summary>
        public static Vector3 Right(Vector3 normal, Vector3 up) => Vector3.Cross(normal, up).normalized;

        /// <summary>Proyección normalizada en el plano de la cara, o cero si casi no queda nada.</summary>
        public static Vector3 OnPlane(Vector3 direction, Vector3 normal)
        {
            Vector3 projected = Vector3.ProjectOnPlane(direction, normal);
            return projected.sqrMagnitude < MinSqr ? Vector3.zero : projected.normalized;
        }
    }
}
