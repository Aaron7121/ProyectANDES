using System;
using System.Collections.Generic;
using ANDES.Colossus;
using ANDES.Core;
using UnityEngine;

namespace ANDES.Encounter
{
    /// <summary>Ajustes de la persecución en Caos. El Despertar conserva sus propios sentidos.</summary>
    [Serializable]
    public sealed class HuntSettings
    {
        [Tooltip("Radio en metros alrededor del cuerpo. Permite oír a alguien detrás o tras una pared.")]
        [Min(0f)] public float proximity = 23f;
        [Min(0f)] public float sightRange = 52f;
        [Min(0f)] public float enragedSightRange = 85f;
        [Range(0f, 180f)] public float halfAngle = 75f;
        [Tooltip("Segundos mínimos de atención mientras todavía lo detecta.")]
        [Min(0f)] public float focusSeconds = 3f;
        [Tooltip("Metros de ventaja que debe sacar otro candidato para distraerlo.")]
        [Min(0f)] public float switchMargin = 5f;
        [Tooltip("Ventaja en metros de un objetivo con línea despejada.")]
        [Min(0f)] public float clearPathBonus = 8f;
        [Tooltip("Tras estos segundos de persecución continua, empieza a atender también a otros jugadores cercanos.")]
        [Min(0f)] public float pursuitSeconds = 12f;
        [Tooltip("Ventaja máxima en metros de un jugador que lleva tiempo sin ser perseguido.")]
        [Min(0f)] public float distractionBonus = 9f;
        [Min(0f)] public float memorySeconds = 5f;
        [Tooltip("En Caos, busca al jugador en tierra más próximo incluso fuera del cono. Sin detección no ataca.")]
        public bool persistentPursuit = true;
        [Range(0f, 1f)] public float aggressionPerRider = 0.08f;
        [Range(0f, 1f)] public float aggressionPerCharge = 0.12f;
        [Min(0f)] public float patrolRadius = 32f;
        [Min(0.1f)] public float patrolSeconds = 26f;
        [Min(0f)] public float patrolArrival = 4f;
    }

    public enum HuntMode : byte { Patrol, Search, Track }

    public struct HuntGoal
    {
        public HuntMode Mode;
        public ulong TargetId;
        public Vector3 Point;
        public bool HasGoal, CanAttack, Visible;
        public float Aggression;
    }

    public struct HuntContact
    {
        public ulong Id;
        public Vector3 Point;
        public bool Down, Riding, Blocked;
    }

    public struct HuntView
    {
        public Vector3 Center, Forward, Home;
        public uint Seed;
        public int Activated, Charging, PointCount;
    }

    /// <summary>Memoria exclusiva del anfitrión. Cada decisión alimenta un tramo de locomoción o un ataque.</summary>
    public sealed class HuntPerception
    {
        readonly List<HuntContact> contacts = new();
        readonly HashSet<int> activated = new();
        readonly Dictionary<ulong, double> lastPursued = new();
        readonly RaycastHit[] hits = new RaycastHit[64];
        HuntGoal last;
        double focusedAt, sensedAt, patrolUntil;
        int waypoint;

        public void Reset()
        {
            activated.Clear();
            lastPursued.Clear();
            last = default;
            focusedAt = sensedAt = patrolUntil = 0;
            waypoint = 0;
        }

        public HuntGoal Evaluate(ColossusBody body, WeakPoints points, double now, HuntSettings settings)
        {
            var view = new HuntView
            {
                Center = body.HuntPosition, Forward = body.HuntForward, Home = body.transform.position,
                Seed = body.State.Seed, PointCount = points != null ? points.Count : 0,
            };
            for (int i = 0; i < view.PointCount; i++)
            {
                WeakPointState state = points[i];
                if (state.IsActiveAt(now)) activated.Add(i);
                if (state.Stage == WeakPointStage.Charging) view.Charging++;
            }
            // Cada punto distinto aumenta la alerta hasta el reinicio, aunque venza su ventana de sincronía.
            view.Activated = activated.Count;

            Transform head = body.Bone(ColossusBone.Head);
            Vector3 eye = head != null ? head.position : view.Center;
            float range = Mathf.Max(settings.proximity, Mathf.Max(settings.sightRange, settings.enragedSightRange));
            contacts.Clear();
            var climbers = ClimberRegistry.All;
            for (int i = 0; i < climbers.Count; i++)
            {
                IClimberView climber = climbers[i];
                if (climber.IsIncapacitated) continue;
                var target = climber as IImpactTarget;
                bool riding = ClimberRegistry.OnBody(climber, body.transform);
                Vector3 point = target != null ? target.ImpactCenter : climber.BodyCenter;
                bool blocked = !riding && (view.Center - point).sqrMagnitude <= range * range &&
                    Obstructed(eye, point, body.transform, (climber as Component)?.transform);
                contacts.Add(new HuntContact { Id = climber.OwnerClientId, Point = point, Riding = riding, Blocked = blocked });
            }
            return Choose(view, contacts, now, settings);
        }

