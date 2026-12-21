using System;
using ANDES.Colossus;
using UnityEngine;

namespace ANDES.Encounter
{
    // Solo anfitrión. La percepción propone un destino, este planificador compromete un tramo completo
    // (también sus huellas). No se persigue a un jugador después de anunciar la zona de impacto.
    public sealed class HuntPlanner
    {
        readonly Collider[] obstacles = new Collider[128];
        double readyAt, lastMassive = double.NegativeInfinity;
        bool tracking;

        public static float ApproachDistance(CombatSettings c, float distance, float size, bool focus)
        {
            if (!focus || c.attacks.Length == 0 || c.attacks[0]?.impact == null)
                return Mathf.Max(0, distance - c.haltDistance);
            GroundAttack front = c.attacks[0];
            float reach = front.contact.center.y * size;
            if (distance > reach + c.haltDistance) return distance - reach;
            if (distance >= reach - front.impact.radius * c.attackReach)
                return Mathf.Max(0, distance - c.haltDistance);

            // Ya está bajo el vientre. Llevar el apoyo trasero hasta su altura en vez de
            // detener la raíz sobre el jugador. La distancia sale del modelo de cada coloso.
            float rear = 0;
            foreach (FootContact foot in c.feet) rear = Mathf.Max(rear, -foot.center.y * size);
            return distance + rear;
        }

        // La elección depende del tramo, nunca del número de frames que tardó en confirmarse.
        public static void ScheduleWaves(ref HuntSegment leg, CombatSettings c, GroundAttack attack,
            uint seed, double deadline)
        {
            ImpactProfile profile = leg.Massive ? c.massive : attack.impact;
            float sweep = Mathf.Max(0, profile.radius - profile.coreRadius) / c.WaveSpeed;
            leg.Seconds = Mathf.Max(c.Horizon, Mathf.Max(attack.Length, attack.Windup + sweep));
            leg.EchoDelay = 0;
            if (!leg.Massive || ColossusRandom.Hash01(seed, (int)leg.Sequence) >= c.doubleWaveChance) return;
            float full = Mathf.Max(leg.Seconds, attack.Windup + c.WaveGap + sweep);
            if (leg.Start + full > deadline) return;
            leg.EchoDelay = c.WaveGap;
            leg.Seconds = full;
        }

        // Puede haber varios ciclos de marcha por tramo. Elegir el apoyo más certero de todos.
        public static double AimStomp(ref HuntSegment leg, CombatSettings c, Vector3 target, float stride,
            float size, double available)
        {
            FootContact[] supports = c.Supports(leg);
            float best = c.stomp.radius * c.attackReach;
            double chosen = double.PositiveInfinity;
            for (int i = 0; i < supports.Length; ++i)
            {
                FootContact foot = supports[i];
                for (int n = 0; leg.TryStep(foot.phase, stride, n, out double at); ++n)
                {
                    if (at < available) continue;
                    float miss = (target - leg.Contact(foot, at, size)).magnitude;
                    if (miss > best || miss == best && at >= chosen) continue;
                    best = miss;
                    chosen = at;
                    leg.Stomp = i + 1;
                    leg.StompCycle = n;
                }
            }
            return chosen;
        }

        public static bool MassiveDue(CombatSettings c, float aggression, float distance,
            double elapsed, double sinceLast)
        {
            if (double.IsPositiveInfinity(sinceLast))
                return distance >= c.openingRange || elapsed >= c.firstMassiveDelay;
            return sinceLast >= (aggression >= c.massiveThreshold ? c.enragedMassiveInterval : c.massiveInterval);
        }

        public void Reset()
        {
            readyAt = 0;
            lastMassive = double.NegativeInfinity;
            tracking = false;
        }

