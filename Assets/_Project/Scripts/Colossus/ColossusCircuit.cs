using System;
using UnityEngine;

namespace ANDES.Colossus
{
    /// <summary>
    /// Forma del circuito del coloso (S3 · B2, issue #68): un estadio, dos rectas iguales unidas por dos medias vueltas.
    /// Cada media vuelta entra y sale por una rampa de curvatura (clotoide, como las curvas de transición de las vías):
    /// así el giro empieza poco a poco y la cabeza, a casi 19 m del centro, no recibe un tirón al empezar a girar.
    /// </summary>
    public struct ColossusCircuitParams
    {
        /// <summary>Largo de cada recta, en metros.</summary>
        public float StraightLength;

        /// <summary>Radio de la parte circular de cada media vuelta, en metros.</summary>
        public float TurnRadius;

        /// <summary>Largo de cada rampa de curvatura (entrada y salida de la vuelta), en metros.</summary>
        public float TransitionLength;

        /// <summary>Encendido, gira a la derecha (visto desde arriba, en el sentido de las agujas del reloj).</summary>
        public bool TurnRight;
    }

    /// <summary>
    /// Circuito cerrado en el espacio de la raíz del coloso (ADR-017): empieza en el origen, mirando a +Z, al principio de
    /// una recta. Posición y rumbo son función pura de la distancia recorrida, iguales en todas las máquinas con el mismo
    /// asset. La primera mitad se integra una vez al construirlo; la segunda es la primera girada media vuelta alrededor
    /// del centro del estadio, así que el circuito cierra exacto.
    /// </summary>
    public sealed class ColossusCircuit
    {
        const double MaxStep = 0.5; // metros entre puntos de la tabla de la primera mitad

        readonly double straight, transition, arc, curvature, sign, halfLength, step;
        readonly double[] xs, zs;
        readonly double centerX, centerZ;

        public ColossusCircuitParams Params { get; }

        /// <summary>Largo de una vuelta, en metros.</summary>
        public double Length => 2.0 * halfLength;

        /// <summary>Curvatura máxima (1 / radio), en 1/m: la de la parte circular de las vueltas.</summary>
        public float MaxCurvature => (float)curvature;

        /// <summary>Lo que cambia la curvatura por metro en las rampas, en 1/m²: lo que hace crecer el giro.</summary>
        public float MaxCurvatureRate => transition > 0.0 ? (float)(curvature / transition) : 0f;

        public ColossusCircuit(in ColossusCircuitParams p)
        {
            Params = p;
            double radius = Math.Max(1.0, p.TurnRadius);
            straight = Math.Max(0.0, p.StraightLength);
            // Cada media vuelta gira 180°: las dos rampas suman lo que una curva de radio constante de su largo total
            // (κ·Lr), así que la parte circular mide πR − Lr. La rampa no puede pasar de πR.
            transition = Math.Min(Math.Max(0.0, p.TransitionLength), Math.PI * radius);
            arc = Math.PI * radius - transition;
            curvature = 1.0 / radius;
            sign = p.TurnRight ? 1.0 : -1.0;
            halfLength = straight + 2.0 * transition + arc;

            int n = Math.Max(1, (int)Math.Ceiling(halfLength / MaxStep));
            step = halfLength / n;
            xs = new double[n + 1];
            zs = new double[n + 1];
            for (int i = 0; i < n; i++)
            {
                Integrate(i * step, step, out double dx, out double dz);
                xs[i + 1] = xs[i] + dx;
                zs[i + 1] = zs[i] + dz;
            }
            centerX = xs[n] * 0.5;
            centerZ = zs[n] * 0.5;
        }

        /// <summary>
        /// Posición (en el plano, y = 0) y rumbo (grados sobre Y, 0 = +Z) a <paramref name="distance"/> metros del
        /// inicio. Cualquier distancia vale: se reduce a una vuelta.
        /// </summary>
        public void Sample(double distance, out Vector3 position, out float yawDegrees)
        {
            double s = distance % Length;
            if (s < 0.0) s += Length;

            bool second = s >= halfLength;
            if (second) s -= halfLength;

            int i = Math.Min((int)(s / step), xs.Length - 2);
            double s0 = i * step;
            Integrate(s0, s - s0, out double dx, out double dz);
            double x = xs[i] + dx, z = zs[i] + dz, heading = Heading(s);

            // Segunda mitad: la primera girada 180° alrededor del centro del estadio.
            if (second)
            {
                x = 2.0 * centerX - x;
                z = 2.0 * centerZ - z;
                heading += Math.PI;
            }

            position = new Vector3((float)x, 0f, (float)z);
            yawDegrees = (float)(heading * (180.0 / Math.PI));
        }

        /// <summary>Curvatura con signo a <paramref name="distance"/> metros del inicio (positiva, giro a la derecha).</summary>
        public float Curvature(double distance)
        {
            double s = distance % halfLength;
            if (s < 0.0) s += halfLength;
            double u = s - straight;
            if (u <= 0.0) return 0f;
            double k;
            if (u < transition) k = curvature * u / transition;
            else if (u < transition + arc) k = curvature;
            else k = curvature * Math.Max(0.0, 2.0 * transition + arc - u) / Math.Max(transition, 1e-9);
            return (float)(sign * k);
        }

        // Rumbo en la primera mitad, en radianes: la integral de la curvatura, que es lineal en las rampas (clotoide).
        double Heading(double s)
        {
            double u = s - straight;
            if (u <= 0.0) return 0.0;
            double k = curvature, lr = transition, h;
            if (u < lr) h = k * u * u / (2.0 * lr);
            else if (u < lr + arc) h = k * lr / 2.0 + k * (u - lr);
            else
            {
                double w = Math.Min(u - lr - arc, lr);
                h = k * lr / 2.0 + k * arc + k * (w - w * w / (2.0 * lr));
            }
            return sign * h;
        }

        // Desplazamiento de s a s + length siguiendo el rumbo (regla de Simpson con 4 tramos): (sen θ, cos θ) por metro.
        void Integrate(double s, double length, out double dx, out double dz)
        {
            dx = dz = 0.0;
            if (length <= 0.0) return;
            const int parts = 4;
            double h = length / parts;
            for (int j = 0; j <= parts; j++)
            {
                double weight = j == 0 || j == parts ? 1.0 : (j % 2 == 1 ? 4.0 : 2.0);
                double heading = Heading(s + j * h);
                dx += weight * Math.Sin(heading);
                dz += weight * Math.Cos(heading);
            }
            dx *= h / 3.0;
            dz *= h / 3.0;
        }
    }
}
