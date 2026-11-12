using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Preferencias de control del jugador local (S1 · B6, issue #35). No son números de ajuste del juego sino opciones
    /// de cada jugador; por ahora se cambian en el asset y más adelante desde un menú de opciones (remapeo, GDD 7 y 8).
    /// Solo las lee el dueño de su escalador, así que cada máquina usa las suyas.
    /// </summary>
    [CreateAssetMenu(fileName = "ControlPreferences", menuName = "ANDES/Jugador/Control Preferences")]
    public class ControlPreferences : ScriptableObject
    {
        [Tooltip("Mantener: agarrado mientras se mantiene el botón. Alternar: un toque agarra y otro suelta; se apaga " +
                 "solo al terminar la escalada (soltarse con salto, agotarse, coronar o bajar al suelo). Accesibilidad " +
                 "motora, GDD 4.1 y 8. Se puede cambiar en juego.")]
        public GripMode gripMode = GripMode.Hold;
    }
}
