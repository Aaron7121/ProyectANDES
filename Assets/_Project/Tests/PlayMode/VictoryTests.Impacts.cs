#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using ANDES.Colossus;
using ANDES.Core;
using ANDES.Encounter;
using ANDES.Player;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;

namespace ANDES.Tests
{
    public partial class VictoryTests
    {
        sealed class GroundPlayer : IImpactTarget
        {
            public ulong OwnerClientId { get; set; }
            public bool IsOwner => false;
            public bool OnGround { get; set; }
            public Vector3 ImpactCenter { get; set; }
            public Vector3 BodyCenter => ImpactCenter;
            public bool IsIncapacitated => false;
            public bool ActivateWanted => false;
            public Transform Grip;
            public Transform Standing;
            public bool Riding(Transform root) => (Grip != null && Grip.IsChildOf(root)) ||
                (Standing != null && Standing.IsChildOf(root));
            public bool TryGetGrip(out Transform frame, out Vector3 local)
            {
                local = Vector3.zero;
                frame = Grip;
                return Grip != null;
            }
            public void CancelActivate() {}
        }

        [UnityTest]
        public IEnumerator Solo_ShakeRequiresRiderAndCancelsWarningOnDismount()
        {
            SpawnHost(shake: true);
            var body = colossusObject.GetComponent<ColossusBody>();
            var player = new GroundPlayer { OwnerClientId = 17, ImpactCenter = body.transform.position };
            ClimberRegistry.Add(player);
            try
            {
                yield return null;
                Assert.IsTrue(double.IsPositiveInfinity(body.CurrentShake.Next));
                Assert.IsFalse(body.RequestShake());
                player.Standing = body.Bone(ColossusBone.Pelvis);
                yield return null;
                Assert.IsFalse(double.IsInfinity(body.CurrentShake.Next));
                Assert.IsTrue(body.RequestShake());
                float deadline = Time.realtimeSinceStartup + TimeoutSeconds;
                while (body.CurrentShake.Stage == ColossusShakeStage.None && Time.realtimeSinceStartup < deadline)
                    yield return null;
                Assert.AreEqual(ColossusShakeStage.Telegraph, body.CurrentShake.Stage);
                player.Standing = null;
                yield return null;
                Assert.AreEqual(ColossusShakeStage.None, body.CurrentShake.Stage);
                Assert.IsTrue(double.IsPositiveInfinity(body.CurrentShake.Next));
            }
            finally { ClimberRegistry.Remove(player); }
        }

        [UnityTest]
        public IEnumerator Solo_MassiveJumpFirstWaveLandBeforeSecond()
        {
            SpawnHost();
            var body = colossusObject.GetComponent<ColossusBody>();
            body.Combat.firstMassiveDelay = 0;
            body.Combat.doubleWaveChance = 1;
            var contact = body.Combat.attacks[0].contact;
            Vector3 foot = body.transform.TransformPoint(default(HuntSegment).Contact(contact, 0, body.Size));
            var player = new GroundPlayer { OwnerClientId = 17, ImpactCenter = foot + Vector3.forward * 6 };
            var hits = new List<ClimberHit>();
            var events = new List<GroundImpact>();
            EventBus.Subscribe<ClimberHit>(hits.Add);
            EventBus.Subscribe<GroundImpact>(events.Add);
            ClimberRegistry.Add(player);
            try
            {
                float deadline = Time.realtimeSinceStartup + TimeoutSeconds;
                while (!events.Exists(e => e.Stage == ImpactStage.Hit && e.HasEcho) &&
                    Time.realtimeSinceStartup < deadline) yield return null;
                Assert.IsTrue(events.Exists(e => e.Stage == ImpactStage.Warn && e.HasEcho));
                var first = events.Find(e => e.Stage == ImpactStage.Hit && e.HasEcho);
                Assert.IsTrue(first.HasEcho);
                while (first.FrontAt(body.SampleTime) < 7 && Time.realtimeSinceStartup < deadline) yield return null;
                Assert.AreEqual(0, hits.Count);
                player.OnGround = true;
                while (hits.Count == 0 && Time.realtimeSinceStartup < deadline) yield return null;
                var echo = events.Find(e => e.Stage == ImpactStage.Hit && e.IsEcho);
                Assert.IsTrue(echo.IsEcho);
                Assert.AreNotEqual(first.Id, echo.Id);
                Assert.AreEqual(body.Combat.WaveGap, echo.ContactTime - first.ContactTime, 0.001);
                Assert.IsTrue(events.Exists(e => e.Id == echo.Id && e.Stage == ImpactStage.Warn &&
                    e.Duration >= CombatSettings.MinWarning));
                Assert.AreEqual(1, hits.Count);
                Assert.That(hits[0].Damage, Is.InRange(0.01f, body.Combat.massive.waveDamage));
            }
            finally
            {
                ClimberRegistry.Remove(player);
                EventBus.Unsubscribe<ClimberHit>(hits.Add);
                EventBus.Unsubscribe<GroundImpact>(events.Add);
            }
        }

