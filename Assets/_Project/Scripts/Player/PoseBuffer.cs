using System;
using System.Collections.Generic;
using UnityEngine;

namespace ANDES.Player
{
    /// <summary>Una pose del dueño en el espacio de su base, con la hora del servidor en que la produjo.</summary>
    public struct PoseSample
    {
        public double Time;
        public Vector3 Position;
        public Quaternion Rotation;

        public PoseSample(double time, Vector3 position, Quaternion rotation)
        {
            Time = time;
            Position = position;
            Rotation = rotation;
        }
    }

    /// <summary>
    /// Búfer de interpolación de un compañero (S2-4, issue #56): las poses que envió su dueño, ordenadas por la hora en que
    /// las produjo (no por la de llegada), en el espacio de una sola base. Sustituye a los interpoladores de NGO, que con
    /// el búfer vacío congelaban la copia y luego la hacían saltar (línea base del 12 nov 2026, comentario en #56).
    /// Precedente: la <i>snapshot interpolation</i> de Glenn Fiedler y el <c>cl_interp</c> de Source.
    /// </summary>
    public sealed class PoseBuffer
    {
        const float SamePositionSqr = 1e-10f;
        const float SameRotationDegrees = 0.01f;

        readonly List<PoseSample> samples;
        readonly int capacity;

        public PoseBuffer(int capacity = 64)
        {
            this.capacity = Mathf.Max(4, capacity);
            samples = new List<PoseSample>(this.capacity);
        }

        public int Count => samples.Count;

        /// <summary>Hora de la muestra más nueva; <see cref="double.NegativeInfinity"/> si está vacío.</summary>
        public double NewestTime => samples.Count > 0 ? samples[^1].Time : double.NegativeInfinity;

        public PoseSample this[int index] => samples[index];

        public void Clear() => samples.Clear();

        /// <summary>
        /// Añade una muestra. Las que no son más nuevas que la última se ignoran. El dueño no envía mientras está quieto: si
        /// entre la última y esta pasa más de <paramref name="idleGap"/>, antes mete una muestra con la pose anterior un
        /// <paramref name="sendInterval"/> antes de la nueva. Así la copia sigue quieta hasta ahí y recorre el tramo en un
        /// envío, en vez de arrastrarse durante todo el hueco.
        /// </summary>
        public bool Add(in PoseSample sample, double sendInterval, double idleGap)
        {
            if (samples.Count > 0)
            {
                PoseSample last = samples[^1];
                if (sample.Time <= last.Time) return false;
                double holdAt = sample.Time - sendInterval;
                if (sample.Time - last.Time > idleGap && holdAt > last.Time)
                    samples.Add(new PoseSample(holdAt, last.Position, last.Rotation));
            }
            samples.Add(sample);
            while (samples.Count > capacity) samples.RemoveAt(0);
            return true;
        }

        /// <summary>Pose en <paramref name="time"/>: interpolada entre las dos muestras que la rodean; antes de la primera,
        /// la primera; después de la última, la última (se espera, no se inventa).</summary>
        public void Sample(double time, out Vector3 position, out Quaternion rotation)
        {
            if (samples.Count == 0)
            {
                position = Vector3.zero;
                rotation = Quaternion.identity;
                return;
            }
            if (time <= samples[0].Time)
            {
                position = samples[0].Position;
                rotation = samples[0].Rotation;
                return;
            }
            for (int i = 0; i < samples.Count - 1; i++)
            {
                PoseSample a = samples[i], b = samples[i + 1];
                if (time >= b.Time) continue;
                float t = (float)((time - a.Time) / (b.Time - a.Time));
                position = Vector3.LerpUnclamped(a.Position, b.Position, t);
                rotation = Quaternion.SlerpUnclamped(a.Rotation, b.Rotation, t);
                return;
            }
            position = samples[^1].Position;
            rotation = samples[^1].Rotation;
        }

