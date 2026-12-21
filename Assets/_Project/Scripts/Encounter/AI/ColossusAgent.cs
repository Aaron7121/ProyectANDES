using System.Collections.Generic;
using ANDES.Colossus;
using ANDES.Core;
using UnityEngine;

namespace ANDES.Encounter
{
    /// <summary>
    /// Solo en el anfitrión: el coloso tomó una decisión (despertar o Sacudida reactiva) y por
    /// qué. Lo publica <see cref="ColossusAgent"/> por el EventBus (ADR-025); lo escucha el rótulo de depuración y lo
    /// puede escuchar la telemetría del encuentro.
    /// </summary>
    public struct ColossusDecided
    {
        public ColossusIntent Intent;
        public string Reason;
        public double Time;

        public override string ToString() => $"{Intent} ({Reason}) a t={Time:0.00}";
    }

    /// <summary>
    /// Agente del coloso (ADR-026): el ciclo autónomo sensar → pensar → actuar, en el anfitrión, una vez por frame.
    /// <list type="number">
    /// <item><b>Sensar:</b> lee a los escaladores de <see cref="ClimberRegistry"/> (Core, sin depender de Player), la
    /// cabeza del coloso y los puntos débiles, y los pasa por <see cref="ColossusSenses"/>.</item>
    /// <item><b>Pensar:</b> <see cref="ColossusBrain"/> decide con lo percibido, la fase y su memoria.</item>
    /// <item><b>Actuar:</b> pide al coloso el cambio (<see cref="ColossusBody.RequestAwaken"/> o
    /// <see cref="ColossusBody.RequestShake"/>). El coloso lo replica como estado + hora + semilla, igual que siempre
    /// (ADR-002), así que cada cliente ve el mismo aviso a la misma hora y la animación sigue siendo determinista.</item>
    /// </list>
    /// La memoria se alimenta del EventBus: cada <see cref="ColossusShakeStageChanged"/> que empieza un aviso le dice
    /// cuándo fue la última Sacudida, y <see cref="EncounterRestarted"/> le hace olvidar. Lo crea y lo mueve
    /// <see cref="EncounterDirector"/>, solo mientras el encuentro está en Preparación o En curso.
    /// </summary>
    public sealed class ColossusAgent
    {
        readonly ColossusBody body;
        readonly WeakPoints weakPoints;
        readonly ColossusBrain brain = new ColossusBrain();
        readonly HuntPerception hunt = new();
        readonly HuntPlanner planner = new();
        public HuntGoal Goal { get; private set; }
        readonly List<ClimberSample> climbers = new List<ClimberSample>();
        readonly List<Vector3> points = new List<Vector3>();
        bool listening;

        public ColossusAgent(ColossusBody body, WeakPoints weakPoints)
        {
            this.body = body;
            this.weakPoints = weakPoints;
        }

        public ColossusBrain Brain => brain;

        /// <summary>Lo percibido en el último paso.</summary>
        public ColossusPerception Perception { get; private set; }

        /// <summary>Empieza a escuchar el EventBus (al spawnear en el anfitrión).</summary>
        public void Start()
        {
            if (listening) return;
            listening = true;
            EventBus.Subscribe<ColossusShakeStageChanged>(OnShakeStage);
            EventBus.Subscribe<EncounterRestarted>(OnRestarted);
        }

        /// <summary>Deja de escucharlo (al despawnear).</summary>
        public void Stop()
        {
            if (!listening) return;
            listening = false;
            EventBus.Unsubscribe<ColossusShakeStageChanged>(OnShakeStage);
            EventBus.Unsubscribe<EncounterRestarted>(OnRestarted);
        }

        /// <summary>Un paso del ciclo. Devuelve lo que hizo (None si nada).</summary>
        public ColossusIntent Step(double now, float dt, in ColossusMindParams m)
        {
            // 1. Sensar
            Perception = Sense(m);

            // 2. Pensar
            ColossusPhase phase = ColossusStates.PhaseAt(body.State, now);
            ColossusShakeSample shake = body.CurrentShake;
            ColossusDecision d = brain.Think(Perception, phase, now, dt, shake.Stage != ColossusShakeStage.None,
                shake.Next, m);

            // 3. Actuar
            bool done = d.Intent switch
            {
                ColossusIntent.Awaken => body.RequestAwaken(),
                ColossusIntent.Shake => body.RequestShake(),
                _ => false,
            };
            if (phase == ColossusPhase.Chaos && body.Hunts)
            {
                Goal = hunt.Evaluate(body, weakPoints, now, weakPoints.Tuning.hunt);
                if (!done && body.NeedsPlan)
                    body.CommitPlan(planner.Plan(body, Goal, Perception.OnBody > 0, now));
            }
            if (!done) return ColossusIntent.None;
            EventBus.Publish(new ColossusDecided { Intent = d.Intent, Reason = d.Reason, Time = now });
            return d.Intent;
        }

        ColossusPerception Sense(in ColossusMindParams m)
        {
            climbers.Clear();
            foreach (IClimberView climber in ClimberRegistry.All)
            {
                bool onColossus = ClimberRegistry.OnBody(climber, body.transform);
                climbers.Add(new ClimberSample
                {
                    Center = climber.BodyCenter, OnColossus = onColossus, Down = climber.IsIncapacitated,
                });
            }
            points.Clear();
            for (int i = 0; i < weakPoints.Count; i++) points.Add(weakPoints.PointPosition(i));
            Transform head = body.Bone(ColossusBone.Head);
            var origin = new SenseOrigin
            {
                Head = head != null ? head.position : body.transform.position,
                HeadForward = head != null ? head.forward : body.transform.forward,
                WeakPoints = points,
            };
            return ColossusSenses.Sense(climbers, origin, m);
        }

        void OnShakeStage(ColossusShakeStageChanged e)
        {
            if (e.To == ColossusShakeStage.Telegraph) brain.RememberShake(e.Start);
        }

        void OnRestarted(EncounterRestarted _)
        {
            brain.Forget();
            hunt.Reset();
            planner.Reset();
            Goal = default;
        }

        /// <summary>Una línea para el rótulo de depuración.</summary>
        public string DebugText() =>
            $"IA: {Perception}\nAgitación {brain.Agitation:P0} · {brain.Last.Reason}" +
            (Goal.HasGoal ? $" · {Goal.Mode} {Goal.TargetId} · {body.PlanAt(body.SampleTime).Action}" : "");
    }
}
