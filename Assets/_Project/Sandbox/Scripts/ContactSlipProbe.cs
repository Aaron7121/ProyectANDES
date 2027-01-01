using System.Text;
using ANDES.Player;
using UnityEngine;

namespace ANDES.Sandbox
{
    /// <summary>
    /// Mide cuánto resbala cada mano y cada pie clavado de los escaladores de la escena, en esta máquina: la distancia
    /// entre su punto de apoyo y el hueso ya dibujado. Se lee arriba a la izquierda: ahora, y el máximo y la media desde
    /// el último reinicio (botón «Reiniciar» o tecla K). Objetivo: menos de 1 cm las manos y menos de 2 cm los pies.
    /// </summary>
    [DefaultExecutionOrder(10000)] // con la pose final del frame
    public class ContactSlipProbe : MonoBehaviour
    {
        static readonly string[] Names = { "Mano izq.", "Mano der.", "Pie izq.", "Pie der." };

        [SerializeField, Min(0f), Tooltip("Centímetros a partir de los cuales una mano clavada cuenta como resbalón.")]
        float handLimit = 1f;

        [SerializeField, Min(0f), Tooltip("Centímetros a partir de los cuales un pie clavado cuenta como resbalón.")]
        float footLimit = 2f;

        [SerializeField, Min(0.1f), Tooltip("Segundos entre búsquedas de escaladores nuevos.")]
        float refreshSeconds = 1f;

        readonly float[] now = new float[4], max = new float[4], sum = new float[4];
        readonly int[] frames = new int[4], over = new int[4];
        readonly StringBuilder text = new();
        ClimberVisual[] climbers = System.Array.Empty<ClimberVisual>();
        float nextRefresh;

        void LateUpdate()
        {
            if (Time.time >= nextRefresh)
            {
                nextRefresh = Time.time + refreshSeconds;
                climbers = FindObjectsByType<ClimberVisual>(FindObjectsSortMode.None);
            }
            if (UnityEngine.InputSystem.Keyboard.current?.kKey.wasPressedThisFrame == true) Restart();

            for (int limb = 0; limb < 4; limb++)
            {
                now[limb] = -1f;
                foreach (ClimberVisual climber in climbers)
                {
                    if (climber == null || !climber.TryGetContact(limb, out Vector3 hold, out Vector3 actual)) continue;
                    float slip = Vector3.Distance(hold, actual) * 100f;
                    now[limb] = Mathf.Max(now[limb], slip);
                    max[limb] = Mathf.Max(max[limb], slip);
                    sum[limb] += slip;
                    frames[limb]++;
                    if (slip > (limb < 2 ? handLimit : footLimit)) over[limb]++;
                }
            }
        }

        void Restart()
        {
            for (int limb = 0; limb < 4; limb++) max[limb] = sum[limb] = frames[limb] = over[limb] = 0;
        }

        void OnGUI()
        {
            text.Clear().AppendLine($"Resbalón (cm) · {climbers.Length} escalador(es)");
            for (int limb = 0; limb < 4; limb++)
            {
                int n = Mathf.Max(1, frames[limb]);
                text.Append(Names[limb]).Append("  ")
                    .Append(now[limb] < 0f ? "suelta" : now[limb].ToString("0.0"))
                    .AppendLine($"  máx {max[limb]:0.0}  media {sum[limb] / n:0.00}  fuera {100f * over[limb] / n:0.0} %");
            }
            GUI.Box(new Rect(10f, 10f, 380f, 104f), text.ToString());
            if (GUI.Button(new Rect(10f, 118f, 100f, 24f), "Reiniciar (K)")) Restart();
        }
    }
}
