using UnityEngine;

namespace ANDES.Colossus
{
    /// <summary>
    /// Números de ajuste del movimiento de una superficie móvil (S2 · S2-1, issue #54). Valores iniciales del hito del S2:
    /// velocidad de coloso de 1,5 m/s, 15 °/s de giro y hasta 30° de inclinación (criterio aceptado por Joel el
    /// 12 nov 2026). Se puede editar durante el Play en el anfitrión: el cambio se mezcla en vez de saltar.
    /// </summary>
    [CreateAssetMenu(fileName = "MotionTuning", menuName = "ANDES/Coloso/Motion Tuning")]
    public class MotionTuning : ScriptableObject
    {
        [Tooltip("Apagado, la superficie se queda en su pose de origen: corrida de control del banco.")]
        public bool moving = true;

        [Tooltip("Banco de equilibrio en la losa. Segundos entre ventanas de prueba. Cero lo desactiva.")]
        [Min(0f)] public float balanceTestSeconds;

        [Header("Traslación")]
        [Tooltip("Dirección en espacio de mundo.")]
        public Vector3 axis = Vector3.right;

        [Tooltip("Distancia máxima al origen, en metros.")]
        [Min(0f)] public float amplitude = 6f;

        [Tooltip("Segundos de una ida y vuelta. Velocidad máxima = 2π · amplitud / periodo (1,45 m/s con 6 m y 26 s).")]
        [Min(1f)] public float period = 26f;

        [Header("Giros (grados y segundos)")]
        [Tooltip("Guiñada: giro alrededor del eje vertical. 45° y 20 s dan 14 °/s de pico.")]
        [Min(0f)] public float yawAmplitude = 45f;
        [Min(1f)] public float yawPeriod = 20f;

        [Tooltip("Cabeceo: inclina hacia delante y atrás.")]
        [Min(0f)] public float pitchAmplitude = 20f;
        [Min(1f)] public float pitchPeriod = 30f;

        [Tooltip("Alabeo: inclina de lado.")]
        [Min(0f)] public float rollAmplitude = 10f;
        [Min(1f)] public float rollPeriod = 22f;

        [Header("Topes (precedente de Shadow of the Colossus, ADR-006)")]
        [Tooltip("Velocidad lineal máxima, en m/s.")]
        [Min(0.01f)] public float maxLinearSpeed = 1.5f;

        [Tooltip("Aceleración lineal máxima, en m/s².")]
        [Min(0.01f)] public float maxLinearAcceleration = 1f;

        [Tooltip("Velocidad angular máxima de cada giro, en °/s.")]
        [Min(0.01f)] public float maxAngularSpeed = 15f;

        [Tooltip("Aceleración angular máxima de cada giro, en °/s².")]
        [Min(0.01f)] public float maxAngularAcceleration = 10f;

        [Tooltip("Inclinación máxima (cabeceo + alabeo), en grados.")]
        [Range(0f, 60f)] public float maxTilt = 30f;

        [Header("Cambios en vivo")]
        [Tooltip("Segundos mínimos de mezcla entre el movimiento anterior y el nuevo al cambiar un valor. Se alarga " +
                 "solo si hace falta para que la mezcla no pase del doble de los topes.")]
        [Min(0f)] public float blendSeconds = 2f;

        public MotionLimits Limits => new()
        {
            MaxLinearSpeed = maxLinearSpeed,
            MaxLinearAcceleration = maxLinearAcceleration,
            MaxAngularSpeed = maxAngularSpeed,
            MaxAngularAcceleration = maxAngularAcceleration,
            MaxTilt = maxTilt,
        };

        /// <summary>Parámetros ya limitados, listos para publicar.</summary>
        public MotionParams ToParams() => BodyMotion.Limit(new MotionParams
        {
            Moving = moving,
            Axis = axis,
            Amplitude = amplitude,
            Period = period,
            YawAmplitude = yawAmplitude,
            YawPeriod = yawPeriod,
            PitchAmplitude = pitchAmplitude,
            PitchPeriod = pitchPeriod,
            RollAmplitude = rollAmplitude,
            RollPeriod = rollPeriod,
        }, Limits);
    }
}
