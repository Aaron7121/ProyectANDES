using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Números de ajuste del escalador en el suelo y en el aire, y de su cámara en tercera persona (S1 · B2, issue #28).
    /// Los del agarre, el aliento y el salto en la pared van aparte, en ClimbTuning (B3, issue #29).
    /// Valores iniciales propuestos en el S1: el GDD 4.6 no fija números de caminar ni de cámara.
    /// </summary>
    [CreateAssetMenu(fileName = "MovementTuning", menuName = "ANDES/Jugador/Movement Tuning")]
    public class MovementTuning : ScriptableObject
    {
        [Header("Caminar")]
        [Tooltip("Velocidad máxima en el suelo, en m/s.")]
        [Min(0f)] public float walkSpeed = 4.5f;

        [Tooltip("Velocidad máxima al correr, en m/s (B10, issue #45). Propuesto: unas 1,5 veces la de caminar. Correr " +
                 "gasta aliento (sprintCostPerSecond de ClimbTuning) y se mantiene en el aire si se salta corriendo.")]
        [Min(0f)] public float sprintSpeed = 7f;

        [Tooltip("Aceleración en el suelo, en m/s². Alta = respuesta inmediata.")]
        [Min(0f)] public float groundAcceleration = 40f;

        [Tooltip("Velocidad de giro hacia la dirección de marcha, en grados por segundo.")]
        [Min(0f)] public float turnSpeed = 720f;

        [Tooltip("Velocidad hacia abajo mientras camina, en m/s, para que el CharacterController no pierda el suelo " +
                 "en rampas y escalones.")]
        [Min(0f)] public float groundSnapSpeed = 2f;

        [Tooltip("Inclinación máxima pisable en grados. Por encima se desliza sin recuperar aliento (GDD 4.1).")]
        [Range(0f, 90f)] public float walkableSlopeLimit = 40f;

        // Margen numérico de PhysX para que una rampa exactamente al límite no alterne entre suelo y pared.
        public float ControllerSlopeLimit => Mathf.Min(90f, walkableSlopeLimit + 0.01f);

        [Tooltip("Fracción de velocidad al subir de frente por la máxima pendiente pisable. También al correr.")]
        [Range(0f, 1f)] public float uphillSpeedFraction = 0.55f;

        [Tooltip("Velocidad mínima de deslizamiento en m/s al perder el apoyo en una pendiente demasiado empinada.")]
        [Min(0f)] public float slideStartSpeed = 1.8f;

        [Tooltip("Tope en m/s justo por encima del límite pisable. Aumenta hacia la caída libre en vertical.")]
        [Min(0f)] public float slideSpeedLimit = 7f;

        [Tooltip("Segundos hasta que el empuje horizontal de una pisada se frena por completo.")]
        [Min(0f)] public float impactPushSeconds = 0.42f;

        [Header("Saltar y caer")]
        [Tooltip("Altura del salto, en metros.")]
        [Min(0f)] public float jumpHeight = 1.2f;

        [Tooltip("Salto variable (Evaluación Sumativa I, ADR-024): altura del salto más corto, en metros, la que se " +
                 "alcanza con un toque. Soltar saltar mientras sube recorta la subida a lo que falta para esta altura; " +
                 "mantenerlo llega a Jump Height. Igual o mayor que Jump Height = sin salto variable. Solo el salto " +
                 "desde el suelo: el salto en la pared tiene su carga (GDD 4.1).")]
        [Min(0f)] public float minJumpHeight = 0.5f;

        [Tooltip("Salto con carrera: m/s que se suman a los de correr al saltar corriendo, hacia donde se corre (pedido por " +
                 "Joel el 21 dic 2026; valor propuesto). Misma altura y mismo tiempo en el aire, más distancia: con 2 y los " +
                 "valores de este asset cruza unos 7,2 m en vez de 5,6. Con 0, saltar corriendo solo conserva la velocidad.")]
        [Min(0f)] public float sprintJumpBoost = 2f;

        /// <summary>Velocidad horizontal del salto con carrera, en m/s.</summary>
        public float RunJumpSpeed => sprintSpeed + sprintJumpBoost;

        /// <summary>
        /// Impulso extra al saltar corriendo con esta velocidad horizontal: hacia donde va y en proporción a lo que le falta
        /// para correr del todo. Parado, o cuesta arriba, da menos.
        /// </summary>
        public Vector3 RunJumpBoost(Vector3 horizontal)
        {
            float speed = horizontal.magnitude;
            if (speed < 1e-3f || sprintSpeed <= 0f) return Vector3.zero;
            return horizontal * (sprintJumpBoost * Mathf.Min(1f, speed / sprintSpeed) / speed);
        }

        [Tooltip("Gravedad, en m/s² (positiva).")]
        [Min(0.01f)] public float gravity = 20f;

        [Tooltip("Velocidad máxima de caída, en m/s.")]
        [Min(0f)] public float maxFallSpeed = 30f;

        [Tooltip("Aceleración horizontal en el aire, en m/s². Menor que la del suelo = menos control en el aire.")]
        [Min(0f)] public float airAcceleration = 12f;

        [Tooltip("Al dejar algo que se mueve (saltar, caerse de un borde o soltarse), se conserva su velocidad, como " +
                 "en Unreal (bImpartBaseVelocity) y Godot (PLATFORM_ON_LEAVE_ADD_VELOCITY) (S2-3, issue #50; ADR-015). " +
                 "Apagado, se sale con la velocidad propia.")]
        public bool inheritBaseVelocity = true;

        [Tooltip("Segundos tras salir de un borde en los que todavía se puede saltar.")]
        [Min(0f)] public float coyoteTime = 0.12f;

        [Tooltip("Segundos que se recuerda una pulsación de salto hecha justo antes de tocar el suelo.")]
        [Min(0f)] public float jumpBufferTime = 0.12f;

        [Tooltip("Pausa en segundos tras aterrizar de un salto antes de poder iniciar otro.")]
        [Min(0f)] public float jumpRecovery = 0.22f;

        [Header("Cámara en tercera persona")]
        [Tooltip("Distancia de la cámara al personaje, en metros.")]
        [Min(0.5f)] public float cameraDistance = 5f;

        [Tooltip("Metros adicionales de órbita mientras está agarrado, incluido el salto en pared.")]
        [Min(0f)] public float cameraClimbExtraDistance = 2.8f;

        [Tooltip("Tiempo de suavizado en segundos al abrir y cerrar el plano de escalada.")]
        [Min(0f)] public float cameraClimbSmoothTime = 0.42f;

        [Tooltip("Altura del punto que sigue la cámara sobre los pies del personaje, en metros.")]
        [Min(0f)] public float cameraTargetHeight = 1.5f;

        [Tooltip("Retardo con que la cámara alcanza al personaje en cada eje (x lateral, y vertical, z profundidad), " +
                 "en segundos. 0 = rígida. No se usa con el seguimiento suave.")]
        public Vector3 cameraPositionDamping = new(0.3f, 0.48f, 0f);

        [Header("Seguimiento suave de la cámara")]
        [Tooltip("Retardo del muelle con que la cámara sigue al personaje, en segundos: x en horizontal, y al subir y caer. " +
                 "Más = más suave y más atrás. Con los dos a 0 y Camera Pose Time a 0 se usa Camera Position Damping.")]
        public Vector2 cameraFollowTime;

        [Tooltip("Segundos de suavizado cuando el personaje cambia de sitio de golpe: al agarrarse, girar al techo o soltarse.")]
        [Min(0f)] public float cameraPoseTime;

        [Tooltip("Metros que la cámara puede quedarse atrás al correr o caer. No es un corte: al acercarse a esa distancia tira cada vez más. 0 = sin tope.")]
        [Min(0f)] public float cameraMaxLag = 1f;

        [Tooltip("Parte del retardo que se nota al acercarse o alejarse de la cámara. 0 = la distancia no cambia; 1 = entero.")]
        [Range(0f, 1f)] public float cameraDepthLag = 0.5f;

        [Tooltip("Segundos de arranque y frenado de la anticipación al correr, que así también se mantiene en el aire. " +
                 "0 = como antes, con Camera Half Life.")]
        [Min(0f)] public float cameraLeadTime;

        [Tooltip("Segundos de arranque y frenado cuando la cámara recupera sola el encuadre. No cambia hacia dónde va. " +
                 "0 = como antes, con Camera Half Life.")]
        [Min(0f)] public float cameraReturnTime;

        /// <summary>True si la cámara sigue al personaje con <see cref="CameraFollow"/>.</summary>
        public bool SmoothFollow => cameraFollowTime.x > 0f || cameraFollowTime.y > 0f || cameraPoseTime > 0f;

        [Tooltip("Campo de visión vertical, en grados (GDD 8: FOV ajustable).")]
        [Range(40f, 100f)] public float fieldOfView = 60f;

        [Tooltip("Ángulo mínimo y máximo de la cámara sobre el horizonte, en grados.")]
        public Vector2 pitchRange = new(-20f, 70f);

        [Tooltip("Grados de giro por píxel de movimiento del ratón.")]
        [Min(0f)] public float mouseSensitivity = 0.12f;

        [Tooltip("Grados por segundo con el stick derecho a fondo.")]
        [Min(0f)] public float stickSensitivity = 180f;

        [Tooltip("Invierte el eje vertical de la cámara.")]
        public bool invertY;

        [Header("Encuadre dinámico")]
        [Tooltip("Anticipa la marcha y recupera el encuadre al soltar la vista. Desactivar deja la órbita manual.")]
        public bool automaticFraming = true;

        [Tooltip("Metros de anticipación a velocidad de carrera. Al caminar se reduce en proporción a la velocidad.")]
        [Min(0f)] public float cameraLead = 1.1f;

        [Tooltip("Segundos que se respeta la última dirección manual antes de reanudar el seguimiento.")]
        [Min(0f)] public float cameraLookHold = 0.55f;

        [Tooltip("Tiempo en segundos para reducir a la mitad el error de encuadre. Cero es inmediato.")]
        [Min(0f)] public float cameraHalfLife = 0.2f;

        [Tooltip("Segundos de suavizado del giro manual. Cero aplica el giro sin retardo.")]
        [Min(0f)] public float cameraLookSmoothing = 0.04f;

        [Tooltip("Inclinación automática en grados al caminar y al escalar, respectivamente.")]
        public Vector2 cameraPitch = new(17.5f, 5f);

        [Tooltip("Velocidad máxima de corrección de la órbita en grados por segundo.")]
        [Min(0f)] public float cameraReturnSpeed = 90f;

        [Header("Obstáculos de cámara")]
        public LayerMask cameraObstacles = Physics.DefaultRaycastLayers;

        [Tooltip("Segundos durante los que una oclusión breve puede cruzar el plano sin acercar la cámara.")]
        [Min(0f)] public float cameraOcclusionDelay = 0.18f;

        [Tooltip("Separación de la cámara respecto a obstáculos, en metros.")]
        [Min(0f)] public float cameraRadius = 0.2f;

        [Tooltip("Amortiguación en segundos al acercar la cámara si persiste un obstáculo.")]
        [Min(0f)] public float cameraPullIn = 0.12f;

        [Tooltip("Amortiguación en segundos al recuperar la distancia tras una obstrucción.")]
        [Min(0f)] public float cameraRecovery = 0.45f;

        [Header("Retumbo de los impactos")]
        [Tooltip("Distancia en metros a la que dejan de temblar la cámara y el mando.")]
        [Min(0f)] public float impactRange = 55f;

        [Tooltip("Fracción de la vibración que se conserva al estar agarrado o en un salto de pared.")]
        [Range(0f, 1f)] public float gripFeedback = 0.45f;

        [Tooltip("Desplazamiento máximo de cámara en metros al recibir de lleno un golpe cargado.")]
        [Min(0f)] public float impactCameraMeters = 0.16f;

        [Tooltip("Duración en segundos del retumbo local de cámara y mando.")]
        [Min(0f)] public float impactSeconds = 0.38f;

        [Tooltip("Intensidades de los motores de baja y alta frecuencia para el golpe más fuerte.")]
        public Vector2 impactMotors = new(0.9f, 0.35f);

        /// <summary>Una sola atenuación, medida desde el jugador, para la cámara y el mando.</summary>
        public float ImpactIntensity(float strength, float distance, bool gripping)
        {
            if (impactRange <= 0f || impactSeconds <= 0f) return 0f;
            float near = 1f - Mathf.Clamp01(distance / impactRange);
            return Mathf.Clamp01(strength) * near * near * (gripping ? Mathf.Clamp01(gripFeedback) : 1f);
        }
    }
}
