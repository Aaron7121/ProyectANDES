using UnityEngine;

namespace ANDES.Colossus
{
    /// <summary>
    /// Números de ajuste del coloso greybox (S3 · B1 a B4, issues #67 a #70; ADR-017 y ADR-020). Valores iniciales, no finales. Es el mismo
    /// asset en todas las máquinas: cambiarlo durante el Play solo afecta a la máquina donde se cambia, así que para
    /// probar valores hay que salir del Play y volver a entrar.
    /// </summary>
    [CreateAssetMenu(fileName = "ColossusTuning", menuName = "ANDES/Coloso/Colossus Tuning")]
    public class ColossusTuning : ScriptableObject
    {
        [Tooltip("Con qué fase arranca el anfitrión al spawnear: Calm, el encuentro (B3: tumbado; F5 lo despierta y F6 lo " +
                 "resuelve); Walk, caminata en circuito sin encuentro (B2); TestPose, pasos en el sitio (B1); Rest, quieto " +
                 "en la pose del prefab.")]
        public ColossusPhase startPhase = ColossusPhase.Calm;

        public CombatSettings combat = new();

        [Header("Tamaño")]
        [Tooltip("Escala del coloso respecto del prefab: 1 es el greybox de 10 m hasta la cadera. Multiplica las cajas y " +
                 "los huesos, los puntos débiles y los metros de este asset que miden el cuerpo o su recorrido (cadera " +
                 "tumbada, agacharse en la Sacudida, circuito y zancada). Los topes de velocidad y aceleración no cambian: " +
                 "un coloso más grande gira más despacio para cumplirlos. Lo lee al spawnear; para probar otro, sal del " +
                 "Play. Joel pidió el 28 nov 2026 un coloso más grande.")]
        [Range(0.5f, 3f)] public float size = 1f;

        [Header("Máquina de estados (B3): tumbado")]
        [Tooltip("Altura de la cadera con el coloso tumbado, en metros. De pie está a lo que miden las patas (8,5 m en el " +
                 "prefab); el vientre queda medio metro más abajo. Las pezuñas se quedan bajo las caderas.")]
        [Min(0f)] public float lieHipHeight = 2.5f;

        [Tooltip("Giro del cuello tumbado, en grados (positivo, hacia abajo): apoya la cabeza cerca del suelo.")]
        [Range(0f, 120f)] public float lieNeck = 55f;

        [Tooltip("Giro de la cabeza respecto del cuello tumbado, en grados; negativo, la levanta para que el hocico no " +
                 "se hunda en el suelo.")]
        [Range(-90f, 90f)] public float lieHead = -50f;

        [Header("Máquina de estados (B3): transiciones")]
        [Tooltip("Aviso del Despertar: grados que levanta el cuello antes de que se mueva el cuerpo.")]
        [Range(0f, 60f)] public float awakenNeckLift = 20f;

        [Tooltip("Segundos mínimos del aviso del Despertar. El GDD (5.1) pide al menos 1,5 s antes de cualquier " +
                 "amenaza. Se alargan solo si hace falta para cumplir los topes.")]
        [Min(1.5f)] public float awakenTelegraphSeconds = 3f;

        [Tooltip("Multiplicador del clip tras medir los tiempos de la pose procedural. Solo para el Despertar.")]
        [Min(1f)] public float awakenPlaybackSpeed = 1f;

        [Tooltip("Segundos mínimos para ponerse de pie en el Despertar. Se alargan solo si hace falta para cumplir los " +
                 "topes.")]
        [Min(1f)] public float riseSeconds = 8f;

        [Tooltip("Segundos mínimos para tumbarse en la Resolución, después de frenar y apoyar las patas. Se alargan " +
                 "solo si hace falta para cumplir los topes.")]
        [Min(1f)] public float lieSeconds = 8f;

        [Tooltip("Antelación, en segundos, con que el anfitrión programa cada cambio de estado. Mayor que la latencia de " +
                 "ida, para que todas las máquinas cambien a la misma hora del servidor.")]
        [Min(0f)] public float switchLeadSeconds = 0.3f;

        [Header("Sacudida (B4): horario")]
        [Tooltip("Encendido, el coloso se sacude en Caos (GDD 5.1). Apagado, solo camina: sirve para medir la caminata " +
                 "con la sonda del C1.")]
        public bool shakeEnabled = true;

        [Tooltip("Segundos mínimos entre el inicio de una Sacudida y el de la siguiente. La semilla del encuentro elige " +
                 "cada intervalo entre el mínimo y el máximo; la primera llega ese tiempo después de empezar Caos. " +
                 "Propuesto en el issue #70: de 25 a 40 s. Nunca baja de una Sacudida entera.")]
        [Min(1f)] public float shakeIntervalMin = 25f;

