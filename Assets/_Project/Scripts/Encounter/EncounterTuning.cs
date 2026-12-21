using System;
using ANDES.Colossus;
using UnityEngine;

namespace ANDES.Encounter
{
    /// <summary>Forma de un punto débil: cada uno se distingue por forma, no solo por color (GDD 8).</summary>
    public enum WeakPointShape : byte
    {
        Sphere,
        Cube,
        Cylinder,
    }

    /// <summary>Un punto débil de un coloso: en qué hueso está, dónde y con qué forma (S4 · B1, issue #82).</summary>
    [Serializable]
    public struct WeakPointDefinition
    {
        [Tooltip("Nombre que se lee en el rótulo y en el registro.")]
        public string name;

        [Tooltip("Hueso del coloso que lo lleva; hay que estar agarrado a esa parte para activarlo.")]
        public ColossusBone bone;

        [Tooltip("Centro en el espacio local del hueso (m). Debe quedar sobre la superficie de su Forma.")]
        public Vector3 center;

        [Tooltip("Forma de la pieza que lo marca.")]
        public WeakPointShape shape;

        [Tooltip("Diámetro de la pieza (m).")]
        public float size;

        [Tooltip("Normal de la superficie bajo el punto, en el espacio local del hueso: hacia ella mira el signo tallado. " +
                 "La escribe el montador del gólem; en cero, el signo mira hacia arriba del hueso.")]
        public Vector3 normal;

        public WeakPointDefinition(string name, ColossusBone bone, Vector3 center, WeakPointShape shape, float size,
                                   Vector3 normal = default)
        {
            this.name = name;
            this.bone = bone;
            this.center = center;
            this.shape = shape;
            this.size = size;
            this.normal = normal;
        }
    }

    /// <summary>
    /// Ajustes del encuentro de un coloso (S4 · B1, issue #82). Los valores salen del GDD (4.4 y 4.6, D1, issue #81) y son
    /// iniciales: se ajustan en el playtest. Cuántos puntos hay y dónde es un parámetro de cada coloso, no una regla
    /// (decidido por Joel el 26 nov 2026). Mismo asset en todas las máquinas.
    /// </summary>
    [CreateAssetMenu(fileName = "EncounterTuning", menuName = "ANDES/Encuentro/Encounter Tuning")]
    public class EncounterTuning : ScriptableObject
    {
        public HuntSettings hunt = new();

        [Header("Activar un punto débil (GDD 4.4 y 4.6)")]
        [Tooltip("Distancia máxima (m) del centro del cuerpo al centro del punto, agarrado a la parte que lo lleva.")]
        [Min(0f)] public float activationRadius = 1.5f;

        [Tooltip("Segundos que hay que mantener la activación sin que se corte.")]
        [Min(0.1f)] public float chargeSeconds = 2f;

        [Tooltip("Segundos que un punto sigue activo tras cargarse: la ventana de sincronía. El coloso cae cuando todos " +
                 "los puntos están activos a la vez (B2, issue #83). Con 2 jugadores, 3 s solo se alcanza con el enganche.")]
        [Min(0.1f)] public float activeSeconds = 3f;

        [Tooltip("Segundos que sigue activo un punto enganchado: con menos escaladores que puntos, el primero que se activa " +
                 "con un enganche libre dura esto en vez de la ventana (GDD 4.4; B2, issue #83). Da para trepar de la " +
                 "pata al lomo, recuperar aliento y aguantar una Sacudida; se ajusta en playtest.")]
        [Min(0.1f)] public float engageSeconds = 30f;

        /// <summary>Carga, ventana y enganche como los usa <see cref="WeakPointHost"/>.</summary>
        public WeakPointTimes Times => new(chargeSeconds, activeSeconds, engageSeconds);

        [Tooltip("Distancia (m) del escalador local a la que un punto se revela, en cualquier fase.")]
        [Min(0f)] public float revealRadius = 5f;

