using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Aguantar un tirón (Joel, 25 dic 2026), como Wander en Shadow of the Colossus: al péndulo del cuerpo se le suma un
    /// muelle en los brazos. El golpe aleja el cuerpo de las manos hasta casi estirar los brazos y lo devuelve de golpe;
    /// las manos no se despegan. Antes del golpe se encoge y se pega; a veces se le suelta una mano. Cada máquina lo
    /// calcula de lo que ya ve. Con <see cref="ClimberVisualTuning.armStretch"/> 0 no hace nada (el cuy).
    /// </summary>
    public partial class ClimberVisual
    {
        GripPull seenPull;          // el de esta copia; el dueño usa el del motor
        Transform seenPullFrame;
        bool holding;               // ahora mismo solo puede aguantar
        float holdWeight, braceWeight, proneWeight, looseWeight;
        float coilWeight;           // encogido cargando un salto: tampoco se le despegan las manos
        Vector3 stretch, stretchSpeed; // cuánto se aleja el cuerpo de las manos, en el espacio de la raíz
        int shownSlip;
        bool hasGripParameters;

        const float HoldInSeconds = 0.08f, HoldOutSeconds = 0.25f, BraceSeconds = 0.12f, ProneSeconds = 0.2f,
            LooseSeconds = 0.12f;
        const float ProneFrom = 0.35f, ProneTo = 0.75f; // vertical de la normal: de pared inclinada a suelo
        const float StretchIntoWall = 0.03f, StretchUp = 0.1f;
        const float ProneDrift = 0.12f; // metros que un apoyo puede quedar lejos del clip tumbado

        const float RegripFraction = 0.68f; // punto del clip en que las dos manos ya agarran

        /// <summary>Se está viendo cómo se le suelta una mano, hasta que se vuelve a agarrar.</summary>
        bool LosingHand
        {
            get
            {
                if (!hasGripParameters) return false;
                if (shownSlip != 0) return true;
                if (animator == null || !animator.isActiveAndEnabled || !ClimberAnimator.Shows(animator, GripSlipState)) return false;
                AnimatorStateInfo info = animator.IsInTransition(0) ? animator.GetNextAnimatorStateInfo(0)
                                                                    : animator.GetCurrentAnimatorStateInfo(0);
                return info.normalizedTime < RegripFraction;
            }
        }

        SurfaceShake SeenShake => surface.IsUsable() ? surface.Shake : SurfaceShake.None;

        void UpdateGrip(ClimberVisualTuning t, bool climbing, Transform frame, float dt)
        {
            if (dt <= 0f) return;
            bool active = climbing && t.armStretch > 0f && motor.ClimbTuning != null;
            if (!active)
            {
                seenPull = default;
                seenPullFrame = null;
                holding = false;
                shownSlip = 0;
            }

            float brace = 0f;
            if (active)
            {
                GripPullSettings settings = motor.ClimbTuning.Pull;
                if (sync.IsOwner) seenPull = motor.Pull;
                else
                {
                    if (frame != seenPullFrame) seenPull.Forget();
                    seenPullFrame = frame;
                    Vector3 hands = transform.position + transform.up * motor.ClimbTuning.gripHeight;
                    seenPull.Step(Time.timeAsDouble, dt, frame.localToWorldMatrix, frame.InverseTransformPoint(hands), settings);
                }
                SurfaceShake shake = SeenShake;
                holding = shake == SurfaceShake.Shaking || (shake != SurfaceShake.Lull && seenPull.Level == PullLevel.Hold);
                brace = holding || shake == SurfaceShake.Warning ? 1f
                    : shake == SurfaceShake.Lull ? 0.6f
                    : settings.Enabled ? Mathf.InverseLerp(settings.Calm, settings.Hold, seenPull.Load) : 0f;
                SignalGripSlip();
            }

            holdWeight = Mathf.MoveTowards(holdWeight, holding ? 1f : 0f, dt / (holding ? HoldInSeconds : HoldOutSeconds));
            looseWeight = Mathf.MoveTowards(looseWeight, active && LosingHand ? 1f : 0f, dt / LooseSeconds);
            bool coiling = active && sync.IsOwner && t.jumpChargeMaxDip > 0f && motor.WallJumpCharge01(out _) > 0f;
            coilWeight = Mathf.MoveTowards(coilWeight, coiling ? 1f : 0f, dt / HoldInSeconds);
            braceWeight = Mathf.Lerp(brace, braceWeight, Mathf.Exp(-dt / BraceSeconds));
            float flat = active ? Mathf.InverseLerp(ProneFrom, ProneTo, Vector3.Dot(-transform.forward, Vector3.up)) : 0f;
            proneWeight = Mathf.Lerp(flat, proneWeight, Mathf.Exp(-dt / ProneSeconds));
        }

        // El motor (o la pose recibida) dice qué mano se suelta. El clip suelta la derecha; la izquierda es su espejo.
        void SignalGripSlip()
        {
            int side = sync.GripSlip;
            if (side == shownSlip) return;
            shownSlip = side;
            if (!hasGripParameters || !animator.isActiveAndEnabled) return;
            if (side == 0)
            {
                animator.ResetTrigger(GripSlipId); // si no llegó a verse, que no salga más tarde
                return;
            }
            animator.SetBool(GripSlipMirrorId, side < 0);
            animator.SetTrigger(GripSlipId);
            // Las manos pasan de su apoyo a donde dice el clip con la mezcla de siempre, sin salto.
            limbs[ClimberLimbRig.LeftHand].Mode = limbs[ClimberLimbRig.RightHand].Mode = LimbMode.Clip;
        }

        // Aguantando se cuelga de los brazos en el acto: esperar a estar quieto dejaría los codos doblados todo el golpe.
        ClimberHangPoseSettings HangPoseNow(ClimberVisualTuning t)
        {
            ClimberHangPoseSettings settings = t.HangPose;
            if (!holding) return settings;
            settings.StillSeconds = 0f;
            settings.BlendInSeconds = Mathf.Min(settings.BlendInSeconds, t.holdPoseSeconds);
            return settings;
        }

        // El muelle de los brazos: siente el mismo tirón que el péndulo (en el espacio de la raíz) y vuelve de golpe.
        void StepStretch(ClimberVisualTuning t, Vector3 felt, float dt)
        {
            if (t.armStretch <= 0f) return;
            Vector3 force = felt * (-t.armInertia * holdWeight);
            stretch = ClimberSwingMath.StepSpring(stretch, ref stretchSpeed, force, t.armFrequency, t.armDamping, t.maxStep, dt);
            // Ni dentro de la pared ni más lejos de lo que da el brazo. En el tope se para en seco: es el golpe.
            Vector3 kept = stretch;
            kept.z = Mathf.Min(kept.z, StretchIntoWall);
            kept.y = Mathf.Min(kept.y, StretchUp);
            kept = Vector3.ClampMagnitude(kept, t.armStretch);
            Vector3 over = stretch - kept;
            if (over.sqrMagnitude > 0f && Vector3.Dot(over, stretchSpeed) > 0f)
                stretchSpeed -= Vector3.Project(stretchSpeed, over);
            stretch = kept;
        }

        // El cuerpo ya está en su sitio: si un hombro queda más lejos de su mano clavada de lo que mide el brazo, se acerca.
        // Así el brazo llega estirado al golpe y la mano no se despega nunca.
        void KeepHandsReachable(ClimberVisualTuning t)
        {
            float weight = Mathf.Max(holdWeight, Mathf.Max(looseWeight, coilWeight)) * (1f - backTurn);
            if (rig == null || t.armStretch <= 0f || weight <= 0f) return;
            for (int pass = 0; pass < 3; pass++)
                for (int hand = ClimberLimbRig.LeftHand; hand <= ClimberLimbRig.RightHand; hand++)
                {
                    if (!contacts[hand].Set || contacts[hand].Swinging || !Usable(contacts[hand].Frame)) continue;
                    Vector3 toHold = contacts[hand].Hold - rig.Root(hand);
                    float over = toHold.magnitude - t.armReach * rig.Length(hand);
                    if (over > 0f) visual.position += toHold.normalized * (over * weight);
                }
        }

        void ApplyGripAnimator()
        {
            if (!hasGripParameters) return;
            animator.SetFloat(BraceId, braceWeight);
            animator.SetFloat(ProneId, proneWeight);
        }

        void ResetGrip()
        {
            seenPull = default;
            seenPullFrame = null;
            holding = false;
            holdWeight = braceWeight = proneWeight = looseWeight = coilWeight = 0f;
            stretch = stretchSpeed = Vector3.zero;
            shownSlip = 0;
        }

        static readonly int BraceId = Animator.StringToHash("Brace");
        static readonly int ProneId = Animator.StringToHash("Prone");
        static readonly int GripSlipId = Animator.StringToHash("GripSlip");
        static readonly int GripSlipMirrorId = Animator.StringToHash("GripSlipMirror");
        static readonly int GripSlipState = Animator.StringToHash("GripSlip");
    }
}
