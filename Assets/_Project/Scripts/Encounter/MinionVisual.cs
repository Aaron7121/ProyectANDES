using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;
using UnityEngine.Rendering;

namespace ANDES.Encounter
{
    /// <summary>
    /// Esbirro local (lo dibuja cada máquina a partir de <see cref="MinionSnapshot"/>): reutiliza el modelo del gólem del
    /// jefe y sus clips, escalado a la altura del escalador. El de tierra lleva un tinte terroso con musgo; el del cuerpo,
    /// basalto frío con liquen gris azulado. Sin colisionador: no se agarra ni se pisa. La pose sale solo del estado y
    /// del tiempo (ADR-002), así que todas las máquinas ven lo mismo sin replicar nada más. El aviso se lee sin color
    /// (GDD 8): en tierra se marca el barrido de la rodada y sobre el coloso aparece un anillo.
    /// </summary>
    sealed class MinionVisual
    {
        const int IgnoreRaycastLayer = 2;
        const int RingSegments = 40;
        const int ClipEmerge = 0, ClipWalk = 1, ClipAlert = 2, ClipAttack = 3, ClipShake = 4, ClipCount = 5;
        static readonly string[] FootNames =
        {
            "FrontLeftLower", "FrontRightLower", "FrontCenterLower", "HindLeftLower", "HindRightLower",
        };

        readonly GameObject root;
        readonly Transform anim;
        readonly Transform ringTransform;
        readonly LineRenderer ring;
        readonly MinionAura aura;
        SkinnedMeshRenderer skin;
        readonly bool ground;
        public bool Ground => ground;
        readonly float phaseOffset;
        readonly List<Transform> skeleton = new();
        readonly List<Vector3> restPositions = new();
        readonly List<Quaternion> restRotations = new();
        readonly List<Vector3> restScales = new();
        readonly List<(Transform bone, Vector3[] points)> soles = new();
        readonly AnimationClip[] clips = new AnimationClip[ClipCount];
        readonly AnimationClipPlayable[] playables = new AnimationClipPlayable[ClipCount];
        AnimationMixerPlayable mixer;
        PlayableGraph graph;
        bool hasGraph;

        public MinionVisual(Transform parent, string name, bool ground, MinionTuning tuning, Material alertMaterial,
                            int seed)
        {
            this.ground = ground;
            phaseOffset = seed * 1.7f;

            root = new GameObject(name) { layer = IgnoreRaycastLayer };
            root.transform.SetParent(parent, false);
            anim = new GameObject("Cuerpo") { layer = IgnoreRaycastLayer }.transform;
            anim.SetParent(root.transform, false);

            BuildModel(tuning);
            aura = new MinionAura(root.transform, tuning, seed);

            var ringObject = new GameObject("Anillo de aviso") { layer = IgnoreRaycastLayer };
            ringTransform = ringObject.transform;
            ringTransform.SetParent(root.transform, false);
            ring = ringObject.AddComponent<LineRenderer>();
            ring.useWorldSpace = false;
            ring.loop = true;
            ring.positionCount = RingSegments;
            SetOutline(1f, 0f);
            ring.numCapVertices = 0;
            ring.shadowCastingMode = ShadowCastingMode.Off;
            ring.receiveShadows = false;
            ring.sharedMaterial = alertMaterial;
            ring.enabled = false;
        }

        void SetOutline(float radius, float distance)
        {
            const int half = RingSegments / 2;
            for (int i = 0; i < RingSegments; i++)
            {
                bool front = i < half;
                float a = (front ? 0f : Mathf.PI) + (i % half) * Mathf.PI / (half - 1);
                ring.SetPosition(i, new Vector3(radius * Mathf.Cos(a), 0f,
                    radius * Mathf.Sin(a) + (front ? distance : 0f)));
            }
        }

