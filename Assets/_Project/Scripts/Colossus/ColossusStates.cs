using System;
using UnityEngine;

namespace ANDES.Colossus
{
    /// <summary>
    /// Parámetros de la pose tumbada y de las transiciones de la máquina de estados (S3 · B3, issue #69; ADR-017). Salen de
    /// <see cref="ColossusTuning"/> y del prefab; por la red solo viaja <see cref="ColossusState"/> (ADR-002). Distancias en
    /// metros, ángulos en grados, tiempos en segundos.
    /// </summary>
    public struct ColossusLieParams
    {
        /// <summary>Largo del muslo (de la cadera a la rodilla) y de la pierna (de la rodilla a la planta), medidos en el
        /// prefab.</summary>
        public float UpperLeg, LowerLeg;

        /// <summary>Altura de la cadera con el coloso tumbado. <see cref="ColossusStates.Limit"/> la deja entre lo que
        /// permiten las patas y la altura de pie.</summary>
        public float HipHeight;

        /// <summary>Flexión de la cadera con el coloso tumbado; la calcula <see cref="ColossusStates.Limit"/> a partir de
        /// <see cref="HipHeight"/>.</summary>
        public float FoldAngle;

        /// <summary>Giro del cuello y de la cabeza (respecto del cuello) tumbado; positivo, hacia abajo.</summary>
        public float NeckLie, HeadLie;

        /// <summary>Grados que levanta el cuello en el aviso del Despertar, antes de que se mueva el cuerpo.</summary>
        public float AlertLift;

        /// <summary>Segundos del aviso, de levantarse y de tumbarse. <see cref="ColossusStates.LimitSeconds"/> los alarga
        /// hasta cumplir los topes.</summary>
        public float TelegraphSeconds, RiseSeconds, LieSeconds;

        /// <summary>Antelación con que el anfitrión programa cada cambio de estado, para que todas las máquinas cambien a
        /// la misma hora.</summary>
        public float SwitchLeadSeconds;

        //Correccion de Bugs
        public float TotalSeconds => Math.Max(0f, TelegraphSeconds) + Math.Max(0f, RiseSeconds) + Math.Max(0f, LieSeconds);
    }

    /// <summary>Transiciones con el coloso quieto en el sitio: el aviso del Despertar, levantarse y tumbarse.</summary>
    public enum ColossusTransition
    {
        /// <summary>Tumbado, levanta el cuello.</summary>
        Telegraph,

        /// <summary>De tumbado con el cuello alzado a la espera de la primera pausa de la caminata: patas apoyadas y
        /// cabeza baja (B2).</summary>
        Rise,

        /// <summary>De la espera de una pausa a tumbado.</summary>
        Lie,
    }

    /// <summary>
    /// Cuánto recorren las esquinas de las cajas del coloso por unidad de avance de una transición (de 0 a 1), medido en
    /// el prefab: metros y su segunda derivada. Por separado el tronco con las patas, y el cuello con la cabeza, que además
    /// respiran.
    /// </summary>
    public struct ColossusReach
    {
        public float Body, BodyBend;
        public float Head, HeadBend;
    }

    /// <summary>
    /// Máquina de estados del coloso (S3 · B3, issue #69; ADR-017): Calma, Despertar, Caos y Resolución. Matemática pura,
    /// sin Unity Netcode: la pose es función del estado replicado y de la hora del servidor, sin nada acumulado, así que
    /// quien entra tarde ve lo mismo que los demás (ADR-002). Las reglas de cambio (<see cref="TryAwaken"/>,
    /// <see cref="TryAdvance"/>, <see cref="TryResolve"/>) son también puras; las aplica el anfitrión en
    /// <see cref="ColossusBody"/>.
    /// <list type="bullet">
    /// <item><b>Calma:</b> tumbado en el inicio del circuito, con las pezuñas bajo las caderas, respirando.</item>
    /// <item><b>Despertar:</b> primero levanta el cuello (el aviso, al menos 1,5 s; GDD 5.1) sin mover el cuerpo, y después
    /// se pone de pie. Acaba en la espera de la primera pausa de la caminata, y desde ahí sigue la caminata.</item>
    /// <item><b>Caos:</b> caminata y Sacudidas (issue #70, ADR-020) programadas
    /// según la semilla mientras haya escaladores encima (<see cref="ShakeAt"/>).</item>
    /// <item><b>Resolución:</b> frena como al llegar a una pausa, apoya las patas y baja la cabeza como en la pausa, y se
    /// tumba donde está. Se queda quieto (placeholder del GDD 5.1).</item>
    /// </list>
    /// Cada transición parte de la pose exacta en que estaba el coloso y empieza con la misma velocidad (curvas smoothstep),
    /// así que ningún hueso salta al cambiar de estado.
    /// </summary>
    public sealed class ColossusStates
    {
        public ColossusWalkParams Walk { get; }
        public ColossusCircuit Circuit { get; }
        public ColossusLieParams Lie { get; }

