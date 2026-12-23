#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using ANDES.Colossus;
using ANDES.Player;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Unity.Netcode;
using UnityEngine.TestTools;

namespace ANDES.Tests
{
    public partial class VictoryTests
    {
        [UnityTest]
        public IEnumerator Solo_MovingPlatformPlaysRecovery() => MovingPlatformBalance(edge: false);

        [UnityTest]
        public IEnumerator Solo_MovingPlatformLosesSupportAtEdge() => MovingPlatformBalance(edge: true);

        [UnityTest]
        public IEnumerator Solo_TestWallRockingTriggersKnockdown() => MovingPlatformBalance(edge: false, rocking: true);

        IEnumerator MovingPlatformBalance(bool edge, bool rocking = false)
        {
            var camera = new GameObject("Cámara de prueba", typeof(Camera), typeof(AudioListener)) { tag = "MainCamera" };
            GameObject platform = null;
            MotionTuning settings = null;
            try
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Level/MovingPlatform.prefab");
                SpawnHost(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Player/Climber.prefab"),
                          platform: prefab);
                platform = Object.Instantiate(prefab, new Vector3(100f, 20f, 100f), Quaternion.identity);
                var moving = platform.GetComponent<MovingBody>();
                settings = Object.Instantiate(AssetDatabase.LoadAssetAtPath<MotionTuning>(
                    "Assets/_Project/Tuning/MotionBalanceTest.asset"));
                settings.balanceTestSeconds = TimeoutSeconds; // una sola ventana durante toda la prueba
                SetField(moving, "tuning", settings);
                var floor = platform.transform.Find("Losa").GetComponent<BoxCollider>();
                if (rocking)
                {
                    // El script de la escena de pruebas vive en Assembly-CSharp, fuera de los módulos de juego.
                    moving.enabled = false;
                    var spike = System.Type.GetType("ANDES.Sandbox.PlatformRockingSpike, Assembly-CSharp", true);
                    floor.gameObject.AddComponent(spike);
                }
                platform.GetComponent<NetworkObject>().Spawn();
                yield return null;
                var player = manager.LocalClient.PlayerObject;
                var motor = player.GetComponent<ClimberMotor>();
                var animator = player.GetComponentInChildren<Animator>();
                int layer = animator.GetLayerIndex("Reactions");
                int falls = 0;
                bool front = false;
                player.GetComponent<ClimberSync>().KnockedDown += forward => { falls++; front = forward; };
                player.transform.rotation = Quaternion.LookRotation(Vector3.right);
                motor.Teleport(floor.transform.TransformPoint(Vector3.up * 0.5f) + Vector3.up * 0.12f);
                float deadline = Time.realtimeSinceStartup + TimeoutSeconds;
                while (motor.StandingSurface == null && Time.realtimeSinceStartup < deadline) yield return null;
                Assert.AreEqual(floor.transform, motor.StandingSurface?.Frame);
                while (falls == 0 && motor.OnWalkableGround && Time.realtimeSinceStartup < deadline) yield return null;
                Assert.AreEqual(1, falls, "la aceleración de la losa debe provocar el derribo");
                if (edge)
                {
                    // Aislar el cruce del borde durante el derribo, después del resbalón inicial.
                    floor.center = Vector3.right * floor.transform.InverseTransformPoint(player.transform.position).x;
                    floor.size = new Vector3(0.02f, 1f, 1f);
                    Physics.SyncTransforms();
                }
                yield return null;
                if (rocking)
                {
                    Assert.Greater(animator.GetLayerWeight(layer), 0f);
                }
                else if (edge)
                {
                    deadline = Time.realtimeSinceStartup + 2f;
                    while (motor.State != ClimberState.Fall && Time.realtimeSinceStartup < deadline) yield return null;
                    Assert.AreEqual(ClimberState.Fall, motor.State);
                    float x = floor.transform.InverseTransformPoint(player.transform.position).x;
                    Assert.Greater(Mathf.Abs(x - floor.center.x), floor.size.x * 0.5f, "sale por el borde");
                    Assert.IsNull(motor.StandingSurface);
                    yield return null;
                    Assert.AreEqual(0f, animator.GetLayerWeight(layer));
                }
                else
                {
                    yield return CheckRecovery(animator, layer, front ? "RiseProne" : "RiseSupine");
                    Assert.IsTrue(motor.OnWalkableGround);
                    Assert.AreEqual(1, falls);
                }
            }
            finally
            {
                if (platform != null) Object.Destroy(platform);
                if (settings != null) Object.Destroy(settings);
                Object.Destroy(camera);
            }
        }

        [UnityTest]
        public IEnumerator Solo_BalanceOnChestDoesNotLaunchAtShakeStart()
        {
            var camera = new GameObject("Cámara de prueba", typeof(Camera), typeof(AudioListener)) { tag = "MainCamera" };
            try
            {
                SpawnHost(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Player/Climber.prefab"),
                          shake: true);
                var player = manager.LocalClient.PlayerObject;
                var motor = player.GetComponent<ClimberMotor>();
                var sync = player.GetComponent<ClimberSync>();
                var body = colossusObject.GetComponent<ColossusBody>();
                var platform = body.GetComponentsInChildren<MeshCollider>().Single(c => c.name == "Descanso_Chest_1");
                int falls = 0;
                sync.KnockedDown += _ => falls++;
                yield return null;
                yield return null;
                Vector3 origin = platform.bounds.center + Vector3.up * (platform.bounds.extents.y + 1f);
                Assert.IsTrue(platform.Raycast(new Ray(origin, Vector3.down), out RaycastHit hit, 50f));
                player.transform.rotation = Quaternion.LookRotation(Vector3.right);
                motor.Teleport(hit.point + Vector3.up * 0.2f);
                float deadline = Time.realtimeSinceStartup + TimeoutSeconds;
                while (motor.StandingSurface == null && Time.realtimeSinceStartup < deadline) yield return null;
                Assert.IsNotNull(motor.StandingSurface);
                yield return null;
                // El anfitrión espera a terminar cualquier pisada ya comprometida.
                while (!body.RequestShake() && Time.realtimeSinceStartup < deadline) yield return null;
                while (body.CurrentShake.Stage != ColossusShakeStage.Shake && Time.realtimeSinceStartup < deadline)
                {
                    Assert.AreEqual(0, falls, "sin derribo en el aviso");
                    yield return null;
                }
                Assert.AreEqual(ColossusShakeStage.Shake, body.CurrentShake.Stage);
                Assert.IsTrue(motor.OnWalkableGround, "la fase por sí sola no lanza al jugador");
                bool leaned = false;
                while (body.CurrentShake.Stage == ColossusShakeStage.Shake && Time.realtimeSinceStartup < deadline)
                {
                    leaned |= Quaternion.Angle(sync.BalanceLean, Quaternion.identity) > 0.1f;
                    yield return null;
                }
                Assert.IsTrue(leaned || falls == 1);
                Assert.LessOrEqual(falls, 1);
            }
            finally { Object.Destroy(camera); }
        }
    }
}
#endif