        bool Obstructed(Vector3 eye, Vector3 point, Transform body, Transform target)
        {
            Vector3 delta = point - eye;
            if (delta.sqrMagnitude < 1e-6f) return false;
            int count = Physics.RaycastNonAlloc(eye, delta.normalized, hits, delta.magnitude,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Transform t = hits[i].collider.transform;
                if (t.IsChildOf(body) || (target != null && t.IsChildOf(target))) continue;
                return true;
            }
            return count == hits.Length; // Si faltan resultados, no autorizar un golpe a ciegas.
        }

        /// <summary>Selecciona sin consultar física. Buscar un objetivo no da permiso para atacarlo.</summary>
        public HuntGoal Choose(in HuntView view, IReadOnlyList<HuntContact> players, double now, HuntSettings settings)
        {
            int riders = 0;
            for (int i = 0; i < players.Count; i++)
                if (players[i].Riding && !players[i].Down) riders++;
            float aggression = Mathf.Clamp01((float)view.Activated / Mathf.Max(1, view.PointCount - 1) +
                riders * settings.aggressionPerRider + view.Charging * settings.aggressionPerCharge);
            float sight = Mathf.Lerp(settings.sightRange, settings.enragedSightRange, aggression);
            bool remembered = false;
            float best = float.PositiveInfinity;
            HuntGoal next = default;
            HuntGoal search = default;
            float nearest = float.PositiveInfinity;
            for (int i = 0; i < players.Count; i++)
            {
                HuntContact player = players[i];
                if (player.Down || player.Riding) continue;
                bool same = last.HasGoal && last.Mode != HuntMode.Patrol && player.Id == last.TargetId;
                remembered |= same;
                Vector3 delta = player.Point - view.Center;
                float distance = delta.magnitude;
                delta.y = 0f; // Ángulo horizontal del cuerpo. La línea de visión sale de la cabeza.
                bool seen = !player.Blocked && distance <= sight &&
                    ColossusSenses.InCone(delta, view.Forward, settings.halfAngle);
                if (!seen && distance > settings.proximity)
                {
                    if (settings.persistentPursuit &&
                        (distance < nearest || distance == nearest && player.Id < search.TargetId))
                    {
                        nearest = distance;
                        search = new HuntGoal { HasGoal = true, Mode = HuntMode.Search,
                            Point = player.Point, TargetId = player.Id };
                    }
                    continue;
                }

                float score = distance - (player.Blocked ? 0f : settings.clearPathBonus) -
                    (same ? settings.switchMargin : 0f);
                if (!same && last.Mode == HuntMode.Track && now - focusedAt >= settings.pursuitSeconds &&
                    (!lastPursued.TryGetValue(player.Id, out double previous) || now - previous >= settings.pursuitSeconds))
                    score -= settings.distractionBonus;
                if (same && now - focusedAt < settings.focusSeconds) score = float.NegativeInfinity;
                if (score > best || (score == best && player.Id >= next.TargetId)) continue;
                best = score;
                next = new HuntGoal
                {
                    HasGoal = true, Mode = HuntMode.Track, Point = player.Point, TargetId = player.Id,
                    Visible = seen, CanAttack = !player.Blocked,
                };
            }
            if (next.HasGoal)
            {
                if (last.Mode != HuntMode.Track || last.TargetId != next.TargetId) focusedAt = now;
                lastPursued[next.TargetId] = now;
                sensedAt = now;
            }
            else if (search.HasGoal) next = search;
            else if (remembered && now - sensedAt < settings.memorySeconds)
            {
                next = last;
                next.Mode = HuntMode.Search;
                next.Visible = next.CanAttack = false;
            }
            else
            {
                next = last;
                if (!last.HasGoal || last.Mode != HuntMode.Patrol || now >= patrolUntil ||
                    Vector3.Distance(view.Center, last.Point) <= settings.patrolArrival)
                {
                    // La semilla elige el primer rumbo. El ángulo áureo evita repetir un circuito corto.
                    float angle = (view.Seed % 360 + waypoint++ * 137.50776f) * Mathf.Deg2Rad;
                    next = new HuntGoal
                    {
                        HasGoal = true, Mode = HuntMode.Patrol,
                        Point = view.Home + new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * settings.patrolRadius,
                    };
                    patrolUntil = now + settings.patrolSeconds;
                }
            }
            next.Aggression = aggression;
            last = next;
            return next;
        }
    }
}