        /// <summary>Sacudida del B4, ya limitada. Sin ella (por defecto) el coloso no se sacude.</summary>
        public ColossusShakeParams Shake { get; }

        public ColossusStates(in ColossusWalkParams walk, ColossusCircuit circuit, in ColossusLieParams lie,
            in ColossusShakeParams shake = default)
        {
            Circuit = circuit ?? throw new ArgumentNullException(nameof(circuit));
            Walk = walk;
            Lie = lie;
            Shake = shake;
        }

        /// <summary>Segundos de caminata en que empieza Caos: el principio de la espera de la primera pausa, con las patas
        /// apoyadas y la cabeza baja. Es donde acaba de levantarse el Despertar.</summary>
        public double ChaosWalkOffset => Math.Max(0f, Walk.SettleSeconds);

        /// <summary>Segundos del Despertar: aviso más levantarse.</summary>
        public double AwakenSeconds => Math.Max(0f, Lie.TelegraphSeconds) + Math.Max(0f, Lie.RiseSeconds);

        double Lead => Math.Max(0f, Lie.SwitchLeadSeconds);

        /// <summary>La fase que se ve a esa hora: antes de <see cref="ColossusState.StartTime"/>, la anterior.</summary>
        public static ColossusPhase PhaseAt(in ColossusState s, double time) =>
            time < s.StartTime && s.FromPhase != s.Phase ? s.FromPhase : s.Phase;

        /// <summary>Fases que calcula esta clase: la caminata del B2 y las del B3. El reposo y la pose de prueba del B1 los
        /// calcula <see cref="ColossusPose.Evaluate"/>.</summary>
        public static bool Handles(ColossusPhase phase) =>
            phase == ColossusPhase.Walk || phase == ColossusPhase.Calm || phase == ColossusPhase.Awaken ||
            phase == ColossusPhase.Chaos || phase == ColossusPhase.Resolution;

        /// <summary>Segundos de caminata a esa hora en una fase que camina (Caos empieza en la espera de la primera
        /// pausa).</summary>
        public double WalkElapsed(ColossusPhase phase, double start, double time) =>
            time - start + (phase == ColossusPhase.Chaos ? ChaosWalkOffset : 0.0);

        /// <summary>
        /// La Sacudida que se ve a esa hora (S3 · B4, issue #70; ADR-020): solo en Caos, con la serie que empieza en
        /// <see cref="ColossusState.ShakeTime"/>. Con la Resolución programada ya no empieza ninguna a partir de su inicio, y
        /// <see cref="TryResolve"/> espera a que acabe la que esté en curso.
        /// </summary>
        public ColossusShakeSample ShakeAt(in ColossusState s, double time)
        {
            if (!Shake.Enabled || PhaseAt(s, time) != ColossusPhase.Chaos) return ColossusShake.None;
            double cutoff = s.Phase == ColossusPhase.Chaos ? double.PositiveInfinity : s.StartTime;
            return ColossusShake.Find(Shake, s.Seed, s.ShakeTime, cutoff, time);
        }

        // Solo el anfitrión cambia el ancla. Al volver a subir se espera un intervalo completo.
        // Si ya hubo un impulso, terminar ese movimiento evita cortar la recuperación al expulsar al último.
        public void UpdateRiders(ref ColossusState s, double now, bool occupied, ColossusShakeStage previous)
        {
            if (!Shake.Enabled || s.Phase != ColossusPhase.Chaos) return;
            if (occupied)
            {
                if (double.IsPositiveInfinity(s.ShakeTime))
                    s.ShakeTime = Math.Max(now, s.StartTime) + ColossusShake.Interval(Shake, s.Seed, 0);
                return;
            }
            if (previous is ColossusShakeStage.Shake or ColossusShakeStage.Recovery &&
                ShakeAt(s, now).Stage is ColossusShakeStage.Shake or ColossusShakeStage.Recovery) return;
            s.ShakeTime = double.PositiveInfinity;
        }

