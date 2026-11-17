using System;
using UnityEngine;

namespace ANDES.Colossus
{
    /// <summary>Topes del movimiento: precedente de Shadow of the Colossus, que limita velocidad y aceleración del coloso
    /// para que quien va agarrado no se mueva de forma rara (GDC 2006, ADR-006).</summary>
    public struct MotionLimits
    {
        public float MaxLinearSpeed, MaxLinearAcceleration;   // m/s, m/s²
        public float MaxAngularSpeed, MaxAngularAcceleration; // °/s, °/s²
        public float MaxTilt;                                 // grados, cabeceo + alabeo
    }

    /// <summary>
    /// Matemática pura del movimiento determinista (S2 · S2-1, issue #54). Sin estado ni Unity Netcode: misma entrada,
    /// misma pose en todas las máquinas (ADR-002). Para un seno de amplitud A y periodo P, la velocidad máxima es 2πA/P
    /// y la aceleración máxima (2π/P)²A: los topes se cumplen alargando el periodo, sin integrar nada.
    /// </summary>
    public static class BodyMotion
    {
        const double TwoPi = 2.0 * Math.PI;

        /// <summary>Desplazamiento (mundo) y giro (relativo al de origen) en la hora <paramref name="time"/>.</summary>
        public static void Evaluate(in MotionParams p, double time, out Vector3 offset, out Quaternion rotation)
        {
            if (!p.Moving)
            {
                offset = Vector3.zero;
                rotation = Quaternion.identity;
                return;
            }

            offset = p.Axis.normalized * (p.Amplitude * Wave(time, p.Period));
            rotation = Quaternion.Euler(p.PitchAmplitude * Wave(time, p.PitchPeriod),
                p.YawAmplitude * Wave(time, p.YawPeriod), p.RollAmplitude * Wave(time, p.RollPeriod));
        }

        /// <summary>Pose con la mezcla de <see cref="MotionState"/>: antes del cambio, From; después, To; entre medias,
        /// interpolación suave (smoothstep).</summary>
        public static void Evaluate(in MotionState s, double time, out Vector3 offset, out Quaternion rotation)
        {
            double elapsed = time - s.ChangeTime;
            if (s.BlendSeconds <= 0f || elapsed >= s.BlendSeconds)
            {
                Evaluate(s.To, time, out offset, out rotation);
                return;
            }
            if (elapsed <= 0.0)
            {
                Evaluate(s.From, time, out offset, out rotation);
                return;
            }

            Evaluate(s.From, time, out Vector3 fromOffset, out Quaternion fromRotation);
            Evaluate(s.To, time, out Vector3 toOffset, out Quaternion toRotation);
            float w = Mathf.SmoothStep(0f, 1f, (float)(elapsed / s.BlendSeconds));
            offset = Vector3.Lerp(fromOffset, toOffset, w);
            rotation = Quaternion.Slerp(fromRotation, toRotation, w);
        }

        /// <summary>Aplica los topes: inclinación repartida entre cabeceo y alabeo, y periodos alargados hasta cumplir
        /// velocidad y aceleración máximas. Determinista: el anfitrión lo llama antes de publicar.</summary>
        public static MotionParams Limit(MotionParams p, in MotionLimits l)
        {
            p.Amplitude = Mathf.Max(0f, p.Amplitude);
            p.YawAmplitude = Mathf.Abs(p.YawAmplitude);
            p.PitchAmplitude = Mathf.Abs(p.PitchAmplitude);
            p.RollAmplitude = Mathf.Abs(p.RollAmplitude);

            float tilt = p.PitchAmplitude + p.RollAmplitude;
            if (tilt > l.MaxTilt && tilt > 0f)
            {
                float k = Mathf.Max(0f, l.MaxTilt) / tilt;
                p.PitchAmplitude *= k;
                p.RollAmplitude *= k;
            }

            p.Period = SafePeriod(p.Amplitude, p.Period, l.MaxLinearSpeed, l.MaxLinearAcceleration);
            p.YawPeriod = SafePeriod(p.YawAmplitude, p.YawPeriod, l.MaxAngularSpeed, l.MaxAngularAcceleration);
            p.PitchPeriod = SafePeriod(p.PitchAmplitude, p.PitchPeriod, l.MaxAngularSpeed, l.MaxAngularAcceleration);
            p.RollPeriod = SafePeriod(p.RollAmplitude, p.RollPeriod, l.MaxAngularSpeed, l.MaxAngularAcceleration);
            return p;
        }

