using ANDES.Colossus;
using ANDES.Player;
using UnityEngine;

namespace ANDES.Bench
{
    /// <summary>
    /// Bot del banco de medición (S2-2, issue #55): mueve al escalador propio con un patrón fijo para que una corrida de
    /// 4 jugadores sea repetible sin 4 personas. Herramienta, no mecánica (aceptado por Joel el 12 nov 2026). Sustituye a
    /// la entrada del jugador con <see cref="ClimberInput.Source"/> y juega con las mismas reglas que una persona:
    /// gasta aliento, se suelta antes de agotarse y descansa.
    /// <para>Trabaja en el espacio local de la pared de práctica que va sobre la superficie móvil (cara en z = 0 mirando a
    /// -Z, pivote en la base): llega a ella teletransportándose delante, con el pecho a 0,45 m de la cara, y se agarra.
    /// El teletransporte cuenta como tal para los demás y la sonda no lo mide.</para>
    /// <para>Se ejecuta antes que el motor (orden -500) y después de la superficie (-1000).</para>
    /// </summary>
    [DefaultExecutionOrder(-500)]
    public class BenchBot : MonoBehaviour, IClimberInputSource
    {
        // Geometría del recorrido, en metros y en el espacio de la pared. Herramienta de medición, no ajuste de juego.
        const float SlotSpacing = 0.9f;     // separación lateral entre los 4 bots en el tramo vertical (4 m de ancho)
        const float ChestToFace = 0.45f;    // dentro del alcance del agarre (0,8 m + radio) aunque la pared se incline 30°
        const float ApproachChestHeight = 2.7f;
        const float LowHeight = 1.2f;       // pies; por debajo de 5 m de caída segura en todo el recorrido
        const float HighHeight = 3.0f;
        const float HangHeight = 1.5f;
        const float RectangleHalfWidth = 0.5f;
        const float WaypointReach = 0.15f;
        const float WalkDistanceFromFace = 1.8f;
        const float WalkHalfWidth = 2f;
        const float WalkInput = 0.3f;       // 1,35 m/s con caminar a 4,5 m/s

        // Aliento: se suelta por debajo de Low y vuelve cuando se recupera hasta Full.
        const float BreathLow = 0.3f;
        const float BreathFull = 0.95f;
        const float ApproachTimeout = 2f;
        const float DetachedTimeout = 2.5f;
        const float JumpTapSeconds = 0.08f; // por debajo del toque de 0,2 s: salto corto

        enum Phase { Approach, Act, Recover }

        public Vector2 Move { get; private set; }
        public bool JumpHeld { get; private set; }
        public bool JumpPressedThisFrame { get; private set; }
        public bool GrabHeld { get; private set; }
        public bool GrabPressedThisFrame { get; private set; }
        public bool SprintHeld => false;
        public bool SprintPressedThisFrame => false;

        /// <summary>Patrón que sigue este bot.</summary>
        public BotPattern Pattern { get; private set; }

        ClimberInput input;
        ClimberMotor motor;
        Transform wall;
        float laneX;       // x de su carril en el espacio de la pared
        Phase phase;
        float phaseStarted;
        float detachedSince = -1f;
        int waypoint;
        float jumpReleaseAt = -1f;
        bool jumpGoingUp = true;

        /// <summary>
        /// Elige el patrón (<see cref="BotPattern.Mix"/> se resuelve con <paramref name="slot"/>), toma la entrada del
        /// escalador y busca la pared de práctica dentro de <paramref name="body"/>.
        /// </summary>
        public void Configure(BotPattern pattern, int slot, MovingBody body)
        {
            input = GetComponent<ClimberInput>();
            motor = GetComponent<ClimberMotor>();
            Pattern = Resolve(pattern, slot);
            input.Source = this;

            float centerX = 0f;
            wall = body != null ? body.transform : null;
            if (body != null)
            {
                foreach (MonoBehaviour candidate in body.GetComponentsInChildren<MonoBehaviour>(true))
                {
                    if (candidate is not IClimbSurface) continue;
                    Transform section = candidate.transform.Find("Tramo vertical");
                    if (section == null) continue;
                    wall = candidate.transform;
                    centerX = section.localPosition.x;
                    break;
                }
            }
            if (wall == null) Debug.LogWarning("[Banco] El bot no encontró la superficie móvil: se queda quieto.", this);
            laneX = centerX + (slot % 4 - 1.5f) * SlotSpacing;
            StartApproach();
        }

