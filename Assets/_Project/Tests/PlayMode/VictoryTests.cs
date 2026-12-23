using System.Collections;
using System.Collections.Generic;
using ANDES.Colossus;
using ANDES.Core;
using ANDES.Encounter;
using NUnit.Framework;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.TestTools;
#if UNITY_EDITOR
using UnityEditor;
#endif
using Object = UnityEngine.Object;

namespace ANDES.Tests
{
    /// <summary>
    /// S4 · B2 (issue #83): prueba de anfitrión en PlayMode, como pide el CLAUDE.md para la simultaneidad. Un anfitrión
    /// de verdad (NGO, sin clientes) con el prefab del coloso en Caos y un escalador falso agarrado a cada punto débil:
    /// los 3 cargan a la vez, el coloso pierde y pasa a Resolución. La lógica fina (bordes de la ventana, enganche y
    /// cortes) la cubren las pruebas EditMode de <c>SyncWindowTests</c>.
    /// </summary>
    public partial class VictoryTests
    {
        const string PrefabPath = "Assets/_Project/Prefabs/Colossus/Colossus.prefab";
        const float TimeoutSeconds = 30f;

        GameObject managerObject;
        GameObject colossusObject;
        NetworkManager manager;
        ColossusTuning colossusTuning;
        EncounterTuning encounterTuning;
        MinionTuning minionTuning;
        readonly List<FakeClimber> climbers = new();

        // Escalador agarrado al hueso, en una posición local dentro de la esfera de activación.
        sealed class FakeClimber : IClimberView
        {
            readonly Transform bone;
            readonly Vector3 center;

            public FakeClimber(ulong clientId, Transform bone, Vector3 center)
            {
                OwnerClientId = clientId;
                this.bone = bone;
                this.center = center;
            }

            public ulong OwnerClientId { get; }
            public bool IsOwner => false;
            public Vector3 BodyCenter => bone.TransformPoint(center);
            public bool IsIncapacitated => false;
            public bool ActivateWanted => false;

            public bool TryGetGrip(out Transform frame, out Vector3 localBodyCenter)
            {
                frame = bone;
                localBodyCenter = center;
                return true;
            }

            public void CancelActivate()
            {
            }
        }

#if UNITY_EDITOR
        void SpawnHost(GameObject player = null, bool shake = false, GameObject platform = null,
                       bool enableMinions = false)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
            Assert.IsNotNull(prefab, PrefabPath);

            // Anfitrión local, en un puerto que no choque con una sesión abierta.
            managerObject = new GameObject("NetworkManager (prueba)");
            var transport = managerObject.AddComponent<UnityTransport>();
            transport.SetConnectionData("127.0.0.1", (ushort)Random.Range(20000, 40000));
            manager = managerObject.AddComponent<NetworkManager>();
            manager.NetworkConfig = new NetworkConfig { NetworkTransport = transport };
            manager.AddNetworkPrefab(prefab);
            if (platform != null) manager.AddNetworkPrefab(platform);
            if (player != null)
            {
                manager.AddNetworkPrefab(player);
                manager.NetworkConfig.PlayerPrefab = player;
            }
            Assert.IsTrue(manager.StartHost(), "StartHost");

            // El coloso del prefab con copias de sus ajustes: empieza en Caos, sin Sacudidas que corten las cargas y con
            // cargas cortas. Se crea bajo un padre inactivo para cambiar los ajustes antes de su Awake.
            var holder = new GameObject("Inactivo");
            holder.SetActive(false);
            colossusObject = Object.Instantiate(prefab, holder.transform);
            var body = colossusObject.GetComponent<ColossusBody>();
            var weakPoints = colossusObject.GetComponent<WeakPoints>();
            Assert.IsNotNull(weakPoints, "el prefab del coloso lleva WeakPoints");

