using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Encounter
{
    /// <summary>
    /// Fases del encuentro (S4 · B3, issue #84; GDD 4.4): Preparación → En curso → Victoria o Derrota → Fin. Los valores
    /// no se reordenan: viajan por la red.
    /// </summary>
    public enum EncounterPhase : byte
    {
        /// <summary>El coloso duerme en Calma; despierta cuando un escalador se acerca a su cabeza.</summary>
        Preparation = 0,

        /// <summary>Desde que despierta: Despertar y Caos. Se cuentan el tiempo y las caídas.</summary>
        InProgress = 1,

        /// <summary>Los puntos débiles activos a la vez: el coloso cae (B2). Se ve el resultado unos segundos.</summary>
        Victory = 2,

        /// <summary>Todos los escaladores incapacitados a la vez (B6, cuando entre; en depuración, F8).</summary>
        Defeat = 3,

        /// <summary>Pantalla de fin con resultado, tiempo y caídas. El anfitrión reinicia desde aquí.</summary>
        End = 4,
    }

    /// <summary>
    /// Lo que el anfitrión replica del encuentro, como el coloso (ADR-017): fase, hora del servidor en que empezó y lo que
    /// se muestra al terminar. Cada máquina calcula el tiempo que lleva con la hora del servidor.
    /// </summary>
    public struct EncounterState : INetworkSerializable, IEquatable<EncounterState>
    {
        public EncounterPhase Phase;

        /// <summary>Hora del servidor en que empezó la fase.</summary>
        public double StartTime;

        /// <summary>Hora del servidor en que empezó el encuentro (paso a En curso); 0 en Preparación.</summary>
        public double BeganAt;

        /// <summary>Victoria o Derrota: el resultado, que se conserva en el Fin.</summary>
        public EncounterPhase Result;

        /// <summary>Segundos de En curso hasta el resultado.</summary>
        public float Seconds;

        /// <summary>Caídas que hirieron a alguien durante el encuentro.</summary>
        public int Falls;

        public bool Won => Result == EncounterPhase.Victory && Phase is EncounterPhase.Victory or EncounterPhase.End;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Phase);
            serializer.SerializeValue(ref StartTime);
            serializer.SerializeValue(ref BeganAt);
            serializer.SerializeValue(ref Result);
            serializer.SerializeValue(ref Seconds);
            serializer.SerializeValue(ref Falls);
        }

        public bool Equals(EncounterState o) =>
            Phase == o.Phase && StartTime.Equals(o.StartTime) && BeganAt.Equals(o.BeganAt) && Result == o.Result &&
            Seconds.Equals(o.Seconds) && Falls == o.Falls;

        public override bool Equals(object obj) => obj is EncounterState other && Equals(other);

        public override int GetHashCode() => HashCode.Combine(Phase, StartTime, BeganAt, Result, Seconds, Falls);
    }

    /// <summary>
    /// Transiciones del encuentro, puras para las pruebas EditMode (S4 · B3, issue #84). Solo las aplica el anfitrión
    /// (<see cref="EncounterDirector"/>). Cada una devuelve false y deja el estado igual si no toca desde la fase actual.
    /// </summary>
    public static class EncounterFlow
    {
        /// <summary>Estado al spawnear y tras reiniciar.</summary>
        public static EncounterState Prepare(double now) => new() { Phase = EncounterPhase.Preparation, StartTime = now };

        /// <summary>Preparación → En curso: el coloso despierta.</summary>
        public static bool TryBegin(in EncounterState s, double now, out EncounterState next)
        {
            next = s;
            if (s.Phase != EncounterPhase.Preparation) return false;
            next = new EncounterState { Phase = EncounterPhase.InProgress, StartTime = now, BeganAt = now };
            return true;
        }

        /// <summary>
        /// En curso → Victoria o Derrota a la hora exacta del resultado (<paramref name="at"/>; la victoria, la de la
        /// activación que la completó), con los segundos desde que empezó.
        /// </summary>
        public static bool TryFinish(in EncounterState s, double at, bool victory, out EncounterState next)
        {
            next = s;
            if (s.Phase != EncounterPhase.InProgress) return false;
            EncounterPhase result = victory ? EncounterPhase.Victory : EncounterPhase.Defeat;
            next = s;
            next.Phase = result;
            next.Result = result;
            next.StartTime = at;
            next.Seconds = (float)Math.Max(0.0, at - s.BeganAt);
            return true;
        }

        /// <summary>Victoria o Derrota → Fin, pasados <paramref name="resultSeconds"/> desde el resultado.</summary>
        public static bool TryEnd(in EncounterState s, double now, float resultSeconds, out EncounterState next)
        {
            next = s;
            if (s.Phase is not (EncounterPhase.Victory or EncounterPhase.Defeat)) return false;
            double at = s.StartTime + Math.Max(0f, resultSeconds);
            if (now < at) return false;
            next.Phase = EncounterPhase.End;
            next.StartTime = at;
            return true;
        }

        /// <summary>Una caída que hiere cuenta solo En curso.</summary>
        public static bool TryCountFall(in EncounterState s, out EncounterState next)
        {
            next = s;
            if (s.Phase != EncounterPhase.InProgress) return false;
            next.Falls++;
            return true;
        }

        /// <summary>Cualquier fase menos la Preparación → Preparación, con las caídas a cero.</summary>
        public static bool TryRestart(in EncounterState s, double now, out EncounterState next)
        {
            next = s;
            if (s.Phase == EncounterPhase.Preparation) return false;
            next = Prepare(now);
            return true;
        }

        /// <summary>Segundos que lleva o que duró: En curso, hasta ahora; con resultado, hasta él; en Preparación, 0.</summary>
        public static float Elapsed(in EncounterState s, double now) => s.Phase switch
        {
            EncounterPhase.InProgress => (float)Math.Max(0.0, now - s.BeganAt),
            EncounterPhase.Victory or EncounterPhase.Defeat or EncounterPhase.End => s.Seconds,
            _ => 0f,
        };

        /// <summary>Algún punto a menos de <paramref name="radius"/> metros de <paramref name="center"/>.</summary>
        public static bool AnyWithin(IReadOnlyList<Vector3> points, Vector3 center, float radius)
        {
            float r2 = radius * radius;
            foreach (Vector3 p in points)
                if ((p - center).sqrMagnitude <= r2)
                    return true;
            return false;
        }

        /// <summary>Derrota (GDD 4.4): hay escaladores y todos están incapacitados a la vez.</summary>
        public static bool AllDown(IReadOnlyList<bool> incapacitated)
        {
            if (incapacitated.Count == 0) return false;
            foreach (bool down in incapacitated)
                if (!down)
                    return false;
            return true;
        }

        /// <summary>Minutos y segundos, como en la pantalla de fin: 83,4 s → «1:23».</summary>
        public static string Clock(float seconds)
        {
            int total = Mathf.Max(0, Mathf.FloorToInt(seconds));
            return $"{total / 60}:{total % 60:00}";
        }
    }
}
