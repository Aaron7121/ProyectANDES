using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Balanceo del cuerpo colgado de las manos (ADR-009, capa 3), en el espacio de la raíz del escalador (X derecha,
    /// Y arriba, Z hacia la pared). Dos ángulos en radianes: <see cref="Pitch"/> separa los pies de la pared (nunca
    /// negativo: la pared no deja meterlos) y <see cref="Roll"/> los lleva de lado (positivo, a la derecha).
    /// </summary>
    public struct ClimberSwingState
    {
        public float Pitch, Roll;
        public float PitchSpeed, RollSpeed;

        public static ClimberSwingState Rest => default;
    }

    /// <summary>Los números del péndulo (salen de <see cref="ClimberVisualTuning.Swing"/>). Ángulos en radianes.</summary>
    public struct ClimberSwingSettings
    {
        public float Length;
        public float Inertia;
        public float BracedStiffness, FreeHangStiffness;
        public float BracedDamping, FreeHangDamping;
        public float BracedMaxPitch, BracedMaxRoll;
        public float FreeHangMaxPitch, FreeHangMaxRoll;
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

        /// <summary>Dirección de las manos al centro de masas con este balanceo, en el espacio de la raíz.</summary>
        public static Vector3 Body(float pitch, float roll)
        {
            float cp = Mathf.Cos(pitch), sp = Mathf.Sin(pitch), cr = Mathf.Cos(roll), sr = Mathf.Sin(roll);
            return new Vector3(cp * sr, -cp * cr, -sp);
        }

        /// <summary>
        /// Giro del balanceo en el espacio de la raíz: primero <paramref name="state"/>.Pitch alrededor de X (los pies
        /// salen de la pared), luego Roll alrededor de Z. Lleva <see cref="RestBody"/> a <see cref="Body"/>.
        /// </summary>
        public static Quaternion Rotation(in ClimberSwingState state) =>
            Quaternion.AngleAxis(state.Roll * Mathf.Rad2Deg, Vector3.forward) *
            Quaternion.AngleAxis(state.Pitch * Mathf.Rad2Deg, Vector3.right);

        /// <summary>
        /// Avanza el péndulo <paramref name="deltaTime"/> segundos. <paramref name="gravity"/> y
        /// <paramref name="acceleration"/> (la del punto de agarre) van en el espacio de la raíz. En braced
        /// (<paramref name="freeHang"/> 0) la pared y los pies sostienen el peso: solo la inercia aparta el cuerpo y un
        /// resorte lo devuelve a la pose del clip. En free hang (1) también tira la gravedad, así que bajo un techo el
        /// cuerpo cuelga. Entre ambos, mezcla.
        /// </summary>
        public static ClimberSwingState Step(ClimberSwingState state, Vector3 gravity, Vector3 acceleration,
                                             float freeHang, in ClimberSwingSettings settings, float deltaTime)
        {
            if (deltaTime <= 0f) return state;
            float w = Mathf.Clamp01(freeHang);
            float length = Mathf.Max(0.01f, settings.Length);
            Vector3 force = w * gravity - settings.Inertia * acceleration;
            float stiffness = Mathf.Lerp(settings.BracedStiffness, settings.FreeHangStiffness, w);
            float damping = Mathf.Lerp(settings.BracedDamping, settings.FreeHangDamping, w);
            float maxPitch = Mathf.Lerp(settings.BracedMaxPitch, settings.FreeHangMaxPitch, w);
            float maxRoll = Mathf.Lerp(settings.BracedMaxRoll, settings.FreeHangMaxRoll, w);

            int steps = Mathf.Clamp(Mathf.CeilToInt(deltaTime / Mathf.Max(0.001f, settings.MaxStep)), 1, 64);
            float h = deltaTime / steps;
            for (int i = 0; i < steps; i++)
            {
                float cp = Mathf.Cos(state.Pitch), sp = Mathf.Sin(state.Pitch);
                float cr = Mathf.Cos(state.Roll), sr = Mathf.Sin(state.Roll);
                // Cuánto mueve cada ángulo el centro de masas: la fuerza a lo largo de esa dirección lo empuja.
                var alongPitch = new Vector3(-sp * sr, sp * cr, -cp);
                var alongRoll = new Vector3(cp * cr, cp * sr, 0f);

                float pitchAcceleration = Vector3.Dot(force, alongPitch) / length - stiffness * state.Pitch -
                                          damping * state.PitchSpeed;
                float rollAcceleration = Vector3.Dot(force, alongRoll) / length - stiffness * state.Roll -
                                         damping * state.RollSpeed;

                // Euler semiimplícito: estable con la rigidez de braced y pasos de 1/120 s.
                state.PitchSpeed += pitchAcceleration * h;
                state.RollSpeed += rollAcceleration * h;
                state.Pitch += state.PitchSpeed * h;
                state.Roll += state.RollSpeed * h;
                Limit(ref state, maxPitch, maxRoll);
            }
            return state;
        }

        /// <summary>
        /// Topes: los pies no entran en la pared (Pitch ≥ 0) ni pasan de los máximos. En el tope se pierde la velocidad
        /// que empuja hacia fuera, sin rebote.
        /// </summary>
        static void Limit(ref ClimberSwingState state, float maxPitch, float maxRoll)
        {
            if (state.Pitch < 0f)
            {
                state.Pitch = 0f;
                if (state.PitchSpeed < 0f) state.PitchSpeed = 0f;
            }
            else if (state.Pitch > maxPitch)
            {
                state.Pitch = maxPitch;
                if (state.PitchSpeed > 0f) state.PitchSpeed = 0f;
            }

            if (state.Roll > maxRoll)
            {
                state.Roll = maxRoll;
                if (state.RollSpeed > 0f) state.RollSpeed = 0f;
            }
            else if (state.Roll < -maxRoll)
            {
                state.Roll = -maxRoll;
                if (state.RollSpeed < 0f) state.RollSpeed = 0f;
            }
        }

        /// <summary>Sin escalar: el balanceo vuelve a cero en unos <paramref name="seconds"/>, sin salto.</summary>
        public static ClimberSwingState Relax(ClimberSwingState state, float seconds, float deltaTime)
        {
            if (deltaTime <= 0f) return state;
            float keep = Mathf.Exp(-deltaTime / Mathf.Max(0.001f, seconds));
            state.Pitch *= keep;
            state.Roll *= keep;
            state.PitchSpeed = 0f;
            state.RollSpeed = 0f;
            return state;
        }

        /// <summary>
        /// Avanza braced ↔ free hang. Cuelga en free hang si los pies no tienen pared, si es un techo o si el punto de
        /// agarre acelera más de la entrada; de esto último sale cuando la aceleración lleva
        /// <see cref="ClimberHangSettings.HoldSeconds"/> por debajo de la salida. La mezcla sigue en
        /// <see cref="ClimberHangSettings.BlendSeconds"/>.
        /// </summary>
        public static ClimberHangState StepHang(ClimberHangState state, float acceleration, bool feetOnWall,
                                                bool ceiling, in ClimberHangSettings settings, float deltaTime)
        {
            if (deltaTime <= 0f) return state;
            bool shaken = acceleration >= settings.EnterAcceleration ||
                          (state.Hold > 0f && acceleration >= settings.ExitAcceleration);
            state.Hold = shaken ? Mathf.Max(settings.HoldSeconds, 1e-4f) : Mathf.Max(0f, state.Hold - deltaTime);
            state.FreeHang = !feetOnWall || ceiling || state.Hold > 0f;
            state.Blend = Mathf.MoveTowards(state.Blend, state.FreeHang ? 1f : 0f,
                                            deltaTime / Mathf.Max(0.001f, settings.BlendSeconds));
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
            if (deltaTime <= 0f || previousDeltaTime <= 0f) return Vector3.zero;
            Vector3 now = current.MultiplyPoint3x4(local);
            Vector3 before = previous.MultiplyPoint3x4(local);
            Vector3 oldest = older.MultiplyPoint3x4(local);
            Vector3 velocity = (now - before) / deltaTime;
            Vector3 previousVelocity = (before - oldest) / previousDeltaTime;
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
