using System;
using UnityEngine;

namespace ANDES.Colossus
{
    /// <summary>
    /// Parámetros de la pose de prueba del coloso (S3 · B1, issue #67): pasos en el sitio con las cuatro patas y cabeceo
    /// de cuello y cabeza. Salen de <see cref="ColossusTuning"/>, que es el mismo asset en todas las máquinas; por la red
    /// solo viaja <see cref="ColossusState"/> (ADR-002, ADR-017). Ángulos en grados y periodos en segundos.
    /// </summary>
    public struct ColossusPoseParams
    {
        /// <summary>Apagado, todos los huesos quedan en su pose de reposo.</summary>
        public bool Moving;

        /// <summary>Segundos de un ciclo de paso completo de cada pata.</summary>
        public float StepPeriod;

        /// <summary>Balanceo del muslo hacia delante y atrás (amplitud).</summary>
        public float HipSwing;

        /// <summary>Flexión máxima de la rodilla, que se dobla mientras la pata avanza.</summary>
        public float KneeBend;

        public float NeckNod, NeckPeriod;
        public float HeadNod, HeadPeriod;
    }

    /// <summary>
    /// Brazo de palanca de cada articulación, en metros: distancia de la articulación al punto más lejano que mueve (su
    /// hueso y todo lo que cuelga de él). Convierte el giro en velocidad lineal para aplicar los topes del ADR-006.
    /// </summary>
    public struct ColossusLevers
    {
        public float Hip, Knee, Neck, Head;
    }

    /// <summary>
    /// Matemática pura de la pose del coloso (S3 · B1, issue #67; ADR-017): pose = f(parámetros, segundos desde el
    /// inicio del estado). Sin estado ni Unity Netcode, como <see cref="BodyMotion"/>: misma entrada, misma pose en todas
    /// las máquinas (ADR-002). Devuelve, por hueso, el giro relativo a su rotación de reposo.
    /// </summary>
    public static class ColossusPose
    {
        const double TwoPi = 2.0 * Math.PI;

        // Desfase de cada pata en el paso lateral de los cuadrúpedos (Hildebrand): trasera izquierda, delantera izquierda,
        // trasera derecha, delantera derecha, a un cuarto de ciclo una de otra. Orden de ColossusLeg.
        static readonly double[] legPhase = { 0.25, 0.75, 0.0, 0.5 };

        /// <summary>
        /// Giro de cada hueso respecto de su reposo, <paramref name="elapsed"/> segundos después del inicio del estado.
        /// <paramref name="offsets"/> debe tener <see cref="ColossusSkeleton.Count"/> elementos.
        /// </summary>
        public static void Evaluate(in ColossusPoseParams p, double elapsed, Quaternion[] offsets)
        {
            if (offsets == null || offsets.Length < ColossusSkeleton.Count)
                throw new ArgumentException($"Hacen falta {ColossusSkeleton.Count} giros.", nameof(offsets));

            for (int i = 0; i < ColossusSkeleton.Count; i++) offsets[i] = Quaternion.identity;
            if (!p.Moving) return;

            for (int leg = 0; leg < ColossusSkeleton.LegCount; leg++)
            {
                double phase = Phase(elapsed, p.StepPeriod, legPhase[leg]);
                float s = (float)Math.Sin(phase), c = (float)Math.Cos(phase);
                // Un giro positivo sobre X lleva hacia atrás el pie de una pata que cuelga. La pata avanza mientras el
                // ángulo del muslo baja (cos > 0), y entonces la rodilla está más doblada: así el pie no arrastra.
                float hip = -p.HipSwing * s;
                float knee = p.KneeBend * 0.5f * (1f + c);
                offsets[(int)ColossusSkeleton.Upper((ColossusLeg)leg)] = Quaternion.Euler(hip, 0f, 0f);
                offsets[(int)ColossusSkeleton.Lower((ColossusLeg)leg)] = Quaternion.Euler(knee, 0f, 0f);
            }

            offsets[(int)ColossusBone.Neck] =
                Quaternion.Euler(p.NeckNod * (float)Math.Sin(Phase(elapsed, p.NeckPeriod, 0.0)), 0f, 0f);
            offsets[(int)ColossusBone.Head] =
                Quaternion.Euler(p.HeadNod * (float)Math.Sin(Phase(elapsed, p.HeadPeriod, 0.25)), 0f, 0f);
        }

        /// <summary>
        /// Aplica los topes del ADR-006 a cada giro por separado: alarga los periodos hasta que ni la velocidad y la
        /// aceleración angulares ni las lineales en la punta de su palanca pasen de los topes. Determinista: todas las
        /// máquinas llegan a los mismos periodos con el mismo asset y el mismo prefab.
        /// </summary>
        public static ColossusPoseParams Limit(ColossusPoseParams p, in ColossusLevers levers, in MotionLimits l)
        {
            p.HipSwing = Mathf.Abs(p.HipSwing);
            p.KneeBend = Mathf.Abs(p.KneeBend);
            p.NeckNod = Mathf.Abs(p.NeckNod);
            p.HeadNod = Mathf.Abs(p.HeadNod);

            // Muslo y rodilla comparten el ciclo de paso: vale el periodo más largo que pida cualquiera de los dos. La
            // rodilla oscila entre 0 y KneeBend, un seno de amplitud KneeBend / 2.
            float step = SafeTurnPeriod(p.HipSwing, levers.Hip, p.StepPeriod, l);
            p.StepPeriod = SafeTurnPeriod(p.KneeBend * 0.5f, levers.Knee, step, l);
            p.NeckPeriod = SafeTurnPeriod(p.NeckNod, levers.Neck, p.NeckPeriod, l);
            p.HeadPeriod = SafeTurnPeriod(p.HeadNod, levers.Head, p.HeadPeriod, l);
            return p;
        }

        /// <summary>Periodo mínimo para que un giro de <paramref name="degrees"/> con palanca <paramref name="lever"/>
        /// cumpla los topes angulares y los lineales en la punta.</summary>
        static float SafeTurnPeriod(float degrees, float lever, float period, in MotionLimits l)
        {
            float angular = BodyMotion.SafePeriod(degrees, period, l.MaxAngularSpeed, l.MaxAngularAcceleration);
            float arc = degrees * Mathf.Deg2Rad * Mathf.Max(0f, lever);
            return BodyMotion.SafePeriod(arc, angular, l.MaxLinearSpeed, l.MaxLinearAcceleration);
        }

        // La fase en double y reducida a un ciclo antes de pasar a float: la hora del servidor crece sin parar.
        static double Phase(double elapsed, float period, double offset)
        {
            if (period <= 0f) return 0.0;
            double cycles = elapsed / period + offset;
            return TwoPi * (cycles - Math.Floor(cycles));
        }
    }
}
