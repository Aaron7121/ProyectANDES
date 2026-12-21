using System.Collections.Generic;
using UnityEngine;

namespace ANDES.Core
{
    /// <summary>
    /// Lo que otros módulos pueden leer de un escalador sin depender de Player (S4 · B1, issue #82; ADR-021). Lo
    /// implementa Player en cada escalador spawneado y se registra en <see cref="ClimberRegistry"/>; Encounter lo usa para
    /// validar en el anfitrión quién activa un punto débil y para pedir la activación desde la copia local. La tabla de
    /// dependencias del README no cambia: Player y Encounter ya dependen de Core.
    /// <para>En la copia del dueño el agarre sale de su motor; en las demás (el anfitrión validando a un cliente), de la
    /// última pose replicada en espacio local de la parte agarrada (ADR-002 y ADR-006), no de la que se ve interpolada.</para>
    /// </summary>
    public interface IClimberView
    {
        /// <summary>Id de red del cliente dueño de este escalador.</summary>
        ulong OwnerClientId { get; }

        /// <summary>True en la copia del jugador de esta máquina.</summary>
        bool IsOwner { get; }

        /// <summary>Centro del cuerpo en mundo, tal como se ve en esta máquina: sirve para revelar lo cercano.</summary>
        Vector3 BodyCenter { get; }

        /// <summary>
        /// Si está agarrado (escalando, no de pie, cayendo ni en un salto en la pared): la parte agarrada
        /// (<paramref name="frame"/>, el transform de la superficie) y el centro del cuerpo en el espacio local de esa parte.
        /// </summary>
        bool TryGetGrip(out Transform frame, out Vector3 localBodyCenter);

        /// <summary>Fuera de juego (vida a cero). Hasta el desplomado del B6, la vida en cero.</summary>
        bool IsIncapacitated { get; }

        /// <summary>
        /// Solo en la copia del dueño: el jugador quiere activar (acción «Activar», en mantener o alternar según sus
        /// preferencias; GDD 8). En las demás copias, false.
        /// </summary>
        bool ActivateWanted { get; }

        /// <summary>
        /// La activación terminó sola (se completó o se cortó): en alternar, la apaga para que no quede encendida sin un
        /// toque nuevo. En mantener no hace nada.
        /// </summary>
        void CancelActivate();
    }

    /// <summary>
    /// Escaladores spawneados en esta máquina (ADR-021). Cada uno se añade al spawnear y se quita al despawnear. Estático
    /// por proceso: en Multiplayer Play Mode cada jugador virtual es un proceso aparte.
    /// </summary>
    public static class ClimberRegistry
    {
        // Una base de apoyo también cuenta aunque el jugador no esté usando el agarre.
        public static bool OnBody(IClimberView climber, Transform root) =>
            !climber.IsIncapacitated && (climber is IImpactTarget target ? target.Riding(root) :
                climber.TryGetGrip(out Transform frame, out _) && frame != null && frame.IsChildOf(root));

        public static bool HasRider(Transform root)
        {
            for (int i = 0; i < All.Count; ++i)
                if (OnBody(All[i], root)) return true;
            return false;
        }

        static readonly List<IClimberView> climbers = new();

        /// <summary>Todos los escaladores spawneados aquí, propios y ajenos.</summary>
        public static IReadOnlyList<IClimberView> All => climbers;

        /// <summary>El escalador del jugador de esta máquina, o null (servidor sin jugador, o aún sin spawnear).</summary>
        public static IClimberView Local
        {
            get
            {
                foreach (IClimberView climber in climbers)
                    if (climber.IsOwner)
                        return climber;
                return null;
            }
        }

        public static void Add(IClimberView climber)
        {
            if (climber != null && !climbers.Contains(climber)) climbers.Add(climber);
        }

        public static void Remove(IClimberView climber) => climbers.Remove(climber);

        /// <summary>El escalador de ese cliente, o null si no hay ninguno spawneado aquí.</summary>
        public static IClimberView Find(ulong clientId)
        {
            foreach (IClimberView climber in climbers)
                if (climber.OwnerClientId == clientId)
                    return climber;
            return null;
        }

        // Con la recarga de dominio desactivada al entrar en Play, lo estático sobrevive entre partidas.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetOnPlay() => climbers.Clear();
    }
}
