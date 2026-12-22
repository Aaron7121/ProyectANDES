using UnityEngine;

namespace ANDES.Encounter
{
    /// <summary>
    /// Ajustes de los esbirros del coloso (iteración de esbirros, GDD/TDD actualizados). Los valores son iniciales y se
    /// ajustan en playtest; el mismo asset va en todas las máquinas. Los esbirros son del anfitrión: los clientes solo
    /// los dibujan con el estado replicado.
    /// </summary>
    [CreateAssetMenu(fileName = "MinionTuning", menuName = "ANDES/Encuentro/Minion Tuning")]
    public class MinionTuning : ScriptableObject
    {
        [Header("Aparición")]
        [Tooltip("Segundos que el esbirro tarda en emerger antes de poder actuar. Al menos 1,5 s: toda amenaza se " +
                 "telegrafía (GDD 5.1).")]
        [Min(1.5f)] public float emergeSeconds = 1.5f;

        [Tooltip("Metros a los que emerge un esbirro de tierra respecto del escalador en el suelo al que apunta.")]
        [Min(1f)] public float groundSpawnDistance = 8f;

        [Tooltip("Altura (m) a la que se coloca un esbirro del cuerpo sobre el punto de apoyo del coloso.")]
        [Min(0f)] public float bodySpawnLift = 0.35f;

        [Header("Esbirro de tierra")]
        [Tooltip("Velocidad de persecución por el suelo, en m/s.")]
        [Min(0f)] public float groundSpeed = 5f;

        [Tooltip("Distancia (m) a la que empieza a preparar la embestida.")]
        [Min(0.1f)] public float groundAttackRange = 2.2f;

        [Tooltip("Segundos de aviso antes de embestir (pose de alerta y anillo). Mínimo 1,5 s (GDD 5.1).")]
        [Min(1.5f)] public float groundTelegraphSeconds = 1.5f;

        [Tooltip("Margen (m) más allá del alcance dentro del cual la embestida aún conecta si el objetivo no se ha " +
                 "movido lo suficiente. Fuera de esto, el esbirro falla y tropieza.")]
        [Min(0f)] public float groundDodgeMargin = 1.2f;

        [Tooltip("Velocidad (m/s) del empuje al escalador en el suelo. Sin daño directo: solo lo desplaza.")]
        [Min(0f)] public float groundPushSpeed = 9f;

        [Tooltip("Segundos de recarga tras conectar un empuje.")]
        [Min(0f)] public float groundCooldownSeconds = 4f;

        [Tooltip("Segundos que tarda en recuperarse tras conectar.")]
        [Min(0f)] public float groundRecoverySeconds = 1f;

        [Tooltip("Segundos que tropieza tras fallar la embestida.")]
        [Min(0f)] public float groundStaggerSeconds = 4f;

        [Header("Esbirro del cuerpo")]
        [Tooltip("Velocidad sobre el coloso, en m/s.")]
        [Min(0f)] public float bodySpeed = 2f;

        [Tooltip("Distancia (m) a la que empieza a preparar el empujón.")]
        [Min(0.1f)] public float bodyAttackRange = 2f;

        [Tooltip("Segundos de aviso antes de empujar. Mínimo 1,5 s (GDD 5.1).")]
        [Min(1.5f)] public float bodyTelegraphSeconds = 1.5f;

        [Tooltip("Margen (m) para que el empujón conecte si el objetivo sigue agarrado al cuerpo.")]
        [Min(0f)] public float bodyDodgeMargin = 1f;

        [Tooltip("Velocidad horizontal (m/s) del empujón que desengancha.")]
        [Min(0f)] public float bodyPushSpeed = 6f;

        [Tooltip("Velocidad hacia arriba (m/s) del empujón que desengancha.")]
        [Min(0f)] public float bodyPushUpSpeed = 3f;

        [Tooltip("Segundos en los que el objetivo no puede volver a agarrarse tras el empujón.")]
        [Min(0f)] public float bodyRegrabBlockSeconds = 0.6f;

        [Tooltip("Segundos de recarga tras conectar el empujón.")]
        [Min(0f)] public float bodyCooldownSeconds = 4f;

        [Tooltip("Segundos que tarda en recuperarse tras conectar.")]
        [Min(0f)] public float bodyRecoverySeconds = 1f;

        [Header("Derrota y contadores")]
        [Tooltip("Segundos que dura la caída visual antes de quedar fuera hasta reiniciar.")]
        [Min(0f)] public float fallVisualSeconds = 1.5f;

        [Tooltip("Fuerza mínima de un GroundImpact para considerar que es un golpe dirigido del coloso y no un paso o " +
                 "una pisada (los pasos son 0,35 y las pisadas 0,65; el golpe frontal es 1).")]
        [Range(0f, 1f)] public float directedImpactMinStrength = 0.8f;

        [Tooltip("Margen (m) sobre el núcleo del impacto para enterrar a un esbirro de tierra.")]
        [Min(0f)] public float impactDefeatMargin = 0.8f;

        [Header("Presentación")]
        [Tooltip("Modelo del gólem del jefe (Golem.fbx) que reutilizan todos los esbirros.")]
        public GameObject golemModel;

        [Tooltip("Material de piedra del gólem (Golem.mat).")]
        public Material golemMaterial;

        [Tooltip("Clip del jefe para caminar (Golem@Caminar).")]
        public AnimationClip walkClip;

        [Tooltip("Clip del jefe para el aviso o tropiezo (Golem@Alerta).")]
        public AnimationClip alertClip;

        [Tooltip("Clip del jefe para la embestida o empujón (Golem@Ataque1).")]
        public AnimationClip attackClip;

        [Tooltip("Clip del jefe para emerger (Golem@Despertar).")]
        public AnimationClip awakenClip;

        [Tooltip("Clip del jefe para la caída (Golem@Sacudida).")]
        public AnimationClip shakeClip;

        [Tooltip("Altura (m) del esbirro, igual que el escalador. El modelo del jefe se escala a esta altura.")]
        [Min(0.5f)] public float visualHeight = 1.8f;

        [Tooltip("Grados de giro del modelo para alinear su frente con +Z. 0 si el Golem ya mira a +Z.")]
        public float modelYawOffset = 0f;

        [Tooltip("Metros que avanza el esbirro en un ciclo completo del clip de caminar.")]
        [Min(0.1f)] public float walkStrideMeters = 3f;

        [Tooltip("Fracción del clip de ataque en la que el pie golpea el suelo (160/270 del export).")]
        [Range(0.05f, 0.95f)] public float strikeFraction = 160f / 270f;

        [Tooltip("Tinte de piedra de los esbirros de tierra (más terroso).")]
        public Color groundStoneTint = new(0.82f, 0.74f, 0.58f);

        [Tooltip("Color de musgo de los esbirros de tierra (más verde).")]
        public Color groundMossColor = new(0.20f, 0.32f, 0.12f);

        [Tooltip("Tinte de piedra de los esbirros del cuerpo (basalto frío).")]
        public Color bodyStoneTint = new(0.62f, 0.68f, 0.78f);

        [Tooltip("Color de musgo de los esbirros del cuerpo (liquen gris azulado).")]
        public Color bodyMossColor = new(0.20f, 0.24f, 0.28f);

        [Tooltip("Color del anillo de aviso de la embestida o empujón.")]
        public Color alertColor = new(1f, 0.55f, 0.1f, 0.9f);
    }
}
