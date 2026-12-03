using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Números de ajuste de <see cref="ClimberAnimator"/> (AR1.2, TDD 7.1): cómo se mide lo que ve el Animator del
    /// escalador y cómo se ajustan los clips al modelo. Dependen del modelo y de los clips, no de la jugabilidad: el
    /// aterrizaje duro usa la altura segura de <see cref="LifeTuning"/>, la misma del daño por caída.
    /// </summary>
    [CreateAssetMenu(fileName = "AnimationTuning", menuName = "ANDES/Jugador/Animation Tuning")]
    public class AnimationTuning : ScriptableObject
    {
        [Header("Velocidad que ve el Animator")]
        [Tooltip("Segundos de suavizado de la velocidad. Quita el temblor de medirla frame a frame y de la " +
                 "interpolación de las copias.")]
        [Min(0.01f)] public float speedSmoothingSeconds = 0.1f;

        [Header("Ritmo de los clips")]
        [Tooltip("m/s a los que el clip de correr no patina en el modelo actual (Running de Mixamo en el cuy: 3,49). " +
                 "Por encima, la locomoción se acelera en proporción. Cambia si cambia el modelo o el clip.")]
        [Min(0.1f)] public float runClipSpeed = 3.49f;

        [Tooltip("m/s a los que sube el clip de trepar en el modelo actual (Climbing Up Wall en el cuy: 0,52). Por " +
                 "encima, la escalada se acelera en proporción; bajando, el clip va hacia atrás.")]
        [Min(0.1f)] public float climbClipSpeed = 0.52f;

        [Tooltip("Tope del multiplicador de ritmo (esprintar a 7 m/s da 2; trepar a 1,5 m/s, 2,9).")]
        [Min(1f)] public float maxPlayRate = 3f;

        [Header("Caída")]
        [Tooltip("Metros de caída libre a partir de los cuales se pasa a la pose de caída (Falling Idle). Un salto " +
                 "normal (jumpHeight 1,2 m) no llega. El aterrizaje duro empieza en LifeTuning.safeFallHeight.")]
        [Min(0f)] public float fallingPoseDrop = 1.5f;

        [Header("Escalada")]
        [Tooltip("Distancia de la raíz a la pared en los clips de escalada (Braced Hang y Climbing Up Wall), medida " +
                 "en el cuy. Mientras escala, el modelo se acerca a la pared ClimbTuning.surfaceOffset menos esto.")]
        [Min(0f)] public float climbClipWallDistance = 0.3f;

        [Tooltip("Segundos en que el modelo se acerca a la pared al agarrarse y vuelve al soltarse.")]
        [Min(0.01f)] public float climbOffsetSeconds = 0.15f;

        [Tooltip("Metros que tiene que subir la raíz al pasar de Escalar a de pie para mostrar el final de la subida " +
                 "a la cornisa. Ponerse de pie abajo o bajar al suelo no sube.")]
        [Min(0.05f)] public float mantleMinRise = 0.5f;

        [Tooltip("Segundos que dura la señal de coronar: lo que tiene el Animator para entrar en la subida a la cornisa.")]
        [Min(0.02f)] public float mantleSignalSeconds = 0.2f;

        [Header("Cuerda (S4 · B5)")]
        [Tooltip("m/s a los que sube el clip de trepar por la cuerda (Rope Climb de Mixamo) en el modelo actual. Subiendo " +
                 "por la cuerda a ClimbTuning.climbSpeed el clip va en proporción; bajando, hacia atrás; colgado quieto, " +
                 "parado. Valor inicial estimado: medirlo en el cuy como los otros clips.")]
        [Min(0.1f)] public float ropeClimbClipSpeed = 0.5f;
    }
}
