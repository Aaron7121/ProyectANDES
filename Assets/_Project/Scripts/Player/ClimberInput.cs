using Unity.Netcode;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ANDES.Player
{
    /// <summary>
    /// Entrada del escalador con Input System (S1 · B2, issue #28): acciones Move, Look, Jump y Grab del mapa Player
    /// de AndesControls. Solo el dueño activa las acciones; en las copias de los demás jugadores todo lee cero.
    /// Grab da el estado crudo del botón; el motor lo pasa por <see cref="GripIntent"/> según <see cref="GripMode"/>
    /// para el agarre (B4, issue #30) y su modo alternar (B6, issue #35).
    /// </summary>
    public class ClimberInput : NetworkBehaviour
    {
        [SerializeField, Tooltip("Asset AndesControls (Assets/_Project/Input).")]
        InputActionAsset actions;

        [SerializeField, Tooltip("Asset ControlPreferences (Assets/_Project/Tuning) con el modo del agarre. Sin " +
                                 "asignar, el agarre se mantiene.")]
        ControlPreferences preferences;

        InputActionMap playerMap;
        InputAction move, look, jump, grab;

        /// <summary>True solo en la copia del jugador local, con las acciones activas.</summary>
        public bool IsActive => playerMap is { enabled: true };

        /// <summary>Dirección de marcha del stick o WASD, con magnitud de 0 a 1.</summary>
        public Vector2 Move => IsActive ? Vector2.ClampMagnitude(move.ReadValue<Vector2>(), 1f) : Vector2.zero;

        /// <summary>
        /// Giro de cámara. Con ratón son píxeles de este frame; con mando es la inclinación del stick (-1 a 1).
        /// <see cref="LookIsPointer"/> dice cuál de los dos es.
        /// </summary>
        public Vector2 Look => IsActive ? look.ReadValue<Vector2>() : Vector2.zero;

        /// <summary>True si el último giro de cámara vino del ratón (delta por frame, no se escala por tiempo).</summary>
        public bool LookIsPointer => IsActive && look.activeControl?.device is Pointer;

        /// <summary>True en el frame en que se pulsa saltar.</summary>
        public bool JumpPressedThisFrame => IsActive && jump.WasPressedThisFrame();

        /// <summary>Modo del agarre elegido en <see cref="ControlPreferences"/> (B6, issue #35). Se relee cada frame.</summary>
        public GripMode GripMode => preferences != null ? preferences.gripMode : GripMode.Hold;

        /// <summary>True mientras se mantiene el botón de agarre (estado crudo, sin el modo alternar).</summary>
        public bool GrabHeld => IsActive && grab.IsPressed();

        /// <summary>True en el frame en que se pulsa el agarre.</summary>
        public bool GrabPressedThisFrame => IsActive && grab.WasPressedThisFrame();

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
            playerMap.Enable();
        }

        public override void OnNetworkDespawn()
        {
            playerMap?.Disable();
            playerMap = null;
        }
    }
}
