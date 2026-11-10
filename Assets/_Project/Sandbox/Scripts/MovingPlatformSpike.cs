using System;
using Unity.Netcode;
using UnityEngine;

namespace ANDES.Sandbox
{
    /// <summary>
    /// S1 · C3 (issue #36), código desechable. Traslada este objeto (la plataforma con la pared de práctica encima) de un
    /// lado a otro, despacio, con un seno. La posición sale solo del tiempo del servidor de NGO, sin NetworkTransform:
    /// cada máquina la calcula por su cuenta, como hará el coloso (ADR-002: estado + momento de inicio, animación
    /// determinista). Antes de conectarse se queda en el origen.
    /// <para>Se mueve antes que nadie en el frame (orden de ejecución -1000), para que el motor del escalador y
    /// <c>ClimberSync</c> ya vean la plataforma en su sitio. Con <see cref="syncPhysics"/> además actualiza los colliders
    /// en el acto: sin eso, los rayos del agarre de este frame aún ven la plataforma del frame anterior.</para>
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    public class MovingPlatformSpike : MonoBehaviour
    {
        [SerializeField, Tooltip("Dirección del movimiento en espacio de mundo. Por defecto, de lado frente a la pared.")]
        Vector3 axis = Vector3.right;

        [SerializeField, Min(0f), Tooltip("Distancia máxima al origen, en metros.")]
        float amplitude = 4f;

        [SerializeField, Min(1f), Tooltip("Segundos de una ida y vuelta completa. Velocidad máxima = 2π · amplitud / " +
                                          "periodo (0,63 m/s con 4 m y 40 s).")]
        float period = 40f;

        [SerializeField, Tooltip("Apagado, la plataforma se queda en el origen: sirve para comparar con la pared quieta.")]
        bool moving = true;

        [SerializeField, Tooltip("Llama a Physics.SyncTransforms tras mover. Apágalo para ver el efecto de que los " +
                                 "rayos del agarre usen la posición del frame anterior.")]
        bool syncPhysics = true;

        Vector3 origin;

        /// <summary>Velocidad máxima de la plataforma, en m/s. La sonda la usa para detectar saltos de la plataforma.</summary>
        public float MaxSpeed => moving ? 2f * Mathf.PI * amplitude / period : 0f;

        /// <summary>Configuración actual, para que cada resumen de la sonda diga con qué se midió.</summary>
        public string Settings => $"mover {(moving ? "sí" : "no")}, sync física {(syncPhysics ? "sí" : "no")}";

        /// <summary>Tiempo del servidor con el que se colocó la plataforma este frame (0 sin conexión).</summary>
        public double SampleTime { get; private set; }

        void Awake() => origin = transform.position;

        void Update()
        {
            SampleTime = ServerTime();
            float offset = 0f;
            if (moving)
            {
                // El módulo en double antes de pasar a float: el tiempo del servidor crece y en float perdería precisión.
                double phase = SampleTime % period / period;
                offset = amplitude * (float)Math.Sin(2.0 * Math.PI * phase);
            }

            transform.position = origin + axis.normalized * offset;
            if (syncPhysics) Physics.SyncTransforms();
        }

        static double ServerTime()
        {
            NetworkManager nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsListening) return 0.0;
            if (!nm.IsServer && !nm.IsConnectedClient) return 0.0; // el cliente aún no tiene hora del servidor
            return nm.ServerTime.Time;
        }
    }
}