        // ---- Reglas del anfitrión ----

        /// <summary>
        /// Calma → Despertar, programado <see cref="ColossusLieParams.SwitchLeadSeconds"/> por delante. Solo desde la
        /// Calma ya empezada.
        /// </summary>
        public bool TryAwaken(in ColossusState s, double now, out ColossusState next)
        {
            next = s;
            if (s.Phase != ColossusPhase.Calm || now < s.StartTime) return false;
            next = new ColossusState
            {
                Phase = ColossusPhase.Awaken, StartTime = now + Lead, Seed = s.Seed,
                FromPhase = ColossusPhase.Calm, FromStartTime = s.StartTime,
            };
            return true;
        }

        /// <summary>
        /// Despertar → Caos en cuanto acaba, con la hora exacta del final y no la del frame. El Despertar ya sigue con la
        /// caminata pasado su final, así que la pose no depende de cuándo llegue este cambio. Programa la primera
        /// Sacudida (B4) a un intervalo de la semilla del inicio de Caos.
        /// </summary>
        public bool TryAdvance(in ColossusState s, double now, out ColossusState next)
        {
            next = s;
            if (s.Phase != ColossusPhase.Awaken) return false;
            double end = s.StartTime + AwakenSeconds;
            if (now < end) return false;
            next = new ColossusState
            {
                Phase = ColossusPhase.Chaos, StartTime = end, Seed = s.Seed,
                FromPhase = ColossusPhase.Awaken, FromStartTime = s.StartTime,
                ShakeTime = Shake.Enabled ? end + ColossusShake.Interval(Shake, s.Seed, 0) : 0.0,
            };
            return true;
        }

        /// <summary>
        /// Caos (o la caminata del B2) → Resolución, programada <see cref="ColossusLieParams.SwitchLeadSeconds"/> por
        /// delante. Si a esa hora la caminata está apoyando las patas o levantando la cabeza, espera a que acabe esa
        /// mezcla (<see cref="ColossusWalk.SteadyFrom"/>); si hay una Sacudida en curso (B4), espera a que se levante. Solo
        /// desde una caminata ya empezada: durante el Despertar, el anfitrión guarda la petición hasta que empiece Caos.
        /// </summary>
        public bool TryResolve(in ColossusState s, double now, out ColossusState next)
        {
            next = s;
            if ((s.Phase != ColossusPhase.Chaos && s.Phase != ColossusPhase.Walk) || now < s.StartTime) return false;
            double origin = s.StartTime - (s.Phase == ColossusPhase.Chaos ? ChaosWalkOffset : 0.0);
            double at = now + Lead;
            for (int i = 0; i < 16; i++)
            {
                at = origin + ColossusWalk.SteadyFrom(Walk, Circuit.Length, at - origin);
                ColossusShakeSample shake = ShakeAt(s, at);
                if (shake.Stage == ColossusShakeStage.None) break;
                at = shake.Start + Shake.TotalSeconds;
            }
            next = new ColossusState
            {
                Phase = ColossusPhase.Resolution, StartTime = at, Seed = s.Seed,
                FromPhase = s.Phase, FromStartTime = s.StartTime, ShakeTime = s.ShakeTime,
            };
            return true;
        }

        /// <summary>
        /// Reinicio del encuentro (S4 · B3, issue #84): de cualquier fase del encuentro a la Calma, tumbado en el inicio del
        /// circuito, con la semilla nueva. Es un corte y no una transición: a la vez que el coloso, los escaladores vuelven
        /// a su punto de aparición, así que nadie está encima para notar el salto. Empieza ya y la fase anterior también es
        /// la Calma, como al spawnear: un cliente con la hora un poco por detrás ya la ve.
        /// </summary>
        public bool TryRestart(in ColossusState s, double now, uint seed, out ColossusState next)
        {
            next = s;
            if (!Handles(s.Phase) || s.Phase == ColossusPhase.Walk) return false;
            next = new ColossusState
            {
                Phase = ColossusPhase.Calm, StartTime = now, Seed = seed, FromPhase = ColossusPhase.Calm,
                FromStartTime = now,
            };
            return true;
        }

