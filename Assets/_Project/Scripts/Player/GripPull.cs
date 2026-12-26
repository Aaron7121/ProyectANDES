using UnityEngine;

namespace ANDES.Player
{
    /// <summary>Cuánto deja moverse lo que se agarra.</summary>
    public enum PullLevel : byte
    {
        /// <summary>Quieto o casi: se trepa normal.</summary>
        Calm,

        /// <summary>Se mueve: se trepa más despacio.</summary>
        Struggle,

        /// <summary>Un tirón: solo se aguanta.</summary>
        Hold,
    }

    /// <summary>Los números del tirón (salen de <see cref="ClimbTuning.Pull"/>).</summary>
    public struct GripPullSettings
    {
        /// <summary>m/s² del punto agarrado hasta los que se trepa normal, y a partir de los que solo se aguanta.</summary>
        public float Calm, Hold;

        /// <summary>Tope de lo que cuenta (m/s²): un tirón enorme no dura más que uno fuerte.</summary>
        public float Max;

        /// <summary>Segundos en que se pasa el esfuerzo tras un tirón.</summary>
        public float FadeSeconds;

        /// <summary>Parte de la velocidad de trepar que queda justo antes de tener que aguantar. 1: nada frena.</summary>
        public float MinSpeed;

        /// <summary>Segundos seguidos que se puede estar aguantando, y los que después se puede avanzar pase lo que pase.</summary>
        public float MaxHoldSeconds, RespiteSeconds;

        public readonly bool Enabled => MinSpeed < 1f;
    }

    /// <summary>
    /// El tirón de lo que se agarra (Joel, 25 dic 2026): cuánto acelera el punto donde están las manos, incluido lo que
    /// gira. Con él se trepa más despacio y, en los golpes, solo se aguanta: el terreno que se mueve cuesta. Sube al
    /// instante y baja poco a poco. Parte pura: sin red. El dueño lo usa para moverse y cada máquina para la pose.
    /// </summary>
    public struct GripPull
    {
        // Muestras a ritmo fijo: derivar dos veces frame a frame amplifica el ruido a FPS altos.
        const float SampleSeconds = 0.03f, ResetSeconds = 0.2f, SmoothSeconds = 0.04f;

        // Se deja de aguantar algo por debajo de donde se empezó, para no parpadear en el umbral.
        const float ExitFraction = 0.7f;

        Matrix4x4 older, previous;
        double lastTime;
        float previousDt, raw, held, respite;
        int samples;

        /// <summary>Aceleración del punto agarrado que aún se nota (m/s²).</summary>
        public float Load { get; private set; }

        public PullLevel Level { get; private set; }

        /// <summary>Otra superficie: las poses guardadas ya no sirven. El esfuerzo sigue apagándose.</summary>
        public void Forget() => samples = 0;

        /// <param name="now">Hora de la pose de <paramref name="frame"/>, en segundos.</param>
        /// <param name="local">El punto agarrado, en el espacio de <paramref name="frame"/>.</param>
        public void Step(double now, float deltaTime, in Matrix4x4 frame, Vector3 local, in GripPullSettings settings)
        {
            if (deltaTime <= 0f) return;
            Load *= Mathf.Exp(-deltaTime / Mathf.Max(0.01f, settings.FadeSeconds));

            float dt = (float)(now - lastTime);
            if (samples == 0 || dt < 0f || dt > ResetSeconds)
            {
                previous = frame;
                lastTime = now;
                samples = 1;
                raw = 0f;
            }
            else if (dt >= SampleSeconds)
            {
                if (samples >= 2)
                {
                    float acceleration = ClimberSwingMath.PointAcceleration(local, frame, previous, older, dt, previousDt).magnitude;
                    raw = Mathf.Lerp(Mathf.Min(acceleration, settings.Max), raw, Mathf.Exp(-dt / SmoothSeconds));
                    Load = Mathf.Max(Load, raw);
                }
                older = previous;
                previous = frame;
                previousDt = dt;
                lastTime = now;
                samples = 2;
            }

            respite = Mathf.Max(0f, respite - deltaTime);
            bool hold = respite <= 0f && Load >= settings.Hold * (Level == PullLevel.Hold ? ExitFraction : 1f);
            held = hold ? held + deltaTime : 0f;
            // Una pata que no para de moverse no puede dejar a nadie sin avanzar.
            if (held > settings.MaxHoldSeconds)
            {
                hold = false;
                held = 0f;
                respite = settings.RespiteSeconds;
            }
            Level = hold ? PullLevel.Hold : Load > settings.Calm ? PullLevel.Struggle : PullLevel.Calm;
        }

        /// <summary>Por cuánto se multiplica la velocidad de trepar: 1 en calma, 0 aguantando.</summary>
        public readonly float SpeedFactor(in GripPullSettings settings) =>
            !settings.Enabled ? 1f
            : Level == PullLevel.Hold ? 0f
            : Mathf.Lerp(1f, settings.MinSpeed, Mathf.InverseLerp(settings.Calm, settings.Hold, Load));
    }
}