        void BuildModel(MinionTuning tuning)
        {
            if (tuning == null || tuning.golemModel == null) return;

            GameObject instance = Object.Instantiate(tuning.golemModel, anim, false);
            instance.name = "Golem";
            instance.transform.localPosition = Vector3.zero;
            instance.transform.localRotation = Quaternion.identity;
            instance.transform.localScale = Vector3.one;

            Transform[] all = instance.GetComponentsInChildren<Transform>(true);
            foreach (Transform t in all)
            {
                if (t != null && t != instance.transform && t.name.StartsWith("Descanso_"))
                    Object.DestroyImmediate(t.gameObject);
            }
            foreach (Collider c in instance.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
            foreach (Animator a in instance.GetComponentsInChildren<Animator>(true)) Object.DestroyImmediate(a);
            foreach (Transform t in instance.GetComponentsInChildren<Transform>(true))
                t.gameObject.layer = IgnoreRaycastLayer;

            Transform skeletonRoot = FindDeep(instance.transform, "Esqueleto") ?? instance.transform;
            Animator animator = skeletonRoot.gameObject.AddComponent<Animator>();
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            animator.runtimeAnimatorController = null;

            skin = instance.GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (skin != null)
            {
                int slots = Mathf.Max(1, skin.sharedMesh != null ? skin.sharedMesh.subMeshCount : 1);
                if (tuning.golemMaterial != null)
                {
                    var materials = new Material[slots];
                    for (int i = 0; i < slots; i++) materials[i] = tuning.golemMaterial;
                    skin.sharedMaterials = materials;
                }
                skin.updateWhenOffscreen = true;
                skin.quality = SkinQuality.Bone4;
                skin.shadowCastingMode = ShadowCastingMode.On;

                var block = new MaterialPropertyBlock();
                block.SetColor("_StoneTint", ground ? tuning.groundStoneTint : tuning.bodyStoneTint);
                block.SetColor("_MossColor", ground ? tuning.groundMossColor : tuning.bodyMossColor);
                skin.SetPropertyBlock(block);
            }

            Vector3 center = Vector3.zero;
            float scale = 1f;
            if (skin != null)
            {
                // localBounds es la caja de descarte alrededor de Pelvis. La malla en reposo vive en otro espacio.
                Bounds bounds = skin.sharedMesh != null ? skin.sharedMesh.bounds : skin.localBounds;
                if (bounds.size.sqrMagnitude > 1e-6f)
                {
                    Matrix4x4 toModel = RelativeMatrix(skin.transform, instance.transform);
                    Vector3 min = Vector3.positiveInfinity;
                    Vector3 max = Vector3.negativeInfinity;
                    Vector3 c = bounds.center;
                    Vector3 e = bounds.extents;
                    for (int i = 0; i < 8; i++)
                    {
                        Vector3 corner = c + new Vector3(
                            (i & 1) == 0 ? -e.x : e.x,
                            (i & 2) == 0 ? -e.y : e.y,
                            (i & 4) == 0 ? -e.z : e.z);
                        Vector3 p = toModel.MultiplyPoint3x4(corner);
                        min = Vector3.Min(min, p);
                        max = Vector3.Max(max, p);
                    }
                    float rawHeight = max.y - min.y;
                    if (rawHeight > 0.05f)
                        scale = Mathf.Max(0.5f, tuning.visualHeight) / rawHeight;
                    center = new Vector3((min.x + max.x) * 0.5f, min.y, (min.z + max.z) * 0.5f);
                }
            }
            Quaternion orientation = Quaternion.Euler(0f, tuning.modelYawOffset, 0f);
            instance.transform.localRotation = orientation;
            instance.transform.localScale = Vector3.one * scale;
            instance.transform.localPosition = -(orientation * center) * scale;

            if (skin != null) CacheSoles(skin);

            foreach (Transform t in instance.GetComponentsInChildren<Transform>(true))
            {
                if (t == instance.transform) continue;
                skeleton.Add(t);
                restPositions.Add(t.localPosition);
                restRotations.Add(t.localRotation);
                restScales.Add(t.localScale);
            }

            clips[ClipEmerge] = tuning.awakenClip;
            clips[ClipWalk] = tuning.walkClip;
            clips[ClipAlert] = tuning.alertClip;
            clips[ClipAttack] = tuning.attackClip;
            clips[ClipShake] = tuning.shakeClip;
            bool anyClip = false;
            for (int i = 0; i < ClipCount; i++) anyClip |= clips[i] != null;
            if (skin == null || !anyClip) return;

            graph = PlayableGraph.Create($"{root.name}.MinionClips");
            graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            mixer = AnimationMixerPlayable.Create(graph, ClipCount);
            for (int i = 0; i < ClipCount; i++)
            {
                mixer.SetInputWeight(i, 0f);
                if (clips[i] == null) continue;
                AnimationClipPlayable playable = AnimationClipPlayable.Create(graph, clips[i]);
                playable.SetApplyFootIK(false);
                graph.Connect(playable, 0, mixer, i);
                playables[i] = playable;
            }
            AnimationPlayableOutput output = AnimationPlayableOutput.Create(graph, "Pose", animator);
            output.SetSourcePlayable(mixer);
            graph.Play();
            hasGraph = true;
        }

        static Transform FindDeep(Transform root, string name)
        {
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindDeep(root.GetChild(i), name);
                if (found != null) return found;
            }
            return null;
        }

