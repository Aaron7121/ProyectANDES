using UnityEngine;

namespace ANDES.Player
{
    public enum BalanceReaction : byte { None, Slip, Forward, Backward }

    /// <summary>Historial de la base, independiente del movimiento propio del escalador.</summary>
    public struct GroundBalance
    {
        Matrix4x4 older, previous;
        Quaternion previousRotation;
        double lastTime;
        float previousDt;
        bool ready;

        // Aceleración aparente horizontal (m/s²). El filtro conserva el signo al cambiar de sentido.
        public Vector3 Load { get; private set; }

        public bool NeedsSample(double now, ClimbTuning t) =>
            !ready || now < lastTime || now - lastTime >= t.balanceSampleSeconds;

        public void Sample(double now, in Matrix4x4 frame, Quaternion rotation, Vector3 localFeet,
                           Vector3 normal, float gravity, ClimbTuning t)
        {
            if (!NeedsSample(now, t)) return;
            float dt = (float)(now - lastTime);
            if (!ready || dt <= 0f || dt > t.balanceResetSeconds)
            {
                Load = Vector3.zero;
                previousDt = 0f;
                ready = true;
            }
            else
            {
                // El mismo punto y la misma normal local en ambas poses. Cruzar una arista caminando
                // no cuenta como una rotación súbita del suelo.
                Vector3 before = previousRotation * (Quaternion.Inverse(rotation) * normal);
                Vector3 g = Vector3.down * gravity;
                Vector3 tilt = Vector3.ProjectOnPlane(g, normal) - Vector3.ProjectOnPlane(g, before);
                Vector3 acceleration = ClimberSwingMath.PointAcceleration(localFeet, frame, previous, older,
                                                                          dt, previousDt);
                Vector3 force = tilt * (t.balanceTiltSeconds / dt) - Vector3.ProjectOnPlane(acceleration, normal);
                force.y = 0f;
                force = Vector3.ClampMagnitude(force, t.balanceMaxAcceleration);
                Load = Vector3.Lerp(force, Load, Mathf.Exp(-dt / t.balanceResponseSeconds));
                previousDt = dt;
            }
            older = previous;
            previous = frame;
            previousRotation = rotation;
            lastTime = now;
        }

        public Quaternion Lean(ClimbTuning t)
        {
            Vector3 axis = Vector3.Cross(Vector3.up, Load);
            float fraction = Mathf.Clamp01(Load.magnitude / t.balanceFallThreshold);
            return axis == Vector3.zero ? Quaternion.identity : Quaternion.AngleAxis(t.balanceLeanDegrees * fraction, axis);
        }

        public static BalanceReaction Decide(Vector3 load, Vector3 forward, BalanceReaction last, ClimbTuning t)
        {
            if (last is BalanceReaction.Forward or BalanceReaction.Backward) return BalanceReaction.None;
            float intensity = load.magnitude;
            if (intensity <= 0f || intensity < t.balanceSlipThreshold) return BalanceReaction.None;
            float facing = Vector3.Dot(load / intensity, Vector3.ProjectOnPlane(forward, Vector3.up).normalized);
            if (intensity >= t.balanceFallThreshold && Mathf.Abs(facing) >= t.balanceForwardDot)
                return facing >= 0f ? BalanceReaction.Forward : BalanceReaction.Backward;
            return last == BalanceReaction.None ? BalanceReaction.Slip : BalanceReaction.None;
        }
    }
}
