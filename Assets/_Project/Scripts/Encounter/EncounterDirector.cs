using System.Collections.Generic;
using ANDES.Colossus;
using ANDES.Core;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Encounter
{
    /// <summary>
    /// Máquina de estados del encuentro en red (S4 · B3, issue #84; GDD 4.4 y 5.1; ADR-002). El anfitrión es dueño: la
    /// lleva con <see cref="EncounterFlow"/> y la replica como estado + hora de inicio, como el coloso (ADR-017).
    /// <list type="bullet">
    /// <item>Preparación: el coloso duerme en Calma y despierta cuando un escalador llega a
    /// <see cref="EncounterTuning.awakenRadius"/> de su cabeza. Lo decide su IA (<see cref="ColossusAgent"/>, ADR-026).
    /// F5 (<see cref="ColossusDebugKeys"/>) también lo despierta, para depurar.</item>
    /// <item>En curso: cuenta el tiempo y las caídas que hieren (<see cref="ClimberFellHurt"/>, por el <see cref="EventBus"/>). Gana cuando
    /// <see cref="WeakPoints"/> declara la victoria; pierde si todos los escaladores quedan incapacitados a la vez.</item>
    /// <item>Victoria o Derrota: se ve el resultado <see cref="EncounterTuning.resultSeconds"/>; luego, el Fin.</item>
    /// <item>Reiniciar (<see cref="ServerRestart"/>, desde la pantalla de fin): el coloso vuelve a Calma, los puntos a
    /// reposo, los escaladores a su punto de aparición con vida y aliento llenos y las anclas a 3
    /// (<see cref="EncounterRestarted"/>).</item>
    /// </list>
    /// </summary>
    [RequireComponent(typeof(ColossusBody), typeof(WeakPoints))]
    [DisallowMultipleComponent]
    public class EncounterDirector : NetworkBehaviour
    {
        [SerializeField, Tooltip("Depuración: escribe en la consola del anfitrión cada cambio de fase.")]
        bool logPhases = true;

        readonly NetworkVariable<EncounterState> state = new();
        readonly List<bool> down = new();
        ColossusBody body;
        WeakPoints weakPoints;
        ColossusAgent agent;

        /// <summary>El encuentro spawneado en esta máquina, o null. Lo lee la interfaz.</summary>
        public static EncounterDirector Current { get; private set; }

        /// <summary>Estado tal como lo publicó el anfitrión.</summary>
        public EncounterState State => state.Value;

        public WeakPoints WeakPoints => weakPoints;

        /// <summary>La IA del coloso (ADR-026). Solo piensa y actúa en el anfitrión; en los clientes no hace nada.</summary>
        public ColossusAgent Agent => agent;

        public ColossusBody Body => body;

        /// <summary>Hora del servidor de este frame, la misma con que se anima el coloso.</summary>
        public double Now => body.SampleTime;

        /// <summary>Segundos que lleva o que duró el encuentro, en esta máquina.</summary>
        public float Elapsed => EncounterFlow.Elapsed(state.Value, Now);

        /// <summary>Solo el anfitrión, y solo con un resultado a la vista: puede reiniciar.</summary>
        public bool CanRestart => IsServer && state.Value.Phase is EncounterPhase.Victory or EncounterPhase.Defeat or
            EncounterPhase.End;

        void Awake()
        {
            body = GetComponent<ColossusBody>();
            weakPoints = GetComponent<WeakPoints>();
            agent = new ColossusAgent(body, weakPoints);
        }

        public override void OnNetworkSpawn()
        {
            Current = this;
            if (!IsServer) return;
            state.Value = EncounterFlow.Prepare(NetworkManager.ServerTime.Time);
            EventBus.Subscribe<ClimberFellHurt>(OnFallHurt);
            agent.Start();
        }

        public override void OnNetworkDespawn()
        {
            if (Current == this) Current = null;
            EventBus.Unsubscribe<ClimberFellHurt>(OnFallHurt);
            agent.Stop();
        }

        void Update()
        {
            if (!IsSpawned || !IsServer || weakPoints.Tuning == null) return;
            double now = body.SampleTime;
            EncounterState s = state.Value;
            EncounterState next;

            // IA del coloso (ADR-026): sensar, pensar y actuar, mientras el encuentro está en juego. En Calma despierta
            // por cercanía; en Caos puede adelantar una Sacudida.
            if (s.Phase is EncounterPhase.Preparation or EncounterPhase.InProgress)
                agent.Step(now, Time.deltaTime, weakPoints.Tuning.Mind);

            switch (s.Phase)
            {
                case EncounterPhase.Preparation:
                    ColossusPhase phase = ColossusStates.PhaseAt(body.State, now);
                    // Despierto por la IA en este paso, o por F5 en depuración. El cambio de estado se programa un poco
                    // por delante, así que también cuenta el estado pedido.
                    bool awake = phase is ColossusPhase.Awaken or ColossusPhase.Chaos ||
                                 body.State.Phase is ColossusPhase.Awaken or ColossusPhase.Chaos;
                    if (awake && EncounterFlow.TryBegin(s, now, out next)) Publish(next, "el coloso despierta");
                    break;

                case EncounterPhase.InProgress:
                    if (weakPoints.Won && EncounterFlow.TryFinish(s, weakPoints.WonAt, true, out next))
                        Publish(next, "victoria");
                    else if (AllClimbersDown() && EncounterFlow.TryFinish(s, now, false, out next))
                        Publish(next, "derrota: todos incapacitados");
                    break;

                case EncounterPhase.Victory:
                case EncounterPhase.Defeat:
                    if (EncounterFlow.TryEnd(s, now, weakPoints.Tuning.resultSeconds, out next)) Publish(next, "fin");
                    break;
            }
        }

        /// <summary>Solo el anfitrión: derrota ya (F8, para probar la pantalla de fin mientras no hay B6).</summary>
        public void ServerDefeat()
        {
            if (IsServer && EncounterFlow.TryFinish(state.Value, Now, false, out EncounterState next))
                Publish(next, "derrota (depuración)");
        }

        /// <summary>
        /// Solo el anfitrión: reinicia el encuentro. Desde la pantalla de fin (o el resultado), y con
        /// <paramref name="force"/> desde cualquier fase (F9, depuración). Devuelve true si reinició.
        /// </summary>
        public bool ServerRestart(bool force = false)
        {
            if (!IsServer || (!force && !CanRestart)) return false;
            double now = Now;
            if (!EncounterFlow.TryRestart(state.Value, now, out EncounterState next)) return false;
            weakPoints.ServerRestart(now);
            body.RequestRestart();
            Publish(next, "reinicio");
            EventBus.Publish(new EncounterRestarted()); // escaladores a su punto de aparición, anclas a 3
            return true;
        }

        void OnFallHurt(ClimberFellHurt e)
        {
            if (EncounterFlow.TryCountFall(state.Value, out EncounterState next)) state.Value = next;
        }

        void Publish(in EncounterState next, string why)
        {
            if (next.Phase == EncounterPhase.Defeat && body.Hunts) body.RequestResolution();
            state.Value = next;
            if (!logPhases) return;
            Debug.Log($"[{nameof(EncounterDirector)}] t={Now:0.00} · {next.Phase} ({why})" +
                      (next.Phase is EncounterPhase.Victory or EncounterPhase.Defeat
                          ? $": {EncounterFlow.Clock(next.Seconds)}, {next.Falls} caídas"
                          : ""), this);
        }

        // Los rangos de los sentidos del coloso en la escena (ADR-026), con el coloso seleccionado: cercanía en amarillo,
        // vista en azul (si está encendida) y tacto fino alrededor de cada punto débil en naranja.
        void OnDrawGizmosSelected()
        {
            ColossusBody b = body != null ? body : GetComponent<ColossusBody>();
            WeakPoints w = weakPoints != null ? weakPoints : GetComponent<WeakPoints>();
            EncounterTuning t = w != null ? w.Tuning : null;
            Transform head = b != null ? b.Bone(ColossusBone.Head) : null;
            if (t == null || head == null) return;

            Gizmos.color = new Color(1f, 0.85f, 0.1f, 0.6f);
            Gizmos.DrawWireSphere(head.position, t.awakenRadius);
            if (t.useVision)
            {
                Gizmos.color = new Color(0.2f, 0.6f, 1f, 0.7f);
                const int rays = 12;
                for (int i = 0; i < rays; i++)
                {
                    Quaternion around = Quaternion.AngleAxis(360f * i / rays, head.forward);
                    Vector3 edge = around * (Quaternion.AngleAxis(t.visionHalfAngle, head.up) * head.forward);
                    Gizmos.DrawLine(head.position, head.position + edge * t.visionRadius);
                }
            }
            Gizmos.color = new Color(1f, 0.5f, 0.1f, 0.5f);
            for (int i = 0; i < t.PointCount; i++)
            {
                Transform bone = b.Bone(t.points[i].bone);
                if (bone != null) Gizmos.DrawWireSphere(bone.TransformPoint(t.points[i].center * b.Size), t.weakPointAlertRadius);
            }
        }

        bool AllClimbersDown()
        {
            down.Clear();
            foreach (IClimberView climber in ClimberRegistry.All) down.Add(climber.IsIncapacitated);
            return EncounterFlow.AllDown(down);
        }
    }
}
