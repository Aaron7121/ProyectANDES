using System;
using UnityEngine;

namespace ANDES.Colossus
{
    /// <summary>Etapas de una Sacudida (S3 · B4, issue #70; ADR-020). Los valores no se reordenan.</summary>
    public enum ColossusShakeStage : byte
    {
        /// <summary>Sin Sacudida.</summary>
        None = 0,

        /// <summary>Aviso: se agacha y tiembla, al menos 1,5 s (GDD 5.1). Aún no hay regla.</summary>
        Telegraph = 1,

        /// <summary>La Sacudida: se balancea. Quien está de pie puede resbalar; quien se aferra no puede trepar ni
        /// saltar y gasta aliento.</summary>
        Shake = 2,

        /// <summary>Se levanta y deja de temblar. Ya no hay regla.</summary>
        Recovery = 3,
    }

    /// <summary>
    /// Parámetros de la Sacudida (S3 · B4, issue #70; ADR-020). Salen de <see cref="ColossusTuning"/> y del prefab; por la
    /// red solo viaja <see cref="ColossusState.ShakeTime"/> (ADR-002). Distancias en metros, ángulos en grados, tiempos en
    /// segundos.
    /// </summary>
    public struct ColossusShakeParams
    {
        /// <summary>Apagado, el coloso no se sacude.</summary>
        public bool Enabled;

        /// <summary>Segundos entre el inicio de una Sacudida y el de la siguiente: la semilla elige cada uno entre los dos.
        /// La primera llega ese tiempo después de empezar Caos.</summary>
        public float IntervalMin, IntervalMax;

        /// <summary>Segundos del aviso, de la Sacudida y de levantarse.</summary>
        public float TelegraphSeconds, ShakeSeconds, RecoverySeconds;

        /// <summary>Segundos de cada respiro: el cuerpo se frena en dos extremos del vaivén y la Sacudida queda en tres
        /// latigazos (Joel, 25 dic 2026). Se suman a <see cref="ShakeSeconds"/>. 0: un vaivén seguido.</summary>
        public float LullSeconds;

        /// <summary>En qué punto del vaivén (0 a 1) cae cada respiro: donde el movimiento ya casi se para solo.</summary>
        public float LullFirst, LullSecond;

        /// <summary>Metros que baja la cadera al agacharse. <see cref="ColossusShake.Limit"/> puede bajarlo.</summary>
        public float Crouch;

        /// <summary>Temblor: metros que sube y baja todo el cuerpo, y veces por segundo.</summary>
        public float Tremble, TrembleFrequency;

        /// <summary>Vaivén: metros que se ladea el punto más lejano del eje, y segundos aproximados de cada vaivén (se
        /// redondean para que quepa un número entero en la Sacudida).</summary>
        public float Sway, SwayPeriod;

        /// <summary>Topes propios desde el aviso hasta levantarse, con la caminata incluida (decididos por Joel el 20 nov
        /// 2026; ADR-020).</summary>
        public MotionLimits Limits;

        /// <summary>Patas agachado del todo: largo de muslo y pierna, y flexión de la cadera. Lo calculan
        /// <see cref="ColossusShake.Prepare"/> y <see cref="ColossusShake.Limit"/>.</summary>
        public ColossusLieParams CrouchLegs;

        /// <summary>Distancia del eje del vaivén (a ras de suelo, bajo el centro y a lo largo del cuerpo) al punto más
        /// lejano del coloso, medida en el prefab.</summary>
        public float RollReach;

        /// <summary>Grados que se ladea en el pico del vaivén. Lo calcula <see cref="ColossusShake.Limit"/>.</summary>
        public float Roll;

        /// <summary>Segundos de una Sacudida entera: aviso, Sacudida y levantarse.</summary>
        public double TotalSeconds => TelegraphSeconds + SpanSeconds + RecoverySeconds;

        /// <summary>Segundos de la Sacudida con sus respiros.</summary>
        public double SpanSeconds => ShakeSeconds + 2.0 * LullSeconds;

