using System;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Colossus
{
    public enum HuntAction : byte { None, Alert, Turn, Walk, Attack, Wait }

    // Cada tramo describe la raíz lógica local y la distancia acumulada del clip. Se conservan dos
    // tramos para programar el siguiente mientras todavía se reproduce el actual (también al entrar tarde).
    public struct HuntSegment : INetworkSerializable, IEquatable<HuntSegment>
    {
        public uint Sequence;
        public HuntAction Action;
        public int AttackIndex;
        public int Stomp; // apoyo dirigido, índice + 1. Cero si todos los pasos son normales
        public int StompCycle;
        public bool Massive;
        public float EchoDelay; // Cero si el golpe solo lanza una onda.
        public double Start;
        public float Seconds;
        public Vector3 From, To;
        public float Heading, Turn, WalkStart, Travel;
        public Vector2 LookFrom, LookTo;
        public double End => Start + Seconds;
        public float EndHeading => Heading + Turn;
        public float EndWalk => WalkStart + Travel;
        public float Fraction(double now) => Seconds > 0 ? Mathf.Clamp01((float)((now - Start) / Seconds)) : 0;
        public Vector3 Position(double now) => Vector3.Lerp(From, To, Fraction(now));
        public float Yaw(double now) => Heading + Turn * Mathf.SmoothStep(0, 1, Fraction(now));
        public float WalkAt(double now) => WalkStart + Travel * Fraction(now);
        public Vector2 Look(double now, float seconds) =>
            Vector2.Lerp(LookFrom, LookTo, Mathf.SmoothStep(0, 1,
                (float)(now - Start) / Mathf.Max(0.01f, Mathf.Min(Seconds, seconds))));

        public Vector3 Contact(in FootContact foot, double at, float size)
        {
            var local = new Vector3(foot.center.x, 0, foot.center.y);
            return Position(at) + Quaternion.Euler(0, Yaw(at), 0) * (local * size);
        }

        // Intervalo abierto al empezar y cerrado al acabar. Un contacto en la unión pertenece al primero.
        public bool TryStep(float phase, float stride, int offset, out double at)
        {
            at = 0;
            if (Travel <= 0 || stride <= 0) return false;
            double first = Math.Floor((double)WalkStart / stride - phase) + 1 + phase;
            double distance = (first + offset) * stride;
            if (distance > EndWalk) return false;
            at = Start + Seconds * ((distance - WalkStart) / Travel);
            return true;
        }

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref Sequence);
            s.SerializeValue(ref Action);
            s.SerializeValue(ref AttackIndex);
            s.SerializeValue(ref Stomp);
            s.SerializeValue(ref StompCycle);
            s.SerializeValue(ref Massive);
            s.SerializeValue(ref EchoDelay);
            s.SerializeValue(ref Start);
            s.SerializeValue(ref Seconds);
            s.SerializeValue(ref From);
            s.SerializeValue(ref To);
            s.SerializeValue(ref Heading);
            s.SerializeValue(ref Turn);
            s.SerializeValue(ref WalkStart);
            s.SerializeValue(ref Travel);
            s.SerializeValue(ref LookFrom);
            s.SerializeValue(ref LookTo);
        }

        // Los tramos publicados son inmutables. Una secuencia nueva siempre implica una escritura.
        public bool Equals(HuntSegment other) => Sequence == other.Sequence && Start == other.Start;
    }
}