        [Tooltip("Segundos máximos entre el inicio de una Sacudida y el de la siguiente.")]
        [Min(1f)] public float shakeIntervalMax = 40f;

        [Tooltip("Segundos del aviso: se agacha y tiembla antes de sacudirse. El GDD (5.1) pide al menos 1,5 s antes de " +
                 "cualquier amenaza. Propuesto: 3 s, lo que necesita agacharse 1,5 m dentro de los topes de abajo (con 2 s " +
                 "el límite lo deja en unos 0,8 m).")]
        [Min(1.5f)] public float shakeTelegraphSeconds = 3f;

        [Tooltip("Segundos de la Sacudida: quien está de pie sobre el coloso puede resbalar, y quien se aferra no puede " +
                 "trepar ni saltar y gasta aliento (el costo está en ClimbTuning). Propuesto: 3 s.")]
        [Min(0.5f)] public float shakeSeconds = 3f;

        [Tooltip("Segundos de cada uno de los dos respiros que parten la Sacudida en tres latigazos. En el respiro el " +
                 "coloso casi se para y quien se aferra avanza una brazada (Joel, 25 dic 2026). Se suman a shakeSeconds. " +
                 "0 = una Sacudida seguida; por debajo de 0,2 no cuenta.")]
        [Range(0f, 2f)] public float shakeLullSeconds;

        [Tooltip("En qué punto de la Sacudida (0 a 1) cae cada respiro. Donde el clip ya casi se para: en Golem@Sacudida, " +
                 "los fotogramas 121 y 148.")]
        [Range(0.05f, 0.95f)] public float shakeLullFirst = 0.344f;
        [Range(0.05f, 0.95f)] public float shakeLullSecond = 0.644f;

        [Tooltip("Segundos para enderezarse y dejar de temblar después de la Sacudida. Ya no hay regla. Si es más corto " +
                 "que el aviso, también limita cuánto se agacha. Propuesto: 3 s.")]
        [Min(0.5f)] public float shakeRecoverySeconds = 3f;

        [Header("Sacudida (B4): movimiento")]
        [Tooltip("Metros que baja la cadera al agacharse en el aviso. Es un máximo: el límite lo baja si no cabe en los " +
                 "topes de la Sacudida.")]
        [Min(0f)] public float shakeCrouch = 1.5f;

        [Tooltip("Temblor: metros que sube y baja todo el cuerpo, desde el aviso hasta enderezarse. Es un máximo.")]
        [Range(0f, 0.2f)] public float shakeTremble = 0.02f;

        [Tooltip("Temblor: veces por segundo. Su aceleración crece con el cuadrado: a 2 Hz, 2 cm de temblor gastan un " +
                 "tercio del tope y el vaivén cabe peor. Propuesto: 1,5 Hz.")]
        [Range(0.5f, 6f)] public float shakeTrembleFrequency = 1.5f;

        [Tooltip("Vaivén de la Sacudida: metros que se ladea a cada lado el punto del coloso más lejano del eje (que va a " +
                 "ras de suelo y a lo largo del cuerpo). Es un máximo.")]
        [Range(0f, 2f)] public float shakeSway = 0.35f;

        [Tooltip("Segundos de cada vaivén. Se redondea para que quepa un número entero en la Sacudida (con 3 s, 1,5 s " +
                 "son dos vaivenes).")]
        [Min(0.2f)] public float shakeSwayPeriod = 1.5f;

        [Header("Sacudida (B4): topes propios (ADR-020)")]
        [Tooltip("Velocidad lineal máxima de cualquier punto del coloso desde el aviso hasta enderezarse, caminata " +
                 "incluida, en m/s. Más alta que la de abajo para que la Sacudida se vea (decidido por Joel el 20 nov 2026).")]
        [Min(0.01f)] public float shakeMaxLinearSpeed = 4f;

        [Tooltip("Aceleración lineal máxima de ese punto durante la Sacudida, en m/s².")]
        [Min(0.01f)] public float shakeMaxLinearAcceleration = 10f;

        [Tooltip("Velocidad angular máxima de cada hueso durante la Sacudida, en °/s (propuesto: agacharse en 3 s gira " +
                 "muslo y pierna unos 17 °/s, más lo que gira la caminata).")]
        [Min(0.01f)] public float shakeMaxAngularSpeed = 45f;

        [Tooltip("Aceleración angular máxima de cada hueso durante la Sacudida, en °/s² (propuesto).")]
        [Min(0.01f)] public float shakeMaxAngularAcceleration = 90f;

