using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ANDES.Player
{
    /// <summary>
    /// Entrada del escalador con Input System (S1 · B2, issue #28): acciones Move, Look, Jump, Grab y Sprint del mapa
    /// Player de AndesControls. Solo el dueño activa las acciones; en las copias de los demás jugadores todo lee cero.
    /// Grab, Sprint y Jump dan el estado crudo del botón; el motor lo pasa por <see cref="PressIntent"/> (agarre, B4 y
    /// B6, issues #30 y #35; correr, B10, issue #45) o por <see cref="WallJumpCharge"/> (carga del salto en la pared,
    /// B9, issue #44) según el <see cref="PressMode"/> de cada acción en <see cref="ControlPreferences"/>.
    /// </summary>
    public class ClimberInput : NetworkBehaviour
    {
        [SerializeField, Tooltip("Asset AndesControls (Assets/_Project/Input).")]
        InputActionAsset actions;

        [SerializeField, Tooltip("Asset ControlPreferences (Assets/_Project/Tuning) con el modo mantener o alternar " +
                                 "del agarre, de correr y de la carga del salto. Sin asignar, todo se mantiene.")]
        ControlPreferences preferences;

        InputActionMap playerMap;
        InputAction move, look, jump, grab, sprint;

        /// <summary>True solo en la copia del jugador local, con las acciones activas.</summary>
        public bool IsActive => playerMap is { enabled: true };

        /// <summary>
        /// Fuente alternativa (bot del banco de medición, S2-2, issue #55). Asignada en el dueño, sustituye a las acciones:
        /// la cámara no gira y todo se mantiene, sin modo alternar.
        /// </summary>
        public IClimberInputSource Source { get; set; }

        /// <summary>Dirección de marcha del stick o WASD, con magnitud de 0 a 1.</summary>
        public Vector2 Move => Source != null ? Vector2.ClampMagnitude(Source.Move, 1f)
            : IsActive ? Vector2.ClampMagnitude(move.ReadValue<Vector2>(), 1f) : Vector2.zero;

        /// <summary>
        /// Giro de cámara. Con ratón son píxeles de este frame; con mando es la inclinación del stick (-1 a 1).
        /// <see cref="LookIsPointer"/> dice cuál de los dos es.
        /// </summary>
        public Vector2 Look => Source == null && IsActive ? look.ReadValue<Vector2>() : Vector2.zero;

        /// <summary>True si el último giro de cámara vino del ratón (delta por frame, no se escala por tiempo).</summary>
        public bool LookIsPointer => Source == null && IsActive && look.activeControl?.device is Pointer;

        /// <summary>True en el frame en que se pulsa saltar.</summary>
        public bool JumpPressedThisFrame => Source?.JumpPressedThisFrame ?? (IsActive && jump.WasPressedThisFrame());

        /// <summary>True mientras se mantiene saltar (estado crudo, sin el modo alternar de la carga).</summary>
        public bool JumpHeld => Source?.JumpHeld ?? (IsActive && jump.IsPressed());

        /// <summary>
        /// Modo de la carga del salto en la pared elegido en <see cref="ControlPreferences"/> (B9, issue #44). Se relee
        /// cada frame.
        /// </summary>
        public PressMode JumpChargeMode => Source == null && preferences != null ? preferences.jumpChargeMode : PressMode.Hold;

        /// <summary>Modo del agarre elegido en <see cref="ControlPreferences"/> (B6, issue #35). Se relee cada frame.</summary>
        public PressMode GripMode => Source == null && preferences != null ? preferences.gripMode : PressMode.Hold;

        /// <summary>True mientras se mantiene el botón de agarre (estado crudo, sin el modo alternar).</summary>
        public bool GrabHeld => Source?.GrabHeld ?? (IsActive && grab.IsPressed());

        /// <summary>True en el frame en que se pulsa el agarre.</summary>
        public bool GrabPressedThisFrame => Source?.GrabPressedThisFrame ?? (IsActive && grab.WasPressedThisFrame());

        /// <summary>Modo de correr elegido en <see cref="ControlPreferences"/> (B10, issue #45). Se relee cada frame.</summary>
        public PressMode SprintMode => Source == null && preferences != null ? preferences.sprintMode : PressMode.Hold;

        /// <summary>True mientras se mantiene el botón de correr (estado crudo, sin el modo alternar).</summary>
        public bool SprintHeld => Source?.SprintHeld ?? (IsActive && sprint.IsPressed());

        /// <summary>True en el frame en que se pulsa correr.</summary>
        public bool SprintPressedThisFrame => Source?.SprintPressedThisFrame ?? (IsActive && sprint.WasPressedThisFrame());

        public override void OnNetworkSpawn()
        {
            if (!IsOwner) return;

            if (actions == null)
            {
                Debug.LogError($"[{nameof(ClimberInput)}] Falta asignar el asset AndesControls en el prefab.", this);
                return;
            }

            playerMap = actions.FindActionMap("Player", throwIfNotFound: true);
            move = playerMap.FindAction("Move", throwIfNotFound: true);
            look = playerMap.FindAction("Look", throwIfNotFound: true);
            jump = playerMap.FindAction("Jump", throwIfNotFound: true);
            grab = playerMap.FindAction("Grab", throwIfNotFound: true);
            sprint = playerMap.FindAction("Sprint", throwIfNotFound: true);

            // Cada mando, a un solo jugador del PC: hasta asignarle uno, este jugador solo usa teclado y ratón.
            gamepads.Changed += ApplyDevices;
            InputSystem.onDeviceChange += OnDeviceChange;
            ApplyDevices();
            playerMap.Enable();
        }

        public override void OnNetworkDespawn()
        {
            playerMap?.Disable();
            playerMap = null;
            ReleaseGamepad();
        }

        public override void OnDestroy()
        {
            ReleaseGamepad(); // Play Mode puede terminar sin despawn: que el mando no quede reservado
            base.OnDestroy();
        }

        void Update()
        {
            if (IsActive) gamepads.Tick(Application.isFocused);
        }

        // -------------------------------------------------------------------------------------------------------------
        // Mandos: cada uno, de un solo jugador (GamepadClaim).

        readonly GamepadClaim gamepads = new();

        /// <summary>Mando asignado a este jugador, o null si aún no pulsó ninguno con la ventana enfocada.</summary>
        public Gamepad Gamepad => gamepads.Owned;

        // Las acciones solo escuchan los dispositivos que no son mandos, más el mando de este jugador.
        void ApplyDevices()
        {
            if (actions == null) return;
            var devices = new System.Collections.Generic.List<InputDevice>();
            foreach (InputDevice device in InputSystem.devices)
                if (device is not UnityEngine.InputSystem.Gamepad || device == gamepads.Owned) devices.Add(device);
            actions.devices = devices.ToArray();
        }

        void OnDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (change is InputDeviceChange.Added or InputDeviceChange.Removed or InputDeviceChange.Reconnected)
                ApplyDevices();
        }

        void ReleaseGamepad()
        {
            InputSystem.onDeviceChange -= OnDeviceChange;
            gamepads.Changed -= ApplyDevices;
            gamepads.Release();
            if (actions != null && IsOwner) actions.devices = null; // el asset es compartido: sin filtro al terminar
        }
    }
}
