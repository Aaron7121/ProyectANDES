using Unity.Netcode;

namespace ANDES.Colossus
{
    /// <summary>
    /// Hora del servidor con la que se coloca todo lo que se mueve de forma determinista (ADR-002): la superficie móvil
    /// del S2 y el coloso. En el cliente es la hora de NGO ya suavizada (#63).
    /// </summary>
    static class ServerClock
    {
        /// <summary>Hora del servidor en segundos; 0 sin conexión o mientras el cliente aún no la tiene.</summary>
        public static double Now()
        {
            NetworkManager nm = NetworkManager.Singleton;
            if (nm == null || !nm.IsListening) return 0.0;
            if (!nm.IsServer && !nm.IsConnectedClient) return 0.0;
            return nm.ServerTime.Time;
        }
    }
}
