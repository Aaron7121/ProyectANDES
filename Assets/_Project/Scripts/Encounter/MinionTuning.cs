using ANDES.Colossus;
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
        // Capacidad de la lista de red en pruebas. El límite de juego se ajusta con maxActiveMinions.
        public const int SandboxCapacity = 12;

        [Header("Spawn Settings · Pruebas de esbirros")]
        [Tooltip("Activa el calendario de pruebas en el Editor o en Sandbox_Colossus. Desactívalo para usar el calendario del GDD.")]
        public bool sandboxSpawns;
        [Tooltip("Esbirros de tierra al despertar, incluso jugando solo. Cero desactiva este tipo.")]
        [Range(0, SandboxCapacity)] public int groundMinionCount = 3;
        [Tooltip("Esbirros sobre el coloso al despertar. Cero desactiva este tipo.")]
        [Range(0, SandboxCapacity)] public int bodyMinionCount = 2;
        [Tooltip("Todos emergen en el mismo instante al despertar. Desactivado usa Spawn Interval.")]
        public bool spawnAllOnAwake = true;
        [Tooltip("Segundos entre las primeras apariciones si Spawn All On Awake está desactivado. Cero las hace simultáneas.")]
        [Min(0f)] public float spawnInterval = 2f;
        [Tooltip("Separación en metros entre vecinos del círculo de tierra y entre puestos de un mismo apoyo del cuerpo.")]
        [Min(0f)] public float spawnSeparation = 3f;
        [Tooltip("Permite volver a los esbirros derrotados mientras dure el encuentro.")]
        public bool respawnEnabled = true;
        [Tooltip("Espera individual en segundos desde que termina la caída hasta que vuelve a emerger.")]
        [Min(0f)] public float respawnSeconds = 15f;
        [Tooltip("Límite total entre tierra y cuerpo. Si se supera, se reparte en proporción a las cantidades.")]
        [Range(1, SandboxCapacity)] public int maxActiveMinions = 6;
        [Tooltip("Multiplica las cantidades por el número de jugadores hasta el límite total. Desactivado usa cantidades fijas.")]
        public bool scaleWithPlayers;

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

        [Tooltip("Desnivel máximo entre muestras del terreno al avanzar.")]
        [Min(0.01f)] public float groundStepHeight = 0.55f;
        [Min(0.1f)] public float groundSpawnProbe = 5f;
        [Range(0f, 89f)] public float groundSlopeLimit = 48f;
        [Min(0.1f)] public float rollSpeed = 7f;
        [Tooltip("Radio del núcleo de humo durante la rodada, en metros.")]
        [Min(0.1f)] public float rollRadius = 0.74f;
        [Tooltip("Tiempo de recogida al final del aviso y de despliegue al salir de la rodada.")]
        [Min(0.01f)] public float curlSeconds = 0.38f;
        [Tooltip("Escala por eje del gólem recogido, relativa al diámetro de la bola.")]
        public Vector3 curlScale = new(0.49f, 0.62f, 0.4f);

        [Tooltip("Distancia (m) a la que empieza a preparar la embestida.")]
        [Min(0.1f)] public float groundAttackRange = 2.2f;

        [Tooltip("Segundos de aviso antes de embestir (pose de alerta y anillo). Mínimo 1,5 s (GDD 5.1).")]
        [Min(0.0f)] public float groundTelegraphSeconds = 1.5f;
        public float GroundWarning => Mathf.Max(CombatSettings.MinWarning, groundTelegraphSeconds);

        [Tooltip("Radio del barrido de la rodada en metros. Se suma al alcance en el extremo del recorrido.")]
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
        [Min(0.0f)] public float bodyTelegraphSeconds = 1.5f;
        public float BodyWarning => Mathf.Max(CombatSettings.MinWarning, bodyTelegraphSeconds);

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

        [Header("Humo y destellos")]
        public Shader auraShader;
        [Range(0, 64)] public int smokeCount = 26;
        [Min(0.01f)] public float smokeSize = 1.12f;
        [Min(0.01f)] public float smokeSeconds = 0.85f;
        [Min(0f)] public float sparksPerMeter = 9f;
        [Min(0.01f)] public float sparkSize = 0.24f;
        [Min(0.01f)] public float sparkSeconds = 0.48f;
        [ColorUsage(true, true)] public Color sparkColor = new(4f, 1.35f, 0.22f, 1f);
    }
}