        /// <summary>
        /// Solo para depurar (S3 · B4, la tecla F7): una Sacudida ya, programada
        /// <see cref="ColossusLieParams.SwitchLeadSeconds"/> por delante; la serie de la semilla sigue desde ella. Solo en
        /// Caos ya empezado, y si no hay ninguna en curso ni a punto de empezar: así nadie, ni un cliente con la hora un
        /// poco por detrás, ve desaparecer una Sacudida que ya empezó.
        /// </summary>
        public bool TryShake(in ColossusState s, double now, out ColossusState next)
        {
            next = s;
            if (!Shake.Enabled || s.Phase != ColossusPhase.Chaos || now < s.StartTime) return false;
            double at = now + Lead;
            ColossusShakeSample before = ShakeAt(s, now - Lead);
            if (before.Stage != ColossusShakeStage.None || before.Next <= at) return false;
            next.ShakeTime = at;
            return true;
        }

        // ---- Pose ----

        /// <summary>
        /// Pose a una hora del servidor: giro de cada hueso respecto de su reposo, y posición, rumbo y alabeo del centro
        /// del coloso en el espacio de la raíz. El alabeo (B4) es el vaivén de la Sacudida, alrededor de un eje a ras de
        /// suelo bajo el centro, a lo largo del cuerpo; fuera de ella es 0. Solo para las fases de <see cref="Handles"/>.
        /// </summary>
        public void Evaluate(in ColossusState s, double time, Quaternion[] offsets, out Vector3 position,
            out float yawDegrees, out float rollDegrees)
        {
            if (offsets == null || offsets.Length < ColossusSkeleton.Count)
                throw new ArgumentException($"Hacen falta {ColossusSkeleton.Count} giros.", nameof(offsets));

            if (time < s.StartTime && s.FromPhase != s.Phase)
                EvaluatePhase(s.FromPhase, s.FromStartTime, s.FromPhase, s.FromStartTime, time, offsets, out position,
                    out yawDegrees);
            else
                EvaluatePhase(s.Phase, s.StartTime, s.FromPhase, s.FromStartTime, time, offsets, out position,
                    out yawDegrees);

            // Sacudida (B4): una capa encima de la caminata, que no se para.
            rollDegrees = 0f;
            ColossusShakeSample shake = ShakeAt(s, time);
            if (shake.Stage != ColossusShakeStage.None)
                ColossusShake.Apply(Shake, time - shake.Start, offsets, ref position, out rollDegrees);
        }

        void EvaluatePhase(ColossusPhase phase, double start, ColossusPhase from, double fromStart, double time,
            Quaternion[] offsets, out Vector3 position, out float yaw)
        {
            switch (phase)
            {
                case ColossusPhase.Calm:
                    Calm(time - start, offsets, out position, out yaw);
                    break;
                case ColossusPhase.Awaken:
                    Awaken(time - start, time - fromStart, offsets, out position, out yaw);
                    break;
                case ColossusPhase.Chaos when time < start:
                    // Antes de su inicio, Caos es el final del Despertar que lo precede (ahí ya no se usa la Calma).
                    double tau = time - start + AwakenSeconds;
                    Awaken(tau, tau, offsets, out position, out yaw);
                    break;
                case ColossusPhase.Resolution:
                    Resolve(time - start, WalkElapsed(from, fromStart, start), offsets, out position, out yaw);
                    break;
                default: // Walk y Chaos
                    ColossusPose.EvaluateWalk(Walk, Circuit, WalkElapsed(phase, start, time), offsets, out position,
                        out yaw);
                    break;
            }
        }

        void Calm(double elapsed, Quaternion[] offsets, out Vector3 position, out float yaw)
        {
            Circuit.Sample(0.0, out position, out yaw);
            Lying(Lie, 1f, Lie.NeckLie + ColossusPose.NeckBreath(Walk, elapsed),
                Lie.HeadLie + ColossusPose.HeadBreath(Walk, elapsed), offsets, out float drop);
            position.y -= drop;
        }

