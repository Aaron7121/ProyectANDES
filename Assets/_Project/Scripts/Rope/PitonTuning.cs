using UnityEngine;

namespace ANDES.Rope
{
    /// <summary>
    /// Números del ancla con cuerda (S4 · B5, issue #88; GDD 4.2, 4.5 y 4.6). Valores iniciales del D1, no finales. Mismo
    /// asset en todas las máquinas; lo que decide el anfitrión (cuántas, cuánto duran, a qué distancia se ata uno) se lee
    /// en el anfitrión. Lo que se recupera colgado está en <c>ClimbTuning</c>, porque lo aplica el motor del escalador.
    /// </summary>
    [CreateAssetMenu(fileName = "PitonTuning", menuName = "ANDES/Cuerda/Piton Tuning")]
    public class PitonTuning : ScriptableObject
    {
        [Header("Reglas (GDD 4.5 y 4.6)")]
        [Tooltip("Anclas por encuentro para todo el grupo. La siguiente se rechaza con aviso; el reinicio las devuelve.")]
        [Min(0)] public int maxPerEncounter = 3;

        [Tooltip("Segundos que dura un ancla desde que se clava, con uno atado o ninguno; con n atados se gasta n veces más " +
                 "rápido (GDD 4.2). Al agotarse, quien cuelga de ella cae.")]
        [Min(1f)] public float lifetimeSeconds = 60f;

        [Tooltip("Segundos antes de agotarse en que avisa: la cuerda se deshilacha y se lee en texto.")]
        [Min(0f)] public float warningSeconds = 3f;

        [Tooltip("Largo fijo de la cuerda, en metros: atado se trepa libre dentro de él y no se va más lejos.")]
        [Min(1f)] public float ropeLength = 8f;

        [Tooltip("Distancia máxima (m) del pecho a un ancla para atarse a ella, tenga o no otros atados (cordada).")]
        [Min(0.1f)] public float tetherRadius = 1.5f;

        [Tooltip("Aliento que cuesta atarse a un ancla ya clavada. Clavar la propia no cuesta.")]
        [Min(0f)] public float tetherCost = 10f;

        [Header("Cordada entre compañeros, en línea y de hasta 4 (GDD 4.2, 21 dic 2026; valores propuestos)")]
        [Tooltip("Largo fijo de cada tramo entre dos vecinos de la cordada, en metros. Con 4 en línea caben 3 tramos.")]
        [Min(1f)] public float partnerRopeLength = 8f;

        [Tooltip("Distancia máxima (m) del pecho al centro del compañero para atarse a él.")]
        [Min(0.1f)] public float partnerTieRadius = 2f;

        [Tooltip("Aliento que cuesta atarse a un compañero. Lo paga quien ata. No gasta ancla del contador.")]
        [Min(0f)] public float partnerTieCost = 10f;

        [Tooltip("Segundos que aguanta cada tramo con alguien colgado de él. Al agotarse se rompe y quien colgaba cae (o lo " +
                 "para su otro tramo). Sin carga no se gasta. Atarse de nuevo da un tramo nuevo.")]
        [Min(1f)] public float partnerResistanceSeconds = 15f;

        [Tooltip("Aliento que pierde de golpe quien sostiene cuando la cuerda para la caída del otro (el tirón). Si no le " +
                 "alcanza, queda agotado y, agarrado, se suelta.")]
        [Min(0f)] public float partnerCatchCost = 15f;

        [Tooltip("Aliento por segundo que pierde quien sostiene mientras el otro cuelga (la tensión), además de lo que ya " +
                 "gaste agarrado o recupere de pie.")]
        [Min(0f)] public float partnerTensionPerSecond = 5f;

        [Tooltip("Aliento por segundo que recupera quien cuelga de un compañero sin subir. El ancla usa " +
                 "ClimbTuning.ropeHangRecoveryPerSecond (30).")]
        [Min(0f)] public float partnerHangRecoveryPerSecond = 30f;

        [Tooltip("Metros que la cuerda puede tirar de golpe de un compañero. Si cayendo con la cuerda floja se separan más " +
                 "que su largo y esto, la cuerda se suelta en vez de arrastrar al otro de un salto.")]
        [Min(0.1f)] public float partnerSnapLimit = 2.5f;

        [Header("Validación en el anfitrión")]
        [Tooltip("Metros de margen sobre el radio al validar un atado: el anfitrión ve al cliente con algo de retraso y mide " +
                 "desde el centro del cuerpo, no desde el pecho como el cliente.")]
        [Min(0f)] public float hostSlack = 1f;

        [Tooltip("Distancia máxima (m) entre el pecho del escalador y el punto donde dice clavar el ancla.")]
        [Min(0.1f)] public float placeReach = 2f;

        [Tooltip("Metros que el ancla queda fuera de la pared: la cuerda sale del aire y no de dentro de la pared, y así " +
                 "puede rodear lo que tenga delante. Mayor que ClimbTuning.ropeUnwrapRadius.")]
        [Min(0f)] public float anchorStandOff = 0.15f;

        [Header("Pool de la cuerda y las anclas (ADR-027)")]
        [Tooltip("Anclas dibujadas que se crean al cargar, apagadas, para no crearlas al clavar.")]
        [Min(0)] public int prewarmPitons = 3;

        [Tooltip("Cuerdas dibujadas que se crean al cargar: una por escalador (hasta 4).")]
        [Min(0)] public int prewarmRopes = 4;

        [Tooltip("Cuántas piezas de cada tipo se guardan apagadas como mucho; las que sobran se destruyen.")]
        [Min(0)] public int maxPooled = 16;

        [Header("Presentación local")]
        [Tooltip("Segmentos de la cuerda simulada (verlet). Solo se ve; no viaja por la red.")]
        [Range(4, 48)] public int ropeSegments = 16;

        [Tooltip("Iteraciones por frame de la restricción de largo de la cuerda.")]
        [Range(1, 30)] public int ropeIterations = 10;

        [Tooltip("Grosor de la cuerda, en metros.")]
        [Min(0.005f)] public float ropeWidth = 0.05f;

        [Tooltip("Segundos que se ve un aviso (sin anclas, ancla ocupada, sin aliento) en pantalla.")]
        [Min(0.5f)] public float noticeSeconds = 2.5f;

        [Tooltip("Radio del anillo del tiempo alrededor del ancla, en metros.")]
        [Min(0.05f)] public float ringRadius = 0.35f;

        public Color ropeColor = new(0.85f, 0.7f, 0.45f);
        public Color frayColor = new(1f, 0.35f, 0.2f);
    }
}
