using System;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Relay;
using UnityEngine;

namespace ANDES.Sandbox
{
    /// <summary>
    /// S0 · C2 (issue #16). Prueba de humo de Relay: inicia los servicios de Unity,
    /// entra con una cuenta anónima, crea una allocation y pide su código de unión.
    /// No conecta jugadores; eso es C3. Se puede borrar cuando C3 funcione.
    /// </summary>
    public class RelaySmokeTest : MonoBehaviour
    {
        [SerializeField, Tooltip("Jugadores además del anfitrión. ANDES admite hasta 4 en total, así que 3.")]
        int maxConnections = 3;

        async void Start()
        {
            string paso = "iniciar servicios";
            Debug.Log("[C2] 0/3 Script en ejecución; iniciando servicios…");
            try
            {
                await UnityServices.InitializeAsync();
                Debug.Log($"[C2] 1/3 Servicios iniciados ({UnityServices.State}).");

                paso = "autenticación anónima";
                if (!AuthenticationService.Instance.IsSignedIn)
                    await AuthenticationService.Instance.SignInAnonymouslyAsync();
                Debug.Log($"[C2] 2/3 Sesión anónima: {AuthenticationService.Instance.PlayerId}");

                paso = "crear allocation de Relay";
                var allocation = await RelayService.Instance.CreateAllocationAsync(maxConnections);
                string joinCode = await RelayService.Instance.GetJoinCodeAsync(allocation.AllocationId);

                Debug.Log($"[C2] 3/3 OK · Allocation {allocation.AllocationId} · región {allocation.Region} · código {joinCode}");
            }
            catch (Exception e)
            {
                Debug.LogError($"[C2] FALLÓ en «{paso}»: {e.GetType().Name}: {e.Message}");
            }
        }
    }
}