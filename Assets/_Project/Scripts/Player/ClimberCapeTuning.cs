using System;
using UnityEngine;

namespace ANDES.Player
{
    /// <summary>Lo que se ajusta en cada hueso de una cadena del poncho, igual en todas las cadenas (ADR-018).</summary>
    [Serializable]
    public struct CapeJointTuning
    {
        [Tooltip("Fuerza con que el hueso vuelve a su forma de reposo respecto al hueso de arriba (1/s²). Alta = tela " +
                 "rígida; baja = ondea más.")]
        [Min(0f)] public float stiffness;

        [Tooltip("Gravedad sobre la punta del hueso (m/s²).")]
        [Min(0f)] public float gravity;

        [Tooltip("Arrastre del aire (1/s): cuánto se frena respecto al aire. Es el viento del movimiento (al correr, " +
                 "caer o cuando el coloso acelera, la capa se queda atrás) y lo que la empuja con el viento del entorno.")]
        [Min(0f)] public float drag;

        [Tooltip("Radio de choque de la punta del hueso (m).")]
        [Min(0f)] public float radius;

        public CapeJointTuning(float stiffness, float gravity, float drag, float radius)
        {
            this.stiffness = stiffness;
            this.gravity = gravity;
            this.drag = drag;
            this.radius = radius;
        }
    }

    /// <summary>Cápsula del cuerpo entre dos huesos Humanoid (los extremos siguen a los huesos animados).</summary>
    [Serializable]
    public struct CapeCapsule
    {
        public HumanBodyBones from;
        public HumanBodyBones to;
        [Min(0f)] public float radius;

        public CapeCapsule(HumanBodyBones from, HumanBodyBones to, float radius)
        {
            this.from = from;
            this.to = to;
            this.radius = radius;
        }
    }

    /// <summary>Esfera pegada a un hueso Humanoid.</summary>
    [Serializable]
    public struct CapeSphere
    {
        public HumanBodyBones bone;

        [Tooltip("Centro respecto al hueso, en metros y con los ejes del modelo en reposo (X derecha, Y arriba, Z " +
                 "delante).")]
        public Vector3 offset;

        [Min(0f)] public float radius;

        public CapeSphere(HumanBodyBones bone, Vector3 offset, float radius)
        {
            this.bone = bone;
            this.offset = offset;
            this.radius = radius;
        }
    }

    /// <summary>Caja pegada a un hueso Humanoid, alineada con el modelo en reposo.</summary>
    [Serializable]
    public struct CapeBox
    {
        public HumanBodyBones bone;

        [Tooltip("Centro respecto al hueso, en metros y con los ejes del modelo en reposo (X derecha, Y arriba, Z " +
                 "delante).")]
        public Vector3 center;

        [Tooltip("Medidas en metros, con los ejes del modelo en reposo.")]
        public Vector3 size;

        public CapeBox(HumanBodyBones bone, Vector3 center, Vector3 size)
        {
            this.bone = bone;
            this.center = center;
            this.size = size;
        }
    }

    /// <summary>
    /// Números de ajuste de <see cref="ClimberCape"/> (ADR-018): cómo cuelga, ondea y choca el poncho del escalador.
    /// Todos son valores iniciales para playtest. Las medidas del cuerpo salen del cuy provisional (AR1.1, Scale Factor
    /// 1,65): radios medidos en el FBX y elegidos para que en reposo ningún hueso del poncho quede dentro de un
    /// colisionador; si cambia el modelo, cambian. Todo se aplica en vivo durante el Play salvo el prefijo de los huesos.
    /// </summary>
    [CreateAssetMenu(fileName = "ClimberCapeTuning", menuName = "ANDES/Jugador/Climber Cape Tuning")]
    public class ClimberCapeTuning : ScriptableObject
    {
        [Header("Huesos")]
        [Tooltip("Prefijo de los huesos del poncho: <prefijo>00_1 a <prefijo>11_4, hijos de Chest (la 00 al frente y " +
                 "el número crece hacia la izquierda del escalador). Las cadenas y su largo se cuentan solos.")]
        public string bonePrefix = "Capa_";

        [Tooltip("Ajuste por hueso, del cuello al borde. Si una cadena tiene más huesos, los últimos usan la última fila.")]
        public CapeJointTuning[] joints =
        {
            new(stiffness: 120f, gravity: 9.81f, drag: 2f, radius: 0.04f),
            new(stiffness: 60f, gravity: 9.81f, drag: 2f, radius: 0.04f),
            new(stiffness: 30f, gravity: 9.81f, drag: 2f, radius: 0.04f),
            new(stiffness: 15f, gravity: 9.81f, drag: 2f, radius: 0.04f),
        };

        [Header("Poncho de una sola tela (escalador nuevo)")]
        [Tooltip("El poncho se simula como una sola tela que descansa en los brazos y conserva su volumen. Apagado = cadenas " +
                 "sueltas (el cuy). Con esto encendido no se usan «Joints» (salvo el radio), «Tela» ni «Límites».")]
        public bool wholeCloth;

        [Tooltip("Cómo se comporta esa tela. Se puede ajustar durante el Play.")]
        public CapeClothSettings cloth = CapeClothSettings.Default;

        [Header("Inercia: el viento del movimiento")]
        [Tooltip("Cuánto del desplazamiento del pecho siente la capa como inercia (0 a 1). 1 = se queda atrás al " +
                 "correr o caer como si el aire estuviera quieto; 0 = lo sigue rígida.")]
        [Range(0f, 1f)] public float movementInertia = 1f;

        [Tooltip("Lo mismo con los giros del pecho (0 a 1). Bajo = la capa no latiguea al girar en seco.")]
        [Range(0f, 1f)] public float rotationInertia = 1f;

