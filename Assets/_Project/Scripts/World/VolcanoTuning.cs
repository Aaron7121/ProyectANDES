using UnityEngine;

namespace ANDES.World
{
    [CreateAssetMenu(fileName = "VolcanoTuning", menuName = "ANDES/Mundo/Volcano Tuning")]
    public class VolcanoTuning : ScriptableObject
    {
        [Header("Luz del sol")]
        public Color sunColor = new Color(1f, 0.62f, 0.42f, 1f);
        [Min(0f)] public float sunIntensity = 1.1f;
        public Vector3 sunEuler = new Vector3(38f, -32f, 0f);

        [Header("Post-proceso (URP Volume)")]
        [Min(0f)] public float bloomIntensity = 0.9f;
        [Range(0f, 2f)] public float bloomThreshold = 0.85f;
        [Range(0f, 1f)] public float bloomScatter = 0.65f;
        public Color colorFilter = new Color(1f, 0.94f, 0.9f, 1f);
        [Range(-4f, 4f)] public float postExposure = 0.15f;
        [Range(-100f, 100f)] public float contrast = 18f;
        [Range(-100f, 100f)] public float saturation = 8f;
        [Range(0f, 1f)] public float vignetteIntensity = 0.32f;
        [Range(0.01f, 1f)] public float vignetteSmoothness = 0.45f;
        public Color vignetteColor = new Color(0.05f, 0.02f, 0.02f, 1f);
        public bool useAcesTonemapping = true;

        [Header("Partículas")]
        [Range(0, 2000)] public int emberRate = 140;
        [Range(0, 4000)] public int ashRate = 320;
        [Min(0.1f)] public float vfxRadius = 22f;
        public Vector3 wind = new Vector3(1.6f, 0f, 0.6f);
        public Color emberColor = new Color(1f, 0.58f, 0.2f, 1f);
        public Color ashColor = new Color(0.55f, 0.52f, 0.5f, 1f);

        [Header("Materiales procedurales")]
        [Min(8)] public int textureSize = 256;
        public int rockSeed = 7;
        public int lavaSeed = 19;
        public Color rockDark = new Color(0.16f, 0.13f, 0.12f, 1f);
        public Color rockLight = new Color(0.42f, 0.34f, 0.3f, 1f);
        [Range(0f, 1f)] public float rockSmoothness = 0.08f;
        public Color lavaDark = new Color(0.12f, 0.04f, 0.03f, 1f);
        public Color lavaBaseColor = new Color(0.18f, 0.05f, 0.03f, 1f);
        [ColorUsage(true, true)] public Color lavaHot = new Color(1f, 0.55f, 0.18f, 1f);
        [Min(0f)] public float lavaEmission = 2.4f;
        [Range(0f, 1f)] public float lavaCoverage = 0.45f;
        [Range(0f, 1f)] public float lavaSmoothness = 0.3f;
    }
}
