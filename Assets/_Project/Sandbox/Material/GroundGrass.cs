using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace ANDES.World
{
    /// <summary>
    /// Pasto del escenario: reparte matas sobre los colliders del suelo y las dibuja con el shader ANDES/ColosoPasto, el
    /// mismo del coloso (viento y forma de la hoja incluidos). Solo visual y local: no toca la red ni la escalada.
    /// Usa rayos contra los MeshCollider, así que la malla del FBX no necesita Read/Write.
    /// </summary>
    /// <remarks>
    /// El centro es este objeto, y el rayo baja desde su altura + rayHeight. Para verlo sin entrar en Play: menú del
    /// componente (tres puntos) > Regenerar pasto. Lo generado no se guarda en la escena.
    /// </remarks>
    [DisallowMultipleComponent]
    public class GroundGrass : MonoBehaviour
    {
        [SerializeField, Tooltip("Material con el shader ANDES/ColosoPasto. Usa una copia, no el del coloso.")]
        Material grass;

        [SerializeField, Tooltip("Raíz del escenario. Lo que no cuelgue de aquí (coloso, jugadores) se ignora.")]
        Transform scenery;

        [SerializeField, Tooltip("Colliders donde crece pasto. Vacío: todos los del escenario.")]
        Collider[] surfaces = new Collider[0];

        [Header("Reparto (valores iniciales)")]
        [SerializeField, Tooltip("Ancho y fondo de la zona, en metros.")] Vector2 area = new Vector2(100f, 100f);
        [SerializeField, Min(1f)] float rayHeight = 200f;
        [SerializeField, Range(0.1f, 8f)] float tuftsPerSquareMeter = 2f;
        [SerializeField, Range(1, 12)] int bladesPerTuft = 7;
        [SerializeField, Range(0.02f, 1f)] float tuftRadius = 0.22f;
        [SerializeField, Range(0f, 1f), Tooltip("Parte de la zona con pasto.")] float coverage = 0.6f;
        [SerializeField, Min(0.5f), Tooltip("Tamaño de las manchas, en metros.")] float patchSize = 14f;
        [SerializeField, Range(0f, 80f)] float maxSlope = 32f;
        [SerializeField, Min(100), Tooltip("Tope de matas, para no pasarse de presupuesto.")] int maxTufts = 20000;
        [SerializeField] int seed = 11;

        [Header("Dibujo")]
        [SerializeField, Min(5f)] float chunkSize = 20f;
        [SerializeField, Min(10f)] float drawDistance = 90f;

        class Chunk
        {
            public readonly List<Vector3> Positions = new List<Vector3>();
            public readonly List<Vector3> Normals = new List<Vector3>();
            public readonly List<Vector4> Tangents = new List<Vector4>();
            public readonly List<Vector2> Shape = new List<Vector2>();
            public readonly List<Vector2> Size = new List<Vector2>();
            public readonly List<Color> Colors = new List<Color>();
            public readonly List<int> Triangles = new List<int>();
        }

        readonly List<MeshRenderer> renderers = new List<MeshRenderer>();
        readonly List<Mesh> meshes = new List<Mesh>();
        readonly RaycastHit[] hits = new RaycastHit[32];
        float nextCull;

        void Start() => Rebuild();

        void OnDisable() => Clear();

        void LateUpdate()
        {
            if (Time.time < nextCull) return;
            nextCull = Time.time + 0.25f;
            Camera cam = Camera.main;
            if (cam == null) return;
            Vector3 eye = cam.transform.position;
            foreach (MeshRenderer r in renderers)
                if (r != null) r.enabled = r.bounds.SqrDistance(eye) < drawDistance * drawDistance;
        }

        [ContextMenu("Regenerar pasto")]
        public void Rebuild()
        {
            Clear();
            if (grass == null || scenery == null)
            {
                Debug.LogWarning("GroundGrass: falta el material o la raíz del escenario.", this);
                return;
            }

            Physics.SyncTransforms();
            float low = Read("_BladeHeight", 0.35f);
            float tall = Read("_TallHeight", 1.4f);
            float tallAmount = Read("_TallAmount", 0.35f);
            float width = Read("_BladeWidth", 0.05f);

            var random = new System.Random(seed);
            var chunks = new Dictionary<Vector2Int, Chunk>();
            Vector3 center = transform.position;
            float minUp = Mathf.Cos(maxSlope * Mathf.Deg2Rad);
            int wanted = Mathf.Min(maxTufts, Mathf.RoundToInt(area.x * area.y * tuftsPerSquareMeter));
            int planted = 0;

            for (int i = 0; i < wanted; i++)
            {
                float x = center.x + (Next(random) - 0.5f) * area.x;
                float z = center.z + (Next(random) - 0.5f) * area.y;
                float patch = Mathf.PerlinNoise(x / patchSize + 500f, z / patchSize + 500f);
                float keep = Mathf.InverseLerp(1f - coverage - 0.12f, 1f - coverage + 0.12f, patch);
                if (Next(random) > keep) continue;
                if (!FindGround(new Vector3(x, center.y + rayHeight, z), out RaycastHit hit)) continue;
                if (hit.normal.y < minUp) continue;

                var key = new Vector2Int(Mathf.FloorToInt(x / chunkSize), Mathf.FloorToInt(z / chunkSize));
                if (!chunks.TryGetValue(key, out Chunk chunk)) chunks[key] = chunk = new Chunk();
                bool isTall = Next(random) < tallAmount;
                float straw = Mathf.PerlinNoise(x / patchSize + 90f, z / patchSize + 90f);
                AddTuft(chunk, random, hit, isTall ? tall : low, width, straw);
                planted++;
            }

            foreach (KeyValuePair<Vector2Int, Chunk> pair in chunks) Build(pair.Key, pair.Value, tall);
            Debug.Log($"GroundGrass: {planted} matas, {planted * bladesPerTuft} hojas, {chunks.Count} trozos.", this);
        }

        float Read(string property, float fallback)
        {
            return grass.HasProperty(property) ? grass.GetFloat(property) : fallback;
        }

        static float Next(System.Random random) => (float)random.NextDouble();

        // El punto más alto del escenario en esa vertical; si no es una superficie con pasto (ruina, camino), no crece.
        bool FindGround(Vector3 origin, out RaycastHit best)
        {
            best = default;
            int count = Physics.RaycastNonAlloc(origin, Vector3.down, hits, rayHeight * 2f, ~0,
                QueryTriggerInteraction.Ignore);
            bool found = false;
            for (int i = 0; i < count; i++)
            {
                if (!hits[i].collider.transform.IsChildOf(scenery)) continue;
                if (found && hits[i].distance >= best.distance) continue;
                best = hits[i];
                found = true;
            }
            if (!found) return false;
            return surfaces.Length == 0 || System.Array.IndexOf(surfaces, best.collider) >= 0;
        }

        // Cinco vértices por hoja, todos en la raíz: el shader los estira. Mismo formato que ColossusFlora.
        void AddTuft(Chunk c, System.Random random, RaycastHit hit, float height, float width, float straw)
        {
            Quaternion toGround = Quaternion.FromToRotation(Vector3.up, hit.normal);
            for (int b = 0; b < bladesPerTuft; b++)
            {
                float around = Next(random) * Mathf.PI * 2f;
                float radius = Mathf.Sqrt(Next(random)) * tuftRadius;
                Vector3 offset = toGround * new Vector3(Mathf.Cos(around) * radius, 0f, Mathf.Sin(around) * radius);
                Vector3 root = transform.InverseTransformPoint(hit.point + offset - hit.normal * 0.02f);
                Vector3 normal = transform.InverseTransformDirection(hit.normal);
                float facing = Next(random) * Mathf.PI * 2f;
                Vector3 side = transform.InverseTransformDirection(
                    toGround * new Vector3(Mathf.Cos(facing), 0f, Mathf.Sin(facing)));

                var tangent = new Vector4(side.x, side.y, side.z, 1f);
                var size = new Vector2(height * Mathf.Lerp(0.65f, 1.15f, Next(random)), width);
                var color = new Color(Next(random), Mathf.Clamp01(straw + (Next(random) - 0.5f) * 0.3f), 0f, Next(random));

                int first = c.Positions.Count;
                for (int v = 0; v < 5; v++)
                {
                    c.Positions.Add(root);
                    c.Normals.Add(normal);
                    c.Tangents.Add(tangent);
                    c.Size.Add(size);
                    c.Colors.Add(color);
                }
                c.Shape.Add(new Vector2(-1f, 0f));
                c.Shape.Add(new Vector2(1f, 0f));
                c.Shape.Add(new Vector2(-1f, 0.5f));
                c.Shape.Add(new Vector2(1f, 0.5f));
                c.Shape.Add(new Vector2(0f, 1f));

                c.Triangles.Add(first); c.Triangles.Add(first + 2); c.Triangles.Add(first + 1);
                c.Triangles.Add(first + 1); c.Triangles.Add(first + 2); c.Triangles.Add(first + 3);
                c.Triangles.Add(first + 2); c.Triangles.Add(first + 4); c.Triangles.Add(first + 3);
            }
        }

        void Build(Vector2Int key, Chunk c, float tall)
        {
            var mesh = new Mesh
            {
                name = $"Pasto {key.x},{key.y}",
                hideFlags = HideFlags.DontSave,
                indexFormat = IndexFormat.UInt32,
            };
            mesh.SetVertices(c.Positions);
            mesh.SetNormals(c.Normals);
            mesh.SetTangents(c.Tangents);
            mesh.SetUVs(0, c.Shape);
            mesh.SetUVs(1, c.Size);
            mesh.SetColors(c.Colors);
            mesh.SetTriangles(c.Triangles, 0);
            mesh.RecalculateBounds();
            Bounds bounds = mesh.bounds;
            bounds.Expand(tall * 3f); // las hojas se estiran en el shader
            mesh.bounds = bounds;
            meshes.Add(mesh);

            var go = new GameObject(mesh.name) { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = grass;
            r.shadowCastingMode = ShadowCastingMode.Off;
            renderers.Add(r);
        }

        void Clear()
        {
            foreach (MeshRenderer r in renderers)
                if (r != null) DestroySafe(r.gameObject);
            renderers.Clear();
            foreach (Mesh m in meshes)
                if (m != null) DestroySafe(m);
            meshes.Clear();
        }

        static void DestroySafe(Object o)
        {
            if (Application.isPlaying) Destroy(o);
            else DestroyImmediate(o);
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.5f, 0.8f, 0.3f, 1f);
            Gizmos.DrawWireCube(transform.position, new Vector3(area.x, 1f, area.y));
        }
    }
}
