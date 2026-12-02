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

        [Tooltip("Inclinación máxima pisable, en grados respecto al suelo plano: por encima no se camina ni se " +
                 "descansa (GDD 4.1, ADR-008). Umbral provisional: el GDD pide más adelante deslizar según la " +
                 "pendiente, como en la vida real. Se aplica al Slope Limit del CharacterController al aparecer.")]
        [Range(0f, 90f)] public float walkableSlopeLimit = 45f;

        [Header("Saltar y caer")]
        [Tooltip("Altura del salto, en metros.")]
        [Min(0f)] public float jumpHeight = 1.2f;

        [Tooltip("Salto variable (Evaluación Sumativa I, ADR-024): altura del salto más corto, en metros, la que se " +
                 "alcanza con un toque. Soltar saltar mientras sube recorta la subida a lo que falta para esta altura; " +
                 "mantenerlo llega a Jump Height. Igual o mayor que Jump Height = sin salto variable. Solo el salto " +
                 "desde el suelo: el salto en la pared tiene su carga (GDD 4.1).")]
        [Min(0f)] public float minJumpHeight = 0.5f;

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

        [Header("Cámara en tercera persona")]
        [Tooltip("Distancia de la cámara al personaje, en metros.")]
        [Min(0.5f)] public float cameraDistance = 5f;

        [Tooltip("Altura del punto que sigue la cámara sobre los pies del personaje, en metros.")]
        [Min(0f)] public float cameraTargetHeight = 1.5f;

        [Tooltip("Retardo con que la cámara alcanza al personaje en cada eje (x lateral, y vertical, z profundidad), " +
                 "en segundos. 0 = rígida.")]
        public Vector3 cameraPositionDamping = new(0.1f, 0.3f, 0.1f);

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
    }
}