        /// <summary>
        /// Si <paramref name="time"/> cae en un tramo en que el dueño no se movió, lo adelanta hasta el final del tramo (sin
        /// pasar de <paramref name="limit"/>): no se ve, y evita que la copia arranque tarde tras un rato quieta.
        /// </summary>
        public double SkipStill(double time, double limit)
        {
            for (int i = 0; i < samples.Count - 1; i++)
            {
                PoseSample a = samples[i], b = samples[i + 1];
                if (time >= b.Time) continue;
                if (time < a.Time || !SamePose(a, b)) break;
                time = Math.Min(b.Time, limit);
                if (time < b.Time) break;
            }
            return time;
        }

        /// <summary>Quita las muestras que ya no hacen falta para interpolar en <paramref name="time"/> o después.</summary>
        public void DropBefore(double time)
        {
            while (samples.Count > 2 && samples[1].Time <= time) samples.RemoveAt(0);
        }

        /// <summary>Pasa todas las muestras a otro espacio (cambio de base: de la anterior a la nueva).</summary>
        public void Convert(Func<PoseSample, PoseSample> convert)
        {
            for (int i = 0; i < samples.Count; i++) samples[i] = convert(samples[i]);
        }

        static bool SamePose(in PoseSample a, in PoseSample b) =>
            (a.Position - b.Position).sqrMagnitude < SamePositionSqr &&
            Quaternion.Angle(a.Rotation, b.Rotation) < SameRotationDegrees;
    }

    /// <summary>Ritmo al que el reloj de reproducción alcanza a su objetivo (de <see cref="ReplicationTuning"/>).</summary>
    public struct PlaybackRates
    {
        /// <summary>Velocidad máxima al ir por detrás: por debajo de 2 no produce tirones (criterio del hito).</summary>
        public float MaxRate;

        /// <summary>Velocidad mínima al ir por delante.</summary>
        public float MinRate;

        /// <summary>Segundos en que se corrige el error de tiempo.</summary>
        public float CatchUpSeconds;

        /// <summary>Más atrás que esto, el reloj salta al objetivo (tras un atasco largo).</summary>
        public float MaxBehindSeconds;
    }

    /// <summary>
    /// Hora del servidor que se muestra de un compañero (S2-4, issue #56). Avanza con el tiempo real hacia su objetivo
    /// («ahora» menos el retraso), un poco más rápido si va por detrás y un poco más lento si va por delante, y nunca pasa
    /// de la muestra más nueva recibida: si falta un envío, la copia espera donde está en vez de quedarse sin datos y
    /// luego saltar.
    /// </summary>
    public sealed class PlaybackClock
    {
        public double Time { get; private set; }
        public bool Running { get; private set; }

        public void Reset(double time)
        {
            Time = time;
            Running = true;
        }

        public void Stop() => Running = false;

        /// <summary>Lleva el reloj a <paramref name="time"/> si es más adelante (saltar un tramo quieto).</summary>
        public void SkipTo(double time)
        {
            if (time > Time) Time = time;
        }

        public double Advance(double dt, double target, double newest, in PlaybackRates rates)
        {
            if (!Running) Reset(Math.Min(target, newest));
            // Demasiado atrás (atasco largo): salta, pero tampoco más allá de lo recibido.
            double floor = Math.Min(target - rates.MaxBehindSeconds, newest);
            if (Time < floor) Time = floor;

            double rate = 1.0 + (target - Time) / Math.Max(1e-3, rates.CatchUpSeconds);
            rate = Math.Clamp(rate, rates.MinRate, rates.MaxRate);
            double next = Time + Math.Max(0.0, dt) * rate;
            Time = Math.Max(Time, Math.Min(next, newest)); // ni más allá de lo recibido ni hacia atrás
            return Time;
        }
    }

    /// <summary>Retraso medido entre que el dueño produce una pose y llega aquí: media móvil exponencial.</summary>
    public sealed class LagEstimator
    {
        public double Seconds { get; private set; } = -1.0;
        public bool HasValue => Seconds >= 0.0;

        public void Observe(double lag, float smoothing)
        {
            lag = Math.Max(0.0, lag);
            Seconds = HasValue ? Seconds + (lag - Seconds) * Mathf.Clamp01(smoothing) : lag;
        }
    }
}
