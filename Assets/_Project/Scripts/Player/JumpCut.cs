using System;

namespace ANDES.Player
{
    /// <summary>
    /// Salto variable desde el suelo (Evaluación Sumativa I, ADR-024): matemática pura, sin Unity, para probarla en
    /// EditMode. El salto sale siempre con la velocidad del salto completo (<see cref="MovementTuning.jumpHeight"/>);
    /// si se suelta saltar mientras sube, la subida que queda se recorta a la velocidad que alcanza
    /// <see cref="MovementTuning.minJumpHeight"/> desde el suelo. Así un toque da exactamente el salto mínimo, mantener da
    /// el completo y soltar a mitad da una altura intermedia. Es el recorte de velocidad de Celeste y de los
    /// plataformeros de Nintendo; se eligió frente a multiplicar la gravedad al soltar porque la altura mínima se ajusta en
    /// metros y no depende del frame.
    /// </summary>
    public static class JumpCut
    {
        /// <summary>Velocidad vertical que sube <paramref name="height"/> metros con esa gravedad (positiva).</summary>
        public static float RiseSpeed(float height, float gravity) =>
            height <= 0f || gravity <= 0f ? 0f : (float)Math.Sqrt(2.0 * gravity * height);

        /// <summary>
        /// Subida que queda tras soltar saltar: la menor entre la actual y la del salto mínimo. Bajando o parado no cambia
        /// nada. Con <paramref name="minHeight"/> igual o mayor que el salto completo nunca recorta.
        /// </summary>
        public static float Cut(float rise, float minHeight, float gravity) =>
            rise <= 0f ? rise : Math.Min(rise, RiseSpeed(minHeight, gravity));

        /// <summary>
        /// Altura máxima, desde donde saltó, si se suelta saltar a los <paramref name="releaseAfter"/> segundos del salto
        /// (infinito = mantenido hasta arriba). Caída libre exacta, sin pasos de frame: sirve para las pruebas y para
        /// elegir los valores del asset.
        /// </summary>
        public static float ApexHeight(float jumpHeight, float minHeight, float gravity, float releaseAfter)
        {
            float v0 = RiseSpeed(jumpHeight, gravity);
            if (gravity <= 0f) return 0f;
            float t = Math.Max(0f, Math.Min(releaseAfter, v0 / gravity));
            float v = v0 - gravity * t;                          // subida al soltar
            float h = v0 * t - 0.5f * gravity * t * t;           // altura al soltar
            float cut = Cut(v, minHeight, gravity);
            return h + cut * cut / (2f * gravity);
        }
    }
}
