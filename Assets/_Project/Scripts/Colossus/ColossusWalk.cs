using System;
using UnityEngine;

namespace ANDES.Colossus
{
    /// <summary>
    /// Parámetros de la caminata en circuito (S3 · B2, issue #68). Salen de <see cref="ColossusTuning"/>; por la red solo
    /// viaja <see cref="ColossusState"/> (ADR-002, ADR-017). Distancias en metros, ángulos en grados, tiempos en segundos.
    /// </summary>
    public struct ColossusWalkParams
    {
        public ColossusCircuitParams Circuit;

        /// <summary>Velocidad de crucero del centro del coloso, en m/s. <see cref="ColossusWalk.Limit"/> puede bajarla.</summary>
        public float CruiseSpeed;

        /// <summary>Segundos para arrancar de quieto a crucero y para frenar. El límite puede alargarlos.</summary>
        public float RampSeconds;

        /// <summary>Pausas de reposo por vuelta, repartidas a distancias iguales; la primera, al empezar.</summary>
        public int PausesPerLap;

        /// <summary>Segundos quieto con la cabeza baja en cada pausa.</summary>
        public float HoldSeconds;

        /// <summary>Segundos para apoyar las patas y bajar la cabeza (y lo mismo al revés al reanudar). El límite puede
        /// alargarlos.</summary>
        public float SettleSeconds;

        /// <summary>Balanceo del muslo y flexión máxima de la rodilla al caminar.</summary>
        public float HipSwing, KneeBend;

        /// <summary>Metros recorridos en un ciclo de paso completo. 0: los que hacen que el pie apoyado no resbale en
        /// mitad del apoyo (2π por el desplazamiento del pie).</summary>
        public float StrideLength;

        /// <summary>Cuánto baja el cuello y cuánto gira la cabeza respecto del cuello en la pausa (positivo, hacia
        /// abajo).</summary>
        public float NeckLower, HeadLower;

        /// <summary>Respiración en la pausa: cabeceo de cuello y cabeza, y segundos de un ciclo.</summary>
        public float NeckNod, NeckPeriod, HeadNod, HeadPeriod;
    }

    /// <summary>Dónde va la caminata en una hora: distancia total recorrida, velocidad del centro y cuánto reposa.</summary>
    public struct ColossusWalkSample
    {
        /// <summary>Metros recorridos desde el inicio del estado (no se reduce a una vuelta: lleva el ciclo de paso).</summary>
        public double Distance;

        /// <summary>Velocidad del centro, en m/s.</summary>
        public float Speed;

        /// <summary>0 caminando; 1 en reposo, con las patas apoyadas y la cabeza baja.</summary>
        public float Rest;
    }

    /// <summary>
    /// Horario de la caminata (S3 · B2, issue #68; ADR-017): función pura de los segundos desde el inicio del estado. La
    /// vuelta se divide en tramos iguales; cada tramo empieza con una pausa (apoyar y bajar la cabeza, quieto, levantarla)
    /// y sigue con arrancar, crucero y frenar justo en la pausa siguiente. Arranque y frenada siguen un smoothstep, así
    /// que la aceleración no salta. Sin estado: misma hora, mismo sitio en todas las máquinas (ADR-002).
    /// </summary>
    public static class ColossusWalk
    {
        const double TwoPi = 2.0 * Math.PI;

        /// <summary>Segundos de una pausa entera: apoyar, quieto y levantar.</summary>
        public static double PauseSeconds(in ColossusWalkParams p) =>
            2.0 * Math.Max(0f, p.SettleSeconds) + Math.Max(0f, p.HoldSeconds);

        /// <summary>Segundos de una vuelta entera con sus pausas.</summary>
        public static double LapSeconds(in ColossusWalkParams p, double lapLength)
        {
            Segment(p, lapLength, out _, out double ramp, out double cruise);
            return Math.Max(1, p.PausesPerLap) * (PauseSeconds(p) + 2.0 * ramp + cruise);
        }

