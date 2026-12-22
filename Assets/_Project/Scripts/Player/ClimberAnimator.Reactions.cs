using UnityEngine;

namespace ANDES.Player
{
    public partial class ClimberAnimator
    {
        // La locomoción sigue corriendo debajo. La capa no mueve la cápsula ni decide si se pierde el apoyo.
        static readonly int Stagger = Animator.StringToHash("Reactions.Stagger");
        static readonly int FallForward = Animator.StringToHash("Reactions.FallForward");
        static readonly int FallBackward = Animator.StringToHash("Reactions.FallBackward");
        static readonly int RiseProne = Animator.StringToHash("Reactions.RiseProne");
        static readonly int RiseSupine = Animator.StringToHash("Reactions.RiseSupine");

        static readonly int ReactionRate = Animator.StringToHash("ReactionRate");
        static readonly int RiseRate = Animator.StringToHash("RiseRate");

        RuntimeAnimatorController reactionController;
        AnimationClip[] reactionClips;
        float phaseEnd, phaseDuration;
        int reactionLayer = -1;
        int reactionState;
        byte reactionTeleport;

        void OnHit()
        {
            // Una onda recibida con retraso no derriba al que ya subió al coloso.
            if (sync.BaseFrame == null) PlayReaction(Stagger);
        }

        /// <summary>Presentación local de un derribo ya decidido. Dirección del deslizamiento en mundo.</summary>
        public bool TryPlayKnockdown(Vector3 displacement)
        {
            Vector3 planar = Vector3.ProjectOnPlane(displacement, transform.up);
            if (planar == Vector3.zero) return false;
            return PlayReaction(Vector3.Dot(planar, transform.forward) >= 0f ? FallForward : FallBackward);
        }

        // El anfitrión eligió la pareja con la orientación de la misma muestra que causó el resbalón.
        void OnKnockdown(bool forward) => PlayReaction(forward ? FallForward : FallBackward);

        bool PlayReaction(int state)
        {
            if (!isActiveAndEnabled || !sync.IsSpawned || !ClimberAnimationRules.IsGrounded(sync.State) ||
                animator == null || !animator.isActiveAndEnabled || animator.runtimeAnimatorController == null)
                return false;

            // Otro impacto confirmado reinicia el tropiezo y su bloqueo. Los derribos no se encadenan.
            if (reactionLayer >= 0 && state != Stagger) return false;
            int layer = animator.GetLayerIndex("Reactions");
            if (layer < 0 || !animator.HasState(layer, state) ||
                (state != Stagger && !animator.HasState(layer, state == FallForward ? RiseProne : RiseSupine))) return false;

            EnsureSettings();
            if (reactionController != animator.runtimeAnimatorController)
            {
                reactionController = animator.runtimeAnimatorController;
                reactionClips = reactionController.animationClips;
            }
            reactionLayer = layer;
            reactionTeleport = sync.TeleportCount;
            return StartPhase(state, false);
        }

        // Los ajustes se leen al entrar en cada tramo. El reloj de juego libera el control incluso si
        // Unity deja de evaluar el modelo fuera de cámara. La locomoción mantiene su propio PlayRate.
        bool StartPhase(int state, bool rising)
        {
            AnimationTuning t = tuning != null ? tuning : defaults;
            (string name, ReactionPlayback clip) = state == Stagger ? ("Stagger", t.stagger)
                : state == FallForward ? ("FallForward", t.fallForward)
                : state == FallBackward ? ("FallBackward", t.fallBackward)
                : state == RiseProne ? ("RiseProne", t.riseProne)
                : ("RiseSupine", t.riseSupine);
            float length = 0f;
            foreach (AnimationClip motion in reactionClips)
                if (motion != null && motion.name == name) { length = motion.length; break; }
            if (length <= 0f)
            {
                StopReaction();
                return false;
            }

            reactionState = state;
            phaseDuration = clip.Duration(length);
            phaseEnd = Time.time + phaseDuration;
            if (rising)
            {
                // Mantener la última pose elegida de la caída durante la mezcla con el levantamiento.
                animator.SetFloat(ReactionRate, 0f);
                animator.SetFloat(RiseRate, clip.Rate);
                animator.CrossFadeInFixedTime(state, Mathf.Min(t.getUpBlendSeconds, phaseDuration * 0.5f),
                                              reactionLayer, clip.Start * length);
            }
            else
            {
                animator.SetFloat(ReactionRate, clip.Rate);
                animator.Play(state, reactionLayer, clip.Start);
            }
            if (sync.IsOwner)
            {
                motor.SetReactionLock(clip.lockControls);
                if (clip.lockControls) sync.CancelActivate();
            }
            return true;
        }

        void UpdateReaction(float dt)
        {
            if (reactionLayer < 0) return;
            if (!signals.Grounded || sync.TeleportCount != reactionTeleport || animator == null ||
                !animator.isActiveAndEnabled || animator.runtimeAnimatorController != reactionController ||
                (reactionState == Stagger && sync.BaseFrame != null))
            {
                StopReaction();
                return;
            }

            bool falling = reactionState == FallForward || reactionState == FallBackward;
            float remaining = phaseEnd - Time.time;
            if (remaining <= 0f)
            {
                if (falling) StartPhase(reactionState == FallForward ? RiseProne : RiseSupine, true);
                else StopReaction();
                return;
            }

            AnimationTuning t = tuning != null ? tuning : defaults;
            float blend = Mathf.Min(t.reactionBlendSeconds, phaseDuration * 0.5f);
            float weight = Mathf.MoveTowards(animator.GetLayerWeight(reactionLayer), 1f, dt / blend);
            if (!falling)
            {
                float fade = reactionState == Stagger ? t.getUpBlendSeconds : blend;
                weight = Mathf.Min(weight, remaining / Mathf.Min(fade, phaseDuration * 0.5f));
            }
            animator.SetLayerWeight(reactionLayer, weight);
        }

        void StopReaction()
        {
            if (reactionLayer < 0) return;
            if (motor != null) motor.SetReactionLock(false);
            if (animator != null && animator.runtimeAnimatorController == reactionController && reactionLayer < animator.layerCount)
                animator.SetLayerWeight(reactionLayer, 0f);
            reactionLayer = -1;
        }

#if UNITY_EDITOR
        public bool CanPreview(AnimationTuning settings) => Application.isPlaying && isActiveAndEnabled &&
            tuning == settings && sync.IsSpawned && sync.IsOwner && motor.OnWalkableGround;

        [ContextMenu("Reacciones/Probar tropiezo por ataque")]
        public void PreviewStagger() => PreviewReaction(Stagger);

        [ContextMenu("Reacciones/Probar caída de frente")]
        public void PreviewForward() => PreviewReaction(FallForward);

        [ContextMenu("Reacciones/Probar caída de espaldas")]
        public void PreviewBackward() => PreviewReaction(FallBackward);

        [ContextMenu("Reacciones/Detener reacción")]
        public void PreviewStop() => StopReaction();

        void PreviewReaction(int state)
        {
            if (!CanPreview(tuning)) return;
            StopReaction();
            PlayReaction(state);
        }
#endif
    }
}
