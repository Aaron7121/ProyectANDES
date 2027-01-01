using UnityEngine;

namespace ANDES.Player
{
    /// <summary>
    /// Punto que sigue la cámara: el del personaje, con retardo. Separa dos cosas que antes llegaban de golpe:
    /// <para>· Marcha, salto y caída: un muelle crítico (sin rebote), con tiempos distintos en horizontal y en vertical y
    /// un tope elástico, para que el personaje no se salga del encuadre.</para>
    /// <para>· Cambios de postura: al agarrarse, girar al techo o soltarse, la raíz cambia de sitio en un frame. Ese salto
    /// se guarda aparte y se deshace poco a poco.</para>
    /// Solo mueve el punto: no gira la cámara ni cambia hacia dónde mira.
    /// </summary>
    public struct CameraFollow
    {
        public Vector3 Point { get; private set; }

        bool started;
        Vector3 target, spring, springVelocity, pose, poseVelocity;

        /// <param name="next">Dónde está ahora el punto del personaje.</param>
        /// <param name="maxStep">Lo que pudo moverse en este frame, en metros. Más que eso es un cambio de postura.</param>
        /// <param name="yaw">Rumbo de la vista en grados: el retardo en profundidad se reduce aparte.</param>
        public void Advance(MovementTuning tuning, Vector3 next, float maxStep, float yaw, float dt)
        {
            if (!started)
            {
                started = true;
                target = spring = Point = next;
                return;
            }
            if (dt <= 0f) return;

            Vector3 step = next - target;
            if (step.sqrMagnitude > maxStep * maxStep)
            {
                // El muelle va con el salto y su desfase lo compensa: el punto no se mueve en este frame.
                pose -= step;
                spring += step;
            }
            target = next;
            // Cuanto más atrás se queda, más tira. Recortar el retardo dejaría pasar el frenazo al caer al suelo.
            float stretch = tuning.cameraMaxLag > 0f ? (spring - next).sqrMagnitude / (tuning.cameraMaxLag * tuning.cameraMaxLag) : 0f;
            float tighten = 1f + stretch * stretch;
            for (int axis = 0; axis < 3; axis++)
            {
                float seconds = axis == 1 ? tuning.cameraFollowTime.y : tuning.cameraFollowTime.x;
                (pose[axis], poseVelocity[axis]) = Spring(pose[axis], poseVelocity[axis], tuning.cameraPoseTime, dt);
                (float away, float speed) = Spring(spring[axis] - next[axis], springVelocity[axis], seconds / tighten, dt);
                spring[axis] = next[axis] + away;
                springVelocity[axis] = speed;
            }

            Vector3 lag = spring - next;
            yaw *= Mathf.Deg2Rad;
            Vector3 view = new(Mathf.Sin(yaw), 0f, Mathf.Cos(yaw));
            lag -= view * (Vector3.Dot(lag, view) * (1f - tuning.cameraDepthLag));
            Point = next + pose + lag;
        }

        // Muelle crítico hacia cero, con su solución exacta: igual a cualquier velocidad de frames. Mathf.SmoothDamp no sirve
        // aquí: si el objetivo se cruza con el punto, como en lo alto de un salto, lo frena en seco.
        static (float, float) Spring(float offset, float speed, float seconds, float dt)
        {
            if (seconds <= 0f) return (0f, 0f);
            float omega = 2f / seconds;
            float keep = Mathf.Exp(-omega * dt);
            float push = (speed + omega * offset) * dt;
            return ((offset + push) * keep, (speed - omega * push) * keep);
        }
    }
}