        /// <summary>Dónde va la caminata <paramref name="elapsed"/> segundos después del inicio del estado.</summary>
        public static ColossusWalkSample Sample(in ColossusWalkParams p, double lapLength, double elapsed)
        {
            Segment(p, lapLength, out double length, out double ramp, out double cruise);
            double settle = Math.Max(0f, p.SettleSeconds), hold = Math.Max(0f, p.HoldSeconds);
            double pause = 2.0 * settle + hold;
            double segment = pause + 2.0 * ramp + cruise;
            double v = Math.Max(0f, p.CruiseSpeed);
            if (v <= 0.0 || length <= 0.0) return new ColossusWalkSample { Rest = 1f }; // no puede avanzar: reposa

            double t = Math.Max(0.0, elapsed);
            double n = segment > 0.0 ? Math.Floor(t / segment) : 0.0;
            double tau = t - n * segment;
            var result = new ColossusWalkSample { Distance = n * length };

            if (tau < pause)
            {
                // Pausa: apoyar y bajar la cabeza, quieto, levantarla.
                if (tau < settle) result.Rest = SmoothStep(tau / settle);
                else if (tau < settle + hold) result.Rest = 1f;
                else result.Rest = SmoothStep(1.0 - (tau - settle - hold) / settle);
                return result;
            }

            double w = tau - pause, d;
            if (w < ramp)
            {
                double x = w / ramp; // arrancar: v·smoothstep, cuya integral es x³ − x⁴/2
                d = v * ramp * (x * x * x - 0.5 * x * x * x * x);
                result.Speed = (float)(v * SmoothStep(x));
            }
            else if (w < ramp + cruise)
            {
                d = v * ramp * 0.5 + v * (w - ramp);
                result.Speed = (float)v;
            }
            else
            {
                double y = ramp > 0.0 ? Math.Min(1.0, (w - ramp - cruise) / ramp) : 1.0; // frenar: el arranque al revés
                d = v * ramp * 0.5 + v * cruise + v * ramp * (y - (y * y * y - 0.5 * y * y * y * y));
                result.Speed = (float)(v * (1.0 - SmoothStep(y)));
            }
            result.Distance += Math.Min(d, length);
            return result;
        }

        /// <summary>
        /// Primera hora (segundos desde el inicio del estado), desde <paramref name="elapsed"/>, en que la caminata no está
        /// apoyando las patas ni levantando la cabeza: va andando, o está quieta en plena pausa. La Resolución (B3, issue
        /// #69) solo empieza ahí: una transición pedida a mitad de una mezcla espera a que acabe.
        /// </summary>
        public static double SteadyFrom(in ColossusWalkParams p, double lapLength, double elapsed)
        {
            Segment(p, lapLength, out double length, out double ramp, out double cruise);
            double settle = Math.Max(0f, p.SettleSeconds), hold = Math.Max(0f, p.HoldSeconds);
            double pause = 2.0 * settle + hold;
            double segment = pause + 2.0 * ramp + cruise;
            double t = Math.Max(0.0, elapsed);
            if (p.CruiseSpeed <= 0f || length <= 0.0 || segment <= 0.0) return t; // siempre en reposo

            double start = Math.Floor(t / segment) * segment;
            double tau = t - start;
            if (tau > 0.0 && tau < settle) return start + settle; // apoyando: espera a la pausa quieta
            if (tau > settle + hold && tau < pause) return start + pause; // levantando la cabeza: espera a que acabe
            return t;
        }

        /// <summary>
        /// Lo más rápido que gira, en °/s, el marco de una pata durante la caminata ya limitada por <see cref="Limit"/>: el
        /// rumbo del circuito más el paso del muslo y la rodilla en crucero, o las patas volviendo al reposo al apoyar. La
        /// Sacudida (B4) lo usa para acotar lo que ese giro añade a agacharse. Por lo alto: suma los giros.
        /// </summary>
        /// <param name="maxCurvature">Curvatura máxima del circuito, 1/m.</param>
        public static float LegTurn(in ColossusWalkParams p, float maxCurvature)
        {
            double gait = TwoPi / Math.Max(1f, p.StrideLength);
            double legSwing = Math.Abs(p.HipSwing) + 0.5 * Math.Abs(p.KneeBend);
            double cruise = Math.Max(0f, p.CruiseSpeed) * (Math.Max(0f, maxCurvature) * (180.0 / Math.PI) + gait * legSwing);
            double settle = 1.5 * (Math.Abs(p.HipSwing) + Math.Abs(p.KneeBend)) / Math.Max(1f, p.SettleSeconds);
            return (float)Math.Max(cruise, settle);
        }

