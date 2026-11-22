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

        /// <summary>
        /// Distancia horizontal del centro del coloso (origen de la raíz) al punto más lejano de cada grupo de huesos:
        /// tronco (pelvis, columna y pecho, con las repisas), patas, y cuello con cabeza. Al girar en el circuito, cada
        /// punto va más rápido cuanto más lejos está del centro (S3 · B2, issue #68).
        /// </summary>
        public float TrunkReach, LegReach, HeadReach;

        /// <summary>
        /// Patas, para doblarlas al tumbarse (S3 · B3, issue #69): largo del muslo (de la cadera a la rodilla) y de la
        /// pierna (de la rodilla a la planta de la pezuña), en la media de las cuatro.
        /// </summary>
        public float UpperLeg, LowerLeg;

        /// <summary>
        /// Distancia del punto más lejano del coloso al eje del vaivén de la Sacudida (S3 · B4, issue #70): la línea a ras
        /// de suelo, bajo el centro y a lo largo del cuerpo. Al ladearse un ángulo, ese punto es el que más se mueve.
        /// </summary>
        public float RollReach;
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

            double cycles = p.StepPeriod > 0f ? elapsed / p.StepPeriod : 0.0;
            SetLegs(offsets, cycles, p.HipSwing, p.KneeBend, 1f);
            offsets[(int)ColossusBone.Neck] =
                Quaternion.Euler(p.NeckNod * (float)Math.Sin(Phase(elapsed, p.NeckPeriod, 0.0)), 0f, 0f);
            offsets[(int)ColossusBone.Head] =
                Quaternion.Euler(p.HeadNod * (float)Math.Sin(Phase(elapsed, p.HeadPeriod, 0.25)), 0f, 0f);
        }

        /// <summary>
        /// Caminata en circuito (S3 · B2, issue #68): dónde está el centro del coloso en el circuito, hacia dónde mira y
        /// el giro de cada hueso, <paramref name="elapsed"/> segundos después del inicio del estado. Las patas siguen un
        /// ciclo de paso ligado a la distancia recorrida (la «rueda de zancada»): si se detiene, el ciclo se detiene, y en
        /// la pausa se apoyan en la pose de reposo mientras cuello y cabeza bajan. Posición y rumbo, en el espacio de la
        /// raíz.
        /// </summary>
        public static ColossusWalkSample EvaluateWalk(in ColossusWalkParams p, ColossusCircuit circuit, double elapsed,
            Quaternion[] offsets, out Vector3 position, out float yawDegrees)
        {
            if (offsets == null || offsets.Length < ColossusSkeleton.Count)
                throw new ArgumentException($"Hacen falta {ColossusSkeleton.Count} giros.", nameof(offsets));
            if (circuit == null) throw new ArgumentNullException(nameof(circuit));

            ColossusWalkSample walk = ColossusWalk.Sample(p, circuit.Length, elapsed);
            WalkPose(p, circuit, walk.Distance, walk.Rest, elapsed, offsets, out position, out yawDegrees);
            return walk;
        }

        /// <summary>
        /// Pose de la caminata con la distancia y el reposo dados, sin pasar por el horario: la usa la Resolución (B3) para
        /// frenar y apoyar las patas desde donde iba. <paramref name="elapsed"/> lleva la respiración.
        /// </summary>
        internal static void WalkPose(in ColossusWalkParams p, ColossusCircuit circuit, double distance, float rest,
            double elapsed, Quaternion[] offsets, out Vector3 position, out float yawDegrees)
        {
            circuit.Sample(distance, out position, out yawDegrees);

            for (int i = 0; i < ColossusSkeleton.Count; i++) offsets[i] = Quaternion.identity;
            double cycles = p.StrideLength > 0f ? distance / p.StrideLength : 0.0;
            SetLegs(offsets, cycles, p.HipSwing, p.KneeBend, 1f - rest);

            // Cuello y cabeza: quietos al caminar; en la pausa bajan y respiran.
            float neck = rest * (p.NeckLower + NeckBreath(p, elapsed));
            float head = rest * (p.HeadLower + HeadBreath(p, elapsed));
            offsets[(int)ColossusBone.Neck] = Quaternion.Euler(neck, 0f, 0f);
            offsets[(int)ColossusBone.Head] = Quaternion.Euler(head, 0f, 0f);
        }

        /// <summary>Cabeceo de la respiración del cuello, en grados, <paramref name="elapsed"/> segundos después del
        /// inicio del estado (pausas del B2, Calma y transiciones del B3).</summary>
        internal static float NeckBreath(in ColossusWalkParams p, double elapsed) =>
            p.NeckNod * (float)Math.Sin(Phase(elapsed, p.NeckPeriod, 0.0));

        /// <summary>Cabeceo de la respiración de la cabeza, un cuarto de ciclo por detrás del cuello.</summary>
        internal static float HeadBreath(in ColossusWalkParams p, double elapsed) =>
            p.HeadNod * (float)Math.Sin(Phase(elapsed, p.HeadPeriod, 0.25));

        // Patas en paso lateral, a <paramref name="cycles"/> ciclos de paso del inicio, con la amplitud escalada por
        // <paramref name="amount"/> (0, pose de reposo; 1, paso completo).
        static void SetLegs(Quaternion[] offsets, double cycles, float hipSwing, float kneeBend, float amount)
        {
            for (int leg = 0; leg < ColossusSkeleton.LegCount; leg++)
            {
                double c0 = cycles + legPhase[leg];
                double phase = TwoPi * (c0 - Math.Floor(c0));
                float s = (float)Math.Sin(phase), c = (float)Math.Cos(phase);
                // Un giro positivo sobre X lleva hacia atrás el pie de una pata que cuelga. La pata avanza mientras el
                // ángulo del muslo baja (cos > 0), y entonces la rodilla está más doblada: así el pie no arrastra.
                float hip = -hipSwing * s * amount;
                float knee = kneeBend * 0.5f * (1f + c) * amount;
                offsets[(int)ColossusSkeleton.Upper((ColossusLeg)leg)] = Quaternion.Euler(hip, 0f, 0f);
                offsets[(int)ColossusSkeleton.Lower((ColossusLeg)leg)] = Quaternion.Euler(knee, 0f, 0f);
            }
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
