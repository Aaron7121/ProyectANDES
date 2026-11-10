using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Números de ajuste del agarre y del aliento (S1 · B3, issue #29; los usa el agarre de B4, issue #30, y el aliento
    /// de B5, issue #31). Los del aliento son los valores iniciales del GDD 4.6; los del agarre los propone el S1 porque
    /// el GDD no los fija. Se validan en el playtest del S1 (issue #37).
    /// </summary>
    [CreateAssetMenu(fileName = "ClimbTuning", menuName = "ANDES/Jugador/Climb Tuning")]
    public class ClimbTuning : ScriptableObject
    {
        [Header("Aliento (GDD 4.6)")]
        [Tooltip("Aliento máximo.")]
        [Min(1f)] public float maxBreath = 100f;

        [Tooltip("Aliento por segundo que gasta trepar (moverse agarrado).")]
        [Min(0f)] public float climbCostPerSecond = 10f;

        [Tooltip("Aliento por segundo que gasta colgar quieto. Valor del issue #34 (D2), pendiente de entrar en la " +
                 "tabla 4.6 del GDD.")]
        [Min(0f)] public float hangCostPerSecond = 3f;

        [Tooltip("Aliento por segundo que se recupera de pie sobre una superficie pisable (no más inclinada que " +
                 "walkableSlopeLimit de MovementTuning), quieto o caminando, o en un ancla.")]
        [Min(0f)] public float restRecoveryPerSecond = 30f;

        [Tooltip("Fracción del aliento máximo que hay que recuperar tras agotarlo para volver a hacer acciones que " +
                 "gastan aliento (agarrarse, y más adelante correr o saltar en la pared). 1 = la barra llena, como el " +
                 "agotamiento de Breath of the Wild (GDD 4.1, decidido por Joel el 10 nov 2026); 0 = basta con " +
                 "recuperar algo.")]
        [Range(0f, 1f)] public float exhaustionRecoveryFraction = 1f;

        [Header("Agarre")]
        [Tooltip("Alcance de agarre: distancia máxima desde el eje del cuerpo hasta la superficie, en metros.")]
        [Min(0.1f)] public float grabReach = 0.8f;

        [Tooltip("Radio de la esfera con que se busca superficie delante del pecho, en metros. Mayor = más permisivo " +
                 "con la puntería.")]
        [Min(0.01f)] public float grabProbeRadius = 0.2f;

        [Tooltip("Altura de las manos sobre los pies, en metros. Desde ahí se busca superficie y se cuelga el cuerpo.")]
        [Min(0f)] public float gripHeight = 1.2f;

        [Tooltip("Distancia del eje del cuerpo a la superficie mientras escala, en metros. Debe superar radio + skin " +
                 "width del CharacterController (0,43 m) para que al soltarse no quede dentro de la pared.")]
        [Min(0f)] public float surfaceOffset = 0.45f;

        [Tooltip("Inclinación mínima, en grados respecto al suelo plano, para que una superficie se escale en vez de " +
                 "pisarse. 90 = pared vertical; más de 90 = voladizo. Conviene igualarla a walkableSlopeLimit de " +
                 "MovementTuning.")]
        [Range(1f, 180f)] public float minClimbAngle = 45f;

        [Tooltip("Capas en las que se buscan superficies. Además, solo se agarra lo que tiene el componente Climbable.")]
        public LayerMask surfaceLayers = Physics.DefaultRaycastLayers;

        [Tooltip("Segundos tras soltarse en los que no se puede volver a agarrar, para no engancharse en el acto.")]
        [Min(0f)] public float regrabDelay = 0.3f;

        [Tooltip("Velocidad con que el escalador se separa de la pared al soltarse con el botón de saltar, en m/s.")]
        [Min(0f)] public float releasePushSpeed = 2f;

        [Header("Escalar")]
        [Tooltip("Velocidad al trepar con el stick a fondo, en m/s.")]
        [Min(0f)] public float climbSpeed = 1.5f;

        [Tooltip("Al llegar arriba, distancia hacia dentro del borde donde se busca suelo para ponerse de pie, en " +
                 "metros. Debe superar el radio del CharacterController.")]
        [Min(0f)] public float mantleReach = 0.6f;

        [Tooltip("Al llegar arriba, altura sobre las manos desde la que se busca ese suelo, en metros. También es lo " +
                 "que puede bajar por debajo de las manos.")]
        [Min(0f)] public float mantleProbeHeight = 1f;

        [Tooltip("Al bajar trepando, distancia de los pies al suelo a la que el escalador se suelta y camina, en metros.")]
        [Min(0f)] public float climbGroundDistance = 0.2f;

        /// <summary>Los números del aliento como los usa <see cref="Breath"/>.</summary>
        public BreathRates BreathRates =>
            new(maxBreath, climbCostPerSecond, hangCostPerSecond, restRecoveryPerSecond, exhaustionRecoveryFraction);
    }
}