            colossusTuning = Object.Instantiate(body.Tuning);
            colossusTuning.startPhase = ColossusPhase.Chaos;
            colossusTuning.shakeEnabled = shake;
            encounterTuning = Object.Instantiate(weakPoints.Tuning);
            encounterTuning.chargeSeconds = 0.2f;
            SetField(body, "tuning", colossusTuning);
            SetField(weakPoints, "tuning", encounterTuning);
            SetField(weakPoints, "writeCsv", false); // la prueba no apunta encuentros en BenchRuns
            // Los casos de esbirros pueden variar cantidades y tiempos sin escribir en el asset del diseñador.
            var minions = colossusObject.GetComponent<MinionDirector>();
            if (enableMinions)
            {
                minionTuning = Object.Instantiate(minions.Tuning);
                minionTuning.sandboxSpawns = false;
                SetField(minions, "tuning", minionTuning);
            }
            if (minions != null) minions.enabled = enableMinions;

            colossusObject.transform.SetParent(null);
            Object.Destroy(holder);
            colossusObject.GetComponent<NetworkObject>().Spawn();
        }
#endif

        [UnityTest]
        public IEnumerator Victory_AllPointsActiveAtOncePutsTheColossusIntoResolution()
        {
#if UNITY_EDITOR
            SpawnHost();
            var body = colossusObject.GetComponent<ColossusBody>();
            var weakPoints = colossusObject.GetComponent<WeakPoints>();
            yield return null;
            Assert.AreEqual(ColossusPhase.Chaos, body.State.Phase);

            // Tantos escaladores como puntos, así que no hay enganche: cada uno pide el suyo a la vez.
            for (int i = 0; i < encounterTuning.PointCount; i++)
            {
                WeakPointDefinition point = encounterTuning.points[i];
                Vector3 direction = i == 0 ? Vector3.left : i == 1 ? Vector3.up : Vector3.back;
                Vector3 center = weakPoints.LocalCenter(i) + direction * (encounterTuning.activationRadius * 0.99f);
                var climber = new FakeClimber(100UL + (ulong)i, body.Bone(point.bone), center);
                climbers.Add(climber);
                ClimberRegistry.Add(climber);
            }
            for (int i = 0; i < climbers.Count; i++) weakPoints.ServerRequestCharge(climbers[i].OwnerClientId, i);

            float deadline = Time.realtimeSinceStartup + TimeoutSeconds;
            while (!weakPoints.Won && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.IsTrue(weakPoints.Won, "los 3 puntos activos a la vez ganan");
            for (int i = 0; i < weakPoints.Count; i++)
                Assert.AreEqual(WeakPointStage.Active, weakPoints[i].Stage, weakPoints.PointName(i));

            // La Resolución empieza en cuanto la caminata lo permite (ColossusBody.RequestResolution).
            while (body.State.Phase != ColossusPhase.Resolution && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.AreEqual(ColossusPhase.Resolution, body.State.Phase, "la victoria pasa el coloso a Resolución");
#else
            Assert.Ignore("Carga el prefab con AssetDatabase: solo en el Editor.");
            yield break;
#endif
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            foreach (FakeClimber climber in climbers) ClimberRegistry.Remove(climber);
            climbers.Clear();
            if (manager != null) manager.Shutdown();
            yield return null;

            if (colossusObject != null) Object.Destroy(colossusObject);
            if (managerObject != null) Object.Destroy(managerObject);
            if (colossusTuning != null) Object.Destroy(colossusTuning);
            if (encounterTuning != null) Object.Destroy(encounterTuning);
            if (minionTuning != null) Object.Destroy(minionTuning);
            yield return null;
        }

#if UNITY_EDITOR
        // Campos privados y serializados, como en ColossusWalkTests.WithColossus.
        static void SetField(Object component, string field, Object value)
        {
            var serialized = new SerializedObject(component);
            serialized.FindProperty(field).objectReferenceValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        static void SetField(Object component, string field, bool value)
        {
            var serialized = new SerializedObject(component);
            serialized.FindProperty(field).boolValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }
#endif
    }
}
