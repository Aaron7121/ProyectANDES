using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Contactos al trepar: cada mano y cada pie se clava en un punto de la pared, guardado en el espacio local de lo
    /// que agarra, y se queda ahí hasta que le toca su paso. El ritmo lo da la distancia trepada (<see cref="LimbGait"/>):
    /// nada se replica. Con el stick quieto, la extremidad que iba por el aire termina su paso.
    /// </summary>
    public partial class ClimberVisual
    {
        struct WallContact
        {
            public bool Set, Swinging, Queued;
            public Transform Frame, FromFrame; // de dónde cuelga el apoyo y el que se acaba de soltar
            public Vector3 Local, LocalNormal, FromLocal;
            public Vector3 Lead; // cuánto se adelanta a su sitio cómodo, en mundo
            public Vector2 Jitter; // cuánto se aparta de él, en ejes del cuerpo: ninguna brazada es igual
            public float Elapsed, Duration;

            public readonly Vector3 Hold => Frame.TransformPoint(Local);
        }

        readonly WallContact[] contacts = new WallContact[ClimberLimbRig.Count];
        float gaitPhase; // de la distancia recorrida
        float seenPhase; // la que se ve, con sus pausas (LimbGait.Rhythm)
        float gaitLag;   // ciclos que el cuerpo visible va por delante de la raíz por esas pausas
        bool gaitMoving;
        Vector3 gaitVelocity; // m/s de mundo respecto a la base, suavizada

        Vector2 climbDirection = Vector2.up; // hacia dónde trepa (x = derecha, y = arriba del cuerpo), suavizada
        float surgeWeight;
        Vector3 bodyOffset; // tirón y encogimiento, en el espacio de la raíz

        // El cuerpo tira a impulsos y se encoge al cargar un salto. Solo mueve lo visible: las manos siguen clavadas.
        void UpdateBodyOffset(ClimberVisualTuning t, bool climbing, float dt)
        {
            if (dt <= 0f) return;
            bool moving = climbing && gaitMoving;
            if (moving)
            {
                Vector3 local = transform.InverseTransformDirection(gaitVelocity);
                Vector2 wanted = new Vector2(local.x, local.y).normalized;
                climbDirection = wanted + (climbDirection - wanted) * Mathf.Exp(-dt / DirectionSeconds);
            }
            surgeWeight = Mathf.MoveTowards(surgeWeight, moving ? 1f : 0f, dt / SurgeBlendSeconds);
            float stride = Stride(t);
            Vector3 target = (Vector3)climbDirection *
                             (surgeWeight * (LimbGait.Surge(seenPhase, stride, t.climbSurge, t.climbSurgePeak) + gaitLag * stride));
            if (climbing && t.jumpChargeDip > 0f && sync.IsOwner)
            {
                float charge = motor.WallJumpCharge01(out Vector2 aim);
                float depth = t.jumpChargeMaxDip > 0f ? Mathf.Min(t.jumpChargeDip, t.jumpChargeMaxDip) : t.jumpChargeDip;
                // De espaldas a la pared no: el clip ya va encogido y el cuerpo se iría de sus manos y pies clavados.
                if (motor.ChargingBack) depth = 0f;
                target += new Vector3(-aim.x, -Mathf.Abs(aim.y), 0f).normalized * (charge * depth * (1f - backTurn));
            }
            bodyOffset = target + (bodyOffset - target) * Mathf.Exp(-dt / OffsetSeconds);
        }

        // De lado y bajo un techo las brazadas son más cortas: el brazo no llega tan lejos.
        float Stride(ClimberVisualTuning t) =>
            t.strideLength * Mathf.Lerp(1f, t.sideStrideScale, climbDirection.x * climbDirection.x) *
            Mathf.Lerp(1f, t.roofStrideScale, roofWeight);

        // Mezclas cortas para que ni la dirección ni el impulso den saltos.
        const float DirectionSeconds = 0.1f, SurgeBlendSeconds = 0.15f, OffsetSeconds = 0.03f;

        void UpdateWallContacts(ClimberVisualTuning t, bool climbing, Transform frame, float speed, float dt)
        {
            if (!climbing)
            {
                ClearContacts();
                feetOnWall = true;
                return;
            }

            CollectBaseColliders(frame);
            LimbGaitSettings gait = t.Gait;
            gait.StrideLength = Stride(t);
            float rate = LimbGait.RhythmRate(gait.Rest);
            float keep = Mathf.Exp(-dt / Mathf.Max(0.001f, t.gaitDirectionSeconds));
            gaitVelocity = approachVelocity + (gaitVelocity - approachVelocity) * keep;
            bool losing = LosingHand;
            bool moving = speed > t.hangMoveSpeed && !losing;
            // Al arrancar, la siguiente extremidad sale ya: la respuesta al stick se ve en el mismo instante.
            if (moving && !gaitMoving) gaitPhase = LimbGait.BeforeNextHand(gaitPhase, gait.Rest);
            gaitMoving = moving;
            float previousPhase = LimbGait.Rhythm(gaitPhase, gait.Rest, out _);
            if (moving) gaitPhase = LimbGait.Advance(gaitPhase, speed * dt, gait.StrideLength);
            seenPhase = LimbGait.Rhythm(gaitPhase, gait.Rest, out gaitLag);

            Vector3 inward = transform.forward;
            // Crece desde cero: al invertir la dirección a media brazada, el destino no salta.
            Vector3 lead = gaitVelocity.normalized *
                           (LimbGait.Lead(gait) * Mathf.Clamp01(gaitVelocity.magnitude / (2f * t.hangMoveSpeed)));
            // Los sitios cómodos van con el cuerpo que se ve: en las pausas nada se mueve.
            Vector3 lag = gaitVelocity.normalized * (surgeWeight * gaitLag * gait.StrideLength);
            bool caught = climberAnimator != null && climberAnimator.Catching;
            bool slipping = Slipping;
            bool lying = proneWeight > 0.5f && !moving && climberAnimator != null && rig != null;
            float maxDrift = lying ? ProneDrift : t.holdMaxDrift;
            bool anyFoot = false;

            for (int limb = 0; limb < ClimberLimbRig.Count; limb++)
            {
                ref WallContact c = ref contacts[limb];
                bool hand = ClimberLimbRig.IsHand(limb);
                Vector3 neutral = Neutral(t, limb);
                if (!hand && Probe(neutral, inward, t, out _)) anyFoot = true;
                neutral += lag;
                if (lying)
                {
                    // Tumbado y quieto, el sitio cómodo es el del clip.
                    Vector3 clip = climberAnimator.ClipPoint(rig.Tip(limb));
                    neutral = transform.position + transform.rotation *
                              new Vector3(clip.x, clip.y, motor.ClimbTuning != null ? motor.ClimbTuning.surfaceOffset : 0.45f);
                }

                // Piernas colgando: las lleva su péndulo. Al agarrarse a un techo, los pies llegan al final.
                bool free = !hand && (LegsFree > 0.5f || (settling && settle > SettleFeet));
                if (free || (c.Set && (!Usable(c.Frame) || (c.Swinging && !Usable(c.FromFrame))))) c = default;
                if (free) continue;
                if ((caught || losing || (slipping && !hand)) && ClipLeads(t, limb, frame, caught || losing, ref c)) continue;

                if (!c.Set)
                {
                    // Recién agarrado: va directa a su sitio y la mezcla del IK hace el alcance.
                    TryFindHold(t, limb, frame, neutral, ref c);
                    continue;
                }

                if (!c.Swinging)
                {
                    bool lift = c.Queued ||
                                (moving && LimbGait.Crossed(previousPhase, seenPhase, LimbGait.LiftPhase(limb, gait.FootDelay))) ||
                                (c.Hold - neutral).sqrMagnitude > maxDrift * maxDrift;
                    if (!lift) continue;
                    // Siempre queda una mano agarrada: si la otra va por el aire, espera su turno.
                    if (hand && contacts[ClimberLimbRig.RightHand - limb].Swinging)
                    {
                        c.Queued = true;
                        continue;
                    }
                    c.Queued = false;
                    c.FromFrame = c.Frame;
                    c.FromLocal = c.Local;
                    c.Elapsed = 0f;
                    c.Duration = LimbGait.SwingSeconds(speed * rate, gait);
                    c.Jitter = Random.insideUnitCircle * (hand ? t.holdVariation : 0.5f * t.holdVariation);
                    neutral += transform.rotation * (Vector3)c.Jitter;
                    c.Swinging = true;
                    c.Lead = moving ? lead : Vector3.zero;
                    if (!TryFindHold(t, limb, frame, neutral + c.Lead, ref c) &&
                        !TryFindHold(t, limb, frame, neutral, ref c))
                    {
                        c = default; // no hay pared al otro lado: sigue al clip y lo reintenta
                        continue;
                    }
                }
                else
                {
                    neutral += transform.rotation * (Vector3)c.Jitter;
                }

                c.Elapsed += dt;
                // El destino cuenta con lo que el cuerpo avanzará hasta apoyarse. Si para, ese avance se apaga con la
                // velocidad y el paso termina adelantado pero a su alcance.
                if (moving) c.Lead = lead;
                TryFindHold(t, limb, frame, neutral + c.Lead + gaitVelocity * (rate * Mathf.Max(0f, c.Duration - c.Elapsed)),
                            ref c);
                if (c.Elapsed >= c.Duration) c.Swinging = false;
            }
            feetOnWall = anyFoot;
        }

        // Al agarrarse desde el aire y al resbalar, el clip dice qué toca la pared y qué va suelto: lo que separa de ella se
        // suelta, y se vuelve a clavar donde el clip la toca. Así un clip retocado no necesita cambiar números aquí.
        // Al agarrarse, además, los apoyos siguen al clip todo el rato: la mano puede resbalar. True: ya está resuelta.
        bool ClipLeads(ClimberVisualTuning t, int limb, Transform frame, bool follow, ref WallContact c)
        {
            Vector3 clip = climberAnimator.ClipPoint(rig.Tip(limb));
            float gap = clip.z - (ClimberLimbRig.IsHand(limb) ? t.handSurfaceOffset : t.footSurfaceOffset);
            if (gap > (c.Set ? 1f : 0.5f) * t.clipReleaseDistance)
            {
                c = default;
                return true;
            }
            if (c.Set && !follow) return false;
            float depth = motor.ClimbTuning != null ? motor.ClimbTuning.surfaceOffset : 0.45f;
            c.Swinging = c.Queued = false;
            if (!TryFindHold(t, limb, frame, transform.position + transform.rotation * new Vector3(clip.x, clip.y, depth), ref c))
                c = default;
            return true;
        }

        bool Slipping => hasSlipParameters && climberAnimator != null && animator != null && animator.isActiveAndEnabled &&
                         ClimberAnimator.Shows(animator, SlipState);

        // Quieto en la pared, de vez en cuando se le va un pie. Solo con los dos apoyados y el coloso en calma.
        void UpdateSlip(ClimberVisualTuning t, bool climbing, float dt)
        {
            if (!hasSlipParameters || animator == null || !animator.isActiveAndEnabled) return;
            bool still = climbing && backTurn <= 0f && t.slipMaxSeconds > 0f && !gaitMoving && !Slipping && !climberAnimator.Catching &&
                         !LosingHand && braceWeight < 0.2f && roofWeight < 0.3f &&
                         LegsFree <= 0.01f && Planted(ClimberLimbRig.LeftFoot) && Planted(ClimberLimbRig.RightFoot) &&
                         !(surface.IsUsable() && surface.Shake != SurfaceShake.None) &&
                         !(sync.IsOwner && motor.WallJumpCharge01(out _) > 0f);
            if (!still)
            {
                slipIn = -1f;
                animator.ResetTrigger(SlipId);
                return;
            }
            if (slipIn < 0f) slipIn = Random.Range(t.slipMinSeconds, Mathf.Max(t.slipMinSeconds, t.slipMaxSeconds));
            slipIn -= dt;
            if (slipIn > 0f) return;
            slipIn = -1f;
            animator.SetBool(SlipMirrorId, Random.value < 0.5f);
            animator.SetTrigger(SlipId);
        }

        bool Planted(int limb) => contacts[limb].Set && !contacts[limb].Swinging;

        float slipIn = -1f; // segundos hasta el próximo resbalón; negativo: por decidir

        // Dónde queda cómoda la extremidad con el cuerpo quieto y sin balanceo, a la altura de la pared.
        Vector3 Neutral(ClimberVisualTuning t, int limb)
        {
            bool hand = ClimberLimbRig.IsHand(limb);
            float side = hand ? Mathf.Lerp(t.handSide, t.roofHandSide, roofWeight) : Mathf.Lerp(t.footSide, t.roofFootSide, roofWeight);
            float height = hand ? Mathf.Lerp(t.handHeight, t.roofHandHeight, roofWeight)
                                : Mathf.Lerp(t.footHeight, t.roofFootHeight, roofWeight);
            if (limb is ClimberLimbRig.LeftHand or ClimberLimbRig.LeftFoot) side = -side;
            float depth = motor.ClimbTuning != null ? motor.ClimbTuning.surfaceOffset : 0.45f;
            return transform.position +
                   transform.rotation * new Vector3(side, height, depth);
        }

        bool TryFindHold(ClimberVisualTuning t, int limb, Transform frame, Vector3 near, ref WallContact c)
        {
            if (!Probe(near, transform.forward, t, out RaycastHit hit)) return false;
            float offset = ClimberLimbRig.IsHand(limb) ? t.handSurfaceOffset : t.footSurfaceOffset;
            c.Set = true;
            c.Frame = frame;
            c.Local = frame.InverseTransformPoint(hit.point + hit.normal * offset);
            c.LocalNormal = frame.InverseTransformDirection(hit.normal);
            return true;
        }

        static bool Usable(Transform frame) => frame != null && frame.gameObject.activeInHierarchy;

        Vector3 ContactPosition(ClimberVisualTuning t, in WallContact c)
        {
            if (!c.Swinging) return c.Hold;
            return LimbGait.Arc(c.FromFrame.TransformPoint(c.FromLocal), c.Hold,
                                c.Frame.TransformDirection(c.LocalNormal), t.swingHeight,
                                c.Elapsed / Mathf.Max(0.001f, c.Duration));
        }

        void ClearContacts()
        {
            for (int limb = 0; limb < contacts.Length; limb++) contacts[limb] = default;
            gaitMoving = false;
            gaitPhase = seenPhase = gaitLag = 0f;
            gaitVelocity = Vector3.zero;
        }

        // Trepar: la dirección elige el clip y la fase dice en qué punto va, así la pose coincide con la mano que avanza.
        void ApplyClimbAnimator()
        {
            if (!hasClimbParameters) return;
            animator.SetBool(ClimbMovingId, gaitMoving);
            animator.SetFloat(ClimbXId, climbDirection.x);
            animator.SetFloat(ClimbYId, climbDirection.y);
            animator.SetFloat(ClimbPhaseId, seenPhase);
        }

        static readonly int ClimbMovingId = Animator.StringToHash("ClimbMoving");
        static readonly int ClimbXId = Animator.StringToHash("ClimbX");
        static readonly int ClimbYId = Animator.StringToHash("ClimbY");
        static readonly int ClimbPhaseId = Animator.StringToHash("ClimbPhase");
        static readonly int SlipId = Animator.StringToHash("Slip");
        static readonly int SlipMirrorId = Animator.StringToHash("SlipMirror");
        static readonly int SlipState = Animator.StringToHash("ClimbSlip");
        bool hasClimbParameters, hasSlipParameters;
    }
}
