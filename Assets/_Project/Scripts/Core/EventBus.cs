using System;
using System.Collections.Generic;
using UnityEngine;

namespace ANDES.Core
{
    /// <summary>
    /// Bus de eventos tipado y local (ADR-025): comunicación desacoplada entre módulos que no se conocen. Quien publica no
    /// sabe quién escucha, y un módulo nuevo (el audio, los efectos, la telemetría, un segundo coloso) se suscribe sin
    /// que la tabla de dependencias del README cambie, porque el bus vive en Core y todos dependen de Core.
    /// <para><b>Local, nunca de red.</b> Un evento se publica y se entrega en la misma máquina y en el mismo frame. Lo
    /// que tiene que llegar a las demás máquinas sigue yendo por NetworkVariable o RPC (ADR-002); el bus solo reparte,
    /// dentro de cada máquina, lo que esa máquina ya sabe. Por eso cada evento dice en su documentación dónde se
    /// publica: solo en el anfitrión, o en todas las máquinas a partir del estado replicado.</para>
    /// <para>Los eventos son structs (sin basura por publicación) y su tipo es la clave: no hay cadenas ni
    /// <c>object</c>. Un suscriptor que lanza una excepción no impide que los demás reciban el evento. Suscribirse o
    /// borrarse mientras se reparte un evento vale a partir del siguiente. El mapa de eventos está en el GDD v2 y en el
    /// TDD (ADR-025).</para>
    /// </summary>
    public static class EventBus
    {
        static readonly List<Action> resets = new List<Action>();

        /// <summary>Depuración: escribe en la consola cada evento publicado y a cuántos llegó.</summary>
        public static bool Trace { get; set; }

        /// <summary>Se suscribe a los eventos de tipo <typeparamref name="T"/>. Suscribirse dos veces no duplica.</summary>
        public static void Subscribe<T>(Action<T> handler) where T : struct => Channel<T>.Add(handler);

        /// <summary>Deja de recibir los eventos de tipo <typeparamref name="T"/>. Sin suscripción, no hace nada.</summary>
        public static void Unsubscribe<T>(Action<T> handler) where T : struct => Channel<T>.Remove(handler);

        /// <summary>Entrega el evento, en esta máquina y ahora, a todos los suscritos a su tipo.</summary>
        public static void Publish<T>(T e) where T : struct
        {
            int delivered = Channel<T>.Publish(e);
            if (Trace) Debug.Log($"[{nameof(EventBus)}] {typeof(T).Name} {e} → {delivered} suscriptor(es)");
        }

        /// <summary>Suscriptores actuales de <typeparamref name="T"/> (pruebas y depuración).</summary>
        public static int SubscriberCount<T>() where T : struct => Channel<T>.Count;

        /// <summary>Borra todas las suscripciones de todos los tipos. Lo llama Unity al entrar en Play y las pruebas.</summary>
        public static void Clear()
        {
            foreach (Action reset in resets) reset();
        }

        // Con la recarga de dominio desactivada al entrar en Play, lo estático sobrevive entre partidas.
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetOnPlay()
        {
            Clear();
            Trace = false;
        }

        // Un canal por tipo de evento: la lista de suscriptores y una copia para repartir sin que cambie a mitad.
        static class Channel<T> where T : struct
        {
            static readonly List<Action<T>> handlers = new List<Action<T>>();
            static Action<T>[] snapshot = Array.Empty<Action<T>>();
            static bool dirty;

            static Channel() => resets.Add(() =>
            {
                handlers.Clear();
                snapshot = Array.Empty<Action<T>>();
                dirty = false;
            });

            public static int Count => handlers.Count;

            public static void Add(Action<T> handler)
            {
                if (handler == null || handlers.Contains(handler)) return;
                handlers.Add(handler);
                dirty = true;
            }

            public static void Remove(Action<T> handler)
            {
                if (handler != null && handlers.Remove(handler)) dirty = true;
            }

            public static int Publish(T e)
            {
                if (dirty)
                {
                    snapshot = handlers.ToArray();
                    dirty = false;
                }
                Action<T>[] current = snapshot;
                foreach (Action<T> handler in current)
                {
                    try
                    {
                        handler(e);
                    }
                    catch (Exception exception)
                    {
                        Debug.LogException(exception);
                    }
                }
                return current.Length;
            }
        }
    }
}