        /// <summary>
        /// Aplica los topes del ADR-006 a la caminata: baja la velocidad de crucero y alarga arranque, frenada y apoyo
        /// hasta que el punto más lejano de cada grupo de huesos cumpla velocidad y aceleración, lineales y angulares. Las
        /// cotas suman lo que aporta cada movimiento (avance, giro del circuito, paso), así que son por lo alto.
        /// Determinista: todas las máquinas llegan a los mismos números con el mismo asset y el mismo prefab.
        /// </summary>
        /// <param name="maxCurvature">Curvatura máxima del circuito, 1/m.</param>
        /// <param name="maxCurvatureRate">Cambio máximo de la curvatura por metro, 1/m², en las rampas del circuito.</param>
        public static ColossusWalkParams Limit(ColossusWalkParams p, in ColossusLevers levers, float maxCurvature,
            float maxCurvatureRate, in MotionLimits l)
        {
            p.HipSwing = Mathf.Abs(p.HipSwing);
            p.KneeBend = Mathf.Abs(p.KneeBend);
            p.NeckNod = Mathf.Abs(p.NeckNod);
            p.HeadNod = Mathf.Abs(p.HeadNod);
            p.PausesPerLap = Mathf.Max(1, p.PausesPerLap);
            p.HoldSeconds = Mathf.Max(0f, p.HoldSeconds);

            // Metros que recorre la punta de cada pata, en el arco del muslo y en el de la rodilla (0 a KneeBend, un seno
            // de amplitud KneeBend / 2).
            float hipArc = p.HipSwing * Mathf.Deg2Rad * levers.Hip;
            float kneeArc = p.KneeBend * 0.5f * Mathf.Deg2Rad * levers.Knee;
            if (p.StrideLength <= 0f) p.StrideLength = (float)(TwoPi * hipArc);
            p.StrideLength = Mathf.Max(1f, p.StrideLength);
            float gait = (float)(TwoPi / p.StrideLength); // radianes del ciclo de paso por metro

            // Velocidad de un punto por cada m/s del centro: el avance (1), el giro del circuito (κ·distancia al centro)
            // y, en las patas, el paso. La cabeza va quieta al caminar (solo respira en las pausas).
            float k = Mathf.Max(0f, maxCurvature), dk = Mathf.Max(0f, maxCurvatureRate);
            float legs = 1f + k * levers.LegReach + gait * (hipArc + kneeArc);
            float head = 1f + k * levers.HeadReach;
            float trunk = 1f + k * levers.TrunkReach;
            float worst = Mathf.Max(legs, Mathf.Max(head, trunk));
            float reach = Mathf.Max(levers.LegReach, Mathf.Max(levers.HeadReach, levers.TrunkReach));

            // Por (m/s)²: centrípeta del giro en el punto más lejano, cambio del giro en las rampas y aceleración del paso.
            float accel = k * (1f + k * reach) + dk * reach + gait * gait * (hipArc + kneeArc);
            // Grados por segundo por cada m/s, y grados/s² por cada (m/s)²: giro del circuito más muslo y rodilla.
            float turn = k * Mathf.Rad2Deg + gait * (p.HipSwing + p.KneeBend * 0.5f);
            float turnAccel = dk * Mathf.Rad2Deg + gait * gait * (p.HipSwing + p.KneeBend * 0.5f);

            // De la aceleración, la mitad para el crucero y la otra mitad para arrancar y frenar.
            float v = Mathf.Max(0f, p.CruiseSpeed);
            v = Mathf.Min(v, l.MaxLinearSpeed / worst);
            v = Mathf.Min(v, l.MaxAngularSpeed / Mathf.Max(turn, 1e-6f));
            v = Mathf.Min(v, Mathf.Sqrt(0.5f * l.MaxLinearAcceleration / Mathf.Max(accel, 1e-6f)));
            v = Mathf.Min(v, Mathf.Sqrt(0.5f * l.MaxAngularAcceleration / Mathf.Max(turnAccel, 1e-6f)));
            p.CruiseSpeed = v;

            // Arrancar y frenar: smoothstep tiene una pendiente máxima de 1,5/T, así que la aceleración del centro llega
            // a 1,5·v/T; en cada punto, por el mismo factor que la velocidad.
            float linearLeft = Mathf.Max(1e-6f, l.MaxLinearAcceleration - accel * v * v);
            float angularLeft = Mathf.Max(1e-6f, l.MaxAngularAcceleration - turnAccel * v * v);
            p.RampSeconds = Mathf.Max(p.RampSeconds, 1f, 1.5f * v * worst / linearLeft, 1.5f * v * turn / angularLeft);

            // Respiración: cada cabeceo usa como mucho un cuarto de los topes, para dejar sitio a bajar la cabeza.
            MotionLimits quarter = Scale(l, 0.25f);
            p.NeckPeriod = SafeNodPeriod(p.NeckNod, levers.Neck, p.NeckPeriod, quarter);
            p.HeadPeriod = SafeNodPeriod(p.HeadNod, levers.Head, p.HeadPeriod, quarter);
            float nodSpeed = Peak(p.NeckNod * Mathf.Deg2Rad * levers.Neck, p.NeckPeriod) +
                             Peak(p.HeadNod * Mathf.Deg2Rad * levers.Head, p.HeadPeriod);
            float nodAccel = PeakAccel(p.NeckNod * Mathf.Deg2Rad * levers.Neck, p.NeckPeriod) +
                             PeakAccel(p.HeadNod * Mathf.Deg2Rad * levers.Head, p.HeadPeriod);
            float nodTurn = Peak(p.NeckNod, p.NeckPeriod) + Peak(p.HeadNod, p.HeadPeriod);
            float nodTurnAccel = PeakAccel(p.NeckNod, p.NeckPeriod) + PeakAccel(p.HeadNod, p.HeadPeriod);

            // Apoyar y bajar la cabeza: un smoothstep de 0 a 1 en SettleSeconds. Las patas van de donde estén a la pose de
            // reposo; cuello y cabeza bajan y empiezan a respirar. Smoothstep: pendiente máxima 1,5/T y aceleración 6/T².
            float neckDown = Mathf.Abs(p.NeckLower), headDown = Mathf.Abs(p.HeadLower);
            float headArc = neckDown * Mathf.Deg2Rad * levers.Neck + headDown * Mathf.Deg2Rad * levers.Head +
                            p.NeckNod * Mathf.Deg2Rad * levers.Neck + p.HeadNod * Mathf.Deg2Rad * levers.Head;
            float headTurn = neckDown + headDown + p.NeckNod + p.HeadNod;
            float legArc = hipArc + 2f * kneeArc;
            float legTurn = p.HipSwing + p.KneeBend;
            float settle = Mathf.Max(p.SettleSeconds, 1f);
            settle = Mathf.Max(settle, BlendSeconds(legArc, l.MaxLinearSpeed, l.MaxLinearAcceleration));
            settle = Mathf.Max(settle, BlendSeconds(legTurn, l.MaxAngularSpeed, l.MaxAngularAcceleration));
            settle = Mathf.Max(settle, BlendSeconds(headArc, l.MaxLinearSpeed - nodSpeed,
                l.MaxLinearAcceleration - nodAccel));
            settle = Mathf.Max(settle, BlendSeconds(headTurn, l.MaxAngularSpeed - nodTurn,
                l.MaxAngularAcceleration - nodTurnAccel));
            p.SettleSeconds = settle;
            return p;
        }