        [Tooltip("Segundos que espera el cliente a ver su carga empezar antes de darla por rechazada. Cubre el viaje " +
                 "de ida y vuelta al anfitrión.")]
        [Min(0.05f)] public float requestTimeout = 0.5f;

        [Header("Encuentro (S4 · B3, issue #84; GDD 4.4 y 5.1)")]
        [Tooltip("Metros del centro del cuerpo de un escalador a la cabeza del coloso a los que el coloso despierta, en " +
                 "Calma (D1: 10 m). F5 sigue despertándolo para depurar.")]
        [Min(0f)] public float awakenRadius = 10f;

        [Tooltip("Segundos que se ve el resultado (victoria o derrota) antes de la pantalla de fin: los que tarda el coloso " +
                 "en tumbarse, más o menos.")]
        [Min(0f)] public float resultSeconds = 6f;

        [Header("IA del coloso: sentidos (ADR-026)")]
        [Tooltip("Vista, la alternativa del GDD 13: además de la cercanía, despierta si alguien entra en su cono de " +
                 "visión. Apagada por defecto: el GDD 5.1 decide el despertar por cercanía.")]
        public bool useVision;

        [Tooltip("Alcance de la vista desde la cabeza (m).")]
        [Min(0f)] public float visionRadius = 20f;

        [Tooltip("Medio ángulo del cono de visión (grados): 60 = ve 120° por delante.")]
        [Range(0f, 180f)] public float visionHalfAngle = 60f;

        [Tooltip("Tacto fino: metros del centro de un punto débil a los que siente a un escalador agarrado.")]
        [Min(0f)] public float weakPointAlertRadius = 5f;

        [Header("IA del coloso: Sacudida reactiva (ADR-026, propuesta)")]
        [Tooltip("En Caos, además de la serie de la semilla, se sacude cuando se agita por los escaladores encima. Siempre " +
                 "con su aviso. Cambia la regla del GDD 4.1 (solo semilla): propuesta pendiente de playtest.")]
        public bool reactiveShake = true;

        [Tooltip("Presión desde la que se agita: escaladores agarrados al coloso más el peso de los que están junto a un " +
                 "punto débil.")]
        [Min(0.1f)] public float pressureThreshold = 2f;

        [Tooltip("Cuánto suma a la presión cada escalador junto a un punto débil, además de estar encima.")]
        [Min(0f)] public float weakPointWeight = 1f;

        [Tooltip("Segundos con la presión por encima del umbral hasta agitarse del todo y sacudirse.")]
        [Min(0.1f)] public float agitationSeconds = 4f;

        [Tooltip("Segundos que tarda en calmarse del todo sin presión.")]
        [Min(0.1f)] public float calmDownSeconds = 8f;

        [Tooltip("Segundos mínimos entre el aviso de una Sacudida y el de la reactiva siguiente, y desde que empieza el " +
                 "Caos. Cada Sacudida ocupa 9 s (GDD 4.6): con 20 quedan 11 s para recuperar aliento.")]
        [Min(0f)] public float minSecondsBetweenShakes = 20f;

        [Tooltip("Si la próxima Sacudida de la semilla llega en menos de estos segundos, espera a esa en vez de adelantarla.")]
        [Min(0f)] public float minAdvanceSeconds = 6f;

        /// <summary>Los ajustes de la IA como los usan <see cref="ColossusSenses"/> y <see cref="ColossusBrain"/>.</summary>
        public ColossusMindParams Mind => new ColossusMindParams
        {
            AwakenRadius = awakenRadius, UseVision = useVision, VisionRadius = visionRadius,
            VisionHalfAngle = visionHalfAngle, ReactiveShake = reactiveShake, WeakPointAlertRadius = weakPointAlertRadius,
            PressureThreshold = pressureThreshold, WeakPointWeight = weakPointWeight, AgitationSeconds = agitationSeconds,
            CalmDownSeconds = calmDownSeconds, MinSecondsBetweenShakes = minSecondsBetweenShakes,
            MinAdvanceSeconds = minAdvanceSeconds,
        };

