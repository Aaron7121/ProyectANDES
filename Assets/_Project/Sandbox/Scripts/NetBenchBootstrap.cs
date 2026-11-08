using Unity.Netcode;
using UnityEngine;
#if UNITY_EDITOR
using Unity.Multiplayer.Playmode;
#endif

namespace ANDES.Sandbox
{
    /// <summary>
    /// S1 · C1 (issue #27). Banco de red: arranca anfitrión o cliente según la etiqueta
    /// de Multiplayer Play Mode del jugador ("Host" o "Client"), sin Relay y sin pulsar botones.
    /// Basado en el ejemplo oficial de MPPM (Player Tags › Target instance).
    /// Conexión directa a 127.0.0.1:7777 (valores por defecto de UnityTransport), para que la
    /// latencia sea solo la del Network Simulator y las mediciones del S2 sean repetibles.
    /// Solo funciona en el editor; en una build no hace nada.
    /// </summary>
    public class NetBenchBootstrap : MonoBehaviour
    {
        [SerializeField, Tooltip("Componente NetworkSimulator. Se apaga en el anfitrión para que la latencia " +
                                 "simulada exista solo en los clientes y no se aplique en los dos extremos.")]
        Behaviour clientOnlySimulator;

        void Start()
        {
#if UNITY_EDITOR
            var nm = NetworkManager.Singleton;
            if (nm == null)
            {
                Debug.LogError("[Banco] No hay NetworkManager en la escena.");
                return;
            }

            var tags = CurrentPlayer.ReadOnlyTags();
            if (tags.Contains("Host"))
            {
                if (clientOnlySimulator != null) clientOnlySimulator.enabled = false;
                nm.StartHost();
                Debug.Log("[Banco] Anfitrión iniciado (simulador apagado aquí).");
            }
            else if (tags.Contains("Client"))
            {
                nm.StartClient();
                Debug.Log("[Banco] Cliente iniciado.");
            }
            else
            {
                Debug.LogWarning("[Banco] Este jugador no tiene etiqueta Host ni Client en el escenario de Play Mode.");
            }
#endif
        }
    }
}
