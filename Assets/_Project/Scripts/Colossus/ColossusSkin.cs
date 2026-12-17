using UnityEngine;

namespace ANDES.Colossus
{
    /// <summary>
    /// Agranda la malla con pesos del coloso al tamaño del asset sin escalar los huesos (ADR-017). Lo llama
    /// <see cref="ColossusBody"/> al aplicar el tamaño.
    /// <para>El tamaño aleja cada hueso de su padre (ColossusBody en reposo, ColossusClips en cada frame tras muestrear
    /// los clips), es decir, agranda el esqueleto desde su raíz sin girar ni escalar ningún hueso. La malla se agranda
    /// igual: cada vértice se aleja de la raíz del esqueleto, y cada bindpose conserva el giro del hueso con su posición
    /// alejada. Así la malla, que es una sola pieza, se dobla en las uniones al animar en vez de abrirse, y coincide con
    /// los colliders de cada hueso, que se agrandan igual. No depende de dónde estén los huesos al llamarlo y sale solo del
    /// asset, así que es igual en todas las máquinas.</para>
    /// </summary>
    public static class ColossusSkin
    {
        /// <summary>
        /// Devuelve una copia de la malla de <paramref name="skin"/> agrandada por <paramref name="k"/> y ya asignada al
        /// renderer, o null si la malla no se puede leer. La raíz es el padre del hueso raíz del renderer (la que no se
        /// aleja). Quien llama destruye la copia al terminar.
        /// </summary>
        public static Mesh Resize(SkinnedMeshRenderer skin, float k)
        {
            Mesh source = skin.sharedMesh;
            if (source == null || !source.isReadable) return null;

            Transform root = skin.rootBone != null && skin.rootBone.parent != null ? skin.rootBone.parent : skin.transform;
            Vector3 e = skin.transform.InverseTransformPoint(root.position); // raíz del esqueleto, en el espacio de la malla

            Matrix4x4[] bind = source.bindposes;
            for (int b = 0; b < bind.Length; b++)
            {
                Matrix4x4 boneToMesh = bind[b].inverse;
                Vector3 t = boneToMesh.GetColumn(3);
                boneToMesh.SetColumn(3, (Vector4)(e + k * (t - e)) + new Vector4(0f, 0f, 0f, 1f));
                bind[b] = boneToMesh.inverse;
            }

            Mesh mesh = Object.Instantiate(source);
            mesh.name = $"{source.name} x{k:0.##}";
            Vector3[] v = mesh.vertices;
            for (int i = 0; i < v.Length; i++) v[i] = e + k * (v[i] - e);
            mesh.vertices = v;
            mesh.bindposes = bind;
            mesh.RecalculateBounds();
            skin.sharedMesh = mesh;
            skin.localBounds = mesh.bounds;
            return mesh;
        }
    }
}
