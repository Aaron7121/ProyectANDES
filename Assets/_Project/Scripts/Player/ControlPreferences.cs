using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Preferencias de control del jugador local (S1 · B6, issue #35). No son números de ajuste del juego sino opciones
    /// de cada jugador; por ahora se cambian en el asset y más adelante desde un menú de opciones (remapeo, GDD 7 y 8).
    /// Solo las lee el dueño de su escalador, así que cada máquina usa las suyas. Toda acción que se sostiene tiene su
    /// modo alternar (GDD 8): el agarre, correr (B10, issue #45), la carga del salto en la pared (B9, issue #44) y
    /// activar un punto débil (S4 · B1, issue #82).
    /// El salto variable se puede apagar para que el salto completo no exija mantener el botón (ADR-024).
    /// </summary>
    [CreateAssetMenu(fileName = "ControlPreferences", menuName = "ANDES/Jugador/Control Preferences")]
    public class ControlPreferences : ScriptableObject
    {
        [Tooltip("Mantener: agarrado mientras se mantiene el botón. Alternar: un toque agarra y otro suelta; se apaga " +
                 "solo al terminar la escalada (soltarse con salto, agotarse, coronar o bajar al suelo). Accesibilidad " +
                 "motora, GDD 4.1 y 8. Se puede cambiar en juego.")]
        public PressMode gripMode = PressMode.Hold;

        [Tooltip("Mantener: corre mientras se mantiene el botón. Alternar: un toque empieza a correr y otro para; se " +
                 "apaga solo al pararse, agarrarse o agotarse. Accesibilidad motora, GDD 4.1 y 8. Se puede cambiar en " +
                 "juego.")]
        public PressMode sprintMode = PressMode.Hold;

        [Tooltip("Carga del salto en la pared. Mantener: carga mientras se mantiene saltar y salta al soltar. " +
                 "Alternar: un toque empieza la carga y otro la suelta; dos toques seguidos dan el salto corto. " +
                 "Accesibilidad motora, GDD 4.1 y 8. Se puede cambiar en juego.")]
        public PressMode jumpChargeMode = PressMode.Hold;

        [Tooltip("Activar un punto débil. Mantener: carga mientras se mantiene el botón. Alternar: un toque empieza y " +
                 "otro para; se apaga solo al completarse o cortarse la carga. Encendido lejos de un punto, espera a " +
                 "estar al alcance. Accesibilidad motora, GDD 8. Se puede cambiar en juego.")]
        public PressMode activateMode = PressMode.Hold;

        [Tooltip("Salto variable desde el suelo (ADR-024): un toque da el salto corto y mantener saltar, el completo. " +
                 "Apagado, cualquier pulsación da el salto completo, así que nunca hay que mantener el botón " +
                 "(accesibilidad motora, GDD 8). Se puede cambiar en juego.")]
        public bool variableJump = true;

        [Header("Accesibilidad")]
        [Tooltip("Intensidad del temblor de cámara en los impactos. Cero lo desactiva.")]
        [Range(0f, 1f)] public float cameraShake = 1f;

        [Tooltip("Intensidad de la vibración del mando asignado. Cero la desactiva.")]
        [Range(0f, 1f)] public float gamepadRumble = 1f;
    }
}
