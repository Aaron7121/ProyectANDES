#if UNITY_EDITOR
using System.Collections;
using NUnit.Framework;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace ANDES.Tests
{
    public class ClimberCameraTests
    {
        GameObject view, floor, wall;
        NetworkManager manager;
        Keyboard keyboard;
        Mouse mouse;
        InputSettings.BackgroundBehavior background;
        InputSettings.EditorInputBehaviorInPlayMode focus;

        [SetUp]
        public void SetUp()
        {
            // Sin Game View enfocada el editor desactiva los dispositivos al crearlos.
            background = InputSystem.settings.backgroundBehavior;
            focus = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode =
                InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        }

        Transform StartCamera(GameObject surface = null)
        {
            view = new GameObject("Vista", typeof(Camera)) { tag = "MainCamera" };
            floor = new GameObject("Suelo", typeof(BoxCollider));
            floor.transform.position = Vector3.down * 0.5f;
            floor.GetComponent<BoxCollider>().size = new Vector3(80f, 1f, 80f);
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Player/Climber.prefab");
            Assert.IsNotNull(prefab);
            var host = new GameObject("Prueba de cámara");
            var transport = host.AddComponent<UnityTransport>();
            transport.SetConnectionData("127.0.0.1", (ushort)Random.Range(20000, 40000));
            manager = host.AddComponent<NetworkManager>();
            manager.NetworkConfig = new NetworkConfig { NetworkTransport = transport, PlayerPrefab = prefab };
            manager.AddNetworkPrefab(prefab);
            if (surface != null) manager.AddNetworkPrefab(surface);
            Assert.IsTrue(manager.StartHost());
            return manager.LocalClient.PlayerObject.transform.Find("CameraTarget");
        }

        [UnityTest]
        public IEnumerator ElPlanoSeAbreDuranteElAgarreYSeCierraAlSoltarLaPared()
        {
            mouse = InputSystem.AddDevice<Mouse>();
            var surface = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Level/PracticeWall.prefab");
            Assert.IsNotNull(surface);
            Transform target = StartCamera(surface);
            yield return new WaitForSeconds(0.6f);
            float Distance() => Vector3.Distance(view.transform.position, target.position);
            float ground = Distance();

            wall = Object.Instantiate(surface);
            var face = wall.transform.Find("Tramo vertical").GetComponent<Collider>().bounds;
            Vector3 feet = manager.LocalClient.PlayerObject.transform.position;
            wall.transform.position += feet + Vector3.forward * 0.6f - new Vector3(face.center.x, face.min.y, face.min.z);
            wall.GetComponent<NetworkObject>().Spawn();
            Physics.SyncTransforms();
            InputState.Change(mouse, new MouseState().WithButton(MouseButton.Left));
            yield return new WaitForSeconds(2f);
            float climbing = Distance();
            Assert.IsFalse(manager.LocalClient.PlayerObject.GetComponent<CharacterController>().enabled, "Agarre real");
            Assert.Greater(climbing, ground + 1f);

            InputState.Change(mouse, new MouseState());
            yield return new WaitForSeconds(2f);
            Debug.Log($"Distancia en suelo, agarre y salida: {ground:F2}, {climbing:F2}, {Distance():F2} m.");
            Assert.That(Distance(), Is.EqualTo(ground).Within(0.1f));
        }

        [UnityTest]
        public IEnumerator CorrerHaciaLaCamaraYFrenarConservaLaProfundidad()
        {
            keyboard = InputSystem.AddDevice<Keyboard>();
            Transform target = StartCamera();
            yield return new WaitForSeconds(0.6f);
            Vector3 origin = target.position;
            Vector3 axis = (origin - view.transform.position).normalized;
            float Depth() => Vector3.Dot(target.position - view.transform.position, axis);
            float normal = Depth();
            float min = normal, max = normal;
            InputState.Change(keyboard, new KeyboardState(Key.S, Key.LeftShift));
            float start = Time.time;
            bool released = false;
            // Muestrear entre el LateUpdate del Brain y el próximo Update del motor.
            var sample = new WaitForFixedUpdate();
            while (Time.time - start < 2.5f)
            {
                yield return sample;
                if (!released && Time.time - start >= 1.5f)
                {
                    InputState.Change(keyboard, new KeyboardState());
                    released = true;
                }
                min = Mathf.Min(min, Depth());
                max = Mathf.Max(max, Depth());
            }
            Debug.Log($"Profundidad al correr de frente: {min:F3}–{max:F3} m. Reposo: {normal:F3} m.");
            Assert.Greater(Vector3.Dot(origin - target.position, axis), 3f, "El personaje debe avanzar hacia la cámara");
            Assert.Less(max - min, 0.08f, "La anticipación y el frenado no deben provocar un zoom");
        }

        [UnityTest]
        public IEnumerator ElRigLocalToleraCrucesBrevesYRecuperaLaDistanciaAlSalirDeUnaPared()
        {
            Transform target = StartCamera();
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
            if (keyboard != null && keyboard.added) InputSystem.RemoveDevice(keyboard);
            if (mouse != null && mouse.added) InputSystem.RemoveDevice(mouse);
            InputSystem.settings.editorInputBehaviorInPlayMode = focus;
            InputSystem.settings.backgroundBehavior = background;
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
