using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Números de ajuste de la capa procedural de <see cref="ClimberVisual"/> (AR1.3, issue #58; ADR-009, capa 3): el
    /// péndulo amortiguado que balancea el cuerpo colgado de las manos, el paso de braced (pies en la pared) a free hang
    /// (pies sueltos) y el IK de manos y pies. Todo es cosmético y local: nada de esto se replica ni toca el gameplay.
    /// Valores iniciales para playtest (ADR-009, consecuencias), no finales.
    /// </summary>
    [CreateAssetMenu(fileName = "ClimberVisualTuning", menuName = "ANDES/Jugador/Climber Visual Tuning")]
    public class ClimberVisualTuning : ScriptableObject
    {
        [Header("Péndulo")]
        [Tooltip("Metros de las manos al centro de masas del cuerpo. Más largo = balanceo más lento y menos ángulo por " +
                 "la misma aceleración.")]
        [Min(0.1f)] public float pendulumLength = 0.9f;

        [Tooltip("Cuánto siente el cuerpo la aceleración del punto de agarre (1 = físico). Por encima de 1 exagera el " +
                 "balanceo cuando el coloso arranca, frena o se sacude, como Wander en Shadow of the Colossus.")]
        [Min(0f)] public float inertiaScale = 1.5f;

        [Tooltip("Fracción de la velocidad de llegada que inicia el péndulo al agarrarse.")]
        [Range(0f, 1f)] public float catchInertia = 0.55f;

        [Tooltip("Cuánto siente el cuerpo el giro brusco de lo que agarra (aceleración angular; 1 = físico). Es lo que " +
                 "lo lanza de lado cuando el coloso se ladea o gira. Por encima de 1, exagerado.")]
        [Min(0f)] public float turnInertiaScale = 1.8f;

        [Tooltip("Rigidez (1/s²) con que el cuerpo vuelve a la pose del clip en braced: los pies empujan la pared.")]
        [Min(0f)] public float bracedStiffness = 120f;

        [Tooltip("Rigidez (1/s²) en free hang, además de la gravedad. Baja: el cuerpo cuelga y oscila.")]
        [Min(0f)] public float freeHangStiffness = 4f;

        [Tooltip("Amortiguación (1/s) en braced. Alta = el balanceo se apaga enseguida.")]
        [Min(0f)] public float bracedDamping = 14f;

        [Tooltip("Amortiguación (1/s) en free hang. Baja = sigue oscilando un rato tras el empujón.")]
        [Min(0f)] public float freeHangDamping = 1.8f;

        [Tooltip("Grados máximos que el cuerpo se separa de la pared (pies hacia fuera) en braced.")]
        [Range(0f, 60f)] public float bracedMaxPitch = 18f;

        [Tooltip("Grados máximos de lado a lado en braced.")]
        [Range(0f, 60f)] public float bracedMaxRoll = 15f;

        [Tooltip("Grados máximos que el cuerpo se separa de la pared en free hang. 90 = colgar recto bajo un techo.")]
        [Range(0f, 120f)] public float freeHangMaxPitch = 100f;

        [Tooltip("Grados máximos de lado a lado en free hang.")]
        [Range(0f, 90f)] public float freeHangMaxRoll = 55f;

        [Header("Giro sobre el eje del cuerpo (colgado de las manos)")]
        [Tooltip("Rigidez (1/s²) con que el cuerpo vuelve a mirar a la pared en braced.")]
        [Min(0f)] public float bracedTwistStiffness = 90f;

        [Tooltip("Rigidez (1/s²) en free hang. Baja: el cuerpo gira sobre sí mismo y tarda en volver.")]
        [Min(0f)] public float freeHangTwistStiffness = 10f;

        [Tooltip("Amortiguación (1/s) del giro en braced.")]
        [Min(0f)] public float bracedTwistDamping = 12f;

        [Tooltip("Amortiguación (1/s) del giro en free hang.")]
        [Min(0f)] public float freeHangTwistDamping = 2.5f;

        [Tooltip("Grados máximos de giro en braced.")]
        [Range(0f, 90f)] public float bracedMaxTwist = 15f;

        [Tooltip("Grados máximos de giro en free hang.")]
        [Range(0f, 120f)] public float freeHangMaxTwist = 60f;

        [Header("Aguantar un tirón: el muelle de los brazos")]
        [Tooltip("Metros máximos que un tirón aleja el cuerpo de las manos. Nunca más de lo que da el brazo. 0 = sin " +
                 "muelle, pose de aguantar ni manos que se sueltan.")]
        [Range(0f, 0.6f)] public float armStretch;

        [Tooltip("Cuánto siente ese muelle el tirón (1 = físico). Más alto = sale despedido con menos.")]
        [Range(0f, 3f)] public float armInertia = 0.8f;

        [Tooltip("Veces por segundo que el muelle iría y vendría. Más alto = vuelve más seco; más bajo = más elástico.")]
        [Range(0.5f, 6f)] public float armFrequency = 1.8f;

        [Tooltip("Freno del muelle. 0,3 rebota; 1 vuelve sin rebotar.")]
        [Range(0.05f, 2f)] public float armDamping = 0.45f;

        [Tooltip("Parte del brazo que se estira al aguantar. 1 = codo recto del todo.")]
        [Range(0.7f, 1f)] public float armReach = 0.96f;

        [Tooltip("Cuánto despega el cuerpo de la pared un tirón de lado, al aguantar. 0 = se balancea pegado a ella; más alto = " +
                 "vuela hacia fuera.")]
        [Range(0f, 1.5f)] public float pullLift;

        [Tooltip("Segundos en que pasa a colgar de los brazos cuando llega el tirón.")]
        [Min(0.01f)] public float holdPoseSeconds = 0.12f;

        [Header("Piernas (segundo péndulo, en free hang)")]
        [Tooltip("Metros de la cadera al centro de masas de las piernas.")]
        [Min(0.1f)] public float legLength = 0.5f;

        [Tooltip("Rigidez (1/s²) con que las piernas vuelven a la pose del clip, además de la gravedad.")]
        [Min(0f)] public float legStiffness = 15f;

        [Tooltip("Amortiguación (1/s) de las piernas. Baja = siguen pataleando tras el golpe.")]
        [Min(0f)] public float legDamping = 3f;

        [Tooltip("Grados máximos hacia delante y atrás de las piernas respecto al cuerpo.")]
        [Range(0f, 90f)] public float legMaxPitch = 50f;

        [Tooltip("Grados máximos de lado de las piernas respecto al cuerpo.")]
        [Range(0f, 90f)] public float legMaxRoll = 30f;

        [Tooltip("Peso del balanceo de las piernas (0 a 1); se multiplica por la mezcla de free hang.")]
        [Range(0f, 1f)] public float legWeight = 1f;

        [Tooltip("Segundos de suavizado de la aceleración del punto de agarre. Quita el temblor de derivar dos veces " +
                 "frame a frame.")]
        [Min(0f)] public float accelerationSmoothingSeconds = 0.05f;

        [Tooltip("Tope de la aceleración que se le pasa al péndulo (m/s²), para que un tirón suelto no lo dispare.")]
        [Min(0f)] public float maxAcceleration = 60f;

        [Tooltip("Tope de la aceleración angular que se le pasa al péndulo (rad/s²).")]
        [Min(0f)] public float maxAngularAcceleration = 40f;

        [Tooltip("Segundos en que el balanceo vuelve a cero al dejar de escalar.")]
        [Min(0.01f)] public float releaseSeconds = 0.2f;

        [Tooltip("Paso máximo de integración (s). El frame se divide en pasos de como mucho este tamaño.")]
        [Range(0.001f, 0.05f)] public float maxStep = 1f / 120f;

        [Tooltip("Altura de las manos sobre los pies (m) cuando el modelo no es Humanoid y no se pueden medir.")]
        [Min(0f)] public float fallbackPivotHeight = 1.6f;

        [Tooltip("Segundos de suavizado del pivote (punto medio de las manos del clip).")]
        [Min(0f)] public float pivotSmoothingSeconds = 0.1f;

        [Tooltip("En free hang, el cuerpo se desplaza para que las manos del clip de colgar queden donde estaban las " +
                 "del clip de braced (0 a 1). Así las manos no se mueven del agarre al cambiar de clip.")]
        [Range(0f, 1f)] public float freeHangHandAnchor = 1f;

        [Header("Clip de colgar (quieto un momento)")]
        [Tooltip("m/s respecto a la base por debajo de los cuales el escalador cuenta como quieto.")]
        [Min(0.01f)] public float hangMoveSpeed = 0.15f;

        [Tooltip("Segundos de suavizado de esa velocidad (quita el temblor de medirla frame a frame).")]
        [Min(0f)] public float hangSpeedSmoothingSeconds = 0.15f;

        [Tooltip("Segundos quieto antes de pasar del clip de escalar al de colgar. Moviéndose siempre se ve el de " +
                 "escalar de cuerpo entero, con los pies apoyados o sueltos.")]
        [Min(0f)] public float hangStillSeconds = 2f;

        [Tooltip("Segundos de la mezcla al pasar a colgar.")]
        [Min(0.01f)] public float hangPoseBlendInSeconds = 0.3f;

        [Tooltip("Segundos de la mezcla al volver a escalar cuando se mueve. Corta, para que responda enseguida.")]
        [Min(0.01f)] public float hangPoseBlendOutSeconds = 0.12f;

        [Tooltip("Si está marcado, solo se cuelga quieto cuando además los pies están sueltos (sin pared delante, techo, " +
                 "Sacudida). Sin marcar, se cuelga quieto en cualquier pared.")]
        public bool hangOnlyWithFeetFree = true;

        [Header("Braced ↔ free hang")]
        [Tooltip("Aceleración del punto de agarre (m/s²) a partir de la cual los pies se sueltan (free hang). El giro " +
                 "cuenta como su aceleración angular por el largo del péndulo.")]
        [Min(0f)] public float freeHangEnterAcceleration = 10f;

        [Tooltip("Aceleración (m/s²) por debajo de la cual empieza a contar la vuelta a braced. Menor que la de " +
                 "entrada, para que no parpadee en el umbral.")]
        [Min(0f)] public float freeHangExitAcceleration = 5f;

        [Tooltip("Segundos que sigue en free hang tras bajar de la aceleración de salida.")]
        [Min(0f)] public float freeHangHoldSeconds = 0.6f;

        [Tooltip("Segundos de la mezcla entre braced y free hang.")]
        [Min(0.01f)] public float freeHangBlendSeconds = 0.25f;

        [Tooltip("En plena Sacudida del coloso los pies se sueltan y el cuerpo cuelga de las manos (como Wander). " +
                 "Es lo que se ve mientras no se puede trepar.")]
        public bool freeHangWhileShaking = true;

        [Tooltip("Producto de la normal de la superficie con la vertical por debajo del cual es un techo y se cuelga en " +
                 "free hang (−0,3 en la clasificación del ADR-009, a validar).")]
        [Range(-1f, 0f)] public float ceilingDot = -0.3f;

        [Header("Bajo un techo")]
        [Tooltip("Cuánto cambia la pose al escalar por debajo: cuerpo pegado, brazos estirados y pies puestos. 0 = cuelga en " +
                 "vertical en cuanto pasa de ceilingDot, como antes; con 1, ceilingDot no se usa.")]
        [Range(0f, 1f)] public float roofPose;

        [Tooltip("Grados por debajo de la vertical en que empieza y en que ya es del todo la pose de techo. 0 = pared, 90 = " +
                 "techo plano.")]
        [Range(0f, 90f)] public float roofFromDegrees = 15f;
        [Range(0f, 90f)] public float roofToDegrees = 45f;

        [Tooltip("Dónde quedan cómodas las manos y los pies bajo un techo: metros a cada lado y a lo largo del cuerpo.")]
        [Min(0f)] public float roofHandSide = 0.215f;
        [Min(0f)] public float roofHandHeight = 1.205f;
        [Min(0f)] public float roofFootSide = 0.15f;
        [Min(0f)] public float roofFootHeight = 0.29f;

        [Tooltip("Largo de la brazada bajo un techo, respecto a strideLength.")]
        [Range(0.3f, 1f)] public float roofStrideScale = 0.7f;

        [Tooltip("Segundos que tarda el cuerpo en darse la vuelta al agarrarse a un techo o soltarse. Más bajo = más brusco.")]
        [Range(0.1f, 1f)] public float roofTurnSeconds = 0.4f;

        [Tooltip("m/s con que el cuerpo cede cuando los brazos cogen el peso, al agarrarse. 0 = nada.")]
        [Range(0f, 2f)] public float roofCatchSag = 0.8f;

        [Tooltip("Grados máximos de giro sobre sí mismo en un latigazo, bajo un techo.")]
        [Range(0f, 90f)] public float roofMaxTwist = 30f;

        [Tooltip("La cabeza y el pompón como dos esferas, para que nunca entren en el techo: metros sobre el hueso de la cabeza " +
                 "y radio con su margen.")]
        [Min(0f)] public float headHeight = 0.2f;
        [Min(0f)] public float headRadius = 0.25f;
        [Min(0f)] public float hatHeight = 0.46f;
        [Min(0f)] public float hatRadius = 0.11f;

        [Header("IK de manos y pies")]
        [Tooltip("Metros por detrás del plano de la pared, a la altura de la mano o el pie, desde donde se busca apoyo.")]
        [Min(0f)] public float probeBack = 0.3f;

        [Tooltip("Metros por delante del plano de la pared hasta donde se busca apoyo.")]
        [Min(0f)] public float probeReach = 0.5f;

        [Tooltip("Metros entre la pared y el hueso de la mano (grosor de la mano).")]
        [Min(0f)] public float handSurfaceOffset = 0.04f;

        [Tooltip("Metros entre la pared y el hueso del pie (grosor del pie).")]
        [Min(0f)] public float footSurfaceOffset = 0.06f;

        [Tooltip("Corrección máxima (m) al apoyar el cuerpo visible en una pendiente: la cápsula, redondeada, queda algo alta.")]
        [Min(0f)] public float maxCorrection = 0.35f;

        [Tooltip("Segundos en que el IK entra al agarrarse y sale al soltarse o al perder la pared.")]
        [Min(0.01f)] public float ikBlendSeconds = 0.12f;

        [Tooltip("Peso del IK de las manos (0 a 1).")]
        [Range(0f, 1f)] public float handWeight = 1f;

        [Tooltip("Peso del IK de los pies en braced (0 a 1). En free hang los pies siguen al clip.")]
        [Range(0f, 1f)] public float footWeight = 1f;

        [Tooltip("Fracción del brazo o la pierna a partir de la cual se estira cada vez menos, para que el codo y la " +
                 "rodilla no se estiren de golpe.")]
        [Range(0.5f, 0.999f)] public float softReach = 0.95f;

        [Header("Contactos al trepar")]
        [Tooltip("Metros a cada lado del cuerpo donde la mano queda cómoda.")]
        [Min(0f)] public float handSide = 0.26f;

        [Tooltip("Altura cómoda de la mano sobre los pies (m). El paso va por encima y por debajo de ella.")]
        [Min(0f)] public float handHeight = 1.32f;

        [Tooltip("Metros a cada lado del cuerpo donde el pie queda cómodo.")]
        [Min(0f)] public float footSide = 0.17f;

        [Tooltip("Altura cómoda del pie sobre la raíz (m).")]
        [Min(0f)] public float footHeight = 0.38f;

        [Tooltip("Metros que trepa el cuerpo en un ciclo completo de manos y pies. Más corto = más brazadas. El brazo " +
                 "no da para mucho más con este modelo.")]
        [Min(0.1f)] public float strideLength = 0.7f;

        [Tooltip("Parte del ciclo que cada extremidad va por el aire. Por debajo de 0,5 siempre queda una mano agarrada.")]
        [Range(0.1f, 0.49f)] public float swingFraction = 0.4f;

        [Tooltip("Segundos mínimos y máximos de un paso por el aire.")]
        [Min(0.02f)] public float minSwingSeconds = 0.12f;
        [Min(0.02f)] public float maxSwingSeconds = 0.4f;

        [Tooltip("Metros que la mano o el pie se separa de la pared a mitad de su paso.")]
        [Min(0f)] public float swingHeight = 0.09f;

        [Tooltip("Metros que un apoyo puede alejarse de su sitio cómodo antes de soltarse fuera de turno (al doblar una " +
                 "esquina o si dos partes del coloso se separan).")]
        [Min(0.1f)] public float holdMaxDrift = 0.45f;

        [Tooltip("Segundos de suavizado de la dirección en que se buscan los apoyos.")]
        [Min(0f)] public float gaitDirectionSeconds = 0.08f;

        [Tooltip("Cuánto tira a impulsos al trepar (0 a 1): lento mientras una mano busca, rápido cuando ya agarró. 0 = " +
                 "avance constante. Solo se ve: la velocidad media y el aliento no cambian.")]
        [Range(0f, 1f)] public float climbSurge;

        [Tooltip("En qué punto de cada brazada tira más fuerte (0 a 0,5). Con pausas, justo al agarrar: 0,3.")]
        [Range(0f, 0.5f)] public float climbSurgePeak = LimbGait.SurgePeak;

        [Tooltip("Parte del tiempo que se queda quieto entre brazadas: dos y un respiro. 0 = sin pausas. Solo se ve: la " +
                 "velocidad media y el aliento no cambian, así que las brazadas van más rápidas cuanto más descansa.")]
        [Range(0f, 0.5f)] public float climbRest;

        [Tooltip("Cuánto más tarde que la mano contraria sale cada pie, en partes del ciclo. 0 = a la vez.")]
        [Range(0f, 0.17f)] public float footDelay;

        [Tooltip("Largo de la brazada al ir de lado, respecto a strideLength.")]
        [Range(0.3f, 1f)] public float sideStrideScale = 1f;

        [Tooltip("Metros que cada apoyo se aparta al azar de su sitio, para que ninguna brazada sea igual.")]
        [Range(0f, 0.08f)] public float holdVariation;

        [Tooltip("Quieto en la pared: segundos mínimos y máximos entre un resbalón del pie y el siguiente. Máximo 0 = nunca.")]
        [Min(0f)] public float slipMinSeconds;
        [Min(0f)] public float slipMaxSeconds;

        [Tooltip("Metros que el clip tiene que separar una mano o un pie de la pared para soltarlo. Solo al agarrarse desde el " +
                 "aire y al resbalar.")]
        [Min(0.005f)] public float clipReleaseDistance = 0.045f;

        [Tooltip("Metros que el cuerpo se encoge al cargar del todo un salto en la pared, hacia el lado contrario. Solo lo ve " +
                 "quien salta: la carga no se envía a los compañeros.")]
        [Min(0f)] public float jumpChargeDip;

        [Tooltip("Tope de jumpChargeDip, en metros: por mucho que se encoja, el cuerpo no se va de donde empezó a cargar. " +
                 "0 = sin tope. De espaldas a la pared no se suma nada: la pose ya va encogida.")]
        [Min(0f)] public float jumpChargeMaxDip;

        [Tooltip("Cuánto se abren las rodillas hacia fuera al trepar. 0 = rectas hacia la pared.")]
        [Range(0f, 2f)] public float wallKneeOut = 0.2f;

        [Header("Pies en el suelo")]
        [Tooltip("Peso del IK de los pies de pie (0 a 1). Con 0 se ve el clip tal cual, para comparar.")]
        [Range(0f, 1f)] public float groundWeight = 1f;

        [Tooltip("Metros por encima y por debajo de la raíz donde cada pie busca suelo.")]
        [Min(0f)] public float footReachUp = 0.4f;
        [Min(0f)] public float footReachDown = 0.3f;

        [Tooltip("Metros máximos que baja la cadera para que el pie más bajo llegue al suelo.")]
        [Min(0f)] public float maxPelvisDrop = 0.22f;

        [Tooltip("Segundos de suavizado de la altura de los pies y de la cadera.")]
        [Min(0f)] public float footSmoothingSeconds = 0.05f;
        [Min(0f)] public float pelvisSmoothingSeconds = 0.1f;

        [Tooltip("Metros sobre el suelo en que la suela deja de seguir la pendiente.")]
        [Min(0.01f)] public float footAlignHeight = 0.15f;

        [Tooltip("El pie se clava si el clip lo tiene a menos de estos metros del suelo y a menos de estos m/s.")]
        [Min(0f)] public float footPlantHeight = 0.05f;
        [Min(0f)] public float footPlantSpeed = 1f;

        [Tooltip("Metros que el clip puede alejarse del pie clavado antes de soltarlo.")]
        [Min(0f)] public float footLockRadius = 0.15f;

        [Tooltip("Segundos en que el pie vuelve al clip al soltarse.")]
        [Min(0f)] public float footUnlockSeconds = 0.07f;

        [Header("Aterrizaje e inclinación")]
        [Tooltip("Metros que se hunde la cadera por cada m/s de caída. Un salto normal cae a unos 6,8 m/s.")]
        [Min(0f)] public float landingDipPerSpeed = 0.016f;

        [Tooltip("Metros máximos de hundimiento.")]
        [Min(0f)] public float maxLandingDip = 0.24f;

        [Tooltip("Rapidez del muelle del aterrizaje (rad/s). Más alto = golpe más seco; el punto más bajo llega a los " +
                 "1/frecuencia segundos.")]
        [Min(0.1f)] public float landingFrequency = 14f;

        [Tooltip("Grados de inclinación por cada m/s de cambio de velocidad, y su tope.")]
        [Min(0f)] public float leanDegreesPerSpeed = 3f;
        [Range(0f, 30f)] public float maxLeanDegrees = 12f;

        [Tooltip("Segundos en que se olvida un cambio de velocidad y el cuerpo se endereza.")]
        [Min(0f)] public float leanMemorySeconds = 0.25f;

        [Tooltip("Segundos de suavizado de la inclinación.")]
        [Min(0f)] public float leanSmoothingSeconds = 0.06f;

        /// <summary>Los números del paso al trepar, para <see cref="LimbGait"/>.</summary>
        public LimbGaitSettings Gait => new()
        {
            StrideLength = strideLength,
            SwingFraction = swingFraction,
            MinSwingSeconds = minSwingSeconds,
            MaxSwingSeconds = Mathf.Max(minSwingSeconds, maxSwingSeconds),
            FootDelay = footDelay,
            Rest = climbRest,
        };

        /// <summary>Los números del péndulo, para <see cref="ClimberSwingMath.Step"/>.</summary>
        public ClimberSwingSettings Swing => new()
        {
            Length = pendulumLength,
            Inertia = inertiaScale,
            TurnInertia = turnInertiaScale,
            BracedStiffness = bracedStiffness,
            FreeHangStiffness = freeHangStiffness,
            BracedDamping = bracedDamping,
            FreeHangDamping = freeHangDamping,
            BracedMaxPitch = bracedMaxPitch * Mathf.Deg2Rad,
            BracedMaxRoll = bracedMaxRoll * Mathf.Deg2Rad,
            FreeHangMaxPitch = freeHangMaxPitch * Mathf.Deg2Rad,
            FreeHangMaxRoll = freeHangMaxRoll * Mathf.Deg2Rad,
            BracedTwistStiffness = bracedTwistStiffness,
            FreeHangTwistStiffness = freeHangTwistStiffness,
            BracedTwistDamping = bracedTwistDamping,
            FreeHangTwistDamping = freeHangTwistDamping,
            BracedMaxTwist = bracedMaxTwist * Mathf.Deg2Rad,
            FreeHangMaxTwist = freeHangMaxTwist * Mathf.Deg2Rad,
            Wall = true,
            MaxStep = maxStep,
        };

        /// <summary>
        /// Los números del péndulo de las piernas: sin pared ni giro propio, siempre con gravedad (se pasa free hang 1).
        /// Siente la aceleración de la cadera y el giro del cuerpo, así que el cuerpo y las piernas hacen un doble péndulo.
        /// </summary>
        public ClimberSwingSettings Legs => new()
        {
            Length = legLength,
            Inertia = inertiaScale,
            TurnInertia = turnInertiaScale,
            BracedStiffness = legStiffness,
            FreeHangStiffness = legStiffness,
            BracedDamping = legDamping,
            FreeHangDamping = legDamping,
            BracedMaxPitch = legMaxPitch * Mathf.Deg2Rad,
            BracedMaxRoll = legMaxRoll * Mathf.Deg2Rad,
            FreeHangMaxPitch = legMaxPitch * Mathf.Deg2Rad,
            FreeHangMaxRoll = legMaxRoll * Mathf.Deg2Rad,
            Wall = false,
            MaxStep = maxStep,
        };

        /// <summary>Los números del clip de colgar, para <see cref="ClimberSwingMath.StepHangPose"/>.</summary>
        public ClimberHangPoseSettings HangPose => new()
        {
            MoveSpeed = hangMoveSpeed,
            StillSeconds = hangStillSeconds,
            BlendInSeconds = hangPoseBlendInSeconds,
            BlendOutSeconds = hangPoseBlendOutSeconds,
        };

        /// <summary>Los números del paso entre braced y free hang, para <see cref="ClimberSwingMath.StepHang"/>.</summary>
        public ClimberHangSettings Hang => new()
        {
            EnterAcceleration = freeHangEnterAcceleration,
            ExitAcceleration = Mathf.Min(freeHangExitAcceleration, freeHangEnterAcceleration),
            HoldSeconds = freeHangHoldSeconds,
            BlendSeconds = freeHangBlendSeconds,
        };
    }
}