        public HuntSegment Plan(ColossusBody body, in HuntGoal goal, bool riders, double now)
        {
            CombatSettings c = body.Combat;
            HuntSegment prev = body.LastPlan;
            if (prev.Massive) lastMassive = prev.Start;
            double start = Math.Max(now + c.planLead, prev.End);
            var leg = new HuntSegment
            {
                Sequence = prev.Sequence + 1, Start = start, Seconds = c.Segment, Action = HuntAction.Wait,
                Heading = prev.EndHeading, From = prev.To, To = prev.To,
                WalkStart = prev.EndWalk, LookFrom = prev.LookTo
            };
            Vector3 target = body.transform.InverseTransformPoint(goal.Point);
            target.y = 0;
            Vector3 delta = target - leg.From;
            Vector3 forward = Quaternion.Euler(0, leg.Heading, 0) * Vector3.forward;
            float angle = Vector3.SignedAngle(forward, delta, Vector3.up);
            bool focus = goal.HasGoal && goal.Mode != HuntMode.Patrol;
            if (focus)
            {
                Transform head = body.Bone(ColossusBone.Head);
                float height = head != null ? head.position.y - goal.Point.y : 0;
                leg.LookTo = new Vector2(Mathf.Clamp(angle, -c.lookYaw, c.lookYaw),
                    Mathf.Clamp(Mathf.Atan2(height, delta.magnitude) * Mathf.Rad2Deg, 0, c.lookDown));
            }
            bool alert = focus && !tracking;
            tracking = focus;
            if (alert && c.alertSeconds > 0)
            {
                leg.Action = HuntAction.Alert;
                leg.Seconds = Mathf.Max(c.alertSeconds, c.Horizon);
                return leg;
            }

            // Una zona solo se puede anunciar si la pose que golpea estará al alcance real del objetivo.
            double shakeAt = body.CurrentShake.Next - c.shakeBuffer;
            float distance = delta.magnitude;
            // El primer golpe puede interceptar la aproximación. Después solo cuentan ataques confirmados.
            bool due = MassiveDue(c, goal.Aggression, distance, start - body.State.StartTime, start - lastMassive);
            if (goal.CanAttack && start >= readyAt)
            {
                for (int i = 0; i < c.attacks.Length; i++)
                {
                    GroundAttack attack = c.attacks[i];
                    if (attack == null || attack.impact == null || start + attack.Length > shakeAt) continue;
                    bool massive = due && i == 0;
                    // El golpe sigue siendo frontal. Solo su onda radial amenaza también la retaguardia.
                    if (!massive && Vector3.Dot(delta, forward) <= 0) continue;
                    ImpactProfile profile = massive ? c.massive : attack.impact;
                    Vector3 point = leg.Contact(attack.contact, start, body.Size);
                    if ((target - point).magnitude > profile.radius * c.attackReach) continue;
                    HuntSegment strike = leg;
                    strike.Massive = massive;
                    ScheduleWaves(ref strike, c, attack, body.State.Seed, shakeAt);
                    if (strike.End > shakeAt) continue;
                    leg = strike;
                    leg.Action = HuntAction.Attack;
                    leg.AttackIndex = i;
                    leg.LookTo = Vector2.zero;
                    readyAt = leg.End + Mathf.Lerp(c.attackCooldown, c.enragedCooldown, goal.Aggression);
                    return leg;
                }
            }

            if (!goal.HasGoal || leg.End > shakeAt) return leg;
            // Los avisos de los primeros pasos necesitan una ventana completa antes del inicio del tramo.
            leg.Start = prev.End >= now + c.Warning ? prev.End : now + c.Horizon;
            if (leg.End > shakeAt) return default;
            float speed = focus ? Mathf.Lerp(c.pursuitSpeed, c.enragedSpeed, goal.Aggression) : c.patrolSpeed;
            if (goal.Mode == HuntMode.Track && distance <= c.closeRange) speed = Mathf.Max(speed, c.closeSpeed);
            if (riders) speed = Mathf.Min(speed, body.Tuning.maxLinearSpeed);
            // Avanza hasta poner la pata delantera a su altura. Si ya pasó la pata, sigue cerrando
            // la distancia con los otros apoyos en lugar de retroceder para alinear otro ataque.
            float gap = ApproachDistance(c, distance, body.Size, focus);
            float advance = Mathf.Min(gap, leg.Seconds * speed);
            float yawRate = riders ? c.riderTurnSpeed : c.turnSpeed;
            float maxTurn = Mathf.Min(yawRate, body.Tuning.maxAngularSpeed / 1.5f) * leg.Seconds;
            float facing = Mathf.Clamp(angle, -maxTurn, maxTurn);
            if (Mathf.Abs(angle) <= c.walkAngle && advance > 0)
            {
                Vector3 dir = distance > 0 ? delta.normalized : forward;
                if (TrySteer(body, leg.From, dir, advance, out Vector3 end, out float correction))
                {
                    float adjusted = Mathf.DeltaAngle(0, angle + correction);
                    facing = Mathf.Clamp(adjusted, -maxTurn, maxTurn);
                    if (Mathf.Abs(adjusted) <= maxTurn)
                    {
                        leg.To = end;
                        leg.Action = HuntAction.Walk;
                        leg.Travel = Vector3.Distance(leg.From, end);
                    }
                }
            }
            leg.Turn = facing;
            if (focus) leg.LookTo.x = Mathf.Clamp(angle - facing, -c.lookYaw, c.lookYaw);
            if (leg.Action == HuntAction.Wait && Mathf.Abs(facing) > 0)
            {
                leg.Action = HuntAction.Turn;
                leg.Travel = Mathf.Abs(facing) * Mathf.Deg2Rad * c.turnStrideRadius;
            }

            if (goal.CanAttack && leg.Travel > 0)
            {
                double at = AimStomp(ref leg, c, target, body.HuntStride, body.Size, readyAt);
                if (leg.Stomp != 0)
                    readyAt = at + Mathf.Lerp(c.attackCooldown, c.enragedCooldown, goal.Aggression);
            }
            return leg;
        }

