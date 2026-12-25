using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Lo que el Animator del escalador necesita en un frame (AR1.2, TDD 7.1): los parámetros de
    /// <c>Climber.controller</c> y lo que hace falta para calcularlos. Lo calcula <see cref="ClimberAnimationRules.Step"/>
    /// y lo aplica <see cref="ClimberAnimator"/>.
    /// </summary>
    public struct ClimberAnimationSignals
    {
        /// <summary>
        /// Velocidad en m/s respecto a la base, suavizada: en el plano de pie y en el aire; escalando, a lo largo de la
        /// pared. Elige reposo, caminar o correr, y colgar o trepar.
        /// </summary>
        public float Speed;

        /// <summary>
        /// Velocidad vertical en m/s respecto a la base, sin suavizar (+ hacia arriba). Al dejar el suelo distingue
        /// saltar (sube) de caer de un borde (no sube).
        /// </summary>
        public float VerticalSpeed;

        /// <summary>De pie: Caminar o Descansar.</summary>
        public bool Grounded;

        /// <summary>Agarrado a una superficie (Escalar).</summary>
        public bool Climbing;

        /// <summary>Colgado de la cuerda de un ancla (S4 · B5, issue #88): trepar por la cuerda, o su pose quieta.</summary>
        public bool OnRope;

        /// <summary>
        /// Multiplicador del ritmo: 1 hasta la velocidad del clip y en proporción por encima. Escalando lleva signo:
        /// negativo cuando baja, y el clip de trepar va hacia atrás. En la cuerda, el del clip de trepar por ella al subir,
        /// negativo al bajar y 0 colgado quieto.
        /// </summary>
        public float PlayRate;

        /// <summary>
        /// La mayor velocidad de caída del vuelo actual o del último (m/s, 0 o más). Se reinicia al dejar el suelo o la
        /// pared; equivale a la altura caída desde el punto más alto.
        /// </summary>
        public float FallSpeed;

        /// <summary>En el aire y ya cae más que en un salto: pose de caída.</summary>
        public bool Falling;

        /// <summary>La caída de este vuelo (o del último) llega a la que hace daño: aterrizaje duro.</summary>
        public bool HardLanding;

        /// <summary>Segundos que quedan de la señal de coronar.</summary>
        public float MantleTime;

        /// <summary>Acaba de coronar (dejó de escalar subiendo de golpe): final de la subida a la cornisa.</summary>
        public bool Mantling;

        /// <summary>Segundos que quedan de la señal de frenada.</summary>
        public float StopTime;

        /// <summary>Segundos seguidos a velocidad de esprintar. Se conserva un instante al frenar.</summary>
        public float RunSeconds;

        /// <summary>Segundos desde que dejó de ir a esa velocidad.</summary>
        public float SlowSeconds;

        /// <summary>Segundos seguidos sin avanzar, de pie.</summary>
        public float StillSeconds;

        /// <summary>Acaba de frenar: venía esprintando y ya no se mueve. Se apaga al volver a moverse.</summary>
        public bool Stopping;

        /// <summary>Metros que se adelanta el modelo hacia la pared (solo escalando).</summary>
        public float ModelForward;

        /// <summary>Quieto y de pie: lo que se muestra antes de la primera medida y tras un teletransporte.</summary>
        public static ClimberAnimationSignals Idle => new() { Grounded = true, PlayRate = 1f };
    }

    /// <summary>Los números con que <see cref="ClimberAnimationRules.Step"/> traduce el movimiento en señales.</summary>
    public struct ClimberAnimationSettings
    {
        public float SmoothingSeconds;
        public float RunClipSpeed;
        public float ClimbClipSpeed;
        public float MaxPlayRate;

        /// <summary>m/s de caída a partir de los cuales se muestra la pose de caída.</summary>
        public float FallingSpeed;

        /// <summary>m/s de caída a partir de los cuales el aterrizaje es duro.</summary>
        public float HardLandingSpeed;

        public float ClimbModelForward;
        public float ModelOffsetSeconds;
        public float MantleMinRise;
        public float MantleSignalSeconds;

        /// <summary>m/s que tiene que llevar para que pararse cuente como frenada.</summary>
        public float StopMinSpeed;

        /// <summary>Segundos que tiene que haber ido a esa velocidad.</summary>
        public float StopMinRunSeconds;

        /// <summary>Segundos quieto antes de dar la frenada por buena.</summary>
        public float StopConfirmSeconds;

        /// <summary>Lo que dura la señal de frenada. 0: no hay.</summary>
        public float StopSignalSeconds;

        /// <summary>Ritmo del clip de trepar por la cuerda subiendo a la velocidad de trepar, con el tope de ritmo.</summary>
        public float RopeClimbRate;

        /// <summary>Velocidad con la que se llega tras caer <paramref name="height"/> metros desde quieto.</summary>
        public static float SpeedAfterDrop(float gravity, float height) =>
            Mathf.Sqrt(2f * Mathf.Max(0f, gravity) * Mathf.Max(0f, height));

        /// <summary>
        /// Los números de los assets. Sin <paramref name="movement"/> no hay pose de caída ni aterrizaje duro; sin
        /// <paramref name="life"/>, no hay aterrizaje duro; sin <paramref name="climb"/>, el modelo no se acerca a la pared.
        /// </summary>
        public static ClimberAnimationSettings From(AnimationTuning animation, MovementTuning movement,
                                                    ClimbTuning climb, LifeTuning life) => new()
        {
            SmoothingSeconds = animation.speedSmoothingSeconds,
            RunClipSpeed = animation.runClipSpeed,
            ClimbClipSpeed = animation.climbClipSpeed,
            MaxPlayRate = animation.maxPlayRate,
            FallingSpeed = movement != null
                ? SpeedAfterDrop(movement.gravity, animation.fallingPoseDrop)
                : float.PositiveInfinity,
            HardLandingSpeed = movement != null && life != null
                ? SpeedAfterDrop(movement.gravity, life.safeFallHeight)
                : float.PositiveInfinity,
            ClimbModelForward = climb != null ? Mathf.Max(0f, climb.surfaceOffset - animation.climbClipWallDistance) : 0f,
            ModelOffsetSeconds = animation.climbOffsetSeconds,
            MantleMinRise = animation.mantleMinRise,
            MantleSignalSeconds = animation.mantleSignalSeconds,
            StopMinSpeed = animation.stopMinSpeed,
            StopMinRunSeconds = animation.stopMinRunSeconds,
            StopConfirmSeconds = animation.stopConfirmSeconds,
            StopSignalSeconds = animation.stopSignalSeconds,
            RopeClimbRate = climb != null
                ? Mathf.Min(climb.climbSpeed / Mathf.Max(0.01f, animation.ropeClimbClipSpeed), Mathf.Max(1f, animation.maxPlayRate))
                : 1f,
        };
    }

    /// <summary>
    /// Reglas puras de <see cref="ClimberAnimator"/>: sin Unity más allá de los vectores, para probarlas en EditMode.
    /// </summary>
    public static class ClimberAnimationRules
    {
        /// <summary>m/s por debajo de los cuales la raíz ya no avanza: lo que queda es ruido de medir.</summary>
        const float StillSpeed = 0.5f;

        /// <summary>Segundos que se recuerda la carrera al frenar: más de lo que tarda en pararse.</summary>
        const float RunMemorySeconds = 0.4f;

        /// <summary>De pie: Caminar y Descansar.</summary>
        public static bool IsGrounded(ClimberState state) => state is ClimberState.Walk or ClimberState.Rest;

        /// <summary>En el aire: Caer y el salto en la pared.</summary>
        public static bool IsAirborne(ClimberState state) => state is ClimberState.Fall or ClimberState.WallJump;

        /// <summary>1 hasta <paramref name="clipSpeed"/>; por encima, en proporción, hasta <paramref name="maxPlayRate"/>.</summary>
        public static float PlayRate(float speed, float clipSpeed, float maxPlayRate)
        {
            if (clipSpeed <= 0f || speed <= clipSpeed) return 1f;
            return Mathf.Min(speed / clipSpeed, Mathf.Max(1f, maxPlayRate));
        }

        /// <summary>
        /// Escalando, va hacia abajo si baja más de lo que se mueve de lado (más de 30° bajo la horizontal).
        /// </summary>
        public static bool IsDescending(Vector3 velocity) => velocity.y < -0.5f * velocity.magnitude;

        /// <summary>
        /// Avanza un frame. <paramref name="delta"/> es cuánto se movió la raíz respecto a su base, en ejes de mundo.
        /// Con <paramref name="measured"/> en falso (salto de pose: agarrarse, coronar, doblar una esquina) la velocidad
        /// no cambia, pero el salto sí cuenta para coronar. Con <paramref name="deltaTime"/> 0 devuelve lo anterior.
        /// <paramref name="ropeClimb"/>: colgado de la cuerda, +1 si sube por ella, −1 si baja y 0 si no (lo replica el
        /// dueño, porque la posición sola no distingue subir del vaivén).
        /// </summary>
        public static ClimberAnimationSignals Step(ClimberAnimationSignals previous, ClimberState state, Vector3 delta,
                                                   float deltaTime, in ClimberAnimationSettings settings,
                                                   bool measured = true, int ropeClimb = 0)
        {
            if (deltaTime <= 0f) return previous;

            ClimberAnimationSignals next = previous;
            bool climbing = state == ClimberState.Climb;
            bool onRope = state == ClimberState.Hang;
            bool grounded = IsGrounded(state);
            bool airborne = IsAirborne(state);
            bool wasAirborne = !previous.Grounded && !previous.Climbing && !previous.OnRope;
            Vector3 velocity = delta / deltaTime;

            if (measured)
            {
                float target = climbing ? velocity.magnitude : new Vector2(velocity.x, velocity.z).magnitude;
                float keep = Mathf.Exp(-deltaTime / Mathf.Max(0.001f, settings.SmoothingSeconds));
                next.Speed = target + (previous.Speed - target) * keep;
                next.VerticalSpeed = velocity.y;
            }

            // Caída: se mide desde que deja el suelo o la pared, y se guarda hasta el próximo despegue.
            if (airborne && !wasAirborne) next.FallSpeed = 0f;
            if (airborne && measured) next.FallSpeed = Mathf.Max(next.FallSpeed, -next.VerticalSpeed);
            if (onRope) next.FallSpeed = 0f; // la cuerda cortó la caída: al tocar suelo colgado no es un golpe
            next.Falling = airborne && next.FallSpeed >= settings.FallingSpeed;
            next.HardLanding = next.FallSpeed >= settings.HardLandingSpeed;

            // Coronar: deja de escalar y queda de pie más arriba, de golpe.
            next.MantleTime = previous.Climbing && grounded && delta.y >= settings.MantleMinRise
                ? settings.MantleSignalSeconds
                : Mathf.Max(0f, previous.MantleTime - deltaTime);
            next.Mantling = next.MantleTime > 0f;

            // Frenada: esprintó un rato, lo dejó hace un instante y ya lleva quieto lo justo para no ser un cambio de
            // sentido. Al darla se olvida la carrera: no se repite hasta volver a esprintar.
            next.StopTime = Mathf.Max(0f, previous.StopTime - deltaTime);
            if (!grounded) next.StopTime = next.RunSeconds = next.StillSeconds = 0f;
            else if (measured)
            {
                float speed = new Vector2(velocity.x, velocity.z).magnitude;
                next.SlowSeconds = speed >= settings.StopMinSpeed ? 0f : previous.SlowSeconds + deltaTime;
                if (next.SlowSeconds <= 0f) next.RunSeconds = previous.RunSeconds + deltaTime;
                else if (next.SlowSeconds > RunMemorySeconds) next.RunSeconds = 0f;

                next.StillSeconds = speed < StillSpeed ? previous.StillSeconds + deltaTime : 0f;
                if (next.StillSeconds <= 0f) next.StopTime = 0f;
                else if (next.StillSeconds >= settings.StopConfirmSeconds && next.RunSeconds > 0f &&
                         next.RunSeconds >= settings.StopMinRunSeconds)
                {
                    next.StopTime = settings.StopSignalSeconds;
                    next.RunSeconds = 0f;
                }
            }
            next.Stopping = next.StopTime > 0f;

            next.Grounded = grounded;
            next.Climbing = climbing;
            next.OnRope = onRope;
            if (onRope)
            {
                next.PlayRate = Mathf.Clamp(ropeClimb, -1, 1) * settings.RopeClimbRate;
            }
            else if (climbing)
            {
                bool down = measured ? IsDescending(velocity) : previous.Climbing && previous.PlayRate < 0f;
                next.PlayRate = (down ? -1f : 1f) * PlayRate(next.Speed, settings.ClimbClipSpeed, settings.MaxPlayRate);
            }
            else
            {
                next.PlayRate = PlayRate(next.Speed, settings.RunClipSpeed, settings.MaxPlayRate);
            }

            float forward = climbing ? settings.ClimbModelForward : 0f;
            float keepForward = Mathf.Exp(-deltaTime / Mathf.Max(0.001f, settings.ModelOffsetSeconds));
            next.ModelForward = forward + (previous.ModelForward - forward) * keepForward;
            return next;
        }
    }
}
