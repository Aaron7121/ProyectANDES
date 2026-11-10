using System.Collections.Generic;
using System.Text;
using ANDES.Player;
using UnityEngine;

namespace ANDES.Sandbox
{
    /// <summary>
    /// S1 · C3 (issue #36), código desechable. Mide tirones de los escaladores sobre la plataforma móvil, en cada máquina
    /// y para cada copia (la propia y las de los compañeros). Mira la posición de cada escalador en el espacio local de la
    /// plataforma: agarrado a la pared, ahí solo debería moverse a la velocidad de trepar (1,5 m/s), sea cual sea el
    /// movimiento de la plataforma. Cuenta como tirón un frame en que va más rápido que <see cref="jerkSpeed"/>.
    /// Aparte cuenta los saltos de la propia plataforma (correcciones del tiempo del servidor en un cliente), para
    /// separar las dos causas. Lo muestra arriba a la izquierda y lo escribe en la consola cada <see cref="logInterval"/> s.
    /// <para>Se ejecuta al final del frame, después de que <c>ClimberSync</c> coloque a los compañeros (LateUpdate).</para>
    /// </summary>
    [DefaultExecutionOrder(10000)]
    public class PlatformJitterProbe : MonoBehaviour
    {
        [SerializeField, Tooltip("Plataforma que se mueve. Las posiciones se miden en su espacio local.")]
        MovingPlatformSpike platform;

        [SerializeField, Min(0.1f), Tooltip("Velocidad en el espacio de la plataforma, en m/s, por encima de la cual un " +
                                            "frame agarrado cuenta como tirón. Por defecto, el doble de trepar.")]
        float jerkSpeed = 3f;

        [SerializeField, Min(1f), Tooltip("Un frame cuenta como salto de la plataforma si se mueve más rápido que su " +
                                          "velocidad máxima por este factor.")]
        float platformJumpFactor = 2f;

        [SerializeField, Min(0.5f), Tooltip("Segundos entre cada resumen en la consola.")]
        float logInterval = 5f;

        class Track
        {
            public ClimberSync Climber;
            public Vector3 LastLocal;
            public bool HadSample;
            public float Speed;      // último frame, m/s en el espacio de la plataforma
            public float WindowMax;  // máximo agarrado desde el último resumen
            public int Jerks;        // tirones agarrado desde que empezó
        }

        readonly List<Track> tracks = new();
        readonly StringBuilder text = new();
        Vector3 lastPlatformPosition;
        double lastPlatformTime;
        bool hasPlatformSample;
        GUIStyle labelStyle;
        float platformWindowMax;
        int platformJumps;
        float nextRefresh;
        float nextLog;

        void Reset() => platform = GetComponentInParent<MovingPlatformSpike>();

        void LateUpdate()
        {
            if (platform == null) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            if (Time.unscaledTime >= nextRefresh) RefreshClimbers();
            MeasurePlatform(dt);

            Transform frame = platform.transform;
            foreach (Track track in tracks)
            {
                if (track.Climber == null || !track.Climber.IsSpawned) continue;

                Vector3 local = frame.InverseTransformPoint(track.Climber.transform.position);
                track.Speed = track.HadSample ? (local - track.LastLocal).magnitude / dt : 0f;
                track.LastLocal = local;
                track.HadSample = true;

                if (track.Climber.State != ClimberState.Climb) continue;
                if (track.Speed > track.WindowMax) track.WindowMax = track.Speed;
                if (track.Speed > jerkSpeed) track.Jerks++;
            }

            if (Time.unscaledTime >= nextLog)
            {
                nextLog = Time.unscaledTime + logInterval;
                Debug.Log($"[Spike C3] {Summary()}");
                foreach (Track track in tracks) track.WindowMax = 0f;
                platformWindowMax = 0f;
            }
        }

        void MeasurePlatform(float dt)
        {
            Vector3 position = platform.transform.position;
            // Sin hora del servidor (0) la plataforma está en el origen: el paso a la hora real al conectarse no cuenta.
            bool timed = platform.SampleTime > 0.0 && lastPlatformTime > 0.0;
            lastPlatformTime = platform.SampleTime;
            if (hasPlatformSample && timed)
            {
                float speed = (position - lastPlatformPosition).magnitude / dt;
                if (speed > platformWindowMax) platformWindowMax = speed;
                if (platform.MaxSpeed > 0f && speed > platform.MaxSpeed * platformJumpFactor) platformJumps++;
            }
            lastPlatformPosition = position;
            hasPlatformSample = true;
        }

        // Los escaladores aparecen y desaparecen con las conexiones: se repasa la lista una vez por segundo.
        void RefreshClimbers()
        {
            nextRefresh = Time.unscaledTime + 1f;
            tracks.RemoveAll(t => t.Climber == null);
            foreach (ClimberSync climber in FindObjectsByType<ClimberSync>(FindObjectsSortMode.None))
                if (!tracks.Exists(t => t.Climber == climber)) tracks.Add(new Track { Climber = climber });
        }

        string Summary()
        {
            text.Clear();
            float fps = Time.smoothDeltaTime > 0f ? 1f / Time.smoothDeltaTime : 0f;
            text.Append($"{fps:0} fps, {platform.Settings} | plataforma máx {platformWindowMax:0.00} m/s " +
                        $"(tope {platform.MaxSpeed:0.00}), saltos {platformJumps}");
            foreach (Track track in tracks)
            {
                if (track.Climber == null || !track.Climber.IsSpawned) continue;
                string who = track.Climber.IsOwner ? "propio" : "compañero";
                text.Append($" | J{track.Climber.OwnerClientId} {who} {track.Climber.State}: " +
                            $"ahora {track.Speed:0.00} m/s, máx agarrado {track.WindowMax:0.00}, tirones {track.Jerks}");
            }
            return text.ToString();
        }

        void OnGUI()
        {
            if (platform == null) return;
            const float Width = 560f;
            labelStyle ??= new GUIStyle(GUI.skin.label) { wordWrap = true };
            string body = Summary().Replace(" | ", "\n");
            float height = labelStyle.CalcHeight(new GUIContent(body), Width) + 4f;
            // Debajo de la línea de RTT del banco de red.
            GUI.Box(new Rect(6f, 36f, Width + 8f, height + 22f), "Spike C3 · velocidad en el espacio de la plataforma");
            GUI.Label(new Rect(10f, 56f, Width, height), body, labelStyle);
        }
    }
}
