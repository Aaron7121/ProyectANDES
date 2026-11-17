namespace ANDES.Bench
{
    /// <summary>
    /// Criterio del hito Prueba de concepto técnica del S2 (aceptado por Joel el 12 nov 2026; issues #55 y #57) y los
    /// márgenes con que se mide. Son constantes y no un ScriptableObject a propósito: cambiarlas cambia lo que significa
    /// pasar el hito, así que solo se tocan con una decisión registrada en el TDD.
    /// </summary>
    public static class BenchCriteria
    {
        /// <summary>
        /// Tirón: un frame en que el compañero, en el espacio de su base, se mueve más de este factor por lo que el dueño
        /// puede moverse en ese estado.
        /// </summary>
        public const float JerkFactor = 2f;

        /// <summary>Margen absoluto por frame, en metros, para no contar el ruido de coma flotante como tirón.</summary>
        public const float JerkToleranceMeters = 0.001f;

        /// <summary>El hito pasa con como mucho este número de tirones de red por minuto y compañero.</summary>
        public const float MaxNetworkJerksPerMinute = 1f;

        /// <summary>El hito pasa con como mucho este número de agarres perdidos por red en toda la corrida.</summary>
        public const int MaxNetworkGripLosses = 0;

        /// <summary>
        /// Observador: un compañero agarrado cuya superficie no se encuentra en esta máquina durante más de estos segundos
        /// se ve congelado o despegado, y cuenta como agarre perdido por red (decidido por Joel el 12 nov 2026).
        /// </summary>
        public const float UnresolvedBaseSeconds = 0.2f;

        /// <summary>
        /// Dueño: perder el agarre en un cliente cuenta como causa red si la superficie saltó (hora del servidor corregida)
        /// en estos segundos anteriores.
        /// </summary>
        public const float SurfaceJumpWindowSeconds = 0.5f;

        /// <summary>
        /// Un frame es un atasco de esta máquina (causa «otra», no red) si dura más de estos segundos y más de
        /// <see cref="StallFactor"/> veces el frame típico.
        /// </summary>
        public const float StallSeconds = 0.1f;

        /// <summary>Ver <see cref="StallSeconds"/>.</summary>
        public const float StallFactor = 3f;

        /// <summary>
        /// Al buscar si el salto ya venía en los datos del dueño (causa «transición del dueño»), se mira también este
        /// tramo antes de lo que se mostró: un tick a 30 Hz, lo que tarda el interpolador en reflejar un cambio.
        /// </summary>
        public const double OwnerSnapMarginSeconds = 1.0 / 30.0;

        /// <summary>
        /// Margen absoluto por frame, en metros, para no contar como salto de la superficie el ruido de una pieza que va
        /// justo en su tope (S3 · C1, issue #64; el mismo centímetro que usaba MovingBody en el S2).
        /// </summary>
        public const float SurfaceJumpToleranceMeters = 0.01f;

        /// <summary>
        /// Margen absoluto por frame, en segundos, para no contar como salto de la hora el redondeo del reloj (S3 · C1,
        /// issue #64).
        /// </summary>
        public const double ClockToleranceSeconds = 0.001;
    }
}
