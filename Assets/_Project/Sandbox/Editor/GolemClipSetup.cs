using System;
using System.Collections.Generic;
using System.Linq;
using ANDES.Colossus;
using UnityEditor;
using UnityEngine;

namespace ANDES.Sandbox
{
    // Recalibra los FBX del gólem sin reconstruir el prefab ni tocar las escenas.
    public static class GolemClipSetup
    {
        const string Folder = "Assets/_Project/Art/Titans/Golem";
        const string Prefab = "Assets/_Project/Prefabs/Colossus/Colossus.prefab";

        static AnimationClip Load(string name)
        {
            var clip = AssetDatabase.LoadAllAssetsAtPath($"{Folder}/Golem@{name}.fbx")
                .OfType<AnimationClip>().Single(c => !c.name.StartsWith("__preview"));
            if (clip.length <= 0 || clip.empty) throw new InvalidOperationException(name);
            return clip;
        }

        [MenuItem("ANDES/Coloso/Calibrar los siete clips del gólem")]
        public static void Apply()
        {
            var go = PrefabUtility.LoadPrefabContents(Prefab);
            try
            {
                var tuning = go.GetComponent<ColossusBody>().Tuning;
                var source = new SerializedObject(go.GetComponent<ColossusClips>());
                var model = (Animator)source.FindProperty("animator").objectReferenceValue;
                var bones = source.FindProperty("skeleton");
                var map = source.FindProperty("groundBones");
                var points = source.FindProperty("groundPoints");
                var frames = new Transform[bones.arraySize];
                for (int i = 0; i < frames.Length; ++i)
                    frames[i] = (Transform)bones.GetArrayElementAtIndex(i).objectReferenceValue;
                AnimationClip Bound(string field, string name)
                {
                    var clip = Load(name);
                    if (source.FindProperty(field).objectReferenceValue != clip)
                        throw new InvalidOperationException($"Revisar el enlace de {name} al prefab.");
                    return clip;
                }
                var walk = Bound("walkClip", "Caminar");
                var attack = Bound("attackClip", "Ataque1");
                var awaken = Bound("awakenClip", "Despertar");
                var shake = Bound("shakeClip", "Sacudida");
                var alert = Load("Alerta");
                var left = Load("GiroIzquierda");
                var right = Load("GiroDerecha");

                // El montador aproxima la envolvente con 26 direcciones. Añadir solo los extremos
                // que faltan para estas poses, una vez en el editor. Nunca guardar la pose muestreada.
                var skin = go.GetComponentInChildren<SkinnedMeshRenderer>();
                var mesh = skin.sharedMesh;
                var vertices = mesh.vertices;
                var weights = mesh.boneWeights;
                var bind = mesh.bindposes;
                var joints = skin.bones;
                var candidates = new List<Vector3>[frames.Length];
                var known = new HashSet<(int, Vector3)>();
                for (int i = 0; i < points.arraySize; i++)
                    known.Add((map.GetArrayElementAtIndex(i).intValue, points.GetArrayElementAtIndex(i).vector3Value));
                for (int i = 0; i < vertices.Length; ++i)
                {
                    int slot = weights[i].boneIndex0;
                    int bone = Array.IndexOf(frames, joints[slot]);
                    if (bone < 0 || !frames[bone].name.EndsWith("Lower")) continue;
                    candidates[bone] ??= new List<Vector3>();
                    candidates[bone].Add(bind[slot].MultiplyPoint3x4(vertices[i]));
                }
                var additions = new List<(int bone, Vector3 point)>();
                var snapshot = frames.Select(t => (t.localPosition, t.localRotation, t.localScale)).ToArray();
                foreach (var clip in new[] { walk, attack, alert, left, right, awaken, shake })
                {
                    int count = Mathf.RoundToInt(clip.length * clip.frameRate);
                    for (int frame = 0; frame <= count; ++frame)
                    {
                        clip.SampleAnimation(model.gameObject, clip.length * frame / count);
                        for (int b = 0; b < frames.Length; b++)
                        {
                            if (candidates[b] == null) continue;
                            Vector3 up = frames[b].localToWorldMatrix.GetRow(1);
                            Vector3 low = default;
                            float h = float.MaxValue;
                            foreach (var v in candidates[b])
                            {
                                float y = Vector3.Dot(up, v);
                                if (y < h) { h = y; low = v; }
                            }
                            if (known.Add((b, low))) additions.Add((b, low));
                        }
                    }
                }
                foreach (var extra in additions)
                {
                    int i = points.arraySize;
                    points.arraySize = map.arraySize = i + 1;
                    points.GetArrayElementAtIndex(i).vector3Value = extra.point;
                    map.GetArrayElementAtIndex(i).intValue = extra.bone;
                }

                FootContact Contact(AnimationClip clip, string support, float phase)
                {
                    int index = Array.FindIndex(frames, x => x.name == support);
                    clip.SampleAnimation(model.gameObject, clip.length * phase);
                    Vector3 sole = Vector3.positiveInfinity;
                    float ground = float.MaxValue;
                    for (int i = 0; i < points.arraySize; ++i)
                    {
                        int bone = map.GetArrayElementAtIndex(i).intValue;
                        var p = frames[bone].TransformPoint(points.GetArrayElementAtIndex(i).vector3Value);
                        p = go.transform.InverseTransformPoint(p);
                        ground = Mathf.Min(ground, p.y);
                        if (bone == index && p.y < sole.y) sole = p;
                    }
                    Debug.Log($"[Apoyo] {clip.name} {support} {phase} altura {sole.y - ground:F5}");
                    if (!float.IsFinite(sole.y) || sole.y - ground > 0.005f)
                        throw new InvalidOperationException($"{clip.name} {support} {phase} a {sole.y - ground} m");
                    return new FootContact(support, phase, sole.x, sole.z);
                }

                // Fases de aterrizaje en los ciclos de 135 y 100 fotogramas exportados desde Blender.
                FootContact[] Cycle(AnimationClip clip, float fl, float fr, float fc, float hl, float hr) => new[]
                {
                    Contact(clip, "FrontLeftLower", fl), Contact(clip, "FrontRightLower", fr),
                    Contact(clip, "FrontCenterLower", fc), Contact(clip, "HindLeftLower", hl),
                    Contact(clip, "HindRightLower", hr)
                };
                var steps = Cycle(walk, 1, .2f, .6f, .4f, .8f);
                var leftSteps = Cycle(left, .95f, .15f, .55f, .35f, .75f);
                var rightSteps = Cycle(right, .15f, .95f, .55f, .75f, .35f);
                var strike = Contact(attack, "FrontCenterLower", 160f / 270);
                if (additions.Count > 0)
                {
                    for (int i = 0; i < frames.Length; ++i)
                    {
                        frames[i].SetLocalPositionAndRotation(snapshot[i].localPosition, snapshot[i].localRotation);
                        frames[i].localScale = snapshot[i].localScale;
                    }
                    source.ApplyModifiedPropertiesWithoutUndo();
                    PrefabUtility.SaveAsPrefabAsset(go, Prefab);
                }
                Undo.RecordObject(tuning, "Calibrar animaciones del gólem");
                var combat = tuning.combat;
                combat.alertClip = alert;
                combat.leftTurnClip = left;
                combat.rightTurnClip = right;
                combat.leftTurnFeet = leftSteps;
                combat.rightTurnFeet = rightSteps;
                combat.feet = steps;
                combat.attacks[0].contact = strike;
                // Un ciclo de reposicionamiento corresponde a 14 grados en Blender.
                combat.turnStrideRadius = source.FindProperty("strideMeters").floatValue * tuning.Size /
                    (14f * Mathf.Deg2Rad);
                EditorUtility.SetDirty(tuning);
                AssetDatabase.SaveAssetIfDirty(tuning);
                Debug.Log($"[GolemClipSetup] 7 clips, 15 apoyos y golpe en {strike.center}");
            }
            finally { PrefabUtility.UnloadPrefabContents(go); }
        }
    }
}