        [UnityTest]
        public IEnumerator Solo_RealClimberTakesDamageAndMovesAwayFromTheFoot()
        {
            var camera = new GameObject("Cámara de prueba", typeof(Camera)) { tag = "MainCamera" };
            // Igual que en ClimberCameraTests, el teclado simulado debe funcionar sin Game View enfocada.
            var background = InputSystem.settings.backgroundBehavior;
            var focus = InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode =
                InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            var keyboard = InputSystem.AddDevice<Keyboard>();
            // Verificar los valores iniciales aunque el diseñador esté ajustando el asset del proyecto.
            var settings = ScriptableObject.CreateInstance<AnimationTuning>();
            var floor = new GameObject("Suelo de prueba", typeof(BoxCollider));
            floor.transform.position = Vector3.down * 0.5f;
            floor.GetComponent<BoxCollider>().size = new Vector3(100, 1, 100);
            try
            {
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Player/Climber.prefab");
                Assert.IsNotNull(prefab);
                SpawnHost(prefab);
                var player = manager.LocalClient.PlayerObject;
                SetField(player.GetComponent<ClimberAnimator>(), "tuning", settings);
                var motor = player.GetComponent<ClimberMotor>();
                var life = player.GetComponent<ClimberLife>();
                motor.Teleport(new Vector3(0.5f, 0.3f, 21));
                float deadline = Time.realtimeSinceStartup + TimeoutSeconds;
                while (life.Normalized >= 1 && Time.realtimeSinceStartup < deadline) yield return null;
                Assert.That(life.Normalized, Is.InRange(0.7f, 0.99f), "daño de la onda");
                float afterHit = life.Normalized;
                yield return new WaitForSeconds(0.6f);
                var animator = player.GetComponentInChildren<Animator>();
                int layer = animator.GetLayerIndex("Reactions");
                Assert.IsTrue(animator.GetCurrentAnimatorStateInfo(layer).IsName("Reactions.Stagger"));
                Assert.Greater(animator.GetLayerWeight(layer), 0f);
                Assert.Greater(motor.transform.position.z, 21.25f, "empuje del dueño");
                Assert.AreEqual(afterHit, life.Normalized, "un solo descuento de vida");
                Assert.AreEqual(0, colossusObject.GetComponent<EncounterDirector>().State.Falls);
                var input = player.GetComponent<ClimberInput>();
                InputState.Change(keyboard, new KeyboardState(Key.W, Key.Space));
                Assert.IsTrue(input.ActionsLocked);
                Assert.IsFalse(input.JumpHeld);
                Assert.AreEqual(Vector2.zero, input.Move);
                InputState.Change(keyboard, new KeyboardState());
                var clip = animator.GetCurrentAnimatorClipInfo(layer)[0].clip;
                Assert.AreEqual(38f / 30f, settings.stagger.Duration(clip.length), 0.01f);
                yield return new WaitForSeconds(settings.stagger.Duration(clip.length));
                Assert.IsFalse(input.ActionsLocked);
                InputState.Change(keyboard, new KeyboardState(Key.D));
                Assert.Greater(input.Move.x, 0f, $"teclado {keyboard.enabled}, mapa {input.IsActive}");
                Assert.AreEqual(0f, animator.GetLayerWeight(layer), "sin levantamiento tras el tropiezo corto");
                Assert.IsFalse(animator.GetCurrentAnimatorStateInfo(layer).IsName("Reactions.RiseSupine"));
            }
            finally
            {
                Object.Destroy(settings);
                InputSystem.RemoveDevice(keyboard);
                InputSystem.settings.backgroundBehavior = background;
                InputSystem.settings.editorInputBehaviorInPlayMode = focus;
                Object.Destroy(camera);
                Object.Destroy(floor);
            }
        }