        static Matrix4x4 RelativeMatrix(Transform from, Transform toRoot)
        {
            Matrix4x4 m = Matrix4x4.identity;
            for (Transform t = from; t != null && t != toRoot; t = t.parent)
                m = Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale) * m;
            return m;
        }

        public void Show(in MinionSnapshot s, double now, MinionTuning tuning)
        {
            if (tuning == null || !s.Active)
            {
                Hide();
                return;
            }
            if (!root.activeSelf) root.SetActive(true);

            root.transform.position = s.Position;
            root.transform.rotation = Quaternion.Euler(0f, s.Yaw, 0f);
            root.transform.localScale = Vector3.one;
            anim.localPosition = Vector3.zero;
            anim.localRotation = Quaternion.identity;
            anim.localScale = Vector3.one;

            float t = Mathf.Max(0f, (float)(now - s.Since));
            float u = Progress(s, now);
            float curl = 0f, spin = 0f;
            if (ground)
            {
                float duration = Mathf.Min(tuning.curlSeconds, (float)(s.Until - s.Since));
                float endAngle = tuning.groundAttackRange / tuning.rollRadius;
                if (s.Phase == MinionPhase.Telegraph)
                    curl = Mathf.SmoothStep(1f, 0f, (float)(s.Until - now) / duration);
                else if (s.Phase == MinionPhase.Rolling)
                {
                    curl = 1f;
                    spin = u * endAngle;
                }
                else if (s.Phase is MinionPhase.Recover or MinionPhase.Stagger && duration > 0f)
                {
                    // Termina la vuelta mientras sigue recogido y luego planta de nuevo las patas.
                    float exit = Mathf.Clamp01(t / duration);
                    float turn = 2f * Mathf.PI;
                    spin = Mathf.Lerp(endAngle, Mathf.Ceil(endAngle / turn) * turn, Mathf.SmoothStep(0f, 1f, exit * 2f));
                    curl = Mathf.SmoothStep(1f, 0f, exit * 2f - 1f);
                }
            }
            aura.Show(s, tuning, curl, spin);
            if (skin != null) skin.enabled = curl < 1f || !aura.HasCore;
            float range = ground ? tuning.groundAttackRange : tuning.bodyAttackRange;
            bool showRing = false;
            float ringRadius = 0f;
            Color ringColor = tuning.alertColor;

            switch (s.Phase)
            {
                case MinionPhase.Emerging:
                {
                    float e = Mathf.SmoothStep(0f, 1f, u);
                    PoseNormalized(ClipEmerge, u);
                    if (ground)
                    {
                        anim.localPosition = new Vector3(Mathf.Sin(t * 26f) * 0.035f * (1f - e),
                            -tuning.visualHeight * (1f - e), 0f);
                        anim.localRotation = Quaternion.Euler(0f, Mathf.Sin(t * 18f) * 8f * (1f - e), 0f);
                    }
                    else
                    {
                        anim.localScale = Vector3.one * Mathf.Lerp(0.2f, 1f, e);
                        anim.localPosition = new Vector3(0f, -0.35f * (1f - e), 0f);
                        anim.localRotation = Quaternion.Euler(Mathf.Sin(t * 22f) * 10f * (1f - e), 0f, 0f);
                    }
                    showRing = true;
                    ringRadius = Mathf.Lerp(0.35f, 0.7f, e);
                    ringColor.a *= 0.55f + 0.25f * Mathf.Sin(t * 10f);
                    break;
                }
                case MinionPhase.Chase:
                {
                    float stride = Mathf.Max(0.1f, tuning.walkStrideMeters);
                    float cycle = s.WalkMeters / stride + phaseOffset;
                    PoseNormalized(ClipWalk, cycle - Mathf.Floor(cycle));
                    GroundModel();
                    break;
                }
                case MinionPhase.Telegraph:
                {
                    float p = Mathf.SmoothStep(0f, 1f, u);
                    float tremble = Mathf.Sin(t * 42f) * 0.03f * p;
                    PoseNormalized(ground ? ClipAlert : ClipAttack, ground ? p : p * tuning.strikeFraction);
                    anim.localPosition = new Vector3(tremble, 0f, ground ? -0.08f * p : 0f);
                    anim.localRotation = Quaternion.Euler(ground ? 0f : -6f * p, 0f, tremble * 120f);
                    GroundModel();
                    showRing = true;
                    ringRadius = range * (0.96f + 0.04f * Mathf.Sin(t * 14f));
                    ringColor.a = Mathf.Lerp(0.45f, 0.95f, 0.5f + 0.5f * Mathf.Sin(t * 12f));
                    break;
                }
                case MinionPhase.Rolling:
                    PoseNormalized(ClipAlert, 1f);
                    GroundModel();
                    break;
                case MinionPhase.Recover:
                {
                    float p = Mathf.SmoothStep(0f, 1f, u);
                    if (ground) PoseNormalized(ClipAlert, 1f - p);
                    else PoseNormalized(ClipAttack, Mathf.Lerp(tuning.strikeFraction, 1f, p));
                    GroundModel();
                    break;
                }
                case MinionPhase.Stagger:
                {
                    float sway = Mathf.Sin(t * 7f + phaseOffset);
                    float sway2 = Mathf.Sin(t * 5.1f + phaseOffset * 2f);
                    PoseNormalized(ClipAlert, Mathf.Lerp(0.12f, 1f, curl));
                    anim.localRotation = Quaternion.Euler(12f * sway2, Mathf.Sin(t * 3f) * 10f, 14f * sway);
                    anim.localPosition = new Vector3(0f, Mathf.Abs(sway2) * 0.04f, 0f);
                    GroundModel();
                    break;
                }
                case MinionPhase.Falling:
                {
                    float f = Mathf.SmoothStep(0f, 1f, u);
                    PoseNormalized(ClipShake, u);
                    if (ground)
                    {
                        anim.localPosition = new Vector3(Mathf.Sin(t * 30f) * 0.04f * (1f - f),
                            -tuning.visualHeight * 0.95f * f, 0f);
                        anim.localRotation = Quaternion.Euler(25f * f, t * 160f * (1f - f), 15f * f);
                    }
                    else
                    {
                        anim.localPosition = new Vector3(0f, -0.3f * f - 1.4f * f * f, 1.5f * f);
                        anim.localRotation = Quaternion.Euler(95f * f, 0f, 25f * f);
                    }
                    break;
                }
                default:
                    Hide();
                    return;
            }

            if (curl > 0f)
            {
                // El giro se aplica alrededor del centro del cuerpo, nunca alrededor de las plantas.
                float diameter = 2f * tuning.rollRadius;
                Vector3 folded = tuning.curlScale * (diameter / tuning.visualHeight);
                Quaternion rotation = Quaternion.AngleAxis(spin * Mathf.Rad2Deg, Vector3.right);
                Vector3 pivot = Vector3.up * (tuning.visualHeight * 0.5f);
                Vector3 offset = Vector3.up * tuning.rollRadius + rotation * Vector3.Scale(anim.localPosition - pivot, folded);
                anim.localPosition = Vector3.Lerp(anim.localPosition, offset, curl);
                anim.localScale = Vector3.Lerp(Vector3.one, folded, curl);
                anim.localRotation = rotation * Quaternion.Slerp(anim.localRotation, Quaternion.identity, curl);
            }
            ring.enabled = showRing;
            if (showRing)
            {
                ringTransform.localPosition = new Vector3(0f, 0.04f, 0f);
                ringTransform.localRotation = Quaternion.identity;
                bool sweep = ground && s.Phase == MinionPhase.Telegraph;
                SetOutline(sweep ? tuning.groundDodgeMargin : ringRadius, sweep ? range : 0f);
                ringTransform.localScale = Vector3.one;
                ring.widthMultiplier = ground ? 0.07f : 0.06f;
                ring.startColor = ringColor;
                ring.endColor = ringColor;
            }
        }