        [Header("Sacudida (B4): sonido")]
        [Tooltip("Volumen del retumbo, de 0 a 1. Acompaña al aviso visual: nada de la Sacudida depende solo del sonido " +
                 "(GDD 8).")]
        [Range(0f, 1f)] public float shakeRumbleVolume = 0.8f;

        [Tooltip("Distancia, en metros, a la que el retumbo deja de oírse.")]
        [Min(1f)] public float shakeRumbleMaxDistance = 120f;

        [Header("Caminata en circuito (B2): circuito")]
        [Tooltip("Largo de cada una de las dos rectas del estadio, en metros. Empieza al principio de una recta, donde " +
                 "está colocado y mirando hacia donde mira.")]
        [Min(0f)] public float straightLength = 8f;

        [Tooltip("Radio de las dos medias vueltas, en metros. Cuanto más cerrado, más rápido va la cabeza al girar y " +
                 "más baja el límite la velocidad.")]
        [Min(4f)] public float turnRadius = 12f;

        [Tooltip("Metros de cada rampa de curvatura al entrar y salir de la vuelta (clotoide): el giro empieza poco a poco.")]
        [Min(0f)] public float transitionLength = 6f;

        [Tooltip("Encendido, gira a la derecha (visto desde arriba, como las agujas del reloj).")]
        public bool turnRight = true;

        [Header("Caminata en circuito (B2): paso")]
        [Tooltip("Velocidad de crucero del centro del coloso, en m/s. Es un máximo: el límite la baja hasta que cada " +
                 "punto cumple los topes.")]
        [Min(0f)] public float cruiseSpeed = 1f;

        [Tooltip("Segundos para arrancar y para frenar. Se alargan solo si hace falta para cumplir los topes.")]
        [Min(1f)] public float rampSeconds = 6f;

        [Tooltip("Balanceo del muslo al caminar, en grados (amplitud).")]
        [Range(0f, 45f)] public float walkHipSwing = 12f;

        [Tooltip("Flexión máxima de la rodilla al caminar, en grados.")]
        [Range(0f, 90f)] public float walkKneeBend = 20f;

        [Tooltip("Metros recorridos en un ciclo de paso. 0: los que hacen que el pie apoyado no resbale.")]
        [Min(0f)] public float strideLength = 0f;

        [Header("Caminata en circuito (B2): pausas de reposo")]
        [Tooltip("Pausas por vuelta, a distancias iguales; la primera, al empezar. En cada una apoya las patas y baja " +
                 "la cabeza para que se pueda subir (GDD 3, Acceso).")]
        [Range(1, 8)] public int pausesPerLap = 2;

        [Tooltip("Segundos quieto con la cabeza baja en cada pausa.")]
        [Min(0f)] public float holdSeconds = 15f;

        [Tooltip("Segundos para apoyar las patas y bajar la cabeza (y para levantarla al reanudar). Se alargan solo si " +
                 "hace falta para cumplir los topes.")]
        [Min(1f)] public float settleSeconds = 8f;

        [Tooltip("Cuánto baja el cuello en la pausa, en grados.")]
        [Range(0f, 120f)] public float neckLower = 80f;

        [Tooltip("Cuánto gira la cabeza respecto del cuello en la pausa, en grados; negativo, la levanta para que el " +
                 "hocico no apunte al suelo.")]
        [Range(-90f, 90f)] public float headLower = -20f;

        [Tooltip("Respiración en la pausa: cabeceo del cuello en grados y segundos de un ciclo.")]
        [Range(0f, 10f)] public float restNeckNod = 1f;
        [Min(1f)] public float restNeckPeriod = 8f;

        [Tooltip("Respiración en la pausa: cabeceo de la cabeza en grados y segundos de un ciclo.")]
        [Range(0f, 10f)] public float restHeadNod = 2f;
        [Min(1f)] public float restHeadPeriod = 6f;

        [Header("Pose de prueba (B1)")]
        [Tooltip("Segundos de un ciclo de paso. Se alarga solo si hace falta para cumplir los topes.")]
        [Min(1f)] public float stepPeriod = 12f;

        [Tooltip("Balanceo del muslo hacia delante y atrás, en grados (amplitud).")]
        [Range(0f, 45f)] public float hipSwing = 15f;

        [Tooltip("Flexión máxima de la rodilla mientras la pata avanza, en grados.")]
        [Range(0f, 90f)] public float kneeBend = 20f;

        [Tooltip("Cabeceo del cuello, en grados, y segundos de un ciclo.")]
        [Range(0f, 30f)] public float neckNod = 5f;
        [Min(1f)] public float neckPeriod = 9f;

        [Tooltip("Cabeceo de la cabeza, en grados, y segundos de un ciclo.")]
        [Range(0f, 30f)] public float headNod = 6f;
        [Min(1f)] public float headPeriod = 7f;

