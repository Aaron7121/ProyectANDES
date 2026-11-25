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

        [Tooltip("Cuánto siente el cuerpo la aceleración del punto de agarre (1 = físico). Sube para exagerar el " +
                 "balanceo cuando el coloso arranca, frena o se sacude.")]
        [Min(0f)] public float inertiaScale = 1f;

        [Tooltip("Rigidez (1/s²) con que el cuerpo vuelve a la pose del clip en braced: los pies empujan la pared.")]
        [Min(0f)] public float bracedStiffness = 120f;

        [Tooltip("Rigidez (1/s²) en free hang, además de la gravedad. Baja: el cuerpo cuelga y oscila.")]
        [Min(0f)] public float freeHangStiffness = 4f;

        [Tooltip("Amortiguación (1/s) en braced. Alta = el balanceo se apaga enseguida.")]
        [Min(0f)] public float bracedDamping = 14f;

        [Tooltip("Amortiguación (1/s) en free hang. Baja = sigue oscilando un rato tras el empujón.")]
        [Min(0f)] public float freeHangDamping = 2.5f;

        [Tooltip("Grados máximos que el cuerpo se separa de la pared (pies hacia fuera) en braced.")]
        [Range(0f, 60f)] public float bracedMaxPitch = 12f;

        [Tooltip("Grados máximos de lado a lado en braced.")]
        [Range(0f, 60f)] public float bracedMaxRoll = 10f;

        [Tooltip("Grados máximos que el cuerpo se separa de la pared en free hang. 90 = colgar recto bajo un techo.")]
        [Range(0f, 120f)] public float freeHangMaxPitch = 100f;

        [Tooltip("Grados máximos de lado a lado en free hang.")]
        [Range(0f, 90f)] public float freeHangMaxRoll = 45f;

        [Tooltip("Segundos de suavizado de la aceleración del punto de agarre. Quita el temblor de derivar dos veces " +
                 "frame a frame.")]
        [Min(0f)] public float accelerationSmoothingSeconds = 0.05f;

        [Tooltip("Tope de la aceleración que se le pasa al péndulo (m/s²), para que un tirón suelto no lo dispare.")]
        [Min(0f)] public float maxAcceleration = 60f;

        [Tooltip("Segundos en que el balanceo vuelve a cero al dejar de escalar.")]
        [Min(0.01f)] public float releaseSeconds = 0.2f;

        [Tooltip("Paso máximo de integración (s). El frame se divide en pasos de como mucho este tamaño.")]
        [Range(0.001f, 0.05f)] public float maxStep = 1f / 120f;

        [Tooltip("Altura de las manos sobre los pies (m) cuando el modelo no es Humanoid y no se pueden medir.")]
        [Min(0f)] public float fallbackPivotHeight = 1.6f;

        [Tooltip("Segundos de suavizado del pivote (punto medio de las manos del clip).")]
        [Min(0f)] public float pivotSmoothingSeconds = 0.1f;

        [Header("Braced ↔ free hang")]
        [Tooltip("Aceleración del punto de agarre (m/s²) a partir de la cual los pies se sueltan (free hang).")]
        [Min(0f)] public float freeHangEnterAcceleration = 10f;

        [Tooltip("Aceleración (m/s²) por debajo de la cual empieza a contar la vuelta a braced. Menor que la de " +
                 "entrada, para que no parpadee en el umbral.")]
        [Min(0f)] public float freeHangExitAcceleration = 5f;

        [Tooltip("Segundos que sigue en free hang tras bajar de la aceleración de salida.")]
        [Min(0f)] public float freeHangHoldSeconds = 0.6f;

        [Tooltip("Segundos de la mezcla entre braced y free hang.")]
        [Min(0.01f)] public float freeHangBlendSeconds = 0.25f;

        [Tooltip("Producto de la normal de la superficie con la vertical por debajo del cual es un techo y se cuelga en " +
                 "free hang (−0,3 en la clasificación del ADR-009, a validar).")]
        [Range(-1f, 0f)] public float ceilingDot = -0.3f;

        [Header("IK de manos y pies (Animation Rigging)")]
        [Tooltip("Metros por detrás de la mano o el pie del clip desde donde se busca la pared.")]
        [Min(0f)] public float probeBack = 0.3f;

        [Tooltip("Metros por delante de la mano o el pie del clip hasta donde se busca la pared.")]
        [Min(0f)] public float probeReach = 0.5f;

        [Tooltip("Metros entre la pared y el hueso de la mano (grosor de la mano).")]
        [Min(0f)] public float handSurfaceOffset = 0.04f;

        [Tooltip("Metros entre la pared y el hueso del pie (grosor del pie).")]
        [Min(0f)] public float footSurfaceOffset = 0.06f;

        [Tooltip("Corrección máxima del IK (m). Si la pared queda más lejos, la extremidad sigue al clip.")]
        [Min(0f)] public float maxCorrection = 0.35f;

        [Tooltip("Segundos en que el IK entra al agarrarse y sale al soltarse o al perder la pared.")]
        [Min(0.01f)] public float ikBlendSeconds = 0.12f;

        [Tooltip("Peso del IK de las manos (0 a 1).")]
        [Range(0f, 1f)] public float handWeight = 1f;

        [Tooltip("Peso del IK de los pies en braced (0 a 1). En free hang los pies siguen al clip.")]
        [Range(0f, 1f)] public float footWeight = 1f;

        /// <summary>Los números del péndulo, para <see cref="ClimberSwingMath.Step"/>.</summary>
        public ClimberSwingSettings Swing => new()
        {
            Length = pendulumLength,
            Inertia = inertiaScale,
            BracedStiffness = bracedStiffness,
            FreeHangStiffness = freeHangStiffness,
            BracedDamping = bracedDamping,
            FreeHangDamping = freeHangDamping,
            BracedMaxPitch = bracedMaxPitch * Mathf.Deg2Rad,
            BracedMaxRoll = bracedMaxRoll * Mathf.Deg2Rad,
            FreeHangMaxPitch = freeHangMaxPitch * Mathf.Deg2Rad,
            FreeHangMaxRoll = freeHangMaxRoll * Mathf.Deg2Rad,
            MaxStep = maxStep,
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
