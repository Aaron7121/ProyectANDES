using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// IK de dos huesos (hombro-codo-mano, cadera-rodilla-pie) en espacio de mundo, sin estado ni componentes. Lo usa
    /// <see cref="ClimberLimbRig"/> en LateUpdate, con el cuerpo ya colocado en este frame, así que una mano clavada no
    /// va un frame por detrás de lo que agarra.
    /// <para>Conserva el plano en que el clip dobla el codo o la rodilla; <c>bendHint</c> solo decide si la extremidad
    /// está recta. Cerca del alcance máximo frena poco a poco (<see cref="SoftReach"/>): sin eso el codo se estira de
    /// golpe.</para>
    /// </summary>
    public static class LimbSolver
    {
        const float Epsilon = 1e-5f;

        /// <summary>
        /// Distancia que la extremidad estira de verdad para un objetivo a <paramref name="distance"/>. Igual hasta
        /// <paramref name="softStart"/> (fracción de <paramref name="length"/>); desde ahí se acerca a
        /// <paramref name="length"/> sin alcanzarlo.
        /// </summary>
        public static float SoftReach(float distance, float length, float softStart)
        {
            float start = length * Mathf.Clamp(softStart, 0f, 0.999f);
            if (distance <= start) return distance;
            float range = length - start;
            return start + range * (1f - Mathf.Exp(-(distance - start) / range));
        }

        /// <summary>
        /// Giros de mundo que llevan la punta a <paramref name="target"/>. Se aplican por la izquierda: primero
        /// <paramref name="midTurn"/> al hueso medio y después <paramref name="rootTurn"/> al de arriba. False si la
        /// extremidad no tiene largo o el objetivo está en su raíz: entonces no hay giro.
        /// </summary>
        public static bool Solve(Vector3 root, Vector3 mid, Vector3 tip, Vector3 target, Vector3 bendHint,
                                 float softStart, out Quaternion rootTurn, out Quaternion midTurn)
        {
            rootTurn = midTurn = Quaternion.identity;
            Vector3 upper = mid - root, lower = tip - mid, toTarget = target - root;
            float a = upper.magnitude, b = lower.magnitude, wanted = toTarget.magnitude;
            if (a < Epsilon || b < Epsilon || wanted < Epsilon) return false;

            // Ni más estirada que su largo ni más plegada que la diferencia de sus huesos.
            float distance = Mathf.Max(SoftReach(wanted, a + b, softStart), Mathf.Abs(a - b) + Epsilon);

            Vector3 axis = Vector3.Cross(upper, lower);
            if (axis.sqrMagnitude < 1e-6f * a * a * b * b) axis = Vector3.Cross(bendHint, tip - root);
            if (axis.sqrMagnitude < Epsilon * Epsilon) axis = Vector3.Cross(bendHint, toTarget);
            if (axis.sqrMagnitude < Epsilon * Epsilon) return false;
            axis = axis.normalized;

            // Doblez: 0 = recta. Girar el hueso de abajo alrededor del eje en positivo la dobla más.
            float bend = Mathf.Atan2(Vector3.Cross(upper, lower).magnitude, Vector3.Dot(upper, lower));
            float wantedBend = Mathf.PI - Mathf.Acos(Mathf.Clamp((a * a + b * b - distance * distance) / (2f * a * b), -1f, 1f));
            midTurn = Turn(axis, wantedBend - bend);

            Vector3 newTip = upper + midTurn * lower;
            rootTurn = Between(newTip, toTarget, axis);
            return true;
        }

        static Quaternion Turn(Vector3 unitAxis, float radians)
        {
            float s = Mathf.Sin(radians * 0.5f);
            return new Quaternion(unitAxis.x * s, unitAxis.y * s, unitAxis.z * s, Mathf.Cos(radians * 0.5f));
        }

        // Giro más corto de una dirección a otra. Si son opuestas, alrededor de «fallback» (perpendicular a la primera).
        static Quaternion Between(Vector3 from, Vector3 to, Vector3 fallback)
        {
            Vector3 cross = Vector3.Cross(from, to);
            float angle = Mathf.Atan2(cross.magnitude, Vector3.Dot(from, to));
            if (angle < Epsilon) return Quaternion.identity;
            return Turn(angle > Mathf.PI - 1e-3f ? fallback : cross.normalized, angle);
        }
    }
}
