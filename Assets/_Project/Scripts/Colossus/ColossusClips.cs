using System;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace ANDES.Colossus
{
    /// <summary>
    /// Clips hechos a mano del coloso gólem (ADR-017: se muestrean con un PlayableGraph en modo manual, a la hora del
    /// servidor). Corre justo después de <see cref="ColossusBody"/>, que sigue llevando el estado, las reglas, la Sacudida
    /// y el circuito; esto solo sustituye la pose procedural por la del clip que toca:
    /// <list type="bullet">
    /// <item>Calma: el primer frame de Despertar (tumbado). Despertar: su aviso y levantarse, estirados a los segundos de
    /// la máquina de estados. Resolución: Despertar al revés.</item>
    /// <item>Caminata y Caos: Caminar, con el ciclo por metros recorridos (las pezuñas no patinan aunque frene o pare).</item>
    /// <item>Sacudida: Sacudida o Ataque1 (alternan según la hora de inicio), con sus tres tercios en el aviso, la
    /// Sacudida y el enderezarse del horario de la semilla.</item>
    /// </list>
    /// La pelvis recibe encima la posición y el rumbo del circuito, como en <see cref="ColossusBody"/>. Todo sale del
    /// estado replicado y de la hora, así que todas las máquinas ven la misma pose (ADR-002).
    /// </summary>
    [DefaultExecutionOrder(-999)]
    [RequireComponent(typeof(ColossusBody))]
    public sealed class ColossusClips : MonoBehaviour
    {
        const int Walk = 0, Shake = 1, Attack = 2, Awaken = 3, Count = 4;

        [SerializeField, Tooltip("Animator sin controlador en la raíz del modelo (el padre de «Esqueleto»).")]
        Animator animator;

        [SerializeField] AnimationClip walkClip, shakeClip, attackClip, awakenClip;

        [SerializeField, Tooltip("Metros que avanza el coloso en un ciclo de Caminar, a tamaño 1 (zancada del clip).")]
        float strideMeters = 3f;

        [SerializeField, Tooltip("Segundos del aviso al principio de Despertar (tumbado, alza la cabeza); el resto del clip " +
                                 "es levantarse.")]
        float awakenTelegraphClipSeconds = 3f;

        [SerializeField, Tooltip("Segundos de mezcla al entrar y salir de un clip.")]
        float blendSeconds = 0.6f;

        [SerializeField, Tooltip("Hueso raíz del esqueleto: recibe la posición y el rumbo del circuito.")]
        Transform pelvis;

        [SerializeField, Tooltip("Todos los huesos del modelo, con su posición local de reposo a tamaño 1.")]
        Transform[] skeleton = Array.Empty<Transform>();

        [SerializeField] Vector3[] restPositions = Array.Empty<Vector3>();

        [SerializeField, Tooltip("Puntos extremos de la malla (suelas, vientre, púas), en el espacio de su hueso a tamaño 1. " +
            "Cada frame el modelo se baja o se sube para que el más bajo toque el suelo. Los mide el montador del gólem.")]
        Vector3[] groundPoints = Array.Empty<Vector3>();

        [SerializeField, Tooltip("Índice en «skeleton» del hueso de cada punto de groundPoints.")]
        int[] groundBones = Array.Empty<int>();

        ColossusBody body;
        PlayableGraph graph;
        AnimationClipPlayable[] playables;
        AnimationMixerPlayable mixer;
        readonly float[] weights = new float[Count];
        readonly double[] times = new double[Count];
        Quaternion[] scratch;

        void Awake()
        {
            body = GetComponent<ColossusBody>();
            scratch = new Quaternion[ColossusSkeleton.Count];
            if (animator == null || walkClip == null || shakeClip == null || attackClip == null || awakenClip == null)
            {
                Debug.LogWarning($"[{nameof(ColossusClips)}] {name}: faltan el Animator o algún clip.", this);
                enabled = false;
                return;
            }
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate; // los colliders se mueven aunque no se vea
            graph = PlayableGraph.Create($"{name}.Clips");
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            mixer = AnimationMixerPlayable.Create(graph, Count);
            playables = new AnimationClipPlayable[Count];
            AnimationClip[] clips = { walkClip, shakeClip, attackClip, awakenClip };
            for (int i = 0; i < Count; i++)
            {
                playables[i] = AnimationClipPlayable.Create(graph, clips[i]);
                playables[i].SetApplyFootIK(false);
                graph.Connect(playables[i], 0, mixer, i);
            }
            AnimationPlayableOutput.Create(graph, "Pose", animator).SetSourcePlayable(mixer);
            graph.Play();
        }

        void OnDestroy()
        {
            if (graph.IsValid()) graph.Destroy();
        }

        void Update()
        {
            if (!graph.IsValid() || body == null) return;
            ColossusState s = body.State;
            double time = body.SampleTime;
            Choose(s, time);

            for (int i = 0; i < skeleton.Length && i < restPositions.Length; i++)
                if (skeleton[i] != null) skeleton[i].localPosition = restPositions[i];
            for (int i = 0; i < Count; i++)
            {
                playables[i].SetTime(times[i]);
                mixer.SetInputWeight(i, weights[i]);
            }
            graph.Evaluate(0f);

            float size = body.Size;
            if (!Mathf.Approximately(size, 1f))
                foreach (Transform t in skeleton)
                    if (t != null) t.localPosition *= size;

            PlaceOnCircuit(s, time);
            Ground(size);
            Physics.SyncTransforms();
        }

        // Pesos y horas de cada clip para el estado y la hora del servidor.
        void Choose(in ColossusState s, double time)
        {
            Array.Clear(weights, 0, Count);
            Array.Clear(times, 0, Count);
            ColossusStates states = body.States;
            double awakenEnd = awakenClip.length;
            if (states == null)
            {
                Set(Awaken, 1f, awakenEnd);
                return;
            }

            bool before = time < s.StartTime && s.FromPhase != s.Phase;
            ColossusPhase phase = before ? s.FromPhase : s.Phase;
            double start = before ? s.FromStartTime : s.StartTime;
            double tau = Math.Max(0.0, time - start);
            float blend = Mathf.Max(0.01f, blendSeconds);

            switch (phase)
            {
                case ColossusPhase.Calm:
                    Set(Awaken, 1f, 0.0);
                    break;
                case ColossusPhase.Awaken:
                {
                    double tel = Math.Max(0.01, states.Lie.TelegraphSeconds), rise = Math.Max(0.01, states.Lie.RiseSeconds);
                    double a = Math.Min(awakenTelegraphClipSeconds, awakenEnd);
                    double clip = tau < tel ? a * tau / tel : a + (awakenEnd - a) * Math.Min(1.0, (tau - tel) / rise);
                    Set(Awaken, 1f, clip);
                    break;
                }
                case ColossusPhase.Walk:
                case ColossusPhase.Chaos:
                {
                    double walked = ColossusWalk.Sample(body.Walk, body.Circuit.Length,
                        states.WalkElapsed(phase, start, time)).Distance;
                    float fromAwaken = phase == ColossusPhase.Chaos ? 1f - Mathf.Clamp01((float)(tau / blend)) : 0f;
                    Set(Walk, 1f - fromAwaken, WalkTime(walked));
                    Set(Awaken, fromAwaken, awakenEnd);
                    break;
                }
                case ColossusPhase.Resolution:
                {
                    double walked = ColossusWalk.Sample(body.Walk, body.Circuit.Length,
                        states.WalkElapsed(s.FromPhase, s.FromStartTime, start)).Distance;
                    double lie = Math.Max(0.01, body.Walk.RampSeconds + body.Walk.SettleSeconds + states.Lie.LieSeconds);
                    float k = ColossusWalk.SmoothStep(Math.Min(1.0, tau / lie));
                    float leaving = Mathf.Clamp01((float)(tau / Math.Max(blend, body.Walk.RampSeconds)));
                    Set(Walk, 1f - leaving, WalkTime(walked));
                    Set(Awaken, leaving, awakenEnd * (1f - k));
                    break;
                }
                default: // reposo y pose de prueba: de pie
                    Set(Awaken, 1f, awakenEnd);
                    break;
            }

            // Sacudida encima: sustituye a lo de debajo con una mezcla al entrar y al salir.
            ColossusShakeSample shake = body.CurrentShake;
            if (shake.Stage == ColossusShakeStage.None) return;
            ColossusShakeParams p = states.Shake;
            double u = Math.Max(0.0, time - shake.Start);
            double total = Math.Max(0.01, p.TotalSeconds);
            float w = Mathf.Clamp01((float)(Math.Min(u, total - u) / blend));
            int which = ((long)Math.Floor(shake.Start) & 1) == 0 ? Shake : Attack;
            AnimationClip c = which == Shake ? shakeClip : attackClip;
            double third = c.length / 3.0;
            double tel2 = Math.Max(0.01, p.TelegraphSeconds), dur = Math.Max(0.01, p.ShakeSeconds),
                rec = Math.Max(0.01, p.RecoverySeconds);
            double ct = u < tel2 ? third * u / tel2
                : u < tel2 + dur ? third + third * (u - tel2) / dur
                : 2.0 * third + third * Math.Min(1.0, (u - tel2 - dur) / rec);
            for (int i = 0; i < Count; i++) weights[i] *= 1f - w;
            Set(which, w, ct);
        }

        void Set(int clip, float weight, double clipTime)
        {
            weights[clip] += weight;
            times[clip] = clipTime;
        }

        double WalkTime(double walked)
        {
            double stride = Math.Max(0.01, strideMeters * body.Size);
            double cycle = walked / stride;
            return (cycle - Math.Floor(cycle)) * walkClip.length;
        }

        // Posición y rumbo del circuito (los mismos que usa ColossusBody), aplicados a la pelvis en el espacio de la raíz.
        void PlaceOnCircuit(in ColossusState s, double time)
        {
            if (pelvis == null) return;
            body.GetPoseAt(s, time, scratch, out Vector3 bodyPosition, out float bodyYaw, out _);
            bodyPosition.y = 0f;
            Quaternion yaw = Quaternion.Euler(0f, bodyYaw, 0f);
            Transform root = body.transform, parent = pelvis.parent;
            Matrix4x4 toRoot = root.worldToLocalMatrix * parent.localToWorldMatrix;
            Quaternion parentInRoot = Quaternion.Inverse(root.rotation) * parent.rotation;
            Vector3 p = bodyPosition + yaw * toRoot.MultiplyPoint3x4(pelvis.localPosition);
            Quaternion q = yaw * (parentInRoot * pelvis.localRotation);
            pelvis.localPosition = toRoot.inverse.MultiplyPoint3x4(p);
            pelvis.localRotation = Quaternion.Inverse(parentInRoot) * q;
        }

        // Apoya el modelo en el suelo de la raíz (y = 0): el clip no garantiza que una pata toque el suelo en todo el ciclo,
        // y tumbado lo que apoya es el vientre. Sale solo de la pose de este frame, así que es igual en todas las máquinas.
        void Ground(float size)
        {
            if (pelvis == null || groundPoints.Length == 0) return;
            Transform root = body.transform;
            float lowest = float.MaxValue;
            for (int i = 0; i < groundPoints.Length; i++)
            {
                int b = groundBones[i];
                if (b < 0 || b >= skeleton.Length || skeleton[b] == null) continue;
                float y = root.InverseTransformPoint(skeleton[b].TransformPoint(groundPoints[i] * size)).y;
                if (y < lowest) lowest = y;
            }
            if (lowest < float.MaxValue) pelvis.position -= root.up * lowest;
        }

#if UNITY_EDITOR
        /// <summary>Lo llama el montador del gólem (editor): huesos, reposo y clips.</summary>
        public void Configure(Animator modelAnimator, Transform rootBone, Transform[] bones, AnimationClip walk,
            AnimationClip shake, AnimationClip attack, AnimationClip awaken, float stride, Vector3[] ground,
            int[] groundBoneIndices)
        {
            groundPoints = ground;
            groundBones = groundBoneIndices;
            animator = modelAnimator;
            pelvis = rootBone;
            skeleton = bones;
            restPositions = new Vector3[bones.Length];
            for (int i = 0; i < bones.Length; i++) restPositions[i] = bones[i].localPosition;
            walkClip = walk;
            shakeClip = shake;
            attackClip = attack;
            awakenClip = awaken;
            strideMeters = stride;
        }
#endif
    }
}
