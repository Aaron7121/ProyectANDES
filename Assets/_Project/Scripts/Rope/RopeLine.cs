using System.Collections.Generic;
using ANDES.Player;
using UnityEngine;

namespace ANDES.Rope
{
    /// <summary>
    /// La cuerda de un atado tal como se ve, solo local (S4 · B5, issue #88; CLAUDE.md: la cuerda no viaja por la red). Va
    /// del ancla por los apoyos donde rodea al coloso o una pared (<see cref="RopeWrap"/>) hasta el escalador: recta entre
    /// apoyos, y el último tramo, el libre, simulado con verlet para que cuelgue y se balancee. En el dueño los apoyos son
    /// los de su motor (los que cumple); en las copias, cada máquina los calcula con lo que ve. Como el ancla la recoge
    /// sola, cuelga poco: tensa si está colgado y, si no, con la holgura del ancla. Sus puntos no atraviesan el coloso.
    /// <para>Se lee sin color (GDD 8): en los últimos segundos del ancla la cuerda late y engorda; al tensarse en una caída
    /// da un tirón visible; quien sostiene la cordada lleva encima el texto «Sostiene».</para>
    /// </summary>
    sealed class RopeLine
    {
        const float Damping = 0.985f;
        const float SnapSeconds = 0.3f;

        readonly PitonTuning tuning;
        readonly GameObject root;
        readonly LineRenderer line;
        readonly Transform label;
        readonly TextMesh text;
        readonly RopeWrap ownWrap = new();
        readonly Vector3[] points;
        readonly Vector3[] previous;
        readonly List<Vector3> path = new();
        bool live;
        float snapUntil;
        Vector3 lastEnd;
        Vector3 lastAnchor;
        Transform lastClimber;
        bool hasLastEnd;

        public RopeLine(PitonTuning tuning)
        {
            this.tuning = tuning;
            root = new GameObject("Cuerda") { layer = PitonVisual.IgnoreRaycastLayer };
            line = PitonVisual.NewLine("Línea", root.transform, true);
            label = PitonVisual.NewLabel("Sostiene", root.transform, out text);
            text.text = "Sostiene";
            int segments = Mathf.Max(2, tuning.ropeSegments);
            points = new Vector3[segments + 1];
            previous = new Vector3[segments + 1];
        }

        /// <summary>
        /// Dibuja la cuerda para este frame, del ancla en <paramref name="anchor"/> a donde la lleva el escalador en
        /// <paramref name="end"/> (las manos colgado, la cadera si no). <paramref name="wrap"/>: los apoyos del motor del
        /// dueño, o null para que esta cuerda los calcule con <paramref name="settings"/> sin contar el cuerpo de
        /// <paramref name="climber"/>. <paramref name="slack"/>: metros que cuelga además de la distancia, sin pasar de su
        /// largo. <paramref name="remaining"/>: segundos que le quedan al ancla (o de resistencia a la cuerda entre
        /// compañeros); <paramref name="holding"/>: alguien sostiene la cordada, marcado sobre <paramref name="end"/> o, con
        /// <paramref name="labelAtAnchor"/>, sobre <paramref name="anchor"/> (el compañero que hace de ancla).
        /// <paramref name="length"/>: largo de esta cuerda; 0, el de la del ancla. <paramref name="partner"/>: el compañero
        /// que hace de ancla, si la cuerda va entre dos escaladores (se mueven los dos extremos).
        /// </summary>
        public void Show(Vector3 anchor, Vector3 end, RopeWrap wrap, in RopeWrapSettings settings, Transform climber,
                         float slack, float remaining, bool holding, float deltaTime, Camera view, float length = 0f,
                         bool labelAtAnchor = false, Transform partner = null)
        {
            float ropeLength = length > 0f ? length : tuning.ropeLength;
            // Entre compañeros, el extremo del ancla puede pasar a ser el otro (en medio de una cordada, al cambiar de
            // vecino): son los mismos apoyos, al revés.
            if (partner != null && hasLastEnd && lastClimber != climber && lastClimber == partner)
            {
                ownWrap.Reverse();
                (lastEnd, lastAnchor) = (lastAnchor, lastEnd);
                System.Array.Reverse(points);
                System.Array.Reverse(previous);
            }
            if (wrap != null)
            {
                if (partner != null) ownWrap.CopyFrom(wrap, false); // por si el tramo deja de ser el de su motor
            }
            else
            {
                if (partner != null)
                    ownWrap.Update(anchor, hasLastEnd ? lastAnchor : anchor, end, hasLastEnd ? lastEnd : end, settings,
                                   climber, partner);
                else ownWrap.Update(anchor, end, hasLastEnd ? lastEnd : end, settings, climber);
                wrap = ownWrap;
            }
            lastEnd = end;
            lastAnchor = anchor;
            lastClimber = climber;
            hasLastEnd = true;

            Vector3 start = wrap.Last(anchor);
            float distance = Vector3.Distance(start, end);
            float free = Mathf.Max(distance, Mathf.Min(ropeLength - wrap.FixedLength(anchor), distance + slack));
            Simulate(start, end, free, deltaTime, settings, climber);

            path.Clear();
            path.Add(anchor);
            for (int i = 0; i < wrap.Count; i++) path.Add(wrap.PointAt(i));
            for (int i = 1; i < points.Length; i++) path.Add(points[i]);
            line.positionCount = path.Count;
            for (int i = 0; i < path.Count; i++) line.SetPosition(i, path[i]);

            Color color = PitonVisual.Tint(tuning, remaining, out float pulse);
            float width = tuning.ropeWidth * (1f + 0.6f * pulse);
            if (Time.time < snapUntil) width *= 2f; // el tirón de la caída
            line.widthMultiplier = width;
            line.startColor = color;
            line.endColor = color;

            label.gameObject.SetActive(holding);
            if (holding)
            {
                label.position = (labelAtAnchor ? anchor : end) + Vector3.up * 0.9f;
                if (view != null) label.rotation = Quaternion.LookRotation(view.transform.forward, view.transform.up);
                text.color = tuning.ropeColor;
            }
        }