        // tau: segundos desde el inicio del Despertar; calm: segundos desde el inicio de la Calma (lleva la respiración
        // mientras se desvanece en el aviso).
        void Awaken(double tau, double calm, Quaternion[] offsets, out Vector3 position, out float yaw)
        {
            double telegraph = Math.Max(0f, Lie.TelegraphSeconds), rise = Math.Max(0f, Lie.RiseSeconds);
            tau = Math.Max(0.0, tau);
            if (tau >= telegraph + rise)
            {
                ColossusPose.EvaluateWalk(Walk, Circuit, ChaosWalkOffset + (tau - telegraph - rise), offsets,
                    out position, out yaw);
                return;
            }

            Circuit.Sample(0.0, out position, out yaw);
            float fold, neck, head;
            if (tau < telegraph)
            {
                // Aviso: levanta el cuello y deja de respirar; el cuerpo no se mueve.
                float s = ColossusWalk.SmoothStep(tau / telegraph);
                Angles(Walk, Lie, ColossusTransition.Telegraph, s, out fold, out neck, out head);
                neck += (1f - s) * ColossusPose.NeckBreath(Walk, calm);
                head += (1f - s) * ColossusPose.HeadBreath(Walk, calm);
            }
            else
            {
                // Se pone de pie y la respiración de la pausa aparece; acaba en la pose exacta de la caminata.
                float s = ColossusWalk.SmoothStep((tau - telegraph) / rise);
                double walk = ChaosWalkOffset + (tau - telegraph - rise);
                Angles(Walk, Lie, ColossusTransition.Rise, s, out fold, out neck, out head);
                neck += s * ColossusPose.NeckBreath(Walk, walk);
                head += s * ColossusPose.HeadBreath(Walk, walk);
            }
            Lying(Lie, fold, neck, head, offsets, out float drop);
            position.y -= drop;
        }

        // tau: segundos desde el inicio de la Resolución; walkElapsed: segundos de caminata en ese inicio.
        void Resolve(double tau, double walkElapsed, Quaternion[] offsets, out Vector3 position, out float yaw)
        {
            ColossusWalkSample from = ColossusWalk.Sample(Walk, Circuit.Length, walkElapsed);
            double stop = from.Speed > 0f ? Math.Max(0f, Walk.RampSeconds) : 0.0;
            double settle = from.Rest < 1f ? Math.Max(0f, Walk.SettleSeconds) : 0.0;
            double t = Math.Max(0.0, tau);
            double breath = walkElapsed + t;

            // Frena como al llegar a una pausa del B2: la velocidad baja con un smoothstep desde la que llevaba, cuya
            // integral es x³ − x⁴/2.
            double distance = from.Distance;
            if (stop > 0.0)
            {
                double y = Math.Min(1.0, t / stop);
                distance += from.Speed * stop * (y - (y * y * y - 0.5 * y * y * y * y));
            }

            if (t < stop + settle)
            {
                // Apoya las patas y baja la cabeza como en una pausa del B2.
                float rest = from.Rest;
                if (settle > 0.0 && t > stop) rest += (1f - from.Rest) * ColossusWalk.SmoothStep((t - stop) / settle);
                ColossusPose.WalkPose(Walk, Circuit, distance, rest, breath, offsets, out position, out yaw);
                return;
            }

            // Se tumba donde está y deja de respirar.
            double lie = Math.Max(0f, Lie.LieSeconds);
            float s = lie > 0.0 ? ColossusWalk.SmoothStep((t - stop - settle) / lie) : 1f;
            Circuit.Sample(distance, out position, out yaw);
            Angles(Walk, Lie, ColossusTransition.Lie, s, out float fold, out float neck, out float head);
            neck += (1f - s) * ColossusPose.NeckBreath(Walk, breath);
            head += (1f - s) * ColossusPose.HeadBreath(Walk, breath);
            Lying(Lie, fold, neck, head, offsets, out float drop);
            position.y -= drop;
        }

        /// <summary>
        /// Pose sin respiración a una fracción <paramref name="s"/> (de 0 a 1) de una transición. Con ella el límite mide en
        /// el prefab cuánto recorre cada esquina. Devuelve cuánto baja el centro del coloso.
        /// </summary>
        public void TransitionPose(ColossusTransition t, float s, Quaternion[] offsets, out float drop)
        {
            Angles(Walk, Lie, t, s, out float fold, out float neck, out float head);
            Lying(Lie, fold, neck, head, offsets, out drop);
        }