        /// <summary>Largo de cada tramo entre pausas y, con la velocidad ya limitada, segundos de arranque (igual que de
        /// frenada) y de crucero. Si el tramo es corto, el arranque se acorta y no hay crucero.</summary>
        static void Segment(in ColossusWalkParams p, double lapLength, out double length, out double ramp,
            out double cruise)
        {
            length = Math.Max(0.0, lapLength) / Math.Max(1, p.PausesPerLap);
            double v = Math.Max(0f, p.CruiseSpeed);
            ramp = Math.Max(0f, p.RampSeconds);
            if (v <= 0.0)
            {
                ramp = cruise = 0.0;
                return;
            }
            // Arrancar y frenar recorren v·T/2 cada uno.
            if (v * ramp > length) ramp = length / v;
            cruise = (length - v * ramp) / v;
        }

        internal static float SmoothStep(double x)
        {
            x = Math.Min(1.0, Math.Max(0.0, x));
            return (float)(x * x * (3.0 - 2.0 * x));
        }

        // Segundos mínimos de un smoothstep que recorre `amount` sin pasar de la velocidad ni de la aceleración dadas.
        static float BlendSeconds(float amount, float maxSpeed, float maxAcceleration)
        {
            if (amount <= 0f) return 0f;
            float bySpeed = 1.5f * amount / Mathf.Max(1e-6f, maxSpeed);
            float byAcceleration = Mathf.Sqrt(6f * amount / Mathf.Max(1e-6f, maxAcceleration));
            return Mathf.Max(bySpeed, byAcceleration) * 1.0001f;
        }

        static float SafeNodPeriod(float degrees, float lever, float period, in MotionLimits l)
        {
            float angular = BodyMotion.SafePeriod(degrees, period, l.MaxAngularSpeed, l.MaxAngularAcceleration);
            return BodyMotion.SafePeriod(degrees * Mathf.Deg2Rad * Mathf.Max(0f, lever), angular, l.MaxLinearSpeed,
                l.MaxLinearAcceleration);
        }

        static float Peak(float amplitude, float period) => amplitude > 0f ? BodyMotion.PeakSpeed(amplitude, period) : 0f;

        static float PeakAccel(float amplitude, float period) =>
            amplitude > 0f ? BodyMotion.PeakAcceleration(amplitude, period) : 0f;

        static MotionLimits Scale(in MotionLimits l, float factor) => new()
        {
            MaxLinearSpeed = l.MaxLinearSpeed * factor,
            MaxLinearAcceleration = l.MaxLinearAcceleration * factor,
            MaxAngularSpeed = l.MaxAngularSpeed * factor,
            MaxAngularAcceleration = l.MaxAngularAcceleration * factor,
            MaxTilt = l.MaxTilt,
        };
    }
}