        /// <summary>Vaivenes enteros que caben en la Sacudida.</summary>
        public int SwayCycles =>
            Math.Max(1, (int)Math.Round(ShakeSeconds / Math.Max(1e-3, (double)SwayPeriod), MidpointRounding.AwayFromZero));
    }

    /// <summary>Qué Sacudida se ve a una hora.</summary>
    public struct ColossusShakeSample
    {
        public ColossusShakeStage Stage;

        /// <summary>En plena Sacudida, entre dos latigazos: se puede avanzar.</summary>
        public bool Lull;

        /// <summary>Hora del servidor en que empieza el aviso de esta Sacudida (sin Sacudida, NaN).</summary>
        public double Start;

        /// <summary>Hora del servidor en que empieza el aviso de la siguiente; infinito si no hay más.</summary>
        public double Next;
    }

    /// <summary>
    /// Sacudida del coloso (S3 · B4, issue #70; ADR-020): matemática pura, sin Unity Netcode, como
    /// <see cref="ColossusStates"/>. El horario sale de la semilla y de la hora en que empieza la serie
    /// (<see cref="ColossusState.ShakeTime"/>), así que todas las máquinas ven las mismas Sacudidas a la misma hora del
    /// servidor sin que viaje nada más (ADR-002). La pose es una capa sobre la caminata, que no se para:
    /// <list type="bullet">
    /// <item><b>Aviso</b> (al menos 1,5 s; GDD 5.1): se agacha doblando las patas, con la pezuña quieta bajo la cadera
    /// (la misma IK que al tumbarse), y todo el cuerpo tiembla arriba y abajo.</item>
    /// <item><b>Sacudida:</b> se balancea a un lado y al otro alrededor de un eje a ras de suelo, a lo largo del cuerpo,
    /// sin dejar de temblar.</item>
    /// <item><b>Levantarse:</b> se endereza y el temblor se apaga.</item>
    /// </list>
    /// Todo empieza y acaba con velocidad cero, así que ningún punto salta. Los topes son propios
    /// (<see cref="ColossusShakeParams.Limits"/>): <see cref="Limit"/> recorta agacharse, el temblor y el vaivén hasta que
    /// la capa más la caminata (dentro de los del ADR-006) quepan en ellos.
    /// </summary>
    public static class ColossusShake
    {
        /// <summary>Mínimo del aviso: toda amenaza se telegrafía al menos 1,5 s antes (GDD 5.1).</summary>
        public const float MinTelegraphSeconds = 1.5f;

        const double TwoPi = 2.0 * Math.PI;
        const int MaxShakes = 1 << 20;

        /// <summary>Sin Sacudida y sin ninguna por delante.</summary>
        public static ColossusShakeSample None => new()
        {
            Stage = ColossusShakeStage.None, Start = double.NaN, Next = double.PositiveInfinity,
        };

        // ---- Horario ----

        /// <summary>
        /// Segundos entre la Sacudida <paramref name="k"/> − 1 y la <paramref name="k"/> de una serie (para k = 0, desde
        /// el inicio de Caos). Determinista: sale de la semilla con aritmética entera.
        /// </summary>
        public static double Interval(in ColossusShakeParams p, uint seed, int k) =>
            p.IntervalMin + (p.IntervalMax - p.IntervalMin) * ColossusRandom.Hash01(seed, k);

        /// <summary>
        /// La Sacudida que se ve a <paramref name="time"/> en la serie que empieza en <paramref name="anchor"/> (la k = 0;
        /// cada siguiente, <see cref="Interval"/> después). No empieza ninguna a partir de <paramref name="cutoff"/>.
        /// </summary>
        public static ColossusShakeSample Find(in ColossusShakeParams p, uint seed, double anchor, double cutoff,
            double time)
        {
            ColossusShakeSample result = None;
            if (!p.Enabled || double.IsNaN(anchor) || double.IsNaN(time)) return result;

            double total = p.TotalSeconds, start = anchor;
            for (int k = 0; k < MaxShakes; k++)
            {
                if (start >= cutoff) return result;
                if (time < start)
                {
                    result.Next = start;
                    return result;
                }
                double next = start + Interval(p, seed, k + 1);
                if (time < start + total)
                {
                    result.Stage = StageAt(p, time - start);
                    if (result.Stage == ColossusShakeStage.Shake)
                        Played(p, time - start - p.TelegraphSeconds, out result.Lull, out _);
                    result.Start = start;
                    result.Next = next < cutoff ? next : double.PositiveInfinity;
                    return result;
                }
                start = next;
            }
            return result;
        }

