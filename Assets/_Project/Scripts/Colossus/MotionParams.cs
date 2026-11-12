using System;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Colossus
{
    /// <summary>
    /// Parámetros de un movimiento oscilante determinista (S2 · S2-1, issue #54; ADR-002): traslación a lo largo de un eje
    /// y tres giros (cabeceo, guiñada y alabeo), cada uno un seno con su amplitud y su periodo. Es lo único que el
    /// anfitrión publica: cada máquina calcula la pose a partir del tiempo del servidor, sin replicar transforms.
    /// Ya llegan limitados por <see cref="BodyMotion.Limit"/>.
    /// </summary>
    public struct MotionParams : INetworkSerializable, IEquatable<MotionParams>
    {
        /// <summary>Apagado, la pose es la de origen (corrida de control con la plataforma quieta).</summary>
        public bool Moving;

        /// <summary>Dirección de la traslación, en espacio de mundo.</summary>
        public Vector3 Axis;

        /// <summary>Distancia máxima al origen, en metros, y segundos de una ida y vuelta.</summary>
        public float Amplitude, Period;

        /// <summary>Amplitudes en grados y periodos en segundos de cada giro, en el espacio local de origen.</summary>
        public float YawAmplitude, YawPeriod, PitchAmplitude, PitchPeriod, RollAmplitude, RollPeriod;

        public static MotionParams Still => new() { Moving = false };

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            serializer.SerializeValue(ref Moving);
            serializer.SerializeValue(ref Axis);
            serializer.SerializeValue(ref Amplitude);
            serializer.SerializeValue(ref Period);
            serializer.SerializeValue(ref YawAmplitude);
            serializer.SerializeValue(ref YawPeriod);
            serializer.SerializeValue(ref PitchAmplitude);
            serializer.SerializeValue(ref PitchPeriod);
            serializer.SerializeValue(ref RollAmplitude);
            serializer.SerializeValue(ref RollPeriod);
        }

        public bool Equals(MotionParams o) =>
            Moving == o.Moving && Axis == o.Axis && Amplitude == o.Amplitude && Period == o.Period &&
            YawAmplitude == o.YawAmplitude && YawPeriod == o.YawPeriod && PitchAmplitude == o.PitchAmplitude &&
            PitchPeriod == o.PitchPeriod && RollAmplitude == o.RollAmplitude && RollPeriod == o.RollPeriod;

        public override bool Equals(object obj) => obj is MotionParams o && Equals(o);

        public override int GetHashCode() => HashCode.Combine(Moving, Axis, Amplitude, Period,
            HashCode.Combine(YawAmplitude, YawPeriod, PitchAmplitude, PitchPeriod, RollAmplitude, RollPeriod));
    }

    /// <summary>
    /// Lo que replica <see cref="MovingBody"/>: el movimiento anterior, el nuevo y cuándo empieza la mezcla entre ambos.
    /// Cambiar parámetros durante el Play mezcla las dos poses en vez de saltar de fase (el fallo visto en el spike C3).
    /// </summary>
    public struct MotionState : INetworkSerializable, IEquatable<MotionState>
    {
        public MotionParams From, To;

        /// <summary>Hora del servidor en que empieza la mezcla de <see cref="From"/> a <see cref="To"/>.</summary>
        public double ChangeTime;

        /// <summary>Segundos que dura la mezcla.</summary>
        public float BlendSeconds;

        /// <summary>Hay una mezcla en curso en <paramref name="time"/>: un cambio nuevo debe esperar.</summary>
        public bool IsBlending(double time) => time < ChangeTime + BlendSeconds;

        public void NetworkSerialize<T>(BufferSerializer<T> serializer) where T : IReaderWriter
        {
            From.NetworkSerialize(serializer);
            To.NetworkSerialize(serializer);
            serializer.SerializeValue(ref ChangeTime);
            serializer.SerializeValue(ref BlendSeconds);
        }

        public bool Equals(MotionState o) =>
            From.Equals(o.From) && To.Equals(o.To) && ChangeTime.Equals(o.ChangeTime) && BlendSeconds == o.BlendSeconds;

        public override bool Equals(object obj) => obj is MotionState o && Equals(o);
        public override int GetHashCode() => HashCode.Combine(From, To, ChangeTime, BlendSeconds);
    }
}
