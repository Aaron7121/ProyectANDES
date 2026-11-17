using UnityEngine;

namespace ANDES.Colossus
{
    /// <summary>
    /// Números de ajuste del coloso greybox (S3 · B1, issue #67; ADR-017). Valores iniciales, no finales. Es el mismo
    /// asset en todas las máquinas: cambiarlo durante el Play solo afecta a la máquina donde se cambia, así que para
    /// probar valores hay que salir del Play y volver a entrar.
    /// </summary>
    [CreateAssetMenu(fileName = "ColossusTuning", menuName = "ANDES/Coloso/Colossus Tuning")]
    public class ColossusTuning : ScriptableObject
    {
        [Header("Pose de prueba (B1)")]
        [Tooltip("Encendido, el anfitrión arranca con pasos en el sitio; apagado, el coloso queda quieto en reposo. " +
                 "Lo decide el anfitrión al spawnear.")]
        public bool testPose = true;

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

        public MotionLimits Limits => new()
        {
            MaxLinearSpeed = maxLinearSpeed,
            MaxLinearAcceleration = maxLinearAcceleration,
            MaxAngularSpeed = maxAngularSpeed,
            MaxAngularAcceleration = maxAngularAcceleration,
            MaxTilt = 90f,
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