        /// <summary>Etapa <paramref name="tau"/> segundos después de empezar el aviso.</summary>
        public static ColossusShakeStage StageAt(in ColossusShakeParams p, double tau)
        {
            if (tau < 0.0) return ColossusShakeStage.None;
            if (tau < p.TelegraphSeconds) return ColossusShakeStage.Telegraph;
            if (tau < p.TelegraphSeconds + p.SpanSeconds) return ColossusShakeStage.Shake;
            return tau < p.TotalSeconds ? ColossusShakeStage.Recovery : ColossusShakeStage.None;
        }

        // Un respiro no congela al coloso: sigue a esta parte de su velocidad, y frena y arranca en LullRamp segundos.
        const double LullDrift = 0.15, LullRamp = 0.2;

        // Segundos del vaivén que se recorren a cada lado del centro del respiro. Salen de repartir su duración.
        static double LullHalf(double lull) => 0.5 * LullRamp + 0.5 * lull * (1.0 / (1.0 - LullDrift) - 1.0);

        /// <summary>
        /// Por qué segundo del vaivén va (de 0 a <see cref="ColossusShakeParams.ShakeSeconds"/>) a los
        /// <paramref name="t"/> segundos de empezar la Sacudida: igual que el reloj en los latigazos y casi parado en los
        /// respiros. <paramref name="lull"/>: es un respiro; <paramref name="left"/>: segundos que le quedan. Lo usan la
        /// capa y el clip del coloso, así que lo que se ve y la regla nunca se separan.
        /// </summary>
        public static double Played(in ColossusShakeParams p, double t, out bool lull, out double left)
        {
            lull = false;
            left = 0.0;
            t = Math.Max(0.0, Math.Min(p.SpanSeconds, t));
            double pause = p.LullSeconds;
            if (pause <= 0.0) return t;
            double half = LullHalf(pause), window = pause + 2.0 * half, played = t;
            for (int i = 0; i < 2; i++)
            {
                double into = t - (i == 0 ? p.LullFirst : p.LullSecond) * (double)p.ShakeSeconds - i * pause + half;
                if (into <= 0.0) break;
                if (into >= window)
                {
                    played -= pause;
                    continue;
                }
                played += LullProgress(into, half, window) - into;
                left = half + pause - into;
                lull = into >= half && left > 0.0;
                break;
            }
            return played;
        }

        // Integral de la velocidad dentro del respiro: de 1 a LullDrift con un smoothstep, constante y al revés.
        static double LullProgress(double into, double half, double window)
        {
            if (into > 0.5 * window) return 2.0 * half - LullProgress(window - into, half, window);
            double v = Math.Min(1.0, into / LullRamp);
            return into - (1.0 - LullDrift) * (LullRamp * v * v * v * (1.0 - 0.5 * v) + Math.Max(0.0, into - LullRamp));
        }

        // ---- Pose ----

        /// <summary>
        /// Cuánto está agachado (0 a 1) <paramref name="tau"/> segundos después de empezar el aviso: sube en el aviso, se
        /// queda en la Sacudida y baja al levantarse. También lleva el temblor y el volumen del sonido.
        /// </summary>
        public static float Envelope(in ColossusShakeParams p, double tau)
        {
            double t = p.TelegraphSeconds, d = p.SpanSeconds, r = p.RecoverySeconds;
            if (tau <= 0.0 || tau >= t + d + r) return 0f;
            if (tau < t) return ColossusWalk.SmoothStep(tau / t);
            if (tau < t + d) return 1f;
            return 1f - ColossusWalk.SmoothStep((tau - t - d) / r);
        }