        void PoseNormalized(int clipIndex, float normalized)
        {
            AnimationClip clip = clips[clipIndex];
            if (clip == null || clip.length <= 0f)
            {
                Pose(-1, 0f);
                return;
            }
            Pose(clipIndex, Mathf.Clamp01(normalized) * clip.length);
        }

        // Guarda los vértices bajos en el espacio de cada pata. No hace BakeMesh ni lee pesos por frame.
        void CacheSoles(SkinnedMeshRenderer skin)
        {
            Mesh mesh = skin.sharedMesh;
            if (mesh == null || !mesh.isReadable) return;
            var vertices = mesh.vertices;
            var weights = mesh.boneWeights;
            var bind = mesh.bindposes;
            var bones = skin.bones;
            for (int b = 0; b < bones.Length; b++)
            {
                if (bones[b] == null || System.Array.IndexOf(FootNames, bones[b].name) < 0) continue;
                var points = new List<Vector3>();
                for (int i = 0; i < weights.Length; i++)
                {
                    if (weights[i].boneIndex0 != b) continue;
                    points.Add(bind[b].MultiplyPoint3x4(vertices[i]));
                }
                if (points.Count > 0) soles.Add((bones[b], points.ToArray()));
            }
        }

        void GroundModel()
        {
            if (soles.Count == 0) return;
            float lowest = float.MaxValue;
            foreach (var (bone, points) in soles)
            {
                Matrix4x4 m = RelativeMatrix(bone, root.transform);
                foreach (Vector3 p in points)
                    lowest = Mathf.Min(lowest, m.m10 * p.x + m.m11 * p.y + m.m12 * p.z + m.m13);
            }
            anim.localPosition -= Vector3.up * lowest;
        }

