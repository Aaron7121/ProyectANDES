using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Coronar (fase 5 del plan de animación, 25 dic 2026): pasar por encima de un borde, o levantarse de algo pisable a lo que
    /// iba agarrado, dura un momento en vez de ser un salto de la raíz. El recorrido va en el espacio local de lo agarrado,
    /// así que acompaña al coloso, y se replica como cualquier otra pose. Solo con <see cref="ClimbTuning.mantleSeconds"/>
    /// mayor que cero; con 0 la raíz pasa arriba de golpe, como antes.
    /// <para>Se corona escalando y también corriendo o en el aire, sin agarrarse, al llegar a un borde
    /// (<see cref="LedgeProbe"/>; Joel, 25 dic 2026). Solo con <see cref="ClimbTuning.ledgeMaxHeight"/> mayor que cero.</para>
    /// </summary>
    public partial class ClimberMotor
    {
        const float LedgeMinInput = 0.5f;  // inclinación del stick para subir solo
        const float GiveSeconds = 0.16f;   // lo que tardan los brazos en parar la velocidad vertical que traía
        const float MinApproachSeconds = 0.08f, ApproachShare = 0.6f;

        ClimbAnchor mantleFrom, mantleTo;
        float mantleTime, mantleSeconds, mantleStart, mantleExit;
        bool mantleLying;

        // Llegar al borde: lo que falta hasta la cara, en el espacio local de la superficie, y la velocidad vertical que traía.
        Vector3 mantleApproach;
        float approachSeconds, mantleGive;

        Ledge ledge; // el borde encontrado en este frame

        /// <summary>Por dónde empezó a coronar, de 0 a 1 (<see cref="MantlePath.StartFor"/>). Solo en el dueño; a los demás les
        /// llega con la pose (<see cref="ClimberSync.MantleStart"/>).</summary>
        public float MantleStart => State == ClimberState.Mantle ? mantleStart : 0f;

        // Ponerse de pie lleva su tiempo: siempre al coronar un borde; al soltar, solo si iba tumbado. Con los pies ya junto
        // al suelo, en una pared, basta con apoyarlos. Bajo un techo manda el giro de ClimberVisual.
        bool ExitTakesTime()
        {
            if (climbExit is not (ClimbExit.Top or ClimbExit.Stand)) return false;
            bool lying = LiesOnGrip;
            if (climbExit == ClimbExit.Stand && !lying) return false;
            return (lying ? climbTuning.standUpSeconds : climbTuning.mantleSeconds) > 0f;
        }

        bool LiesOnGrip => ClimbFrame.LiesOn(transform.rotation * Vector3.back, body.slopeLimit);

        // Corriendo o en el aire, empujando hacia un borde al alcance de las manos. Cuanto más rápido va, antes lo ve: así
        // llega a la cara sin frenar en seco.
        bool TryFindLedgeAhead(float now)
        {
            ClimbTuning t = climbTuning;
            if (t.ledgeMaxHeight <= 0f || t.mantleSeconds <= 0f || now < regrabAt) return false;
            bool falling = State == ClimberState.Fall;
            if (!falling && State != ClimberState.Walk) return false;
            // Subiendo deprisa en un salto se espera: puede que lo pase por encima.
            if (falling && (velocity.y > t.ledgeMaxRiseSpeed || velocity.y < -t.ledgeMaxFallSpeed)) return false;
            Vector3 wish = WishDirection(input.Move);
            if (wish.sqrMagnitude < LedgeMinInput * LedgeMinInput) return false;
            Vector3 direction = wish.normalized;
            float reach = t.surfaceOffset + Mathf.Max(0f, Vector3.Dot(velocity, direction)) * t.ledgeLead;
            if (!LedgeProbe.TryFind(transform.position, direction, reach, t.ledgeMinHeight, t.ledgeMaxHeight, t.ledgeMaxSlope,
                                    t.mantleReach, t.surfaceOffset, body, t.surfaceLayers, out ledge)) return false;
            // Quien quiere agarrarse a una cara más alta que su pecho, se agarra.
            return !(grip.Wanted && !gripNeedsRelease && breath.CanExert && ledge.FaceGrips && ledge.Height > t.gripHeight);
        }

        void StartMantle()
        {
            mantleTime = mantleStart = mantleGive = approachSeconds = 0f;
            mantleApproach = Vector3.zero;
            mantleExit = climbTuning.mantleExitSpeed;
            if (climbExit == ClimbExit.None) StartOnLedge();
            else
            {
                mantleLying = LiesOnGrip;
                mantleSeconds = mantleLying ? climbTuning.standUpSeconds : climbTuning.mantleSeconds;
                mantleFrom = anchor;
                mantleTo = ClimbAnchor.FromWorld(anchor.Surface, exitFeet, Upright(exitForward));
            }
            onWalkableGround = steepGround = false;
            velocity = Vector3.zero;
        }

        void StartOnLedge()
        {
            ClimbTuning t = climbTuning;
            mantleLying = false;
            mantleSeconds = t.mantleSeconds;
            mantleStart = MantlePath.StartFor(ledge.Height);
            IClimbSurface surface = ledge.Surface ?? new LedgeSurface(ledge.Top);

            // Primero llega a la distancia de escalar, con la velocidad que traía, mientras ya sube.
            float speed = Mathf.Max(0f, Vector3.Dot(velocity, ledge.Inward));
            float gap = Mathf.Max(0f, ledge.Distance - t.surfaceOffset);
            Vector3 position = transform.position;
            mantleFrom = ClimbAnchor.FromWorld(surface, position + ledge.Inward * gap, transform.rotation);
            mantleTo = ClimbAnchor.FromWorld(surface, ledge.Feet, Quaternion.LookRotation(ledge.Inward, Vector3.up));
            mantleApproach = surface.Frame.InverseTransformVector(-ledge.Inward * gap);
            approachSeconds = Mathf.Clamp(2f * gap / Mathf.Max(0.1f, speed), MinApproachSeconds,
                                          Mathf.Max(MinApproachSeconds, ApproachShare * mantleSeconds * (1f - mantleStart)));
            // En el aire cede un poco al agarrarse. Junto al suelo no: los pies lo atravesarían.
            if (State == ClimberState.Fall && !TryFindGroundBelow(position, climbTuning.climbGroundDistance, out _))
                mantleGive = velocity.y;
            mantleExit = Mathf.Max(t.mantleExitSpeed, Mathf.Min(speed, tuning.walkSpeed)); // corriendo, no frena arriba
            anchor = ClimbAnchor.FromWorld(surface, position, transform.rotation);
            recoveringOnLanding = false;
            jumpPressedAt = float.NegativeInfinity; // el salto con que llegó ya está gastado
        }

        // La decisión se toma antes de mover: en el frame en que terminaría ya se le devuelve el control, sin parón.
        bool MantleEnds => State == ClimberState.Mantle && mantleTime + Time.deltaTime >= mantleSeconds * (1f - mantleStart);

        void TickMantle(float dt)
        {
            Vector3 before = anchor.WorldPosition;
            mantleTime += dt;
            Vector3 position = MantlePath.Evaluate(mantleFrom.WorldPosition, mantleTo.WorldPosition,
                                                   mantleStart + mantleTime / mantleSeconds, mantleLying, mantleExit,
                                                   mantleSeconds, out float turn, mantleStart);
            if (approachSeconds > 0f)
                position += mantleFrom.Surface.Frame.TransformVector(mantleApproach) * MantlePath.Remaining(mantleTime, approachSeconds);
            position += Vector3.up * MantlePath.Give(mantleGive, mantleTime, GiveSeconds);
            Quaternion rotation = Quaternion.Slerp(mantleFrom.WorldRotation, mantleTo.WorldRotation, turn);
            transform.SetPositionAndRotation(position, rotation);
            anchor = ClimbAnchor.FromWorld(mantleFrom.Surface, position, rotation);
            velocity = (position - before) / dt;
        }

        // Ya arriba: de pie, con lo que llevaba. Sin stick, el suelo lo frena en un paso.
        void FinishMantle(float now)
        {
            transform.SetPositionAndRotation(mantleTo.WorldPosition, Upright(mantleTo.WorldRotation * Vector3.forward));
            velocity = mantleLying ? Vector3.zero
                : Vector3.ClampMagnitude(new Vector3(velocity.x, 0f, velocity.z), mantleExit);
            groundedAt = now;
            // Con el agarre aún pulsado se tumbaría en el acto sobre lo que acaba de coronar, si es escalable.
            gripNeedsRelease = true;
        }
    }
}