        /// <summary>
        /// La capa <paramref name="tau"/> segundos después de empezar el aviso: cuánto está agachado (0 a 1), cuánto sube
        /// o baja todo el cuerpo por el temblor (metros) y cuánto se ladea (grados).
        /// </summary>
        public static void Layer(in ColossusShakeParams p, double tau, out float crouch, out float bounce,
            out float roll)
        {
            crouch = Envelope(p, tau);
            bounce = crouch > 0f ? p.Tremble * crouch * (float)Math.Sin(TwoPi * p.TrembleFrequency * tau) : 0f;
            roll = 0f;
            double u = Played(p, tau - p.TelegraphSeconds, out _, out _) / p.ShakeSeconds;
            if (u > 0.0 && u < 1.0) roll = p.Roll * (float)Sway(u, p.SwayCycles);
        }

        /// <summary>
        /// Suma la capa a una pose: dobla las patas y baja el cuerpo lo que se agacha, le suma el temblor y devuelve lo
        /// que se ladea, que aplica <see cref="ColossusBody"/> alrededor de un eje a ras de suelo bajo el centro.
        /// </summary>
        public static void Apply(in ColossusShakeParams p, double tau, Quaternion[] offsets, ref Vector3 position,
            out float rollDegrees)
        {
            Layer(p, tau, out float crouch, out float bounce, out rollDegrees);
            if (crouch > 0f)
            {
                ColossusStates.Fold(p.CrouchLegs, crouch, out float hip, out float knee, out float drop);
                Quaternion upper = Quaternion.Euler(hip, 0f, 0f), lower = Quaternion.Euler(knee, 0f, 0f);
                for (int leg = 0; leg < ColossusSkeleton.LegCount; leg++)
                {
                    int u = (int)ColossusSkeleton.Upper((ColossusLeg)leg), l = (int)ColossusSkeleton.Lower((ColossusLeg)leg);
                    offsets[u] *= upper;
                    offsets[l] *= lower;
                }
                position.y -= drop;
            }
            position.y += bounce;
        }

        /// <summary>
        /// Solo agacharse, sin caminata ni temblor, a una fracción <paramref name="s"/> (de 0 a 1): con ella
        /// <see cref="ColossusBody"/> mide en el prefab cuánto recorre cada esquina. Devuelve cuánto baja el centro.
        /// </summary>
        public static void CrouchPose(in ColossusShakeParams p, float s, Quaternion[] offsets, out float drop)
        {
            for (int i = 0; i < ColossusSkeleton.Count; i++) offsets[i] = Quaternion.identity;
            ColossusStates.Fold(p.CrouchLegs, s, out float hip, out float knee, out drop);
            for (int leg = 0; leg < ColossusSkeleton.LegCount; leg++)
            {
                offsets[(int)ColossusSkeleton.Upper((ColossusLeg)leg)] = Quaternion.Euler(hip, 0f, 0f);
                offsets[(int)ColossusSkeleton.Lower((ColossusLeg)leg)] = Quaternion.Euler(knee, 0f, 0f);
            }
        }

        // Vaivén normalizado en la Sacudida (u de 0 a 1): sen²(πu)·sen(2πku). Empieza y acaba quieto y sin velocidad.
        static double Sway(double u, int k)
        {
            double s = Math.Sin(Math.PI * u);
            return s * s * Math.Sin(TwoPi * k * u);
        }

        // ---- Límites ----

