using System;
using ANDES.Colossus;
using ANDES.Core;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Encounter
{
    /// <summary>
    /// Esbirros del coloso (mini gólems), con autoridad del anfitrión (ADR-002). Vive en el prefab del coloso. El
    /// anfitrión decide cuándo aparecen, a quién persiguen y cuándo empujan; publica cuatro puestos fijos en una lista de
    /// red y cada máquina los dibuja en local. Los esbirros no son NetworkObjects ni replican huesos.
    /// <para>Calendario (aprobado): 1 tierra al iniciar Despertar, 1 cuerpo en el primer agarre al coloso, 1 tierra al
    /// completarse el primer punto débil y 1 cuerpo al completarse el segundo. Cupos: 2 jugadores 1+1, 3 jugadores 1+2,
    /// 4 jugadores 2+2 (<see cref="MinionRoster"/>).</para>
    /// <para>Los de tierra solo atacan en el suelo; los del cuerpo, agarrados a lomo/cuello/cabeza (nunca a las patas).
    /// El empujón del cuerpo lleva Detach en <see cref="ClimberHit"/>: el dueño se suelta, no puede reengancharse unos
    /// segundos y la carga del punto débil se corta en el anfitrión. El empuje no hace daño directo; la caída usa la vida
    /// de siempre.</para>
    /// <para>Derrotados: los de tierra quedan enterrados por un golpe dirigido del coloso; los del cuerpo resbalan si
    /// fallan el empujón y los tira una Sacudida. No vuelven hasta reiniciar.</para>
    /// </summary>
    [RequireComponent(typeof(ColossusBody), typeof(WeakPoints))]
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(20)]
    public class MinionDirector : NetworkBehaviour
    {
        struct Runtime
        {
            public MinionSnapshot Snapshot;
            public ColossusBone Anchor;
            public Vector3 LastAnchor;
            public double AttackReadyAt;
            public bool Active;
        }

        [SerializeField, Tooltip("Asset MinionTuning (Assets/_Project/Tuning). Mismo asset en todas las máquinas.")]
        MinionTuning tuning;

        [SerializeField, Tooltip("Depuración: escribe en la consola del anfitrión cada aparición, golpe, fallo y derrota.")]
        bool logEvents = true;

        readonly MinionRoster roster = new();
        readonly Runtime[] runtime = new Runtime[MinionRules.SlotCount];
        readonly MinionSlot[] pending = new MinionSlot[MinionRules.SlotCount];
        readonly bool[] pointDone = new bool[8];
        NetworkList<MinionSnapshot> minions;
        ColossusBody body;
        WeakPoints weakPoints;
        MinionVisual[] visuals = Array.Empty<MinionVisual>();
        Material alertMat;
        bool everGripped;
        int everActivePoints;
        bool wasShaking;
        bool loggedAwake;
        double lastHostTime;

        public MinionTuning Tuning => tuning;

        public int ActiveCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < runtime.Length; i++)
                    if (runtime[i].Active && runtime[i].Snapshot.Active) n++;
                return n;
            }
        }

        void Awake()
        {
            body = GetComponent<ColossusBody>();
            weakPoints = GetComponent<WeakPoints>();
            minions = new NetworkList<MinionSnapshot>();
            if (tuning == null)
                Debug.LogWarning($"[{nameof(MinionDirector)}] Falta asignar MinionTuning en el prefab.", this);
        }

        public override void OnNetworkSpawn()
        {
            if (IsServer)
            {
                minions.Clear();
                for (int i = 0; i < MinionRules.SlotCount; i++) minions.Add(default);
                EventBus.Subscribe<GroundImpact>(OnGroundImpact);
                ResetEncounter(); // el coloso suele empezar en Calma
            }
            BuildVisuals();
        }

        public override void OnNetworkDespawn()
        {
            EventBus.Unsubscribe<GroundImpact>(OnGroundImpact);
            DestroyVisuals();
        }

        public override void OnDestroy()
        {
            DestroyVisuals();
            DestroyMaterial(alertMat);
        }

        // Después de ColossusBody y WeakPoints: lee la fase, la Sacudida y los puntos ya actualizados en este frame.
        void Update()
        {
            if (!IsSpawned || tuning == null)
            {
                HideAll();
                return;
            }
            double now = body.SampleTime;
            ColossusPhase phase = ColossusStates.PhaseAt(body.State, now);
            if (IsServer) StepHost(now, phase);
            ShowVisuals(now);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Anfitrión

        void StepHost(double now, ColossusPhase phase)
        {
            if (minions.Count < MinionRules.SlotCount) return;

            if (phase is not (ColossusPhase.Awaken or ColossusPhase.Chaos))
            {
                ResetEncounter();
                Publish();
                return;
            }

            float dt = Mathf.Clamp((float)(now - lastHostTime), 0f, 0.05f);
            if (dt <= 0f) dt = Mathf.Min(Time.deltaTime, 0.05f);
            lastHostTime = now;

            if (!loggedAwake && phase == ColossusPhase.Awaken)
            {
                loggedAwake = true;
                Log("el coloso despierta: aparece el primer esbirro de tierra");
            }

            // Primer agarre/escalada de este encuentro (cualquier parte del coloso).
            for (int i = 0; i < ClimberRegistry.All.Count; i++)
            {
                IClimberView climber = ClimberRegistry.All[i];
                if (!climber.IsIncapacitated && climber.TryGetGrip(out Transform frame, out _) &&
                    frame != null && frame.IsChildOf(body.Root))
                {
                    everGripped = true;
                    break;
                }
            }

            // Puntos débiles distintos que ya estuvieron activos (se conserva aunque luego se apague su ventana).
            int count = Mathf.Min(weakPoints.Count, pointDone.Length);
            for (int i = 0; i < count; i++)
                if (weakPoints[i].Stage == WeakPointStage.Active) pointDone[i] = true;
            int done = 0;
            for (int i = 0; i < pointDone.Length; i++)
                if (pointDone[i]) done++;
            everActivePoints = Mathf.Max(everActivePoints, done);

            int spawnCount = roster.Step(true, everGripped, everActivePoints, ClimberRegistry.All.Count, pending);
            for (int i = 0; i < spawnCount; i++) Spawn(pending[i], now);

            // La Sacudida tira a los esbirros del cuerpo que estén activos.
            bool shaking = body.CurrentShake.Stage == ColossusShakeStage.Shake;
            if (shaking && !wasShaking) DefeatBodyMinions(now, "Sacudida");
            wasShaking = shaking;

            for (int i = 0; i < runtime.Length; i++)
            {
                if (!runtime[i].Active) continue;
                StepOne(i, now, dt);
            }
            Publish();
        }

        void ResetEncounter()
        {
            roster.Reset();
            everGripped = false;
            everActivePoints = 0;
            wasShaking = false;
            loggedAwake = false;
            lastHostTime = 0.0;
            Array.Clear(pointDone, 0, pointDone.Length);
            for (int i = 0; i < runtime.Length; i++)
                runtime[i] = default;
        }

        void Spawn(MinionSlot slot, double now)
        {
            int index = (int)slot;
            MinionKind kind = MinionRules.KindOf(slot);
            if (tuning == null) return;

            Runtime r = default;
            r.Active = true;
            r.AttackReadyAt = now;
            r.Snapshot.Kind = kind;
            r.Snapshot.Phase = MinionPhase.Emerging;
            r.Snapshot.Since = now;
            r.Snapshot.Until = now + tuning.emergeSeconds;
            r.Snapshot.Variant = (byte)(index == 3 ? 1 : 0);

            if (kind == MinionKind.Ground)
            {
                r.Snapshot.Position = GroundSpawnPoint(out Vector3 lookAt);
                r.Snapshot.Yaw = YawTowards(r.Snapshot.Position, lookAt);
            }
            else
            {
                r.Anchor = ColossusBone.Pelvis;
                r.Snapshot.Position = BodySpawnPoint(index == (int)MinionSlot.BodyTwo ? 1 : 0);
                r.LastAnchor = body.Bone(r.Anchor) != null ? body.Bone(r.Anchor).position : body.Root.position;
                r.Snapshot.Yaw = body.Root.eulerAngles.y;
            }

            runtime[index] = r;
            Log($"{SlotName(slot)} aparece en {r.Snapshot.Position} ({tuning.emergeSeconds:0.0} s de aviso)");
        }

        void StepOne(int index, double now, float dt)
        {
            ref Runtime r = ref runtime[index];
            MinionSnapshot s = r.Snapshot;
            bool isBody = s.Kind == MinionKind.Body;

            // Los del cuerpo acompañan el movimiento del coloso (la pelvis lleva todo el esqueleto).
            if (isBody && s.Phase != MinionPhase.Falling && s.Phase != MinionPhase.Inactive)
            {
                Transform anchor = body.Bone(r.Anchor);
                if (anchor != null)
                {
                    Vector3 delta = anchor.position - r.LastAnchor;
                    s.Position += delta;
                    r.LastAnchor = anchor.position;
                }
            }

            switch (s.Phase)
            {
                case MinionPhase.Emerging:
                    if (now >= s.Until) Enter(ref s, MinionPhase.Chase, now);
                    break;

                case MinionPhase.Chase:
                    if (isBody) StepBodyChase(ref r, ref s, now, dt);
                    else StepGroundChase(ref r, ref s, now, dt);
                    break;

                case MinionPhase.Telegraph:
                    if (now >= s.Until)
                    {
                        if (isBody) ResolveBodyStrike(ref r, ref s, now);
                        else ResolveGroundStrike(ref r, ref s, now);
                    }
                    break;

                case MinionPhase.Recover:
                case MinionPhase.Stagger:
                    if (now >= s.Until) Enter(ref s, MinionPhase.Chase, now);
                    break;

                case MinionPhase.Falling:
                    if (now >= s.Until)
                    {
                        s = default;
                        r = default;
                        break;
                    }
                    break;
            }

            if (r.Active) r.Snapshot = s;
        }

        void StepGroundChase(ref Runtime r, ref MinionSnapshot s, double now, float dt)
        {
            if (!TryFindGroundTarget(s.Position, out IClimberView view, out Vector3 center))
            {
                s.Target = 0;
                return;
            }

            s.Target = view.OwnerClientId;
            Vector3 delta = center - s.Position;
            delta.y = 0f;
            float distance = delta.magnitude;
            s.Yaw = YawTowards(s.Position, center);

            if (distance <= tuning.groundAttackRange && now >= r.AttackReadyAt)
            {
                Log($"{SlotName(MinionSlot.GroundOne)} avisa a {view.OwnerClientId} ({tuning.groundTelegraphSeconds:0.0} s)");
                Enter(ref s, MinionPhase.Telegraph, now, tuning.groundTelegraphSeconds);
                return;
            }

            if (distance > Mathf.Max(0.05f, tuning.groundAttackRange * 0.6f) && tuning.groundSpeed > 0f)
            {
                Vector3 step = delta / distance * (tuning.groundSpeed * dt);
                s.Position += step;
            }
        }

        void StepBodyChase(ref Runtime r, ref MinionSnapshot s, double now, float dt)
        {
            if (!TryFindBodyTarget(s.Position, out IClimberView view, out Vector3 center, out _))
            {
                s.Target = 0;
                return;
            }

            s.Target = view.OwnerClientId;
            Vector3 delta = center - s.Position;
            float distance = delta.magnitude;
            s.Yaw = YawTowards(s.Position, center);

            if (distance <= tuning.bodyAttackRange && now >= r.AttackReadyAt)
            {
                Log($"{SlotName(MinionSlot.BodyOne)} avisa a {view.OwnerClientId} ({tuning.bodyTelegraphSeconds:0.0} s)");
                Enter(ref s, MinionPhase.Telegraph, now, tuning.bodyTelegraphSeconds);
                return;
            }

            if (distance > Mathf.Max(0.05f, tuning.bodyAttackRange * 0.5f) && tuning.bodySpeed > 0f)
                s.Position = Vector3.MoveTowards(s.Position, center, tuning.bodySpeed * dt);
        }

        void ResolveGroundStrike(ref Runtime r, ref MinionSnapshot s, double now)
        {
            bool hit = false;
            IClimberView view = ClimberRegistry.Find(s.Target);
            if (view is IImpactTarget target)
            {
                bool valid = MinionRules.CanGroundTarget(view.IsIncapacitated, target.OnGround, target.Riding(body.Root));
                Vector3 center = target.ImpactCenter;
                Vector3 delta = center - s.Position;
                delta.y = 0f;
                float distance = delta.magnitude;
                hit = MinionRules.StrikeConnects(valid, distance, tuning.groundAttackRange, tuning.groundDodgeMargin);
                if (hit)
                {
                    Vector3 dir = distance > 1e-3f ? delta / distance : Quaternion.Euler(0f, s.Yaw, 0f) * Vector3.forward;
                    EventBus.Publish(new ClimberHit
                    {
                        ClientId = s.Target, Damage = 0f, Push = dir * tuning.groundPushSpeed,
                    });
                    Log($"{SlotName(MinionSlot.GroundOne)} empuja a {s.Target} sin daño");
                }
            }

            if (hit)
            {
                r.AttackReadyAt = now + tuning.groundCooldownSeconds;
                Enter(ref s, MinionPhase.Recover, now, tuning.groundRecoverySeconds);
            }
            else
            {
                Log($"{SlotName(MinionSlot.GroundOne)} falla y tropieza {tuning.groundStaggerSeconds:0.0} s");
                Enter(ref s, MinionPhase.Stagger, now, tuning.groundStaggerSeconds);
            }
        }

        void ResolveBodyStrike(ref Runtime r, ref MinionSnapshot s, double now)
        {
            bool hit = false;
            IClimberView view = ClimberRegistry.Find(s.Target);
            Vector3 push = default;
            if (view != null && !view.IsIncapacitated && view.TryGetGrip(out Transform frame, out Vector3 local) &&
                IsAllowedBodyFrame(frame))
            {
                Vector3 center = frame.TransformPoint(local);
                Vector3 delta = center - s.Position;
                hit = MinionRules.StrikeConnects(true, delta.magnitude, tuning.bodyAttackRange, tuning.bodyDodgeMargin);
                if (hit)
                {
                    Vector3 outward = center - frame.position;
                    if (outward.sqrMagnitude < 1e-5f) outward = Vector3.up;
                    outward.Normalize();
                    push = outward * tuning.bodyPushSpeed + Vector3.up * tuning.bodyPushUpSpeed;
                    EventBus.Publish(new ClimberHit
                    {
                        ClientId = s.Target, Damage = 0f, Push = push, Detach = true,
                        RegrabBlock = tuning.bodyRegrabBlockSeconds,
                    });
                    weakPoints.ServerInterruptCharge(s.Target);
                    Log($"{SlotName(MinionSlot.BodyOne)} desengancha a {s.Target} y corta su carga");
                }
            }

            if (hit)
            {
                r.AttackReadyAt = now + tuning.bodyCooldownSeconds;
                Enter(ref s, MinionPhase.Recover, now, tuning.bodyRecoverySeconds);
            }
            else
            {
                Log($"{SlotName(MinionSlot.BodyOne)} falla y resbala fuera del coloso");
                Enter(ref s, MinionPhase.Falling, now, tuning.fallVisualSeconds);
            }
        }

        void Enter(ref MinionSnapshot s, MinionPhase phase, double now, float duration = 0f)
        {
            s.Phase = phase;
            s.Since = now;
            s.Until = duration > 0f ? now + duration : double.PositiveInfinity;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Objetivos y puntos de aparición

        bool TryFindGroundTarget(Vector3 from, out IClimberView best, out Vector3 center)
        {
            best = null;
            center = default;
            float bestDistance = float.PositiveInfinity;
            for (int i = 0; i < ClimberRegistry.All.Count; i++)
            {
                IClimberView climber = ClimberRegistry.All[i];
                if (climber is not IImpactTarget target) continue;
                if (!MinionRules.CanGroundTarget(climber.IsIncapacitated, target.OnGround, target.Riding(body.Root)))
                    continue;
                Vector3 p = target.ImpactCenter;
                float d = (p - from).sqrMagnitude;
                if (d >= bestDistance) continue;
                bestDistance = d;
                best = climber;
                center = p;
            }
            return best != null;
        }

        bool TryFindBodyTarget(Vector3 from, out IClimberView best, out Vector3 center, out Transform frameOut)
        {
            best = null;
            center = default;
            frameOut = null;
            float bestDistance = float.PositiveInfinity;
            for (int i = 0; i < ClimberRegistry.All.Count; i++)
            {
                IClimberView climber = ClimberRegistry.All[i];
                if (climber.IsIncapacitated) continue;
                if (!climber.TryGetGrip(out Transform frame, out Vector3 local)) continue;
                if (!IsAllowedBodyFrame(frame)) continue;
                Vector3 p = frame.TransformPoint(local);
                float d = (p - from).sqrMagnitude;
                if (d >= bestDistance) continue;
                bestDistance = d;
                best = climber;
                center = p;
                frameOut = frame;
            }
            return best != null;
        }

        bool IsAllowedBodyFrame(Transform frame)
        {
            if (frame == null) return false;
            for (int i = 0; i <= (int)ColossusBone.Head; i++)
            {
                Transform bone = body.Bone((ColossusBone)i);
                if (bone == frame) return MinionRules.IsAllowedBodyBone((ColossusBone)i);
            }
            return false;
        }

        Vector3 GroundSpawnPoint(out Vector3 lookAt)
        {
            if (TryFindGroundTarget(body.Root.position, out _, out Vector3 targetCenter))
            {
                lookAt = targetCenter;
                Vector3 flat = targetCenter - body.Root.position;
                flat.y = 0f;
                Vector3 dir = flat.sqrMagnitude > 0.01f ? flat.normalized : body.Root.forward;
                Vector3 candidate = targetCenter + dir * tuning.groundSpawnDistance;
                return SnapToGround(candidate, targetCenter.y);
            }

            lookAt = body.Root.position + body.Root.forward * 4f;
            Vector3 fallback = body.Root.position + body.Root.forward * (tuning.groundSpawnDistance + 4f);
            return SnapToGround(fallback, body.Root.position.y);
        }

        static Vector3 SnapToGround(Vector3 candidate, float fallbackY)
        {
            Vector3 origin = candidate + Vector3.up * 5f;
            if (Physics.Raycast(origin, Vector3.down, out RaycastHit hit, 30f, Physics.DefaultRaycastLayers,
                    QueryTriggerInteraction.Ignore))
                return hit.point;
            candidate.y = fallbackY;
            return candidate;
        }

        Vector3 BodySpawnPoint(int which)
        {
            // El 1.º sale del lomo y el 2.º de la cabeza si el coloso tiene puntos allí; si no, de la pelvis.
            ColossusBone want = which == 0 ? ColossusBone.Pelvis : ColossusBone.Head;
            int count = weakPoints != null ? weakPoints.Count : 0;
            for (int i = 0; i < count; i++)
            {
                if (weakPoints.Tuning == null || i >= weakPoints.Tuning.PointCount) continue;
                if (weakPoints.Tuning.points[i].bone != want) continue;
                Transform bone = body.Bone(want);
                Vector3 p = weakPoints.PointPosition(i);
                Vector3 outward = bone != null ? p - bone.position : Vector3.up;
                if (outward.sqrMagnitude < 1e-4f) outward = Vector3.up;
                return p + outward.normalized * 0.5f + Vector3.up * tuning.bodySpawnLift;
            }
            Transform fallback = body.Bone(want) != null ? body.Bone(want) : body.Root;
            return fallback.position + Vector3.up * (1.2f + tuning.bodySpawnLift);
        }

        static float YawTowards(Vector3 from, Vector3 to)
        {
            Vector3 d = to - from;
            d.y = 0f;
            return d.sqrMagnitude > 1e-4f ? Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg : 0f;
        }

        // -------------------------------------------------------------------------------------------------------------
        // Derrotas por el coloso

        void OnGroundImpact(GroundImpact e)
        {
            if (!IsServer || !IsSpawned || tuning == null || e.Stage != ImpactStage.Hit) return;
            if (e.Strength < tuning.directedImpactMinStrength) return;
            double now = body.SampleTime;
            for (int i = 0; i < runtime.Length; i++)
            {
                if (!runtime[i].Active || runtime[i].Snapshot.Kind != MinionKind.Ground ||
                    runtime[i].Snapshot.Phase is MinionPhase.Falling or MinionPhase.Inactive) continue;
                Vector3 p = runtime[i].Snapshot.Position;
                Vector3 delta = p - e.Point;
                delta.y = 0f;
                if (!MinionRules.DirectedImpactDefeats(e.Strength, tuning.directedImpactMinStrength, delta.magnitude,
                        e.CoreRadius, tuning.impactDefeatMargin)) continue;
                Log($"{SlotName((MinionSlot)i)} queda enterrado por un golpe dirigido del coloso");
                Enter(ref runtime[i].Snapshot, MinionPhase.Falling, now, tuning.fallVisualSeconds);
            }
        }

        void DefeatBodyMinions(double now, string why)
        {
            for (int i = 0; i < runtime.Length; i++)
            {
                if (!runtime[i].Active || runtime[i].Snapshot.Kind != MinionKind.Body ||
                    runtime[i].Snapshot.Phase is MinionPhase.Falling or MinionPhase.Inactive) continue;
                Log($"{SlotName((MinionSlot)i)} cae por {why}");
                Enter(ref runtime[i].Snapshot, MinionPhase.Falling, now, tuning.fallVisualSeconds);
            }
        }

        void Publish()
        {
            for (int i = 0; i < MinionRules.SlotCount; i++)
            {
                MinionSnapshot next = runtime[i].Active ? runtime[i].Snapshot : default;
                if (!next.Equals(minions[i])) minions[i] = next;
            }
        }

        static string SlotName(MinionSlot slot) => slot switch
        {
            MinionSlot.GroundOne => "Esbirro de tierra 1",
            MinionSlot.GroundTwo => "Esbirro de tierra 2",
            MinionSlot.BodyOne => "Esbirro del cuerpo 1",
            MinionSlot.BodyTwo => "Esbirro del cuerpo 2",
            _ => slot.ToString(),
        };

        void Log(string message)
        {
            if (logEvents) Debug.Log($"[{nameof(MinionDirector)}] t={body.SampleTime:0.00} · {message}", this);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Presentación local (todas las máquinas)

        void BuildVisuals()
        {
            DestroyVisuals();
            if (tuning == null) return;
            alertMat = UnlitMaterial(Color.white);

            visuals = new MinionVisual[MinionRules.SlotCount];
            for (int i = 0; i < visuals.Length; i++)
            {
                MinionKind kind = MinionRules.KindOf((MinionSlot)i);
                bool ground = kind == MinionKind.Ground;
                visuals[i] = new MinionVisual(transform, ground ? "Esbirro de tierra" : "Esbirro del cuerpo", ground,
                    tuning, alertMat, i);
            }
        }

        void DestroyVisuals()
        {
            foreach (MinionVisual visual in visuals) visual?.Destroy();
            visuals = Array.Empty<MinionVisual>();
        }

        void ShowVisuals(double now)
        {
            for (int i = 0; i < visuals.Length; i++)
            {
                if (visuals[i] == null) continue;
                MinionSnapshot s = minions != null && i < minions.Count ? minions[i] : default;
                visuals[i].Show(s, now, tuning);
            }
        }

        void HideAll()
        {
            foreach (MinionVisual visual in visuals) visual?.Hide();
        }

        static Material UnlitMaterial(Color color)
        {
            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Standard");
            var material = new Material(shader) { name = "Minion alert" };
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            if (material.HasProperty("_Color")) material.SetColor("_Color", color);
            return material;
        }

        static void DestroyMaterial(Material material)
        {
            if (material != null) Destroy(material);
        }
    }
}