        [UnityTest]
        public IEnumerator Solo_ReactionTimingAndControlsAreIndependentPerClip()
        {
            var camera = new GameObject("Cámara de prueba", typeof(Camera), typeof(AudioListener)) { tag = "MainCamera" };
            var floor = new GameObject("Suelo de prueba", typeof(BoxCollider));
            floor.transform.position = Vector3.down * 0.5f;
            floor.GetComponent<BoxCollider>().size = new Vector3(300, 1, 300);
            var settings = ScriptableObject.CreateInstance<AnimationTuning>();
            try
            {
                SpawnHost(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Player/Climber.prefab"));
                var player = manager.LocalClient.PlayerObject;
                var motor = player.GetComponent<ClimberMotor>();
                var visual = player.GetComponent<ClimberAnimator>();
                var input = player.GetComponent<ClimberInput>();
                var animator = player.GetComponentInChildren<Animator>();
                int layer = animator.GetLayerIndex("Reactions");
                SetField(visual, "tuning", settings);
                Vector3 start = new(100, 0.3f, 100);
                motor.Teleport(start);
                float deadline = Time.realtimeSinceStartup + TimeoutSeconds;
                while (!motor.OnWalkableGround && Time.realtimeSinceStartup < deadline) yield return null;
                yield return null;

                settings.stagger = new ReactionPlayback(85) { startPercent = 25, speed = 1.5f };
                EventBus.Publish(new ClimberHit { ClientId = player.OwnerClientId, Damage = 1 });
                yield return new WaitForSeconds(0.15f);
                var state = animator.GetCurrentAnimatorStateInfo(layer);
                Assert.IsTrue(state.IsName("Reactions.Stagger"));
                Assert.GreaterOrEqual(state.normalizedTime, 0.25f);
                Assert.AreEqual(1.5f, state.speedMultiplier);
                Assert.IsFalse(input.ActionsLocked, "golpe con controles libres");
                yield return new WaitForSeconds(1.1f);
                Assert.AreEqual(0f, animator.GetLayerWeight(layer));

                settings.fallForward = new ReactionPlayback(70, true) { startPercent = 10, speed = 2f };
                settings.riseProne = new ReactionPlayback(90) { startPercent = 35, speed = 0.75f };
                Assert.IsTrue(visual.TryPlayKnockdown(player.transform.forward));
                Assert.IsTrue(input.ActionsLocked);
                yield return new WaitForSeconds(0.25f);
                state = animator.GetCurrentAnimatorStateInfo(layer);
                Assert.AreEqual(2f, state.speedMultiplier);
                Assert.GreaterOrEqual(state.normalizedTime, 0.1f);
                yield return new WaitForSeconds(1f);
                state = animator.GetCurrentAnimatorStateInfo(layer);
                Assert.IsTrue(state.IsName("Reactions.RiseProne"));
                Assert.AreEqual(0.75f, state.speedMultiplier);
                Assert.GreaterOrEqual(state.normalizedTime, 0.35f);
                Assert.IsFalse(input.ActionsLocked, "levantamiento con controles libres");
                yield return new WaitForSeconds(2f);
                Assert.AreEqual(0f, animator.GetLayerWeight(layer));

                settings.fallBackward = new ReactionPlayback(50) { speed = 2f };
                settings.riseSupine = new ReactionPlayback(100, true);
                Assert.IsTrue(visual.CanPreview(settings));
                visual.PreviewBackward();
                Assert.IsFalse(input.ActionsLocked);
                yield return new WaitForSeconds(1.1f);
                Assert.IsTrue(input.ActionsLocked, "solo se bloquea el levantamiento");
                visual.PreviewStop();
                Assert.IsFalse(input.ActionsLocked, "detener la prueba libera las acciones");
                Assert.AreEqual(0f, animator.GetLayerWeight(layer));
                settings.stagger.lockControls = true;
                visual.PreviewStagger();
                Assert.IsTrue(input.ActionsLocked);
                motor.Teleport(start);
                Assert.IsFalse(input.ActionsLocked, "reaparecer cancela el bloqueo");
            }
            finally
            {
                Object.Destroy(settings);
                Object.Destroy(camera);
                Object.Destroy(floor);
            }
        }

        static IEnumerator CheckRecovery(Animator animator, int layer, string expected)
        {
            bool rose = false;
            float deadline = Time.realtimeSinceStartup + TimeoutSeconds;
            while (animator.GetLayerWeight(layer) > 0f && Time.realtimeSinceStartup < deadline)
            {
                rose |= animator.GetCurrentAnimatorStateInfo(layer).IsName("Reactions." + expected);
                yield return null;
            }
            Assert.IsTrue(rose, expected);
            Assert.AreEqual(0f, animator.GetLayerWeight(layer), "devuelve el control visual a la locomoción");
        }

        [UnityTest]
        public IEnumerator Solo_KnockdownPairsClipsAndCancelsOnTeleport()
        {
            var camera = new GameObject("Cámara de prueba", typeof(Camera)) { tag = "MainCamera" };
            var floor = new GameObject("Suelo de prueba", typeof(BoxCollider));
            floor.transform.position = Vector3.down * 0.5f;
            floor.GetComponent<BoxCollider>().size = new Vector3(300, 1, 300);
            try
            {
                SpawnHost(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/_Project/Prefabs/Player/Climber.prefab"));
                var player = manager.LocalClient.PlayerObject;
                var motor = player.GetComponent<ClimberMotor>();
                var visual = player.GetComponent<ClimberAnimator>();
                var animator = player.GetComponentInChildren<Animator>();
                int layer = animator.GetLayerIndex("Reactions");
                Assert.Greater(layer, 0);
                Assert.IsFalse(animator.applyRootMotion);
                var start = new Vector3(100, 0.3f, 100);
                motor.Teleport(start);
                Assert.IsFalse(visual.TryPlayKnockdown(Vector3.forward), "en el aire");
                float deadline = Time.realtimeSinceStartup + TimeoutSeconds;
                while (!motor.OnWalkableGround && Time.realtimeSinceStartup < deadline) yield return null;
                yield return null;
                Assert.IsFalse(visual.TryPlayKnockdown(Vector3.up));
                foreach (bool front in new[] { true, false })
                {
                    Vector3 direction = player.transform.forward * (front ? 1 : -1) + player.transform.right;
                    Assert.IsTrue(visual.TryPlayKnockdown(direction));
                    Assert.IsFalse(visual.TryPlayKnockdown(-direction), "sin reiniciar durante el derribo");
                    yield return new WaitForSeconds(0.2f);
                    string fall = front ? "Reactions.FallForward" : "Reactions.FallBackward";
                    Assert.IsTrue(animator.GetCurrentAnimatorStateInfo(layer).IsName(fall), fall);
                    yield return CheckRecovery(animator, layer, front ? "RiseProne" : "RiseSupine");
                    Assert.Less(Vector3.ProjectOnPlane(player.transform.position - start, Vector3.up).magnitude, 0.01f);
                }
                Assert.IsTrue(visual.TryPlayKnockdown(player.transform.forward));
                yield return new WaitForSeconds(0.2f);
                motor.Teleport(start);
                yield return null;
                yield return null;
                Assert.AreEqual(0f, animator.GetLayerWeight(layer));
            }
            finally
            {
                Object.Destroy(camera);
                Object.Destroy(floor);
            }
        }

        [UnityTest]
        public IEnumerator Host_PursuitLeavesCircuit_StepsMatchWarning_ResolutionEndsAtCurrentLocation()
        {
            SpawnHost();
            var body = colossusObject.GetComponent<ColossusBody>();
            var goal = new GroundPlayer
            {
                OwnerClientId = 20, OnGround = true,
                ImpactCenter = body.transform.TransformPoint(new Vector3(7, 1, 36))
            };
            var events = new List<GroundImpact>();
            EventBus.Subscribe<GroundImpact>(events.Add);
            ClimberRegistry.Add(goal);
            try
            {
                float deadline = Time.realtimeSinceStartup + TimeoutSeconds;
                while (!events.Exists(e => e.Stage == ImpactStage.Hit) && Time.realtimeSinceStartup < deadline)
                    yield return null;
                GroundImpact first = events.Find(e => e.Stage == ImpactStage.Hit);
                Assert.Greater(first.Strength, 0);
                Assert.AreEqual(body.Combat.step.strength, first.Strength);
                Assert.IsTrue(events.Exists(e => e.Stage == ImpactStage.Warn && e.Id == first.Id &&
                    e.Point == first.Point && e.Duration >= CombatSettings.MinWarning));
                Assert.Greater(body.transform.InverseTransformPoint(body.HuntPosition).x, 0);
                Assert.IsTrue(body.RequestResolution());
                events.Clear();
                while (body.SampleTime < body.State.StartTime && Time.realtimeSinceStartup < deadline) yield return null;
                Assert.AreEqual(ColossusPhase.Resolution, ColossusStates.PhaseAt(body.State, body.SampleTime));
                var pose = new Quaternion[ColossusSkeleton.Count];
                body.GetPoseAt(body.State, body.State.StartTime, pose, out Vector3 a, out float yaw, out _);
                body.GetPoseAt(body.State, body.State.StartTime + 3, pose, out Vector3 b, out float later, out _);
                Assert.Greater(a.x, 0);
                Assert.AreEqual(a.x, b.x);
                Assert.AreEqual(a.z, b.z);
                Assert.AreEqual(yaw, later);
                Assert.IsFalse(events.Exists(e => e.Stage == ImpactStage.Hit));
            }
            finally
            {
                ClimberRegistry.Remove(goal);
                EventBus.Unsubscribe<GroundImpact>(events.Add);
            }
        }

        [UnityTest]
        public IEnumerator Host_FrontHitOnce_WaveCanBeJumped_RiderSafe_RestartClearsPlan()
        {
            SpawnHost();
            var body = colossusObject.GetComponent<ColossusBody>();
            Assert.IsTrue(body.Hunts);
            var attack = body.Combat.attacks[0];
            Vector3 foot = body.transform.TransformPoint(default(HuntSegment).Contact(attack.contact, 0, body.Size));
            var players = new[] {
                new GroundPlayer { OwnerClientId = 10, ImpactCenter = foot + Vector3.up },
                new GroundPlayer { OwnerClientId = 11, ImpactCenter = foot + Vector3.right * 5, OnGround = true },
                new GroundPlayer { OwnerClientId = 12, ImpactCenter = foot + Vector3.left * 5 },
                new GroundPlayer { OwnerClientId = 13, ImpactCenter = foot, Grip = body.Bone(ColossusBone.Pelvis) }
            };
            var hits = new List<ClimberHit>();
            var events = new List<GroundImpact>();
            EventBus.Subscribe<ClimberHit>(hits.Add);
            EventBus.Subscribe<GroundImpact>(events.Add);
            foreach (var p in players) ClimberRegistry.Add(p);
            try
            {
                float deadline = Time.realtimeSinceStartup + TimeoutSeconds;
                while (hits.Count < 2 && Time.realtimeSinceStartup < deadline) yield return null;
                yield return null;
                Assert.AreEqual(2, events.Count, $"último tramo {body.LastPlan.Action}");
                Assert.AreEqual(ImpactStage.Warn, events[0].Stage);
                Assert.GreaterOrEqual(events[0].Duration, CombatSettings.MinWarning);
                Assert.AreEqual(ImpactStage.Hit, events[1].Stage);
                Assert.Greater(events[1].WaveSpeed, 0);
                Assert.GreaterOrEqual(events[1].FrontAt(body.SampleTime), 5f);
                players[2].OnGround = true;
                yield return new WaitForSeconds(events[1].TravelSeconds);
                Assert.AreEqual(events[0].Id, events[1].Id);
                Assert.Less(Vector3.Distance(foot, events[1].Point), 0.01f);
                Assert.AreEqual(2, hits.Count);
                Assert.AreEqual(10, hits[0].ClientId);
                Assert.AreEqual(attack.impact.directDamage, hits[0].Damage);
                Assert.AreEqual(11, hits[1].ClientId);
                Assert.That(hits[1].Damage, Is.InRange(0.01f, attack.impact.waveDamage));
                Assert.Greater(hits[1].Push.x, 0);
                Assert.IsTrue(body.GetComponent<EncounterDirector>().ServerRestart(true));
                Assert.AreEqual(0u, body.LastPlan.Sequence);
                Assert.AreEqual(ColossusPhase.Calm, body.State.Phase);
            }
            finally
            {
                foreach (var p in players) ClimberRegistry.Remove(p);
                EventBus.Unsubscribe<ClimberHit>(hits.Add);
                EventBus.Unsubscribe<GroundImpact>(events.Add);
            }
        }
    }
}
#endif
