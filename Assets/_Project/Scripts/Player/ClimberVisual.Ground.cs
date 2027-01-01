using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// De pie: cada pie sube o baja a la altura del suelo que tiene debajo, la cadera baja lo que pida el pie más bajo y
    /// el pie de apoyo se clava mientras el clip lo tiene quieto. Al aterrizar la cadera se hunde según la caída, y el
    /// cuerpo se inclina al arrancar, frenar y girar. Solo mueve lo visible: la cápsula y la red no cambian.
    /// </summary>
    public partial class ClimberVisual
    {
        struct GroundFoot
        {
            public float Height;       // cuánto sube o baja el suelo bajo el pie respecto a la raíz, suavizado
            public float Closeness;    // 1 = la suela toca el suelo, 0 = pie en alto
            public Vector3 Normal;     // del suelo, suavizada
            public Vector3 Slide;      // lo que el pie clavado se aparta del clip; al soltarlo se apaga poco a poco
            public Vector3 Previous;   // pose del clip en el frame anterior, en el espacio de la base
            public Vector3 Hold;       // dónde está clavado, en el espacio de la base
            public bool Tracked, Locked;
            public Vector3 Target;     // resultado de este frame, en mundo
        }

        readonly GroundFoot[] feet = new GroundFoot[2];
        readonly float[] ankleHeight = new float[2];
        bool standing;
        Transform groundFrame;
        float pelvis;                    // metros que baja la cadera por el terreno (0 o negativo)
        float landing, landingVelocity;  // hundimiento al aterrizar
        Vector3 slowVelocity, lean;

        // Altura del tobillo con la suela en el suelo, de la pose del modelo antes de animar.
        void MeasureAnkles()
        {
            for (int i = 0; i < 2; i++)
                ankleHeight[i] = Vector3.Dot(rig.Tip(ClimberLimbRig.LeftFoot + i) - animator.transform.position,
                                             animator.transform.up);
        }

        // Inclinación hacia donde acelera: la diferencia entre la velocidad y su media reciente.
        Quaternion GroundLean(ClimberVisualTuning t, bool grounded, float dt)
        {
            Vector3 planar = grounded ? Vector3.ProjectOnPlane(approachVelocity, Vector3.up) : Vector3.zero;
            slowVelocity = planar + (slowVelocity - planar) * Mathf.Exp(-dt / Mathf.Max(0.001f, t.leanMemorySeconds));
            Vector3 wanted = grounded
                ? Vector3.ClampMagnitude((planar - slowVelocity) * t.leanDegreesPerSpeed, t.maxLeanDegrees)
                : Vector3.zero;
            lean = wanted + (lean - wanted) * Mathf.Exp(-dt / Mathf.Max(0.001f, t.leanSmoothingSeconds));
            return Quaternion.AngleAxis(lean.magnitude, Vector3.Cross(Vector3.up, lean));
        }

        // Después de colocar «visual» y antes de tocar los huesos. Baja «visual» y deja en feet[].Target los pies.
        void UpdateGround(ClimberVisualTuning t, bool grounded, bool landed, Transform frame, float dt)
        {
            bool reacting = climberAnimator != null && climberAnimator.Reacting; // cae o se levanta: manda el clip
            bool active = grounded && !reacting && rig != null;
            if (landed && climberAnimator != null)
                landingVelocity -= climberAnimator.Signals.FallSpeed * t.landingDipPerSpeed * t.landingFrequency * (float)System.Math.E;
            LimbGait.Settle(ref landing, ref landingVelocity, Mathf.Max(0.1f, t.landingFrequency), dt);
            landing = Mathf.Clamp(landing, -t.maxLandingDip, 0f);
            if (!active) landing = 0f;

            if (!active || !standing || frame != groundFrame)
                for (int i = 0; i < 2; i++)
                {
                    GroundFoot old = feet[i];
                    feet[i] = new GroundFoot { Normal = Vector3.up };
                    // Al cambiar de apoyo sin dejar de pisar se conserva la altura: solo se suelta el pie clavado.
                    if (active && standing) { feet[i].Height = old.Height; feet[i].Normal = old.Normal; }
                }
            standing = active;
            groundFrame = frame;

            float lowest = 0f;
            if (active)
            {
                float keep = Mathf.Exp(-dt / Mathf.Max(0.001f, t.footSmoothingSeconds));
                for (int i = 0; i < 2; i++) lowest = Mathf.Min(lowest, UpdateFoot(t, i, frame, keep, dt));
            }
            pelvis = lowest + (pelvis - lowest) * Mathf.Exp(-dt / Mathf.Max(0.001f, t.pelvisSmoothingSeconds));
            visual.position += Vector3.up * (pelvis + landing);
        }

        float UpdateFoot(ClimberVisualTuning t, int i, Transform frame, float keep, float dt)
        {
            ref GroundFoot foot = ref feet[i];
            Vector3 animated = rig.Tip(ClimberLimbRig.LeftFoot + i);
            float level = visual.position.y;

            float height = 0f;
            Vector3 normal = Vector3.up;
            if (motor.ClimbTuning != null && motor.Tuning != null &&
                ClimbProbe.TryRaycast(new Vector3(animated.x, level + t.footReachUp, animated.z), Vector3.down,
                                      t.footReachUp + t.footReachDown, motor.ClimbTuning.surfaceLayers, transform,
                                      out RaycastHit hit) &&
                ClimbProbe.IsWalkableSlope(hit.normal, motor.Tuning.ControllerSlopeLimit))
            {
                height = hit.point.y - level;
                normal = hit.normal;
            }
            foot.Height = height + (foot.Height - height) * keep;
            foot.Normal = Vector3.Slerp(normal, foot.Normal, keep);

            float lift = animated.y - level - ankleHeight[i];
            foot.Closeness = 1f - Mathf.Clamp01(lift / Mathf.Max(0.01f, t.footAlignHeight));

            // Clavado mientras el clip lo tiene abajo y quieto respecto a lo que pisa.
            Vector3 local = frame != null ? frame.InverseTransformPoint(animated) : animated;
            Vector3 previous = frame != null ? frame.TransformPoint(foot.Previous) : foot.Previous;
            float speed = foot.Tracked && dt > 0f
                ? Vector3.ProjectOnPlane(animated - previous, Vector3.up).magnitude / dt
                : float.PositiveInfinity;
            foot.Previous = local;
            foot.Tracked = true;

            bool planted = lift < t.footPlantHeight;
            if (!foot.Locked && planted && speed < t.footPlantSpeed)
            {
                foot.Locked = true;
                Vector3 hold = animated + foot.Slide;
                foot.Hold = frame != null ? frame.InverseTransformPoint(hold) : hold;
            }
            if (foot.Locked)
            {
                Vector3 hold = frame != null ? frame.TransformPoint(foot.Hold) : foot.Hold;
                foot.Slide = Vector3.ProjectOnPlane(hold - animated, Vector3.up);
                if (!planted || foot.Slide.sqrMagnitude > t.footLockRadius * t.footLockRadius) foot.Locked = false;
            }
            else foot.Slide *= Mathf.Exp(-dt / Mathf.Max(0.001f, t.footUnlockSeconds));

            foot.Target = animated + foot.Slide + Vector3.up * foot.Height;
            return Mathf.Max(foot.Height, -t.maxPelvisDrop);
        }

        void ResetGround()
        {
            feet[0] = feet[1] = new GroundFoot { Normal = Vector3.up };
            standing = false;
            pelvis = landing = landingVelocity = 0f;
            slowVelocity = lean = Vector3.zero;
        }
    }
}
