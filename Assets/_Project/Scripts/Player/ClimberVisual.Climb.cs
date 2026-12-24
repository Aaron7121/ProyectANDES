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
            public float Elapsed, Duration;

            public readonly Vector3 Hold => Frame.TransformPoint(Local);
        }

        readonly WallContact[] contacts = new WallContact[ClimberLimbRig.Count];
        float gaitPhase;
        bool gaitMoving;
        Vector3 gaitVelocity; // m/s de mundo respecto a la base, suavizada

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
            float keep = Mathf.Exp(-dt / Mathf.Max(0.001f, t.gaitDirectionSeconds));
            gaitVelocity = approachVelocity + (gaitVelocity - approachVelocity) * keep;
            bool moving = speed > t.hangMoveSpeed;
            // Al arrancar, la siguiente extremidad sale ya: la respuesta al stick se ve en el mismo instante.
            if (moving && !gaitMoving) gaitPhase = gaitPhase < 0.5f ? 0.4999f : 0.9999f;
            gaitMoving = moving;
            float previousPhase = gaitPhase;
            if (moving) gaitPhase = LimbGait.Advance(gaitPhase, speed * dt, gait.StrideLength);

            Vector3 inward = transform.forward;
            // Crece desde cero: al invertir la dirección a media brazada, el destino no salta.
            Vector3 lead = gaitVelocity.normalized *
                           (LimbGait.Lead(gait) * Mathf.Clamp01(gaitVelocity.magnitude / (2f * t.hangMoveSpeed)));
            bool anyFoot = false;

            for (int limb = 0; limb < ClimberLimbRig.Count; limb++)
            {
                ref WallContact c = ref contacts[limb];
                bool hand = ClimberLimbRig.IsHand(limb);
                Vector3 neutral = Neutral(t, limb);
                if (!hand && Probe(neutral, inward, t, out _)) anyFoot = true;

                bool free = !hand && LegsFree > 0.5f; // piernas colgando: las lleva su péndulo
                if (free || (c.Set && (!Usable(c.Frame) || (c.Swinging && !Usable(c.FromFrame))))) c = default;
                if (free) continue;

                if (!c.Set)
                {
                    // Recién agarrado: va directa a su sitio y la mezcla del IK hace el alcance.
                    TryFindHold(t, limb, frame, neutral, ref c);
                    continue;
                }

                if (!c.Swinging)
                {
                    bool lift = c.Queued ||
                                (moving && LimbGait.Crossed(previousPhase, gaitPhase, LimbGait.LiftPhase(limb))) ||
                                (c.Hold - neutral).sqrMagnitude > t.holdMaxDrift * t.holdMaxDrift;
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
                    c.Duration = LimbGait.SwingSeconds(speed, gait);
                    c.Swinging = true;
                    c.Lead = moving ? lead : Vector3.zero;
                    if (!TryFindHold(t, limb, frame, neutral + c.Lead, ref c) &&
                        !TryFindHold(t, limb, frame, neutral, ref c))
                    {
                        c = default; // no hay pared al otro lado: sigue al clip y lo reintenta
                        continue;
                    }
                }

                c.Elapsed += dt;
                // El destino cuenta con lo que el cuerpo avanzará hasta apoyarse. Si para, ese avance se apaga con la
                // velocidad y el paso termina adelantado pero a su alcance.
                if (moving) c.Lead = lead;
                TryFindHold(t, limb, frame, neutral + c.Lead + gaitVelocity * Mathf.Max(0f, c.Duration - c.Elapsed),
                            ref c);
                if (c.Elapsed >= c.Duration) c.Swinging = false;
            }
            feetOnWall = anyFoot;
        }

        // Dónde queda cómoda la extremidad con el cuerpo quieto y sin balanceo, a la altura de la pared.
        Vector3 Neutral(ClimberVisualTuning t, int limb)
        {
            bool hand = ClimberLimbRig.IsHand(limb);
            float side = hand ? t.handSide : t.footSide;
            if (limb is ClimberLimbRig.LeftHand or ClimberLimbRig.LeftFoot) side = -side;
            float depth = motor.ClimbTuning != null ? motor.ClimbTuning.surfaceOffset : 0.45f;
            return transform.position +
                   transform.rotation * new Vector3(side, hand ? t.handHeight : t.footHeight, depth);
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
            gaitPhase = 0f;
            gaitVelocity = Vector3.zero;
        }
    }
}
