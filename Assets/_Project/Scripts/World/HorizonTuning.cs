using System;
using UnityEngine;

namespace ANDES.World
{
    /// <summary>Una capa de montañas del horizonte (ADR-028): un anillo de picos low poly a una distancia.</summary>
    [Serializable]
    public class HorizonLayer
    {
        [Tooltip("Nombre del GameObject generado.")]
        public string name = "Capa";

        [Tooltip("Radio del anillo de picos alrededor del centro del horizonte (m).")]
        [Min(10f)] public float distance = 500f;

        [Tooltip("Variación del radio de cada pico, en fracción: 0,15 = de 0,85 a 1,15 veces la distancia.")]
        [Range(0f, 0.5f)] public float distanceJitter = 0.12f;

        [Tooltip("Cuántos picos en la vuelta entera.")]
        [Range(3, 200)] public int peaks = 30;

        [Tooltip("Altura mínima y máxima de los picos (m).")]
        public Vector2 height = new(60f, 140f);

        [Tooltip("Ancho de la base mínimo y máximo (m).")]
        public Vector2 width = new(80f, 160f);

        [Tooltip("Caras de cada pico: más, más redondeado; menos, más facetado (low poly).")]
        [Range(3, 9)] public int sides = 5;

        [Tooltip("Picos pequeños pegados a cada pico grande, para que la cresta no se vea como conos sueltos.")]
        [Range(0, 3)] public int shoulders = 1;

        [Tooltip("Paralaje: cuánto sigue la capa a la cámara (0 = quieta en el mundo, 1 = como el cielo). Una capa a la " +
                 "distancia D que sigue la fracción f se ve como si estuviera a D / (1 − f): con 900 m y 0,8, a 4,5 km, " +
                 "sin alargar el plano lejano de la cámara.")]
        [Range(0f, 0.99f)] public float parallax = 0.5f;

        [Tooltip("Bruma: cuánto se funde con el color del horizonte (perspectiva atmosférica). Lejos, más.")]
        [Range(0f, 1f)] public float haze = 0.4f;

        [Tooltip("Semilla: la misma da la misma cordillera en todas las máquinas, sin que nada viaje por la red.")]
        public int seed = 1;

        /// <summary>Distancia a la que parece estar por el paralaje (m).</summary>
        public float ApparentDistance => distance / Mathf.Max(0.01f, 1f - parallax);
    }

    /// <summary>De dónde sale el cielo.</summary>
    public enum HorizonSky
    {
        [InspectorName("El de la escena")] Escena,
        [InspectorName("Degradado generado")] Degradado,
    }

    /// <summary>
    /// Ajustes del horizonte y del cielo (ADR-028): capas de montañas low poly con paralaje, cielo en degradado con
    /// nubes y niebla del color del horizonte, para que el mundo se sienta más grande (pilar «Sensación», GDD 2). Es
    /// greybox: geometría generada por código, sin arte final ni motivos culturales (GDD 9; ADR-004 y ADR-019). Los
    /// valores iniciales imitan la referencia de Joel (atardecer rosa, cordilleras rojizas que se desvanecen); se cambian
    /// aquí sin tocar código.
    /// </summary>
    [CreateAssetMenu(fileName = "HorizonTuning", menuName = "ANDES/Mundo/Horizon Tuning")]
    public class HorizonTuning : ScriptableObject
    {
#if UNITY_EDITOR
        /// <summary>Un ajuste cambió en el Inspector: quien lo use se actualiza al momento.</summary>
        public static event Action<HorizonTuning> Edited;

        void OnValidate() => Edited?.Invoke(this);
#endif

        [Header("Qué controla (lo apagado no se toca)")]
        [Tooltip("Ver cielo, sol, niebla y postproceso sin dar Play. Al guardar, la escena conserva sus valores propios.")]
        public bool previewInEditor;

        [Tooltip("El de la escena: usa el skybox de Lighting tal cual. Degradado: lo reemplaza por el generado.")]
        public HorizonSky sky = HorizonSky.Degradado;

        [Tooltip("Generar las capas de montañas. Apágalo si el escenario ya trae su propio terreno lejano.")]
        public bool showMountains = true;

