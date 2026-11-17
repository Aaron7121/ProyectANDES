namespace ANDES.Colossus
{
    /// <summary>
    /// Huesos del coloso greybox (S3 · B1, issue #67; ADR-017). El valor numérico es el id estable del hueso: indexa
    /// <see cref="ColossusBody"/> y la pose de <see cref="ColossusPose"/>, y el nombre es el del GameObject del prefab.
    /// No se cambia el orden ni se reutiliza un valor: el modelo final (AR2.2) debe llevar los mismos huesos y nombres.
    /// En red no viaja: un escalador agarrado se identifica por el <c>Climbable</c> de su hueso (ADR-006, decisión 2).
    /// </summary>
    public enum ColossusBone : byte
    {
        Pelvis = 0,
        Spine = 1,
        Chest = 2,
        Neck = 3,
        Head = 4,
        FrontLeftUpper = 5,
        FrontLeftLower = 6,
        FrontRightUpper = 7,
        FrontRightLower = 8,
        HindLeftUpper = 9,
        HindLeftLower = 10,
        HindRightUpper = 11,
        HindRightLower = 12,
    }

    /// <summary>Las cuatro patas, en el orden de <see cref="ColossusBone"/>.</summary>
    public enum ColossusLeg : byte
    {
        FrontLeft = 0,
        FrontRight = 1,
        HindLeft = 2,
        HindRight = 3,
    }

    /// <summary>Jerarquía del esqueleto: quién cuelga de quién. Los padres van siempre antes que sus hijos.</summary>
    public static class ColossusSkeleton
    {
        public const int Count = 13;
        public const int LegCount = 4;

        // Padre de cada hueso; -1 = la raíz del coloso. Las patas delanteras cuelgan del pecho y las traseras de la pelvis.
        static readonly sbyte[] parents = { -1, 0, 1, 2, 3, 2, 5, 2, 7, 0, 9, 0, 11 };

        /// <summary>Padre del hueso, o -1 si cuelga directamente de la raíz.</summary>
        public static int Parent(ColossusBone bone) => parents[(int)bone];

        /// <summary>Muslo (o brazo) de la pata.</summary>
        public static ColossusBone Upper(ColossusLeg leg) => (ColossusBone)(5 + 2 * (int)leg);

        /// <summary>Pierna (o antebrazo) de la pata, hija de <see cref="Upper"/>.</summary>
        public static ColossusBone Lower(ColossusLeg leg) => (ColossusBone)(6 + 2 * (int)leg);
    }
}