        [Header("Topes por hueso (precedente de Shadow of the Colossus, ADR-006)")]
        [Tooltip("Velocidad lineal máxima del punto más lejano que mueve cada giro, en m/s. Los mismos 1,5 m/s del hito " +
                 "del S2.")]
        [Min(0.01f)] public float maxLinearSpeed = 1.5f;

        [Tooltip("Aceleración lineal máxima de ese punto, en m/s².")]
        [Min(0.01f)] public float maxLinearAcceleration = 1f;

        [Tooltip("Velocidad angular máxima de cada giro, en °/s.")]
        [Min(0.01f)] public float maxAngularSpeed = 15f;

        [Tooltip("Aceleración angular máxima de cada giro, en °/s².")]
        [Min(0.01f)] public float maxAngularAcceleration = 10f;

        /// <summary>Escala del coloso, nunca menor que 0,1 (<see cref="size"/>).</summary>
        public float Size => Mathf.Max(0.1f, size);

        public MotionLimits Limits => new()
        {
            MaxLinearSpeed = maxLinearSpeed,
            MaxLinearAcceleration = maxLinearAcceleration,
            MaxAngularSpeed = maxAngularSpeed,
            MaxAngularAcceleration = maxAngularAcceleration,
            MaxTilt = 90f,
        };

        public ColossusCircuitParams CircuitParams => new()
        {
            StraightLength = straightLength * Size,
            TurnRadius = turnRadius * Size,
            TransitionLength = transitionLength * Size,
            TurnRight = turnRight,
        };

        /// <summary>Parámetros de la caminata, sin limitar (los limita <see cref="ColossusWalk.Limit"/>).</summary>
        public ColossusWalkParams WalkParams => new()
        {
            Circuit = CircuitParams,
            CruiseSpeed = cruiseSpeed,
            RampSeconds = rampSeconds,
            PausesPerLap = pausesPerLap,
            HoldSeconds = holdSeconds,
            SettleSeconds = settleSeconds,
            HipSwing = walkHipSwing,
            KneeBend = walkKneeBend,
            StrideLength = strideLength * Size,
            NeckLower = neckLower,
            HeadLower = headLower,
            NeckNod = restNeckNod,
            NeckPeriod = restNeckPeriod,
            HeadNod = restHeadNod,
            HeadPeriod = restHeadPeriod,
        };

        /// <summary>Pose tumbada y transiciones, sin limitar (las limitan <see cref="ColossusStates.Limit"/> y
        /// <see cref="ColossusStates.LimitSeconds"/>).</summary>
        public ColossusLieParams LieParams => new()
        {
            HipHeight = lieHipHeight * Size,
            NeckLie = lieNeck,
            HeadLie = lieHead,
            AlertLift = awakenNeckLift,
            TelegraphSeconds = awakenTelegraphSeconds,
            RiseSeconds = riseSeconds,
            LieSeconds = lieSeconds,
            SwitchLeadSeconds = switchLeadSeconds,
        };

        /// <summary>Sacudida, sin limitar (la preparan y limitan <see cref="ColossusShake.Prepare"/> y
        /// <see cref="ColossusShake.Limit"/>).</summary>
        public ColossusShakeParams ShakeParams => new()
        {
            Enabled = shakeEnabled,
            IntervalMin = shakeIntervalMin,
            IntervalMax = shakeIntervalMax,
            TelegraphSeconds = shakeTelegraphSeconds,
            ShakeSeconds = shakeSeconds,
            LullSeconds = shakeLullSeconds,
            LullFirst = shakeLullFirst,
            LullSecond = shakeLullSecond,
            RecoverySeconds = shakeRecoverySeconds,
            Crouch = shakeCrouch * Size,
            Tremble = shakeTremble,
            TrembleFrequency = shakeTrembleFrequency,
            Sway = shakeSway,
            SwayPeriod = shakeSwayPeriod,
            Limits = new MotionLimits
            {
                MaxLinearSpeed = shakeMaxLinearSpeed,
                MaxLinearAcceleration = shakeMaxLinearAcceleration,
                MaxAngularSpeed = shakeMaxAngularSpeed,
                MaxAngularAcceleration = shakeMaxAngularAcceleration,
                MaxTilt = 90f,
            },
        };

        /// <summary>Parámetros de la pose de prueba, sin limitar (los limita <see cref="ColossusPose.Limit"/>).</summary>
        public ColossusPoseParams TestPoseParams => new()
        {
            Moving = true,
            StepPeriod = stepPeriod,
            HipSwing = hipSwing,
            KneeBend = kneeBend,
            NeckNod = neckNod,
            NeckPeriod = neckPeriod,
            HeadNod = headNod,
            HeadPeriod = headPeriod,
        };
    }
}
