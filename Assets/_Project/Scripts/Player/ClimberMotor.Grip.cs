using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Agarrarse a algo que se mueve (Joel, 25 dic 2026). El tirón (<see cref="GripPull"/>) frena la escalada y en los
    /// golpes solo deja aguantar; en el respiro entre dos latigazos de la Sacudida se gana una brazada. A veces un tirón
    /// fuerte suelta una mano: el cuerpo baja un poco de verdad y se vuelve a agarrar, sin poder caerse por eso.
    /// Con <see cref="ClimbTuning.pullMinSpeed"/> 1 y <see cref="ClimbTuning.gripSlipDistance"/> 0, como antes.
    /// </summary>
    public partial class ClimberMotor
    {
        GripPull pull;
        IClimbSurface pullSurface;
        bool strongPull;       // el tirón ya pasaba del umbral de soltar una mano
        float gripSlipReadyAt;
        float gripSlipTime;
        int gripSlip;

        /// <summary>El tirón de lo que agarra. Solo en el dueño.</summary>
        public GripPull Pull => pull;

        /// <summary>
        /// Se le está soltando una mano y baja: +1 la derecha, −1 la izquierda, 0 nada. Solo en el dueño; a los demás les
        /// llega con la pose (<see cref="ClimberSync.GripSlip"/>).
        /// </summary>
        public int GripSlip => State == ClimberState.Climb ? gripSlip : 0;

        void TickPull(float dt, float now)
        {
            ClimbTuning t = climbTuning;
            GripPullSettings settings = t.Pull;
            if (State != ClimberState.Climb || !settings.Enabled || !anchor.IsValid)
            {
                pull = default;
                pullSurface = null;
                strongPull = false;
                gripSlip = 0;
                return;
            }

            if (pullSurface != anchor.Surface) pull.Forget();
            pullSurface = anchor.Surface;
            Transform frame = pullSurface.Frame;
            Vector3 hands = anchor.WorldPosition + anchor.WorldRotation * Vector3.up * t.gripHeight;
            pull.Step(Time.timeAsDouble, dt, frame.localToWorldMatrix, frame.InverseTransformPoint(hands), settings);

            if (gripSlip != 0)
            {
                gripSlipTime += dt;
                if (gripSlipTime >= t.gripSlipSeconds) gripSlip = 0;
            }
            bool strong = (bracing || pull.Level == PullLevel.Hold) && pull.Load >= t.gripSlipPull;
            if (strong && !strongPull && gripSlip == 0 && t.gripSlipDistance > 0f && now >= gripSlipReadyAt &&
                now >= climbHeldUntil && !charge.Charging && !backReleased && Random.value < t.gripSlipChance)
            {
                gripSlip = Random.value < 0.5f ? 1 : -1;
                gripSlipTime = 0f;
                gripSlipReadyAt = now + t.gripSlipCooldown;
                climbHeldUntil = now + t.gripSlipHoldSeconds;
            }
            strongPull = strong;
        }

        // Velocidad de trepar respecto a la normal, con el terreno moviéndose.
        float PullSpeed =>
            baseShake == SurfaceShake.Lull ? climbTuning.lullClimbFactor : pull.SpeedFactor(climbTuning.Pull);

        // Baja por la cara agarrada mientras la mano se suelta. Solo si sigue habiendo dónde agarrarse: en un borde, en
        // una zona lisa o con el suelo debajo se queda donde está.
        void TickGripSlip(float dt)
        {
            ClimbTuning t = climbTuning;
            float seconds = Mathf.Max(0.05f, t.gripSlipSeconds);
            float distance = t.gripSlipDistance * (Mathf.SmoothStep(0f, 1f, gripSlipTime / seconds) -
                                                   Mathf.SmoothStep(0f, 1f, (gripSlipTime - dt) / seconds));
            if (distance <= 0f) return;

            Quaternion rotation = anchor.WorldRotation;
            Vector3 normal = rotation * Vector3.back, bodyUp = rotation * Vector3.up;
            Vector3 down = Vector3.ProjectOnPlane(Vector3.down, normal);
            down = down.sqrMagnitude > 0.05f ? down.normalized : -bodyUp;
            Vector3 position = anchor.WorldPosition, step = down * distance;
            Vector3 chest = position + bodyUp * t.gripHeight;
            if (ClimbFrame.IsSteep(normal, body.slopeLimit) && TryFindGroundBelow(position + step, distance, out _)) return;
            if (ClimbProbe.TrySphereCast(chest, down, t.grabProbeRadius, distance, t.surfaceLayers, transform, out _)) return;
            if (!ClimbProbe.TryFollowSurface(chest + step, -normal, t.grabReach, t.surfaceLayers, transform,
                                             out ClimbContact next) || next.Surface != anchor.Surface) return;
            MoveGripTo(next, normal, bodyUp, Quaternion.AngleAxis(moveTwist, normal) * bodyUp);
        }
    }
}