        // Cuánto se doblan las patas (0, de pie; 1, tumbado) y giro de cuello y cabeza a una fracción s de la transición,
        // sin respiración. Todo es lineal en s.
        static void Angles(in ColossusWalkParams walk, in ColossusLieParams lie, ColossusTransition t, float s,
            out float fold, out float neck, out float head)
        {
            s = Mathf.Clamp01(s);
            switch (t)
            {
                case ColossusTransition.Telegraph:
                    fold = 1f;
                    neck = lie.NeckLie - lie.AlertLift * s;
                    head = lie.HeadLie;
                    break;
                case ColossusTransition.Rise:
                    fold = 1f - s;
                    neck = Mathf.Lerp(lie.NeckLie - lie.AlertLift, walk.NeckLower, s);
                    head = Mathf.Lerp(lie.HeadLie, walk.HeadLower, s);
                    break;
                default:
                    fold = s;
                    neck = Mathf.Lerp(walk.NeckLower, lie.NeckLie, s);
                    head = Mathf.Lerp(walk.HeadLower, lie.HeadLie, s);
                    break;
            }
        }

        static void Lying(in ColossusLieParams lie, float fold, float neck, float head, Quaternion[] offsets,
            out float drop)
        {
            for (int i = 0; i < ColossusSkeleton.Count; i++) offsets[i] = Quaternion.identity;
            Fold(lie, fold, out float hip, out float knee, out drop);
            Quaternion upper = Quaternion.Euler(hip, 0f, 0f), lower = Quaternion.Euler(knee, 0f, 0f);
            for (int leg = 0; leg < ColossusSkeleton.LegCount; leg++)
            {
                offsets[(int)ColossusSkeleton.Upper((ColossusLeg)leg)] = upper;
                offsets[(int)ColossusSkeleton.Lower((ColossusLeg)leg)] = lower;
            }
            offsets[(int)ColossusBone.Neck] = Quaternion.Euler(neck, 0f, 0f);
            offsets[(int)ColossusBone.Head] = Quaternion.Euler(head, 0f, 0f);
        }

        // ---- Patas dobladas (IK de dos huesos) ----

        /// <summary>
        /// Patas dobladas con la pezuña quieta bajo la cadera: <paramref name="amount"/> 0, de pie; 1, tumbado. Devuelve el
        /// giro del muslo (negativo: la rodilla va hacia delante), el de la rodilla y cuánto baja la cadera. Con la
        /// cadera girada α, la pierna queda inclinada γ, con muslo·sen α = pierna·sen γ para que la pezuña siga bajo la
        /// cadera; la rodilla gira α + γ.
        /// </summary>
        public static void Fold(in ColossusLieParams p, float amount, out float hip, out float knee, out float drop)
        {
            float a = Mathf.Clamp01(amount) * p.FoldAngle * Mathf.Deg2Rad;
            float g = Gamma(p, a);
            hip = -a * Mathf.Rad2Deg;
            knee = (a + g) * Mathf.Rad2Deg;
            drop = p.UpperLeg + p.LowerLeg - HipHeightAt(p, a);
        }

        static float Gamma(in ColossusLieParams p, float a) =>
            p.LowerLeg > 0f ? Mathf.Asin(Mathf.Clamp(p.UpperLeg * Mathf.Sin(a) / p.LowerLeg, -1f, 1f)) : 0f;

        static float HipHeightAt(in ColossusLieParams p, float a) =>
            p.UpperLeg * Mathf.Cos(a) + p.LowerLeg * Mathf.Cos(Gamma(p, a));

        // ---- Límites ----

