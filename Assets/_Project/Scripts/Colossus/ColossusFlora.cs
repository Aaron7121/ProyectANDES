using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace ANDES.Colossus
{
    /// <summary>
    /// Flora de páramo sobre lo escalable del coloso, solo visual y local (GDD 5.2). Dos partes:
    /// <list type="bullet">
    /// <item>Musgo bajo: añade a la malla con pesos un submesh con los triángulos que tienen flora (canal A del color de
    /// vértice que escribe el exportador) y lo dibuja una vez por capa con una copia del material ANDES/ColosoFlora: Unity
    /// dibuja el último submesh con cada material que sobra, así que las capas se deforman con el esqueleto.</item>
    /// <item>Pasto: hojas sueltas (ANDES/ColosoPasto), a manchas, unas bajas y otras altas, en una malla con pesos aparte
    /// que usa los mismos huesos; cada hoja copia los pesos del vértice más cercano de su triángulo, así que se mueve
    /// con la piedra que tiene debajo. Como el pasto de Ghost of Tsushima: la forma la da el shader.</item>
    /// </list>
    /// No toca la escalada ni la red. El reparto sale de una semilla fija: igual en todas las máquinas.
    /// </summary>
    /// <remarks>
    /// Corre en Start, después de que <see cref="ColossusBody"/> agrande la malla en Awake. Cuántas capas hay y su alto
    /// salen del material (_ShellCount, _FurLength), que es el asset que se ajusta. En el Editor, los cambios al
    /// material se ven en Play.
    /// </remarks>
    [DisallowMultipleComponent]
    public class ColossusFlora : MonoBehaviour
    {
        [SerializeField, Tooltip("Material de la flora (shader ANDES/ColosoFlora). Sin asignar, no hay flora.")]
        Material flora;

        [SerializeField, Tooltip("Material del pasto (shader ANDES/ColosoPasto): cuántas hojas, dónde y qué alto lo lee " +
                                 "de ahí al arrancar. Sin asignar, sin pasto.")]
        Material grass;

        [SerializeField, Tooltip("Malla con pesos del coloso. Sin asignar, la primera de los hijos.")]
        SkinnedMeshRenderer skin;

        [SerializeField, Tooltip("Flora mínima (canal A) de algún vértice para que un triángulo lleve capas.")]
        [Range(0f, 1f)] float minFlora = 0.05f;

        static readonly int ShellIndexId = Shader.PropertyToID("_ShellIndex");
        static readonly int ShellCountId = Shader.PropertyToID("_ShellCount");

        Material[] shells = System.Array.Empty<Material>();
        Mesh ownedMesh, grassMesh;
        GameObject grassObject;

        /// <summary>Material del pasto; lo pone el montador del gólem.</summary>
        public Material Grass
        {
            get => grass;
            set => grass = value;
        }

        /// <summary>Material del musgo bajo; lo pone el montador del gólem.</summary>
        public Material Flora
        {
            get => flora;
            set => flora = value;
        }

        /// <summary>Cuántas hojas de pasto se generaron (0 sin pasto).</summary>
        public int BladeCount { get; private set; }

        void Start()
        {
            if (flora == null && grass == null) return;
            if (skin == null) skin = GetComponentInChildren<SkinnedMeshRenderer>(true);
            if (skin == null || skin.sharedMesh == null) return;

            Mesh mesh = skin.sharedMesh;
            if (!mesh.isReadable)
            {
                Debug.LogWarning($"[{nameof(ColossusFlora)}] La malla {mesh.name} no es legible: sin flora.", this);
                return;
            }
            int[] triangles = FloraTriangles(mesh, minFlora);
            if (triangles.Length == 0) return;

            if (grass != null) BuildGrass(mesh, triangles);
            if (flora == null) return;

            // Una malla del disco no se toca: se copia. La que agrandó ColossusBody ya es de esta instancia.
            if (mesh.GetInstanceID() > 0)
            {
                mesh = ownedMesh = Instantiate(mesh);
                mesh.name = skin.sharedMesh.name + " flora";
                skin.sharedMesh = mesh;
            }
            int baseSubmeshes = mesh.subMeshCount;
            mesh.subMeshCount = baseSubmeshes + 1;
            mesh.SetTriangles(triangles, baseSubmeshes, false);

            int count = Mathf.Clamp(Mathf.RoundToInt(flora.GetFloat(ShellCountId)), 1, 32);
            shells = new Material[count];
            var materials = new List<Material>(skin.sharedMaterials);
            while (materials.Count < baseSubmeshes) materials.Add(materials.Count > 0 ? materials[^1] : null);
            if (materials.Count > baseSubmeshes) materials.RemoveRange(baseSubmeshes, materials.Count - baseSubmeshes);
            for (int i = 0; i < count; i++)
            {
                shells[i] = new Material(flora) { name = $"{flora.name} · capa {i + 1}" };
                shells[i].SetFloat(ShellIndexId, i + 1);
                materials.Add(shells[i]);
            }
            skin.sharedMaterials = materials.ToArray();
        }

        // -------------------------------------------------------------------------------------------------------------
        // Pasto

        const int BladeVertices = 5; // raíz (2), mitad (2), punta (1)
        static readonly int[] BladeTriangles = { 0, 1, 2, 1, 3, 2, 2, 3, 4 };
        static readonly Vector2[] BladeUv = { new(-1, 0), new(1, 0), new(-1, 0.5f), new(1, 0.5f), new(0, 1) };

        void BuildGrass(Mesh source, int[] triangles)
        {
            float density = grass.GetFloat("_BladeDensity");
            float coverage = grass.GetFloat("_GrassCoverage");
            float tallAmount = grass.GetFloat("_TallAmount");
            float lowHeight = grass.GetFloat("_BladeHeight");
            float tallHeight = grass.GetFloat("_TallHeight");
            float width = grass.GetFloat("_BladeWidth");
            float patchScale = grass.GetFloat("_PatchScale");
            int maxBlades = Mathf.Max(0, Mathf.RoundToInt(grass.GetFloat("_MaxBlades")));

            Vector3[] v = source.vertices;
            Vector3[] n = source.normals;
            var colors = new List<Color>();
            source.GetColors(colors);
            var restXY = new List<Vector2>();
            var restZ = new List<Vector2>();
            source.GetUVs(1, restXY);
            source.GetUVs(2, restZ);
            bool hasRest = restXY.Count == v.Length && restZ.Count == v.Length;
            NativeArray<byte> bonesPerVertex = source.GetBonesPerVertex();
            NativeArray<BoneWeight1> weights = source.GetAllBoneWeights();
            if (bonesPerVertex.Length != v.Length || n.Length != v.Length) return;
            var firstWeight = new int[v.Length];
            for (int i = 1; i < v.Length; i++) firstWeight[i] = firstWeight[i - 1] + bonesPerVertex[i - 1];

            // Cuántas hojas caben: si pasan del máximo, todas se reparten más ralas.
            float expected = 0f;
            for (int t = 0; t < triangles.Length; t += 3)
                expected += Area(v, triangles, t) * density * coverage;
            float thin = expected > maxBlades ? maxBlades / expected : 1f;

            var rng = new System.Random(1607);
            var roots = new List<Vector3>();
            var normals = new List<Vector3>();
            var tangents = new List<Vector4>();
            var sizes = new List<Vector2>();
            var data = new List<Color32>();
            var sourceVertex = new List<int>();
            for (int t = 0; t < triangles.Length; t += 3)
            {
                int a = triangles[t], b = triangles[t + 1], c = triangles[t + 2];
                float want = Area(v, triangles, t) * density * thin;
                int blades = (int)want + (rng.NextDouble() < want - (int)want ? 1 : 0);
                for (int k = 0; k < blades; k++)
                {
                    // Punto al azar en el triángulo.
                    float r1 = Mathf.Sqrt((float)rng.NextDouble()), r2 = (float)rng.NextDouble();
                    float wa = 1f - r1, wb = r1 * (1f - r2), wc = r1 * r2;
                    float floraHere = colors[a].a * wa + colors[b].a * wb + colors[c].a * wc;
                    if (floraHere < 0.3f) continue;
                    Vector3 rest = hasRest
                        ? new Vector3(restXY[a].x * wa + restXY[b].x * wb + restXY[c].x * wc,
                                      restXY[a].y * wa + restXY[b].y * wb + restXY[c].y * wc,
                                      restZ[a].x * wa + restZ[b].x * wb + restZ[c].x * wc)
                        : v[a] * wa + v[b] * wb + v[c] * wc;

                    // Manchas: aquí hay pasto o no, y si lo hay, bajo o alto. Bordes irregulares, no en línea.
                    float patch = Fbm(rest * patchScale);
                    float edge = Mathf.InverseLerp(1f - coverage, 1f - coverage + 0.12f, patch + ((float)rng.NextDouble() - 0.5f) * 0.06f);
                    if (edge <= 0f) continue;
                    float tall = Smooth(Mathf.InverseLerp(1f - tallAmount - 0.08f, 1f - tallAmount + 0.08f,
                                                          Fbm(rest * patchScale * 0.7f + new Vector3(31.7f, 7.3f, 11.1f))));
                    float height = Mathf.Lerp(lowHeight, tallHeight, tall) * Mathf.Lerp(0.55f, 1.25f, (float)rng.NextDouble())
                                   * Mathf.Lerp(0.45f, 1f, edge) * Mathf.Clamp01(floraHere);
                    Vector3 normal = (n[a] * wa + n[b] * wb + n[c] * wc).normalized;
                    Vector3 any = Mathf.Abs(normal.y) < 0.9f ? Vector3.up : Vector3.right;
                    Vector3 side = Vector3.Cross(normal, any).normalized;
                    side = Quaternion.AngleAxis((float)rng.NextDouble() * 360f, normal) * side;

                    float straw = Smooth(Mathf.InverseLerp(0.45f, 0.65f, Fbm(rest * patchScale * 1.3f + new Vector3(5.1f, 2.2f, 9.9f))));
                    straw = Mathf.Clamp01(straw * 0.8f + tall * 0.35f);
                    float accent = Smooth(Mathf.InverseLerp(0.72f, 0.8f, Fbm(rest * patchScale * 2.1f + new Vector3(71f, 3f, 17f))));

                    roots.Add(v[a] * wa + v[b] * wb + v[c] * wc);
                    normals.Add(normal);
                    tangents.Add(new Vector4(side.x, side.y, side.z, 1f));
                    sizes.Add(new Vector2(height, width * Mathf.Lerp(0.7f, 1.3f, (float)rng.NextDouble())));
                    data.Add(new Color(
                        (float)rng.NextDouble(), straw, accent * (1f - straw * 0.5f), (float)rng.NextDouble()));
                    sourceVertex.Add(wa >= wb && wa >= wc ? a : wb >= wc ? b : c);
                }
            }
            BladeCount = roots.Count;
            if (BladeCount == 0)
            {
                bonesPerVertex.Dispose();
                weights.Dispose();
                return;
            }

            int vertexCount = BladeCount * BladeVertices;
            var positions = new Vector3[vertexCount];
            var vNormals = new Vector3[vertexCount];
            var vTangents = new Vector4[vertexCount];
            var uv0 = new Vector2[vertexCount];
            var uv1 = new Vector2[vertexCount];
            var vColors = new Color32[vertexCount];
            var indices = new int[BladeCount * BladeTriangles.Length];
            int weightCount = 0;
            foreach (int src in sourceVertex) weightCount += bonesPerVertex[src] * BladeVertices;
            var outBones = new NativeArray<byte>(vertexCount, Allocator.Temp);
            var outWeights = new NativeArray<BoneWeight1>(weightCount, Allocator.Temp);
            int w = 0;
            for (int i = 0; i < BladeCount; i++)
            {
                int src = sourceVertex[i];
                for (int k = 0; k < BladeVertices; k++)
                {
                    int vi = i * BladeVertices + k;
                    positions[vi] = roots[i];
                    vNormals[vi] = normals[i];
                    vTangents[vi] = tangents[i];
                    uv0[vi] = BladeUv[k];
                    uv1[vi] = sizes[i];
                    vColors[vi] = data[i];
                    outBones[vi] = bonesPerVertex[src];
                    for (int j = 0; j < bonesPerVertex[src]; j++) outWeights[w++] = weights[firstWeight[src] + j];
                }
                for (int k = 0; k < BladeTriangles.Length; k++)
                    indices[i * BladeTriangles.Length + k] = i * BladeVertices + BladeTriangles[k];
            }

            grassMesh = new Mesh { name = "Pasto del coloso", indexFormat = IndexFormat.UInt32 };
            grassMesh.vertices = positions;
            grassMesh.normals = vNormals;
            grassMesh.tangents = vTangents;
            grassMesh.uv = uv0;
            grassMesh.uv2 = uv1;
            grassMesh.colors32 = vColors;
            grassMesh.triangles = indices;
            grassMesh.SetBoneWeights(outBones, outWeights);
            grassMesh.bindposes = source.bindposes;
            Bounds bounds = source.bounds;
            bounds.Expand(tallHeight * 2.5f);
            grassMesh.bounds = bounds;
            outBones.Dispose();
            outWeights.Dispose();
            bonesPerVertex.Dispose();
            weights.Dispose();

            grassObject = new GameObject("Pasto") { layer = skin.gameObject.layer };
            grassObject.transform.SetParent(skin.transform, false);
            var renderer = grassObject.AddComponent<SkinnedMeshRenderer>();
            renderer.sharedMesh = grassMesh;
            renderer.bones = skin.bones;
            renderer.rootBone = skin.rootBone;
            renderer.sharedMaterial = grass;
            renderer.quality = skin.quality;
            renderer.updateWhenOffscreen = true;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
        }

        static float Area(Vector3[] v, int[] tri, int t) =>
            0.5f * Vector3.Cross(v[tri[t + 1]] - v[tri[t]], v[tri[t + 2]] - v[tri[t]]).magnitude;

        static float Smooth(float x) => x * x * (3f - 2f * x);

        // Ruido de valor 3D (0..1) y su suma de dos octavas: manchas con bordes irregulares.
        static float Fbm(Vector3 p) => ValueNoise(p) * 0.65f + ValueNoise(p * 2.7f + new Vector3(13.1f, 5.7f, 2.9f)) * 0.35f;

        static float ValueNoise(Vector3 p)
        {
            int x = Mathf.FloorToInt(p.x), y = Mathf.FloorToInt(p.y), z = Mathf.FloorToInt(p.z);
            float fx = Smooth(p.x - x), fy = Smooth(p.y - y), fz = Smooth(p.z - z);
            float Lerp3(int dz) =>
                Mathf.Lerp(Mathf.Lerp(Hash(x, y, z + dz), Hash(x + 1, y, z + dz), fx),
                           Mathf.Lerp(Hash(x, y + 1, z + dz), Hash(x + 1, y + 1, z + dz), fx), fy);
            return Mathf.Lerp(Lerp3(0), Lerp3(1), fz);
        }

        static float Hash(int x, int y, int z)
        {
            unchecked
            {
                uint h = (uint)x * 374761393u + (uint)y * 668265263u + (uint)z * 2147483647u;
                h = (h ^ (h >> 13)) * 1274126177u;
                return ((h ^ (h >> 16)) & 0xFFFFFF) / 16777215f;
            }
        }

#if UNITY_EDITOR
        // Para ajustar el material en Play y verlo al momento.
        void Update()
        {
            if (flora == null) return;
            for (int i = 0; i < shells.Length; i++)
            {
                if (shells[i] == null) continue;
                shells[i].CopyPropertiesFromMaterial(flora);
                shells[i].SetFloat(ShellIndexId, i + 1);
            }
        }
#endif

        void OnDestroy()
        {
            foreach (Material m in shells)
                if (m != null) Destroy(m);
            shells = System.Array.Empty<Material>();
            if (ownedMesh != null) Destroy(ownedMesh);
            if (grassMesh != null) Destroy(grassMesh);
            if (grassObject != null) Destroy(grassObject);
        }

        // Triángulos con algún vértice con flora, solo de la piedra (submesh 0): los demás materiales del modelo (los ojos
        // emisivos y lo que venga) no llevan musgo ni pasto.
        static int[] FloraTriangles(Mesh mesh, float min)
        {
            var colors = new List<Color>();
            mesh.GetColors(colors);
            if (colors.Count != mesh.vertexCount || mesh.subMeshCount == 0) return System.Array.Empty<int>();
            var result = new List<int>();
            var indices = new List<int>();
            for (int s = 0; s < 1; s++)
            {
                mesh.GetTriangles(indices, s);
                for (int t = 0; t + 2 < indices.Count; t += 3)
                {
                    int a = indices[t], b = indices[t + 1], c = indices[t + 2];
                    if (colors[a].a < min && colors[b].a < min && colors[c].a < min) continue;
                    result.Add(a);
                    result.Add(b);
                    result.Add(c);
                }
            }
            return result.ToArray();
        }
    }
}