        /// <summary>Mezcla: anfitrión colgado, luego trepar, saltar y caminar.</summary>
        public static BotPattern Resolve(BotPattern pattern, int slot)
        {
            if (pattern != BotPattern.Mix) return pattern;
            return (slot % 4) switch
            {
                0 => BotPattern.Hang,
                1 => BotPattern.Climb,
                2 => BotPattern.Jump,
                _ => BotPattern.Walk,
            };
        }

        void OnDestroy()
        {
            if (input != null && ReferenceEquals(input.Source, this)) input.Source = null;
        }

        void Update()
        {
            bool wasJumpHeld = JumpHeld;
            bool wasGrabHeld = GrabHeld;
            Move = Vector2.zero;
            JumpHeld = false;
            if (motor == null || wall == null || motor.Tuning == null) return;

            float now = Time.time;
            bool attached = ClimberTransitions.IsAttached(motor.State);
            detachedSince = attached ? -1f : detachedSince < 0f ? now : detachedSince;

            switch (phase)
            {
                case Phase.Approach: TickApproach(now, attached); break;
                case Phase.Act: TickAct(now, attached); break;
                case Phase.Recover: TickRecover(now); break;
            }

            JumpPressedThisFrame = JumpHeld && !wasJumpHeld;
            GrabPressedThisFrame = GrabHeld && !wasGrabHeld;
        }

        // ---------------------------------------------------------------------------------------------------------------

        void StartApproach()
        {
            phase = Phase.Approach;
            phaseStarted = Time.time;
            waypoint = 0;
            jumpGoingUp = true;
            jumpReleaseAt = -1f;
            if (wall == null || motor == null) return;

            Vector3 facing = Vector3.ProjectOnPlane(wall.forward, Vector3.up);
            if (facing.sqrMagnitude < 1e-4f) facing = Vector3.ProjectOnPlane(wall.up, Vector3.up);
            Vector3 feet;
            if (Pattern == BotPattern.Walk)
            {
                feet = wall.TransformPoint(new Vector3(laneX, 0.1f, -WalkDistanceFromFace)) + Vector3.up * 0.1f;
                GrabHeld = false;
            }
            else
            {
                Vector3 chest = wall.TransformPoint(new Vector3(laneX, ApproachChestHeight, -ChestToFace));
                float gripHeight = motor.ClimbTuning != null ? motor.ClimbTuning.gripHeight : 1.2f;
                feet = chest - Vector3.up * gripHeight;
                GrabHeld = true;
            }
            transform.rotation = Quaternion.LookRotation(facing.normalized, Vector3.up); // Teleport conserva el frente
            motor.Teleport(feet);
        }

        void TickApproach(float now, bool attached)
        {
            if (Pattern == BotPattern.Walk)
            {
                if (motor.State is ClimberState.Walk or ClimberState.Rest) StartAct(now);
                else if (now - phaseStarted > ApproachTimeout) StartApproach();
                return;
            }

            GrabHeld = true;
            if (attached) StartAct(now);
            else if (now - phaseStarted > ApproachTimeout) StartApproach();
        }

        void StartAct(float now)
        {
            phase = Phase.Act;
            phaseStarted = now;
        }

        void TickAct(float now, bool attached)
        {
            if (Pattern == BotPattern.Walk)
            {
                TickWalk(now);
                return;
            }

            GrabHeld = true;
            if (!attached)
            {
                // Salió de la pared sin quererlo (salto fallido, caída): vuelve a empezar.
                if (detachedSince >= 0f && now - detachedSince > DetachedTimeout) StartApproach();
                return;
            }
            if (motor.State == ClimberState.Climb && motor.Breath.Normalized < BreathLow)
            {
                phase = Phase.Recover;
                phaseStarted = now;
                GrabHeld = false;
                return;
            }

            Vector3 local = wall.InverseTransformPoint(transform.position);
            switch (Pattern)
            {
                case BotPattern.Hang:
                    Move = local.y < HangHeight ? Vector2.up : Vector2.zero;
                    break;
                case BotPattern.Climb:
                    Move = Steer(local, Rectangle(waypoint));
                    if (Reached(local, Rectangle(waypoint))) waypoint = (waypoint + 1) % 4;
                    break;
                case BotPattern.Jump:
                    TickJump(now, local);
                    break;
            }
        }