        /// <summary>
        /// Deja los segundos y las amplitudes en rangos válidos (el aviso, al menos <see cref="MinTelegraphSeconds"/>; el
        /// intervalo, al menos una Sacudida entera, para que nunca se solapen dos) y calcula con las patas del prefab la
        /// flexión que baja la cadera <see cref="ColossusShakeParams.Crouch"/>. Determinista.
        /// </summary>
        public static ColossusShakeParams Prepare(ColossusShakeParams p, in ColossusLevers levers)
        {
            p.TelegraphSeconds = Mathf.Max(MinTelegraphSeconds, p.TelegraphSeconds);
            p.ShakeSeconds = Mathf.Max(0.5f, p.ShakeSeconds);
            p.RecoverySeconds = Mathf.Max(0.5f, p.RecoverySeconds);
            // Los dos respiros tienen que caber en el vaivén sin pisarse; si no, la Sacudida va seguida.
            float room = p.ShakeSeconds * Mathf.Min(0.5f * (p.LullSecond - p.LullFirst),
                                                    Mathf.Min(p.LullFirst, 1f - p.LullSecond));
            if (p.LullSeconds < LullRamp || LullHalf(p.LullSeconds) > room) p.LullSeconds = 0f;
            p.IntervalMin = Mathf.Max(p.IntervalMin, (float)p.TotalSeconds);
            p.IntervalMax = Mathf.Max(p.IntervalMax, p.IntervalMin);
            p.Crouch = Mathf.Max(0f, p.Crouch);
            p.Tremble = Mathf.Max(0f, p.Tremble);
            p.TrembleFrequency = Mathf.Max(0f, p.TrembleFrequency);
            p.Sway = Mathf.Max(0f, p.Sway);
            p.SwayPeriod = Mathf.Max(0.1f, p.SwayPeriod);
            p.RollReach = Mathf.Max(0f, levers.RollReach);

            float standing = Mathf.Max(0f, levers.UpperLeg) + Mathf.Max(0f, levers.LowerLeg);
            p.CrouchLegs = ColossusStates.Limit(new ColossusLieParams { HipHeight = standing - p.Crouch }, levers);
            ColossusStates.Fold(p.CrouchLegs, 1f, out _, out _, out float drop);
            p.Crouch = drop;
            p.Roll = 0f;
            return p;
        }

