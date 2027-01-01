using UnityEngine;

namespace ANDES.Sandbox
{
    /// <summary>
    /// Banco de pruebas: una superficie que da tirones de lado como la Sacudida del coloso, con un respiro corto entre uno y
    /// otro, y luego descansa. Sirve para ajustar el aguante sin montar el coloso. Sale de la hora: igual en cada máquina.
    /// </summary>
    [DefaultExecutionOrder(-1000)]
    public class PlatformLashSpike : MonoBehaviour
    {
        [SerializeField, Tooltip("Eje local de los tirones.")]
        Vector3 axis = Vector3.right;

        [SerializeField, Min(0f), Tooltip("Metros a cada lado.")]
        float distance = 0.45f;

        [SerializeField, Min(0.1f), Tooltip("Idas y vueltas por segundo durante un tirón.")]
        float frequency = 1.1f;

        [SerializeField, Min(0f), Tooltip("Grados que gira a la vez.")]
        float angle = 6f;

        [SerializeField, Min(1), Tooltip("Tirones seguidos.")]
        int lashes = 3;

        [SerializeField, Min(0.1f), Tooltip("Segundos de cada tirón, del respiro que le sigue y del descanso final.")]
        float lashSeconds = 0.9f, lullSeconds = 0.8f, restSeconds = 3f;

        Vector3 startPosition;
        Quaternion startRotation;

        void Awake()
        {
            startPosition = transform.localPosition;
            startRotation = transform.localRotation;
        }

        void Update()
        {
            var network = Unity.Netcode.NetworkManager.Singleton;
            double now = network != null && network.IsListening ? network.ServerTime.Time : Time.timeAsDouble;
            float beat = lashSeconds + lullSeconds;
            float t = (float)(now % (restSeconds + beat * lashes)) - restSeconds;
            float wave = 0f;
            if (t >= 0f && t % beat < lashSeconds)
            {
                // Empieza y acaba parada: solo tira mientras dura el latigazo.
                float u = t % beat;
                wave = Mathf.Sin(2f * Mathf.PI * frequency * u) * Mathf.Sin(Mathf.PI * u / lashSeconds);
                if (Mathf.FloorToInt(t / beat) % 2 == 1) wave = -wave;
            }
            transform.localPosition = startPosition + axis.normalized * (distance * wave);
            transform.localRotation = startRotation * Quaternion.AngleAxis(angle * wave, Vector3.forward);
            Physics.SyncTransforms();
        }
    }
}
