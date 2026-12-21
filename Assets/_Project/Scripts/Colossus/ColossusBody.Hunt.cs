using System;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Colossus
{
    public partial class ColossusBody
    {
        readonly NetworkVariable<HuntSegment> odd = new();
        readonly NetworkVariable<HuntSegment> even = new();
        readonly ImpactTimeline timeline = new();
        ColossusClips model;
        uint observed, eventId;
        double circuitScan = double.NaN;
        bool hunting;

        public bool Hunts => hunting;
        public float HuntStride => model.Stride;
        public HuntSegment LastPlan => odd.Value.Sequence > even.Value.Sequence ? odd.Value : even.Value;
        HuntSegment Earlier => odd.Value.Sequence > even.Value.Sequence ? even.Value : odd.Value;
        public Vector3 HuntPosition => transform.TransformPoint(PlanAt(SampleTime).Position(SampleTime));
        public Vector3 HuntForward => transform.rotation * Quaternion.Euler(0, PlanAt(SampleTime).Yaw(SampleTime), 0)
            * Vector3.forward;

        public HuntSegment PlanAt(double time) => time >= LastPlan.Start ? LastPlan : Earlier;

        public bool NeedsPlan => hunting && IsServer && !ResolutionPending && State.Phase == ColossusPhase.Chaos &&
            CurrentShake.Stage == ColossusShakeStage.None && SampleTime >= LastPlan.Start &&
            SampleTime >= LastPlan.End - Combat.Horizon && CurrentShake.Next > SampleTime + Combat.Horizon;

        public bool CommitPlan(in HuntSegment next)
        {
            if (!NeedsPlan || next.Action == HuntAction.None || next.Sequence != LastPlan.Sequence + 1 ||
                next.Start < LastPlan.End || next.End + Combat.shakeBuffer > CurrentShake.Next) return false;
            if ((next.Sequence & 1) == 1) odd.Value = next;
            else even.Value = next;
            return true;
        }

        void StartHunt()
        {
            model = GetComponent<ColossusClips>();
            hunting = Combat != null && Combat.enabled && model != null && model.enabled;
            ResetHunt();
            if (hunting && IsClient && GetComponent<ColossusImpactFx>() == null)
                gameObject.AddComponent<ColossusImpactFx>();
        }

        void ResetHunt()
        {
            timeline.Clear();
            observed = 0;
            circuitScan = double.NaN;
            if (IsServer) odd.Value = even.Value = default;
        }

        public override void OnNetworkDespawn()
        {
            timeline.Clear();
            hunting = false;
            base.OnNetworkDespawn();
        }

        void UpdateImpacts()
        {
            if (!hunting) return;
            ColossusPhase phase = ColossusStates.PhaseAt(State, SampleTime);
            if (phase == ColossusPhase.Walk && State.Phase == phase)
            {
                ScanCircuit();
                timeline.Tick(this, false); // banco de caminata sin encuentro
                return;
            }
            if (phase != ColossusPhase.Chaos || State.Phase != phase || ResolutionPending ||
                CurrentShake.Stage != ColossusShakeStage.None)
            {
                timeline.Clear();
                if (phase == ColossusPhase.Calm) observed = 0;
                return;
            }
            Register(Earlier);
            Register(LastPlan);
            timeline.Tick(this, IsServer);
        }

        void Register(in HuntSegment leg)
        {
            if (leg.Sequence <= observed) return;
            observed = leg.Sequence;
            if (leg.End <= SampleTime) return;
            if (leg.Action == HuntAction.Attack)
            {
                GroundAttack attack = Combat.attacks[leg.AttackIndex];
                double at = leg.Start + attack.Windup;
                Vector3 point = leg.Contact(attack.contact, at, Size);
                ImpactProfile profile = leg.Massive ? Combat.massive : attack.impact;
                timeline.Add(this, ++eventId, point, profile, at, Mathf.Max(attack.Windup, Combat.Warning),
                    Combat.WaveSpeed, hasEcho: leg.EchoDelay > 0);
                if (leg.EchoDelay > 0)
                    timeline.Add(this, ++eventId, point, profile, at + leg.EchoDelay, leg.EchoDelay,
                        Combat.WaveSpeed, echo: true);
                return;
            }

            FootContact[] supports = Combat.Supports(leg);
            for (int i = 0; i < supports.Length; i++)
            {
                FootContact foot = supports[i];
                for (int n = 0; leg.TryStep(foot.phase, HuntStride, n, out double at); n++)
                {
                    ImpactProfile profile = leg.Stomp == i + 1 && n == leg.StompCycle ? Combat.stomp : Combat.step;
                    timeline.Add(this, ++eventId, leg.Contact(foot, at, Size), profile, at, Combat.Warning);
                }
            }
        }

        // Modo Walk de prueba: adelantar el cursor por distancia, también en las rampas del circuito.
        void ScanCircuit()
        {
            double end = SampleTime + Combat.Horizon;
            if (double.IsNaN(circuitScan)) circuitScan = SampleTime;
            if (end <= circuitScan) return;
            double begin = Math.Max(circuitScan, SampleTime);
            circuitScan = end;
            double start = State.StartTime;
            double Distance(double time) => ColossusWalk.Sample(walk, circuit.Length, time - start).Distance;
            double a = Distance(begin), b = Distance(end);
            if (a >= b) return;
            foreach (FootContact foot in Combat.feet)
            {
                double cycle = Math.Floor(a / HuntStride - foot.phase) + 1;
                for (double d = (cycle + foot.phase) * HuntStride; d <= b; d += HuntStride)
                {
                    double lo = begin, hi = end;
                    for (int i = 0; i < 18; i++)
                    {
                        double mid = (lo + hi) / 2;
                        if (Distance(mid) < d) lo = mid;
                        else hi = mid;
                    }
                    circuit.Sample(d, out Vector3 pos, out float yaw);
                    var pose = new HuntSegment { From = pos, Heading = yaw };
                    timeline.Add(this, ++eventId, pose.Contact(foot, hi, Size), Combat.step, hi, Combat.Warning);
                }
            }
        }
    }
}
