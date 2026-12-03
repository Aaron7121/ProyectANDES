using System;
using System.Collections.Generic;

namespace ANDES.Core
{
    /// <summary>
    /// Object Pooling genérico (ADR-027): en vez de crear y destruir objetos que van y vienen, se guardan desactivados y
    /// se reutilizan. Crear un GameObject con su LineRenderer y destruirlo después cuesta asignaciones de memoria y pasadas
    /// del recolector de basura, que se notan como tirones justo en los momentos de más acción. En ANDES lo usa la cuerda:
    /// cada ancla que se clava y cada escalador que se ata dibujan sus piezas (<c>PitonVisual</c>, <c>RopeLine</c>), que
    /// desaparecen cuando el ancla se agota, alguien se desata o se reinicia el encuentro.
    /// <para>C# puro, sin Unity, para probarlo en EditMode: qué es «crear», «activar», «desactivar» y «destruir» lo dice
    /// quien lo usa con delegados. Es el mismo patrón que <c>UnityEngine.Pool.ObjectPool</c>, escrito aquí para que el
    /// equipo lo explique y lo pruebe, con contadores para depurar. No es seguro entre hilos (Unity usa uno).</para>
    /// </summary>
    public sealed class Pool<T> where T : class
    {
        readonly Func<T> create;
        readonly Action<T> onGet, onRelease, onDestroy;
        readonly Stack<T> inactive = new Stack<T>();
        readonly HashSet<T> idle = new HashSet<T>();

        /// <param name="create">Crea un objeto nuevo cuando no queda ninguno guardado.</param>
        /// <param name="onGet">Al sacarlo (por ejemplo, activar su GameObject).</param>
        /// <param name="onRelease">Al devolverlo (desactivarlo y borrar su estado).</param>
        /// <param name="onDestroy">Al tirarlo de verdad: si sobra por encima de <paramref name="maxInactive"/> o en
        /// <see cref="Clear"/>.</param>
        /// <param name="maxInactive">Cuántos se guardan como mucho; los que sobran se destruyen.</param>
        public Pool(Func<T> create, Action<T> onGet = null, Action<T> onRelease = null, Action<T> onDestroy = null,
            int maxInactive = 32)
        {
            this.create = create ?? throw new ArgumentNullException(nameof(create));
            this.onGet = onGet;
            this.onRelease = onRelease;
            this.onDestroy = onDestroy;
            MaxInactive = Math.Max(0, maxInactive);
        }

        public int MaxInactive { get; }

        /// <summary>Fuera del pool, en uso.</summary>
        public int CountActive { get; private set; }

        /// <summary>Guardados, listos para reutilizar.</summary>
        public int CountInactive => inactive.Count;

        /// <summary>Cuántos se han creado en total (depuración: si no deja de subir, algo no se devuelve).</summary>
        public int Created { get; private set; }

        /// <summary>Cuántas veces se reutilizó uno guardado en vez de crearlo.</summary>
        public int Reused { get; private set; }

        /// <summary>Crea y guarda objetos por adelantado (al cargar), para no crearlos en mitad de la acción.</summary>
        public void Prewarm(int count)
        {
            for (int i = inactive.Count; i < Math.Min(count, MaxInactive); i++)
            {
                T item = create();
                Created++;
                onRelease?.Invoke(item);
                inactive.Push(item);
                idle.Add(item);
            }
        }

        /// <summary>Saca uno guardado o, si no hay, crea uno nuevo.</summary>
        public T Get()
        {
            T item;
            if (inactive.Count > 0)
            {
                item = inactive.Pop();
                idle.Remove(item);
                Reused++;
            }
            else
            {
                item = create();
                Created++;
            }
            CountActive++;
            onGet?.Invoke(item);
            return item;
        }

        /// <summary>
        /// Devuelve uno que ya no se usa. Si ya estaba devuelto no hace nada (devolverlo dos veces lo daría a dos dueños).
        /// Si el pool está lleno, lo destruye.
        /// </summary>
        public void Release(T item)
        {
            if (item == null || idle.Contains(item)) return;
            CountActive = Math.Max(0, CountActive - 1);
            onRelease?.Invoke(item);
            if (inactive.Count >= MaxInactive)
            {
                onDestroy?.Invoke(item);
                return;
            }
            inactive.Push(item);
            idle.Add(item);
        }

        /// <summary>Destruye todos los guardados (al despawnear). Los que están en uso los destruye quien los tiene.</summary>
        public void Clear()
        {
            while (inactive.Count > 0) onDestroy?.Invoke(inactive.Pop());
            idle.Clear();
        }
    }
}
