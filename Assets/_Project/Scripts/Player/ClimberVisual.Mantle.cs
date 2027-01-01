using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Contactos al coronar. En un borde, cada mano pasa de la pared al canto y se queda clavada ahí mientras el cuerpo sube y
    /// pasa por encima; los pies empujan contra la pared hasta que la pierna no da más y se clavan arriba al pisar. Al
    /// levantarse de un lomo, las manos no se mueven hasta que el peso está en los pies. El resto lo lleva el clip. Los puntos van en
    /// el espacio local de lo que agarraba: nada se replica.
    /// </summary>
    public partial class ClimberVisual
    {
        // En qué parte del movimiento ocurre cada cosa: van con los clips Mantle y StandUp, igual que MantlePath.
        static readonly float[] ReachAt = { 0.10f, 0f };           // izquierda y derecha: sale hacia el canto
        static readonly float[] ReleaseAt = { 0.62f, 0.57f };      // y lo suelta
        static readonly float[] StandReleaseAt = { 0.43f, 0.40f };
        static readonly float[] StepAt = { 0.32f, 0.22f };         // el pie deja la pared, si no la soltó antes
        static readonly float[] StandStepAt = { 0.33f, 0.07f };
        const float ReachFraction = 0.12f;
        const float LedgeInside = 0.11f;    // metros de la muñeca hacia dentro del canto
        const float PushReach = 0.97f;      // parte de la pierna que estira antes de soltar la pared
        const float LedgeStep = 0.08f;      // metros entre búsquedas del canto hacia delante
        const int LedgeSteps = 9;
        const float LedgeBelow = 0.2f;      // un pie solo se clava a esta altura del canto o más arriba
        const float StepProbe = 0.35f, StepPlant = 0.03f, StepClamp = 0.2f;

        bool mantling, mantleLying;
        Vector3 heldAnchor; // desfase de las manos al dejar la pared, que se apaga

        void UpdateMantleContacts(ClimberVisualTuning t, Transform frame, bool started, float dt)
        {
            if (rig == null || climberAnimator == null || motor.ClimbTuning == null) return;
            float u = climberAnimator.Signals.MantlePhase / MantlePath.StateEnd;
            float seconds = Mathf.Max(0.05f, mantleLying ? motor.ClimbTuning.standUpSeconds : motor.ClimbTuning.mantleSeconds);
            if (started) mantleReached[0] = mantleReached[1] = mantleStepped[0] = mantleStepped[1] = ledgeFound = false;
            gaitMoving = false;

            for (int hand = ClimberLimbRig.LeftHand; hand <= ClimberLimbRig.RightHand; hand++)
            {
                ref WallContact c = ref contacts[hand];
                if (c.Set && (!Usable(c.Frame) || (c.Swinging && !Usable(c.FromFrame)))) c = default;
                if (u >= (mantleLying ? StandReleaseAt : ReleaseAt)[hand])
                {
                    c = default;
                    continue;
                }
                if (!mantleLying && !mantleReached[hand] && u >= ReachAt[hand])
                {
                    mantleReached[hand] = true;
                    if (TryFindLedge(t, hand, out Vector3 ledge, out Vector3 normal))
                    {
                        ledgeFound = true;
                        ledgeLocal = frame.InverseTransformPoint(ledge);
                        Vector3 from = c.Set ? ContactPosition(t, c) : rig.Tip(hand);
                        c = new WallContact
                        {
                            Set = true, Swinging = true, Frame = frame, FromFrame = frame,
                            FromLocal = frame.InverseTransformPoint(from),
                            Local = frame.InverseTransformPoint(ledge + normal * t.handSurfaceOffset),
                            LocalNormal = frame.InverseTransformDirection(normal), Duration = ReachFraction * seconds,
                        };
                    }
                }
                if (!c.Swinging) continue;
                c.Elapsed += dt;
                if (c.Elapsed >= c.Duration) c.Swinging = false;
            }

            for (int i = 0; i < 2; i++) UpdateMantleFoot(t, i, frame, u);
        }

        readonly bool[] mantleReached = new bool[2], mantleStepped = new bool[2];
        bool ledgeFound;    // el canto en que se apoyan las manos, en el espacio de lo que corona
        Vector3 ledgeLocal;

        void UpdateMantleFoot(ClimberVisualTuning t, int i, Transform frame, float u)
        {
            int limb = ClimberLimbRig.LeftFoot + i;
            ref WallContact c = ref contacts[limb];
            if (c.Set && !Usable(c.Frame)) c = default;
            c.Swinging = c.Queued = false;
            if (!mantleStepped[i])
            {
                // Empuja contra la pared mientras la pierna llegue.
                bool reaches = c.Set && (c.Hold - rig.Root(limb)).magnitude < PushReach * rig.Length(limb);
                if (reaches && u < (mantleLying ? StandStepAt : StepAt)[i]) return;
                mantleStepped[i] = true;
                c = default;
            }
            if (c.Set) return; // ya pisa arriba

            // Por el aire manda el clip, sin entrar en lo que va a pisar. Se clava donde el clip lo apoya.
            Vector3 animated = rig.Tip(limb);
            if (!ClimbProbe.TryRaycast(animated + Vector3.up * StepProbe, Vector3.down, StepProbe + ankleHeight[i] + StepPlant,
                                       motor.ClimbTuning.surfaceLayers, transform, out RaycastHit hit) ||
                !ClimbProbe.IsWalkableSlope(hit.normal, motor.Tuning.ControllerSlopeLimit)) return;
            // Al empezar desde el suelo, los pies aún están sobre él: no se clavan ahí.
            if (ledgeFound && hit.point.y < frame.TransformPoint(ledgeLocal).y - LedgeBelow) return;
            float lift = animated.y - hit.point.y - ankleHeight[i];
            if (lift > StepPlant || lift < -StepClamp) return;
            c.Set = true;
            c.Frame = frame;
            c.Local = frame.InverseTransformPoint(new Vector3(animated.x, hit.point.y + ankleHeight[i], animated.z));
            c.LocalNormal = frame.InverseTransformDirection(hit.normal);
        }

        // El canto por encima de esa mano. Escalando queda a la distancia de siempre; corriendo o en el aire aún puede estar
        // más lejos, así que se busca hacia delante y después se mide dónde empieza de verdad.
        bool TryFindLedge(ClimberVisualTuning t, int hand, out Vector3 point, out Vector3 normal)
        {
            point = normal = default;
            ClimbTuning climb = motor.ClimbTuning;
            Vector3 inward = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
            if (inward.sqrMagnitude < 1e-4f) return false;
            inward.Normalize();
            float side = hand == ClimberLimbRig.LeftHand ? -t.handSide : t.handSide;
            Vector3 start = transform.position + transform.up * climb.gripHeight + transform.right * side;
            for (int i = 0; i <= LedgeSteps; i++)
            {
                float distance = climb.surfaceOffset + LedgeInside + i * LedgeStep;
                if (!TryLedgeTop(start + inward * distance, out RaycastHit hit)) continue;
                // De frente a la cara, justo por debajo del canto: ahí empieza.
                var level = new Vector3(start.x, hit.point.y - 0.05f, start.z);
                if (ClimbProbe.TryRaycast(level, inward, distance, climb.surfaceLayers, transform, out RaycastHit face))
                {
                    Vector3 into = Vector3.ProjectOnPlane(-face.normal, Vector3.up);
                    if (into.sqrMagnitude > 0.04f && TryLedgeTop(new Vector3(face.point.x, start.y, face.point.z) +
                                                                into.normalized * LedgeInside, out RaycastHit edge)) hit = edge;
                }
                point = hit.point;
                normal = hit.normal;
                return true;
            }
            return false;
        }

        // Lo pisable bajo ese punto, que va a la altura del pecho: no llega al suelo desde el que se sube.
        bool TryLedgeTop(Vector3 over, out RaycastHit hit)
        {
            ClimbTuning climb = motor.ClimbTuning;
            return ClimbProbe.TryRaycast(over + Vector3.up * climb.mantleProbeHeight, Vector3.down, 2f * climb.mantleProbeHeight, climb.surfaceLayers, transform, out hit) &&
                   ClimbProbe.IsWalkableSlope(hit.normal, motor.Tuning.ControllerSlopeLimit);
        }

        // Coronando algo que no es escalable la pose va en el mundo. El dueño sabe qué pisa; en las copias, un punto fijo.
        Transform MantleFrame
        {
            get
            {
                if (sync.IsOwner && motor.Anchor.IsValid) return motor.Anchor.Surface.Frame;
                if (worldFrame == null)
                    worldFrame = new GameObject("Mundo (contactos)") { hideFlags = HideFlags.HideAndDontSave }.transform;
                return worldFrame;
            }
        }

        static Transform worldFrame;
    }
}
