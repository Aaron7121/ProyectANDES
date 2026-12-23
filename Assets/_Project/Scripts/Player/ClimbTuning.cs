using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Números de ajuste del agarre, del aliento y del salto en la pared (S1 · B3, issue #29; los usan el agarre de B4,
    /// issue #30, el aliento de B5, issue #31, correr de B10, issue #45, el salto en la pared de B9, issue #44, y la
    /// Sacudida del coloso del S3 · B4, issue #70). Los
    /// del aliento y los del salto son los valores iniciales del GDD 4.6; los del agarre, y la velocidad y el toque del
    /// salto, los propone el S1 porque el GDD no los fija. Se validan en el playtest del S1 (issue #37).
    /// </summary>
    [CreateAssetMenu(fileName = "ClimbTuning", menuName = "ANDES/Jugador/Climb Tuning")]
    public class ClimbTuning : ScriptableObject
    {
        [Header("Aliento (GDD 4.6)")]
        [Tooltip("Aliento máximo.")]
        [Min(1f)] public float maxBreath = 100f;

        [Tooltip("Aliento por segundo que gasta trepar (moverse agarrado).")]
        [Min(0f)] public float climbCostPerSecond = 10f;

        [Tooltip("Aliento por segundo que gasta colgar quieto (GDD 4.6, añadido en D2, issue #34).")]
        [Min(0f)] public float hangCostPerSecond = 3f;

        [Tooltip("Aliento por segundo que gasta correr (GDD 4.6, propuesto; B10, issue #45). Mientras corre no " +
                 "recupera. La velocidad está en MovementTuning.")]
        [Min(0f)] public float sprintCostPerSecond = 5f;

        [Tooltip("Aliento por segundo que se recupera de pie sobre una superficie pisable (no más inclinada que " +
                 "walkableSlopeLimit de MovementTuning), quieto o caminando, o en un ancla.")]
        [Min(0f)] public float restRecoveryPerSecond = 30f;

        [Tooltip("Fracción del aliento máximo que hay que recuperar tras agotarlo para volver a hacer acciones que " +
                 "gastan aliento (agarrarse, correr o saltar en la pared). 1 = la barra llena, como el " +
                 "agotamiento de Breath of the Wild (GDD 4.1, decidido por Joel el 10 nov 2026); 0 = basta con " +
                 "recuperar algo.")]
        [Range(0f, 1f)] public float exhaustionRecoveryFraction = 1f;

        [Header("Agarre")]
        [Tooltip("Alcance de agarre: distancia máxima desde el eje del cuerpo hasta la superficie, en metros.")]
        [Min(0.1f)] public float grabReach = 0.8f;

        [Tooltip("Metros extra solo al iniciar el agarre. No amplía el paso entre caras al trepar.")]
        [Min(0f)] public float grabAssist = 0.2f;

        [Tooltip("Segundos para recuperar un agarre recién perdido de alcance. Se vuelve a comprobar la visibilidad.")]
        [Min(0f)] public float grabGraceTime = 0.12f;

        [Tooltip("Radio de la esfera con que se busca superficie delante del pecho, en metros. Mayor = más permisivo " +
                 "con la puntería.")]
        [Min(0.01f)] public float grabProbeRadius = 0.2f;

        [Tooltip("Altura de las manos sobre los pies, en metros. Desde ahí se busca superficie y se cuelga el cuerpo.")]
        [Min(0f)] public float gripHeight = 1.2f;

        [Tooltip("Distancia del eje del cuerpo a la superficie mientras escala, en metros. Debe superar radio + skin " +
                 "width del CharacterController (0,43 m) para que al soltarse no quede dentro de la pared.")]
        [Min(0f)] public float surfaceOffset = 0.45f;

        [Tooltip("Capas en las que se buscan superficies. Además, solo se agarra lo que tiene el componente Climbable, " +
                 "con cualquier ángulo (B8, issue #49).")]
        public LayerMask surfaceLayers = Physics.DefaultRaycastLayers;

        [Tooltip("Segundos tras soltarse en los que no se puede volver a agarrar, para no engancharse en el acto.")]
        [Min(0f)] public float regrabDelay = 0.3f;

        [Tooltip("Velocidad con que el escalador se separa de la pared al soltarse con el botón de saltar, en m/s.")]
        [Min(0f)] public float releasePushSpeed = 2f;

        [Header("Escalar")]
        [Tooltip("Velocidad al trepar con el stick a fondo, en m/s.")]
        [Min(0f)] public float climbSpeed = 1.5f;

        [Tooltip("Al llegar arriba de algo que no es escalable (si lo es, pasa por el borde agarrado), distancia hacia " +
                 "dentro del borde donde se busca suelo para ponerse de pie, en metros. Debe superar el radio del " +
                 "CharacterController.")]
        [Min(0f)] public float mantleReach = 0.6f;

        [Tooltip("Al llegar arriba de algo que no es escalable, altura sobre las manos desde la que se busca ese suelo, " +
                 "en metros. También es lo que puede bajar por debajo de las manos.")]
        [Min(0f)] public float mantleProbeHeight = 1f;

        [Tooltip("Al bajar trepando, distancia de los pies al suelo a la que el escalador se suelta y camina (si ese " +
                 "suelo no es escalable) o se queda apoyado (si lo es), en metros. Al soltar el agarre, se pone de pie " +
                 "si bajo el pecho hay suelo a no más de gripHeight más esta distancia.")]
        [Min(0f)] public float climbGroundDistance = 0.2f;

        [Header("Salto en la pared (GDD 4.1 y 4.6; B9, issue #44)")]
        [Tooltip("Distancia del salto corto (un toque de saltar con el stick inclinado), en metros por la superficie.")]
        [Min(0f)] public float wallJumpDistance = 2f;

        [Tooltip("Fracción del aliento máximo que cuesta el salto corto, de golpe. Si no alcanza, no salta.")]
        [Range(0f, 1f)] public float wallJumpCost = 0.2f;

        [Tooltip("Distancia del salto cargado al máximo, en metros. Entre el corto y este, en proporción a la carga.")]
        [Min(0f)] public float wallJumpChargedDistance = 4f;

        [Tooltip("Fracción del aliento máximo que cuesta el salto cargado al máximo. Entre el corto y este, en " +
                 "proporción a la carga. Si al soltar no alcanza, salta con la carga que puede pagar.")]
        [Range(0f, 1f)] public float wallJumpChargedCost = 0.4f;

        [Tooltip("Segundos manteniendo saltar (o entre los dos toques, en modo alternar) hasta la carga máxima.")]
        [Min(0f)] public float wallJumpChargeTime = 1f;

        [Tooltip("Pulsaciones más cortas que esto, en segundos, son un toque: salto corto, sin carga. La carga " +
                 "empieza a contar desde aquí. Propuesto: 0,2 s, el Default Tap Time del Input System.")]
        [Min(0f)] public float wallJumpTapTime = 0.2f;

        [Tooltip("Velocidad media del salto por la superficie, en m/s. Sale al doble y frena hasta parar al final. " +
                 "Propuesto: 4 veces la de trepar (GDD 4.1: por metro cuesta más que trepar pero avanza más rápido).")]
        [Min(0.1f)] public float wallJumpSpeed = 6f;

        [Header("Salto hacia atrás (GDD 4.1; B9, issue #44)")]
        [Tooltip("En una pared o un voladizo, saltar con el stick a no más de estos grados de «abajo» sale hacia atrás, " +
                 "separándose de la superficie, en vez de bajar por ella (decidido por Joel el 12 nov 2026). Con 30, las " +
                 "diagonales hacia abajo (45°) siguen saltando por la pared. Se carga y cuesta como el salto en la pared.")]
        [Range(0f, 89f)] public float backJumpAimAngle = 30f;

        [Tooltip("Velocidad horizontal con que se separa de la pared con un toque, en m/s. Con backJumpUpSpeed 4 y la " +
                 "gravedad de 20 de MovementTuning, recorre unos 2 m a la altura de salida (propuesto).")]
        [Min(0f)] public float backJumpAwaySpeed = 5f;

        [Tooltip("Velocidad horizontal con la carga máxima, en m/s: unos 4 m a la altura de salida (propuesto).")]
        [Min(0f)] public float backJumpChargedAwaySpeed = 10f;

        [Tooltip("Velocidad hacia arriba al salir, en m/s, igual con o sin carga (propuesto).")]
        [Min(0f)] public float backJumpUpSpeed = 4f;

        [Header("Sacudida del coloso (S3 · B4, issue #70; GDD 4.6)")]
        [Tooltip("Aliento por segundo que gasta aferrarse (agarrado, con el agarre mantenido o en modo alternar) " +
                 "mientras el coloso se sacude, se mueva o no; en vez del de trepar o colgar. 12: una Sacudida de 3 s " +
                 "cuesta 36, más que trepar. Antes 25 (75 por Sacudida, casi toda la barra); Joel pidió el 28 nov 2026 " +
                 "que gastara mucho menos (playtest de B1, issue #82). Sin aliento, se suelta.")]
        [Min(0f)] public float shakeGripCostPerSecond = 12f;

        [Header("Equilibrio de pie durante la Sacudida")]
        [Tooltip("Intervalo mínimo entre muestras del apoyo (s). Evita amplificar ruido a FPS altos.")]
        [Min(0.001f)] public float balanceSampleSeconds = 0.032f;

        [Tooltip("Un hueco mayor en el reloj reinicia el historial (s).")]
        [Min(0.001f)] public float balanceResetSeconds = 0.18f;

        [Tooltip("Tiempo para acumular y disipar el desequilibrio (s).")]
        [Min(0.001f)] public float balanceResponseSeconds = 0.16f;

        [Tooltip("Peso del cambio de gravedad tangencial al inclinarse el apoyo (s).")]
        [Min(0f)] public float balanceTiltSeconds = 0.35f;

        [Tooltip("Tope de aceleración aparente antes del filtro (m/s²).")]
        [Min(0f)] public float balanceMaxAcceleration = 32f;

        [Tooltip("Aceleración filtrada para dar un paso y resbalar (m/s²).")]
        [Min(0f)] public float balanceSlipThreshold = 4.5f;

        [Tooltip("Aceleración filtrada para caer y levantarse sobre la superficie (m/s²).")]
        [Min(0.001f)] public float balanceFallThreshold = 11f;

        [Tooltip("Componente frontal mínima de la dirección. Los vaivenes casi laterales solo desplazan.")]
        [Range(0f, 1f)] public float balanceForwardDot = 0.32f;

        [Tooltip("Duración del resbalón. Su velocidad se reduce a cero (s).")]
        [Min(0.001f)] public float balanceSlideSeconds = 0.48f;

        [Tooltip("Velocidad inicial de un resbalón medio (m/s).")]
        [Min(0f)] public float balanceStepSpeed = 1.6f;

        [Tooltip("Velocidad máxima del resbalón al perder el equilibrio (m/s).")]
        [Min(0f)] public float balanceFallSpeed = 3.6f;

        [Tooltip("Inclinación máxima del modelo de pie (grados).")]
        [Min(0f)] public float balanceLeanDegrees = 13f;

        [Header("Colgado de la cuerda de un ancla (S4 · B5, issue #88; GDD 4.2 y 4.6)")]
        [Tooltip("Aliento por segundo que recupera colgado de la cuerda sin subir (GDD 4.6: 30). Subir por la cuerda " +
                 "cuesta lo mismo que trepar.")]
        [Min(0f)] public float ropeHangRecoveryPerSecond = 30f;

        [Tooltip("Amortiguación del balanceo colgado, por segundo: con 0,6 un vaivén pierde casi la mitad de la velocidad " +
                 "en un segundo. Más alto, se para antes.")]
        [Min(0f)] public float ropeSwingDamping = 0.6f;

        [Tooltip("Metros de cuerda que quedan al subir hasta arriba: más cerca del ancla no se sube. Desde ahí se agarra " +
                 "a la pared con el agarre.")]
        [Min(0.2f)] public float ropeTopLength = 1.2f;

        [Tooltip("La cuerda se recoge sola mientras trepas o caminas. Si caes, se bloquea al bajar estos metros por " +
                 "debajo de donde te soltaste y te deja colgado ahí: con el ancla al lado, a recuperar aliento y seguir. " +
                 "Por encima del ancla caes hasta pasarla. Con el largo de la cuerda (8) caes hasta su final, como la " +
                 "cuerda larga de antes. Colgado, bajar suelta cuerda hasta su largo (propuesto).")]
        [Min(0f)] public float ropeCatchSlack = 0.5f;

        [Tooltip("Colgado, el stick empuja el balanceo hacia donde apunta (según la cámara), en m/s². Con la " +
                 "amortiguación da la velocidad del vaivén que se puede alcanzar.")]
        [Min(0f)] public float ropeSwingAcceleration = 6f;

        [Tooltip("Velocidad máxima del balanceo, en m/s.")]
        [Min(0.5f)] public float ropeSwingMaxSpeed = 9f;

        [Tooltip("Al soltarse colgado (la acción del ancla), impulso hacia donde apunta el stick, en m/s, sobre la " +
                 "velocidad del balanceo. Sin stick, se suelta con la velocidad que lleva.")]
        [Min(0f)] public float ropeReleaseBoost = 4f;

        [Tooltip("Impulso hacia arriba al soltarse con el stick, en m/s.")]
        [Min(0f)] public float ropeReleaseLift = 3f;

        [Header("La cuerda rodea lo que toca (S4 · B5, issue #88; ADR-023)")]
        [Tooltip("Capas en que la cuerda se apoya y se enrolla: el coloso, las paredes y el suelo. Los escaladores no " +
                 "cuentan.")]
        public LayerMask ropeLayers = ~(1 << 2); // todo menos Ignore Raycast

        [Tooltip("Separación de la cuerda de la superficie que rodea, en metros: el apoyo queda fuera de ella.")]
        [Min(0.01f)] public float ropeWrapOffset = 0.12f;

        [Tooltip("Grosor con que se comprueba que la cuerda ya no toca para soltar un apoyo, en metros. Menor que la " +
                 "separación; si no, la cuerda tiembla entre enrollada y suelta.")]
        [Min(0f)] public float ropeUnwrapRadius = 0.08f;

        [Tooltip("Metros de cuerda que quedan al subir hasta un apoyo (una arista del coloso). Desde ahí, seguir " +
                 "subiendo rodea la arista hacia el ancla.")]
        [Min(0.2f)] public float ropeCornerLength = 0.6f;

        [Tooltip("Metros de cuerda que quedan al subir hasta un ancla clavada en un techo: la cabeza casi lo toca y las " +
                 "manos lo alcanzan para agarrarse. Con el largo de arriba (1,2) el techo queda fuera de alcance.")]
        [Min(0.2f)] public float ropeCeilingLength = 0.6f;

        /// <summary>Cómo se enrolla la cuerda, para <see cref="RopeWrap"/>.</summary>
        public RopeWrapSettings RopeWrap => new(ropeLayers, ropeWrapOffset, ropeUnwrapRadius);

        /// <summary>Los números del aliento como los usa <see cref="Breath"/>.</summary>
        public BreathRates BreathRates =>
            new(maxBreath, climbCostPerSecond, hangCostPerSecond, restRecoveryPerSecond, exhaustionRecoveryFraction,
                sprintCostPerSecond, shakeGripCostPerSecond);

        /// <summary>Los números del salto en la pared como los usan <see cref="WallJumpCharge"/> y el motor.</summary>
        public WallJumpRates WallJumpRates =>
            new(wallJumpDistance, wallJumpCost, wallJumpChargedDistance, wallJumpChargedCost, wallJumpChargeTime,
                wallJumpTapTime, wallJumpSpeed);
    }
}
