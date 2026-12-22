using System;
using ANDES.Colossus;
using ANDES.Core;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Encounter
{
    /// <summary>
    /// Esbirros del coloso (mini gólems), con autoridad del anfitrión (ADR-002). Vive en el prefab del coloso. El
    /// anfitrión decide cuándo aparecen, a quién persiguen y cuándo empujan; publica los puestos en una lista de
    /// red y cada máquina los dibuja en local. Los esbirros no son NetworkObjects ni replican huesos.
    /// <para>Calendario (aprobado): 1 tierra al iniciar Despertar, 1 cuerpo en el primer agarre al coloso, 1 tierra al
    /// completarse el primer punto débil y 1 cuerpo al completarse el segundo. Cupos: 2 jugadores 1+1, 3 jugadores 1+2,
    /// 4 jugadores 2+2 (<see cref="MinionRoster"/>).</para>
    /// <para>Los de tierra solo atacan en el suelo; los del cuerpo, agarrados a lomo/cuello/cabeza (nunca a las patas).
    /// El empujón del cuerpo lleva Detach en <see cref="ClimberHit"/>: el dueño se suelta, no puede reengancharse unos
    /// segundos y la carga del punto débil se corta en el anfitrión. El empuje no hace daño directo; la caída usa la vida
    /// de siempre.</para>
    /// <para>Derrotados: los de tierra quedan enterrados por un golpe dirigido del coloso; los del cuerpo resbalan si
    /// fallan el empujón y los tira una Sacudida. Solo el calendario de pruebas permite reapariciones.</para>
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
            public Vector3 RollOrigin;
            public bool RollHit;
            public bool Active;
            public double? DefeatedAt;
        }

        [SerializeField, Tooltip("Asset MinionTuning (Assets/_Project/Tuning). Mismo asset en todas las máquinas.")]
        MinionTuning tuning;

        [SerializeField, Tooltip("Depuración: escribe en la consola del anfitrión cada aparición, golpe, fallo y derrota.")]
        bool logEvents = true;

        readonly MinionRoster roster = new();
        readonly Runtime[] runtime = new Runtime[MinionTuning.SandboxCapacity];
        readonly MinionSlot[] pending = new MinionSlot[MinionRules.SlotCount];
        readonly bool[] pointDone = new bool[8];
        readonly RaycastHit[] groundHits = new RaycastHit[16];
        NetworkList<MinionSnapshot> minions;
        ColossusBody body;
        WeakPoints weakPoints;
        MinionVisual[] visuals = Array.Empty<MinionVisual>();
        Material alertMat;
        bool everGripped;
        int everActivePoints;
        bool wasShaking;
        bool sandbox;
        double? encounterStart;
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
                ConfigureSlots();
                EventBus.Subscribe<GroundImpact>(OnGroundImpact);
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
            base.OnDestroy();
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

        bool UseSandbox => tuning != null && tuning.sandboxSpawns &&
            (Application.isEditor || gameObject.scene.name == "Sandbox_Colossus");

        void ConfigureSlots()
        {
            ResetEncounter();
            sandbox = UseSandbox;
            int capacity = sandbox ? MinionTuning.SandboxCapacity : MinionRules.SlotCount;
            minions.Clear();
            for (int i = 0; i < capacity; i++) minions.Add(default);
        }

        void StepHost(double now, ColossusPhase phase)
        {
            if (sandbox != UseSandbox) ConfigureSlots();

            if (phase is not (ColossusPhase.Awaken or ColossusPhase.Chaos))
            {
                ResetEncounter();
                Publish();
                return;
            }

            float dt = Mathf.Clamp((float)(now - lastHostTime), 0f, 0.05f);
            if (dt <= 0f) dt = Mathf.Min(Time.deltaTime, 0.05f);
            lastHostTime = now;

            encounterStart ??= now;
            bool shaking = body.CurrentShake.Stage == ColossusShakeStage.Shake;
            if (sandbox) StepSandbox(now, shaking);
            else StepRoster(now);

            if (shaking && !wasShaking) DefeatBodyMinions(now, "Sacudida");
            wasShaking = shaking;

            for (int i = 0; i < minions.Count; i++)
                if (runtime[i].Active) StepOne(i, now, dt);
            Publish();
        }

        void StepRoster(double now)
        {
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
            for (int i = 0; i < spawnCount; i++)
            {
                MinionSlot slot = pending[i];
                int ordinal = slot is MinionSlot.GroundTwo or MinionSlot.BodyTwo ? 1 : 0;
                Spawn((int)slot, MinionRules.KindOf(slot), ordinal, 1, now);
            }
        }

        void StepSandbox(double now, bool shaking)
        {
            var (ground, onBody) = MinionRules.SandboxCounts(tuning, ClimberRegistry.All.Count);
            // Tierra ocupa el principio y cuerpo el final. Cambiar una cantidad conserva los demás y sus relojes.
            for (int i = 0; i < runtime.Length; i++)
            {
                ref Runtime r = ref runtime[i];
                bool onGround = i < ground;
                int ordinal = onGround ? i : runtime.Length - 1 - i;
                if (!onGround && ordinal >= onBody)
                {
                    r = default;
                    continue;
                }
                MinionKind kind = onGround ? MinionKind.Ground : MinionKind.Body;
                if (r.Snapshot.Kind != kind) r = default;
                if (r.Active || (!onGround && shaking)) continue;
                int order = onGround ? ordinal : ground + ordinal;
                if (MinionRules.SandboxReady(tuning, order, encounterStart.Value, r.DefeatedAt, now))
                    Spawn(i, kind, ordinal, onGround ? ground : onBody, now);
            }
        }

        void ResetEncounter()
        {
            roster.Reset();
            everGripped = false;
            everActivePoints = 0;
            wasShaking = false;
            encounterStart = null;
            lastHostTime = 0.0;
            Array.Clear(pointDone, 0, pointDone.Length);
            for (int i = 0; i < runtime.Length; i++)
                runtime[i] = default;
        }

        void Spawn(int index, MinionKind kind, int ordinal, int groupSize, double now)
        {
            Runtime r = default;
            r.Active = true;
            r.AttackReadyAt = now;
            r.Snapshot.Kind = kind;
            r.Snapshot.Phase = MinionPhase.Emerging;
            r.Snapshot.Since = now;
            r.Snapshot.Until = now + Mathf.Max(CombatSettings.MinWarning, tuning.emergeSeconds);
            r.Snapshot.Variant = (byte)ordinal;

            if (kind == MinionKind.Ground)
            {
                r.Snapshot.Position = GroundSpawnPoint(ordinal, groupSize, out Vector3 lookAt);
                r.Snapshot.Yaw = YawTowards(r.Snapshot.Position, lookAt);
            }
            else
            {
                r.Anchor = ColossusBone.Pelvis;
                r.Snapshot.Position = BodySpawnPoint(ordinal % 2);
                if (sandbox)
                {
                    // En cada apoyo se ocupa primero el centro y después ambos lados de forma alterna.
                    int rank = ordinal / 2;
                    int offset = (rank + 1) / 2 * (rank % 2 == 0 ? -1 : 1);
                    r.Snapshot.Position += body.Root.right * (offset * Mathf.Max(tuning.spawnSeparation, tuning.visualHeight));
                }
                r.LastAnchor = body.Bone(r.Anchor) != null ? body.Bone(r.Anchor).position : body.Root.position;
                r.Snapshot.Yaw = body.Root.eulerAngles.y;
            }

            runtime[index] = r;
            Log($"{SlotName(index)} aparece en {r.Snapshot.Position} ({r.Snapshot.Until - now:0.0} s de aviso)");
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
                    Vector3 previous = s.Position;
                    if (isBody) StepBodyChase(ref r, ref s, now, dt);
                    else StepGroundChase(ref r, ref s, now, dt);
                    // No cuenta el arrastre de la pelvis ni hace caminar al esbirro mientras espera.
                    s.WalkMeters += Vector3.Distance(previous, s.Position);
                    break;

                case MinionPhase.Telegraph:
                    if (now >= s.Until)
                    {
                        if (isBody) ResolveBodyStrike(ref r, ref s, now);
                        else
                        {
                            r.RollOrigin = s.Position;
                            r.RollHit = false;
                            Enter(ref s, MinionPhase.Rolling, now, tuning.groundAttackRange / tuning.rollSpeed);
                        }
                    }
                    break;

                case MinionPhase.Rolling:
                    StepRoll(ref r, ref s, now);
                    break;

                case MinionPhase.Recover:
                case MinionPhase.Stagger:
                    if (now >= s.Until) Enter(ref s, MinionPhase.Chase, now);
                    break;

                case MinionPhase.Falling:
                    if (now >= s.Until)
                    {
                        r = default;
                        r.Snapshot.Kind = s.Kind;
                        r.DefeatedAt = s.Until;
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
                Enter(ref s, MinionPhase.Telegraph, now, tuning.GroundWarning);
                Log($"{SlotName(s)} avisa a {view.OwnerClientId} ({s.Until - now:0.0} s)");
                return;
            }

            if (distance > tuning.groundAttackRange && tuning.groundSpeed > 0f)
            {
                float step = Mathf.Min(tuning.groundSpeed * dt, distance);
                TryAdvance(ref s, delta / distance * step);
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
                Enter(ref s, MinionPhase.Telegraph, now, tuning.BodyWarning);
                Log($"{SlotName(s)} avisa a {view.OwnerClientId} ({s.Until - now:0.0} s)");
                return;
            }

            if (distance > Mathf.Max(0.05f, tuning.bodyAttackRange * 0.5f) && tuning.bodySpeed > 0f)
                s.Position = Vector3.MoveTowards(s.Position, center, tuning.bodySpeed * dt);
        }

        void StepRoll(ref Runtime r, ref MinionSnapshot s, double now)
        {
            Vector3 dir = Quaternion.Euler(0f, s.Yaw, 0f) * Vector3.forward;
            float u = Mathf.Clamp01((float)((now - s.Since) / (s.Until - s.Since)));
            Vector3 from = s.Position;
            Vector3 step = r.RollOrigin + dir * (tuning.groundAttackRange * u) - from;
            step.y = 0f;
            bool blocked = !TryAdvance(ref s, step);
            IClimberView view = ClimberRegistry.Find(s.Target);
            if (!r.RollHit && !blocked && view is IImpactTarget target &&
                MinionRules.CanGroundTarget(view.IsIncapacitated, target.OnGround, target.Riding(body.Root)) &&
                MinionRules.RollConnects(from, s.Position, target.ImpactCenter, tuning.groundDodgeMargin))
            {
                r.RollHit = true;
                EventBus.Publish(new ClimberHit
                {
                    ClientId = s.Target, Damage = 0f, Push = dir * tuning.groundPushSpeed,
                });
                Log($"Rodada empuja a {s.Target} sin daño");
            }

            if (!blocked && now < s.Until) return;
            if (r.RollHit)
            {
                r.AttackReadyAt = now + tuning.groundCooldownSeconds;
                Enter(ref s, MinionPhase.Recover, now, tuning.groundRecoverySeconds);
            }
            else
            {
                Log($"{SlotName(s)} falla y tropieza {tuning.groundStaggerSeconds:0.0} s");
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
                    Log($"{SlotName(s)} desengancha a {s.Target} y corta su carga");
                }
            }

            if (hit)
            {
                r.AttackReadyAt = now + tuning.bodyCooldownSeconds;
                Enter(ref s, MinionPhase.Recover, now, tuning.bodyRecoverySeconds);
            }
            else
            {
                Log($"{SlotName(s)} falla y resbala fuera del coloso");
                Enter(ref s, MinionPhase.Falling, now, tuning.fallVisualSeconds);
            }
        }

        void Enter(ref MinionSnapshot s, MinionPhase phase, double now, float duration = 0f)
        {
            s.Phase = phase;
            s.Since = now;
            s.Until = phase == MinionPhase.Chase ? double.PositiveInfinity : now + Mathf.Max(0f, duration);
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

        Vector3 GroundSpawnPoint(int ordinal, int count, out Vector3 lookAt)
        {
            if (!TryFindGroundTarget(body.Root.position, out _, out lookAt))
                lookAt = body.Root.position + body.Root.forward * 4f;
            Vector3 flat = lookAt - body.Root.position;
            flat.y = 0f;
            Vector3 dir = flat.sqrMagnitude > 0.01f ? flat.normalized : body.Root.forward;
            float separation = Mathf.Max(tuning.spawnSeparation, tuning.visualHeight);
            Vector3 fallback = lookAt;
            float bestClearance = -1f;
            // Al subir la cantidad en Play o reponer una baja, un puesto del nuevo círculo puede estar ocupado.
            for (int attempt = 0; attempt < count; attempt++)
            {
                Vector3 candidate = lookAt + MinionRules.GroundOffset(dir, (ordinal + attempt) % count, count,
                    tuning.groundSpawnDistance, separation);
                if (!TryGround(candidate, tuning.groundSpawnProbe, out Vector3 floor))
                {
                    if (attempt == 0) fallback = new Vector3(candidate.x, body.Root.position.y, candidate.z);
                    continue;
                }
                float clearance = float.PositiveInfinity;
                foreach (ref readonly Runtime other in runtime.AsSpan())
                {
                    if (!other.Active || other.Snapshot.Kind != MinionKind.Ground) continue;
                    clearance = Mathf.Min(clearance, (other.Snapshot.Position - floor).sqrMagnitude);
                }
                if (clearance >= separation * separation || Mathf.Approximately(clearance, separation * separation))
                    return floor;
                if (clearance <= bestClearance) continue;
                bestClearance = clearance;
                fallback = floor;
            }
            return fallback;
        }

        bool TryAdvance(ref MinionSnapshot s, Vector3 step)
        {
            if (!TryGround(s.Position + step, tuning.groundStepHeight, out Vector3 floor)) return false;
            s.Position = floor;
            return true;
        }

        bool TryGround(Vector3 candidate, float height, out Vector3 floor)
        {
            int count = Physics.RaycastNonAlloc(candidate + Vector3.up * height, Vector3.down, groundHits,
                height * 2f, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            float closest = float.PositiveInfinity;
            float minUp = Mathf.Cos(tuning.groundSlopeLimit * Mathf.Deg2Rad);
            floor = candidate;
            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = groundHits[i];
                if (hit.distance >= closest || hit.normal.y < minUp || hit.collider is CharacterController ||
                    hit.transform.IsChildOf(transform)) continue;
                closest = hit.distance;
                floor = hit.point;
            }
            return closest < float.PositiveInfinity;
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
            if (!IsServer || !IsSpawned || tuning == null || e.Stage != ImpactStage.Hit ||
                e.Source != body.NetworkObjectId || e.IsEcho) return;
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
                Log($"{SlotName(i)} queda enterrado por un golpe dirigido del coloso");
                Enter(ref runtime[i].Snapshot, MinionPhase.Falling, now, tuning.fallVisualSeconds);
            }
        }

        void DefeatBodyMinions(double now, string why)
        {
            for (int i = 0; i < runtime.Length; i++)
            {
                if (!runtime[i].Active || runtime[i].Snapshot.Kind != MinionKind.Body ||
                    runtime[i].Snapshot.Phase is MinionPhase.Falling or MinionPhase.Inactive) continue;
                Log($"{SlotName(i)} cae por {why}");
                Enter(ref runtime[i].Snapshot, MinionPhase.Falling, now, tuning.fallVisualSeconds);
            }
        }

        void Publish()
        {
            for (int i = 0; i < minions.Count; i++)
            {
                MinionSnapshot next = runtime[i].Active ? runtime[i].Snapshot : default;
                if (!next.Equals(minions[i])) minions[i] = next;
            }
        }

        string SlotName(int index) => SlotName(runtime[index].Snapshot);

        static string SlotName(in MinionSnapshot s)
        {
            return (s.Kind == MinionKind.Ground ? "Esbirro de tierra " : "Esbirro del cuerpo ") + (s.Variant + 1);
        }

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

            visuals = new MinionVisual[MinionTuning.SandboxCapacity];
        }

        void DestroyVisuals()
        {
            foreach (MinionVisual visual in visuals) visual?.Destroy();
            visuals = Array.Empty<MinionVisual>();
            DestroyMaterial(alertMat);
            alertMat = null;
        }

        void ShowVisuals(double now)
        {
            for (int i = 0; i < visuals.Length; i++)
            {
                MinionSnapshot s = minions != null && i < minions.Count ? minions[i] : default;
                if (!s.Active)
                {
                    visuals[i]?.Hide();
                    continue;
                }
                // Un cliente tardío recibe tipo y puesto del anfitrión, sin depender de sus ajustes de aparición.
                bool ground = s.Kind == MinionKind.Ground;
                if (visuals[i] == null || visuals[i].Ground != ground)
                {
                    visuals[i]?.Destroy();
                    string name = ground ? "Esbirro de tierra" : "Esbirro del cuerpo";
                    visuals[i] = new MinionVisual(transform, name, ground, tuning, alertMat, i);
                }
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
