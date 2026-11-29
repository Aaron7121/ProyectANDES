using System;
using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// La cuerda de un ancla en el motor del dueño (S4 · B5, issue #88; GDD 4.2 y 4.6; ADR-002 y ADR-023). El ancla la lleva el
    /// anfitrión y la dibuja el módulo Rope; aquí solo está lo que le hace al movimiento, porque el dueño mueve a su
    /// escalador: Rope le dice dónde está el ancla y cuánto mide la cuerda (<see cref="SetTether"/>) y el motor la cumple.
    /// <list type="bullet">
    /// <item>Atado, trepa y camina libre dentro del largo de la cuerda; un paso que lo alejaría más no se da.</item>
    /// <item>Si cae (soltarse, agotarse, salir de un borde, salir lanzado en la Sacudida), la cuerda se tensa al llegar a
    /// su largo y queda colgado (<see cref="ClimberState.Hang"/>), sin herida: la caída se cancela como al agarrarse.</item>
    /// <item>Colgado no gasta aliento y lo recupera a <see cref="ClimbTuning.ropeHangRecoveryPerSecond"/>. Manteniendo
    /// arriba sube por la cuerda a la velocidad y el costo de trepar, sin pulsación repetida (GDD 8). Con el agarre se
    /// agarra a lo que tenga delante.</item>
    /// <item>Sin cuerda (se soltó o el ancla se agotó) cae desde donde esté, con la herida normal de la altura.</item>
    /// </list>
    /// </summary>
    public partial class ClimberMotor
    {
        bool tethered;
        bool tetherOnWorld;          // el ancla está en mundo, sin superficie en red
        IClimbSurface tetherSurface; // la parte en que está clavada el ancla
        Vector3 tetherLocal;         // el ancla, en el espacio de esa parte (o en mundo)
        float tetherLength;
        float hangLength;            // cuerda que queda colgado: baja al subir por ella

        /// <summary>El dueño está atado a un ancla.</summary>
        public bool IsTethered => tethered && RopeHolds();

        /// <summary>La parte en que está clavada el ancla, si está atado y se puede usar; si no, null.</summary>
        public IClimbSurface TetherSurface => IsTethered && !tetherOnWorld ? tetherSurface : null;

        /// <summary>El ancla en mundo, con la pose de este frame. Solo tiene sentido si <see cref="IsTethered"/>.</summary>
        public Vector3 TetherPoint =>
            !tetherOnWorld && tetherSurface.IsUsable() ? tetherSurface.Frame.TransformPoint(tetherLocal) : tetherLocal;

        /// <summary>Largo de la cuerda a la que está atado.</summary>
        public float TetherLength => tetherLength;

        /// <summary>Colgado, la cuerda que queda entre el ancla y el pecho; si no cuelga, 0.</summary>
        public float HangLength => State == ClimberState.Hang ? hangLength : 0f;

        /// <summary>Donde se ata la cuerda al escalador: el pecho, a la altura del agarre.</summary>
        public Vector3 RopeChest => transform.position + transform.up * (climbTuning != null ? climbTuning.gripHeight : 1f);

        /// <summary>
        /// La cuerda se tensó y lo dejó colgado este frame: el evento de tensión que Rope replica a los demás (CLAUDE.md:
        /// de la cuerda solo viajan los extremos y la tensión).
        /// </summary>
        public event Action RopeCaught;

        /// <summary>
        /// Solo el dueño: lo ata a un ancla en <paramref name="localPoint"/> de <paramref name="surface"/> (o en mundo si
        /// es null) con una cuerda de <paramref name="length"/> metros.
        /// </summary>
        public void SetTether(IClimbSurface surface, Vector3 localPoint, float length)
        {
            tethered = true;
            tetherOnWorld = surface == null;
            tetherSurface = surface;
            tetherLocal = localPoint;
            tetherLength = Mathf.Max(0.5f, length);
            hangLength = Mathf.Min(hangLength > 0f ? hangLength : tetherLength, tetherLength);
        }

        /// <summary>Solo el dueño: lo desata. Si colgaba, cae en el frame siguiente.</summary>
        public void ClearTether() => tethered = false;

        void ForgetTether()
        {
            tethered = false;
            tetherSurface = null;
            hangLength = 0f;
        }

        // La parte del ancla sigue ahí. Si la despawnean, la cuerda ya no sujeta.
        bool RopeHolds() => tetherOnWorld || tetherSurface.IsUsable();

        // Después del movimiento normal de este frame (de pie, cayendo o en un salto en la pared).
        void KeepOnRope(float now)
        {
            if (!IsTethered) return;
            Vector3 offset = RopeChest - TetherPoint;
            float distance = offset.magnitude;
            if (distance <= tetherLength || distance < 1e-4f) return;
            Vector3 outward = offset / distance;
            switch (State)
            {
                case ClimberState.Fall:
                    EnterHang(outward, distance);
                    break;

                case ClimberState.Walk:
                case ClimberState.Rest:
                    // La cuerda tira: de pie no se aleja más del ancla sin soltarse.
                    MoveOnRope(-outward * (distance - tetherLength));
                    RemoveOutward(outward);
                    break;

                case ClimberState.WallJump:
                    // La cuerda corta el salto: cae y, en el frame siguiente, se queda colgado.
                    flightEnded = true;
                    flightLanded = false;
                    break;
            }
        }

        // Trepar atado: el paso que lo alejaría del ancla más que la cuerda no se da.
        void TickClimbOnRope(float dt)
        {
            if (!IsTethered)
            {
                TickClimb(dt);
                return;
            }
            ClimbAnchor before = anchor;
            ClimbExit exitBefore = climbExit;
            float twistBefore = moveTwist;
            TickClimb(dt);
            if (!before.IsValid) return;

            Vector3 pivot = TetherPoint;
            float after = Vector3.Distance(RopeChest, pivot);
            if (after <= tetherLength) return;
            Vector3 chestBefore = before.WorldPosition + before.WorldRotation * Vector3.up * climbTuning.gripHeight;
            if (after <= Vector3.Distance(chestBefore, pivot)) return; // ya estaba lejos y se acerca: lo deja

            anchor = before;
            climbExit = exitBefore;
            moveTwist = twistBefore;
            transform.SetPositionAndRotation(before.WorldPosition, before.WorldRotation);
            velocity = Vector3.zero;
        }

        void EnterHang(Vector3 outward, float distance)
        {
            hangLength = tetherLength;
            MoveOnRope(-outward * (distance - tetherLength)); // al largo de la cuerda
            RemoveOutward(outward);
            airSprint = false;
            airLaunchSpeed = 0f;
            airCarry = Vector3.zero;
            SetState(ClimberState.Hang);
            RopeCaught?.Invoke();
        }

        // Colgado: péndulo bajo el ancla, con las colisiones del CharacterController.
        void TickHang(float dt, float now)
        {
            if (!IsTethered)
            {
                ChangeState(ClimberState.Fall, false, false, false, now); // sin herida hasta aquí; desde aquí, la normal
                return;
            }
            if (TryFindGrip(now))
            {
                ChangeState(ClimberState.Climb, false, false, false, now);
                return;
            }

            ClimbTuning t = climbTuning;
            bool up = input.Move.y >= t.ropeClimbInput && breath.CanExert && hangLength > t.ropeTopLength;
            if (up)
            {
                hangLength = Mathf.Max(t.ropeTopLength, hangLength - t.climbSpeed * dt);
                breath.Tick(BreathUse.Climb, dt);
            }
            else
            {
                breath.RecoverAt(t.ropeHangRecoveryPerSecond, dt);
            }
            hangLength = Mathf.Min(hangLength, tetherLength);

            velocity.y = Mathf.Max(velocity.y - tuning.gravity * dt, -tuning.maxFallSpeed);
            velocity *= Mathf.Exp(-t.ropeSwingDamping * dt);
            Vector3 carry = baseCarry; // lo que movió el ancla la parte en que cuelga (FollowBase)
            baseCarry = Vector3.zero;

            Vector3 pivot = TetherPoint;
            Vector3 chest = RopeChest;
            Vector3 target = chest + carry + velocity * dt;
            Vector3 radial = target - pivot;
            float reach = radial.magnitude;
            if (reach > hangLength && reach > 1e-4f) target = pivot + radial * (hangLength / reach);

            Vector3 before = transform.position;
            MoveOnRope(target - chest);
            velocity = (transform.position - before - carry) / dt;
            Vector3 rope = RopeChest - pivot;
            float length = rope.magnitude;
            if (length > 1e-4f) RemoveOutward(rope / length);

            Vector3 toward = Vector3.ProjectOnPlane(pivot - transform.position, Vector3.up);
            if (toward.sqrMagnitude > 1e-4f)
                transform.rotation = Quaternion.Slerp(transform.rotation, Upright(toward), 1f - Mathf.Exp(-8f * dt));

            // Con los pies en algo y la cuerda floja, está de pie.
            if (body.isGrounded && velocity.y <= 0f && length < hangLength - 0.1f)
                ChangeState(ClimberState.Walk, false, false, false, now);
        }

        CollisionFlags MoveOnRope(Vector3 delta)
        {
            // Lo rellena OnControllerColliderHit durante Move, como en MoveBody.
            onWalkableGround = false;
            steepGround = false;
            groundSurface = null;
            return body.enabled ? body.Move(delta) : CollisionFlags.None;
        }

        void RemoveOutward(Vector3 outward)
        {
            float away = Vector3.Dot(velocity, outward);
            if (away > 0f) velocity -= outward * away;
        }
    }
}