        [Tooltip("Colocar y colorear el sol. Apagado: manda la luz direccional de la escena.")]
        public bool applySun;

        [Tooltip("Luz de las sombras en tres colores. Apagado: la de Lighting.")]
        public bool applyAmbient;

        [Tooltip("Niebla dinámica (shader ANDES/HorizonMist): sigue al sol, se asienta en los valles y se mueve.")]
        public bool applyMist;

        [Tooltip("Exposición, color, resplandor y viñeta.")]
        public bool applyPost;

        [Header("Sol")]
        [Tooltip("Hacia dónde está el sol: 0 = +Z, 90 = +X, 180 = −Z (el volcán del Nivel 1).")]
        [Range(0f, 360f)] public float sunAzimuth = 150f;

        [Tooltip("Grados sobre el horizonte. Más bajo, sombras más largas.")]
        [Range(1f, 90f)] public float sunElevation = 12f;

        public Color sunColor = new(1f, 0.68f, 0.4f);
        [Range(0f, 10f)] public float sunIntensity = 4f;
        [Range(0f, 1f)] public float sunShadowStrength = 0.9f;

        [Tooltip("Hasta dónde se ven sombras (m). 0 = lo que diga el asset de URP. Más lejos, sombras menos nítidas.")]
        [Range(0f, 500f)] public float shadowDistance;

        [Header("Luz ambiente")]
        [ColorUsage(false, true)] public Color ambientSky = new(0.42f, 0.4f, 0.46f);
        [ColorUsage(false, true)] public Color ambientEquator = new(0.42f, 0.31f, 0.25f);
        [ColorUsage(false, true)] public Color ambientGround = new(0.16f, 0.12f, 0.11f);

        [Header("Niebla dinámica: color")]
        [Tooltip("Al mirar hacia el sol.")]
        public Color mistSunColor = new(1f, 0.78f, 0.48f);

        [Tooltip("Al mirar al lado contrario.")]
        public Color mistFarColor = new(0.72f, 0.56f, 0.48f);

        [Tooltip("La que se asienta en los valles.")]
        public Color mistLowColor = new(0.78f, 0.36f, 0.22f);

        [Tooltip("Qué tan concentrado está el dorado alrededor del sol.")]
        [Range(1f, 16f)] public float mistSunFocus = 4f;

        [Header("Niebla dinámica: cantidad")]
        [Tooltip("Bruma por kilómetro: lo lejano se funde con el aire.")]
        [Range(0f, 3f)] public float mistHaze = 0.3f;

        [Tooltip("Niebla baja por kilómetro, en el fondo del valle.")]
        [Range(0f, 10f)] public float mistLowDensity = 1f;

        [Tooltip("Altura del fondo del valle (m, en el mundo).")]
        public float mistBaseHeight;

        [Tooltip("Grosor de la niebla baja (m): a esa altura queda un tercio.")]
        [Range(5f, 500f)] public float mistThickness = 60f;

        [Tooltip("Metros despejados alrededor de la cámara, para jugar sin estorbo.")]
        [Range(0f, 300f)] public float mistStart = 30f;

        [Range(0f, 1f)] public float mistMaxOpacity = 0.9f;

        [Tooltip("Cuánto cubre el cielo cerca del horizonte.")]
        [Range(0f, 1f)] public float mistOverSky = 0.5f;

        [Header("Niebla dinámica: movimiento")]
        [Tooltip("0 = pareja; 1 = jirones con huecos.")]
        [Range(0f, 1f)] public float mistWisps = 0.6f;

        [Tooltip("Tamaño de los jirones (m).")]
        [Range(20f, 1000f)] public float mistWispSize = 180f;

        [Tooltip("Viento (m/s).")]
        public Vector3 mistWind = new(4f, 0f, 3f);

        [Header("Postproceso")]
        [Range(-3f, 3f)] public float exposure;
        [Range(-100f, 100f)] public float contrast = 12f;
        [Range(-100f, 100f)] public float saturation;
        [Range(-100f, 100f)] public float temperature = 8f;
        public Color colorFilter = Color.white;
        [Range(0f, 3f)] public float bloomIntensity = 0.5f;
        [Range(0f, 3f)] public float bloomThreshold = 1f;
        [Range(0f, 1f)] public float bloomScatter = 0.75f;
        public Color bloomTint = new(1f, 0.85f, 0.65f);
        [Range(0f, 1f)] public float vignette = 0.25f;

