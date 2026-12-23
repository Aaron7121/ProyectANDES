using ANDES.Core;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Vida del escalador en red (S1 · B7, issue #46; GDD 4.7; ADR-011). El anfitrión es dueño de las caídas (ADR-002):
    /// lleva la <see cref="Life"/> de cada escalador, aplica el daño y es el único que escribe la vida replicada. El
    /// dueño del escalador, que es quien lo mueve, mide la altura de cada caída (del punto más alto del vuelo a donde
    /// aterriza) y se la envía; el anfitrión calcula el daño con su <see cref="LifeTuning"/>. Agarrarse en el aire corta
    /// la caída sin daño.
    /// <para>Con la vida en cero, provisional hasta decidir el desplomado y rescate (GDD, sección 13): el anfitrión la
    /// rellena y el dueño reaparece en su punto de aparición. La vida no se cura sola; en el banco se cura con el menú
    /// contextual del componente en el anfitrión.</para>
    /// <para>La altura se mide en espacio de mundo: sobre una superficie que se mueve, la caída relativa a ella llega con
    /// el S2 (issue #50). Caer al agua no hiere, cuando haya agua.</para>
    /// </summary>
    [RequireComponent(typeof(ClimberMotor))]
    public class ClimberLife : NetworkBehaviour
    {
        [SerializeField, Tooltip("Asset LifeTuning con la vida máxima y el daño por caída.")]
        LifeTuning tuning;

        [SerializeField, Tooltip("Depuración: escribe en la consola cada caída que hiere y cada reaparición.")]
        bool logDamage;

        // Vida entre 0 y 1: la escribe solo el anfitrión. Empieza llena para que nadie vea una barra vacía al aparecer.
        readonly NetworkVariable<float> fraction = new(
            1f, NetworkVariableReadPermission.Everyone, NetworkVariableWritePermission.Server);

        ClimberMotor motor;
        ClimberSync sync;
        Life life; // solo en el anfitrión

        // Dueño: caída en curso, medida respecto a lo que dejó si aterriza en el mismo cuerpo (S2-3, issue #50).
        readonly FallMeter fall = new();
        NetworkObject fallBody; // cuerpo del que salió (la plataforma, el coloso); null = mundo

        /// <summary>Vida entre 0 y 1, en cualquier copia.</summary>
        public float Normalized => fraction.Value;

        /// <summary>La vida máxima y el daño por caída (lo lee también la animación del aterrizaje duro).</summary>
        public LifeTuning Tuning => tuning;

        /// <summary>Golpe no mortal confirmado por el anfitrión. Solo presentación en cada copia.</summary>
        public event System.Action HitReceived;

        void Awake()
        {
            motor = GetComponent<ClimberMotor>();
            sync = GetComponent<ClimberSync>();
        }

        public override void OnNetworkSpawn()
        {
            if (tuning == null)
                Debug.LogError($"[{nameof(ClimberLife)}] Falta asignar LifeTuning en el prefab.", this);

            if (IsServer)
            {
                life = new Life(tuning != null ? tuning.maxLife : 100f);
                Publish();
                EventBus.Subscribe<EncounterRestarted>(OnEncounterRestarted);
                EventBus.Subscribe<ClimberHit>(OnClimberHit);
            }

            if (IsOwner) motor.StateChanged += OnStateChanged;
        }

        public override void OnNetworkDespawn()
        {
            motor.StateChanged -= OnStateChanged;
            EventBus.Unsubscribe<EncounterRestarted>(OnEncounterRestarted);
            EventBus.Unsubscribe<ClimberHit>(OnClimberHit);
        }

        void Update()
        {
            if (IsServer && tuning != null && life != null && !Mathf.Approximately(life.Max, tuning.maxLife))
            {
                life.SetMax(tuning.maxLife); // se relee el ajuste por si cambia en juego
                Publish();
            }

            if (fall.Active) fall.Sample(transform.position);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Dueño: mide las caídas.

        void OnStateChanged(ClimberState previous, ClimberState next)
        {
            if (next == ClimberState.Fall)
            {
                // La base del último frame (lo que pisaba o agarraba) aún está en el motor: el cambio va antes de guardarla.
                IClimbSurface from = motor.CurrentBase;
                fallBody = BodyOf(from);
                fall.Begin(transform.position, fallBody != null ? from.Frame : null);
                return;
            }

            if (!fall.Active) return;
            if (next is ClimberState.Climb or ClimberState.Hang)
            {
                fall.Cancel(); // se agarró en el aire o lo sujetó la cuerda de un ancla (S4 · B5): no hay golpe
                return;
            }

            bool sameBody = fallBody != null && BodyOf(motor.GroundSurface) == fallBody;
            float height = fall.End(transform.position, sameBody);
            if (height > 0f) ReportFallRpc(height);
        }

        // El cuerpo en red al que pertenece una superficie: la pared y la losa de la plataforma comparten el suyo.
        static NetworkObject BodyOf(IClimbSurface surface) =>
            surface.IsUsable() && surface is NetworkBehaviour behaviour ? behaviour.NetworkObject : null;

        // -------------------------------------------------------------------------------------------------------------
        // Anfitrión: aplica el daño.

        // El anfitrión ya resolvió el contacto. Solo el dueño mueve el CharacterController.
        void OnClimberHit(ClimberHit hit)
        {
            if (!IsServer || !IsSpawned || hit.ClientId != OwnerClientId || life == null) return;
            ShowHit(hit);
            if (hit.Damage > 0f && !Hurt(hit.Damage)) return;
            if ((hit.Push != Vector3.zero || hit.Detach) && sync != null)
                PushRpc(hit.Push, hit.Detach, hit.RegrabBlock, sync.TeleportCount);
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        void PushRpc(Vector3 push, bool detach, float regrabBlock, byte teleportCount)
        {
            if (teleportCount != motor.TeleportCount) return;
            if (detach) motor.ApplyDetachPush(push, regrabBlock);
            else motor.ApplyImpact(push);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        void ReportFallRpc(float height)
        {
            if (life == null || tuning == null) return;

            float damage = tuning.FallDamageFor(Mathf.Clamp(height, 0f, 10000f));
            if (damage <= 0f) return;
            if (logDamage) Debug.Log($"[{nameof(ClimberLife)} {OwnerClientId}] Caída de {height:0.0} m.", this);
            EventBus.Publish(new ClimberFellHurt { ClientId = OwnerClientId }); // la pantalla de fin cuenta las caídas (S4 · B4)
            Hurt(damage);
        }

        // El tropiezo se ve en todas las copias; el empujón va aparte, solo al dueño. Vale con daño o sin él (un esbirro de
        // tierra también hace tropezar). El golpe mortal no se muestra: reaparece.
        void ShowHit(ClimberHit hit)
        {
            if (sync == null || life.Current <= hit.Damage) return;
            if (hit.Damage > 0f || hit.Push != Vector3.zero) HitRpc(sync.TeleportCount);
        }

        [Rpc(SendTo.Everyone, InvokePermission = RpcInvokePermission.Server)]
        void HitRpc(byte teleportCount)
        {
            if (sync != null && teleportCount == sync.TeleportCount) HitReceived?.Invoke();
        }

        // Tras un golpe mortal, la vida se rellena inmediatamente. No empujar al reaparecido.
        bool Hurt(float damage)
        {
            life.TakeDamage(damage);
            if (logDamage)
                Debug.Log($"[{nameof(ClimberLife)} {OwnerClientId}] −{damage:0} de vida, queda {life.Current:0}.", this);

            bool survived = !life.IsDown;
            if (!survived)
            {
                // Provisional (GDD 4.7, sección 13): se rellena y reaparece.
                life.Refill();
                RespawnRpc();
                EventBus.Publish(new ClimberRespawned { ClientId = OwnerClientId }); // Rope lo desata de su ancla (S4 · B5)
                if (logDamage) Debug.Log($"[{nameof(ClimberLife)} {OwnerClientId}] Vida a cero: reaparece.", this);
            }
            Publish();
            return survived;
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        void RespawnRpc()
        {
            fall.Cancel();
            motor.Teleport(motor.SpawnPoint);
        }

        // Reinicio del encuentro (S4 · B3, issue #84): vida llena aquí y, en el dueño, a su punto de aparición con el
        // aliento lleno. En las dos ventanas, porque cada dueño mueve a su escalador.
        void OnEncounterRestarted(EncounterRestarted _)
        {
            if (life == null) return;
            life.Refill();
            Publish();
            RestartRpc();
        }

        [Rpc(SendTo.Owner, InvokePermission = RpcInvokePermission.Server)]
        void RestartRpc()
        {
            fall.Cancel();
            motor.Teleport(motor.SpawnPoint);
            motor.Breath.Refill();
        }

        void Publish() => fraction.Value = life.Normalized;

        // -------------------------------------------------------------------------------------------------------------
        // Depuración en el banco: menú contextual del componente, en la copia del anfitrión.

        [ContextMenu("Curar (depuración, en el anfitrión)")]
        void DebugHeal() => DebugChange(heal: true);

        [ContextMenu("Herir 25 (depuración, en el anfitrión)")]
        void DebugHurt() => DebugChange(heal: false);

        void DebugChange(bool heal)
        {
            if (!IsServer || life == null)
            {
                Debug.LogWarning($"[{nameof(ClimberLife)}] Solo el anfitrión cambia la vida, y en Play Mode.", this);
                return;
            }

            if (heal)
            {
                life.Refill();
                Publish();
            }
            else
            {
                Hurt(25f);
            }
        }
    }
}