        [Header("Presentación local")]
        [Tooltip("Pulsos por segundo en reposo.")]
        [Min(0f)] public float idlePulseHz = 0.6f;

        [Tooltip("Pulsos por segundo mientras alguien lo carga.")]
        [Min(0f)] public float chargePulseHz = 2.5f;

        [Tooltip("Cuánto crece y encoge al pulsar, en fracción del tamaño.")]
        [Range(0f, 0.5f)] public float pulseAmplitude = 0.15f;

        [Tooltip("Tamaño del punto activo, en fracción de su tamaño: activo deja de pulsar y crece.")]
        [Min(1f)] public float activeScale = 1.35f;

        [Tooltip("Grosor del anillo de progreso (m).")]
        [Min(0.005f)] public float ringWidth = 0.07f;

        [Tooltip("Separación (m) entre el borde del punto y el anillo.")]
        [Min(0f)] public float ringGap = 0.25f;

        [Tooltip("Segmentos del anillo completo.")]
        [Range(12, 128)] public int ringSegments = 48;

        public Color idleColor = new(0.85f, 0.85f, 0.8f);
        public Color chargeColor = new(1f, 0.7f, 0.15f);
        public Color activeColor = new(0.3f, 0.9f, 1f);

        [Header("Signo tallado (GDD 4.4; con material de signo en WeakPoints)")]
        [Tooltip("Diámetro del signo (m, a tamaño 1 del coloso: se agranda con él). La zona plana de Blender mide 3,5 m " +
                 "a tamaño 3.")]
        [Min(0.1f)] public float signDiameter = 0.85f;

        [Tooltip("Separación del signo sobre la piedra (m), para que no parpadee con ella.")]
        [Min(0f)] public float signLift = 0.06f;

        [Tooltip("Color del brillo del signo revelado y cargando (HDR: más de 1 brilla con el bloom).")]
        [ColorUsage(false, true)] public Color signGlowColor = new(3f, 1.9f, 0.5f);

        [Tooltip("Brillo del signo revelado en reposo (0 = apagado, solo tallado).")]
        [Min(0f)] public float signGlowIdle = 0.8f;

        [Tooltip("Brillo del signo mientras alguien lo carga.")]
        [Min(0f)] public float signGlowCharge = 1.6f;

        [Tooltip("Brillo del signo activo (usa el color activo, sin pulso).")]
        [Min(0f)] public float signGlowActive = 2.5f;

        [Tooltip("Cuánto sube y baja el brillo al pulsar, en fracción del brillo.")]
        [Range(0f, 1f)] public float signPulseAmplitude = 0.45f;

        [Header("Puntos débiles de este coloso")]
        [Tooltip("Uno por punto, en este orden en red. Valores iniciales: pata, lomo y cabeza (GDD 5.1).")]
        public WeakPointDefinition[] points = DefaultPoints();

        /// <summary>Cuántos puntos tiene este coloso.</summary>
        public int PointCount => points?.Length ?? 0;

        /// <summary>
        /// Los 3 puntos del coloso de prueba (GDD 5.1), sobre las caras de las Formas del prefab, en el espacio de su hueso:
        /// la cara exterior del segmento bajo de la pata trasera izquierda, a unos 2,25 m del suelo; el costado derecho del
        /// lomo, 1 m por debajo de su borde (arriba es plano y hay que estar agarrado); y la frente.
        /// </summary>
        public static WeakPointDefinition[] DefaultPoints() => new[]
        {
            new WeakPointDefinition("Pata", ColossusBone.HindLeftLower, new Vector3(-0.99f, -2f, 0f), WeakPointShape.Cube, 0.8f),
            new WeakPointDefinition("Lomo", ColossusBone.Spine, new Vector3(3.5f, 1f, 0f), WeakPointShape.Cylinder, 0.8f),
            new WeakPointDefinition("Cabeza", ColossusBone.Head, new Vector3(0f, 1f, 4.25f), WeakPointShape.Sphere, 0.8f),
        };
    }
}