        [Header("Capas de montañas, de la más cercana a la más lejana")]
        public HorizonLayer[] layers = DefaultLayers();

        [Tooltip("Metros que la base de cada pico se hunde bajo el suelo, para que no flote si el terreno no llega.")]
        [Min(0f)] public float baseSink = 8f;

        [Header("Color de las montañas (sombreado plano horneado en los vértices)")]
        [Tooltip("Cara de frente al sol.")]
        public Color litColor = new(0.93f, 0.43f, 0.28f);

        [Tooltip("Cara de espaldas al sol.")]
        public Color shadowColor = new(0.42f, 0.16f, 0.18f);

        [Tooltip("Dirección desde la que llega la luz a las montañas (no tiene que coincidir con la luz de la escena).")]
        public Vector3 sunDirection = new(-0.4f, 0.55f, 0.75f);

        [Tooltip("Variación de brillo entre caras, para el aspecto facetado.")]
        [Range(0f, 0.3f)] public float faceJitter = 0.08f;

        [Header("Cielo (shader ANDES/SkyGradient)")]
        public Color skyTop = new(0.22f, 0.58f, 0.95f);
        public Color skyMiddle = new(0.78f, 0.56f, 0.86f);
        public Color skyHorizon = new(1f, 0.52f, 0.46f);
        public Color skyBottom = new(0.95f, 0.6f, 0.68f);

        [Tooltip("Altura del color medio, de 0 (horizonte) a 1 (cénit).")]
        [Range(0.05f, 0.95f)] public float skyMiddleHeight = 0.28f;

        public Color cloudColor = new(1f, 0.86f, 0.92f, 0.75f);

        [Tooltip("Cuánto cielo cubren las nubes alargadas.")]
        [Range(0f, 1f)] public float cloudCoverage = 0.45f;

        [Header("Niebla sencilla de Unity (lineal, un solo color)")]
        [Tooltip("Con la niebla dinámica encendida no se usa.")]
        public bool applyFog = true;

        [Tooltip("Lineal: de dónde empieza a dónde lo tapa del todo (m).")]
        public Vector2 fogRange = new(60f, 650f);

        [Tooltip("Mezcla del color de la niebla entre el horizonte (0) y el color medio del cielo (1).")]
        [Range(0f, 1f)] public float fogTowardMiddle = 0.25f;

        /// <summary>Giro de la luz direccional que pone el sol en su sitio.</summary>
        public Quaternion SunRotation => Quaternion.Euler(sunElevation, sunAzimuth + 180f, 0f);

        public Color FogColor => Color.Lerp(skyHorizon, skyMiddle, fogTowardMiddle);

        /// <summary>
        /// Las cuatro capas iniciales: colinas cercanas y quietas, y tres cordilleras cada vez más lejanas, altas,
        /// brumosas y con más paralaje.
        /// </summary>
        public static HorizonLayer[] DefaultLayers() => new[]
        {
            new HorizonLayer
            {
                name = "Colinas", distance = 180f, peaks = 60, height = new Vector2(6f, 18f), width = new Vector2(25f, 50f),
                sides = 5, shoulders = 1, parallax = 0f, haze = 0.12f, seed = 11,
            },
            new HorizonLayer
            {
                name = "Cordillera media", distance = 450f, peaks = 40, height = new Vector2(60f, 140f),
                width = new Vector2(80f, 160f), sides = 5, shoulders = 1, parallax = 0.5f, haze = 0.35f, seed = 23,
            },
            new HorizonLayer
            {
                name = "Cordillera lejana", distance = 900f, peaks = 30, height = new Vector2(150f, 320f),
                width = new Vector2(150f, 280f), sides = 6, shoulders = 2, parallax = 0.8f, haze = 0.6f, seed = 37,
            },
            new HorizonLayer
            {
                name = "Picos del horizonte", distance = 1600f, peaks = 18, height = new Vector2(300f, 600f),
                width = new Vector2(250f, 450f), sides = 6, shoulders = 2, parallax = 0.95f, haze = 0.8f, seed = 53,
            },
        };
    }
}
