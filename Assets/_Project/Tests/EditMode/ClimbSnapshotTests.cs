using ANDES.Player;
using NUnit.Framework;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>
    /// C2 (issue #32): lo que viaja por la red del escalador (ADR-006, decisión 3) y cómo lo aplica quien lo observa.
    /// </summary>
    public class ClimbSnapshotTests
    {
        const float Tolerance = 1e-4f;

        // Una referencia a un NetworkBehaviour concreto sin spawnear nada: se lee de bytes en el mismo orden en que
        // NGO la serializa (id del NetworkObject y luego id del NetworkBehaviour).
        static NetworkBehaviourReference Ref(ulong networkObjectId, ushort behaviourId = 0)
        {
            using var writer = new FastBufferWriter(16, Allocator.Temp);
            writer.WriteValueSafe(networkObjectId);
            writer.WriteValueSafe(behaviourId);
            using var reader = new FastBufferReader(writer, Allocator.Temp);
            reader.ReadNetworkSerializable(out NetworkBehaviourReference reference);
            return reference;
        }

        static ClimbSnapshot Snapshot(NetworkBehaviourReference baseRef, byte teleport = 1, double time = 10.0) => new()
        {
            Base = baseRef,
            Position = new Vector3(1f, 2f, 3f),
            Rotation = Quaternion.Euler(0f, 90f, 0f),
            State = ClimberState.Climb,
            TeleportCount = teleport,
            Time = time,
        };

        // Qué hacer con un snapshot nuevo

        [Test]
        public void SinEscribir_SeIgnora() =>
            Assert.AreEqual(SnapshotChange.Ignore, ClimbSnapshot.Compare(Snapshot(Ref(5)), default));

        [Test]
        public void PrimerSnapshot_Salta() =>
            Assert.AreEqual(SnapshotChange.Teleport, ClimbSnapshot.Compare(default, Snapshot(Ref(5))));

        [Test]
        public void MismaBase_Interpola() =>
            Assert.AreEqual(SnapshotChange.Continue,
                            ClimbSnapshot.Compare(Snapshot(Ref(5), time: 10.0), Snapshot(Ref(5), time: 10.02)));

        [Test]
        public void OtraSuperficie_CambiaDeBaseSinSalto() =>
            Assert.AreEqual(SnapshotChange.Rebase, ClimbSnapshot.Compare(Snapshot(Ref(5)), Snapshot(Ref(6))));

        [Test]
        public void OtroComponenteDelMismoObjeto_CambiaDeBase() =>
            Assert.AreEqual(SnapshotChange.Rebase, ClimbSnapshot.Compare(Snapshot(Ref(5, 0)), Snapshot(Ref(5, 1))));

        [Test]
        public void SoltarseAlMundo_CambiaDeBaseSinSalto() =>
            Assert.AreEqual(SnapshotChange.Rebase,
                            ClimbSnapshot.Compare(Snapshot(Ref(5)), Snapshot(ClimbSnapshot.WorldBase)));

        [Test]
        public void Teletransporte_Salta() =>
            Assert.AreEqual(SnapshotChange.Teleport,
                            ClimbSnapshot.Compare(Snapshot(Ref(5), teleport: 1), Snapshot(Ref(5), teleport: 2)));

        [Test]
        public void TeletransporteYOtraBase_GanaElSalto() =>
            Assert.AreEqual(SnapshotChange.Teleport,
                            ClimbSnapshot.Compare(Snapshot(Ref(5), teleport: 1), Snapshot(Ref(6), teleport: 2)));

        [Test]
        public void LaBaseMundo_NoEsElValorPorDefecto()
        {
            // default(NetworkBehaviourReference) apunta al id 0; el mundo es la referencia nula.
            Assert.AreNotEqual(default(NetworkBehaviourReference), ClimbSnapshot.WorldBase);
            Assert.IsFalse(ClimbSnapshot.WorldBase.TryGet(out NetworkBehaviour _));
        }

        // Cuándo reenviar

        [Test]
        public void MismaPoseConOtraHora_NoHaceFaltaReenviar()
        {
            Assert.IsTrue(Snapshot(Ref(5), time: 10.0).SamePose(Snapshot(Ref(5), time: 12.5)));
            Assert.AreNotEqual(Snapshot(Ref(5), time: 10.0), Snapshot(Ref(5), time: 12.5));
        }

        [Test]
        public void OtroEstado_HayQueReenviar()
        {
            ClimbSnapshot next = Snapshot(Ref(5));
            next.State = ClimberState.Fall;
            Assert.IsFalse(Snapshot(Ref(5)).SamePose(next));
        }

        // Viaje por la red

        [Test]
        public void ElSnapshotLlegaIgual()
        {
            ClimbSnapshot sent = Snapshot(Ref(42, 3), teleport: 7, time: 1234.567);
            using var writer = new FastBufferWriter(128, Allocator.Temp);
            writer.WriteNetworkSerializable(sent);
            using var reader = new FastBufferReader(writer, Allocator.Temp);
            reader.ReadNetworkSerializable(out ClimbSnapshot received);
            Assert.AreEqual(sent, received);
        }

        [Test]
        public void LaBaseMundoLlegaComoMundo()
        {
            ClimbSnapshot sent = Snapshot(ClimbSnapshot.WorldBase);
            using var writer = new FastBufferWriter(128, Allocator.Temp);
            writer.WriteNetworkSerializable(sent);
            using var reader = new FastBufferReader(writer, Allocator.Temp);
            reader.ReadNetworkSerializable(out ClimbSnapshot received);
            Assert.AreEqual(ClimbSnapshot.WorldBase, received.Base);
        }

        // Aliento de los compañeros

        [Test]
        public void Aliento_SeRedondeaAlPorCiento()
        {
            Assert.AreEqual(43, BreathSnapshot.From(0.434f, false).Percent);
            Assert.AreEqual(44, BreathSnapshot.From(0.436f, false).Percent);
        }

        [Test]
        public void Aliento_ConAlgoNoMuestraCero() => Assert.AreEqual(1, BreathSnapshot.From(0.001f, false).Percent);

        [Test]
        public void Aliento_SinLlenarNoMuestraCien() => Assert.AreEqual(99, BreathSnapshot.From(0.999f, false).Percent);

        [Test]
        public void Aliento_LlenoYVacio()
        {
            Assert.AreEqual(100, BreathSnapshot.From(1f, false).Percent);
            Assert.AreEqual(0, BreathSnapshot.From(0f, true).Percent);
            Assert.IsTrue(BreathSnapshot.From(0f, true).Exhausted);
        }

        [Test]
        public void Aliento_FueraDeRangoSeRecorta()
        {
            Assert.AreEqual(100, BreathSnapshot.From(1.5f, false).Percent);
            Assert.AreEqual(0, BreathSnapshot.From(-0.5f, false).Percent);
        }

        // Espacio local y de mundo

        GameObject frameObject;

        [SetUp]
        public void CreateFrame()
        {
            frameObject = new GameObject("Base de prueba");
            frameObject.transform.SetPositionAndRotation(new Vector3(10f, 0f, -4f), Quaternion.Euler(0f, 45f, 20f));
            frameObject.transform.localScale = new Vector3(2f, 1f, 1f);
        }

        [TearDown]
        public void DestroyFrame() => Object.DestroyImmediate(frameObject);

        [Test]
        public void SinBase_LaPoseNoCambia()
        {
            var position = new Vector3(1f, 2f, 3f);
            Quaternion rotation = Quaternion.Euler(10f, 20f, 30f);
            ClimbSpace.ToLocal(null, position, rotation, out Vector3 local, out Quaternion localRotation);
            Assert.AreEqual(position, local);
            Assert.AreEqual(rotation, localRotation);
        }

        [Test]
        public void IdaYVuelta_DevuelveLaMismaPose()
        {
            var position = new Vector3(1f, 2f, 3f);
            Quaternion rotation = Quaternion.Euler(10f, 20f, 30f);
            Transform frame = frameObject.transform;

            ClimbSpace.ToLocal(frame, position, rotation, out Vector3 local, out Quaternion localRotation);
            ClimbSpace.ToWorld(frame, local, localRotation, out Vector3 back, out Quaternion backRotation);

            Assert.That(Vector3.Distance(position, back), Is.LessThan(Tolerance));
            Assert.That(Quaternion.Angle(rotation, backRotation), Is.LessThan(0.01f));
        }

        [Test]
        public void SiLaBaseSeMueve_LaPoseVaConElla()
        {
            // Lo que resuelve C2: la pose local no envejece cuando la superficie se mueve.
            Transform frame = frameObject.transform;
            var position = new Vector3(11f, 1.5f, -4f);
            ClimbSpace.ToLocal(frame, position, Quaternion.identity, out Vector3 local, out Quaternion localRotation);

            var shift = new Vector3(0f, 3f, 5f);
            frame.position += shift;
            ClimbSpace.ToWorld(frame, local, localRotation, out Vector3 moved, out Quaternion _);

            Assert.That(Vector3.Distance(position + shift, moved), Is.LessThan(Tolerance));
        }
    }
}