        [Tooltip("Segundos de suavizado del movimiento del pecho que siente la capa. El bamboleo de cada paso y los " +
                 "arranques bruscos la mueven rígida en vez de darle tirones; correr seguido sí la deja atrás. 0 = sin " +
                 "suavizado.")]
        [Min(0f)] public float inertiaSmoothingSeconds = 0.12f;

        [Header("Tela: cada cadena unida a sus vecinas")]
        [Tooltip("Cuánto se corrige en cada pasada la separación con la cadena vecina cuando se estira (0 a 1). 1 = la " +
                 "tela no se estira; 0 = tiras sueltas.")]
        [Range(0f, 1f)] public float ringStretch = 0.8f;

        [Tooltip("Lo mismo cuando se junta (0 a 1). Bajo = la tela se pliega en vez de empujar.")]
        [Range(0f, 1f)] public float ringCompression = 0.1f;

        [Tooltip("Pasadas por frame de las uniones, los choques y el largo de los huesos.")]
        [Range(1, 8)] public int iterations = 4;

        [Header("Viento del entorno (calculado de la hora del servidor: todos ven la misma ráfaga)")]
        [Tooltip("Hacia dónde sopla, en el mundo.")]
        public Vector3 windDirection = new(1f, 0f, 0f);

        [Tooltip("Velocidad del aire sin ráfaga (m/s).")]
        [Min(0f)] public float windSpeed = 1.5f;

        [Tooltip("Velocidad que suma una ráfaga en su punto más fuerte (m/s).")]
        [Min(0f)] public float gustSpeed = 3f;

        [Tooltip("Segundos entre un valor de ráfaga y el siguiente (ráfagas más largas o más cortas).")]
        [Min(0.1f)] public float gustSeconds = 2.5f;

        [Tooltip("Variación rápida que hace flamear la tela (m/s, hacia arriba y hacia abajo de la velocidad).")]
        [Min(0f)] public float flutterSpeed = 0.6f;

        [Tooltip("Segundos entre un valor del flameo y el siguiente.")]
        [Min(0.02f)] public float flutterSeconds = 0.25f;

        [Tooltip("Velocidad a la que una ráfaga cruza el mundo en su dirección (m/s): llega antes a quien está a " +
                 "barlovento. 0 = llega a todos a la vez.")]
        [Min(0f)] public float gustTravelSpeed = 6f;

        [Tooltip("Semilla de las ráfagas. La misma en todas las máquinas, así que no se envía nada.")]
        public int windSeed = 1234;

        [Header("Choques con el cuerpo (cápsulas entre huesos Humanoid)")]
        public CapeCapsule[] capsules =
        {
            new(HumanBodyBones.Hips, HumanBodyBones.Neck, 0.2f),
            new(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, 0.1f),
            new(HumanBodyBones.RightUpperArm, HumanBodyBones.RightLowerArm, 0.1f),
            new(HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand, 0.1f),
            new(HumanBodyBones.RightLowerArm, HumanBodyBones.RightHand, 0.1f),
            new(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, 0.1f),
            new(HumanBodyBones.RightUpperLeg, HumanBodyBones.RightLowerLeg, 0.1f),
        };

        [Tooltip("Esferas pegadas a un hueso (la cabeza).")]
        public CapeSphere[] spheres =
        {
            new(HumanBodyBones.Head, new Vector3(0f, 0.2f, 0.02f), 0.2f),
        };

        [Tooltip("Cajas pegadas a un hueso (la mochila). La de la mochila empieza detrás del poncho, que en el modelo " +
                 "pasa entre la espalda y la mochila: así la espalda de la capa queda en esa ranura y no se sale por " +
                 "dentro de la mochila al echarse atrás. La ranura deja unos 6 cm de holgura a la tela: más estrecha, " +
                 "el torso y la caja se la pasan de uno a otro y vibra.")]
        public CapeBox[] boxes =
        {
            new(HumanBodyBones.Chest, new Vector3(0f, -0.05f, -0.43f), new Vector3(0.56f, 0.63f, 0.17f)),
        };

        [Header("Choques con lo agarrado")]
        [Tooltip("Chocar también con las cajas, esferas y cápsulas de la superficie agarrada o pisada (el hueso del " +
                 "coloso, la pared, la plataforma). Los MeshCollider no cuentan.")]
        public bool collideWithBase = true;

        [Tooltip("Máximo de colliders de esa superficie que se usan.")]
        [Range(0, 16)] public int maxBaseColliders = 8;

        [Header("Límites")]
        [Tooltip("Velocidad máxima de cada hueso respecto a seguir rígido al pecho (m/s): una sacudida, un tirón de " +
                 "red o un frame lento no disparan la capa. Por frame es esto por el paso de tiempo.")]
        [Min(0.1f)] public float maxRelativeSpeed = 4f;

        [Tooltip("Fracción del tope que pasa tal cual (0 a 1). Por encima se comprime poco a poco hasta el tope, sin " +
                 "un corte seco que deje quiebros al arrancar o girar. 1 = corte seco.")]
        [Range(0f, 1f)] public float limitKnee = 0.5f;

        [Tooltip("Paso de tiempo máximo de la simulación (s). Un frame más lento se simula como si durara esto.")]
        [Range(0.005f, 0.1f)] public float maxDeltaTime = 1f / 30f;

        [Tooltip("Si el pecho se mueve más que esto en un frame (m), la capa vuelve a su forma de reposo en vez de " +
                 "seguirlo, como en un teletransporte.")]
        [Min(0.1f)] public float resetDistance = 3f;
    }
}