        // Sube con un salto corto hacia arriba desde abajo y vuelve a bajar trepando.
        void TickJump(float now, Vector3 local)
        {
            if (motor.State == ClimberState.WallJump) return; // en vuelo
            if (jumpReleaseAt >= 0f)
            {
                Move = Vector2.up;                       // la carga apunta con el stick
                JumpHeld = now < jumpReleaseAt;
                if (!JumpHeld) jumpReleaseAt = -1f;
                return;
            }

            if (jumpGoingUp)
            {
                if (local.y < LowHeight) { Move = Vector2.up; return; }
                jumpReleaseAt = now + JumpTapSeconds;
                JumpHeld = true;
                Move = Vector2.up;
                jumpGoingUp = false;
                return;
            }

            if (local.y > LowHeight) Move = Vector2.down;
            else jumpGoingUp = true;
        }

        // Camina de un lado a otro de la losa, delante de la pared, hacia puntos fijos en el espacio de la pared: aunque
        // la plataforma gire, el bot no se sale.
        void TickWalk(float now)
        {
            GrabHeld = false;
            Vector3 local = wall.InverseTransformPoint(transform.position);
            bool lost = local.y < -2f || Mathf.Abs(local.z + WalkDistanceFromFace) > 3f ||
                        Mathf.Abs(local.x - laneX) > WalkHalfWidth + 3f;
            if (lost || (motor.State == ClimberState.Fall && detachedSince >= 0f && now - detachedSince > DetachedTimeout))
            {
                StartApproach();
                return;
            }

            var target = new Vector3(laneX + (waypoint == 0 ? -WalkHalfWidth : WalkHalfWidth), local.y,
                                     -WalkDistanceFromFace);
            if (Mathf.Abs(local.x - target.x) < 0.3f) waypoint = 1 - waypoint;
            Vector3 toTarget = Vector3.ProjectOnPlane(wall.TransformPoint(target) - transform.position, Vector3.up);
            Move = ToCameraInput(toTarget.normalized) * WalkInput;
        }

        void TickRecover(float now)
        {
            GrabHeld = false;
            bool standing = motor.State is ClimberState.Walk or ClimberState.Rest;
            if (standing && motor.Breath.Normalized >= BreathFull && !motor.Breath.Exhausted) StartApproach();
            else if (now - phaseStarted > 15f) StartApproach(); // por si quedó atascado en el aire o fuera
        }

        // ---------------------------------------------------------------------------------------------------------------

        Vector3 Rectangle(int index) => index switch
        {
            0 => new Vector3(laneX - RectangleHalfWidth, HighHeight, 0f),
            1 => new Vector3(laneX + RectangleHalfWidth, HighHeight, 0f),
            2 => new Vector3(laneX + RectangleHalfWidth, LowHeight, 0f),
            _ => new Vector3(laneX - RectangleHalfWidth, LowHeight, 0f),
        };

        static bool Reached(Vector3 local, Vector3 target) =>
            new Vector2(local.x - target.x, local.y - target.y).magnitude < WaypointReach;

        // Escalando, el stick es (derecha, arriba) del escalador, que mira a la pared (+Z de la pared): derecha = +X.
        static Vector2 Steer(Vector3 local, Vector3 target)
        {
            var delta = new Vector2(target.x - local.x, target.y - local.y);
            return delta.sqrMagnitude < 1e-6f ? Vector2.zero : delta.normalized;
        }

        // Inversa de la dirección de marcha del motor: el stick va relativo a la cámara (o a los ejes del mundo sin ella).
        static Vector2 ToCameraInput(Vector3 worldDirection)
        {
            Transform view = Camera.main != null ? Camera.main.transform : null;
            Vector3 forward = view != null ? Vector3.ProjectOnPlane(view.forward, Vector3.up) : Vector3.forward;
            if (forward.sqrMagnitude < 1e-4f) forward = Vector3.forward;
            forward.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            return new Vector2(Vector3.Dot(worldDirection, right), Vector3.Dot(worldDirection, forward));
        }
    }
}
