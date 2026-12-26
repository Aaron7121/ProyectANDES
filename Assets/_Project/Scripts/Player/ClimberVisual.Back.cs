using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Salto hacia atrás (Joel, 25 dic 2026): al prepararlo, el cuerpo visible se abre por su izquierda como una puerta, con
    /// la mano derecha en la pared, y se queda agarrado de ella y con los pies apoyados, echado hacia fuera y mirando adonde
    /// va a saltar. La raíz sigue mirando a la pared hasta que salta; en ese
    /// frame se gira ella y lo visible se queda como estaba. Los clips WallBackTurn y WallBackCharge tienen la pared detrás.
    /// </summary>
    public partial class ClimberVisual
    {
        float backTurn;     // 0 = mirando a la pared, 1 = de espaldas
        float backYaw;      // grados que se ve girado respecto a la raíz
        Vector3 backFacing; // hacia dónde se veía mirar, en el mundo
        float backHeld;     // segundos desde que dejó la pared

        // Al saltar, a los compañeros el giro de la raíz les llega en un par de frames: mientras, se sostiene lo que se veía.
        const float BackHoldSeconds = 0.2f, BackArrived = 20f, BackReleaseSeconds = 0.05f;

        // La mano derecha aguanta hasta aquí del giro; luego cambia de sitio y ya no se suelta. A mitad de vuelta el hombro pasa junto a la pared: se separa un poco.
        const float BackLetGo = 0.42f, BackClearance = 0.1f;

        // Del tobillo a la pared con la suela apoyada en ella.
        const float BackSole = 0.135f;

        void TurnBack(bool climbing, float dt, ref Vector3 position, ref Quaternion rotation)
        {
            Vector3 up = rotation * Vector3.up;
            float clear = 0f;
            if (climbing)
            {
                float seconds = motor.ClimbTuning != null ? motor.ClimbTuning.backJumpTurnSeconds : 0.35f;
                backTurn = Mathf.MoveTowards(backTurn, sync.BackCharging ? 1f : 0f, dt / Mathf.Max(0.05f, seconds));
                backYaw = -180f * Mathf.SmoothStep(0f, 1f, backTurn);
                clear = BackClearance * Mathf.Sin(-backYaw * Mathf.Deg2Rad);
                backFacing = Quaternion.AngleAxis(backYaw, up) * (rotation * Vector3.forward);
                backHeld = 0f;
            }
            else
            {
                backTurn = 0f;
                if (backYaw == 0f) return;
                backHeld += dt;
                float left = Vector3.SignedAngle(rotation * Vector3.forward, Vector3.ProjectOnPlane(backFacing, up), up);
                if (backHeld < BackHoldSeconds && Mathf.Abs(left) > BackArrived) backYaw = left;
                else
                {
                    if (backHeld < BackHoldSeconds)
                    {
                        backYaw = left;
                        backHeld = BackHoldSeconds;
                    }
                    backYaw *= Mathf.Exp(-dt / BackReleaseSeconds);
                    if (Mathf.Abs(backYaw) < 0.1f) backYaw = 0f;
                }
            }
            if (backYaw == 0f) return;

            // Gira sobre el eje del modelo, que va algo por delante de la raíz: así no se acerca ni se aleja de la pared.
            Vector3 toModel = Vector3.forward * (climberAnimator != null ? climberAnimator.Signals.ModelForward : 0f);
            Vector3 axis = position + rotation * toModel - rotation * Vector3.forward * clear;
            rotation = Quaternion.AngleAxis(backYaw, up) * rotation;
            position = axis - rotation * toModel;
        }

        // Mientras gira solo aguanta la mano derecha, que es la que queda junto a la pared. Ya de espaldas, ella y los pies se
        // clavan donde los puso el clip. La izquierda va libre.
        void UpdateBackContacts(ClimberVisualTuning t, Transform frame)
        {
            CollectBaseColliders(frame);
            gaitMoving = false;
            gaitVelocity = Vector3.zero;
            feetOnWall = true;
            bool settled = sync.BackCharging && backTurn >= 1f;
            float depth = motor.ClimbTuning != null ? motor.ClimbTuning.surfaceOffset : 0.45f;
            for (int limb = 0; limb < ClimberLimbRig.Count; limb++)
            {
                ref WallContact c = ref contacts[limb];
                if (c.Set && !Usable(c.Frame)) c = default;
                if (!settled)
                {
                    if (!sync.BackCharging || limb != ClimberLimbRig.RightHand || backTurn > BackLetGo || c.Swinging) c = default;
                    continue;
                }
                if (limb == ClimberLimbRig.LeftHand)
                {
                    c = default;
                    continue;
                }
                if (c.Set) continue;
                Vector3 tip = Quaternion.Inverse(transform.rotation) * (rig.Tip(limb) - transform.position);
                Vector3 near = transform.position + transform.rotation * new Vector3(tip.x, tip.y, depth);
                if (!Probe(near, transform.forward, t, out RaycastHit hit)) continue;
                c = default;
                c.Set = true;
                c.Frame = frame;
                c.Local = frame.InverseTransformPoint(hit.point + hit.normal * (ClimberLimbRig.IsHand(limb) ? t.handSurfaceOffset : BackSole));
                c.LocalNormal = frame.InverseTransformDirection(hit.normal);
            }
        }
    }
}
