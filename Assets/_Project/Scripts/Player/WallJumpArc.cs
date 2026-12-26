using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Curva del salto en la pared (Joel, 25 dic 2026): sube y cae como algo con peso en vez de ir en línea recta. Empieza y
    /// termina donde la recta, así que las distancias no cambian. De lado describe un arco; hacia arriba pierde fuerza, pasa
    /// un poco del sitio y cae a él; por un suelo o un techo solo se separa y vuelve. Pura, para probarla en EditMode.
    /// </summary>
    public static class WallJumpArc
    {
        // Sale algo más rápido de lo que llega.
        const float Drag = 0.35f;

        /// <summary>Desplazamiento en la fracción <paramref name="u"/> (0 a 1) del tiempo del salto.</summary>
        /// <param name="along">El salto en línea recta: dirección por distancia, en metros.</param>
        /// <param name="up">Hacia arriba por la superficie; más corto cuanto más tumbada, y cero en un suelo o un techo.</param>
        /// <param name="outward">Hacia fuera de la superficie (unitario).</param>
        /// <param name="arc">Altura del arco, en partes de la distancia.</param>
        /// <param name="bulge">Cuánto se separa de la superficie, en partes de la distancia.</param>
        public static Vector3 At(Vector3 along, Vector3 up, Vector3 outward, float arc, float bulge, float u)
        {
            u = Mathf.Clamp01(u);
            float hump = u * (1f - u);
            return along * (u + Drag * hump) + (up * arc + outward * bulge) * (4f * hump * along.magnitude);
        }

        /// <summary>
        /// Metros que aún sube el salto desde la fracción <paramref name="u"/>; <paramref name="worldUp"/> es el «arriba» del
        /// mundo en los mismos ejes.
        /// </summary>
        public static float RiseLeft(Vector3 along, Vector3 up, Vector3 outward, float arc, float bulge, float u, Vector3 worldUp)
        {
            const int Steps = 20;
            float now = Vector3.Dot(At(along, up, outward, arc, bulge, u), worldUp), top = now;
            for (int i = 1; i <= Steps; i++)
                top = Mathf.Max(top, Vector3.Dot(At(along, up, outward, arc, bulge, Mathf.Lerp(u, 1f, i / (float)Steps)), worldUp));
            return top - now;
        }

        /// <summary>Velocidad máxima del salto, en veces la media. Es la de salida, hacia arriba. Sin curva, el doble.</summary>
        public static float PeakSpeed(float arc, float bulge)
        {
            if (arc <= 0f && bulge <= 0f) return 2f;
            return new Vector2(1f + Drag + 4f * Mathf.Max(0f, arc), 4f * Mathf.Max(0f, bulge)).magnitude;
        }
    }
}
