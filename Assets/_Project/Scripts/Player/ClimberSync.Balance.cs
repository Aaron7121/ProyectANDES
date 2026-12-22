using System;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Player
{
    public partial class ClimberSync
    {
        GroundBalance balance;
        IClimbSurface sampledSurface;
        byte sampledTeleport;
        double sampledShake = double.NaN;

        // El límite es por jugador y Sacudida. Cambiar de hueso, saltar o volver a pisar no lo reinicia.
        double lastShake = double.NaN;
        NetworkObject lastBody;
        BalanceReaction lastReaction;

        // Un RPC puede adelantar a la pose interpolada del compañero que acaba de volver a pisar.
        (NetworkBehaviour surface, byte teleport, double shake, double poseTime, BalanceReaction reaction) pending;

        public Quaternion BalanceLean { get; private set; } = Quaternion.identity;
        public event Action<bool> KnockedDown;

        void ResetBalance()
        {
            sampledSurface = null;
            pending = default;
            lastBody = null;
            lastShake = double.NaN;
            lastReaction = BalanceReaction.None;
            BalanceLean = Quaternion.identity;
            balance = default;
        }

        void UpdateBalance()
        {
            if (pending.surface != null) TryShowPending();
            ClimbSnapshot feet = pose.Value;
            ClimbTuning t = motor.ClimbTuning;
            BalanceLean = Quaternion.identity;
            if (t == null || motor.Tuning == null || !feet.IsSet || !ClimberAnimationRules.IsGrounded(feet.State) ||
                feet.Base.Equals(ClimbSnapshot.WorldBase) ||
                !feet.Base.TryGet(out NetworkBehaviour behaviour, NetworkManager) ||
                behaviour is not IClimbSurface surface || !surface.IsUsable() || double.IsNaN(surface.BalanceStart))
            {
                sampledSurface = null;
                return;
            }

            double shake = surface.BalanceStart;
            if (surface != sampledSurface || feet.TeleportCount != sampledTeleport || shake != sampledShake)
            {
                balance = default;
                sampledSurface = surface;
                sampledTeleport = feet.TeleportCount;
                sampledShake = shake;
            }

            Transform frame = surface.Frame;
            double now = NetworkManager.ServerTime.Time;
            if (balance.NeedsSample(now, t))
            {
                // Usar la última pose recibida, incluso si la copia visible todavía se está interpolando.
                Vector3 point = frame.TransformPoint(feet.Position);
                float reach = body.height * 0.5f;
                Vector3 normal = Vector3.up;
                if (ClimbProbe.TryRaycast(point + Vector3.up * reach, Vector3.down, body.height, t.surfaceLayers,
                                          transform, out RaycastHit hit) &&
                    hit.collider.GetComponentInParent<IClimbSurface>() == surface)
                    normal = hit.normal;

                balance.Sample(now, frame.localToWorldMatrix, frame.rotation, feet.Position, normal, motor.Tuning.gravity, t);
            }

            if (lastBody != behaviour.NetworkObject || lastShake != shake)
            {
                lastBody = behaviour.NetworkObject;
                lastShake = shake;
                lastReaction = BalanceReaction.None;
            }
            if (lastReaction is BalanceReaction.Forward or BalanceReaction.Backward) return;
            if (BaseFrame == frame) BalanceLean = balance.Lean(t);
            if (!IsServer) return;

            Vector3 facing = frame.rotation * feet.Rotation * Vector3.forward;
            BalanceReaction reaction = GroundBalance.Decide(balance.Load, facing, lastReaction, t);
            if (reaction == BalanceReaction.None) return;
            lastReaction = reaction;
            float speed = reaction == BalanceReaction.Slip ? t.balanceStepSpeed : t.balanceFallSpeed;
            Vector3 localSpeed = frame.InverseTransformDirection(balance.Load.normalized * speed);
            BalanceRpc(feet.Base, feet.TeleportCount, shake, feet.Time, localSpeed, reaction);
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        void BalanceRpc(NetworkBehaviourReference support, byte teleport, double shake, double poseTime,
                        Vector3 localSpeed, BalanceReaction reaction)
        {
            if (!support.TryGet(out NetworkBehaviour behaviour, NetworkManager) ||
                behaviour is not IClimbSurface surface || !surface.IsUsable()) return;

            if (IsOwner)
            {
                if (teleport != TeleportCount || !ClimberAnimationRules.IsGrounded(State) ||
                    BaseFrame != surface.Frame || surface.BalanceStart != shake) return;
                motor.Slip(surface.Frame.TransformDirection(localSpeed));
            }
            if (reaction == BalanceReaction.Slip) return;
            pending = (behaviour, teleport, shake, poseTime, reaction);
            TryShowPending();
        }

        void TryShowPending()
        {
            var cue = pending;
            var surface = (IClimbSurface)cue.surface;
            if (!surface.IsUsable() || (surface.BalanceStart != cue.shake && surface.Shake != SurfaceShake.Warning))
            {
                pending = default;
                return;
            }
            if (surface.Shake == SurfaceShake.Warning) return;
            if (cue.teleport != TeleportCount || !ClimberAnimationRules.IsGrounded(State) || BaseFrame != surface.Frame)
            {
                if (RenderTimeNow >= cue.poseTime) pending = default;
                return;
            }
            pending = default;
            lastShake = cue.shake;
            lastBody = cue.surface.NetworkObject;
            lastReaction = cue.reaction;
            BalanceLean = Quaternion.identity;
            KnockedDown?.Invoke(cue.reaction == BalanceReaction.Forward);
        }
    }
}
