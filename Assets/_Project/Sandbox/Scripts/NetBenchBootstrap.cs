using System;
using System.Collections.Generic;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using UnityEngine;
#if UNITY_EDITOR
using Unity.Multiplayer.PlayMode;
using UnityEditor;
#endif

namespace ANDES.Sandbox
{
    /// <summary>
    /// S1 · C1 (issue #27). Banco de red, con dos formas de arrancar:
    /// <list type="bullet">
    /// <item><b>Automática</b> (solo en el Editor, la de siempre): anfitrión o cliente en Multiplayer Play Mode, sin Relay
    /// y sin pulsar botones. Rol: la etiqueta de jugador "Host" o "Client" si la tiene; si no, el Editor principal es el
    /// anfitrión y cada Additional Editor Instance es un cliente. Conexión directa a 127.0.0.1:7777, para que la
    /// latencia sea solo la del Network Simulator y las mediciones del S2 sean repetibles.</item>
    /// <item><b>Manual</b> (E1, issue #37: playtest con 2 PCs): un menú en pantalla para crear o unirse a una partida
    /// por red local (IP del anfitrión) o por Relay (código de unión), sin latencia simulada. Sale siempre en una build,
    /// y en el Editor si está marcado ANDES › Banco de red › Conexión manual (2 PCs) o el jugador tiene la etiqueta
    /// "Manual".</item>
    /// </list>
    /// En los clientes muestra el RTT al anfitrión. El anfitrión sigue siendo un listen server (ADR-002).
    /// </summary>
    public class NetBenchBootstrap : MonoBehaviour
    {
        /// <summary>Preferencia del Editor (por máquina, no se versiona) que activa la conexión manual.</summary>
        public const string ManualPrefKey = "ANDES.Bench.ManualConnection";

        const string HostIpPrefKey = "ANDES.Bench.HostIp";
        const string RelayConnectionType = "dtls";

        [SerializeField, Tooltip("Componente NetworkSimulator. Se apaga en el anfitrión para que la latencia " +
                                 "simulada exista solo en los clientes y no se aplique en los dos extremos. En " +
                                 "conexión manual se apaga en todos: la latencia es la de la red real.")]
        Behaviour clientOnlySimulator;

        [SerializeField, Min(0.5f), Tooltip("Segundos entre cada registro del RTT en la consola de los clientes.")]
        float rttLogInterval = 5f;

        [SerializeField, Tooltip("Conexión manual: puerto UDP en el que escucha el anfitrión por red local. El " +
                                 "cortafuegos del anfitrión debe permitirlo.")]
        ushort lanPort = 7777;

        [SerializeField, Range(1, 3), Tooltip("Conexión manual por Relay: jugadores además del anfitrión. ANDES " +
                                              "admite hasta 4 en total, así que 3.")]
        int relayMaxConnections = 3;

        NetworkManager nm;
        UnityTransport transport;
        ulong rttMs;
        float nextRttLog;

        // Conexión manual.
        bool manual;
        bool busy;        // esperando a los servicios de Unity
        bool connecting;  // cliente arrancado, aún sin conectar
        string status = "";
        string hostIp = "";
        string joinCode = "";
        string hostedAs = ""; // qué enseña el anfitrión: sus IP o el código de Relay
        string localAddresses = "";

        void Start()
        {
            // Build lanzada por el banco de medición (S2-2, issue #55): la conexión la lleva BenchRunner.
            if (ANDES.Bench.BenchArgs.FromCommandLine().enabled) return;

            nm = NetworkManager.Singleton;
            if (nm == null)
            {
                Debug.LogError("[Banco] No hay NetworkManager en la escena.");
                return;
            }
            transport = nm.NetworkConfig.NetworkTransport as UnityTransport;

            manual = IsManual();
            if (manual)
            {
                if (transport == null)
                {
                    Debug.LogError("[Banco] La conexión manual necesita UnityTransport en el NetworkManager.");
                    manual = false;
                    return;
                }
                if (clientOnlySimulator != null) clientOnlySimulator.enabled = false;
                hostIp = PlayerPrefs.GetString(HostIpPrefKey, "");
                localAddresses = FindLocalAddresses();
                Debug.Log("[Banco] Conexión manual: elige en pantalla red local o Relay.");
                return;
            }

#if UNITY_EDITOR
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
#endif
        }