        /// <summary>
        /// Duración de mezcla que mantiene la velocidad añadida por la mezcla dentro de los topes: smoothstep tiene una
        /// pendiente máxima de 1,5/T y la distancia entre las dos poses puede llegar a la suma de amplitudes. Así la
        /// superficie nunca pasa del doble de su velocidad máxima durante un cambio (lo que vigila MovingBody).
        /// </summary>
        public static float SafeBlendSeconds(in MotionParams from, in MotionParams to, in MotionLimits l, float minSeconds)
        {
            float linear = Amp(from.Moving, from.Amplitude) + Amp(to.Moving, to.Amplitude);
            float angular = Mathf.Max(Amp(from.Moving, from.YawAmplitude) + Amp(to.Moving, to.YawAmplitude),
                Amp(from.Moving, from.PitchAmplitude) + Amp(to.Moving, to.PitchAmplitude),
                Amp(from.Moving, from.RollAmplitude) + Amp(to.Moving, to.RollAmplitude));
            float seconds = Mathf.Max(0f, minSeconds);
            if (l.MaxLinearSpeed > 0f) seconds = Mathf.Max(seconds, 1.5f * linear / l.MaxLinearSpeed);
            if (l.MaxAngularSpeed > 0f) seconds = Mathf.Max(seconds, 1.5f * angular / l.MaxAngularSpeed);
            return seconds;
        }

        static float Amp(bool moving, float amplitude) => moving ? Mathf.Abs(amplitude) : 0f;

        /// <summary>
        /// Lo más rápido que puede ir un punto a <paramref name="reach"/> metros del origen de la superficie con los topes
        /// <paramref name="l"/>: la traslación más los tres giros a la vez (guiñada, cabeceo y alabeo), cada uno a su
        /// velocidad angular máxima. Lo usa la sonda del banco para medir los saltos (S3 · C1, issue #64).
        /// </summary>
        public static float PointSpeedCap(in MotionLimits l, float reach) =>
            l.MaxLinearSpeed + 3f * l.MaxAngularSpeed * Mathf.Deg2Rad * Mathf.Abs(reach);

        /// <summary>Velocidad máxima de un seno, en unidades de amplitud por segundo.</summary>
        public static float PeakSpeed(float amplitude, float period) =>
            period > 0f ? (float)(TwoPi * amplitude / period) : 0f;

        /// <summary>Aceleración máxima de un seno, en unidades de amplitud por segundo al cuadrado.</summary>
        public static float PeakAcceleration(float amplitude, float period) =>
            period > 0f ? (float)(TwoPi * TwoPi * amplitude / (period * period)) : 0f;

        /// <summary>Periodo mínimo (sin bajar de <paramref name="period"/> ni de 1 s) para que un seno de amplitud
        /// <paramref name="amplitude"/> no pase de la velocidad ni de la aceleración máximas. Lo usa también la pose del
        /// coloso (<see cref="ColossusPose.Limit"/>).</summary>
        public static float SafePeriod(float amplitude, float period, float maxSpeed, float maxAcceleration)
        {
            if (amplitude <= 0f) return Mathf.Max(period, 1f);
            float minBySpeed = maxSpeed > 0f ? (float)(TwoPi * amplitude / maxSpeed) : 0f;
            float minByAcceleration = maxAcceleration > 0f ? (float)(TwoPi * Math.Sqrt(amplitude / maxAcceleration)) : 0f;
            // Un pelo por encima del mínimo: el redondeo de float no debe dejar el pico justo por encima del tope.
            return Mathf.Max(period, 1f, Mathf.Max(minBySpeed, minByAcceleration) * 1.0001f);
        }

        // El módulo en double antes de pasar a float: la hora del servidor crece y en float perdería precisión.
        static float Wave(double time, float period) =>
            period > 0f ? (float)Math.Sin(TwoPi * (time % period / period)) : 0f;
    }
}