        void Pose(int clipIndex, float time)
        {
            for (int i = 0; i < skeleton.Count; i++)
            {
                Transform t = skeleton[i];
                if (t == null) continue;
                t.localPosition = restPositions[i];
                t.localRotation = restRotations[i];
                t.localScale = restScales[i];
            }
            if (!hasGraph) return;

            for (int i = 0; i < ClipCount; i++)
            {
                if (!playables[i].IsValid()) continue;
                mixer.SetInputWeight(i, i == clipIndex ? 1f : 0f);
                if (i == clipIndex)
                    playables[i].SetTime(Mathf.Clamp(time, 0f, clips[i].length));
            }
            graph.Evaluate(0f);
        }

        public void Hide()
        {
            if (root == null) return;
            if (!root.activeSelf) return;
            aura.Clear();
            root.SetActive(false);
        }

        public void Destroy()
        {
            if (graph.IsValid()) graph.Destroy();
            aura.Destroy();
            if (root != null) Object.Destroy(root);
        }

        static float Progress(in MinionSnapshot s, double now)
        {
            double span = s.Until - s.Since;
            if (double.IsInfinity(span) || double.IsNaN(span) || span <= 0.0) return 0f;
            return Mathf.Clamp01((float)((now - s.Since) / span));
        }
    }
}