        /// <summary>
        /// Toma el largo de las patas del prefab, deja la altura de la cadera tumbado entre lo que permiten las patas y la
        /// altura de pie, y calcula la flexión que la da. Los segundos los alarga después <see cref="LimitSeconds"/>, con
        /// lo que mide <see cref="ColossusBody"/> en el prefab. Determinista.
        /// </summary>
        public static ColossusLieParams Limit(ColossusLieParams p, in ColossusLevers levers)
        {
            p.UpperLeg = Mathf.Max(0f, levers.UpperLeg);
            p.LowerLeg = Mathf.Max(0f, levers.LowerLeg);
            p.TelegraphSeconds = Mathf.Max(0f, p.TelegraphSeconds);
            p.RiseSeconds = Mathf.Max(0f, p.RiseSeconds);
            p.LieSeconds = Mathf.Max(0f, p.LieSeconds);
            p.SwitchLeadSeconds = Mathf.Max(0f, p.SwitchLeadSeconds);

            float standing = p.UpperLeg + p.LowerLeg;
            if (standing <= 0f || p.LowerLeg <= 0f)
            {
                p.FoldAngle = 0f;
                p.HipHeight = standing;
                return p;
            }

            // Con el muslo más largo que la pierna, pasado cierto ángulo la pezuña ya no llega bajo la cadera.
            float maxAngle = p.UpperLeg <= p.LowerLeg ? 0.5f * Mathf.PI : Mathf.Asin(p.LowerLeg / p.UpperLeg);
            p.HipHeight = Mathf.Clamp(p.HipHeight, HipHeightAt(p, maxAngle), standing);

            // Bisección: la cadera baja a medida que se dobla.
            float lo = 0f, hi = maxAngle;
            for (int i = 0; i < 40; i++)
            {
                float mid = 0.5f * (lo + hi);
                if (HipHeightAt(p, mid) > p.HipHeight) lo = mid;
                else hi = mid;
            }
            p.FoldAngle = 0.5f * (lo + hi) * Mathf.Rad2Deg;
            return p;
        }

        /// <summary>
        /// Alarga el aviso, levantarse y tumbarse hasta que ningún punto pase de los topes del ADR-006. Lo lineal lo mide
        /// <see cref="ColossusBody"/> en el prefab (<paramref name="telegraph"/>, <paramref name="rise"/>,
        /// <paramref name="lie"/>): una cota que suma bajar el cuerpo, doblar las patas y girar el cuello sale 2,5 veces
        /// más larga, porque al levantarse el cuerpo sube mientras el cuello baja. Los giros salen de los ángulos. Cuello y
        /// cabeza solo usan lo que deja libre la respiración, como en la pausa del B2. Determinista.
        /// </summary>
        public static ColossusLieParams LimitSeconds(ColossusLieParams p, in ColossusWalkParams walk,
            in ColossusLevers levers, in MotionLimits l, in ColossusReach telegraph, in ColossusReach rise,
            in ColossusReach lie)
        {
            BreathReserve(walk, levers, l, out MotionLimits head, out float breathArc, out float breathTurn);
            p.TelegraphSeconds = Mathf.Max(p.TelegraphSeconds,
                Seconds(walk, p, ColossusTransition.Telegraph, telegraph, l, head, breathArc, breathTurn));
            p.RiseSeconds = Mathf.Max(p.RiseSeconds,
                Seconds(walk, p, ColossusTransition.Rise, rise, l, head, breathArc, breathTurn));
            p.LieSeconds = Mathf.Max(p.LieSeconds,
                Seconds(walk, p, ColossusTransition.Lie, lie, l, head, breathArc, breathTurn));
            return p;
        }

        static float Seconds(in ColossusWalkParams walk, in ColossusLieParams p, ColossusTransition t,
            in ColossusReach r, in MotionLimits body, in MotionLimits head, float breathArc, float breathTurn)
        {
            Turn(walk, p, t, out float bodyTurn, out float bodyTurnBend, out float headTurn);
            float seconds = SmoothSeconds(r.Body, r.BodyBend, body.MaxLinearSpeed, body.MaxLinearAcceleration);
            seconds = Mathf.Max(seconds, SmoothSeconds(r.Head + breathArc, r.HeadBend, head.MaxLinearSpeed,
                head.MaxLinearAcceleration));
            seconds = Mathf.Max(seconds, SmoothSeconds(bodyTurn, bodyTurnBend, body.MaxAngularSpeed,
                body.MaxAngularAcceleration));
            seconds = Mathf.Max(seconds, SmoothSeconds(headTurn + breathTurn, 0f, head.MaxAngularSpeed,
                head.MaxAngularAcceleration));
            return seconds;
        }

