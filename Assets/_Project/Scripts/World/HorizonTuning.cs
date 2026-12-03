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

        [Header("Niebla de la escena (perspectiva atmosférica de lo cercano)")]
        public bool applyFog = true;

        [Tooltip("Lineal: de dónde empieza a dónde lo tapa del todo (m).")]
        public Vector2 fogRange = new(60f, 650f);

        [Tooltip("Mezcla del color de la niebla entre el horizonte (0) y el color medio del cielo (1).")]
        [Range(0f, 1f)] public float fogTowardMiddle = 0.25f;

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
