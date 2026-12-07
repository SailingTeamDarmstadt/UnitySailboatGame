using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SailSim
{
    /// <summary>Tiny deterministic PRNG (splitmix32 style). Not UnityEngine.Random.</summary>
    public struct SmallRng
    {
        uint _s;

        public SmallRng(uint seed)
        {
            unchecked
            {
                _s = seed * 2654435761u + 0x9E3779B9u;
            }
        }

        public uint NextU()
        {
            unchecked
            {
                _s += 0x9E3779B9u;
                uint z = _s;
                z = (z ^ (z >> 16)) * 0x85EBCA6Bu;
                z = (z ^ (z >> 13)) * 0xC2B2AE35u;
                return z ^ (z >> 16);
            }
        }

        /// <summary>Uniform in [0, 1).</summary>
        public float Next01()
        {
            return (NextU() >> 8) * (1f / 16777216f);
        }

        public float Range(float a, float b)
        {
            return a + (b - a) * Next01();
        }
    }

    /// <summary>
    /// Procedural islands. Each island is an analytic heightfield (see IslandHeight); meshes,
    /// colliders and GetTerrainHeight all evaluate that same function.
    /// Keep this GameObject at the world origin with identity transform (Awake enforces it).
    /// </summary>
    public class IslandManager : MonoBehaviour
    {
        public static IslandManager Instance { get; private set; }

        public IslandSettings settings = new IslandSettings();

        // Fog: same defaults as WaterSurface. If 'water' is assigned, its values are copied every LateUpdate.
        public WaterSurface water;
        public Color horizonColor = new Color(0.66f, 0.77f, 0.87f, 1f);
        public float fogStart = 120f;
        public float fogEnd = 900f;

        public bool decorations = true;
        public int maxTrees = 150;

        /// <summary>
        /// Hand-placed islands. When non-empty they replace the random layout from <see cref="settings"/>
        /// (only settings.seabedDepth still applies). Call Rebuild() after changing it.
        /// </summary>
        public IslandSpec[] authored;

        struct Island
        {
            public float cx, cz;        // centre
            public float radius;        // mean waterline radius R
            public float height;        // peak scale H
            public float shelf;         // width of the shelving zone outside the coast (m)
            public float reach;         // beyond this distance from centre the island contributes nothing
            public float a2, p2, a3, p3, a5, p5, a7, p7;   // coastline harmonics
            public float noiseScale, nox, noz;             // hill noise
            public int noiseSeed;
            public float stretch;       // >= 1, island is 'stretch' times longer along (ux, uz)
            public float ux, uz;        // unit long axis in world x/z
            public bool trees;
            public string name;
        }

        const float CoastAmpMax = 0.28f;   // sum of the harmonic amplitudes' upper bound
        const float ShallowFrac = 0.25f;   // fraction of 'shelf' within which depth is < ~3 m (conservative)

        Island[] _islands = new Island[0];
        float _seabed = 25f;
        Material _mat;
        readonly List<Mesh> _meshes = new List<Mesh>();
        readonly List<GameObject> _objects = new List<GameObject>();

        static readonly int IdHorizon = Shader.PropertyToID("_HorizonColor");
        static readonly int IdSeabedTex = Shader.PropertyToID("_SailSimSeabedTex");
        static readonly int IdSeabedRect = Shader.PropertyToID("_SailSimSeabedRect");
        Texture2D _seabedTex;
        static readonly int IdFogStart = Shader.PropertyToID("_FogStart");
        static readonly int IdFogEnd = Shader.PropertyToID("_FogEnd");

        public int IslandCount { get { return _islands.Length; } }

        public string GetIslandName(int index)
        {
            if (index < 0 || index >= _islands.Length) return "";
            return _islands[index].name;
        }

        public Vector3 GetIslandCenter(int index)
        {
            if (index < 0 || index >= _islands.Length) return Vector3.zero;
            return new Vector3(_islands[index].cx, 0f, _islands[index].cz);
        }

        public float GetIslandRadius(int index)
        {
            if (index < 0 || index >= _islands.Length) return 0f;
            return _islands[index].radius;
        }

        void Awake()
        {
            Instance = this;
            transform.position = Vector3.zero;
            transform.rotation = Quaternion.identity;
            transform.localScale = Vector3.one;
            if (settings == null) settings = new IslandSettings();
            Rebuild();
        }

        void OnDestroy()
        {
            ClearObjects();
            if (_mat != null) Destroy(_mat);
            if (_seabedTex != null) Destroy(_seabedTex);
            if (Instance == this)
            {
                Instance = null;
                Shader.SetGlobalVector(IdSeabedRect, Vector4.zero);
            }
        }

        void LateUpdate()
        {
            if (_mat == null) return;
            if (water != null)
            {
                horizonColor = water.horizonColor;
                fogStart = water.fogStart;
                fogEnd = water.fogEnd;
            }
            UpdateMaterial();
        }

        // ------------------------------------------------------------------ queries

        public float GetTerrainHeight(Vector3 worldPos)
        {
            return Height(worldPos.x, worldPos.z);
        }

        public float GetWaterDepth(Vector3 worldPos)
        {
            float h = Height(worldPos.x, worldPos.z);
            return h < 0f ? -h : 0f;
        }

        float Height(float x, float z)
        {
            float best = -_seabed;
            for (int i = 0; i < _islands.Length; i++)
            {
                float h = IslandHeight(ref _islands[i], x, z, _seabed);
                if (h > best) best = h;
            }
            return best;
        }

        // ------------------------------------------------------------------ height function

        static float S(float a, float b, float x)
        {
            if (b <= a) return x >= b ? 1f : 0f;
            float t = (x - a) / (b - a);
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            return t * t * (3f - 2f * t);
        }

        static float Hash01(int xi, int zi, int seed)
        {
            unchecked
            {
                uint h = (uint)(xi * 374761393 + zi * 668265263 + seed * 1442695041);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFFu) * (1f / 16777215f);
            }
        }

        /// <summary>Smooth value noise in [0,1].</summary>
        static float ValueNoise(float x, float z, int seed)
        {
            int xi = Mathf.FloorToInt(x);
            int zi = Mathf.FloorToInt(z);
            float fx = x - xi;
            float fz = z - zi;
            fx = fx * fx * (3f - 2f * fx);
            fz = fz * fz * (3f - 2f * fz);
            float a = Hash01(xi, zi, seed);
            float b = Hash01(xi + 1, zi, seed);
            float c = Hash01(xi, zi + 1, seed);
            float d = Hash01(xi + 1, zi + 1, seed);
            float ab = a + (b - a) * fx;
            float cd = c + (d - c) * fx;
            return ab + (cd - ab) * fz;
        }

        /// <summary>
        /// Height of one island at world (px, pz); returns -seabed outside its reach.
        ///   d = distance to centre, ang = atan2(dz, dx)
        ///   r(ang) = R * (1 + a2 sin(2ang+p2) + a3 sin(3ang+p3) + a5 sin(5ang+p5) + a7 sin(7ang+p7))
        ///   outside (d >= r): x = (d - r) / shelf;  h = -seabed * smoothstep(0,1,x)   (h = -seabed for x >= 1)
        ///   inside  (d &lt; r): t = 1 - d / r
        ///       h = H * (0.75 * (0.5 t + 0.5 t^2) + 0.45 * n^2 * smoothstep(0.12, 0.55, t))
        ///       n = two-octave value noise in [0,1] at (d/noiseScale) offset per island
        /// </summary>
        static float IslandHeight(ref Island s, float px, float pz, float seabed)
        {
            float dx = px - s.cx;
            float dz = pz - s.cz;
            // Work in island space: across the long axis unchanged, along it compressed by 'stretch'.
            float along = (dx * s.ux + dz * s.uz) / s.stretch;
            float across = dx * s.uz - dz * s.ux;
            float d2 = along * along + across * across;
            if (d2 >= s.reach * s.reach) return -seabed;

            float d = Mathf.Sqrt(d2);
            float ang = Mathf.Atan2(along, across);
            float r = s.radius * (1f
                + s.a2 * Mathf.Sin(2f * ang + s.p2)
                + s.a3 * Mathf.Sin(3f * ang + s.p3)
                + s.a5 * Mathf.Sin(5f * ang + s.p5)
                + s.a7 * Mathf.Sin(7f * ang + s.p7));

            if (d >= r)
            {
                float x = (d - r) / s.shelf;
                if (x >= 1f) return -seabed;
                return -seabed * (x * x * (3f - 2f * x));
            }

            float t = 1f - d / r;
            float baseH = 0.75f * (0.5f * t + 0.5f * t * t);
            float hills = 0f;
            float w = S(0.12f, 0.55f, t);
            if (w > 0f)
            {
                float nxx = dx / s.noiseScale + s.nox;
                float nzz = dz / s.noiseScale + s.noz;
                float n = 0.65f * ValueNoise(nxx, nzz, s.noiseSeed)
                        + 0.35f * ValueNoise(nxx * 2.3f + 11.7f, nzz * 2.3f - 5.3f, s.noiseSeed + 1);
                hills = 0.45f * n * n * w;
            }
            return s.height * (baseH + hills);
        }

        // ------------------------------------------------------------------ build

        public void Rebuild()
        {
            ClearObjects();
            if (settings == null) settings = new IslandSettings();

            _seabed = Mathf.Max(1f, settings.seabedDepth);
            GenerateLayout();
            EnsureMaterial();
            UpdateMaterial();

            int treesLeft = Mathf.Max(0, maxTrees);
            for (int i = 0; i < _islands.Length; i++)
                BuildIsland(i, ref treesLeft);
            BakeSeabed();
        }

        /// <summary>
        /// Ground height round the islands, baked into a texture for SailSim/Water (shallow-water colour
        /// and shore foam): _SailSimSeabedTex (R = height in m), _SailSimSeabedRect = (min x, min z,
        /// 1 / size x, 1 / size z); outside the rect, and with no islands (rect = 0), the sea is deep.
        /// </summary>
        void BakeSeabed()
        {
            if (_islands.Length == 0)
            {
                Shader.SetGlobalVector(IdSeabedRect, Vector4.zero);
                return;
            }
            float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
            for (int i = 0; i < _islands.Length; i++)
            {
                float r = _islands[i].reach * Mathf.Max(1f, _islands[i].stretch) + 4f;
                minX = Mathf.Min(minX, _islands[i].cx - r); maxX = Mathf.Max(maxX, _islands[i].cx + r);
                minZ = Mathf.Min(minZ, _islands[i].cz - r); maxZ = Mathf.Max(maxZ, _islands[i].cz + r);
            }
            const float texel = 1.5f;      // m
            const int maxRes = 1024;
            int w = Mathf.Clamp(Mathf.CeilToInt((maxX - minX) / texel), 2, maxRes);
            int h = Mathf.Clamp(Mathf.CeilToInt((maxZ - minZ) / texel), 2, maxRes);
            TextureFormat fmt = SystemInfo.SupportsTextureFormat(TextureFormat.RHalf) ? TextureFormat.RHalf : TextureFormat.RGBAFloat;
            if (_seabedTex != null) Destroy(_seabedTex);
            _seabedTex = new Texture2D(w, h, fmt, false, true)
            {
                name = "SailSimSeabed",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            var px = new Color[w * h];
            for (int j = 0; j < h; j++)
            {
                float z = minZ + (j + 0.5f) / h * (maxZ - minZ);
                for (int i = 0; i < w; i++)
                {
                    float x = minX + (i + 0.5f) / w * (maxX - minX);
                    // the edge texels are deep sea, so clamping outside the rect stays deep
                    float y = (i == 0 || j == 0 || i == w - 1 || j == h - 1) ? -_seabed : Height(x, z);
                    px[j * w + i] = new Color(y, 0f, 0f, 1f);
                }
            }
            _seabedTex.SetPixels(px);
            _seabedTex.Apply(false, true);
            Shader.SetGlobalTexture(IdSeabedTex, _seabedTex);
            Shader.SetGlobalVector(IdSeabedRect, new Vector4(minX, minZ, 1f / (maxX - minX), 1f / (maxZ - minZ)));
        }

        void ClearObjects()
        {
            for (int i = 0; i < _objects.Count; i++)
            {
                GameObject go = _objects[i];
                if (go != null)
                {
                    go.transform.SetParent(null);
                    Destroy(go);
                }
            }
            _objects.Clear();
            for (int i = 0; i < _meshes.Count; i++)
                if (_meshes[i] != null) Destroy(_meshes[i]);
            _meshes.Clear();
        }

        void EnsureMaterial()
        {
            if (_mat != null) return;
            Shader sh = Shader.Find("SailSim/Terrain");
            bool custom = sh != null;
            if (sh == null) sh = Shader.Find("Legacy Shaders/Diffuse");
            _mat = new Material(sh);
            _mat.name = "SailSimTerrain";
            if (!custom) _mat.color = new Color(0.45f, 0.5f, 0.3f, 1f);
        }

        void UpdateMaterial()
        {
            if (_mat == null || _mat.shader == null || _mat.shader.name != "SailSim/Terrain") return;
            _mat.SetColor(IdHorizon, horizonColor);
            _mat.SetFloat(IdFogStart, fogStart);
            _mat.SetFloat(IdFogEnd, Mathf.Max(fogStart + 1f, fogEnd));
        }

        static uint MixSeed(int seed, int salt)
        {
            unchecked
            {
                uint h = (uint)seed * 2654435761u + (uint)salt * 40503u + 0x1234567u;
                h ^= h >> 15;
                h *= 2246822519u;
                h ^= h >> 13;
                return h;
            }
        }

        void GenerateLayout()
        {
            _islands = new Island[0];
            if (authored != null && authored.Length > 0)
            {
                GenerateAuthoredLayout();
                return;
            }
            IslandSettings st = settings;
            int count = Mathf.Clamp(st.count, 0, 64);
            if (!st.enabled || count == 0) return;

            float minR = Mathf.Max(5f, st.minRadius);
            float maxR = Mathf.Max(minR, st.maxRadius);
            float maxH = Mathf.Max(0.5f, st.maxHeight);
            float area = Mathf.Max(0f, st.areaRadius);

            SmallRng rng = new SmallRng(MixSeed(st.seed, 1));

            // sizes first, largest placed first
            float[] radii = new float[count];
            for (int i = 0; i < count; i++)
            {
                float u = rng.Next01();
                radii[i] = minR + (maxR - minR) * Mathf.Pow(u, 1.3f);
            }
            for (int i = 1; i < count; i++)
            {
                float key = radii[i];
                int j = i - 1;
                while (j >= 0 && radii[j] < key)
                {
                    radii[j + 1] = radii[j];
                    j--;
                }
                radii[j + 1] = key;
            }

            List<Island> placed = new List<Island>();
            const int maxTries = 80;
            for (int i = 0; i < count; i++)
            {
                float R = radii[i];
                float shelf = 60f + 0.8f * R;
                float margin = R * (1f + CoastAmpMax) + ShallowFrac * shelf;   // 3 m contour, conservative

                bool ok = false;
                float px = 0f, pz = 0f;
                for (int tries = 0; tries < maxTries && !ok; tries++)
                {
                    float ang = rng.Next01() * Mathf.PI * 2f;
                    float dist = area * Mathf.Sqrt(rng.Next01());
                    px = Mathf.Cos(ang) * dist;
                    pz = Mathf.Sin(ang) * dist;

                    if (dist - margin < st.clearRadius) continue;

                    bool clash = false;
                    for (int k = 0; k < placed.Count; k++)
                    {
                        Island o = placed[k];
                        float omargin = o.radius * (1f + CoastAmpMax) + ShallowFrac * o.shelf;
                        float ddx = px - o.cx;
                        float ddz = pz - o.cz;
                        float need = margin + omargin + 40f;
                        if (ddx * ddx + ddz * ddz < need * need) { clash = true; break; }
                    }
                    if (!clash) ok = true;
                }
                if (!ok) continue;   // place fewer islands

                SmallRng sr = new SmallRng(MixSeed(st.seed, 100 + placed.Count));
                Island isl = new Island();
                isl.cx = px;
                isl.cz = pz;
                isl.radius = R;
                float frac = maxR > minR + 0.01f ? (R - minR) / (maxR - minR) : 1f;
                isl.height = maxH * Mathf.Lerp(0.12f, 1f, frac) * sr.Range(0.85f, 1f);
                isl.shelf = shelf;
                isl.reach = R * (1f + CoastAmpMax) + shelf;
                isl.a2 = 0.10f * sr.Range(0.6f, 1f);
                isl.a3 = 0.08f * sr.Range(0.6f, 1f);
                isl.a5 = 0.06f * sr.Range(0.6f, 1f);
                isl.a7 = 0.04f * sr.Range(0.6f, 1f);
                float tau = Mathf.PI * 2f;
                isl.p2 = sr.Next01() * tau;
                isl.p3 = sr.Next01() * tau;
                isl.p5 = sr.Next01() * tau;
                isl.p7 = sr.Next01() * tau;
                isl.noiseScale = Mathf.Max(8f, R * 0.55f);
                isl.nox = sr.Range(0f, 200f);
                isl.noz = sr.Range(0f, 200f);
                isl.noiseSeed = (int)(sr.NextU() & 0xFFFFu);
                isl.stretch = 1f;
                isl.ux = 0f;
                isl.uz = 1f;
                isl.trees = true;
                isl.name = "Island " + placed.Count;
                placed.Add(isl);
            }
            _islands = placed.ToArray();
        }

        void GenerateAuthoredLayout()
        {
            List<Island> list = new List<Island>();
            for (int i = 0; i < authored.Length; i++)
            {
                IslandSpec sp = authored[i];
                if (sp == null) continue;
                float R = Mathf.Max(5f, sp.radius);
                SmallRng sr = new SmallRng(MixSeed(sp.seed, 100 + i));
                Island isl = new Island();
                isl.name = string.IsNullOrEmpty(sp.name) ? "Island " + i : sp.name;
                isl.cx = sp.x;
                isl.cz = sp.z;
                isl.radius = R;
                isl.height = Mathf.Max(0.5f, sp.height);
                isl.shelf = (60f + 0.8f * R) * Mathf.Max(0.2f, sp.shelfScale);
                float rough = Mathf.Clamp01(sp.roughness);
                isl.a2 = 0.10f * rough * sr.Range(0.6f, 1f);
                isl.a3 = 0.08f * rough * sr.Range(0.6f, 1f);
                isl.a5 = 0.06f * rough * sr.Range(0.6f, 1f);
                isl.a7 = 0.04f * rough * sr.Range(0.6f, 1f);
                float tau = Mathf.PI * 2f;
                isl.p2 = sr.Next01() * tau;
                isl.p3 = sr.Next01() * tau;
                isl.p5 = sr.Next01() * tau;
                isl.p7 = sr.Next01() * tau;
                isl.reach = R * (1f + CoastAmpMax) + isl.shelf;
                isl.noiseScale = Mathf.Max(8f, R * 0.55f);
                isl.nox = sr.Range(0f, 200f);
                isl.noz = sr.Range(0f, 200f);
                isl.noiseSeed = (int)(sr.NextU() & 0xFFFFu);
                isl.stretch = Mathf.Max(1f, sp.stretch);
                float a = sp.axisDeg * Mathf.Deg2Rad;
                isl.ux = Mathf.Sin(a);
                isl.uz = Mathf.Cos(a);
                isl.trees = sp.trees;
                list.Add(isl);
            }
            _islands = list.ToArray();
        }

        void BuildIsland(int index, ref int treesLeft)
        {
            Island isl = _islands[index];

            GameObject go = new GameObject("Island_" + index + "_" + isl.name);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(isl.cx, 0f, isl.cz);
            _objects.Add(go);

            // visual mesh
            Mesh vis = BuildGridMesh("IslandMesh_" + index, isl, 2.5f, 280, true, -_seabed + 0.05f);
            _meshes.Add(vis);
            MeshFilter mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = vis;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _mat;
            SetupRenderer(mr);

            // collider: coarser mesh from the same function, dropping flat deep seabed
            Mesh col = BuildGridMesh("IslandCollider_" + index, isl, 4f, 160, false, Mathf.Max(-8f, -_seabed + 0.05f));
            _meshes.Add(col);
            MeshCollider mc = go.AddComponent<MeshCollider>();
            mc.convex = false;
            mc.sharedMesh = col;

            if (decorations && isl.trees && treesLeft > 0)
                BuildTrees(index, go.transform, ref treesLeft);
        }

        static void SetupRenderer(MeshRenderer mr)
        {
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }

        /// <summary>
        /// Grid mesh covering [centre - reach, centre + reach]; vertices are local to the island object,
        /// heights come from the world-wide height function. Quads whose four corners are all
        /// at or below skipBelow are omitted.
        /// </summary>
        Mesh BuildGridMesh(string meshName, Island isl, float minCell, int maxCells, bool visual, float skipBelow)
        {
            float half = isl.reach * isl.stretch;   // bounding square of the (rotated) footprint
            int cells = Mathf.Clamp(Mathf.CeilToInt(2f * half / minCell), 2, maxCells);
            float cell = 2f * half / cells;
            int nv = cells + 1;

            float[] hts = new float[nv * nv];
            for (int i = 0; i < nv; i++)
            {
                float wx = isl.cx - half + i * cell;
                for (int j = 0; j < nv; j++)
                {
                    float wz = isl.cz - half + j * cell;
                    hts[i * nv + j] = Height(wx, wz);
                }
            }

            Vector3[] verts = new Vector3[nv * nv];
            Vector3[] norms = visual ? new Vector3[nv * nv] : null;
            Color[] cols = visual ? new Color[nv * nv] : null;

            for (int i = 0; i < nv; i++)
            {
                for (int j = 0; j < nv; j++)
                {
                    int idx = i * nv + j;
                    float h = hts[idx];
                    verts[idx] = new Vector3(-half + i * cell, h, -half + j * cell);

                    if (visual)
                    {
                        int im = i > 0 ? i - 1 : i;
                        int ip = i < nv - 1 ? i + 1 : i;
                        int jm = j > 0 ? j - 1 : j;
                        int jp = j < nv - 1 ? j + 1 : j;
                        float dhdx = (hts[ip * nv + j] - hts[im * nv + j]) / ((ip - im) * cell);
                        float dhdz = (hts[i * nv + jp] - hts[i * nv + jm]) / ((jp - jm) * cell);
                        Vector3 n = new Vector3(-dhdx, 1f, -dhdz).normalized;
                        norms[idx] = n;
                        cols[idx] = TerrainColor(h, n.y, isl.height, isl.cx + verts[idx].x, isl.cz + verts[idx].z);
                    }
                }
            }

            List<int> tris = new List<int>(cells * cells * 2);
            for (int i = 0; i < nv - 1; i++)
            {
                for (int j = 0; j < nv - 1; j++)
                {
                    int a = i * nv + j;
                    int b = i * nv + j + 1;
                    int c = (i + 1) * nv + j;
                    int d = (i + 1) * nv + j + 1;
                    if (hts[a] <= skipBelow && hts[b] <= skipBelow && hts[c] <= skipBelow && hts[d] <= skipBelow)
                        continue;
                    // clockwise seen from above (+Y), same as the water grid
                    tris.Add(a); tris.Add(b); tris.Add(c);
                    tris.Add(b); tris.Add(d); tris.Add(c);
                }
            }

            Mesh m = new Mesh();
            m.name = meshName;
            if (verts.Length > 65000) m.indexFormat = IndexFormat.UInt32;
            m.vertices = verts;
            if (visual)
            {
                m.normals = norms;
                m.colors = cols;
            }
            m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            return m;
        }

        static Color TerrainColor(float h, float ny, float peak, float wx, float wz)
        {
            float n = ValueNoise(wx * 0.07f, wz * 0.07f, 77);
            float n2 = ValueNoise(wx * 0.021f + 31f, wz * 0.021f - 17f, 91);

            Color seabed = new Color(0.30f, 0.27f, 0.20f);
            Color shallow = new Color(0.52f, 0.47f, 0.34f);
            Color wet = new Color(0.50f, 0.42f, 0.27f);
            Color dry = new Color(0.86f, 0.79f, 0.58f);
            Color grassA = new Color(0.28f, 0.46f, 0.17f);
            Color grassB = new Color(0.19f, 0.36f, 0.13f);
            Color rock = new Color(0.46f, 0.43f, 0.40f);

            Color c = Color.Lerp(seabed, shallow, S(-10f, -1.5f, h));
            c = Color.Lerp(c, wet, S(-0.6f, 0.1f, h));
            c = Color.Lerp(c, dry, S(0.3f, 1.4f, h));
            float g = S(2.0f + n * 1.2f, 3.6f + n * 1.2f, h);
            c = Color.Lerp(c, Color.Lerp(grassA, grassB, n2), g);

            float rockAmt = S(0.14f, 0.30f, 1f - ny) * S(1.5f, 3.5f, h);
            if (peak > 8f) rockAmt = Mathf.Max(rockAmt, S(0.62f * peak, 0.9f * peak, h));
            c = Color.Lerp(c, rock, rockAmt);

            float v = 0.9f + 0.2f * n;
            return new Color(c.r * v, c.g * v, c.b * v, 1f);
        }

        // ------------------------------------------------------------------ decorations

        sealed class PropBuilder
        {
            public readonly List<Vector3> v = new List<Vector3>();
            public readonly List<Vector3> n = new List<Vector3>();
            public readonly List<Color> c = new List<Color>();
            public readonly List<int> t = new List<int>();

            public void AddCone(Vector3 b, float r, float h, int sides, Color col)
            {
                for (int s = 0; s < sides; s++)
                {
                    float a0 = Mathf.PI * 2f * s / sides;
                    float a1 = Mathf.PI * 2f * (s + 1) / sides;
                    float am = 0.5f * (a0 + a1);
                    int i = v.Count;
                    v.Add(new Vector3(b.x + Mathf.Cos(a0) * r, b.y, b.z + Mathf.Sin(a0) * r));
                    v.Add(new Vector3(b.x, b.y + h, b.z));
                    v.Add(new Vector3(b.x + Mathf.Cos(a1) * r, b.y, b.z + Mathf.Sin(a1) * r));
                    n.Add(new Vector3(Mathf.Cos(a0) * h, r, Mathf.Sin(a0) * h).normalized);
                    n.Add(new Vector3(Mathf.Cos(am) * h, r, Mathf.Sin(am) * h).normalized);
                    n.Add(new Vector3(Mathf.Cos(a1) * h, r, Mathf.Sin(a1) * h).normalized);
                    c.Add(col); c.Add(col); c.Add(col);
                    t.Add(i); t.Add(i + 1); t.Add(i + 2);
                }
            }

            public void AddCylinder(Vector3 b, float r, float h, int sides, Color col)
            {
                for (int s = 0; s < sides; s++)
                {
                    float a0 = Mathf.PI * 2f * s / sides;
                    float a1 = Mathf.PI * 2f * (s + 1) / sides;
                    float c0 = Mathf.Cos(a0), s0 = Mathf.Sin(a0);
                    float c1 = Mathf.Cos(a1), s1 = Mathf.Sin(a1);
                    int i = v.Count;
                    v.Add(new Vector3(b.x + c0 * r, b.y, b.z + s0 * r));            // bl
                    v.Add(new Vector3(b.x + c0 * r, b.y + h, b.z + s0 * r));        // tl
                    v.Add(new Vector3(b.x + c1 * r, b.y + h, b.z + s1 * r));        // tr
                    v.Add(new Vector3(b.x + c1 * r, b.y, b.z + s1 * r));            // br
                    n.Add(new Vector3(c0, 0f, s0));
                    n.Add(new Vector3(c0, 0f, s0));
                    n.Add(new Vector3(c1, 0f, s1));
                    n.Add(new Vector3(c1, 0f, s1));
                    c.Add(col); c.Add(col); c.Add(col); c.Add(col);
                    t.Add(i); t.Add(i + 1); t.Add(i + 2);
                    t.Add(i); t.Add(i + 2); t.Add(i + 3);
                }
            }
        }

        void BuildTrees(int index, Transform parent, ref int treesLeft)
        {
            Island isl = _islands[index];
            int want = Mathf.Min(Mathf.RoundToInt(isl.radius * isl.radius * isl.stretch * 0.0015f), 40);
            want = Mathf.Min(want, treesLeft);
            if (want <= 0) return;

            SmallRng rng = new SmallRng(MixSeed(settings.seed, 5000 + index));
            PropBuilder pb = new PropBuilder();
            int placedCount = 0;
            Color trunkCol = new Color(0.35f, 0.25f, 0.15f);

            for (int attempt = 0; attempt < want * 6 && placedCount < want; attempt++)
            {
                float ang = rng.Next01() * Mathf.PI * 2f;
                float rad = isl.radius * 0.95f * Mathf.Sqrt(rng.Next01());
                float lAcross = Mathf.Cos(ang) * rad;
                float lAlong = Mathf.Sin(ang) * rad * isl.stretch;
                float wx = isl.cx + lAcross * isl.uz + lAlong * isl.ux;
                float wz = isl.cz - lAcross * isl.ux + lAlong * isl.uz;
                float h = Height(wx, wz);
                float pick = rng.Next01();
                float scale = rng.Range(0.8f, 1.3f);
                float shade = rng.Range(0.85f, 1.15f);
                if (h < 3.0f) continue;
                float sx = Height(wx + 1.5f, wz) - h;
                float sz = Height(wx, wz + 1.5f) - h;
                if (Mathf.Abs(sx) > 0.75f || Mathf.Abs(sz) > 0.75f) continue;

                Vector3 b = new Vector3(wx - isl.cx, h - 0.3f, wz - isl.cz);
                bool conifer = h > 0.3f * isl.height || pick < 0.4f;
                if (conifer)
                {
                    Color g = new Color(0.12f * shade, 0.30f * shade, 0.14f * shade);
                    pb.AddCylinder(b, 0.3f * scale, 1.8f * scale, 6, trunkCol);
                    pb.AddCone(b + new Vector3(0f, 1.2f * scale, 0f), 2.2f * scale, 4.2f * scale, 8, g);
                    pb.AddCone(b + new Vector3(0f, 3.6f * scale, 0f), 1.5f * scale, 3.4f * scale, 8, g);
                }
                else
                {
                    Color g = new Color(0.22f * shade, 0.50f * shade, 0.15f * shade);
                    float th = 5.5f * scale;
                    pb.AddCylinder(b, 0.22f * scale, th, 6, trunkCol);
                    pb.AddCone(b + new Vector3(0f, th - 0.4f, 0f), 2.8f * scale, 1.4f * scale, 8, g);
                }
                placedCount++;
            }

            treesLeft -= placedCount;
            if (placedCount == 0) return;

            Mesh m = new Mesh();
            m.name = "IslandTrees_" + index;
            if (pb.v.Count > 65000) m.indexFormat = IndexFormat.UInt32;
            m.SetVertices(pb.v);
            m.SetNormals(pb.n);
            m.SetColors(pb.c);
            m.SetTriangles(pb.t, 0);
            m.RecalculateBounds();
            _meshes.Add(m);

            GameObject tg = new GameObject("Trees_" + index);
            tg.transform.SetParent(parent, false);
            _objects.Add(tg);
            tg.AddComponent<MeshFilter>().sharedMesh = m;
            MeshRenderer mr = tg.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _mat;
            SetupRenderer(mr);
        }
    }
}
