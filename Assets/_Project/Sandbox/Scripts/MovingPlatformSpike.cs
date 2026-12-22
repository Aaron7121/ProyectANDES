using Unity.Netcode;
using UnityEngine;

namespace ANDES.Sandbox
{
    /// <summary>
    /// Prueba desechable: hace girar este objeto sobre un eje local configurable. El ángulo sale solo de la hora del
    /// servidor de NGO, sin NetworkTransform: cada máquina lo calcula por su cuenta y todas ven el mismo (ADR-002). Antes
    /// de conectarse, o con el giro apagado, se queda en la rotación inicial.
    /// <para>Gira antes que nadie en el frame (orden de ejecución -1000), para que el escalador ya la vea en su sitio.</para>
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    public class MovingPlatformSpike : MonoBehaviour
    {
        [SerializeField, Tooltip("Eje local alrededor del que gira el objeto.")]
        Vector3 localAxis = Vector3.up;

        [SerializeField, Tooltip("Velocidad de giro en grados por segundo. Un valor negativo invierte el sentido.")]
        float rotationSpeed = 30f;

        [SerializeField, Tooltip("Permite activar o detener el giro.")]
        bool rotating = true;

        [SerializeField, Tooltip("Sincroniza los colliders con la rotación en el mismo frame.")]
        bool syncPhysics = true;

        Quaternion startRotation;

        /// <summary>No hay velocidad lineal en esta prueba.</summary>
        public float MaxSpeed => 0f;

        public string Settings =>
            $"girar {(rotating ? "sí" : "no")}, eje local {localAxis}, velocidad {rotationSpeed:0.##} °/s";

        /// <summary>Hora del servidor, disponible para las sondas del banco.</summary>
        public double SampleTime { get; private set; }

        void Awake() => startRotation = transform.localRotation;

        void Update()
        {
            SampleTime = ServerTime();

            Quaternion turn = Quaternion.identity;
            if (rotating && localAxis.sqrMagnitude > Mathf.Epsilon)
            {
                // El módulo en double antes de pasar a float: el tiempo del servidor crece y en float perdería precisión.
                float angle = (float)(rotationSpeed * SampleTime % 360.0);
                turn = Quaternion.AngleAxis(angle, localAxis.normalized);
            }
            transform.localRotation = startRotation * turn;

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