        /// <summary>
        /// Recorta la capa hasta que, sumada a la caminata (que ya cumple los topes del ADR-006,
        /// <paramref name="walk"/>), ningún punto pase de los topes de la Sacudida. Los segundos no cambian: se recortan
        /// las amplitudes. Por orden: el temblor usa como mucho la mitad de lo que queda libre; agacharse, lo que deja el
        /// temblor en el aviso y al levantarse (<paramref name="crouch"/> lo mide <see cref="ColossusBody"/> en el
        /// prefab); el vaivén, lo que deja el temblor en la Sacudida. Como la caminata va girando a la vez
        /// (<paramref name="walkTurn"/>, en °/s: <see cref="ColossusWalk.LegTurn"/>), también cuenta lo que ese giro añade a
        /// lo que se mueve dentro del cuerpo (Coriolis y centrípeta). Las cotas suman lo que aporta cada movimiento, así que
        /// son por lo alto. Determinista.
        /// </summary>
        public static ColossusShakeParams Limit(ColossusShakeParams p, in MotionLimits walk, float walkTurn,
            in ColossusReach crouch)
        {
            MotionLimits free = Free(p.Limits, walk);
            double ramp = Math.Min(p.TelegraphSeconds, p.RecoverySeconds); // agacharse o levantarse, lo más corto
            double ramp2 = ramp * ramp;
            double w = TwoPi * p.TrembleFrequency;
            // Lo que gira la caminata (rad/s): el marco de las patas para agacharse y el vaivén; para la aceleración
            // angular, el tope de cualquier hueso (cuello y cabeza también).
            double spin = Mathf.Clamp(walkTurn, 0f, Mathf.Max(0f, walk.MaxAngularSpeed)) * Math.PI / 180.0;
            double boneSpin = Math.Max(0f, walk.MaxAngularSpeed) * Math.PI / 180.0;
            double pace = Math.Max(0f, walk.MaxLinearSpeed);

            // 1. Temblor: todo el cuerpo arriba y abajo, que el giro de la caminata no cambia. La envolvente sube y baja
            //    con un smoothstep (pendiente 1,5/T y aceleración 6/T²).
            double trembleSpeed = 1.5 / ramp + w;
            double trembleAccel = 6.0 / ramp2 + 3.0 * w / ramp + w * w;
            double tremble = p.Tremble;
            tremble = Math.Min(tremble, 0.5 * free.MaxLinearSpeed / trembleSpeed);
            tremble = Math.Min(tremble, 0.5 * free.MaxLinearAcceleration / trembleAccel);
            p.Tremble = (float)tremble;

            // 2. Agacharse: si no cabe en lo que deja el temblor, se agacha menos (una fracción f de la flexión). Por
            //    unidad de f, cada esquina va a 1,5·rate/T; el giro de la caminata le suma spin·rate (lo que ya se apartó)
            //    a la velocidad, y 3·spin·rate/T (Coriolis) más spin²·rate (centrípeta) a la aceleración.
            float rate = Mathf.Max(crouch.Body, crouch.Head), bend = Mathf.Max(crouch.BodyBend, crouch.HeadBend);
            FoldTurn(p.CrouchLegs, out float turn, out float turnBend);
            double fraction = Fit(rate * (1.5 / ramp + spin), 2.25 * bend / ramp2,
                rate * (6.0 / ramp2 + 3.0 * spin / ramp + spin * spin),
                free.MaxLinearSpeed - tremble * trembleSpeed, free.MaxLinearAcceleration - tremble * trembleAccel);
            fraction = Math.Min(fraction, Fit(1.5 * turn / ramp, 2.25 * turnBend / ramp2,
                turn * (6.0 / ramp2 + 1.5 * spin / ramp), free.MaxAngularSpeed, free.MaxAngularAcceleration));
            if (fraction < 1.0)
            {
                p.CrouchLegs.FoldAngle *= (float)Math.Max(0.0, fraction);
                ColossusStates.Fold(p.CrouchLegs, 1f, out _, out _, out float drop);
                p.Crouch = drop;
            }
            double shift = rate * fraction; // lo más que se aparta una esquina al agacharse

            // 3. Vaivén, en la Sacudida, donde está agachado del todo y quieto: lo que deja el temblor. θ es lo que se
            //    ladea (rad), r la distancia al eje; por unidad de u el vaivén tiene picos a (velocidad) y b
            //    (aceleración). Un punto va a r·a·θ más lo que lo mueve el giro de la caminata (spin·r·θ). A la
            //    aceleración se suman la centrípeta del propio vaivén (r·a²·θ²), la de Coriolis con lo que ya se mueve
            //    (2·a·θ por la velocidad de la caminata agachada y temblando) y las cruzadas con el giro de la caminata.
            SwayPeaks(p.SwayCycles, out double peakRate, out double peakBend);
            double d = p.ShakeSeconds;
            double a = peakRate / d, b = peakBend / (d * d), r = p.RollReach;
            double theta = 0.0;
            if (r > 0.0)
            {
                double moving = pace + spin * shift + tremble * w; // lo más rápido que va un punto sin el vaivén
                double speedRoom = free.MaxLinearSpeed - tremble * w - spin * shift;
                double accelRoom = free.MaxLinearAcceleration - tremble * w * w - spin * spin * shift;
                theta = p.Sway / r;
                theta = Math.Min(theta, Math.Max(0.0, speedRoom) / (r * (a + spin)));
                double quad = r * a * a, lin = r * b + 2.0 * a * moving + 2.0 * spin * a * r + spin * spin * r;
                theta = Math.Min(theta, (-lin + Math.Sqrt(lin * lin + 4.0 * quad * Math.Max(0.0, accelRoom))) / (2.0 * quad));
            }
            double roll = theta * (180.0 / Math.PI);
            roll = Math.Min(roll, free.MaxAngularSpeed / a);
            roll = Math.Min(roll, free.MaxAngularAcceleration / (b + boneSpin * a));
            p.Roll = (float)(roll * 0.98); // margen para los términos de segundo orden y el redondeo de float
            p.Sway = (float)(p.Roll * Math.PI / 180.0 * r);
            return p;
        }

        // Lo que la caminata deja libre de los topes de la Sacudida.
        static MotionLimits Free(in MotionLimits shake, in MotionLimits walk) => new()
        {
            MaxLinearSpeed = Mathf.Max(1e-6f, shake.MaxLinearSpeed - walk.MaxLinearSpeed),
            MaxLinearAcceleration = Mathf.Max(1e-6f, shake.MaxLinearAcceleration - walk.MaxLinearAcceleration),
            MaxAngularSpeed = Mathf.Max(1e-6f, shake.MaxAngularSpeed - walk.MaxAngularSpeed),
            MaxAngularAcceleration = Mathf.Max(1e-6f, shake.MaxAngularAcceleration - walk.MaxAngularAcceleration),
            MaxTilt = shake.MaxTilt,
        };

