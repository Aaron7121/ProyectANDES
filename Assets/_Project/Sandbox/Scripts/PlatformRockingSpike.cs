using UnityEngine;

namespace ANDES.Sandbox
{
    [DefaultExecutionOrder(-1000)]
    public class PlatformRockingSpike : MonoBehaviour, ANDES.Player.IBalanceSource
    {
        [SerializeField, Tooltip("Eje local del desplazamiento de lado a lado.")]
        Vector3 moveAxis = Vector3.right;

        [SerializeField, Min(0f), Tooltip("Distancia máxima desde la posición inicial, en metros.")]
        float distance = 2f;

        [SerializeField, Tooltip("Eje local alrededor del que se inclina la plataforma.")]
        Vector3 localAxis = Vector3.forward;

        [SerializeField, Min(0f), Tooltip("Ángulo máximo de inclinación, en grados.")]
        float angle = 15f;

        [SerializeField, Min(0.01f), Tooltip("Segundos por oscilación completa.")]
        float cycleSeconds = 2f;

        Vector3 startPosition;
        Quaternion startRotation;

        void Awake()
        {
            startPosition = transform.localPosition;
            startRotation = transform.localRotation;
        }

        public double BalanceStart { get; private set; }

        void Update()
        {
            float cycle = Mathf.Max(0.01f, cycleSeconds);
            var network = Unity.Netcode.NetworkManager.Singleton;
            double now = network != null && network.IsListening ? network.ServerTime.Time : Time.timeAsDouble;
            BalanceStart = System.Math.Floor(now / cycle) * cycle;
            float wave = Mathf.Sin((float)((now - BalanceStart) / cycle) * 2f * Mathf.PI);

            transform.localPosition = startPosition;
            if (moveAxis.sqrMagnitude > Mathf.Epsilon)
                transform.localPosition += moveAxis.normalized * (distance * wave);

            transform.localRotation = startRotation;
            if (localAxis.sqrMagnitude > Mathf.Epsilon)
                transform.localRotation *= Quaternion.AngleAxis(angle * wave, localAxis.normalized);
            Physics.SyncTransforms();
        }
    }
}