        bool TrySteer(ColossusBody body, Vector3 from, Vector3 direction, float distance,
            out Vector3 end, out float correction)
        {
            CombatSettings c = body.Combat;
            int steps = Mathf.FloorToInt(c.walkAngle / Mathf.Max(1, c.avoidanceDegrees));
            for (int k = 0; k <= steps * 2; ++k)
            {
                correction = ((k + 1) / 2) * (k % 2 == 0 ? -1 : 1) * c.avoidanceDegrees;
                Vector3 dir = Quaternion.Euler(0, correction, 0) * direction;
                // Recorta el avance en el borde sin desviar las huellas ni frenar un tramo antes.
                float radius = Mathf.Max(0, c.arenaRadius - c.clearance);
                float along = Vector3.Dot(from, dir);
                float limit = Mathf.Sqrt(Mathf.Max(0, along * along + radius * radius - from.sqrMagnitude)) - along;
                if (limit <= 0.001f) continue;
                end = from + dir * Mathf.Min(distance, limit);
                if (Free(body, from, end)) return true;
            }
            end = from;
            correction = 0;
            return false;
        }

        bool Free(ColossusBody body, Vector3 from, Vector3 to)
        {
            CombatSettings c = body.Combat;
            Vector3 start = body.transform.TransformPoint(from), end = body.transform.TransformPoint(to);
            float r = c.clearance;
            Vector3 half = new(r, r, r + Vector3.Distance(start, end) / 2);
            Vector3 center = (start + end) / 2 + Vector3.up * (r + c.obstacleProbeHeight);
            int n = Physics.OverlapBoxNonAlloc(center, half, obstacles, Quaternion.LookRotation(end - start),
                c.obstacles, QueryTriggerInteraction.Ignore);
            if (n == obstacles.Length) return false;
            for (int i = 0; i < n; ++i)
            {
                Collider obstacle = obstacles[i];
                if (obstacle.transform.IsChildOf(body.transform) ||
                    obstacle.GetComponentInParent<CharacterController>() != null) continue;
                // Si el prefab ya apareció solapado con el margen, permitir salir de él.
                if (obstacle.bounds.SqrDistance(end) <= obstacle.bounds.SqrDistance(start)) return false;
            }
            return true;
        }
    }
}
