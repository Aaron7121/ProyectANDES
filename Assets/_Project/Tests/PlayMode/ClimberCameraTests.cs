#if UNITY_EDITOR
using System.Collections;
using NUnit.Framework;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace ANDES.Tests
{
    public class ClimberCameraTests
    {
        GameObject view, floor, wall;
        NetworkManager manager;

        [UnityTest]
        public IEnumerator ElRigLocalToleraCrucesBrevesYRecuperaLaDistanciaAlSalirDeUnaPared()
        {
            view = new GameObject("Vista", typeof(Camera)) { tag = "MainCamera" };
            floor = new GameObject("Suelo", typeof(BoxCollider));
            floor.transform.position = Vector3.down * 0.5f;
            floor.GetComponent<BoxCollider>().size = new Vector3(20f, 1f, 20f);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Player/Climber.prefab");
            Assert.IsNotNull(prefab);
            var host = new GameObject("Prueba de cámara");
            var transport = host.AddComponent<UnityTransport>();
            transport.SetConnectionData("127.0.0.1", (ushort)Random.Range(20000, 40000));
            manager = host.AddComponent<NetworkManager>();
            manager.NetworkConfig = new NetworkConfig { NetworkTransport = transport, PlayerPrefab = prefab };
            manager.AddNetworkPrefab(prefab);
            Assert.IsTrue(manager.StartHost());
            Transform target = manager.LocalClient.PlayerObject.transform.Find("CameraTarget");
            yield return new WaitForSeconds(0.5f);

            float Distance() => Vector3.Distance(view.transform.position, target.position);
            float normal = Distance();
            Assert.Greater(normal, 1f);
            wall = new GameObject("Obstáculo", typeof(BoxCollider));
            wall.transform.position = Vector3.Lerp(target.position, view.transform.position, 0.5f);
            wall.GetComponent<BoxCollider>().size = new Vector3(5f, 5f, 0.2f);
            Physics.SyncTransforms();
            yield return null;
            Assert.That(Distance(), Is.EqualTo(normal).Within(0.1f), "Primer fotograma de oclusión");
            yield return new WaitForSeconds(0.6f);
            Assert.Less(Distance(), normal * 0.6f, "La pared persistente debe quedar detrás de la cámara");
            wall.SetActive(false);
            yield return new WaitForSeconds(1f);
            Assert.That(Distance(), Is.EqualTo(normal).Within(0.1f), "Recuperación");
        }

        [UnityTearDown]
        public IEnumerator TearDown()
        {
            if (manager != null) manager.Shutdown();
            yield return null;
            if (manager != null) Object.Destroy(manager.gameObject);
            Object.Destroy(wall);
            Object.Destroy(floor);
            Object.Destroy(view);
            yield return null;
        }
    }
}
#endif
