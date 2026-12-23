using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ANDES.Player
{
    /// <summary>
    /// Entrada del escalador con Input System (S1 · B2, issue #28): acciones Move, Look, Jump, Grab, Sprint, Activate, Anchor y Restart
    /// (S4 · B1, issue #82) del mapa Player de AndesControls. Solo el dueño activa las acciones; en las copias de los
    /// demás jugadores todo lee cero.
    /// Grab, Sprint y Jump dan el estado crudo del botón; el motor lo pasa por <see cref="PressIntent"/> (agarre, B4 y
    /// B6, issues #30 y #35; correr, B10, issue #45) o por <see cref="WallJumpCharge"/> (carga del salto en la pared,
    /// B9, issue #44) según el <see cref="PressMode"/> de cada acción en <see cref="ControlPreferences"/>. Activate (activar
    /// un punto débil) pasa por su <see cref="PressIntent"/> en <c>ClimberSync.View.cs</c> (ADR-021).
    /// </summary>
    public class ClimberInput : NetworkBehaviour
    {
        [SerializeField, Tooltip("Asset AndesControls (Assets/_Project/Input).")]
        InputActionAsset actions;

        [SerializeField, Tooltip("Asset ControlPreferences (Assets/_Project/Tuning) con el modo mantener o alternar " +
                                 "del agarre, de correr, de la carga del salto y de activar. Sin asignar, todo se " +
                                 "mantiene.")]
        ControlPreferences preferences;

        InputActionMap playerMap;
        InputAction move, look, jump, grab, sprint, activate, anchorAction, restart;

        /// <summary>True solo en la copia del jugador local, con las acciones activas.</summary>
        public bool IsActive => playerMap is { enabled: true };

        /// <summary>Durante la reacción se conserva la cámara y el reinicio de la partida.</summary>
        public bool ActionsLocked { get; private set; }
        bool CanAct => IsActive && !ActionsLocked;
        internal void LockActions() => ActionsLocked = true;
        internal void UnlockActions() => ActionsLocked = false;

        /// <summary>Dirección de marcha del stick o WASD, con magnitud de 0 a 1.</summary>
        public Vector2 Move => CanAct ? Vector2.ClampMagnitude(move.ReadValue<Vector2>(), 1f) : Vector2.zero;

        /// <summary>
        /// Giro de cámara. Con ratón son píxeles de este frame; con mando es la inclinación del stick (-1 a 1).
        /// <see cref="LookIsPointer"/> dice cuál de los dos es.
        /// </summary>
        public Vector2 Look => IsActive ? look.ReadValue<Vector2>() : Vector2.zero;

        /// <summary>True si el último giro de cámara vino del ratón (delta por frame, no se escala por tiempo).</summary>
        public bool LookIsPointer => IsActive && look.activeControl?.device is Pointer;

        /// <summary>True en el frame en que se pulsa saltar.</summary>
        public bool JumpPressedThisFrame => CanAct && jump.WasPressedThisFrame();

        /// <summary>True mientras se mantiene saltar (estado crudo, sin el modo alternar de la carga).</summary>
        public bool JumpHeld => CanAct && jump.IsPressed();

        /// <summary>
        /// Salto variable encendido en <see cref="ControlPreferences"/> (ADR-024). Apagado, soltar saltar no recorta el
        /// salto. Se relee cada frame.
        /// </summary>
        public bool VariableJump => preferences == null || preferences.variableJump;

        public float CameraShake => preferences != null ? Mathf.Clamp01(preferences.cameraShake) : 1f;
        public float GamepadRumble => preferences != null ? Mathf.Clamp01(preferences.gamepadRumble) : 1f;

        /// <summary>
        /// Modo de la carga del salto en la pared elegido en <see cref="ControlPreferences"/> (B9, issue #44). Se relee
        /// cada frame.
        /// </summary>
        public PressMode JumpChargeMode => preferences != null ? preferences.jumpChargeMode : PressMode.Hold;

        /// <summary>Modo del agarre elegido en <see cref="ControlPreferences"/> (B6, issue #35). Se relee cada frame.</summary>
        public PressMode GripMode => preferences != null ? preferences.gripMode : PressMode.Hold;

        /// <summary>True mientras se mantiene el botón de agarre (estado crudo, sin el modo alternar).</summary>
        public bool GrabHeld => CanAct && grab.IsPressed();

        /// <summary>True en el frame en que se pulsa el agarre.</summary>
        public bool GrabPressedThisFrame => CanAct && grab.WasPressedThisFrame();

        /// <summary>Modo de correr elegido en <see cref="ControlPreferences"/> (B10, issue #45). Se relee cada frame.</summary>
        public PressMode SprintMode => preferences != null ? preferences.sprintMode : PressMode.Hold;

        /// <summary>True mientras se mantiene el botón de correr (estado crudo, sin el modo alternar).</summary>
        public bool SprintHeld => CanAct && sprint.IsPressed();

        /// <summary>True en el frame en que se pulsa correr.</summary>
        public bool SprintPressedThisFrame => CanAct && sprint.WasPressedThisFrame();

        /// <summary>
        /// Modo de activar un punto débil elegido en <see cref="ControlPreferences"/> (B1, issue #82). Se relee cada frame.
        /// </summary>
        public PressMode ActivateMode => preferences != null ? preferences.activateMode : PressMode.Hold;

        /// <summary>True mientras se mantiene el botón de activar (estado crudo, sin el modo alternar).</summary>
        public bool ActivateHeld => CanAct && activate.IsPressed();

        /// <summary>True en el frame en que se pulsa activar.</summary>
        public bool ActivatePressedThisFrame => CanAct && activate.WasPressedThisFrame();

        /// <summary>
        /// True en el frame en que se pulsa la acción del ancla (S4 · B5, issue #88): agarrado, clava un ancla o se ata a
        /// la cercana; atado, se suelta. Una pulsación, nunca repetida (GDD 8).
        /// </summary>
        public bool AnchorPressedThisFrame => CanAct && anchorAction != null && anchorAction.WasPressedThisFrame();

        /// <summary>True en el frame en que se pulsa reiniciar (S4 · B4, issue #85: en la pantalla de fin, el anfitrión).</summary>
        public bool RestartPressedThisFrame => IsActive && restart != null && restart.WasPressedThisFrame();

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
            activate = playerMap.FindAction("Activate", throwIfNotFound: true);
            anchorAction = playerMap.FindAction("Anchor", throwIfNotFound: true);
            restart = playerMap.FindAction("Restart", throwIfNotFound: true);

            // Cada mando, a un solo jugador del PC: hasta asignarle uno, este jugador solo usa teclado y ratón.
            gamepads.Changed += ApplyDevices;
            InputSystem.onDeviceChange += OnDeviceChange;
            ApplyDevices();
            playerMap.Enable();
        }

        public override void OnNetworkDespawn()
        {
            UnlockActions();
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
