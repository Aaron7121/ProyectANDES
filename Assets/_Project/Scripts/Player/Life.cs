using System;

namespace ANDES.Player
{
    /// <summary>
    /// Vida del escalador (S1 · B7, issue #46; GDD 4.7, versión 0.9): una barra aparte del aliento, como en Shadow of
    /// the Colossus. Las heridas la restan y no se cura sola (fogata y anclas, cuando existan). Con la vida en cero el
    /// escalador queda <see cref="IsDown"/>. Clase C# pura: la lleva el anfitrión (<see cref="ClimberLife"/>) y la
    /// prueban las EditMode.
    /// </summary>
    public sealed class Life
    {
        public Life(float max)
        {
            Max = Math.Max(max, 1f);
            Current = Max;
        }

        /// <summary>Vida máxima.</summary>
        public float Max { get; private set; }

        /// <summary>Vida actual, entre 0 y <see cref="Max"/>.</summary>
        public float Current { get; private set; }

        /// <summary>Vida entre 0 y 1.</summary>
        public float Normalized => Current / Max;

        /// <summary>True con la vida en cero.</summary>
        public bool IsDown => Current <= 0f;

        /// <summary>Resta vida. Devuelve lo que se restó de verdad (no baja de cero).</summary>
        public float TakeDamage(float amount)
        {
            if (amount <= 0f) return 0f;
            float applied = Math.Min(amount, Current);
            Current -= applied;
            return applied;
        }

        /// <summary>Suma vida sin pasar del máximo.</summary>
        public void Heal(float amount)
        {
            if (amount > 0f) Current = Math.Min(Current + amount, Max);
        }

        /// <summary>Vida llena.</summary>
        public void Refill() => Current = Max;

        /// <summary>Cambia el máximo (si cambia el ajuste en juego) conservando la fracción de vida.</summary>
        public void SetMax(float max)
        {
            float fraction = Normalized;
            Max = Math.Max(max, 1f);
            Current = Max * fraction;
        }
    }

    /// <summary>Daño por caída según la altura (GDD 4.7 y 4.6).</summary>
    public static class FallDamage
    {
        /// <summary>
        /// Nada hasta <paramref name="safeHeight"/>; desde ahí crece en línea recta hasta <paramref name="maxDamage"/> a
        /// <paramref name="maxDamageHeight"/>, y no pasa de ahí.
        /// </summary>
        public static float For(float height, float safeHeight, float maxDamageHeight, float maxDamage)
        {
            if (height <= safeHeight || maxDamage <= 0f) return 0f;
            if (maxDamageHeight <= safeHeight) return maxDamage;
            float t = (height - safeHeight) / (maxDamageHeight - safeHeight);
            return maxDamage * Math.Min(t, 1f);
        }
    }
}
