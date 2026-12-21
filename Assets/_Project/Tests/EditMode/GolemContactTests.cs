using System;
using ANDES.Colossus;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace ANDES.Tests
{
    public class GolemContactTests
    {
        // Reproduce el muestreo FBX y la compensación de altura de ColossusClips.Ground sin abrir escenas.
        static Vector3[] Sample(ColossusClips component, string field, float phase, out Transform[] frames)
        {
            var data = new SerializedObject(component);
            var model = (Animator)data.FindProperty("animator").objectReferenceValue;
            var combat = component.GetComponent<ColossusBody>().Combat;
            var clip = field switch
            {
                "leftTurnClip" => combat.leftTurnClip,
                "rightTurnClip" => combat.rightTurnClip,
                "alertClip" => combat.alertClip,
                _ => (AnimationClip)data.FindProperty(field).objectReferenceValue
            };
            Assert.IsNotNull(clip, field);
            var bones = data.FindProperty("skeleton");
            var map = data.FindProperty("groundBones");
            var points = data.FindProperty("groundPoints");
            frames = new Transform[bones.arraySize];
            for (int i = 0; i < frames.Length; ++i)
                frames[i] = (Transform)bones.GetArrayElementAtIndex(i).objectReferenceValue;
            clip.SampleAnimation(model.gameObject, clip.length * phase);
            var lowest = new Vector3[frames.Length];
            Array.Fill(lowest, Vector3.positiveInfinity);
            float ground = float.MaxValue;
            for (int i = 0; i < points.arraySize; i++)
            {
                int b = map.GetArrayElementAtIndex(i).intValue;
                Vector3 point = points.GetArrayElementAtIndex(i).vector3Value;
                Vector3 p = component.transform.InverseTransformPoint(frames[b].TransformPoint(point));
                ground = Mathf.Min(ground, p.y);
                if (p.y < lowest[b].y) lowest[b] = p;
            }
            for (int i = 0; i < lowest.Length; i++) lowest[i].y -= ground;
            return lowest;
        }

        internal static void AssertGroundedRest(ColossusClips clips)
        {
            var asleep = Sample(clips, "awakenClip", 0, out _);
            var standing = Sample(clips, "awakenClip", 1, out _);
            int head = (int)ColossusBone.Head;
            Assert.IsTrue(float.IsFinite(asleep[head].y));
            Assert.That(asleep[head].y, Is.InRange(0, standing[head].y));
            float belly = Mathf.Min(asleep[0].y, asleep[1].y, asleep[2].y);
            Assert.Less(belly, Mathf.Min(standing[0].y, standing[1].y, standing[2].y));
            Assert.IsTrue(Array.Exists(asleep, p => p.y == 0));
        }

        // El FBX sustituye a la IK procedural después de ApplyPose. Medir en el propio modelo la
        // bajada del borde de la pelvis con respecto al suelo durante el primer tercio de Sacudida.
        [Test]
        public void ShakeDropsThePelvisAtLeastOneMeterAtGameplayScale()
        {
            var go = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/_Project/Prefabs/Colossus/Colossus.prefab"));
            try
            {
                var clips = go.GetComponent<ColossusClips>();
                var upright = Sample(clips, "shakeClip", 0, out _);
                var lowered = Sample(clips, "shakeClip", 1f / 3, out _);
                int pelvis = (int)ColossusBone.Pelvis;
                // Sample trabaja en unidades del FBX. ColossusClips escala huesos y apoyos por igual.
                float scale = go.GetComponent<ColossusBody>().Tuning.Size;
                Assert.GreaterOrEqual((upright[pelvis].y - lowered[pelvis].y) * scale, 1f);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test]
        public void AlertRaisesTheHeadWithFiveFeetOnGround()
        {
            var go = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/_Project/Prefabs/Colossus/Colossus.prefab"));
            try
            {
                var clips = go.GetComponent<ColossusClips>();
                var start = Sample(clips, "alertClip", 0, out _);
                var raised = Sample(clips, "alertClip", .4f, out var frames);
                int head = (int)ColossusBone.Head;
                Assert.Greater(raised[head].y, start[head].y);
                foreach (var foot in go.GetComponent<ColossusBody>().Combat.feet)
                    Assert.Less(raised[Array.FindIndex(frames, t => t.name == foot.support)].y, .05f);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [TestCase("leftTurnClip")]
        [TestCase("rightTurnClip")]
        [TestCase("walkClip")]
        [TestCase("attackClip")]
        public void MarkerMatchesTheImportedSole(string field)
        {
            var go = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
                "Assets/_Project/Prefabs/Colossus/Colossus.prefab"));
            try
            {
                var data = go.GetComponent<ColossusBody>().Combat;
                var clips = go.GetComponent<ColossusClips>();
                var markers = field switch
                {
                    "walkClip" => data.feet,
                    "leftTurnClip" => data.Supports(new HuntSegment { Action = HuntAction.Turn, Turn = -1 }),
                    "rightTurnClip" => data.Supports(new HuntSegment { Action = HuntAction.Turn, Turn = 1 }),
                    _ => new[] { data.attacks[0].contact }
                };
                Assert.AreEqual(field == "attackClip" ? 1 : 5, markers.Length);
                if (field.EndsWith("TurnClip")) Assert.AreNotSame(data.feet, markers);
                foreach (FootContact foot in markers)
                {
                    var sampled = Sample(clips, field, foot.phase, out var frames);
                    int bone = Array.FindIndex(frames, t => t.name == foot.support);
                    Assert.GreaterOrEqual(bone, 0, foot.support);
                    Vector3 sole = sampled[bone];
                    Assert.Less(Vector2.Distance(foot.center, new Vector2(sole.x, sole.z)), 0.01f, foot.support);
                    Assert.Less(sole.y, 0.005f, foot.support);
                    if (field.EndsWith("TurnClip"))
                    {
                        var airborne = Sample(clips, field, Mathf.Repeat(foot.phase - .15f, 1f), out _);
                        Assert.Greater(airborne[bone].y, .1f, foot.support);
                    }
                }
            }
            finally { Object.DestroyImmediate(go); }
        }
    }
}
