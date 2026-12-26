using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Balanceo del cuerpo colgado de las manos (ADR-009, capa 3), en el espacio de la raíz del escalador (X derecha,
    /// Y arriba, Z hacia la pared). Tres ángulos en radianes: <see cref="Pitch"/> separa los pies de la pared (con
    /// pared, nunca negativo: no deja meterlos), <see cref="Roll"/> los lleva de lado (positivo, a la derecha) y
    /// <see cref="Twist"/> gira el cuerpo sobre su eje largo, colgado de las manos. El mismo péndulo, sin pared, mueve
    /// las piernas respecto a la cadera (doble péndulo).
    /// </summary>
    public struct ClimberSwingState
    {
        public float Pitch, Roll, Twist;
        public float PitchSpeed, RollSpeed, TwistSpeed;

        public static ClimberSwingState Rest => default;
    }

    /// <summary>Los números del péndulo (salen de <see cref="ClimberVisualTuning.Swing"/>). Ángulos en radianes.</summary>
    public struct ClimberSwingSettings
    {
        public float Length;

        /// <summary>Cuánto siente la aceleración lineal del pivote (1 = físico; más, exagerado).</summary>
        public float Inertia;

        /// <summary>Cuánto siente la aceleración angular de lo que agarra: el giro brusco de la estructura.</summary>
        public float TurnInertia;

        public float BracedStiffness, FreeHangStiffness;
        public float BracedDamping, FreeHangDamping;
        public float BracedMaxPitch, BracedMaxRoll;
        public float FreeHangMaxPitch, FreeHangMaxRoll;

        /// <summary>Giro sobre el eje largo: resorte (1/s²), amortiguación (1/s) y tope (rad), braced y free hang.</summary>
        public float BracedTwistStiffness, FreeHangTwistStiffness;
        public float BracedTwistDamping, FreeHangTwistDamping;
        public float BracedMaxTwist, FreeHangMaxTwist;

        /// <summary>
        /// Hay pared delante (Z+): Pitch no baja de 0. Sin pared (las piernas), Pitch va de -max a +max.
        /// </summary>
        public bool Wall;

        public float MaxStep;
    }

    /// <summary>Braced (pies en la pared, 0) o free hang (pies sueltos, 1), con la mezcla entre ambos.</summary>
    public struct ClimberHangState
    {
        /// <summary>Ahora toca free hang.</summary>
        public bool FreeHang;

        /// <summary>Segundos que quedan de free hang por la última aceleración fuerte.</summary>
        public float Hold;

        /// <summary>Mezcla de 0 (braced) a 1 (free hang); la que usan el péndulo, el IK de los pies y el Animator.</summary>
        public float Blend;
    }

    /// <summary>
    /// Qué clip se ve escalando: el de escalar (0) o el de colgar (1). Moviéndose, siempre el de escalar de cuerpo
    /// entero (con los pies apoyados o sueltos); quieto un rato corto, el de colgar; al volver a moverse, enseguida el de
    /// escalar.
    /// </summary>
    public struct ClimberHangPoseState
    {
        /// <summary>Segundos seguidos quieto (por debajo de <see cref="ClimberHangPoseSettings.MoveSpeed"/>).</summary>
        public float StillTime;

        /// <summary>Peso del clip de colgar, de 0 a 1 (el float FreeHang del controlador).</summary>
        public float Weight;
    }

    /// <summary>Los números de <see cref="ClimberSwingMath.StepHangPose"/> (salen de
    /// <see cref="ClimberVisualTuning.HangPose"/>).</summary>
    public struct ClimberHangPoseSettings
    {
        /// <summary>m/s por debajo de los cuales cuenta como quieto.</summary>
        public float MoveSpeed;

        /// <summary>Segundos quieto antes de pasar al clip de colgar.</summary>
        public float StillSeconds;

        /// <summary>Segundos de la mezcla al pasar a colgar.</summary>
        public float BlendInSeconds;

        /// <summary>Segundos de la mezcla al volver a escalar (más corta: al moverse tiene que verse enseguida).</summary>
        public float BlendOutSeconds;
    }

    /// <summary>Los números del paso entre braced y free hang (salen de <see cref="ClimberVisualTuning.Hang"/>).</summary>
    public struct ClimberHangSettings
    {
        public float EnterAcceleration, ExitAcceleration;
        public float HoldSeconds, BlendSeconds;
    }

    /// <summary>
    /// Parte pura de la capa procedural de <see cref="ClimberVisual"/>: sin Unity más allá de los vectores, para
    /// probarla en EditMode.
    /// </summary>
    public static class ClimberSwingMath
    {
        /// <summary>Dirección de las manos al centro de masas en reposo, en el espacio de la raíz: abajo.</summary>
        public static readonly Vector3 RestBody = Vector3.down;

        /// <summary>Al detenerse las manos, los pies siguen de lado y se separan de la pared al frenar la caída.
        /// Se aplica una sola vez. Los límites y el amortiguamiento son los del péndulo habitual.</summary>
        public static ClimberSwingState Catch(ClimberSwingState state, Vector3 incoming, float length, float inertia)
        {
            float scale = inertia / Mathf.Max(0.01f, length);
            state.PitchSpeed += Mathf.Max(0f, Mathf.Max(-incoming.y, -incoming.z)) * scale;
            state.RollSpeed += incoming.x * scale;
            return state;
        }

        /// <summary>Dirección de las manos al centro de masas con este balanceo, en el espacio de la raíz.</summary>
        public static Vector3 Body(float pitch, float roll)
        {
            float cp = Mathf.Cos(pitch), sp = Mathf.Sin(pitch), cr = Mathf.Cos(roll), sr = Mathf.Sin(roll);
            return new Vector3(cp * sr, -cp * cr, -sp);
        }

        /// <summary>
        /// Giro del balanceo en el espacio de la raíz: primero Twist alrededor de Y (el eje largo del cuerpo en reposo),
        /// luego Pitch alrededor de X (los pies salen de la pared) y luego Roll alrededor de Z. Lleva
        /// <see cref="RestBody"/> a <see cref="Body"/>; Twist no cambia esa dirección.
        /// </summary>
        public static Quaternion Rotation(in ClimberSwingState state) =>
            Quaternion.AngleAxis(state.Roll * Mathf.Rad2Deg, Vector3.forward) *
            Quaternion.AngleAxis(state.Pitch * Mathf.Rad2Deg, Vector3.right) *
            Quaternion.AngleAxis(state.Twist * Mathf.Rad2Deg, Vector3.up);

        /// <summary>
        /// Avanza el péndulo <paramref name="deltaTime"/> segundos. <paramref name="gravity"/>,
        /// <paramref name="acceleration"/> (la del punto de agarre, m/s²) y <paramref name="angularAcceleration"/> (la
        /// de lo que agarra, rad/s²) van en el espacio de la raíz. En braced (<paramref name="freeHang"/> 0) la pared y
        /// los pies sostienen el peso: solo la inercia aparta el cuerpo y un resorte lo devuelve a la pose del clip. En
        /// free hang (1) también tira la gravedad, así que bajo un techo el cuerpo cuelga. Entre ambos, mezcla.
        /// <para>Inercia del giro: si lo que agarra gira de golpe, el cuerpo tiende a seguir orientado como estaba, así
        /// que respecto a la raíz gira al revés (el término de Euler de un marco que gira) y luego el resorte o la
        /// gravedad lo traen de vuelta. Es lo que hace que el cuerpo «se vaya» cuando el coloso se ladea.</para>
        /// </summary>
        public static ClimberSwingState Step(ClimberSwingState state, Vector3 gravity, Vector3 acceleration,
                                             Vector3 angularAcceleration, float freeHang,
                                             in ClimberSwingSettings settings, float deltaTime)
        {
            if (deltaTime <= 0f) return state;
            float w = Mathf.Clamp01(freeHang);
            float length = Mathf.Max(0.01f, settings.Length);
            Vector3 force = w * gravity - settings.Inertia * acceleration;
            Vector3 turn = -settings.TurnInertia * angularAcceleration;
            float stiffness = Mathf.Lerp(settings.BracedStiffness, settings.FreeHangStiffness, w);
            float damping = Mathf.Lerp(settings.BracedDamping, settings.FreeHangDamping, w);
            float maxPitch = Mathf.Lerp(settings.BracedMaxPitch, settings.FreeHangMaxPitch, w);
            float maxRoll = Mathf.Lerp(settings.BracedMaxRoll, settings.FreeHangMaxRoll, w);
            float twistStiffness = Mathf.Lerp(settings.BracedTwistStiffness, settings.FreeHangTwistStiffness, w);
            float twistDamping = Mathf.Lerp(settings.BracedTwistDamping, settings.FreeHangTwistDamping, w);
            float maxTwist = Mathf.Lerp(settings.BracedMaxTwist, settings.FreeHangMaxTwist, w);
            float minPitch = settings.Wall ? 0f : -maxPitch;

            int steps = Mathf.Clamp(Mathf.CeilToInt(deltaTime / Mathf.Max(0.001f, settings.MaxStep)), 1, 64);
            float h = deltaTime / steps;
            for (int i = 0; i < steps; i++)
            {
                float cp = Mathf.Cos(state.Pitch), sp = Mathf.Sin(state.Pitch);
                float cr = Mathf.Cos(state.Roll), sr = Mathf.Sin(state.Roll);
                // Cuánto mueve cada ángulo el centro de masas: la fuerza a lo largo de esa dirección lo empuja.
                var alongPitch = new Vector3(-sp * sr, sp * cr, -cp);
                var alongRoll = new Vector3(cp * cr, cp * sr, 0f);

                float pitchAcceleration = Vector3.Dot(force, alongPitch) / length + turn.x - stiffness * state.Pitch -
                                          damping * state.PitchSpeed;
                float rollAcceleration = Vector3.Dot(force, alongRoll) / length + turn.z - stiffness * state.Roll -
                                         damping * state.RollSpeed;
                float twistAcceleration = turn.y - twistStiffness * state.Twist - twistDamping * state.TwistSpeed;

                // Euler semiimplícito: estable con la rigidez de braced y pasos de 1/120 s.
                state.PitchSpeed += pitchAcceleration * h;
                state.RollSpeed += rollAcceleration * h;
                state.TwistSpeed += twistAcceleration * h;
                state.Pitch += state.PitchSpeed * h;
                state.Roll += state.RollSpeed * h;
                state.Twist += state.TwistSpeed * h;
                Limit(ref state.Pitch, ref state.PitchSpeed, minPitch, maxPitch);
                Limit(ref state.Roll, ref state.RollSpeed, -maxRoll, maxRoll);
                Limit(ref state.Twist, ref state.TwistSpeed, -maxTwist, maxTwist);
            }
            return state;
        }

        /// <summary>
        /// Topes: con pared los pies no entran en ella (Pitch ≥ 0), y nada pasa de los máximos. En el tope se pierde la
        /// velocidad que empuja hacia fuera, sin rebote.
        /// </summary>
        static void Limit(ref float angle, ref float speed, float min, float max)
        {
            if (angle < min)
            {
                angle = min;
                if (speed < 0f) speed = 0f;
            }
            else if (angle > max)
            {
                angle = max;
                if (speed > 0f) speed = 0f;
            }
        }

        /// <summary>
        /// Avanza un muelle con masa: <paramref name="force"/> en m/s², <paramref name="frequency"/> en vueltas por segundo
        /// y <paramref name="damping"/> 1 si vuelve sin rebotar.
        /// </summary>
        public static Vector3 StepSpring(Vector3 position, ref Vector3 speed, Vector3 force, float frequency, float damping,
                                         float maxStep, float deltaTime)
        {
            if (deltaTime <= 0f) return position;
            float w = 2f * Mathf.PI * frequency;
            int steps = Mathf.Clamp(Mathf.CeilToInt(deltaTime / Mathf.Max(0.001f, maxStep)), 1, 64);
            float h = deltaTime / steps;
            for (int i = 0; i < steps; i++)
            {
                speed += (force - w * w * position - 2f * damping * w * speed) * h;
                position += speed * h;
            }
            return position;
        }

        /// <summary>Sin escalar: el balanceo vuelve a cero en unos <paramref name="seconds"/>, sin salto.</summary>
        public static ClimberSwingState Relax(ClimberSwingState state, float seconds, float deltaTime)
        {
            if (deltaTime <= 0f) return state;
            float keep = Mathf.Exp(-deltaTime / Mathf.Max(0.001f, seconds));
            state.Pitch *= keep;
            state.Roll *= keep;
            state.Twist *= keep;
            state.PitchSpeed = 0f;
            state.RollSpeed = 0f;
            state.TwistSpeed = 0f;
            return state;
        }

        /// <summary>
        /// Avanza braced ↔ free hang. Cuelga en free hang si los pies no tienen pared, si
        /// <paramref name="forceFreeHang"/> (un techo, la Sacudida) o si el punto de agarre acelera más de la entrada;
        /// de esto último sale cuando la aceleración lleva <see cref="ClimberHangSettings.HoldSeconds"/> por debajo de la
        /// salida. La mezcla sigue en <see cref="ClimberHangSettings.BlendSeconds"/>.
        /// </summary>
        public static ClimberHangState StepHang(ClimberHangState state, float acceleration, bool feetOnWall,
                                                bool forceFreeHang, in ClimberHangSettings settings, float deltaTime)
        {
            if (deltaTime <= 0f) return state;
            bool shaken = acceleration >= settings.EnterAcceleration ||
                          (state.Hold > 0f && acceleration >= settings.ExitAcceleration);
            state.Hold = shaken ? Mathf.Max(settings.HoldSeconds, 1e-4f) : Mathf.Max(0f, state.Hold - deltaTime);
            state.FreeHang = !feetOnWall || forceFreeHang || state.Hold > 0f;
            state.Blend = Mathf.MoveTowards(state.Blend, state.FreeHang ? 1f : 0f,
                                            deltaTime / Mathf.Max(0.001f, settings.BlendSeconds));
            return state;
        }

        /// <summary>
        /// Avanza el clip que se ve escalando. Quieto (<paramref name="speed"/> m/s respecto a la base por debajo de
        /// <see cref="ClimberHangPoseSettings.MoveSpeed"/>) al menos <see cref="ClimberHangPoseSettings.StillSeconds"/>,
        /// va al clip de colgar hasta <paramref name="allowed"/> (0 sin escalar; 1, o la mezcla de free hang si solo se
        /// cuelga con los pies sueltos). En cuanto se mueve, vuelve al de escalar sin esperar.
        /// </summary>
        public static ClimberHangPoseState StepHangPose(ClimberHangPoseState state, float allowed, float speed,
                                                        in ClimberHangPoseSettings settings, float deltaTime)
        {
            if (deltaTime <= 0f) return state;
            bool still = speed < settings.MoveSpeed;
            state.StillTime = still ? state.StillTime + deltaTime : 0f;
            float target = still && state.StillTime >= settings.StillSeconds ? Mathf.Clamp01(allowed) : 0f;
            float seconds = target > state.Weight ? settings.BlendInSeconds : settings.BlendOutSeconds;
            state.Weight = Mathf.MoveTowards(state.Weight, target, deltaTime / Mathf.Max(0.001f, seconds));
            return state;
        }

        /// <summary>
        /// Aceleración de un punto fijo en una base que se mueve, por segunda diferencia de tres poses de la base
        /// (<paramref name="current"/>, <paramref name="previous"/>, <paramref name="older"/>) separadas por
        /// <paramref name="deltaTime"/> y <paramref name="previousDeltaTime"/>. Solo el movimiento de la base: el
        /// escalador que trepa por ella no cuenta.
        /// </summary>
        public static Vector3 PointAcceleration(Vector3 local, in Matrix4x4 current, in Matrix4x4 previous,
                                                in Matrix4x4 older, float deltaTime, float previousDeltaTime)
        {
            return Acceleration(current.MultiplyPoint3x4(local), previous.MultiplyPoint3x4(local),
                                older.MultiplyPoint3x4(local), deltaTime, previousDeltaTime);
        }

        /// <summary>
        /// Aceleración por segunda diferencia de tres posiciones (<paramref name="now"/>, <paramref name="before"/>,
        /// <paramref name="oldest"/>) separadas por <paramref name="deltaTime"/> y <paramref name="previousDeltaTime"/>.
        /// </summary>
        public static Vector3 Acceleration(Vector3 now, Vector3 before, Vector3 oldest, float deltaTime,
                                           float previousDeltaTime)
        {
            if (deltaTime <= 0f || previousDeltaTime <= 0f) return Vector3.zero;
            Vector3 velocity = (now - before) / deltaTime;
            Vector3 previousVelocity = (before - oldest) / previousDeltaTime;
            return (velocity - previousVelocity) / (0.5f * (deltaTime + previousDeltaTime));
        }

        /// <summary>
        /// Velocidad angular (rad/s, en mundo) de pasar de <paramref name="from"/> a <paramref name="to"/> en
        /// <paramref name="deltaTime"/> segundos, por el camino corto.
        /// </summary>
        public static Vector3 AngularVelocity(Quaternion from, Quaternion to, float deltaTime)
        {
            if (deltaTime <= 0f) return Vector3.zero;
            Quaternion delta = to * Quaternion.Inverse(from);
            if (delta.w < 0f) delta = new Quaternion(-delta.x, -delta.y, -delta.z, -delta.w);
            // Para giros pequeños, la parte vectorial es sen(θ/2)·eje; θ = 2·asen(|v|).
            var v = new Vector3(delta.x, delta.y, delta.z);
            float sine = v.magnitude;
            if (sine < 1e-7f) return Vector3.zero;
            float angle = 2f * Mathf.Asin(Mathf.Min(1f, sine));
            return v / sine * (angle / deltaTime);
        }

        /// <summary>
        /// Aceleración angular (rad/s², en mundo) por segunda diferencia de tres orientaciones separadas por
        /// <paramref name="deltaTime"/> y <paramref name="previousDeltaTime"/>.
        /// </summary>
        public static Vector3 AngularAcceleration(Quaternion current, Quaternion previous, Quaternion older,
                                                  float deltaTime, float previousDeltaTime)
        {
            if (deltaTime <= 0f || previousDeltaTime <= 0f) return Vector3.zero;
            Vector3 velocity = AngularVelocity(previous, current, deltaTime);
            Vector3 previousVelocity = AngularVelocity(older, previous, previousDeltaTime);
            return (velocity - previousVelocity) / (0.5f * (deltaTime + previousDeltaTime));
        }

        /// <summary>
        /// Dónde poner la mano o el pie: lo que pide el clip (<paramref name="animated"/>) llevado a lo largo de la
        /// normal hasta quedar a <paramref name="offset"/> de la superficie que pasa por <paramref name="point"/>.
        /// </summary>
        public static Vector3 OntoSurface(Vector3 animated, Vector3 point, Vector3 normal, float offset)
        {
            Vector3 n = normal.normalized;
            return animated - n * (Vector3.Dot(animated - point, n) - offset);
        }
    }
}