        // Mayor fracción f (hasta 1) de agacharse que cumple velocidad·f ≤ maxSpeed y cuadrática·f² + lineal·f ≤
        // maxAcceleration. Encoger la flexión f veces deja el recorrido como el principio del de antes: rate encoge al
        // menos f veces y bend f² veces. Un 2 % de margen cubre medir por pasos.
        static double Fit(double speed, double quadratic, double linear, double maxSpeed, double maxAcceleration)
        {
            if (speed <= 0.0 && quadratic <= 0.0 && linear <= 0.0) return 1.0;
            if (maxSpeed <= 0.0 || maxAcceleration <= 0.0) return 0.0;
            double bySpeed = speed > 0.0 ? maxSpeed / speed : double.PositiveInfinity;
            double byAcceleration = quadratic > 0.0
                ? (-linear + Math.Sqrt(linear * linear + 4.0 * quadratic * maxAcceleration)) / (2.0 * quadratic)
                : linear > 0.0 ? maxAcceleration / linear : double.PositiveInfinity;
            double f = Math.Min(bySpeed, byAcceleration);
            return f >= 1.0 ? 1.0 : 0.98 * f;
        }

        // Grados por unidad de agacharse que gira el hueso que más gira (el muslo o la pierna, en mundo) y su segunda
        // derivada, midiendo la IK por pasos.
        static void FoldTurn(in ColossusLieParams legs, out float rate, out float bend)
        {
            rate = bend = 0f;
            const int steps = 64;
            float prevThigh = 0f, prevShin = 0f, prevThighRate = 0f, prevShinRate = 0f;
            for (int i = 0; i <= steps; i++)
            {
                ColossusStates.Fold(legs, i / (float)steps, out float hip, out float knee, out _);
                float thigh = hip, shin = hip + knee;
                if (i > 0)
                {
                    float thighRate = (thigh - prevThigh) * steps, shinRate = (shin - prevShin) * steps;
                    rate = Mathf.Max(rate, Mathf.Max(Mathf.Abs(thighRate), Mathf.Abs(shinRate)));
                    if (i > 1)
                        bend = Mathf.Max(bend, Mathf.Max(Mathf.Abs(thighRate - prevThighRate),
                            Mathf.Abs(shinRate - prevShinRate)) * steps);
                    prevThighRate = thighRate;
                    prevShinRate = shinRate;
                }
                prevThigh = thigh;
                prevShin = shin;
            }
        }

        // Picos de la primera y la segunda derivada del vaivén normalizado (por unidad de u), con sus fórmulas.
        static void SwayPeaks(int k, out double rate, out double bend)
        {
            rate = bend = 0.0;
            const int steps = 4096;
            double wk = TwoPi * k;
            for (int i = 0; i <= steps; i++)
            {
                double u = i / (double)steps;
                double s = Math.Sin(Math.PI * u);
                double s2 = s * s, s2d = Math.PI * Math.Sin(TwoPi * u), s2dd = 2.0 * Math.PI * Math.PI * Math.Cos(TwoPi * u);
                double v = Math.Sin(wk * u), vd = wk * Math.Cos(wk * u), vdd = -wk * wk * v;
                rate = Math.Max(rate, Math.Abs(s2d * v + s2 * vd));
                bend = Math.Max(bend, Math.Abs(s2dd * v + 2.0 * s2d * vd + s2 * vdd));
            }
            rate *= 1.01; // el muestreo puede quedarse un poco por debajo del pico
            bend *= 1.01;
        }

    }

    public static class ColossusRandom
    {
        // Número en [0, 1) a partir de la semilla y del índice, con aritmética entera (fmix32 de MurmurHash3): mismo
        // resultado en todas las máquinas.
        public static double Hash01(uint seed, int k)
        {
            unchecked
            {
                uint h = seed ^ ((uint)k * 0x9E3779B9u);
                h ^= h >> 16;
                h *= 0x85EBCA6Bu;
                h ^= h >> 13;
                h *= 0xC2B2AE35u;
                h ^= h >> 16;
                return (h >> 8) / 16777216.0;
            }
        }
    }
}