        // Grados por unidad de avance que gira el hueso que más gira: en las patas, el muslo gira α y la pierna γ (el
        // tronco no gira); en el cuello y la cabeza, la cabeza suma su giro al del cuello (los dos sobre el mismo eje).
        static void Turn(in ColossusWalkParams walk, in ColossusLieParams p, ColossusTransition t, out float body,
            out float bodyBend, out float head)
        {
            Angles(walk, p, t, 0f, out float f0, out float n0, out float h0);
            Angles(walk, p, t, 1f, out float f1, out float n1, out float h1);
            float hip = Mathf.Abs(f1 - f0) * p.FoldAngle;
            FoldRates(p, out float gammaRate, out float gammaBend);
            body = hip * Mathf.Max(1f, gammaRate);
            bodyBend = hip * hip * Mathf.Deg2Rad * gammaBend;
            head = Mathf.Max(Mathf.Abs(n1 - n0), Mathf.Abs(n1 - n0 + h1 - h0));
        }

        // dγ/dα y d²γ/dα² más altos al doblar: con muslo y pierna iguales, γ = α (1 y 0).
        static void FoldRates(in ColossusLieParams p, out float rate, out float bend)
        {
            rate = bend = 0f;
            double maxAngle = p.FoldAngle * Mathf.Deg2Rad;
            if (maxAngle <= 0.0 || p.LowerLeg <= 0f) return;
            const int steps = 64;
            double h = maxAngle / steps, prev = 0.0;
            for (int i = 0; i <= steps; i++)
            {
                double a = i * h;
                double g = Math.Asin(Math.Min(1.0, p.UpperLeg * Math.Sin(a) / p.LowerLeg));
                double d = p.UpperLeg * Math.Cos(a) / (p.LowerLeg * Math.Max(1e-3, Math.Cos(g)));
                rate = Mathf.Max(rate, (float)d);
                if (i > 0) bend = Mathf.Max(bend, (float)(Math.Abs(d - prev) / h));
                prev = d;
            }
        }

        // La respiración sigue durante el aviso y al levantarse y tumbarse (se desvanece o aparece): cuello y cabeza solo
        // usan los topes que deja libres, y su amplitud cuenta como recorrido (como en la pausa del B2).
        static void BreathReserve(in ColossusWalkParams w, in ColossusLevers levers, in MotionLimits l,
            out MotionLimits head, out float arc, out float turn)
        {
            float neckNod = Mathf.Abs(w.NeckNod), headNod = Mathf.Abs(w.HeadNod);
            float neckArc = neckNod * Mathf.Deg2Rad * levers.Neck, headArc = headNod * Mathf.Deg2Rad * levers.Head;
            arc = neckArc + headArc;
            turn = neckNod + headNod;
            head = l;
            head.MaxLinearSpeed = Mathf.Max(1e-6f,
                l.MaxLinearSpeed - Peak(neckArc, w.NeckPeriod) - Peak(headArc, w.HeadPeriod));
            head.MaxLinearAcceleration = Mathf.Max(1e-6f,
                l.MaxLinearAcceleration - PeakAccel(neckArc, w.NeckPeriod) - PeakAccel(headArc, w.HeadPeriod));
            head.MaxAngularSpeed = Mathf.Max(1e-6f,
                l.MaxAngularSpeed - Peak(neckNod, w.NeckPeriod) - Peak(headNod, w.HeadPeriod));
            head.MaxAngularAcceleration = Mathf.Max(1e-6f,
                l.MaxAngularAcceleration - PeakAccel(neckNod, w.NeckPeriod) - PeakAccel(headNod, w.HeadPeriod));
        }

        static float Peak(float amplitude, float period) =>
            amplitude > 0f && period > 0f ? BodyMotion.PeakSpeed(amplitude, period) : 0f;

        static float PeakAccel(float amplitude, float period) =>
            amplitude > 0f && period > 0f ? BodyMotion.PeakAcceleration(amplitude, period) : 0f;

        // Segundos mínimos de un smoothstep s(τ/T) sobre un recorrido con derivada ≤ rate y segunda derivada ≤ bend por
        // unidad de s: la velocidad llega a 1,5·rate/T y la aceleración a (2,25·bend + 6·rate)/T². Un 2 % de margen cubre
        // el error de medir por pasos.
        static float SmoothSeconds(float rate, float bend, float maxSpeed, float maxAcceleration)
        {
            if (rate <= 0f && bend <= 0f) return 0f;
            float bySpeed = 1.5f * rate / Mathf.Max(1e-6f, maxSpeed);
            float byAcceleration = Mathf.Sqrt((2.25f * bend + 6f * rate) / Mathf.Max(1e-6f, maxAcceleration));
            return Mathf.Max(bySpeed, byAcceleration) * 1.02f;
        }
    }
}
