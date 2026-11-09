using Unity.Netcode;
using UnityEngine;
#if UNITY_EDITOR
using Unity.Multiplayer.PlayMode;
#endif

namespace ANDES.Sandbox
{
    /// <summary>
    /// S1 · C1 (issue #27). Banco de red: arranca anfitrión o cliente en Multiplayer Play Mode, sin Relay y sin pulsar botones.
    /// Rol: la etiqueta de jugador "Host" o "Client" si la tiene; si no, el Editor principal es el anfitrión y cada
    /// Additional Editor Instance es un cliente.
    /// Conexión directa a 127.0.0.1:7777 (valores por defecto de UnityTransport), para que la latencia sea solo la del
    /// Network Simulator y las mediciones del S2 sean repetibles. En los clientes muestra el RTT al anfitrión.
    /// Solo funciona en el editor; en una build no hace nada.
    /// </summary>
    public class NetBenchBootstrap : MonoBehaviour
    {
        [SerializeField, Tooltip("Componente NetworkSimulator. Se apaga en el anfitrión para que la latencia " +
                                 "simulada exista solo en los clientes y no se aplique en los dos extremos.")]
        Behaviour clientOnlySimulator;

        [SerializeField, Min(0.5f), Tooltip("Segundos entre cada registro del RTT en la consola de los clientes.")]
        float rttLogInterval = 5f;

#if UNITY_EDITOR
        NetworkManager nm;
        ulong rttMs;
        float nextRttLog;

        void Start()
        {
            nm = NetworkManager.Singleton;
            if (nm == null)
            {
                Debug.LogError("[Banco] No hay NetworkManager en la escena.");
                return;
            }

            // Sin etiqueta Host ni Client, el Editor principal hace de anfitrión.
            bool startHost = HasTag("Host") || (!HasTag("Client") && CurrentPlayer.IsMainEditor);
            if (startHost)
            {
                if (clientOnlySimulator != null) clientOnlySimulator.enabled = false;
                nm.StartHost();
                Debug.Log("[Banco] Anfitrión iniciado (simulador apagado aquí).");
            }
            else
            {
                nm.StartClient();
                Debug.Log("[Banco] Cliente iniciado.");
            }
        }

        void Update()
        {
            if (!IsRemoteClient()) return;

            rttMs = nm.NetworkConfig.NetworkTransport.GetCurrentRtt(NetworkManager.ServerClientId);
            if (Time.unscaledTime >= nextRttLog)
            {
                nextRttLog = Time.unscaledTime + rttLogInterval;
                Debug.Log($"[Banco] RTT al anfitrión: {rttMs} ms");
            }
        }

        void OnGUI()
        {
            if (!IsRemoteClient()) return;
            GUI.Label(new Rect(10f, 10f, 320f, 24f), $"RTT al anfitrión: {rttMs} ms");
        }

        bool IsRemoteClient() => nm != null && nm.IsConnectedClient && !nm.IsHost;

        static bool HasTag(string tag)
        {
            foreach (var t in CurrentPlayer.Tags)
                if (t == tag) return true;
            return false;
        }
#endif
    }
}
