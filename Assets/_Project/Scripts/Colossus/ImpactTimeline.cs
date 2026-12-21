using System;
using System.Collections.Generic;
using ANDES.Core;
using UnityEngine;

namespace ANDES.Colossus
{
    public static class ImpactRules
    {
        // Saltar deja pasar la onda, nunca la pata. Estar agarrado o sobre el cuerpo protege de ambas.
        public static bool TryHit(ImpactProfile p, Vector3 point, Vector3 forward, IImpactTarget target,
            Transform root, float height, out ClimberHit hit, bool allowDirect = true)
        {
            hit = default;
            if (target.IsIncapacitated || target.Riding(root)) return false;
            Vector3 delta = target.ImpactCenter - point;
            if (Mathf.Abs(delta.y) > height) return false;
            delta.y = 0;
            float d = delta.magnitude;
            bool direct = allowDirect && d <= p.coreRadius;
            if (!direct && (!target.OnGround || d >= p.radius)) return false;
            float power = direct ? 1 : 1 - Mathf.InverseLerp(p.coreRadius, p.radius, d);
            hit = new ClimberHit
            {
                ClientId = target.OwnerClientId,
                Damage = direct ? p.directDamage : p.waveDamage * power,
                Push = (d < 1e-5f ? forward : delta / d) * (p.pushSpeed * power)
            };
            return true;
        }
    }

    // Una vez cruzado el frente, aterrizar o volver hacia el origen no genera un segundo contacto.
    public sealed class WaveCrossings
    {
        readonly HashSet<ulong> crossed = new();

        public bool Reached(in GroundImpact wave, double now, ulong id, Vector3 position)
        {
            if (now < wave.ContactTime || crossed.Contains(id)) return false;
            Vector3 delta = position - wave.Point;
            delta.y = 0;
            float radius = wave.FrontAt(now);
            return delta.sqrMagnitude <= radius * radius && crossed.Add(id);
        }
    }

    // La misma línea de tiempo local alimenta el aviso, los efectos y, solo en el anfitrión, el daño.
    // Una entrada se consume una vez incluso si el reloj se corrige o un frame cruza el contacto.
    sealed class ImpactTimeline
    {
        struct Pending
        {
            public double At, WarnAt;
            public GroundImpact Event;
            public ImpactProfile Profile;
            public bool Warned, Eligible, Launched;
            public WaveCrossings Crossings;
        }

        readonly List<Pending> upcoming = new();
        readonly Dictionary<ulong, double> protectedUntil = new();
        readonly Dictionary<ulong, double> joinedAt = new();

        public void Clear()
        {
            foreach (Pending p in upcoming)
                if (p.Warned) Publish(p.Event, ImpactStage.Cancel);
            upcoming.Clear();
            protectedUntil.Clear();
            joinedAt.Clear();
        }

        public void Add(ColossusBody body, uint id, Vector3 local, ImpactProfile profile, double at, float warning,
            float waveSpeed = 0, bool hasEcho = false, bool echo = false)
        {
            if (at <= body.SampleTime) return; // entrada tardía, no repetir el pasado
            upcoming.Add(new Pending
            {
                At = at, WarnAt = at - Math.Max(CombatSettings.MinWarning, warning), Profile = profile,
                Event = new GroundImpact
                {
                    Id = id, Source = body.NetworkObjectId, Point = body.transform.TransformPoint(local),
                    ContactTime = at, WaveSpeed = waveSpeed,
                    HasEcho = hasEcho, IsEcho = echo,
                    Strength = profile.strength * (echo ? body.Combat.echoFeedback : 1f), CoreRadius = profile.coreRadius,
                    Radius = Mathf.Max(profile.radius, profile.coreRadius)
                }
            });
        }

        public void Tick(ColossusBody body, bool applyDamage)
        {
            double now = body.SampleTime;
            if (applyDamage)
                foreach (IClimberView view in ClimberRegistry.All)
                    if (!joinedAt.ContainsKey(view.OwnerClientId)) joinedAt.Add(view.OwnerClientId, now);
            for (int i = upcoming.Count - 1; i >= 0; i--)
            {
                Pending p = upcoming[i];
                if (now < p.WarnAt) continue;
                if (!p.Launched && !p.Warned && now < p.At)
                {
                    p.Warned = true;
                    p.Event.Duration = (float)(p.At - now);
                    p.Eligible = p.Event.Duration >= CombatSettings.MinWarning;
                    Publish(p.Event, ImpactStage.Warn);
                    upcoming[i] = p;
                }
                if (now < p.At) continue;
                bool contact = !p.Launched;
                if (contact)
                {
                    p.Launched = true;
                    if (applyDamage && p.Event.WaveSpeed > 0) p.Crossings = new WaveCrossings();
                    Publish(p.Event, ImpactStage.Hit);
                    upcoming[i] = p;
                }
                if (now >= p.At + p.Event.TravelSeconds) upcoming.RemoveAt(i);
                if (!applyDamage || !p.Eligible) continue;
                foreach (IClimberView view in ClimberRegistry.All)
                {
                    if (view is not IImpactTarget target ||
                        p.At - joinedAt[view.OwnerClientId] < CombatSettings.MinWarning ||
                        p.Crossings != null && !p.Crossings.Reached(p.Event, now, view.OwnerClientId, target.ImpactCenter) ||
                        protectedUntil.TryGetValue(view.OwnerClientId, out double until) && now < until) continue;
                    if (!ImpactRules.TryHit(p.Profile, p.Event.Point, body.HuntForward, target, body.transform,
                        body.Combat.maxContactHeight, out ClimberHit hit, contact && !p.Event.IsEcho)) continue;
                    protectedUntil[hit.ClientId] = now + body.Combat.hitCooldown;
                    EventBus.Publish(hit);
                }
            }
        }

        static void Publish(GroundImpact data, ImpactStage stage)
        {
            data.Stage = stage;
            if (stage != ImpactStage.Warn) data.Duration = 0;
            EventBus.Publish(data);
        }
    }
}