        void Update()
        {
            if (nm == null) return;

            if (connecting)
            {
                if (nm.IsConnectedClient)
                {
                    connecting = false;
                    status = "";
                    Debug.Log("[Banco] Conectado al anfitrión.");
                }
                else if (!nm.IsListening && !nm.ShutdownInProgress)
                {
                    connecting = false;
                    status = "No se pudo conectar. Revisa la IP o el código, y el cortafuegos del anfitrión.";
                    Debug.LogWarning($"[Banco] {status}");
                }
            }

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
            if (nm == null) return;

            if (IsRemoteClient())
            {
                GUI.Label(new Rect(10f, 10f, 320f, 24f), $"RTT al anfitrión: {rttMs} ms");
                return;
            }

            if (!manual) return;

            if (nm.IsHost)
            {
                int players = nm.ConnectedClientsIds.Count;
                GUI.Label(new Rect(10f, 10f, 900f, 24f), $"Anfitrión · {hostedAs} · jugadores: {players}");
                return;
            }

            DrawMenu();
        }

        bool IsRemoteClient() => nm != null && nm.IsConnectedClient && !nm.IsHost;

        // -------------------------------------------------------------------------------------------------------------
        // Conexión manual: menú en pantalla.

        void DrawMenu()
        {
            // IMGUI no escala solo: se agranda con la pantalla para que se lea en 1080p y más.
            float scale = Mathf.Max(1f, Screen.height / 720f);
            Matrix4x4 previous = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1f));

            const float Width = 460f;
            const float Height = 340f;
            var area = new Rect((Screen.width / scale - Width) * 0.5f, (Screen.height / scale - Height) * 0.5f,
                                Width, Height);
            GUILayout.BeginArea(area, GUI.skin.box);
            GUILayout.Label("Banco de red · conexión manual (2 a 4 jugadores)");

            bool idle = !busy && !connecting && !nm.IsListening && !nm.ShutdownInProgress;
            GUI.enabled = idle;

            GUILayout.Space(8f);
            GUILayout.Label("Red local (misma red o cable): sin Relay");
            if (GUILayout.Button("Crear partida (anfitrión)")) HostLan();
            GUILayout.BeginHorizontal();
            GUILayout.Label("IP del anfitrión:", GUILayout.Width(110f));
            hostIp = GUILayout.TextField(hostIp, 45);
            if (GUILayout.Button("Unirse", GUILayout.Width(80f))) JoinLan();
            GUILayout.EndHorizontal();
            GUILayout.Label($"Mis direcciones: {localAddresses} · puerto UDP {lanPort}");

            GUILayout.Space(12f);
            GUILayout.Label("Internet (Relay): con código de unión");
            if (GUILayout.Button("Crear partida y obtener código")) HostRelay();
            GUILayout.BeginHorizontal();
            GUILayout.Label("Código:", GUILayout.Width(110f));
            joinCode = GUILayout.TextField(joinCode, 12).ToUpperInvariant();
            if (GUILayout.Button("Unirse", GUILayout.Width(80f))) JoinRelay();
            GUILayout.EndHorizontal();

            GUI.enabled = true;
            GUILayout.Space(12f);
            if (connecting)
            {
                GUILayout.Label("Conectando…");
                if (GUILayout.Button("Cancelar")) nm.Shutdown();
            }
            else if (busy)
            {
                GUILayout.Label("Hablando con los servicios de Unity…");
            }
            if (!string.IsNullOrEmpty(status)) GUILayout.Label(status);

