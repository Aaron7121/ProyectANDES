using System.Collections.Generic;
using UnityEngine;

namespace ANDES.Encounter
{
    /// <summary>Lo que el coloso puede saber de un escalador en un frame: la entrada de sus sentidos (ADR-026).</summary>
    public struct ClimberSample
    {
        /// <summary>Centro del cuerpo en mundo.</summary>
        public Vector3 Center;

        /// <summary>Agarrado a una parte del coloso (no a una pared del escenario).</summary>
        public bool OnColossus;

        /// <summary>Incapacitado (vida a cero): el coloso no lo tiene en cuenta.</summary>
        public bool Down;
    }

    /// <summary>Dónde está el coloso y qué alcance tienen sus sentidos este frame, en mundo.</summary>
    public struct SenseOrigin
    {
        /// <summary>Posición de la cabeza y hacia dónde mira.</summary>
        public Vector3 Head, HeadForward;

        /// <summary>Centros de los puntos débiles.</summary>
        public IReadOnlyList<Vector3> WeakPoints;
    }

    /// <summary>
    /// Lo que el coloso percibe en un frame (ADR-026): cuántos escaladores entran en cada sentido. Es el resultado de
    /// «sensar» y la entrada de «pensar» (<see cref="ColossusBrain"/>).
    /// </summary>
    public struct ColossusPerception
    {
        /// <summary>Escaladores en juego (no incapacitados).</summary>
        public int Climbers;

        /// <summary>Cercanía (oído y olfato, GDD 5.1): a menos del radio de despertar de la cabeza.</summary>
        public int NearHead;

        /// <summary>Vista (alternativa del GDD 13): dentro del radio y del ángulo de visión de la cabeza.</summary>
        public int Seen;

        /// <summary>Tacto: agarrados a cualquier parte del coloso, lo sienten encima.</summary>
        public int OnBody;

        /// <summary>Tacto fino: agarrados a menos del radio de alerta de un punto débil.</summary>
        public int NearWeakPoint;

        /// <summary>Distancia del escalador más cercano a la cabeza (infinito sin escaladores).</summary>
        public float ClosestToHead;

        public override string ToString() =>
            $"{Climbers} en juego · {NearHead} cerca de la cabeza · {Seen} a la vista · {OnBody} encima · " +
            $"{NearWeakPoint} junto a un punto";
    }

    /// <summary>
    /// Sentidos del coloso (ADR-026): matemática pura, sin Unity Netcode, para probarla en EditMode. Cada sentido tiene su
    /// rango, como los sentidos de vista y oído de la percepción de Unreal: la cercanía es una esfera alrededor de la
    /// cabeza (el disparador del Despertar del GDD 5.1), la vista un cono (radio y medio ángulo) y el tacto lo que está
    /// agarrado al coloso, con un radio aparte alrededor de cada punto débil. Solo el anfitrión los usa: es dueño del
    /// coloso (ADR-002).
    /// </summary>
    public static class ColossusSenses
    {
        public static ColossusPerception Sense(IReadOnlyList<ClimberSample> climbers, in SenseOrigin origin,
            in ColossusMindParams m)
        {
            var p = new ColossusPerception { ClosestToHead = float.PositiveInfinity };
            if (climbers == null) return p;
            float near = m.AwakenRadius * m.AwakenRadius;
            float seeFar = m.VisionRadius * m.VisionRadius;
            float alert = m.WeakPointAlertRadius * m.WeakPointAlertRadius;
            foreach (ClimberSample c in climbers)
            {
                if (c.Down) continue;
                p.Climbers++;
                Vector3 toClimber = c.Center - origin.Head;
                float d2 = toClimber.sqrMagnitude;
                p.ClosestToHead = Mathf.Min(p.ClosestToHead, Mathf.Sqrt(d2));
                if (d2 <= near) p.NearHead++;
                if (m.UseVision && d2 <= seeFar && InCone(toClimber, origin.HeadForward, m.VisionHalfAngle)) p.Seen++;
                if (!c.OnColossus) continue;
                p.OnBody++;
                if (origin.WeakPoints == null) continue;
                foreach (Vector3 point in origin.WeakPoints)
                {
                    if ((c.Center - point).sqrMagnitude > alert) continue;
                    p.NearWeakPoint++;
                    break; // cada escalador cuenta una vez
                }
            }
            return p;
        }

        /// <summary>
        /// Dentro del cono de visión: el ángulo entre la mirada y la dirección al escalador no pasa del medio ángulo.
        /// Pegado a la cabeza, se ve.
        /// </summary>
        public static bool InCone(Vector3 toTarget, Vector3 forward, float halfAngle)
        {
            if (toTarget.sqrMagnitude < 1e-6f) return true;
            if (forward.sqrMagnitude < 1e-6f) return false;
            return Vector3.Angle(forward, toTarget) <= halfAngle;
        }
    }
}
