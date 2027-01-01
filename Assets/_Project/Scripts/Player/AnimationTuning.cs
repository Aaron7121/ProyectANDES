using UnityEngine;

namespace ANDES.Player
{
    [System.Serializable]
    public struct ReactionPlayback
    {
        [InspectorName("Velocidad (×)"), Min(0.01f), Tooltip("1 = normal, 2 = doble, 0,5 = mitad.")]
        public float speed;

        [InspectorName("Inicio (%)"), Range(0, 99), Tooltip("Porcentaje del clip importado que se omite al entrar.")]
        public int startPercent;

        [InspectorName("Fin (%)"), Range(1, 100), Tooltip("Último punto del clip que se reproduce. Debe superar al inicio.")]
        public int endPercent;

        [InspectorName("Bloquear controles"), Tooltip("Bloquea las acciones durante este tramo. Permite mirar y reiniciar.")]
        public bool lockControls;

        public ReactionPlayback(int endPercent = 100, bool lockControls = false)
        {
            speed = 1f;
            startPercent = 0;
            this.endPercent = endPercent;
            this.lockControls = lockControls;
        }

        public float Start => Mathf.Clamp(startPercent, 0, 99) / 100f;
        public float End => Mathf.Clamp(endPercent, Mathf.Clamp(startPercent, 0, 99) + 1, 100) / 100f;
        public float Rate => Mathf.Max(0.01f, speed);
        public float Duration(float clipSeconds) => (End - Start) * clipSeconds / Rate;
    }

    /// <summary>
    /// Números de ajuste de <see cref="ClimberAnimator"/> (AR1.2, TDD 7.1): cómo se mide lo que ve el Animator del
    /// escalador y cómo se ajustan los clips al modelo. Las reacciones también definen el bloqueo de acciones. El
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

        [Header("Frenada")]
        [Tooltip("m/s a los que tiene que ir para que pararse cuente como frenada. Entre caminar y esprintar: así solo " +
                 "frena tras esprintar, y al soltar el stick caminando se queda quieto sin más.")]
        [Min(0.5f)] public float stopMinSpeed = 5f;

        [Tooltip("Segundos seguidos que tiene que haber ido a esa velocidad. Evita frenadas tras un toque corto.")]
        [Min(0f)] public float stopMinRunSeconds = 0.5f;

        [Tooltip("Segundos quieto antes de mostrarla. Al cambiar de sentido la velocidad pasa un instante por cero: con " +
                 "esto no cuenta como frenada.")]
        [Min(0f)] public float stopConfirmSeconds = 0.07f;

        [Tooltip("Segundos que dura la señal de frenada si no vuelve a moverse. Necesita un controlador con «Stopping».")]
        [Min(0f)] public float stopSignalSeconds = 0.75f;

        [Header("Caída")]
        [Tooltip("Metros de caída libre a partir de los cuales se pasa a la pose de caída (Falling Idle). Un salto " +
                 "normal (jumpHeight 1,2 m) no llega. El aterrizaje duro empieza en LifeTuning.safeFallHeight.")]
        [Min(0f)] public float fallingPoseDrop = 1.5f;

        [Header("Reacciones en el suelo")]
        [Tooltip("Segundos de mezcla al entrar y al volver a la locomoción.")]
        [Min(0.01f)] public float reactionBlendSeconds = 0.12f;

        [Tooltip("Segundos de mezcla al levantarse o al salir del tropiezo corto.")]
        [Min(0.01f)] public float getUpBlendSeconds = 0.35f;

        [InspectorName("Tropiezo por ataque")]
        public ReactionPlayback stagger = new(50, true);
        [InspectorName("Caída de frente")]
        public ReactionPlayback fallForward = new(100);
        [InspectorName("Levantarse de frente")]
        public ReactionPlayback riseProne = new(100);
        [InspectorName("Caída de espaldas")]
        public ReactionPlayback fallBackward = new(100);
        [InspectorName("Levantarse de espaldas")]
        public ReactionPlayback riseSupine = new(100);

        void OnValidate()
        {
            Validate(ref stagger);
            Validate(ref fallForward);
            Validate(ref riseProne);
            Validate(ref fallBackward);
            Validate(ref riseSupine);

            static void Validate(ref ReactionPlayback clip) =>
                clip.endPercent = Mathf.Max(clip.startPercent + 1, clip.endPercent);
        }

        [Header("Escalada")]
        [Tooltip("Distancia de la raíz a la pared en los clips de escalada (Braced Hang y Climbing Up Wall), medida " +
                 "en el cuy. Mientras escala, el modelo se acerca a la pared ClimbTuning.surfaceOffset menos esto.")]
        [Min(0f)] public float climbClipWallDistance = 0.3f;

        [Tooltip("Segundos en que el modelo se acerca a la pared al agarrarse y vuelve al soltarse.")]
        [Min(0.01f)] public float climbOffsetSeconds = 0.15f;

        [Header("Agarrarse viniendo del aire")]
        [Tooltip("Segundos que el stick espera al agarrarse desde el aire, para que se vea el rebote. Saltar y soltarse " +
                 "responden siempre. 0 = trepa al instante.")]
        [Min(0f)] public float catchHoldSeconds;

        [Tooltip("Lo mismo cuando llega con una sola mano: el balanceo y el resbalón duran más.")]
        [Min(0f)] public float oneHandHoldSeconds;

        [Tooltip("m/s con los que tiene que llegar para poder agarrarse con una sola mano.")]
        [Min(0f)] public float oneHandMinSpeed = 4f;

        [Tooltip("De cada cuántas llegadas rápidas, una es con una sola mano. 1 = todas, 2 = se alternan, 0 = nunca.")]
        [Min(0)] public int oneHandEvery;

        [Header("Coronar")]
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