            GUILayout.EndArea();
            GUI.matrix = previous;
        }

        void HostLan()
        {
            // El anfitrión escucha en todas sus interfaces; la dirección remota solo la usan los clientes.
            transport.SetConnectionData("127.0.0.1", lanPort, "0.0.0.0");
            if (!nm.StartHost())
            {
                status = "No se pudo crear la partida. ¿El puerto está en uso?";
                return;
            }
            hostedAs = $"red local · IP {localAddresses} · puerto UDP {lanPort}";
            status = "";
            Debug.Log($"[Banco] Anfitrión por red local en {localAddresses}:{lanPort}.");
        }

        void JoinLan()
        {
            string address = hostIp.Trim();
            if (address.Length == 0)
            {
                status = "Escribe la IP del anfitrión (la ve él en «Mis direcciones»).";
                return;
            }

            PlayerPrefs.SetString(HostIpPrefKey, address);
            transport.SetConnectionData(address, lanPort);
            StartClient($"Cliente por red local hacia {address}:{lanPort}.");
        }

        async void HostRelay()
        {
            busy = true;
            status = "";
            try
            {
                await SignInAsync();
                Allocation allocation = await RelayService.Instance.CreateAllocationAsync(relayMaxConnections);
                string code = await RelayService.Instance.GetJoinCodeAsync(allocation.AllocationId);
                if (this == null) return; // la escena se cerró mientras tanto

                transport.SetRelayServerData(allocation.ToRelayServerData(RelayConnectionType));
                if (!nm.StartHost())
                {
                    status = "No se pudo crear la partida por Relay.";
                    return;
                }
                hostedAs = $"Relay ({allocation.Region}) · código {code}";
                GUIUtility.systemCopyBuffer = code;
                Debug.Log($"[Banco] Anfitrión por Relay, región {allocation.Region}. Código de unión: {code} " +
                          "(copiado al portapapeles).");
            }
            catch (Exception e)
            {
                Fail("crear la partida por Relay", e);
            }
            finally
            {
                busy = false;
            }
        }

        async void JoinRelay()
        {
            string code = joinCode.Trim();
            if (code.Length == 0)
            {
                status = "Escribe el código que ve el anfitrión.";
                return;
            }

            busy = true;
            status = "";
            try
            {
                await SignInAsync();
                JoinAllocation allocation = await RelayService.Instance.JoinAllocationAsync(code);
                if (this == null) return;

                transport.SetRelayServerData(allocation.ToRelayServerData(RelayConnectionType));
                StartClient($"Cliente por Relay con el código {code}.");
            }
            catch (Exception e)
            {
                Fail("unirse por Relay", e);
            }
            finally
            {
                busy = false;
            }
        }

        void StartClient(string log)
        {
            if (!nm.StartClient())
            {
                status = "No se pudo arrancar el cliente.";
                return;
            }
            connecting = true;
            status = "";
            Debug.Log($"[Banco] {log}");
        }

        void Fail(string what, Exception e)
        {
            status = $"No se pudo {what}: {e.Message}";
            Debug.LogError($"[Banco] No se pudo {what}: {e.GetType().Name}: {e.Message}");
        }

        // Servicios de Unity con cuenta anónima, como la prueba de humo del S0 (issue #16).
        static async Task SignInAsync()
        {
            if (UnityServices.State != ServicesInitializationState.Initialized)
            {
                var options = new InitializationOptions();
#if UNITY_EDITOR
                // Cada instancia de Multiplayer Play Mode entra con su propio perfil: si no, todas serían el mismo
                // jugador para Relay.
                if (!CurrentPlayer.IsMainEditor) options.SetProfile("clon");
#endif
                await UnityServices.InitializeAsync(options);
            }

            if (!AuthenticationService.Instance.IsSignedIn)
                await AuthenticationService.Instance.SignInAnonymouslyAsync();
        }

        // Direcciones IPv4 de los adaptadores con puerta de enlace: las que el otro PC puede escribir para unirse.
        static string FindLocalAddresses()
        {
            var found = new List<string>();
            try
            {
                foreach (NetworkInterface adapter in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (adapter.OperationalStatus != OperationalStatus.Up ||
                        adapter.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;

                    IPInterfaceProperties properties = adapter.GetIPProperties();
                    if (properties.GatewayAddresses.Count == 0) continue;
                    foreach (UnicastIPAddressInformation address in properties.UnicastAddresses)
                        if (address.Address.AddressFamily == AddressFamily.InterNetwork)
                            found.Add(address.Address.ToString());
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Banco] No se pudieron leer las direcciones de red: {e.Message}");
            }
            return found.Count > 0 ? string.Join(", ", found) : "desconocidas (míralas con ipconfig)";
        }

        static bool IsManual()
        {
#if UNITY_EDITOR
            return HasTag("Manual") || EditorPrefs.GetBool(ManualPrefKey, false);
#else
            return true; // en una build no hay Multiplayer Play Mode
#endif
        }

#if UNITY_EDITOR
        static bool HasTag(string tag)
        {
            foreach (var t in CurrentPlayer.Tags)
                if (t == tag) return true;
            return false;
        }
#endif
    }
}
