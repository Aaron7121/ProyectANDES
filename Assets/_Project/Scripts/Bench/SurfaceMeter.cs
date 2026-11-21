using System;
using System.Collections.Generic;
using ANDES.Colossus;
using ANDES.Player;
using UnityEngine;

namespace ANDES.Bench
{
    /// <summary>
    /// Una pieza rígida de una base móvil (S3 · C1, issue #64): el transform en cuyo espacio se agarra el escalador (una
    /// pared de la superficie del S2, un hueso del coloso) y las esquinas de sus cajas en ese espacio.
    /// </summary>
    public sealed class SurfacePart
    {
        public readonly IMovingBase Base;
        public readonly Transform Frame;
        public readonly string Name;

        /// <summary>Esquinas de sus cajas, en el espacio de <see cref="Frame"/>.</summary>
        public readonly Vector3[] Corners;

        /// <summary>Lo más rápido que los topes de la base dejan ir a su esquina más rápida, en m/s.</summary>
        public readonly float Cap;

        Matrix4x4 last;
        bool hasLast;

        public SurfacePart(IMovingBase movingBase, Transform frame, string name, Vector3[] corners, float cap)
        {
            Base = movingBase;
            Frame = frame;
            Name = name;
            Corners = corners;
            Cap = cap;
        }

        /// <summary>
        /// Metros que recorrió en mundo su esquina más rápida desde la llamada anterior. Devuelve false la primera vez,
        /// cuando aún no hay con qué comparar.
        /// </summary>
        public bool Step(out float displacement)
        {
            Matrix4x4 now = Frame.localToWorldMatrix;
            bool had = hasLast;
            displacement = had ? SurfaceMeter.MaxDisplacement(last, now, Corners) : 0f;
            last = now;
            hasLast = true;
            return had;
        }
    }

    /// <summary>
    /// Saltos de las bases móviles y de la hora del servidor (S3 · C1, issue #64). Sustituye al aviso que llevaba
    /// <see cref="MovingBody"/> en el S2, para medir igual cualquier base: la superficie del S2 y cada hueso del coloso.
    /// Las bases se colocan con la hora del servidor (ADR-002), así que si la hora salta, saltan con ella.
    /// </summary>
    public static class SurfaceMeter
    {
        /// <summary>Mayor distancia que recorre en mundo una esquina entre dos poses de la pieza.</summary>
        public static float MaxDisplacement(in Matrix4x4 before, in Matrix4x4 after, Vector3[] corners)
        {
            float worst = 0f;
            foreach (Vector3 c in corners)
                worst = Mathf.Max(worst, Vector3.Distance(before.MultiplyPoint3x4(c), after.MultiplyPoint3x4(c)));
            return worst;
        }

        /// <summary>
        /// Metros por encima de los cuales un frame de <paramref name="dt"/> segundos es un salto de una pieza con tope
        /// <paramref name="cap"/>: el doble de lo que dejan los topes más 1 cm, el criterio que usaba MovingBody en el S2.
        /// </summary>
        public static float JumpThreshold(float cap, float dt) =>
            BenchCriteria.JerkFactor * cap * dt + BenchCriteria.SurfaceJumpToleranceMeters;

        public static bool IsJump(float displacement, float cap, float dt) =>
            dt > 0f && displacement > JumpThreshold(cap, dt);

        /// <summary>
        /// La hora del servidor saltó en un frame: avanzó más del doble de lo que pasó en esta máquina, o retrocedió. NGO
        /// la avanza con el mismo <c>Time.unscaledDeltaTime</c> (<c>NetworkTimeSystem.UpdateTime</c>) y solo se separa de
        /// él al corregirla: poco a poco, un 1 % (<c>clockAdjustmentRatio</c>), o de golpe si el desfase pasa de
        /// <c>clockHardResetSeconds</c>. Solo lo segundo se ve como salto.
        /// </summary>
        public static bool IsClockJump(double serverStep, float dt) =>
            dt > 0f && Math.Abs(serverStep - dt) > (BenchCriteria.JerkFactor - 1f) * dt + BenchCriteria.ClockToleranceSeconds;

        /// <summary>
        /// Piezas de una base: una por cada superficie escalable distinta (<see cref="IClimbSurface.Frame"/>), con las
        /// cajas que cuelgan de ella hasta la siguiente superficie. Sin superficies, la base entera es una pieza.
        /// </summary>
        public static List<SurfacePart> Discover(IMovingBase movingBase)
        {
            var parts = new List<SurfacePart>();
            Transform root = movingBase?.Root;
            if (root == null) return parts;

            var corners = new Dictionary<Transform, List<Vector3>>();
            var frames = new List<Transform>();
            foreach (IClimbSurface surface in root.GetComponentsInChildren<IClimbSurface>(true))
            {
                Transform frame = surface.Frame;
                if (frame == null || corners.ContainsKey(frame)) continue;
                corners.Add(frame, new List<Vector3>());
                frames.Add(frame);
            }
            if (frames.Count == 0)
            {
                corners.Add(root, new List<Vector3>());
                frames.Add(root);
            }

            var world = new List<Vector3>(8);
            foreach (Collider c in root.GetComponentsInChildren<Collider>(true))
            {
                Transform owner = Owner(c.transform, corners, root);
                if (owner == null) continue;
                world.Clear();
                WorldCorners(c, world);
                foreach (Vector3 p in world) corners[owner].Add(owner.InverseTransformPoint(p));
            }

            foreach (Transform frame in frames)
            {
                List<Vector3> local = corners[frame];
                if (local.Count == 0) local.Add(Vector3.zero); // sin cajas: su origen
                float cap = 0f;
                foreach (Vector3 p in local) cap = Mathf.Max(cap, movingBase.PointSpeedCap(frame.TransformPoint(p)));
                string name = frame == root ? root.name : $"{root.name}/{frame.name}";
                parts.Add(new SurfacePart(movingBase, frame, name, local.ToArray(), cap));
            }
            return parts;
        }

        // La superficie más cercana por encima en la jerarquía, sin salir de la base.
        static Transform Owner(Transform t, Dictionary<Transform, List<Vector3>> frames, Transform root)
        {
            for (; t != null; t = t.parent)
            {
                if (frames.ContainsKey(t)) return t;
                if (t == root) return null;
            }
            return null;
        }

        // Esquinas en mundo: las de la caja orientada si es un BoxCollider (no depende de la física, vale en EditMode) y,
        // si no, las de sus límites.
        static void WorldCorners(Collider c, List<Vector3> result)
        {
            if (c is BoxCollider box)
            {
                Vector3 half = box.size * 0.5f;
                for (int i = 0; i < 8; i++)
                {
                    var local = new Vector3((i & 1) == 0 ? -half.x : half.x, (i & 2) == 0 ? -half.y : half.y,
                        (i & 4) == 0 ? -half.z : half.z);
                    result.Add(box.transform.TransformPoint(box.center + local));
                }
                return;
            }
            Bounds b = c.bounds;
            for (int i = 0; i < 8; i++)
                result.Add(new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y,
                    (i & 4) == 0 ? b.min.z : b.max.z));
        }
    }
}
