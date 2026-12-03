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
    /// <see cref="EncounterTuning.awakenRadius"/> de su cabeza. F5 (<see cref="ColossusDebugKeys"/>) también lo
    /// despierta, para depurar.</item>
    /// <item>En curso: cuenta el tiempo y las caídas que hieren (<see cref="EncounterSignals.FallHurt"/>). Gana cuando
    /// <see cref="WeakPoints"/> declara la victoria; pierde si todos los escaladores quedan incapacitados a la vez.</item>
    /// <item>Victoria o Derrota: se ve el resultado <see cref="EncounterTuning.resultSeconds"/>; luego, el Fin.</item>
    /// <item>Reiniciar (<see cref="ServerRestart"/>, desde la pantalla de fin): el coloso vuelve a Calma, los puntos a
    /// reposo, los escaladores a su punto de aparición con vida y aliento llenos y las anclas a 3
    /// (<see cref="EncounterSignals.Restarted"/>).</item>
    /// </list>
    /// </summary>
    [RequireComponent(typeof(ColossusBody), typeof(WeakPoints))]
    [DisallowMultipleComponent]
    public class EncounterDirector : NetworkBehaviour
    {
        [SerializeField, Tooltip("Depuración: escribe en la consola del anfitrión cada cambio de fase.")]
        bool logPhases = true;

        readonly NetworkVariable<EncounterState> state = new();
        readonly List<Vector3> near = new();
        readonly List<bool> down = new();
        ColossusBody body;
        WeakPoints weakPoints;

        /// <summary>El encuentro spawneado en esta máquina, o null. Lo lee la interfaz.</summary>
        public static EncounterDirector Current { get; private set; }

        /// <summary>Estado tal como lo publicó el anfitrión.</summary>
        public EncounterState State => state.Value;

        public WeakPoints WeakPoints => weakPoints;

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
        }

        public override void OnNetworkSpawn()
        {
            Current = this;
            if (!IsServer) return;
            state.Value = EncounterFlow.Prepare(NetworkManager.ServerTime.Time);
            EncounterSignals.FallHurt += OnFallHurt;
        }

        public override void OnNetworkDespawn()
        {
            if (Current == this) Current = null;
            EncounterSignals.FallHurt -= OnFallHurt;
        }

        void Update()
        {
            if (!IsSpawned || !IsServer || weakPoints.Tuning == null) return;
            double now = body.SampleTime;
            EncounterState s = state.Value;
            EncounterState next;
            switch (s.Phase)
            {
                case EncounterPhase.Preparation:
                    ColossusPhase phase = ColossusStates.PhaseAt(body.State, now);
                    bool awake = phase is ColossusPhase.Awaken or ColossusPhase.Chaos; // F5, en depuración
                    if (!awake && phase == ColossusPhase.Calm && AnyClimberNearHead()) awake = body.RequestAwaken();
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
            EncounterSignals.RaiseRestarted(); // escaladores a su punto de aparición, anclas a 3
            return true;
        }

        void OnFallHurt(ulong clientId)
        {
            if (EncounterFlow.TryCountFall(state.Value, out EncounterState next)) state.Value = next;
        }

        void Publish(in EncounterState next, string why)
        {
            state.Value = next;
            if (!logPhases) return;
            Debug.Log($"[{nameof(EncounterDirector)}] t={Now:0.00} · {next.Phase} ({why})" +
                      (next.Phase is EncounterPhase.Victory or EncounterPhase.Defeat
                          ? $": {EncounterFlow.Clock(next.Seconds)}, {next.Falls} caídas"
                          : ""), this);
        }

        bool AnyClimberNearHead()
        {
            Transform head = body.Bone(ColossusBone.Head);
            if (head == null) return false;
            near.Clear();
            foreach (IClimberView climber in ClimberRegistry.All)
                if (!climber.IsIncapacitated)
                    near.Add(climber.BodyCenter);
            return EncounterFlow.AnyWithin(near, head.position, weakPoints.Tuning.awakenRadius);
        }

        bool AllClimbersDown()
        {
            down.Clear();
            foreach (IClimberView climber in ClimberRegistry.All) down.Add(climber.IsIncapacitated);
            return EncounterFlow.AllDown(down);
        }
    }
}
