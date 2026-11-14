using System;
using ANDES.Player;
using UnityEngine;

namespace ANDES.Bench
{
    /// <summary>Por qué se movió de golpe un escalador en un frame (S2-2, issue #55).</summary>
    public enum JerkCause
    {
        /// <summary>No fue un tirón.</summary>
        None,

        /// <summary>Copia de un compañero cuyo dueño se movió suave: lo produjo la red o la interpolación. Es lo que
        /// mide el hito.</summary>
        Network,

        /// <summary>Copia de un compañero cuyo dueño ya dio ese salto (agarrarse, doblar una esquina). Lo resuelve la capa
        /// visual (ADR-009), no la red.</summary>
        Owner,

        /// <summary>Copia de un compañero en un frame en que esta máquina se atascó.</summary>
        Other,

        /// <summary>El escalador propio, en su máquina. Informativo: es la misma causa que <see cref="Owner"/>.</summary>
        Own,
    }

    /// <summary>Lo que se sabe de una copia de un escalador en un frame.</summary>
    public struct FrameSample
    {
        /// <summary>Metros recorridos en el espacio de la base desde el frame anterior.</summary>
        public float Displacement;

        /// <summary>Segundos del frame.</summary>
        public float Dt;

        /// <summary>Lo más rápido que puede ir el dueño en ese estado, en m/s (<see cref="SpeedLimits"/>).</summary>
        public float SpeedLimit;

        /// <summary>Copia de un compañero (true) o el escalador propio (false).</summary>
        public bool Remote;

        /// <summary>Velocidad máxima que mostraban los datos del dueño en lo que se mostró este frame, en m/s.</summary>
        public float SourceSpeed;

        /// <summary>Esta máquina se atascó en este frame (<see cref="JerkMeter.IsStall"/>).</summary>
        public bool Stall;
    }

    /// <summary>
    /// Aplica el criterio del hito a un frame (S2-2, issue #55). Clase pura: no sabe de red ni de escenas.
    /// </summary>
    public static class JerkMeter
    {
        /// <summary>Metros por encima de los cuales un frame de <paramref name="dt"/> segundos es un tirón.</summary>
        public static float Threshold(float speedLimit, float dt) =>
            BenchCriteria.JerkFactor * speedLimit * dt + BenchCriteria.JerkToleranceMeters;

        public static bool IsJerk(in FrameSample s) => s.Dt > 0f && s.Displacement > Threshold(s.SpeedLimit, s.Dt);

        public static JerkCause Classify(in FrameSample s)
        {
            if (!IsJerk(s)) return JerkCause.None;
            if (!s.Remote) return JerkCause.Own;
            if (s.SourceSpeed > BenchCriteria.JerkFactor * s.SpeedLimit) return JerkCause.Owner;
            return s.Stall ? JerkCause.Other : JerkCause.Network;
        }

        /// <summary>El frame duró mucho más de lo normal en esta máquina.</summary>
        public static bool IsStall(float dt, float typicalDt) =>
            dt > Math.Max(BenchCriteria.StallSeconds, BenchCriteria.StallFactor * typicalDt);
    }
}
