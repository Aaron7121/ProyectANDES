using ANDES.Colossus;
using ANDES.Encounter;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace ANDES.Tests
{
    /// <summary>
    /// Iteración de esbirros: cupos por jugadores, calendario de aparición, zonas válidas, empujes sin daño y
    /// umbrales de derrota. Todo es lógica pura o assets, sin red ni escena.
    /// </summary>
    public class MinionTests
    {
        static readonly MinionSlot[] Pending = new MinionSlot[MinionRules.SlotCount];

        [TestCase(1, false, 3, 2, 6, 3, 2)]
        [TestCase(4, false, 3, 2, 6, 3, 2)]
        [TestCase(2, true, 2, 1, 8, 4, 2)]
        [TestCase(4, true, 3, 2, 6, 4, 2)]
        [TestCase(1, false, 0, 0, 6, 0, 0)]
        [TestCase(1, false, 0, 8, 6, 0, 6)]
        [TestCase(1, false, 12, 0, 12, 12, 0)]
        public void Sandbox_CountsRespectBothTypesAndCap(int players, bool scale, int ground, int body, int cap,
            int expectedGround, int expectedBody)
        {
            var tuning = ScriptableObject.CreateInstance<MinionTuning>();
            try
            {
                tuning.groundMinionCount = ground;
                tuning.bodyMinionCount = body;
                tuning.maxActiveMinions = cap;
                tuning.scaleWithPlayers = scale;
                Assert.AreEqual((expectedGround, expectedBody), MinionRules.SandboxCounts(tuning, players));
            }
            finally { Object.DestroyImmediate(tuning); }
        }

        [Test]
        public void Sandbox_IntervalAppliesOnlyToFirstWaveAndEachDefeatHasItsOwnClock()
        {
            var tuning = ScriptableObject.CreateInstance<MinionTuning>();
            try
            {
                tuning.spawnAllOnAwake = true;
                Assert.IsTrue(MinionRules.SandboxReady(tuning, 5, 10, null, 10));
                tuning.spawnAllOnAwake = false;
                tuning.spawnInterval = 2;
                Assert.IsTrue(MinionRules.SandboxReady(tuning, 0, 10, null, 10));
                Assert.IsFalse(MinionRules.SandboxReady(tuning, 2, 10, null, 13.99));
                Assert.IsTrue(MinionRules.SandboxReady(tuning, 2, 10, null, 14));
                tuning.respawnEnabled = true;
                tuning.respawnSeconds = 5;
                Assert.IsTrue(MinionRules.SandboxReady(tuning, 1, 10, 20, 25));
                Assert.IsFalse(MinionRules.SandboxReady(tuning, 0, 10, 21, 25));
                tuning.respawnSeconds = 0;
                Assert.IsTrue(MinionRules.SandboxReady(tuning, 0, 10, 21, 21));
                tuning.respawnEnabled = false;
                Assert.IsFalse(MinionRules.SandboxReady(tuning, 0, 10, 21, 1000));
            }
            finally { Object.DestroyImmediate(tuning); }
        }

        [Test]
        public void Sandbox_TwelveGroundMinionsHaveRoomEvenWithSmallRadius()
        {
            for (int i = 0; i < 12; i++)
            {
                Vector3 a = MinionRules.GroundOffset(Vector3.forward, i, 12, 1, 3);
                Vector3 b = MinionRules.GroundOffset(Vector3.forward, (i + 1) % 12, 12, 1, 3);
                Assert.That(Vector3.Distance(a, b), Is.EqualTo(3f).Within(0.001f));
            }
        }

        [Test]
        public void WalkDistanceIsPartOfTheReplicatedPose()
        {
            var sample = new MinionSnapshot { Kind = MinionKind.Ground, Phase = MinionPhase.Chase };
            var moved = sample;
            moved.WalkMeters = 1f;
            Assert.AreNotEqual(sample, moved);
        }

        [TestCase(0f, 1.1f, true)]  // atraviesa el centro en un solo frame
        [TestCase(1.21f, 1.1f, false)] // esquiva lateral dentro del antiguo radio
        [TestCase(0f, 3.39f, true)]
        [TestCase(0f, 3.41f, false)]
        [TestCase(0f, -1.21f, false)]
        public void RollSweepsOnlyTheAnnouncedLane(float x, float z, bool hit)
        {
            Assert.AreEqual(hit, MinionRules.RollConnects(Vector3.zero, Vector3.forward * 2.2f,
                new Vector3(x, 0.9f, z), 1.2f));
        }

        [Test]
        public void StationaryRollSampleUsesContactRadius()
        {
            Assert.IsTrue(MinionRules.RollConnects(Vector3.one, Vector3.one, Vector3.one, 0.5f));
            Assert.IsFalse(MinionRules.RollConnects(Vector3.one, Vector3.one, Vector3.zero, 0.5f));
        }

        static int Step(MinionRoster roster, bool awake, bool gripped, int points, int players)
        {
            return roster.Step(awake, gripped, points, players, Pending);
        }

        [TestCase(1, 1, 1)]
        [TestCase(2, 1, 1)]
        [TestCase(3, 1, 2)]
        [TestCase(4, 2, 2)]
        public void Caps_FollowOptionB(int players, int ground, int body)
        {
            Assert.AreEqual(ground, MinionRules.GroundCap(players));
            Assert.AreEqual(body, MinionRules.BodyCap(players));
        }

        [Test]
        public void Roster_FourPlayers_UnlocksTheFourSlotsOnceInOrder()
        {
            var roster = new MinionRoster();

            Assert.AreEqual(0, Step(roster, awake: false, gripped: true, points: 2, players: 4), "en Calma no sale nada");

            Assert.AreEqual(1, Step(roster, true, false, 0, 4));
            Assert.AreEqual(MinionSlot.GroundOne, Pending[0], "tierra #1 al despertar");

            Assert.AreEqual(1, Step(roster, true, true, 0, 4));
            Assert.AreEqual(MinionSlot.BodyOne, Pending[0], "cuerpo #1 en el primer agarre");

            Assert.AreEqual(1, Step(roster, true, true, 1, 4));
            Assert.AreEqual(MinionSlot.GroundTwo, Pending[0], "tierra #2 con el primer punto");

            Assert.AreEqual(1, Step(roster, true, true, 2, 4));
            Assert.AreEqual(MinionSlot.BodyTwo, Pending[0], "cuerpo #2 con el segundo punto");

            Assert.AreEqual(0, Step(roster, true, true, 2, 4), "ya no se repiten");
            Assert.AreEqual(0, Step(roster, true, true, 4, 4), "más puntos no añaden esbirros");
        }

        [Test]
        public void Roster_ThreePlayers_OmitsTheSecondGroundMinion()
        {
            var roster = new MinionRoster();
            Assert.AreEqual(1, Step(roster, true, false, 0, 3));

            Assert.AreEqual(1, Step(roster, true, true, 0, 3));
            Assert.AreEqual(MinionSlot.BodyOne, Pending[0]);

            Assert.AreEqual(0, Step(roster, true, true, 1, 3), "sin cupo para tierra #2");
            Assert.IsTrue(roster.IsSpent(MinionSlot.GroundTwo), "el puesto queda omitido para siempre");

            Assert.AreEqual(1, Step(roster, true, true, 2, 3));
            Assert.AreEqual(MinionSlot.BodyTwo, Pending[0]);

            Assert.AreEqual(0, Step(roster, true, true, 2, 4), "aunque luego entren 4 jugadores");
        }

        [Test]
        public void Roster_TwoPlayers_OnlyOneGroundAndOneBody()
        {
            var roster = new MinionRoster();
            Assert.AreEqual(1, Step(roster, true, false, 0, 2));

            Assert.AreEqual(1, Step(roster, true, true, 0, 2));
            Assert.AreEqual(MinionSlot.BodyOne, Pending[0]);

            Assert.AreEqual(0, Step(roster, true, true, 1, 2));
            Assert.AreEqual(0, Step(roster, true, true, 2, 2));
            Assert.IsTrue(roster.IsSpent(MinionSlot.GroundTwo));
            Assert.IsTrue(roster.IsSpent(MinionSlot.BodyTwo));
        }

        [Test]
        public void Roster_MissingConditions_DoNotSpendSlots()
        {
            var roster = new MinionRoster();
            Assert.AreEqual(1, Step(roster, true, false, 0, 4), "solo tierra #1");
            Assert.AreEqual(0, Step(roster, true, false, 0, 4), "el cuerpo espera al agarre");
            Assert.IsTrue(roster.IsSpent(MinionSlot.GroundOne));
            Assert.IsFalse(roster.IsSpent(MinionSlot.BodyOne));
            Assert.AreEqual(0, roster.Step(true, false, 0, 4, null), "sin buffer no hace nada");
        }

        [Test]
        public void Roster_Reset_AllowsTheEncounterToStartAgain()
        {
            var roster = new MinionRoster();
            Step(roster, true, true, 2, 4);
            roster.Reset();

            Assert.IsFalse(roster.IsSpent(MinionSlot.GroundOne));
            Assert.AreEqual(1, Step(roster, true, false, 0, 4));
            Assert.IsTrue(roster.IsSpent(MinionSlot.GroundOne));
        }

        [Test]
        public void KindOf_MapsEachSlot()
        {
            Assert.AreEqual(MinionKind.Ground, MinionRules.KindOf(MinionSlot.GroundOne));
            Assert.AreEqual(MinionKind.Ground, MinionRules.KindOf(MinionSlot.GroundTwo));
            Assert.AreEqual(MinionKind.Body, MinionRules.KindOf(MinionSlot.BodyOne));
            Assert.AreEqual(MinionKind.Body, MinionRules.KindOf(MinionSlot.BodyTwo));
        }

        [Test]
        public void BodyBones_AllExceptTheLegs()
        {
            for (int i = (int)ColossusBone.Pelvis; i <= (int)ColossusBone.Head; i++)
                Assert.IsTrue(MinionRules.IsAllowedBodyBone((ColossusBone)i), $"hueso {i}");
            for (int i = (int)ColossusBone.FrontLeftUpper; i < ColossusSkeleton.Count; i++)
                Assert.IsFalse(MinionRules.IsAllowedBodyBone((ColossusBone)i), $"pata {i}");
        }

        [TestCase(false, true, false, true)]
        [TestCase(true, true, false, false)]
        [TestCase(false, true, true, false)]
        [TestCase(false, false, false, false)]
        public void GroundMinion_OnlyTargetsConsciousClimbersOnTheGround(bool incapacitated, bool onGround,
            bool riding, bool expected)
        {
            Assert.AreEqual(expected, MinionRules.CanGroundTarget(incapacitated, onGround, riding));
        }

        [Test]
        public void Strike_ConnectsOnlyIfTargetIsValidAndWithinRangePlusDodgeMargin()
        {
            Assert.IsTrue(MinionRules.StrikeConnects(true, 2f, 2f, 0.5f));
            Assert.IsTrue(MinionRules.StrikeConnects(true, 2.5f, 2f, 0.5f));
            Assert.IsFalse(MinionRules.StrikeConnects(true, 2.51f, 2f, 0.5f), "se esquivó");
            Assert.IsFalse(MinionRules.StrikeConnects(false, 0f, 2f, 0.5f), "objetivo inválido");
            Assert.IsTrue(MinionRules.StrikeConnects(true, 1.9f, 2f, -1f), "margen negativo no amplía el alcance");
        }

        [Test]
        public void DirectedImpact_DefeatsOnlyStrongHitsInsideTheCore()
        {
            Assert.IsFalse(MinionRules.DirectedImpactDefeats(0.35f, 0.8f, 0f, 1.4f, 0.8f), "un paso no entierra");
            Assert.IsFalse(MinionRules.DirectedImpactDefeats(0.65f, 0.8f, 0f, 1.4f, 0.8f), "una pisada tampoco");
            Assert.IsTrue(MinionRules.DirectedImpactDefeats(1f, 0.8f, 2.1f, 1.4f, 0.8f), "golpe dirigido en el borde");
            Assert.IsFalse(MinionRules.DirectedImpactDefeats(1f, 0.8f, 2.3f, 1.4f, 0.8f), "fuera del núcleo");
        }

        [Test]
        public void Snapshot_ActiveNeedsKindAndPhase()
        {
            var idle = default(MinionSnapshot);
            Assert.IsFalse(idle.Active);

            var emerging = new MinionSnapshot { Kind = MinionKind.Ground, Phase = MinionPhase.Emerging };
            Assert.IsTrue(emerging.Active);
            Assert.AreNotEqual(idle, emerging);
            Assert.AreEqual(emerging, emerging);
            Assert.AreEqual(emerging.GetHashCode(), emerging.GetHashCode());
        }

        [Test]
        public void Tuning_DefaultsKeepTheSafetyRules()
        {
            MinionTuning tuning = ScriptableObject.CreateInstance<MinionTuning>();
            try
            {
                Assert.GreaterOrEqual(tuning.emergeSeconds, 1.5f);
                Assert.GreaterOrEqual(tuning.groundTelegraphSeconds, 1.5f);
                Assert.GreaterOrEqual(tuning.bodyTelegraphSeconds, 1.5f);
                Assert.Greater(tuning.groundSpeed, 0f);
                Assert.Greater(tuning.bodySpeed, 0f);
                Assert.Greater(tuning.bodyRegrabBlockSeconds, 0f);
                Assert.GreaterOrEqual(tuning.directedImpactMinStrength, 0.7f, "los pasos y pisadas no cuentan");
                Assert.Less(tuning.directedImpactMinStrength, 1f);
                Assert.AreEqual(1.8f, tuning.visualHeight, 0.001f, "mide lo mismo que el escalador");
                Assert.Greater(tuning.walkStrideMeters, 0f);
                Assert.Greater(tuning.strikeFraction, 0f);
                Assert.Less(tuning.strikeFraction, 1f);
                Assert.AreNotEqual(tuning.groundStoneTint, tuning.bodyStoneTint);
                Assert.AreNotEqual(tuning.groundMossColor, tuning.bodyMossColor);
            }
            finally
            {
                Object.DestroyImmediate(tuning);
            }
        }

        [Test]
        public void TuningAsset_IsAssignedAndLoads()
        {
            var tuning = AssetDatabase.LoadAssetAtPath<MinionTuning>("Assets/_Project/Tuning/MinionTuning.asset");
            Assert.IsNotNull(tuning);
            Assert.GreaterOrEqual(tuning.emergeSeconds, 1.5f);
            Assert.GreaterOrEqual(tuning.GroundWarning, 1.5f);
            Assert.GreaterOrEqual(tuning.BodyWarning, 1.5f);
        }

        [Test]
        public void TuningAsset_VisualReusesBossGolemAndClips()
        {
            var tuning = AssetDatabase.LoadAssetAtPath<MinionTuning>("Assets/_Project/Tuning/MinionTuning.asset");
            Assert.IsNotNull(tuning);
            Assert.IsNotNull(tuning.golemModel);
            Assert.IsNotNull(tuning.golemMaterial);
            Assert.IsNotNull(tuning.auraShader);
            Assert.IsFalse(ShaderUtil.ShaderHasError(tuning.auraShader));
            Assert.Greater(tuning.rollSpeed, 0f);
            Assert.Greater(tuning.sparksPerMeter, 0f);
            Assert.IsTrue(tuning.golemModel.GetComponentInChildren<SkinnedMeshRenderer>(true).sharedMesh.isReadable);
            Assert.IsNotNull(tuning.golemModel.GetComponentInChildren<SkinnedMeshRenderer>(true),
                "el modelo del jefe debe traer su malla con pesos");
            Assert.IsNotNull(tuning.walkClip);
            Assert.IsNotNull(tuning.alertClip);
            Assert.IsNotNull(tuning.attackClip);
            Assert.IsNotNull(tuning.awakenClip);
            Assert.IsNotNull(tuning.shakeClip);
            Assert.Greater(tuning.walkClip.length, 0f);
            Assert.Greater(tuning.alertClip.length, 0f);
            Assert.Greater(tuning.attackClip.length, 0f);
            Assert.Greater(tuning.awakenClip.length, 0f);
            Assert.Greater(tuning.shakeClip.length, 0f);
            Assert.That(tuning.visualHeight, Is.GreaterThanOrEqualTo(0.5f), "la altura de prueba puede ajustarse");
            Assert.Greater(tuning.walkStrideMeters, 0f);
            Assert.Greater(tuning.strikeFraction, 0f);
            Assert.Less(tuning.strikeFraction, 1f);
            Assert.AreNotEqual(tuning.groundStoneTint, tuning.bodyStoneTint);
            Assert.AreNotEqual(tuning.groundMossColor, tuning.bodyMossColor);
        }

        [Test]
        public void GolemModel_CanBeMeasuredInModelSpaceForScaling()
        {
            var tuning = AssetDatabase.LoadAssetAtPath<MinionTuning>("Assets/_Project/Tuning/MinionTuning.asset");
            GameObject model = Object.Instantiate(tuning.golemModel);
            try
            {
                Transform skeleton = model.transform.Find("Esqueleto");
                Assert.IsNotNull(skeleton, "el Animator se añade en Esqueleto, como en el jefe");
                string[] footNames =
                {
                    "FrontLeftLower", "FrontRightLower", "FrontCenterLower", "HindLeftLower", "HindRightLower",
                };
                int foundFeet = 0;
                foreach (Transform t in model.GetComponentsInChildren<Transform>(true))
                    if (System.Array.IndexOf(footNames, t.name) >= 0) foundFeet++;
                Assert.AreEqual(footNames.Length, foundFeet, "faltan huesos de apoyo para asentar al esbirro");
                SkinnedMeshRenderer skin = model.GetComponentInChildren<SkinnedMeshRenderer>(true);
                Assert.IsNotNull(skin);
                Bounds bounds = skin.localBounds;
                if (bounds.size.sqrMagnitude < 1e-6f) bounds = skin.sharedMesh.bounds;
                Matrix4x4 toModel = Matrix4x4.identity;
                for (Transform t = skin.transform; t != null && t != model.transform; t = t.parent)
                    toModel = Matrix4x4.TRS(t.localPosition, t.localRotation, t.localScale) * toModel;
                Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 e = bounds.extents;
                    Vector3 corner = bounds.center + new Vector3(
                        (i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
                    Vector3 p = toModel.MultiplyPoint3x4(corner);
                    min = Vector3.Min(min, p);
                    max = Vector3.Max(max, p);
                }
                float rawHeight = max.y - min.y;
                Assert.Greater(rawHeight, 1f, "la malla debe dar una altura medible");
                float scale = tuning.visualHeight / rawHeight;
                Assert.Greater(scale, 0f);
                Assert.AreEqual(tuning.visualHeight, rawHeight * scale, 0.001f);
            }
            finally
            {
                Object.DestroyImmediate(model);
            }
        }
    }
}
