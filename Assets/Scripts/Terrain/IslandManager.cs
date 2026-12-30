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
    public partial class IslandManager : MonoBehaviour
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
        public int maxLookTrees = 1500;     // trees of the non-classic islands (their own budget; clumps of 3-8)
        int _lookTreesLeft;

        /// <summary>
        /// Hand-placed islands. When non-empty they replace the random layout from <see cref="settings"/>
        /// (only settings.seabedDepth still applies). Call Rebuild() after changing it.
        /// </summary>
        public IslandSpec[] authored;

        /// <summary>
        /// Use <see cref="authored"/> even when it is empty (no islands at all): set for race maps, whose
        /// island list is the whole truth, so a map without islands does not get the random layout.
        /// </summary>
        public bool authoredOnly;
        /// <summary>(x, z, radius) circles where no tree grows: the houses, churches and towers of the map's landmarks.</summary>
        public Vector3[] treeClear = new Vector3[0];

        bool TreeBlocked(float x, float z)
        {
            for (int i = 0; i < treeClear.Length; i++)
            {
                float dx = x - treeClear[i].x, dz = z - treeClear[i].y;
                if (dx * dx + dz * dz < treeClear[i].z * treeClear[i].z) return true;
            }
            return false;
        }

        struct Island
        {
            public float cx, cz;        // centre
            public float radius;        // mean waterline radius R
            public float height;        // peak scale H
            public float scarp;         // height of a tilted island's crest (IslandSpec.scarp), 0: not tilted
            public float submerge;      // the whole surface lies this much lower (a shoal), 0 for an island
            public float shelf;         // width of the shelving zone outside the coast (m)
            public float reach;         // beyond this distance from centre the island contributes nothing
            public float a2, p2, a3, p3, a5, p5, a7, p7;   // coastline harmonics
            public float noiseScale, nox, noz;             // hill noise
            public int noiseSeed;
            public float stretch;       // >= 1, island is 'stretch' times longer along (ux, uz)
            public float warp;          // m: how far noise moves a point before the shape is evaluated (0 = none)
            public float warpScale;     // m: size of the warp's features
            public float ux, uz;        // unit long axis in world x/z
            public bool trees;
            public string name;
            public float bound;         // world distance from the centre beyond which the island is surely -seabed (exact early-out)

            // ---- the look of a non-classic island (kind != Classic; see SetupLook)
            public IslandKind kind;
            public float cliff;         // 0 beaches .. 1 cliffs at the waterline
            public bool cliffVar;       // Mixed: cliffs and beaches alternate along the coast, stretches of about mixScale m
            public float mixScale;
            public float beachW, beachTop;   // m inland the beach reaches, and the height it rises to
            public float cliffW, cliffH;     // m: width of the cliff face and its height (Stack: cliffH is a share of the height)
            public float duneH;              // m: dune ridge behind the beach
            public float jag, jagScale;      // coves: the coast pulled in by up to jag x radius, features of about jagScale m
            public float rough, roughScale;  // m: ridged bumps on rock, their size
            public float spire;              // (unused since round 2)
            public int facets;               // Stack: flat sides (joint planes): the plan is an inscribed polygon of this many sides
            public float facetAmt, facetPhase;
            public int tiers;                // Stack: 1-3 walls, ledges between
            public float f0, f1, u1, u2;     // Stack: tier heights (share of the height) and where they start (share of the radius inland)
            public float tilt, tiltAng;      // Stack: the crown slopes by up to tilt x height towards tiltAng
            public float gully;              // Rocky / Mixed: notches and gullies cut down from the cliff top
            // ---- rough rock (round 3): walls built of thin bands, each set back by its own blocky noise
            public int bands;                // how many bands a stack wall (or a cliff face) is made of
            public float[] bandH;            // share of the height each band adds (sum 1)
            public float[] bandP;            // m each band is set back from the waterline (grows with height: taper, ledges)
            public float recAmp, recScale;   // m: how far blocks recess (only ever inwards), and their size
            public float buttAmp, buttScale; // Rocky / Mixed: m of buttresses and bays along a cliff (recess, inwards only)
            public float spike;              // Stack: share of the height in jagged pinnacles on the crown
            public float sandTop, veg, vegPatch, vegSlope, rockSlope0, rockSlope1, treeDensity;
            public Color rockA, rockB, sandDry, sandWet, grassA, grassB, bare, seabedLook, treeA, treeB;
        }

        const float CoastAmpMax = 0.28f;   // sum of the harmonic amplitudes' upper bound
        const float ShallowFrac = 0.25f;   // fraction of 'shelf' within which depth is < ~3 m (conservative)

        Island[] _islands = new Island[0];
        bool _anyLook;          // some island is not classic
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
            RemoveRiverFlow();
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
            float best = IslandsHeight(x, z);
            return _land != null ? Mathf.Max(best, _land.Height(x, z, _seabed)) : best;
        }

        /// <summary>The highest of the islands alone (without the land); with no land, <see cref="Height"/> itself.</summary>
        float IslandsHeight(float x, float z)
        {
            float best = -_seabed;
            for (int i = 0; i < _islands.Length; i++)
            {
                float h = IslandHeight(ref _islands[i], x, z, _seabed);
                if (h > best) best = h;
            }
            return best;
        }

        /// <summary>
        /// The surface one island's mesh and collider are built from. A classic island's: the highest of the classic
        /// islands (with only classic islands, <see cref="Height"/> itself, as it always was). Any other island's: its
        /// own height alone. Drawn with the depth test (and collided with) together, the meshes give the highest of
        /// them all, which is <see cref="Height"/>; a coarse mesh never samples a small steep neighbour (a sea stack)
        /// and pokes out round it.
        /// </summary>
        float MeshHeight(int index, float x, float z)
        {
            if (_islands[index].kind != IslandKind.Classic) return IslandHeight(ref _islands[index], x, z, _seabed);
            if (!_anyLook) return IslandsHeight(x, z);
            float best = -_seabed;
            for (int i = 0; i < _islands.Length; i++)
            {
                if (_islands[i].kind != IslandKind.Classic) continue;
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

        /// <summary>
        /// Blocky noise in [0, 1]: value noise sharpened into plateaus with steep steps between (joint-bounded blocks), two
        /// sizes. Used to set rock back from a wall line by up to the recess amplitude.
        /// </summary>
        static float Blocky(float x, float z, int seed)
        {
            float a = ValueNoise(x, z, seed);
            float b = ValueNoise(x * 2.37f + 5.1f, z * 2.37f - 3.7f, seed + 101);
            a = a * a * (3f - 2f * a); a = a * a * (3f - 2f * a);
            b = b * b * (3f - 2f * b);
            return 0.65f * a + 0.35f * b;
        }

        /// <summary>2x - x^2 on [0, 1] (0 below, 1 above): steepest at the foot, like a sea cliff.</summary>
        static float Rise(float x)
        {
            if (x <= 0f) return 0f;
            if (x >= 1f) return 1f;
            return x * (2f - x);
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
            float h = SurfaceHeight(ref s, px, pz, seabed);
            // a shoal: the same landform, lowered as a whole, never below the sea bed
            return s.submerge > 0f ? Mathf.Max(-seabed, h - s.submerge) : h;
        }

        static float SurfaceHeight(ref Island s, float px, float pz, float seabed)
        {
            float dx = px - s.cx;
            float dz = pz - s.cz;
            // surely outside (the warp moves a point by at most 1.84 x warp): the same answer as the full sum, sooner
            if (dx * dx + dz * dz >= s.bound * s.bound) return -seabed;
            if (s.kind != IslandKind.Classic) return LookHeight(ref s, px, pz, seabed);
            if (s.warp > 0f)
            {
                // bend the island: evaluate its shape at a point moved by smooth noise (two octaves), so the coast gets
                // hooks, inlets and irregular bays instead of the harmonics' star shape
                float wx = dx / s.warpScale + s.nox, wz = dz / s.warpScale + s.noz;
                float ox = ValueNoise(wx, wz, s.noiseSeed + 7) - 0.5f + 0.3f * (ValueNoise(wx * 2.1f + 3.1f, wz * 2.1f - 1.7f, s.noiseSeed + 9) - 0.5f);
                float oz = ValueNoise(wx + 17.3f, wz - 9.1f, s.noiseSeed + 8) - 0.5f + 0.3f * (ValueNoise(wx * 2.1f - 7.9f, wz * 2.1f + 4.4f, s.noiseSeed + 10) - 0.5f);
                dx += 2f * s.warp * ox;
                dz += 2f * s.warp * oz;
            }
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
            r = Mathf.Max(r, 0.1f * s.radius);      // very ragged coasts (roughness > 1) never close up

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


        /// <summary>
        /// Height of a non-classic island (see <see cref="IslandKind"/>). The same frame as the classic one (warp, stretch,
        /// coastline harmonics), then coves cut into the coast (only ever inwards, so the island stays inside the footprint
        /// the map generator planned for), and a profile across the coast measured in metres inland (e = r - d):
        ///   beach:  beachTop * smoothstep(0, beachW, e), a dune ridge behind it
        ///   cliff:  cliffH * (2x - x^2), x = e / cliffW (steepest at the waterline)
        ///   blended by 'cliff' (Mixed: alternating along the coast), then hills inland to the island's height,
        ///   ridged bumps on rock. Under water the seabed drops away as smoothstep (beaches) or 2x - x^2 (cliffs).
        ///   Stack: near-vertical walls (cliffH share of the height) and a jagged crown of ridged noise.
        /// </summary>
        static float LookHeight(ref Island s, float px, float pz, float seabed)
        {
            float dx = px - s.cx;
            float dz = pz - s.cz;
            if (s.warp > 0f)
            {
                float wx = dx / s.warpScale + s.nox, wz = dz / s.warpScale + s.noz;
                float ox = ValueNoise(wx, wz, s.noiseSeed + 7) - 0.5f + 0.3f * (ValueNoise(wx * 2.1f + 3.1f, wz * 2.1f - 1.7f, s.noiseSeed + 9) - 0.5f);
                float oz = ValueNoise(wx + 17.3f, wz - 9.1f, s.noiseSeed + 8) - 0.5f + 0.3f * (ValueNoise(wx * 2.1f - 7.9f, wz * 2.1f + 4.4f, s.noiseSeed + 10) - 0.5f);
                dx += 2f * s.warp * ox;
                dz += 2f * s.warp * oz;
            }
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
            r = Mathf.Max(r, 0.1f * s.radius);
            float ca = Mathf.Cos(ang), sa = Mathf.Sin(ang);
            if (s.facets >= 3)
            {
                // flat faces: the coast pulled in to a polygon inside the circle (only ever inwards)
                float seg = 2f * Mathf.PI / s.facets;
                float th = Mathf.Repeat(ang + s.facetPhase, seg) - 0.5f * seg;
                float poly = Mathf.Cos(0.5f * seg) / Mathf.Cos(th);
                r *= 1f - s.facetAmt * (1f - poly);
            }
            if (s.jag > 0f)
            {
                // noise round a circle (no seam at +-180 deg)
                float jx = ca * s.radius / s.jagScale + s.nox, jz = sa * s.radius / s.jagScale + s.noz;
                float n = 0.6f * ValueNoise(jx, jz, s.noiseSeed + 21) + 0.4f * ValueNoise(jx * 2.7f + 5.3f, jz * 2.7f - 2.1f, s.noiseSeed + 22);
                r *= 1f - s.jag * n;
            }
            float c = s.cliff;
            if (s.cliffVar)
            {
                float mx = ca * s.radius / s.mixScale + s.noz, mz = sa * s.radius / s.mixScale + s.nox;
                c = S(0.4f, 0.6f, ValueNoise(mx, mz, s.noiseSeed + 23));
            }
            if (s.scarp > 0f) c = S(-0.1f, 0.4f, ca);     // cliffs on the scarp side only

            float e = r - d;
            if (s.bands > 0)
            {
                // the waterline itself is broken into blocks and notches (pulled inwards only)
                e -= s.recAmp * Blocky(px / s.recScale + s.nox, pz / s.recScale + s.noz, s.noiseSeed + 40);
                if (s.buttAmp > 0f)
                {
                    // buttresses and bays through the whole face: ridged noise, sharp ribs standing out between hollows
                    float bn = 1f - Mathf.Abs(2f * ValueNoise(px / s.buttScale + s.noz, pz / s.buttScale + s.nox, s.noiseSeed + 47) - 1f);
                    e -= s.buttAmp * (1f - bn * bn);
                }
            }
            if (e <= 0f)
            {
                float x = -e / s.shelf;
                if (x >= 1f) return -seabed;
                float sm = x * x * (3f - 2f * x);
                float rise = x * (2f - x);
                return -seabed * (sm + (rise - sm) * c);
            }

            if (s.kind == IslandKind.Stack)
            {
                // the wall is a stack of thin bands; each band starts further in (taper and ledges) and is set back by its
                // own blocky noise, so every height of the wall has its own jagged line: blocks jut and recess, steps,
                // notches, slanted faces. On top, a crown sloping like a tilted bed, broken into pinnacles.
                float hs = 0f;
                for (int k = 0; k < s.bands; k++)
                {
                    float rec = k == 0 ? 0f : s.recAmp * Blocky(px / s.recScale + s.nox + 7.3f * k, pz / s.recScale + s.noz - 4.1f * k, s.noiseSeed + 40 + 3 * k);
                    hs += s.bandH[k] * Rise((e - s.bandP[k] - rec) / s.cliffW);
                }
                float tx = (across * Mathf.Cos(s.tiltAng) + along * Mathf.Sin(s.tiltAng)) / s.radius;
                float plane = 1f - s.tilt * Mathf.Clamp01(0.5f + 0.5f * tx);
                float nx = px / s.roughScale + s.nox, nz = pz / s.roughScale + s.noz;
                float rn = 1f - Mathf.Abs(2f * ValueNoise(nx, nz, s.noiseSeed + 31) - 1f);
                float rn2 = 1f - Mathf.Abs(2f * ValueNoise(nx * 2.6f + 1.7f, nz * 2.6f - 6.3f, s.noiseSeed + 32) - 1f);
                float pin = rn * rn * rn * (0.6f + 0.4f * rn2);
                float crown = S(0.6f, 0.95f, hs);
                return s.height * hs * plane * (1f - s.spike + s.spike * (0.35f + 0.65f * pin) * crown + s.spike * (1f - crown));
            }

            float bw = s.beachW, bt = s.beachTop;
            float hb = bt * S(0f, bw, e);
            if (s.duneH > 0f)
            {
                float dn = 0.6f + 0.8f * ValueNoise(ca * s.radius / 25f + s.nox, sa * s.radius / 25f + s.noz, s.noiseSeed + 24);
                hb += s.duneH * dn * S(0.55f * bw, bw + 2f, e) * (1f - 0.6f * S(bw + 5f, bw + 16f, e));
            }
            if (s.scarp > 0f)
            {
                // a tilted block: the ground climbs from the gentle side's beach to a crest at the brink of the cliffs,
                // lower towards both ends
                float q = across / s.radius, al = along / s.radius;
                float n1 = ValueNoise(dx / 26f + s.nox, dz / 26f + s.noz, s.noiseSeed + 50);
                float n2 = 1f - Mathf.Abs(2f * ValueNoise(dx / 13f + s.noz, dz / 13f + s.nox, s.noiseSeed + 51) - 1f);
                float up = Mathf.Clamp01((q + 1f) / 1.85f);
                float crest = s.scarp * Mathf.Pow(up, 1.5f) * Mathf.Clamp01(1f - 0.7f * al * al)
                    * (0.8f + 0.3f * n1 + 0.15f * (n2 - 0.5f) * up);
                float face = 1f;
                if (s.bands > 0)
                {
                    face = 0f;
                    for (int k = 0; k < s.bands; k++)
                    {
                        float rec = k == 0 ? 0f : s.recAmp * Blocky(px / s.recScale + s.nox + 7.3f * k, pz / s.recScale + s.noz - 4.1f * k, s.noiseSeed + 40 + 3 * k);
                        face += s.bandH[k] * Rise((e - s.bandP[k] - rec) / s.cliffW);
                    }
                }
                float gentle = hb + crest * S(0f, 0.5f * s.radius, e);
                return gentle + (crest * face - gentle) * c;
            }
            float xc = e / s.cliffW;
            // the cliff is higher on some stretches of coast than others
            float cn = ValueNoise(ca * s.radius / 30f + s.noz, sa * s.radius / 30f + s.nox, s.noiseSeed + 25);
            float cliffTop = s.cliffH * (s.bands > 0 ? 0.3f + 1.4f * cn : 0.5f + cn);
            if (s.gully > 0f)
            {
                // notches and gullies down from the cliff top (ridged noise round the coast, a few metres wide)
                float gx = ca * s.radius / 9f + s.noz, gz = sa * s.radius / 9f + s.nox;
                float gn = 1f - Mathf.Abs(2f * ValueNoise(gx, gz, s.noiseSeed + 26) - 1f);
                cliffTop *= 1f - s.gully * gn * gn * gn;
            }
            float hc;
            if (s.bands > 0)
            {
                hc = 0f;
                for (int k = 0; k < s.bands; k++)
                {
                    float rec = k == 0 ? 0f : s.recAmp * Blocky(px / s.recScale + s.nox + 7.3f * k, pz / s.recScale + s.noz - 4.1f * k, s.noiseSeed + 40 + 3 * k);
                    hc += s.bandH[k] * Rise((e - s.bandP[k] - rec) / s.cliffW);
                }
                hc *= cliffTop;
            }
            else hc = cliffTop * (xc >= 1f ? 1f : xc * (2f - xc));
            float zone = bw + (s.cliffW - bw) * c;
            float topH = bt + (cliffTop - bt) * c;
            float h0 = hb + (hc - hb) * c;
            float v = Mathf.Clamp01((e - zone) / Mathf.Max(2f, r - zone));
            float rest = Mathf.Max(0f, s.height - topH);
            float hills = 0f;
            if (v > 0f)
            {
                float nxx = dx / s.noiseScale + s.nox;
                float nzz = dz / s.noiseScale + s.noz;
                float n = 0.65f * ValueNoise(nxx, nzz, s.noiseSeed)
                        + 0.35f * ValueNoise(nxx * 2.3f + 11.7f, nzz * 2.3f - 5.3f, s.noiseSeed + 1);
                float hn = n * n;
                if (c > 0f)
                {
                    // rock: knobbly ridged hills, crags
                    float rx = nxx * 1.7f + 3.3f, rz = nzz * 1.7f - 8.1f;
                    float r1 = 1f - Mathf.Abs(2f * ValueNoise(rx, rz, s.noiseSeed + 2) - 1f);
                    float r2 = 1f - Mathf.Abs(2f * ValueNoise(rx * 2.2f + 1.9f, rz * 2.2f + 4.7f, s.noiseSeed + 3) - 1f);
                    float rg = 0.7f * r1 * r1 + 0.3f * r2 * r2;
                    hn += (rg - hn) * c;
                }
                hills = c > 0.5f && s.bands > 0
                    ? rest * (0.3f * v * (2f - v) + 0.7f * hn * S(0.03f, 0.35f, v))       // rock: knolls and notches, a broken skyline
                    : rest * (0.5f * v * (2f - v) + 0.5f * hn * S(0.05f, 0.5f, v));
            }
            float bumps = 0f;
            if (s.rough > 0f)
            {
                float rx = px / s.roughScale + s.noz, rz = pz / s.roughScale + s.nox;
                float rn = 1f - Mathf.Abs(2f * ValueNoise(rx, rz, s.noiseSeed + 34) - 1f);
                float rn2 = 1f - Mathf.Abs(2f * ValueNoise(rx * 2.4f - 1.3f, rz * 2.4f + 6.1f, s.noiseSeed + 35) - 1f);
                bumps = s.rough * (0.65f * rn * rn + 0.35f * rn2 * rn2) * S(0f, 3f, e) * (0.4f + 0.6f * c);
            }
            return h0 + hills + bumps;
        }

        // ------------------------------------------------------------------ build

        public void Rebuild()
        {
            ClearObjects();
            if (settings == null) settings = new IslandSettings();

            _seabed = Mathf.Max(1f, settings.seabedDepth);
            _land = LandUsed(land) ? new LandRt(land) : null;
            GenerateLayout();
            _anyLook = false;
            for (int i = 0; i < _islands.Length; i++) _anyLook |= _islands[i].kind != IslandKind.Classic;
            EnsureMaterial();
            UpdateMaterial();

            int treesLeft = Mathf.Max(0, maxTrees);
            _lookTreesLeft = Mathf.Max(0, maxLookTrees);
            for (int i = 0; i < _islands.Length; i++)
                BuildIsland(i, ref treesLeft);
            BuildLand();
            BakeSeabed();
            SetupRiverFlow();
        }

        /// <summary>
        /// Ground height round the islands, baked into a texture for SailSim/Water (shallow-water colour
        /// and shore foam): _SailSimSeabedTex (R = height in m), _SailSimSeabedRect = (min x, min z,
        /// 1 / size x, 1 / size z); outside the rect, and with no islands (rect = 0), the sea is deep.
        /// </summary>
        void BakeSeabed()
        {
            if (_islands.Length == 0 && _land == null)
            {
                Shader.SetGlobalVector(IdSeabedRect, Vector4.zero);
                return;
            }
            float minX = float.MaxValue, minZ = float.MaxValue, maxX = float.MinValue, maxZ = float.MinValue;
            if (_land != null)
            {
                // the water round the course (the land's centre); beyond it the water is drawn as deep, which far off is fine
                float r = Mathf.Min(Mathf.Clamp(_land.spec.extent, 300f, 4000f), 1100f);
                minX = _land.spec.centre.x - r; maxX = _land.spec.centre.x + r;
                minZ = _land.spec.centre.y - r; maxZ = _land.spec.centre.y + r;
            }
            else for (int i = 0; i < _islands.Length; i++)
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
            // with land, the map's islands are all there is (none is none, not the random layout)
            if (authoredOnly || (authored != null && authored.Length > 0) || _land != null)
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
                isl.bound = Bound(isl);
                placed.Add(isl);
            }
            _islands = placed.ToArray();
        }

        void GenerateAuthoredLayout()
        {
            _islands = AuthoredLayout(authored);
        }

        /// <summary>
        /// The terrain of a set of hand-placed islands without building anything (map generation, tests):
        /// the same height function the built islands, their colliders and <see cref="GetWaterDepth"/> use.
        /// </summary>
        public sealed class Field
        {
            readonly Island[] _fieldIslands;
            readonly float _fieldSeabed;
            readonly LandRt _fieldLand;

            public Field(IslandSpec[] specs, float seabedDepth, LandSpec land = null)
            {
                _fieldIslands = AuthoredLayout(specs);
                _fieldSeabed = Mathf.Max(1f, seabedDepth);
                _fieldLand = LandUsed(land) ? new LandRt(land) : null;
            }

            /// <summary>As above, with the land of another field (made ready once: a long coast or river takes a while).</summary>
            public Field(IslandSpec[] specs, float seabedDepth, Field landOf)
            {
                _fieldIslands = AuthoredLayout(specs);
                _fieldSeabed = Mathf.Max(1f, seabedDepth);
                _fieldLand = landOf != null ? landOf._fieldLand : null;
            }

            public bool HasLand { get { return _fieldLand != null; } }

            public float Height(float x, float z)
            {
                float best = _fieldLand != null ? _fieldLand.Height(x, z, _fieldSeabed) : -_fieldSeabed;
                for (int i = 0; i < _fieldIslands.Length; i++)
                {
                    float h = IslandHeight(ref _fieldIslands[i], x, z, _fieldSeabed);
                    if (h > best) best = h;
                }
                return best;
            }

            /// <summary>The land's water: &gt; 0 m inside it (from the shore), &lt; 0 m inland; +inf with no land (all sea).</summary>
            public float LandWater(float x, float z)
            {
                return _fieldLand != null ? _fieldLand.Water(x, z) : float.PositiveInfinity;
            }

            RiverFlow _fieldFlow;

            /// <summary>The river current at (x, z), m/s (x and z); zero without a flowing channel.</summary>
            public Vector2 Current(float x, float z)
            {
                if (_fieldLand == null || !_fieldLand.HasFlow) return Vector2.zero;
                if (_fieldFlow == null) _fieldFlow = new RiverFlow(_fieldLand, Height, _fieldSeabed);
                return _fieldFlow.CurrentAt(new Vector2(x, z));
            }

            /// <summary>Water depth at (x, z), 0 on land.</summary>
            public float Depth(float x, float z)
            {
                float h = Height(x, z);
                return h < 0f ? -h : 0f;
            }
        }

        static Island[] AuthoredLayout(IslandSpec[] authored)
        {
            List<Island> list = new List<Island>();
            if (authored == null) return list.ToArray();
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
                isl.scarp = Mathf.Max(0f, sp.scarp);
                isl.submerge = Mathf.Max(0f, sp.submerge);
                isl.shelf = (60f + 0.8f * R) * Mathf.Max(0.2f, sp.shelfScale);
                // up to 1 as before; beyond (up to 3) the low harmonics grow most: bays and headlands, not spikes
                float rough = Mathf.Clamp(sp.roughness, 0f, 3f);
                float lo = Mathf.Min(rough, 1f), extra = rough - lo;
                isl.a2 = (0.10f * lo + 0.14f * extra) * sr.Range(0.6f, 1f);
                isl.a3 = (0.08f * lo + 0.10f * extra) * sr.Range(0.6f, 1f);
                isl.a5 = (0.06f * lo + 0.03f * extra) * sr.Range(0.6f, 1f);
                isl.a7 = (0.04f * lo + 0.01f * extra) * sr.Range(0.6f, 1f);
                float tau = Mathf.PI * 2f;
                isl.p2 = sr.Next01() * tau;
                isl.p3 = sr.Next01() * tau;
                isl.p5 = sr.Next01() * tau;
                isl.p7 = sr.Next01() * tau;
                isl.reach = R * (1f + Mathf.Max(CoastAmpMax, isl.a2 + isl.a3 + isl.a5 + isl.a7)) + isl.shelf;
                isl.noiseScale = Mathf.Max(8f, R * 0.55f);
                isl.nox = sr.Range(0f, 200f);
                isl.noz = sr.Range(0f, 200f);
                isl.noiseSeed = (int)(sr.NextU() & 0xFFFFu);
                isl.stretch = Mathf.Max(1f, sp.stretch);
                if (sp.warp > 0f)
                {
                    isl.warp = Mathf.Clamp01(sp.warp) * 1.1f * R;          // a point moves up to 1.3 x this (two octaves)
                    isl.warpScale = Mathf.Max(12f, 1.1f * R);               // features about the island's size: bends, not fringes
                    isl.reach += 1.3f * isl.warp;
                }
                float a = sp.axisDeg * Mathf.Deg2Rad;
                isl.ux = Mathf.Sin(a);
                isl.uz = Mathf.Cos(a);
                isl.trees = sp.trees;
                isl.kind = sp.kind;
                if (isl.kind != IslandKind.Classic) SetupLook(ref isl, sp, i);
                isl.bound = Bound(isl);
                list.Add(isl);
            }
            return list.ToArray();
        }

        static float Bound(Island isl)
        {
            return isl.reach * Mathf.Max(1f, isl.stretch) + 1.84f * isl.warp + 1f;
        }

        // natural landscape colours only (nothing a buoy could be taken for): greys, browns, pale sands, muted greens
        static readonly Color[] RockTones =
        {
            new Color(0.58f, 0.57f, 0.55f), new Color(0.48f, 0.47f, 0.46f), new Color(0.41f, 0.41f, 0.42f),
            new Color(0.50f, 0.45f, 0.39f), new Color(0.43f, 0.45f, 0.47f), new Color(0.55f, 0.50f, 0.43f),
        };
        static readonly Color[] SandTones =
        {
            new Color(0.87f, 0.80f, 0.62f), new Color(0.88f, 0.85f, 0.76f), new Color(0.91f, 0.89f, 0.82f),
            new Color(0.79f, 0.74f, 0.63f), new Color(0.84f, 0.77f, 0.63f),
        };
        static readonly Color[] GreenTones =
        {
            new Color(0.27f, 0.40f, 0.18f), new Color(0.21f, 0.32f, 0.15f), new Color(0.33f, 0.40f, 0.21f),
            new Color(0.38f, 0.42f, 0.26f), new Color(0.24f, 0.36f, 0.21f),
        };
        static readonly Color[] ScrubTones =
        {
            new Color(0.43f, 0.43f, 0.29f), new Color(0.37f, 0.40f, 0.26f), new Color(0.48f, 0.46f, 0.33f), new Color(0.41f, 0.38f, 0.28f),
        };
        static readonly Color[] EarthTones =
        {
            new Color(0.42f, 0.38f, 0.29f), new Color(0.47f, 0.43f, 0.34f), new Color(0.39f, 0.36f, 0.30f),
        };

        static Color Pick(ref SmallRng r, Color[] cs)
        {
            return cs[Mathf.Min(cs.Length - 1, (int)(r.Next01() * cs.Length))];
        }

        /// <summary>A colour a little lighter or darker, a little warmer or cooler.</summary>
        static Color Jit(ref SmallRng r, Color c, float amount)
        {
            float v = r.Range(1f - amount, 1f + amount);
            float t = r.Range(-0.5f, 0.5f) * amount;
            return new Color(Mathf.Clamp01(c.r * v * (1f + t)), Mathf.Clamp01(c.g * v), Mathf.Clamp01(c.b * v * (1f - t)), 1f);
        }

        static Color Scale(Color c, float k) { return new Color(c.r * k, c.g * k, c.b * k, 1f); }

        /// <summary>Bands of a rough cliff face (Rocky, Mixed): n steps, set back pMin..pMax m each.</summary>
        static void SetupBands(ref Island isl, ref SmallRng sh, int n, float pMin, float pMax)
        {
            isl.bands = n;
            isl.bandH = new float[n];
            isl.bandP = new float[n];
            float sum = 0f;
            for (int k = 0; k < n; k++) { isl.bandH[k] = sh.Range(0.5f, 1.5f); sum += isl.bandH[k]; }
            float pos = 0f;
            for (int k = 0; k < n; k++)
            {
                isl.bandH[k] /= sum;
                isl.bandP[k] = pos;
                pos += sh.Range(pMin, pMax);
            }
        }

        /// <summary>
        /// Landform and colours of a non-classic island. Colours come from the look seed (the pieces of one island share
        /// it), the shape from the island's own seed; neither draws from the streams the classic values come from.
        /// The shelf only ever gets narrower, and the coast only moves inwards, so the island stays inside the
        /// footprint the generator planned (BlockRadius).
        /// </summary>
        static void SetupLook(ref Island isl, IslandSpec sp, int index)
        {
            SmallRng pal = new SmallRng(MixSeed(sp.lookSeed != 0 ? sp.lookSeed : sp.seed, 9001));
            SmallRng sh = new SmallRng(MixSeed(sp.seed, 9100 + index));
            float R = isl.radius, H = isl.height;

            Color rock = Jit(ref pal, Pick(ref pal, RockTones), 0.08f);
            Color sand = Jit(ref pal, Pick(ref pal, SandTones), 0.04f);
            Color green = Jit(ref pal, Pick(ref pal, GreenTones), 0.08f);
            Color scrub = Jit(ref pal, Pick(ref pal, ScrubTones), 0.06f);
            Color earth = Jit(ref pal, Pick(ref pal, EarthTones), 0.06f);
            isl.rockA = rock;
            isl.rockB = Jit(ref pal, Scale(rock, pal.Range(0.78f, 0.9f)), 0.04f);
            isl.sandDry = sand;
            isl.sandWet = Scale(sand, pal.Range(0.58f, 0.68f));
            isl.grassA = green;
            isl.grassB = Color.Lerp(Scale(green, pal.Range(0.72f, 0.85f)), scrub, pal.Range(0f, 0.4f));
            isl.bare = earth;
            isl.seabedLook = new Color(0.52f, 0.47f, 0.34f);
            isl.treeA = Scale(Color.Lerp(green, new Color(0.13f, 0.24f, 0.14f), pal.Range(0.5f, 0.8f)), pal.Range(0.9f, 1.1f));
            isl.treeB = Scale(green, pal.Range(0.8f, 1f));

            float shelfK = 1f;
            isl.jagScale = 12f;
            isl.roughScale = 7f;
            isl.mixScale = 60f;
            isl.spire = 1f;
            switch (isl.kind)
            {
                case IslandKind.Sandy:
                    isl.cliff = 0f;
                    isl.beachW = sh.Range(10f, 26f);
                    isl.beachTop = sh.Range(1.0f, 1.6f);
                    isl.duneH = sh.Next01() < 0.6f ? sh.Range(0.8f, 2.4f) : sh.Range(0.2f, 0.8f);
                    isl.cliffW = 6f; isl.cliffH = 2f;
                    isl.sandTop = isl.beachTop * sh.Range(0.5f, 0.85f);
                    isl.veg = sh.Range(0.6f, 1f); isl.vegPatch = sh.Range(0.2f, 0.5f); isl.vegSlope = 0.4f;
                    isl.rockSlope0 = 0.3f; isl.rockSlope1 = 0.45f;
                    isl.treeDensity = sh.Next01() < 0.3f ? 0.12f : 0f;   // now and then a few pines
                    isl.grassA = scrub;
                    isl.grassB = Color.Lerp(scrub, green, pal.Range(0.1f, 0.45f));
                    isl.bare = Scale(sand, 0.95f);
                    isl.seabedLook = Color.Lerp(new Color(0.52f, 0.47f, 0.34f), Scale(sand, 0.8f), 0.6f);
                    break;
                case IslandKind.Rocky:
                    isl.cliff = sh.Range(0.75f, 1f);
                    isl.beachW = sh.Range(1.5f, 4f); isl.beachTop = 0.8f;
                    isl.cliffW = sh.Range(2.5f, 6f);
                    isl.cliffH = Mathf.Clamp(H * sh.Range(0.3f, 0.65f), 3f, 25f);
                    isl.jag = sh.Range(0.06f, 0.16f); isl.jagScale = sh.Range(8f, 18f);
                    isl.rough = Mathf.Clamp(H * 0.12f, 1f, 5f); isl.roughScale = sh.Range(9f, 18f);
                    isl.gully = sh.Range(0.4f, 0.7f);
                    isl.cliffW = sh.Range(1f, 2.5f);
                    SetupBands(ref isl, ref sh, 4 + (int)(sh.Next01() * 3f), 0.8f, 4f);
                    isl.recScale = sh.Range(2.5f, 6f);
                    isl.recAmp = Mathf.Clamp(H * 0.15f, 1.5f, 5f);
                    isl.buttScale = sh.Range(7f, 14f);
                    isl.buttAmp = Mathf.Min(Mathf.Clamp(H * 0.25f, 3f, 10f), R * 0.15f);
                    shelfK = 0.5f;
                    isl.sandTop = -0.6f;
                    isl.veg = sh.Range(0.5f, 0.9f); isl.vegPatch = sh.Range(0.3f, 0.55f); isl.vegSlope = 0.2f;
                    isl.rockSlope0 = 0.05f; isl.rockSlope1 = 0.14f;
                    isl.treeDensity = sh.Range(0.1f, 0.35f);
                    isl.grassB = Color.Lerp(isl.grassB, scrub, 0.5f);
                    isl.bare = Color.Lerp(rock, earth, pal.Range(0f, 0.3f));
                    isl.seabedLook = new Color(0.38f, 0.37f, 0.33f);
                    break;
                case IslandKind.Mixed:
                    isl.cliffVar = true; isl.cliff = 0.5f;
                    isl.mixScale = sh.Range(35f, 90f);
                    isl.beachW = sh.Range(6f, 16f); isl.beachTop = sh.Range(1.0f, 1.5f);
                    isl.cliffW = sh.Range(3f, 6f);
                    isl.cliffH = Mathf.Clamp(H * sh.Range(0.25f, 0.5f), 3f, 18f);
                    isl.jag = sh.Range(0.03f, 0.1f); isl.jagScale = 14f;
                    isl.rough = Mathf.Clamp(H * 0.08f, 0.8f, 3.5f); isl.roughScale = sh.Range(9f, 16f);
                    isl.gully = sh.Range(0.25f, 0.5f);
                    isl.cliffW = sh.Range(1.5f, 3f);
                    SetupBands(ref isl, ref sh, 3, 0.8f, 3f);
                    isl.recScale = sh.Range(2f, 5f);
                    isl.recAmp = Mathf.Clamp(H * 0.07f, 0.8f, 2f);
                    isl.buttScale = sh.Range(7f, 14f);
                    isl.buttAmp = Mathf.Min(Mathf.Clamp(H * 0.15f, 2f, 6f), R * 0.1f);
                    shelfK = 0.8f;
                    isl.sandTop = isl.beachTop + 0.5f;
                    isl.veg = 0.95f; isl.vegPatch = sh.Range(0.05f, 0.3f); isl.vegSlope = 0.3f;
                    isl.rockSlope0 = 0.09f; isl.rockSlope1 = 0.2f;
                    isl.treeDensity = sh.Range(0.4f, 0.8f);
                    isl.seabedLook = new Color(0.48f, 0.45f, 0.36f);
                    break;
                case IslandKind.Stack:
                {
                    bool low = H < 4f;
                    isl.cliff = 1f;
                    // near-vertical walls mostly; now and then sloping sides; low skerries are rounded slabs
                    isl.cliffW = low ? sh.Range(1.5f, 3f) : (sh.Next01() < 0.25f ? sh.Range(2f, 4f) : sh.Range(0.4f, 1.2f));
                    isl.tilt = low ? sh.Range(0.15f, 0.5f) : sh.Range(0.05f, 0.45f);
                    isl.tiltAng = sh.Range(0f, 2f * Mathf.PI);
                    isl.spike = low ? sh.Range(0.1f, 0.25f) : sh.Range(0.15f, 0.45f);
                    // bands: thin steps up the wall, each set back further (a spire tapers a lot, a block little)
                    isl.bands = low ? 3 : 5 + (int)(sh.Next01() * 3f);
                    isl.bandH = new float[isl.bands];
                    isl.bandP = new float[isl.bands];
                    float taper = low ? sh.Range(0.3f, 0.6f) * R : sh.Range(0.15f, 0.7f) * R;
                    float sumH = 0f;
                    for (int k = 0; k < isl.bands; k++) { isl.bandH[k] = sh.Range(0.4f, 1.6f); sumH += isl.bandH[k]; }
                    float pos = 0f;
                    for (int k = 0; k < isl.bands; k++)
                    {
                        isl.bandH[k] /= sumH;
                        isl.bandP[k] = pos;
                        pos += taper / isl.bands * sh.Range(0.2f, 1.8f);    // narrow and wide ledges
                    }
                    isl.recScale = Mathf.Clamp(R * sh.Range(0.25f, 0.45f), 1.2f, 3.5f);
                    isl.recAmp = Mathf.Clamp(R * sh.Range(0.12f, 0.25f), 0.6f, 2.5f);
                    isl.facets = 5 + (int)(sh.Next01() * 4f);
                    isl.facetPhase = sh.Range(0f, 2f * Mathf.PI);
                    isl.facetAmt = sh.Range(0.2f, 0.7f);
                    // a small rock may shrink only so far: its 3 m depth line must still cover a 4 m land-grid cell
                    float polyMin = 1f - isl.facetAmt * (1f - Mathf.Cos(Mathf.PI / isl.facets));
                    isl.jag = sh.Range(0.03f, 0.1f);
                    float inner = R * polyMin * (1f - isl.jag) - isl.recAmp;
                    if (inner < 3.1f)
                    {
                        isl.jag = 0f; isl.facetAmt *= 0.5f;
                        polyMin = 1f - isl.facetAmt * (1f - Mathf.Cos(Mathf.PI / isl.facets));
                        isl.recAmp = Mathf.Max(0.3f, Mathf.Min(isl.recAmp, R * polyMin - 3.1f));
                    }
                    isl.jagScale = Mathf.Clamp(R * 0.5f, 1.5f, 6f);
                    isl.roughScale = Mathf.Clamp(R * 0.6f, 1.5f, 8f);
                    shelfK = 0.4f;
                    isl.sandTop = -2f;
                    isl.veg = 0f; isl.vegPatch = 1f; isl.vegSlope = 0.2f;
                    isl.rockSlope0 = 0f; isl.rockSlope1 = 0.02f;
                    isl.treeDensity = 0f;
                    isl.bare = rock;
                    isl.seabedLook = new Color(0.38f, 0.37f, 0.33f);
                    break;
                }
                default:   // Green
                    isl.cliff = sh.Range(0f, 0.25f);
                    isl.beachW = sh.Range(3f, 8f); isl.beachTop = sh.Range(0.9f, 1.5f);
                    isl.cliffW = sh.Range(4f, 8f); isl.cliffH = sh.Range(2.5f, 6f);
                    isl.jag = 0.04f;
                    isl.rough = 0.4f;
                    shelfK = 0.9f;
                    isl.sandTop = isl.beachTop * sh.Range(0.6f, 1.1f);
                    isl.veg = 1f; isl.vegPatch = sh.Range(0f, 0.15f); isl.vegSlope = 0.35f;
                    isl.rockSlope0 = 0.16f; isl.rockSlope1 = 0.32f;
                    isl.treeDensity = 1f;
                    break;
            }
            float shelf = isl.shelf * shelfK;
            isl.reach -= isl.shelf - shelf;
            isl.shelf = shelf;
        }

        void BuildIsland(int index, ref int treesLeft)
        {
            Island isl = _islands[index];

            GameObject go = new GameObject("Island_" + index + "_" + isl.name);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(isl.cx, 0f, isl.cz);
            _objects.Add(go);

            // grid cells: finer for steep looks (a sea stack a few metres across needs cells well under a metre)
            float visCell = 2.5f, colCell = 4f;
            int visMax = 280;
            if (isl.kind == IslandKind.Stack)
            {
                visCell = Mathf.Clamp(isl.radius / 12f, 0.3f, 0.6f);
                colCell = Mathf.Clamp(isl.radius / 6f, 0.6f, 1.5f);
                visMax = 300;
            }
            else if (isl.kind == IslandKind.Rocky || isl.kind == IslandKind.Mixed) { visCell = 1f; visMax = 320; }

            // visual mesh
            Mesh vis = BuildGridMesh("IslandMesh_" + index, index, visCell, visMax, true, -_seabed + 0.05f);
            _meshes.Add(vis);
            MeshFilter mf = go.AddComponent<MeshFilter>();
            mf.sharedMesh = vis;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _mat;
            SetupRenderer(mr);

            // collider: coarser mesh from the same function, dropping flat deep seabed
            Mesh col = BuildGridMesh("IslandCollider_" + index, index, colCell, 160, false, Mathf.Max(-8f, -_seabed + 0.05f));
            _meshes.Add(col);
            MeshCollider mc = go.AddComponent<MeshCollider>();
            mc.convex = false;
            mc.sharedMesh = col;

            if (isl.submerge > 0f) { }        // a shoal: nothing grows or stands on it
            else if (isl.kind != IslandKind.Classic)
            {
                if (decorations) BuildLookDecor(index, go.transform, ref treesLeft);
            }
            else if (decorations && isl.trees && treesLeft > 0)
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
        /// heights from <see cref="MeshHeight"/>. Quads whose four corners are all
        /// at or below skipBelow are omitted.
        /// </summary>
        Mesh BuildGridMesh(string meshName, int index, float minCell, int maxCells, bool visual, float skipBelow)
        {
            Island isl = _islands[index];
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
                    hts[i * nv + j] = MeshHeight(index, wx, wz);
                }
            }

            Vector3[] verts = new Vector3[nv * nv];
            Vector3[] norms = visual ? new Vector3[nv * nv] : null;
            Color[] cols = visual ? new Color[nv * nv] : null;
            // look meshes: the rock colour under every vertex, for the shader to paint steep faces with
            List<Vector4> rockCols = visual && isl.kind != IslandKind.Classic ? new List<Vector4>(nv * nv) : null;
            if (rockCols != null) for (int k = 0; k < nv * nv; k++) rockCols.Add(Vector4.zero);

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
                        if (isl.kind != IslandKind.Classic)
                        {
                            Color rc;
                            cols[idx] = LookColor(ref _islands[index], h, n.y, isl.cx + verts[idx].x, isl.cz + verts[idx].z, out rc);
                            rockCols[idx] = new Vector4(rc.r, rc.g, rc.b, 1f);
                        }
                        else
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
                if (rockCols != null) m.SetUVs(1, rockCols);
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

        /// <summary>
        /// Vertex alpha of a non-classic surface: always below 0.975 (the shader's look path; classic islands and trees
        /// keep alpha 1 and render as before), lower the more of it is rock: alpha = 0.95 - 0.9 x rock.
        /// </summary>
        static float LookAlpha(float rock) { return 0.95f - 0.9f * Mathf.Clamp01(rock); }

        /// <summary>Vegetation cover (0..1) of a non-classic island at a point: above the beach, on gentle slopes, in patches.</summary>
        static float VegCover(ref Island L, float h, float slope, float wx, float wz)
        {
            if (L.veg <= 0f) return 0f;
            float n = ValueNoise(wx * 0.07f, wz * 0.07f, 77);
            float n2 = ValueNoise(wx * 0.021f + 31f, wz * 0.021f - 17f, 91);
            float n3 = ValueNoise(wx * 0.23f - 4f, wz * 0.23f + 9f, 53);
            return L.veg * S(L.sandTop + 0.3f + 0.8f * n, L.sandTop + 1.3f + 0.8f * n, h)
                * (1f - S(0.5f * L.vegSlope, L.vegSlope, slope))
                * S(L.vegPatch - 0.12f, L.vegPatch + 0.12f, 0.55f * n2 + 0.45f * n3);
        }

        /// <summary>
        /// Vertex colour of a non-classic island: seabed, wet and dry sand, then above the beach bare ground (earth, sand
        /// or rock) with vegetation in patches, rock on steep slopes (darker and wet at the waterline). Alpha below 1 asks
        /// the shader for fine rock or sand detail (classic islands keep alpha 1: no detail, as before).
        /// </summary>
        static Color LookColor(ref Island L, float h, float ny, float wx, float wz, out Color rockCol)
        {
            float n = ValueNoise(wx * 0.07f, wz * 0.07f, 77);
            float n2 = ValueNoise(wx * 0.021f + 31f, wz * 0.021f - 17f, 91);
            float n3 = ValueNoise(wx * 0.23f - 4f, wz * 0.23f + 9f, 53);
            float slope = 1f - ny;

            Color seabed = new Color(0.30f, 0.27f, 0.20f);
            Color c = Color.Lerp(seabed, L.seabedLook, S(-10f, -1.5f, h));
            c = Color.Lerp(c, L.sandWet, S(-0.6f, 0.1f, h));
            c = Color.Lerp(c, L.sandDry, S(0.3f, 1.2f, h));

            float vegAmt = VegCover(ref L, h, slope, wx, wz);
            Color veg = Color.Lerp(L.grassA, L.grassB, 0.7f * n2 + 0.3f * n3);
            Color above = Color.Lerp(L.bare, veg, vegAmt);
            float ground = S(L.sandTop, L.sandTop + 0.7f, h);
            c = Color.Lerp(c, above, ground);

            Color rock = Color.Lerp(L.rockA, L.rockB, 0.55f * n3 + 0.45f * n);
            rockCol = rock;
            float rockAmt = S(L.rockSlope0, L.rockSlope1, slope) * S(-1.5f, 0.2f, h);
            c = Color.Lerp(c, rock, rockAmt);
            if (L.kind == IslandKind.Stack)
                c = Color.Lerp(c, Scale(L.rockA, 1.18f), 0.35f * S(0.7f * L.height, L.height, h));   // weathered, paler top

            // how much of the surface is rock (the shader's strata, roughness and wet band follow it)
            bool rocky = L.kind == IslandKind.Rocky || L.kind == IslandKind.Stack;
            float rockish = Mathf.Clamp01(Mathf.Max(rockAmt, rocky ? (1f - vegAmt) * ground : 0f));

            float v = 0.88f + 0.24f * n;
            return new Color(c.r * v, c.g * v, c.b * v, LookAlpha(rockish));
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

            /// <summary>A lumpy low-poly boulder, flat shaded: a jittered ring at the base, one higher up, a top.</summary>
            public void AddBoulder(Vector3 b, float r, float hk, ref SmallRng rng, Color col)
            {
                const int sides = 6;
                Vector3[] lo = new Vector3[sides], hi = new Vector3[sides];
                float a0 = rng.Next01() * Mathf.PI * 2f;
                for (int k = 0; k < sides; k++)
                {
                    float a = a0 + Mathf.PI * 2f * k / sides;
                    float r0 = r * rng.Range(0.8f, 1.15f), r1 = r * rng.Range(0.5f, 0.8f);
                    lo[k] = b + new Vector3(Mathf.Cos(a) * r0, -0.3f * r, Mathf.Sin(a) * r0);
                    hi[k] = b + new Vector3(Mathf.Cos(a + 0.4f) * r1, r * hk * rng.Range(0.45f, 0.6f), Mathf.Sin(a + 0.4f) * r1);
                }
                Vector3 top = b + new Vector3(rng.Range(-0.2f, 0.2f) * r, r * hk * rng.Range(0.75f, 0.95f), rng.Range(-0.2f, 0.2f) * r);
                for (int k = 0; k < sides; k++)
                {
                    int k1 = (k + 1) % sides;
                    Tri(lo[k], hi[k], lo[k1], col);
                    Tri(lo[k1], hi[k], hi[k1], col);
                    Tri(hi[k], top, hi[k1], col);
                }
            }

            /// <summary>
            /// A bush: one to three rounded lobes of foliage (rings of 7, a top), normals pointing out from each lobe's
            /// middle so it shades soft, the top a little lighter than the foot. About 35 triangles a lobe.
            /// </summary>
            public void AddBush(Vector3 b, float r, float h, ref SmallRng rng, Color col)
            {
                const int sides = 7;
                int lobes = 1 + (int)(rng.Next01() * 2.6f);
                Vector3[] r0 = new Vector3[sides], r1 = new Vector3[sides], r2 = new Vector3[sides];
                for (int l = 0; l < lobes; l++)
                {
                    float lr = r * (l == 0 ? 1f : rng.Range(0.55f, 0.85f));
                    float lh = h * (l == 0 ? 1f : rng.Range(0.6f, 0.9f));
                    float oa = rng.Next01() * Mathf.PI * 2f, od = l == 0 ? 0f : r * rng.Range(0.5f, 0.9f);
                    Vector3 c = b + new Vector3(Mathf.Cos(oa) * od, 0f, Mathf.Sin(oa) * od);
                    Vector3 mid = c + new Vector3(0f, 0.4f * lh, 0f);
                    float a0 = rng.Next01() * Mathf.PI * 2f;
                    for (int k = 0; k < sides; k++)
                    {
                        float a = a0 + Mathf.PI * 2f * k / sides;
                        float ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                        float j0 = rng.Range(0.75f, 1.05f), j1 = rng.Range(0.9f, 1.15f), j2 = rng.Range(0.75f, 1.05f);
                        r0[k] = c + new Vector3(ca * lr * 0.8f * j0, -0.15f, sa * lr * 0.8f * j0);
                        r1[k] = c + new Vector3(ca * lr * j1, lh * rng.Range(0.35f, 0.5f), sa * lr * j1);
                        float a2 = a + 0.45f;
                        r2[k] = c + new Vector3(Mathf.Cos(a2) * lr * 0.62f * j2, lh * rng.Range(0.75f, 0.88f), Mathf.Sin(a2) * lr * 0.62f * j2);
                    }
                    Vector3 top = c + new Vector3(rng.Range(-0.15f, 0.15f) * lr, lh, rng.Range(-0.15f, 0.15f) * lr);
                    float shade = rng.Range(0.88f, 1.1f);
                    Color lo = Scale3(col, 0.78f * shade), md = Scale3(col, shade), hi = Scale3(col, 1.12f * shade);
                    for (int k = 0; k < sides; k++)
                    {
                        int k1 = (k + 1) % sides;
                        Soft(r0[k], r1[k], r0[k1], mid, lo, md, lo);
                        Soft(r0[k1], r1[k], r1[k1], mid, lo, md, md);
                        Soft(r1[k], r2[k], r1[k1], mid, md, hi, md);
                        Soft(r1[k1], r2[k], r2[k1], mid, md, hi, hi);
                        Soft(r2[k], top, r2[k1], mid, hi, hi, hi);
                    }
                }
            }

            /// <summary>A clump of reeds: thin blades, each a narrow leaning triangle drawn from both sides.</summary>
            public void AddReeds(Vector3 b, float r, ref SmallRng rng, Color col, Color tip)
            {
                int blades = 9 + (int)(rng.Next01() * 9f);
                for (int k = 0; k < blades; k++)
                {
                    float a = rng.Next01() * Mathf.PI * 2f, d = r * Mathf.Sqrt(rng.Next01());
                    Vector3 p = b + new Vector3(Mathf.Cos(a) * d, 0f, Mathf.Sin(a) * d);
                    float h = rng.Range(1.1f, 2.3f), w = rng.Range(0.05f, 0.09f), fa = rng.Next01() * Mathf.PI * 2f;
                    Vector3 side = new Vector3(Mathf.Cos(fa), 0f, Mathf.Sin(fa)) * w;
                    Vector3 lean = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (h * rng.Range(0.05f, 0.2f));
                    Vector3 q0 = p - side, q1 = p + side, q2 = p + lean + new Vector3(0f, h, 0f);
                    Vector3 nn = Vector3.Cross(q1 - q0, q2 - q0).normalized;
                    nn = (nn + Vector3.up * 0.8f).normalized;
                    Color cb = Scale3(col, rng.Range(0.85f, 1.1f));
                    int i = v.Count;
                    v.Add(q0); v.Add(q2); v.Add(q1);
                    n.Add(nn); n.Add(nn); n.Add(nn);
                    c.Add(cb); c.Add(tip); c.Add(cb);
                    t.Add(i); t.Add(i + 1); t.Add(i + 2);
                    t.Add(i); t.Add(i + 2); t.Add(i + 1);
                }
            }

            static Color Scale3(Color col, float k) { return new Color(col.r * k, col.g * k, col.b * k, col.a); }

            void Soft(Vector3 p0, Vector3 p1, Vector3 p2, Vector3 mid, Color c0, Color c1, Color c2)
            {
                Vector3 face = Vector3.Cross(p1 - p0, p2 - p0).normalized;
                int i = v.Count;
                v.Add(p0); v.Add(p1); v.Add(p2);
                n.Add((0.6f * (p0 - mid).normalized + 0.4f * face).normalized);
                n.Add((0.6f * (p1 - mid).normalized + 0.4f * face).normalized);
                n.Add((0.6f * (p2 - mid).normalized + 0.4f * face).normalized);
                c.Add(c0); c.Add(c1); c.Add(c2);
                t.Add(i); t.Add(i + 1); t.Add(i + 2);
            }

            /// <summary>Drops everything added after (vertex count, triangle index count).</summary>
            public void Truncate(int verts, int tris)
            {
                v.RemoveRange(verts, v.Count - verts);
                n.RemoveRange(verts, n.Count - verts);
                c.RemoveRange(verts, c.Count - verts);
                t.RemoveRange(tris, t.Count - tris);
            }

            void Tri(Vector3 p0, Vector3 p1, Vector3 p2, Color col)
            {
                Vector3 nn = Vector3.Cross(p1 - p0, p2 - p0).normalized;
                int i = v.Count;
                v.Add(p0); v.Add(p1); v.Add(p2);
                n.Add(nn); n.Add(nn); n.Add(nn);
                c.Add(col); c.Add(col); c.Add(col);
                t.Add(i); t.Add(i + 1); t.Add(i + 2);
            }
        }

        /// <summary>
        /// Trees, scrub and shore boulders of a non-classic island, from its own seed (not the classic trees' stream).
        /// Everything stands on land (height above 0), so nothing sticks out over water the land mask does not know.
        /// </summary>
        void BuildLookDecor(int index, Transform parent, ref int treesLeft)
        {
            Island isl = _islands[index];
            SmallRng rng = new SmallRng(MixSeed(isl.noiseSeed + 1, 7000 + index));
            PropBuilder pb = new PropBuilder();
            Color trunkCol = new Color(0.33f, 0.26f, 0.19f);
            float area = isl.radius * isl.radius * isl.stretch;

            // trees in clumps on the vegetated, gentle ground; never fewer than three on an island (a lone conifer on an
            // islet reads like a conical buoy). Their own budget (maxLookTrees), not the classic one.
            int want = isl.trees ? Mathf.Min(Mathf.RoundToInt(area * 0.006f * isl.treeDensity), 160) : 0;
            want = Mathf.Min(want, _lookTreesLeft);
            int treeStart = pb.v.Count, treeTris = pb.t.Count, placedTrees = 0;
            for (int clump = 0; clump < want && placedTrees < want; clump++)
            {
                Vector2 c0 = RandomPointOn(isl, ref rng, 0.9f);
                int n = 3 + (int)(rng.Next01() * 6f);
                float spread = rng.Range(3f, 9f);
                for (int k = 0; k < n && placedTrees < want; k++)
                {
                    float a = rng.Next01() * Mathf.PI * 2f, rr = spread * Mathf.Sqrt(rng.Next01());
                    Vector2 q = new Vector2(c0.x + Mathf.Cos(a) * rr, c0.y + Mathf.Sin(a) * rr);
                    float h = Height(q.x, q.y);
                    float scale = rng.Range(0.75f, 1.25f);
                    float shade = rng.Range(0.88f, 1.12f);
                    float pick = rng.Next01();
                    if (h < Mathf.Max(3f, isl.sandTop + 1.5f)) continue;
                    if (TreeBlocked(q.x, q.y)) continue;
                    float sx = Height(q.x + 1.5f, q.y) - h, sz = Height(q.x, q.y + 1.5f) - h;
                    if (Mathf.Abs(sx) > 0.75f || Mathf.Abs(sz) > 0.75f) continue;
                    if (VegCover(ref isl, h, 1f - 1f / Mathf.Sqrt(1f + (sx * sx + sz * sz) / 2.25f), q.x, q.y) < 0.5f) continue;
                    Vector3 b = new Vector3(q.x - isl.cx, h - 0.3f, q.y - isl.cz);
                    bool conifer = isl.kind == IslandKind.Rocky || h > 0.3f * isl.height || pick < 0.45f;
                    if (conifer)
                    {
                        Color g = Scale(isl.treeA, shade);
                        float kk = isl.kind == IslandKind.Rocky ? 0.8f : 1f;    // wind-bent, squat on bare rock
                        pb.AddCylinder(b, 0.3f * scale, 1.8f * scale * kk, 6, trunkCol);
                        pb.AddCone(b + new Vector3(0f, 1.2f * scale * kk, 0f), 2.2f * scale, 4.2f * scale * kk, 8, g);
                        pb.AddCone(b + new Vector3(0f, 3.6f * scale * kk, 0f), 1.5f * scale, 3.4f * scale * kk, 8, g);
                    }
                    else
                    {
                        Color g = Scale(isl.treeB, shade);
                        float th = 5.5f * scale;
                        pb.AddCylinder(b, 0.22f * scale, th, 6, trunkCol);
                        pb.AddCone(b + new Vector3(0f, th - 0.4f, 0f), 2.8f * scale, 1.4f * scale, 8, g);
                        pb.AddCone(b + new Vector3(0f, th - 1.6f, 0f), 2.4f * scale, 1.4f * scale, 8, g);
                    }
                    placedTrees++;
                }
            }
            if (placedTrees < 3)
            {
                pb.Truncate(treeStart, treeTris);
                placedTrees = 0;
            }
            _lookTreesLeft -= placedTrees;

            // talus: fallen blocks at the foot of cliffs and stacks, half in the water (their tops stay under 1 m above
            // it, too small to matter for the land grid)
            int talus = isl.kind == IslandKind.Rocky || isl.kind == IslandKind.Stack || isl.kind == IslandKind.Mixed
                ? Mathf.Min(Mathf.RoundToInt(2f * Mathf.PI * isl.radius * isl.stretch / (isl.kind == IslandKind.Stack ? 4f : 7f)), 70) : 0;
            for (int attempt = 0; attempt < talus * 3 && talus > 0; attempt++)
            {
                float ang = rng.Next01() * Mathf.PI * 2f;
                float ca = Mathf.Cos(ang), sa = Mathf.Sin(ang);
                float size = rng.Range(0.35f, 0.9f), off = rng.Range(-0.3f, 2.2f), hk = rng.Range(0.6f, 1.1f);
                // walk out to the waterline
                float rad = 0.3f * isl.radius, step = Mathf.Max(0.25f, isl.radius / 40f);
                Vector2 q = IslandPoint(isl, ca * rad, sa * rad);
                while (rad < 1.6f * isl.radius && Height(q.x, q.y) > 0f) { rad += step; q = IslandPoint(isl, ca * rad, sa * rad); }
                if (rad >= 1.6f * isl.radius) continue;
                Vector2 w = IslandPoint(isl, ca * (rad + off), sa * (rad + off));
                float h = Height(w.x, w.y);
                if (h < -1.2f || h > 0.6f) continue;
                float steep = Height(IslandPoint(isl, ca * (rad - 2f), sa * (rad - 2f)).x, IslandPoint(isl, ca * (rad - 2f), sa * (rad - 2f)).y);
                if (steep < 1.5f) continue;          // only under real cliffs
                float baseY = Mathf.Max(h, -0.5f);
                size = Mathf.Min(size, (0.9f - baseY) / (0.95f * hk));
                if (size < 0.3f) continue;
                Color rc = Color.Lerp(isl.rockA, isl.rockB, rng.Next01());
                rc.a = LookAlpha(0.9f);
                pb.AddBoulder(new Vector3(w.x - isl.cx, baseY, w.y - isl.cz), size, hk, ref rng, rc);
                talus--;
            }

            // low scrub on vegetated patches (sandy, rocky and mixed islands)
            int scrub = isl.kind == IslandKind.Sandy || isl.kind == IslandKind.Rocky || isl.kind == IslandKind.Mixed
                ? Mathf.Min(Mathf.RoundToInt(area * 0.003f * isl.veg), 70) : 0;
            for (int attempt = 0; attempt < scrub * 4 && scrub > 0; attempt++)
            {
                Vector2 q = RandomPointOn(isl, ref rng, 0.97f);
                float h = Height(q.x, q.y);
                float size = rng.Range(0.7f, 1.6f);
                float shade = rng.Range(0.75f, 1f);
                if (h < 0.8f) continue;
                float sx = Height(q.x + 1f, q.y) - h, sz = Height(q.x, q.y + 1f) - h;
                float slope = 1f - 1f / Mathf.Sqrt(1f + sx * sx + sz * sz);
                if (VegCover(ref isl, h, slope, q.x, q.y) < 0.4f) continue;
                pb.AddCone(new Vector3(q.x - isl.cx, h - 0.2f, q.y - isl.cz), size, 0.55f * size + 0.3f, 7, Scale(isl.grassB, shade));
                scrub--;
            }

            // bushes: thick along the top of the beach, in patches further up (their own stream: the rest stays as it was)
            if (isl.kind != IslandKind.Stack && isl.trees)
            {
                SmallRng brng = new SmallRng(MixSeed(isl.noiseSeed + 5, 7100 + index));
                int bushes = Mathf.Min(Mathf.RoundToInt(area * 0.01f * Mathf.Clamp01(isl.veg) * (isl.kind == IslandKind.Sandy ? 0.6f : 1f)), 260);
                for (int attempt = 0; attempt < bushes * 4 && bushes > 0; attempt++)
                {
                    Vector2 q = RandomPointOn(isl, ref brng, 0.97f);
                    float keep = brng.Next01(), size = brng.Range(0.6f, 1.4f), tall = brng.Range(0.7f, 1.2f), pick = brng.Next01();
                    float h = Height(q.x, q.y);
                    if (h < Mathf.Max(0.8f, isl.sandTop + 0.4f)) continue;
                    if (keep > Mathf.Lerp(1f, 0.35f, Mathf.Clamp01((h - isl.sandTop) / 8f))) continue;
                    if (TreeBlocked(q.x, q.y)) continue;
                    float sx = Height(q.x + 1f, q.y) - h, sz = Height(q.x, q.y + 1f) - h;
                    float slope = 1f - 1f / Mathf.Sqrt(1f + sx * sx + sz * sz);
                    if (VegCover(ref isl, h, slope, q.x, q.y) < 0.4f) continue;
                    Color c = pick < 0.5f ? Color.Lerp(isl.treeB, isl.grassB, 0.35f) : pick < 0.85f ? Color.Lerp(isl.treeA, isl.treeB, 0.5f)
                            : Color.Lerp(isl.grassB, new Color(0.42f, 0.38f, 0.2f), 0.45f);
                    c.a = 1f;
                    pb.AddBush(new Vector3(q.x - isl.cx, h - 0.1f, q.y - isl.cz), size, size * tall * 1.3f, ref brng, c);
                    bushes--;
                }
            }

            // boulders along the shore (and on a stack's foot: none, the stack is all rock)
            int boulders = isl.kind == IslandKind.Rocky || isl.kind == IslandKind.Mixed || isl.kind == IslandKind.Green
                ? Mathf.Min(Mathf.RoundToInt(2f * Mathf.PI * isl.radius * isl.stretch / (isl.kind == IslandKind.Green ? 30f : 12f)), 60) : 0;
            for (int attempt = 0; attempt < boulders * 5 && boulders > 0; attempt++)
            {
                float ang = rng.Next01() * Mathf.PI * 2f;
                float rad = isl.radius * rng.Range(0.75f, 1.05f);
                Vector2 q = IslandPoint(isl, Mathf.Cos(ang) * rad, Mathf.Sin(ang) * rad);
                float h = Height(q.x, q.y);
                float size = rng.Range(0.4f, 1.1f);
                if (h < 0.15f || h > 3f) continue;
                Color rc = Color.Lerp(isl.rockA, isl.rockB, rng.Next01());
                rc.a = LookAlpha(0.9f);
                pb.AddBoulder(new Vector3(q.x - isl.cx, h, q.y - isl.cz), size, rng.Range(0.7f, 1.2f), ref rng, rc);
                boulders--;
            }

            if (pb.v.Count == 0) return;
            Mesh m = new Mesh();
            m.name = "IslandDecor_" + index;
            if (pb.v.Count > 65000) m.indexFormat = IndexFormat.UInt32;
            m.SetVertices(pb.v);
            m.SetNormals(pb.n);
            m.SetColors(pb.c);
            var rockUv = new List<Vector4>(pb.c.Count);
            foreach (Color pc in pb.c) rockUv.Add(new Vector4(pc.r, pc.g, pc.b, 1f));
            m.SetUVs(1, rockUv);
            m.SetTriangles(pb.t, 0);
            m.RecalculateBounds();
            _meshes.Add(m);
            GameObject tg = new GameObject("Decor_" + index);
            tg.transform.SetParent(parent, false);
            _objects.Add(tg);
            tg.AddComponent<MeshFilter>().sharedMesh = m;
            MeshRenderer mr = tg.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _mat;
            SetupRenderer(mr);
        }

        /// <summary>World (x, z) of island-frame offsets (across, along before stretch).</summary>
        static Vector2 IslandPoint(Island isl, float lAcross, float lAlongUnstretched)
        {
            float lAlong = lAlongUnstretched * isl.stretch;
            return new Vector2(isl.cx + lAcross * isl.uz + lAlong * isl.ux, isl.cz - lAcross * isl.ux + lAlong * isl.uz);
        }

        static Vector2 RandomPointOn(Island isl, ref SmallRng rng, float frac)
        {
            float ang = rng.Next01() * Mathf.PI * 2f;
            float rad = isl.radius * frac * Mathf.Sqrt(rng.Next01());
            return IslandPoint(isl, Mathf.Cos(ang) * rad, Mathf.Sin(ang) * rad);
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
                if (TreeBlocked(wx, wz)) continue;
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