        /// <summary>
        /// Entre compañeros: la cuerda, tal como se ve aquí, descansa en una arista por encima de los dos
        /// (<see cref="RopeWrap.Rests"/>).
        /// </summary>
        public bool OverEdge(float tolerance) => hasLastEnd && ownWrap.Rests(lastAnchor, lastEnd, tolerance);

        /// <summary>Entre compañeros: los apoyos por los que pasa, y si van hacia <paramref name="climber"/> o al revés.</summary>
        public RopeWrap WrapToward(Transform climber, out bool reversed)
        {
            reversed = lastClimber != climber;
            return ownWrap;
        }

        /// <summary>La cuerda se tensó al parar una caída (evento replicado): tirón visible y el tramo libre recto.</summary>
        public void Snap()
        {
            snapUntil = Time.time + SnapSeconds;
            if (!live) return;
            Vector3 a = points[0], b = points[^1];
            for (int i = 1; i < points.Length - 1; i++)
            {
                points[i] = Vector3.Lerp(a, b, i / (float)(points.Length - 1));
                previous[i] = points[i];
            }
        }

        public void Destroy()
        {
            if (root != null) Object.Destroy(root);
        }

        /// <summary>Sale del pool de <see cref="Pitons"/> (ADR-027): se enciende para un atado nuevo.</summary>
        public void Acquire()
        {
            if (root != null) root.SetActive(true);
        }

        /// <summary>
        /// Vuelve al pool (ADR-027): se apaga y olvida el atado anterior (el verlet, los apoyos y el tirón), para que la
        /// próxima vez empiece recta desde el ancla nueva y no desde donde quedó la otra cuerda.
        /// </summary>
        public void Release()
        {
            live = false;
            hasLastEnd = false;
            lastClimber = null;
            snapUntil = 0f;
            ownWrap.Clear();
            path.Clear();
            if (line != null) line.positionCount = 0;
            if (root != null) root.SetActive(false);
        }

        // Verlet del tramo libre con los extremos fijos: el último apoyo (o el ancla) y el escalador. El largo de cada
        // tramo es el que queda de cuerda repartido, o la distancia si alguna copia remota la estira un poco (la regla la
        // cumple el dueño). Si el apoyo cambia, el primer punto salta a él y la restricción arrastra los demás. Al final,
        // el punto que en este frame tocaría el coloso (o una pared) se queda sobre él y sin velocidad.
        void Simulate(Vector3 start, Vector3 end, float free, float deltaTime, in RopeWrapSettings settings,
                      Transform climber)
        {
            int last = points.Length - 1;
            if (!live)
            {
                for (int i = 0; i <= last; i++)
                {
                    points[i] = Vector3.Lerp(start, end, i / (float)last);
                    previous[i] = points[i];
                }
                live = true;
            }
            float dt = Mathf.Min(deltaTime, 1f / 30f);
            Vector3 fall = Physics.gravity * (dt * dt);
            for (int i = 1; i < last; i++)
            {
                Vector3 p = points[i];
                points[i] += (p - previous[i]) * Damping + fall;
                previous[i] = p;
            }
            points[0] = start;
            points[last] = end;
            float segment = free / last;
            for (int k = 0; k < tuning.ropeIterations; k++)
            {
                for (int i = 0; i < last; i++)
                {
                    Vector3 delta = points[i + 1] - points[i];
                    float d = delta.magnitude;
                    if (d <= segment || d < 1e-5f) continue; // la cuerda se afloja, no se estira
                    Vector3 fix = delta * ((d - segment) / d);
                    if (i == 0) points[i + 1] -= fix;
                    else if (i + 1 == last) points[i] += fix;
                    else
                    {
                        points[i] += fix * 0.5f;
                        points[i + 1] -= fix * 0.5f;
                    }
                }
            }
            for (int i = 1; i < last; i++)
            {
                if (!RopeWrap.Sweep(previous[i], points[i], settings, climber, out RaycastHit hit)) continue;
                points[i] = hit.point + hit.normal * settings.Offset;
                previous[i] = points[i];
            }
        }
    }
}
