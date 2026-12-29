using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SailSim
{
    /// <summary>
    /// Land round the water (<see cref="LandSpec"/>): lakes, rivers and coasts. The land is one more term of the height
    /// function (the terrain is the highest of the land and the islands), built as square tiles whose cells are fine near
    /// the water and coarse far off, with skirts hiding the steps between tiles of different cell sizes.
    /// </summary>
    public partial class IslandManager
    {
        /// <summary>Land round the water; null (or one with no water in it) = the open sea, as always. Call Rebuild() after changing it.</summary>
        public LandSpec land;
        public int maxLandTrees = 8000;      // the tiles nearest the water get them first
        public int maxLandBushes = 14000;    // bushes within 400 m of the water
        public int maxLandReeds = 2500;      // reed clumps along lake and river banks
        int _landBushesLeft, _landReedsLeft;

        LandRt _land;

        public bool HasLand { get { return _land != null; } }

        static bool LandUsed(LandSpec s)
        {
            return s != null && ((s.basins != null && s.basins.Length > 0) || (s.channels != null && s.channels.Length > 0)
                || (s.seas != null && s.seas.Length > 0));
        }

        /// <summary>The land's own height alone (no islands); -seabed where there is no land spec.</summary>
        float LandHeight(float x, float z)
        {
            return _land != null ? _land.Height(x, z, _seabed) : -_seabed;
        }

        // ------------------------------------------------------------------ the land's height function

        /// <summary>A LandSpec made ready for evaluation (coefficients drawn, segments and frames precomputed).</summary>
        sealed class LandRt
        {
            struct Basin
            {
                public float cx, cz, radius, stretch, ux, uz;
                public float a2, p2, a3, p3, a5, p5, a7, p7;
                public float warp, warpScale, nox, noz;
                public int noiseSeed;
                public float far;     // beyond this distance from the centre the shape's details do not matter (every ramp is at its top)
            }

            sealed class Chan
            {
                public Vector2[] p;
                public float[] hw;
                public float x0, z0, x1, z1, maxHw, minHw;
                public float flow, meanHw;
                // an index: per 100 m cell (round the channel's box, ChanMargin beyond it), the segments that can be the
                // answer for some point in the cell
                public float gx0, gz0;
                public int gw, gh;
                public int[][] cand;
            }

            const float ChanCell = 100f, ChanMargin = 1500f;   // beyond the margin every inland ramp is at its top: the box is enough

            static void IndexChan(Chan c)
            {
                c.gx0 = c.x0 - ChanMargin; c.gz0 = c.z0 - ChanMargin;
                c.gw = Mathf.Max(1, Mathf.CeilToInt((c.x1 - c.x0 + 2f * ChanMargin) / ChanCell));
                c.gh = Mathf.Max(1, Mathf.CeilToInt((c.z1 - c.z0 + 2f * ChanMargin) / ChanCell));
                c.cand = new int[c.gw * c.gh][];
                int segs = c.p.Length - 1;
                float[] dc = new float[segs];
                float hd = 0.70711f * ChanCell, dHw = c.maxHw - c.minHw;
                var list = new List<int>();
                for (int j = 0; j < c.gh; j++)
                    for (int i = 0; i < c.gw; i++)
                    {
                        Vector2 q = new Vector2(c.gx0 + (i + 0.5f) * ChanCell, c.gz0 + (j + 0.5f) * ChanCell);
                        float best = float.MaxValue;
                        for (int k = 0; k < segs; k++)
                        {
                            Vector2 a = c.p[k], ab = c.p[k + 1] - a;
                            float l2 = ab.sqrMagnitude;
                            float t = l2 < 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(q - a, ab) / l2);
                            dc[k] = (q - (a + t * ab)).magnitude;
                            if (dc[k] < best) best = dc[k];
                        }
                        // a segment matters only if it can be within (nearest + the spread of half widths) of some point
                        float lim = best + 2f * hd + dHw;
                        list.Clear();
                        for (int k = 0; k < segs; k++) if (dc[k] <= lim) list.Add(k);
                        c.cand[j * c.gw + i] = list.ToArray();
                    }
            }

            struct Sea
            {
                public Vector2 o, n, t;
                public float spacing;
                public float[] off;
                public Chan line;      // the coastline as a polyline (for the distance to it; the side comes from off)
            }

            public readonly LandSpec spec;
            public Island look;
            readonly Basin[] _basins;
            readonly Chan[] _chans;
            readonly bool _anyFlow;
            const float ArmReach = 150f;     // m beyond a flowing channel's bank line that water still flows (side arms)

            public bool HasFlow { get { return _anyFlow; } }

            /// <summary>
            /// The channels' current at a point from their outline alone (m/s, x and z): along the nearest channel's
            /// line, in mid-stream its flow scaled by mean / local width, half that at the bank line, and beyond it (side
            /// arms, which are open at both ends) half again, fading out 150 m from the bank line. On the land, in the
            /// shallows by the banks and in the lee of islands the caller slackens it (<see cref="RiverFlow"/>).
            /// </summary>
            public Vector2 ChanFlow(float x, float z)
            {
                Vector2 best = Vector2.zero;
                float bestW = float.MinValue;
                Vector2 p = new Vector2(x, z);
                for (int ci = 0; ci < _chans.Length; ci++)
                {
                    Chan c = _chans[ci];
                    if (c.flow == 0f) continue;
                    float reach = c.maxHw + ArmReach;
                    if (x < c.x0 - reach || x > c.x1 + reach || z < c.z0 - reach || z > c.z1 + reach) continue;
                    int gi = Mathf.FloorToInt((x - c.gx0) / ChanCell), gj = Mathf.FloorToInt((z - c.gz0) / ChanCell);
                    if (gi < 0 || gj < 0 || gi >= c.gw || gj >= c.gh) continue;
                    int[] cand = c.cand[gj * c.gw + gi];
                    float w = float.MinValue; int seg = -1; float segT = 0f, segHw = 1f, segOut = 0f;
                    for (int k = 0; k < cand.Length; k++)
                    {
                        int i = cand[k];
                        Vector2 a = c.p[i], b = c.p[i + 1];
                        Vector2 ab = b - a;
                        float l2 = ab.sqrMagnitude;
                        float t = l2 < 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, ab) / l2);
                        float d = (p - (a + t * ab)).magnitude;
                        float hw = c.hw[i] + (c.hw[i + 1] - c.hw[i]) * t;
                        // the segment the point is most inside of, as a fraction of the width there
                        float inside = 1f - d / hw;
                        if (inside > w) { w = inside; seg = i; segT = t; segHw = hw; segOut = d - hw; }
                    }
                    if (seg < 0 || segOut >= ArmReach || w <= bestW) continue;
                    // the direction along the line, smoothed over the joint so it turns without a step
                    Vector2 dir = c.p[seg + 1] - c.p[seg];
                    if (segT > 0.5f && seg + 2 < c.p.Length) dir = Vector2.Lerp(dir.normalized, (c.p[seg + 2] - c.p[seg + 1]).normalized, segT - 0.5f);
                    else if (segT < 0.5f && seg > 0) dir = Vector2.Lerp(dir.normalized, (c.p[seg] - c.p[seg - 1]).normalized, 0.5f - segT);
                    dir = dir.sqrMagnitude > 1e-8f ? dir.normalized : Vector2.zero;
                    // the same water through a narrower river is faster (bounded: a pool does not stop it, a gap does not race)
                    float speed = c.flow * Mathf.Clamp(c.meanHw / Mathf.Max(1f, segHw), 0.6f, 1.6f);
                    // even across most of the width, half at the bank line, half that again in a side arm
                    float across = w >= 0f ? 0.5f + 0.5f * S(0f, 0.45f, w) : 0.5f * S(ArmReach, 0f, segOut);
                    bestW = w;
                    best = dir * (speed * across);
                }
                return best;
            }
            readonly Sea[] _seas;
            readonly int _ns;
            readonly float _ox, _oz;
            public readonly float shelfMax;

            public LandRt(LandSpec s)
            {
                spec = s;
                SmallRng r = new SmallRng(MixSeed(s.seed, 4242));
                _ns = (int)(r.NextU() & 0xFFFFu);
                _ox = r.Range(0f, 300f);
                _oz = r.Range(0f, 300f);
                shelfMax = 1.5f * Mathf.Max(2f, s.shelf);

                int nb = s.basins != null ? s.basins.Length : 0;
                _basins = new Basin[nb];
                for (int i = 0; i < nb; i++)
                {
                    LandBasin b = s.basins[i];
                    SmallRng br = new SmallRng(MixSeed(b.seed, 300 + i));
                    Basin k = new Basin();
                    k.cx = b.x; k.cz = b.z;
                    k.radius = Mathf.Max(5f, b.radius);
                    k.stretch = Mathf.Max(1f, b.stretch);
                    float a = b.axisDeg * Mathf.Deg2Rad;
                    k.ux = Mathf.Sin(a); k.uz = Mathf.Cos(a);
                    float rough = Mathf.Clamp(b.roughness, 0f, 3f);
                    float lo = Mathf.Min(rough, 1f), extra = rough - lo;
                    k.a2 = (0.10f * lo + 0.14f * extra) * br.Range(0.6f, 1f);
                    k.a3 = (0.08f * lo + 0.10f * extra) * br.Range(0.6f, 1f);
                    k.a5 = (0.06f * lo + 0.03f * extra) * br.Range(0.6f, 1f);
                    k.a7 = (0.04f * lo + 0.01f * extra) * br.Range(0.6f, 1f);
                    float tau = Mathf.PI * 2f;
                    k.p2 = br.Next01() * tau; k.p3 = br.Next01() * tau; k.p5 = br.Next01() * tau; k.p7 = br.Next01() * tau;
                    k.nox = br.Range(0f, 200f); k.noz = br.Range(0f, 200f);
                    k.noiseSeed = (int)(br.NextU() & 0xFFFFu);
                    if (b.warp > 0f)
                    {
                        k.warp = Mathf.Clamp01(b.warp) * 1.1f * k.radius;
                        k.warpScale = Mathf.Max(12f, 1.1f * k.radius);
                    }
                    k.far = k.radius * k.stretch * (1f + k.a2 + k.a3 + k.a5 + k.a7) + 1.84f * k.warp + ChanMargin;
                    _basins[i] = k;
                }

                var chans = new List<Chan>();
                if (s.channels != null)
                    foreach (LandChannel c in s.channels)
                    {
                        if (c == null || c.points == null || c.points.Length < 2) continue;
                        var ch = new Chan { p = c.points, hw = new float[c.points.Length] };
                        ch.x0 = ch.z0 = float.MaxValue; ch.x1 = ch.z1 = float.MinValue;
                        ch.minHw = float.MaxValue;
                        for (int i = 0; i < c.points.Length; i++)
                        {
                            float h = c.halfWidths != null && c.halfWidths.Length > 0 ? c.halfWidths[Mathf.Min(i, c.halfWidths.Length - 1)] : 50f;
                            ch.hw[i] = Mathf.Max(2f, h);
                            ch.maxHw = Mathf.Max(ch.maxHw, ch.hw[i]);
                            ch.minHw = Mathf.Min(ch.minHw, ch.hw[i]);
                            ch.x0 = Mathf.Min(ch.x0, c.points[i].x); ch.x1 = Mathf.Max(ch.x1, c.points[i].x);
                            ch.z0 = Mathf.Min(ch.z0, c.points[i].y); ch.z1 = Mathf.Max(ch.z1, c.points[i].y);
                        }
                        float sumHw = 0f, sumL = 0f;
                        for (int i = 0; i + 1 < c.points.Length; i++)
                        {
                            float l = (c.points[i + 1] - c.points[i]).magnitude;
                            sumHw += 0.5f * (ch.hw[i] + ch.hw[i + 1]) * l; sumL += l;
                        }
                        ch.meanHw = sumL > 0f ? sumHw / sumL : ch.hw[0];
                        ch.flow = float.IsNaN(c.flow) ? 0f : c.flow;
                        if (ch.flow != 0f) _anyFlow = true;
                        IndexChan(ch);
                        chans.Add(ch);
                    }
                _chans = chans.ToArray();

                var seas = new List<Sea>();
                if (s.seas != null)
                    foreach (LandSea c in s.seas)
                    {
                        if (c == null) continue;
                        Vector2 n = MapDir(c.landDeg);
                        var sea = new Sea
                        {
                            o = c.origin, n = n, t = new Vector2(n.y, -n.x), spacing = Mathf.Max(1f, c.spacing),
                            off = c.offsets != null && c.offsets.Length > 0 ? c.offsets : new[] { 0f },
                        };
                        // the coast sampled twice per entry, and 1.5 km on beyond either end
                        int m = sea.off.Length;
                        float half = 0.5f * (m - 1) * sea.spacing + 1500f;
                        int k = Mathf.Max(2, Mathf.CeilToInt(2f * half / (0.5f * sea.spacing)));
                        var line = new Chan { p = new Vector2[k + 1], hw = new float[k + 1] };
                        line.x0 = line.z0 = float.MaxValue; line.x1 = line.z1 = float.MinValue;
                        for (int i = 0; i <= k; i++)
                        {
                            float b = -half + 2f * half * i / k, slope;
                            Vector2 q = sea.o + sea.t * b + sea.n * Coast(ref sea, b, out slope);
                            line.p[i] = q;
                            line.x0 = Mathf.Min(line.x0, q.x); line.x1 = Mathf.Max(line.x1, q.x);
                            line.z0 = Mathf.Min(line.z0, q.y); line.z1 = Mathf.Max(line.z1, q.y);
                        }
                        IndexChan(line);
                        sea.line = line;
                        seas.Add(sea);
                    }
                _seas = seas.ToArray();

                // the look: the colours (and vegetation rules) of a non-classic island of the land's kind
                var sp = new IslandSpec("Land", 0f, 0f, 200f, Mathf.Max(4f, s.hillHeight), 1f, 0f, s.seed);
                sp.kind = s.kind == IslandKind.Classic || s.kind == IslandKind.Stack ? IslandKind.Green : s.kind;
                sp.lookSeed = s.lookSeed;
                look = new Island { kind = sp.kind, radius = 200f, height = sp.height, shelf = 0f };
                SetupLook(ref look, sp, 0);
                // a narrow strip of sand or mud at the water, the land's own cover above it (a wide beach only on sandy land)
                if (look.kind != IslandKind.Sandy) look.sandTop = Mathf.Min(look.sandTop, 0.25f * s.bankHeight + 0.2f);
                else
                {
                    // sandy land: the dunes and the beach at the water, heath and scrub inland (a sandy island's patchy
                    // cover would leave miles of bare sand)
                    Color heath = new Color(0.36f, 0.42f, 0.22f);
                    look.veg = 1f;
                    look.vegPatch = 0.12f;
                    look.grassA = Color.Lerp(look.grassA, heath, 0.35f);
                    look.grassB = Color.Lerp(look.grassB, heath, 0.6f);
                    look.bare = Color.Lerp(look.bare, new Color(0.47f, 0.42f, 0.30f), 0.5f);
                }
            }

            static Vector2 MapDir(float deg)
            {
                float a = deg * Mathf.Deg2Rad;
                return new Vector2(Mathf.Sin(a), Mathf.Cos(a));
            }

            /// <summary>
            /// Metres of water: &gt; 0 how far inside the water (from the nearest shore, roughly), &lt; 0 how far inland.
            /// </summary>
            public float Water(float x, float z)
            {
                // the union of the shapes, blended where two meet (no creases in the hills behind)
                float best = -1e5f;
                for (int i = 0; i < _basins.Length; i++) best = SMax(best, BasinWater(ref _basins[i], x, z));
                for (int i = 0; i < _chans.Length; i++) best = SMax(best, ChanWater(_chans[i], x, z, best - Blend - 0.5f * Mathf.Max(0f, -best)));
                for (int i = 0; i < _seas.Length; i++) best = SMax(best, SeaWater(ref _seas[i], x, z));
                float sn = spec.shoreNoise;
                if (sn > 0f)
                {
                    float sc = Mathf.Max(10f, spec.shoreScale);
                    float u = x / sc + _ox, v = z / sc + _oz;
                    float n = 0.6f * ValueNoise(u, v, _ns + 11) + 0.4f * ValueNoise(u * 2.3f + 7.1f, v * 2.3f - 3.3f, _ns + 12);
                    best += 2f * sn * (n - 0.5f);
                }
                return best;
            }

            const float Blend = 40f;   // m over which two shapes' distances are blended

            /// <summary>
            /// A smooth maximum: max(a, b) where they differ by more than k, up to k / 4 more where they meet. k is Blend at the
            /// shore and grows inland (half the distance), so the ridge where two shapes' distances meet is rounded off too.
            /// </summary>
            static float SMax(float a, float b)
            {
                float m = Mathf.Max(a, b);
                float k = Blend + 0.5f * Mathf.Max(0f, -m);
                float h = Mathf.Max(k - Mathf.Abs(a - b), 0f) / k;
                return m + 0.25f * k * h * h;
            }

            static float BasinWater(ref Basin b, float x, float z)
            {
                float dx = x - b.cx, dz = z - b.cz;
                float raw2 = dx * dx + dz * dz;
                if (raw2 > b.far * b.far) return b.far - ChanMargin - Mathf.Sqrt(raw2);
                if (b.warp > 0f)
                {
                    float wx = dx / b.warpScale + b.nox, wz = dz / b.warpScale + b.noz;
                    float ox = ValueNoise(wx, wz, b.noiseSeed + 7) - 0.5f + 0.3f * (ValueNoise(wx * 2.1f + 3.1f, wz * 2.1f - 1.7f, b.noiseSeed + 9) - 0.5f);
                    float oz = ValueNoise(wx + 17.3f, wz - 9.1f, b.noiseSeed + 8) - 0.5f + 0.3f * (ValueNoise(wx * 2.1f - 7.9f, wz * 2.1f + 4.4f, b.noiseSeed + 10) - 0.5f);
                    dx += 2f * b.warp * ox;
                    dz += 2f * b.warp * oz;
                }
                float along = (dx * b.ux + dz * b.uz) / b.stretch;
                float across = dx * b.uz - dz * b.ux;
                float d = Mathf.Sqrt(along * along + across * across);
                float ang = Mathf.Atan2(along, across);
                float r = b.radius * (1f + b.a2 * Mathf.Sin(2f * ang + b.p2) + b.a3 * Mathf.Sin(3f * ang + b.p3)
                    + b.a5 * Mathf.Sin(5f * ang + b.p5) + b.a7 * Mathf.Sin(7f * ang + b.p7));
                r = Mathf.Max(r, 0.1f * b.radius);
                // r - d is in the squeezed frame (along the axis divided by stretch): back to metres in the point's direction,
                // or the land beyond a long basin's ends would sit as if right at its shore (valleys of low hills)
                float k = d > 1e-3f ? Mathf.Sqrt((along * b.stretch) * (along * b.stretch) + across * across) / d : 1f;
                return (r - d) * k;
            }

            static float ChanWater(Chan c, float x, float z, float best)
            {
                // the whole channel's box: far off, the distance to it is enough
                float bx = Mathf.Max(0f, Mathf.Max(c.x0 - x, x - c.x1)), bz = Mathf.Max(0f, Mathf.Max(c.z0 - z, z - c.z1));
                float boxD = Mathf.Sqrt(bx * bx + bz * bz);
                if (c.maxHw - boxD <= best) return best;
                int gi = Mathf.FloorToInt((x - c.gx0) / ChanCell), gj = Mathf.FloorToInt((z - c.gz0) / ChanCell);
                if (gi < 0 || gj < 0 || gi >= c.gw || gj >= c.gh) return c.maxHw - boxD;     // far off: the box is enough
                int[] cand = c.cand[gj * c.gw + gi];
                float w = -1e5f;
                Vector2 p = new Vector2(x, z);
                for (int ci = 0; ci < cand.Length; ci++)
                {
                    int i = cand[ci];
                    Vector2 a = c.p[i], b = c.p[i + 1];
                    float hwMax = Mathf.Max(c.hw[i], c.hw[i + 1]);
                    // a lower bound of the distance (to the segment's box) first: most segments are skipped here
                    float sx = Mathf.Max(0f, Mathf.Max(Mathf.Min(a.x, b.x) - x, x - Mathf.Max(a.x, b.x)));
                    float sz = Mathf.Max(0f, Mathf.Max(Mathf.Min(a.y, b.y) - z, z - Mathf.Max(a.y, b.y)));
                    if (hwMax - Mathf.Max(sx, sz) <= w) continue;
                    Vector2 ab = b - a;
                    float l2 = ab.sqrMagnitude;
                    float t = l2 < 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, ab) / l2);
                    float d = (p - (a + t * ab)).magnitude;
                    float hw = c.hw[i] + (c.hw[i + 1] - c.hw[i]) * t;
                    if (hw - d > w) w = hw - d;
                }
                return w;
            }

            /// <summary>Where the coast is (m towards the land from the origin) at b m along it, and its slope there.</summary>
            static float Coast(ref Sea s, float b, out float slope)
            {
                int n = s.off.Length;
                float f = b / s.spacing + 0.5f * (n - 1);
                slope = 0f;
                if (n == 1 || f <= 0f) return s.off[0];
                if (f >= n - 1) return s.off[n - 1];
                int k = Mathf.FloorToInt(f);
                float u = f - k;
                // smooth between entries (cubic Hermite with central slopes), so the coast has no corners
                float p0 = s.off[Mathf.Max(0, k - 1)], p1 = s.off[k], p2 = s.off[k + 1], p3 = s.off[Mathf.Min(n - 1, k + 2)];
                float m1 = 0.5f * (p2 - p0), m2 = 0.5f * (p3 - p1);
                float u2 = u * u, u3 = u2 * u;
                slope = ((6f * u2 - 6f * u) * p1 + (3f * u2 - 4f * u + 1f) * m1 + (-6f * u2 + 6f * u) * p2 + (3f * u2 - 2f * u) * m2) / s.spacing;
                return (2f * u3 - 3f * u2 + 1f) * p1 + (u3 - 2f * u2 + u) * m1 + (-2f * u3 + 3f * u2) * p2 + (u3 - u2) * m2;
            }

            static float SeaWater(ref Sea s, float x, float z)
            {
                Vector2 q = new Vector2(x, z) - s.o;
                float a = Vector2.Dot(q, s.n), b = Vector2.Dot(q, s.t), slope;
                float side = Coast(ref s, b, out slope) - a;            // > 0: on the sea's side
                float d = -ChanWater(s.line, x, z, -1e5f);               // the distance to the coastline
                return side >= 0f ? d : -d;
            }

            /// <summary>0 bank or beach .. 1 cliff, varying along the shore in stretches.</summary>
            public float Cliff(float x, float z)
            {
                if (spec.cliff <= 0f) return 0f;
                float n = ValueNoise(x / 160f + _oz, z / 160f + _ox, _ns + 21);
                return S(0.3f, 0.7f, spec.cliff + 0.6f * (n - 0.5f));
            }

            public float Height(float x, float z, float seabed)
            {
                return HeightW(x, z, seabed, Water(x, z));
            }

            public float HeightW(float x, float z, float seabed, float w)
            {
                LandSpec s = spec;
                float c = Cliff(x, z);
                if (w >= 0f)
                {
                    float n1 = ValueNoise(x / 140f + _ox, z / 140f + _oz, _ns + 3);
                    float sw = Mathf.Max(2f, s.shelf * (0.5f + n1)) * (1f - 0.65f * c);
                    float u = w / sw;
                    if (u >= 1f) return -seabed;
                    float sm = u * u * (3f - 2f * u), rise = u * (2f - u);
                    return -seabed * (sm + (rise - sm) * c);
                }
                float e = -w;
                // the bank: higher and lower along the shore (0.4-1.6 x), so it is not one even step
                float nb = ValueNoise(x / 90f + _oz, z / 90f - _ox, _ns + 5);
                float bankH = s.bankHeight * (0.4f + 1.2f * nb);
                float beach = bankH * S(0f, Mathf.Max(1f, s.bankWidth * (0.7f + 0.6f * nb)), e);
                float h = beach;
                if (c > 0f)
                {
                    // a cliff higher and lower along the shore (0.3-1.4 x, in stretches of 100 m or so), its top edge nearer
                    // and further, and a rough, broken face (no even wall)
                    float nh = 0.65f * ValueNoise(x / 110f - _ox, z / 110f + _oz, _ns + 23) + 0.35f * ValueNoise(x / 37f + 3.1f, z / 37f - 1.7f, _ns + 24);
                    float cw = Mathf.Max(0.5f, s.cliffWidth * (0.6f + 0.9f * nh));
                    float rise = Rise(e / cw);
                    float face = rise * (1f - rise) * 4f;      // 1 halfway up the face, 0 at its foot and top
                    float jag = ValueNoise(x / 9f + _oz, z / 9f - _ox, _ns + 25) - 0.5f;
                    float ch = s.cliffHeight * (0.3f + 1.1f * nh);
                    h += (ch * rise + 0.35f * ch * jag * face - beach) * c;
                }
                if (s.hillHeight > 0f)
                {
                    float hs = Mathf.Max(20f, s.hillScale);
                    float u = x / hs + _ox, v = z / hs + _oz;
                    float n = 0.6f * ValueNoise(u, v, _ns + 31) + 0.4f * ValueNoise(u * 2.1f - 4.7f, v * 2.1f + 8.3f, _ns + 32);
                    // the hills start behind the bank (or the cliff top) and reach their full height within half a hill
                    float start = Mathf.Max(0.5f * s.bankWidth, c * s.cliffWidth);
                    h += s.hillHeight * 1.4f * n * n * S(start, start + s.bankWidth + 0.5f * hs, e);
                }
                if (s.mountainHeight > 0f)
                {
                    float md = Mathf.Clamp(s.mountainDistance, 100f, 1400f);   // (under ChanMargin: the far shortcuts stay exact enough)
                    float u = x / 650f + _oz, v = z / 650f + _ox;
                    float rn = 1f - Mathf.Abs(2f * ValueNoise(u, v, _ns + 41) - 1f);
                    float rn2 = ValueNoise(u * 2.7f + 1.9f, v * 2.7f - 6.2f, _ns + 42);
                    h += s.mountainHeight * (0.7f * rn * rn + 0.3f * rn2) * S(0.35f * md, md, e);
                }
                return h;
            }
        }

        // ------------------------------------------------------------------ build

        const float LandTile = 200f;

        struct LandTileInfo { public int i, j; public float near; public float cell; public bool collider; }

        void BuildLand()
        {
            if (_land == null) return;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            int objectsBefore = _objects.Count;
            LandSpec s = _land.spec;
            float ext = Mathf.Clamp(s.extent, 300f, 4000f);
            int n = Mathf.CeilToInt(2f * ext / LandTile);
            Vector2 origin = s.centre - new Vector2(0.5f * n * LandTile, 0.5f * n * LandTile);
            const int probes = 5;
            float pstep = LandTile / (probes - 1);
            float slack = 0.75f * pstep;            // a probe misses the shore by at most about this
            var tiles = new List<LandTileInfo>();
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                {
                    float near = float.MaxValue, minW = float.MaxValue;
                    for (int a = 0; a < probes; a++)
                        for (int b = 0; b < probes; b++)
                        {
                            float w = _land.Water(origin.x + i * LandTile + a * pstep, origin.y + j * LandTile + b * pstep);
                            near = Mathf.Min(near, Mathf.Abs(w));
                            minW = Mathf.Min(minW, w);
                        }
                    if (minW > _land.shelfMax + slack + 20f) continue;          // all deep water: nothing to draw
                    near = Mathf.Max(0f, near - slack);
                    float cell = near < 90f ? 2.5f : near < 350f ? 5f : near < 900f ? 10f : 20f;
                    tiles.Add(new LandTileInfo { i = i, j = j, near = near, cell = cell, collider = near < 260f });
                }
            // nearest the water first (they get the trees first)
            tiles.Sort((x, y) => x.near.CompareTo(y.near));
            int treesLeft = s.trees ? Mathf.Max(0, maxLandTrees) : 0;
            _landBushesLeft = s.trees ? Mathf.Max(0, maxLandBushes) : 0;
            _landReedsLeft = s.trees && (s.seas == null || s.seas.Length == 0) ? Mathf.Max(0, maxLandReeds) : 0;
            int bushes0 = _landBushesLeft, reeds0 = _landReedsLeft;
            foreach (LandTileInfo t in tiles)
                BuildLandTile(t, origin + new Vector2(t.i * LandTile, t.j * LandTile), ref treesLeft);
            Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture, "SailSim: land built: {0} tiles, {1} trees, {4} bushes, {5} reed clumps, {2} objects in {3:0} ms",
                tiles.Count, (s.trees ? Mathf.Max(0, maxLandTrees) : 0) - treesLeft, _objects.Count - objectsBefore, watch.Elapsed.TotalMilliseconds,
                bushes0 - _landBushesLeft, reeds0 - _landReedsLeft));
        }

        void BuildLandTile(LandTileInfo t, Vector2 o, ref int treesLeft)
        {
            GameObject go = new GameObject("Land_" + t.i + "_" + t.j);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(o.x, 0f, o.y);
            _objects.Add(go);

            Mesh vis = BuildLandMesh("LandMesh_" + t.i + "_" + t.j, o, t.cell, true, -_seabed + 0.05f);
            if (vis == null)
            {
                Destroy(go);
                _objects.Remove(go);
                return;
            }
            _meshes.Add(vis);
            go.AddComponent<MeshFilter>().sharedMesh = vis;
            MeshRenderer mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _mat;
            SetupRenderer(mr);

            if (t.collider)
            {
                Mesh col = BuildLandMesh("LandCollider_" + t.i + "_" + t.j, o, 4f, false, Mathf.Max(-8f, -_seabed + 0.05f));
                if (col != null)
                {
                    _meshes.Add(col);
                    MeshCollider mc = go.AddComponent<MeshCollider>();
                    mc.convex = false;
                    mc.sharedMesh = col;
                }
            }
            if (decorations && (treesLeft > 0 || _landBushesLeft > 0) && t.near < 1200f) BuildLandTrees(t, o, go.transform, ref treesLeft);
        }

        /// <summary>
        /// One tile's grid mesh (local to the tile's corner o), heights from the land alone. Quads all at or below skipBelow
        /// are left out. The visual mesh gets normals from a ring of samples beyond the tile (so neighbours match) and a
        /// skirt hanging down from its edges, hiding the cracks against a neighbour of another cell size.
        /// </summary>
        Mesh BuildLandMesh(string meshName, Vector2 o, float cell, bool visual, float skipBelow)
        {
            int cells = Mathf.Max(2, Mathf.RoundToInt(LandTile / cell));
            cell = LandTile / cells;
            int nv = cells + 1, nr = nv + 2;           // with the ring
            float[] hr = new float[nr * nr];
            float hMax = float.MinValue;
            for (int i = 0; i < nr; i++)
                for (int j = 0; j < nr; j++)
                {
                    float h = LandHeight(o.x + (i - 1) * cell, o.y + (j - 1) * cell);
                    hr[i * nr + j] = h;
                    if (i > 0 && j > 0 && i <= nv && j <= nv) hMax = Mathf.Max(hMax, h);
                }
            if (hMax <= skipBelow) return null;

            var verts = new List<Vector3>(nv * nv);
            var norms = visual ? new List<Vector3>(nv * nv) : null;
            var cols = visual ? new List<Color>(nv * nv) : null;
            var rock = visual ? new List<Vector4>(nv * nv) : null;
            for (int i = 0; i < nv; i++)
                for (int j = 0; j < nv; j++)
                {
                    float h = hr[(i + 1) * nr + j + 1];
                    verts.Add(new Vector3(i * cell, h, j * cell));
                    if (!visual) continue;
                    float dhdx = (hr[(i + 2) * nr + j + 1] - hr[i * nr + j + 1]) / (2f * cell);
                    float dhdz = (hr[(i + 1) * nr + j + 2] - hr[(i + 1) * nr + j]) / (2f * cell);
                    Vector3 nn = new Vector3(-dhdx, 1f, -dhdz).normalized;
                    norms.Add(nn);
                    Color rc;
                    cols.Add(LookColor(ref _land.look, h, nn.y, o.x + i * cell, o.y + j * cell, out rc));
                    rock.Add(new Vector4(rc.r, rc.g, rc.b, 1f));
                }

            var tris = new List<int>(cells * cells * 6);
            for (int i = 0; i < cells; i++)
                for (int j = 0; j < cells; j++)
                {
                    int a = i * nv + j, b = a + 1, c = a + nv, d = c + 1;
                    if (verts[a].y <= skipBelow && verts[b].y <= skipBelow && verts[c].y <= skipBelow && verts[d].y <= skipBelow) continue;
                    tris.Add(a); tris.Add(b); tris.Add(c);
                    tris.Add(b); tris.Add(d); tris.Add(c);
                }
            if (tris.Count == 0) return null;

            if (visual)
            {
                // skirts: each edge's vertices again, lower by a little more than a coarse cell's error, two-sided
                float drop = 1.5f + 0.6f * cell;
                int[][] edges = new int[4][];
                edges[0] = new int[nv]; edges[1] = new int[nv]; edges[2] = new int[nv]; edges[3] = new int[nv];
                for (int k = 0; k < nv; k++)
                {
                    edges[0][k] = 0 * nv + k;              // west
                    edges[1][k] = (nv - 1) * nv + k;       // east
                    edges[2][k] = k * nv + 0;              // south
                    edges[3][k] = k * nv + (nv - 1);       // north
                }
                foreach (int[] e in edges)
                {
                    int baseIdx = verts.Count;
                    for (int k = 0; k < nv; k++)
                    {
                        Vector3 v = verts[e[k]];
                        verts.Add(new Vector3(v.x, v.y - drop, v.z));
                        norms.Add(norms[e[k]]);
                        cols.Add(cols[e[k]]);
                        rock.Add(rock[e[k]]);
                    }
                    for (int k = 0; k < nv - 1; k++)
                    {
                        int t0 = e[k], t1 = e[k + 1], b0 = baseIdx + k, b1 = baseIdx + k + 1;
                        if (verts[t0].y <= skipBelow && verts[t1].y <= skipBelow) continue;
                        tris.Add(t0); tris.Add(b0); tris.Add(t1);
                        tris.Add(t1); tris.Add(b0); tris.Add(b1);
                        tris.Add(t0); tris.Add(t1); tris.Add(b0);
                        tris.Add(t1); tris.Add(b1); tris.Add(b0);
                    }
                }
            }

            Mesh m = new Mesh();
            m.name = meshName;
            if (verts.Count > 65000) m.indexFormat = IndexFormat.UInt32;
            m.SetVertices(verts);
            if (visual)
            {
                m.SetNormals(norms);
                m.SetColors(cols);
                m.SetUVs(1, rock);
            }
            m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>Trees in clumps on the vegetated, gentle ground of a tile, never at the water (the land mask stays the shore).</summary>
        void BuildLandTrees(LandTileInfo t, Vector2 o, Transform parent, ref int treesLeft)
        {
            LandSpec s = _land.spec;
            Island L = _land.look;
            float density = Mathf.Clamp(s.treeDensity, 0f, 2f) * Mathf.Max(0.15f, L.treeDensity);
            // dense near the water, thinner far off (it is fog there anyway)
            float k = t.near < 150f ? 1f : t.near < 500f ? 0.5f : 0.15f;
            int want = Mathf.Min(Mathf.RoundToInt(LandTile * LandTile * 0.0022f * density * k), treesLeft);
            if (want <= 0 && (_landBushesLeft <= 0 || t.near >= 400f)) return;
            SmallRng rng = new SmallRng(MixSeed(s.seed + 31 * t.i, 8000 + 977 * t.j));
            PropBuilder pb = new PropBuilder();
            Color trunkCol = new Color(0.33f, 0.26f, 0.19f);
            int placed = 0;
            for (int clump = 0; clump < want * 2 && placed < want; clump++)
            {
                Vector2 c0 = o + new Vector2(rng.Next01() * LandTile, rng.Next01() * LandTile);
                int n = 3 + (int)(rng.Next01() * 7f);
                float spread = rng.Range(4f, 12f);
                for (int q = 0; q < n && placed < want; q++)
                {
                    float a = rng.Next01() * Mathf.PI * 2f, rr = spread * Mathf.Sqrt(rng.Next01());
                    Vector2 p = new Vector2(c0.x + Mathf.Cos(a) * rr, c0.y + Mathf.Sin(a) * rr);
                    float scale = rng.Range(0.75f, 1.3f), shade = rng.Range(0.85f, 1.12f), pick = rng.Next01();
                    if (p.x < o.x || p.y < o.y || p.x >= o.x + LandTile || p.y >= o.y + LandTile) continue;
                    float w = _land.Water(p.x, p.y);
                    if (w > -6f) continue;
                    float h = Height(p.x, p.y);
                    if (h < Mathf.Max(2f, L.sandTop + 1.2f)) continue;
                    if (TreeBlocked(p.x, p.y)) continue;
                    float sx = Height(p.x + 1.5f, p.y) - h, sz = Height(p.x, p.y + 1.5f) - h;
                    if (Mathf.Abs(sx) > 0.9f || Mathf.Abs(sz) > 0.9f) continue;
                    if (VegCover(ref L, h, 1f - 1f / Mathf.Sqrt(1f + (sx * sx + sz * sz) / 2.25f), p.x, p.y) < 0.5f) continue;
                    Vector3 b = new Vector3(p.x - o.x, h - 0.3f, p.y - o.y);
                    bool conifer = L.kind == IslandKind.Rocky || h > 25f || pick < 0.45f;
                    if (conifer)
                    {
                        Color g = Scale(L.treeA, shade);
                        pb.AddCylinder(b, 0.3f * scale, 1.8f * scale, 5, trunkCol);
                        pb.AddCone(b + new Vector3(0f, 1.2f * scale, 0f), 2.2f * scale, 4.2f * scale, 7, g);
                        pb.AddCone(b + new Vector3(0f, 3.6f * scale, 0f), 1.5f * scale, 3.4f * scale, 7, g);
                    }
                    else
                    {
                        Color g = Scale(L.treeB, shade);
                        float th = 5.5f * scale;
                        pb.AddCylinder(b, 0.22f * scale, th, 5, trunkCol);
                        pb.AddCone(b + new Vector3(0f, th - 0.4f, 0f), 2.8f * scale, 1.4f * scale, 7, g);
                        pb.AddCone(b + new Vector3(0f, th - 1.6f, 0f), 2.4f * scale, 1.4f * scale, 7, g);
                    }
                    placed++;
                }
            }
            treesLeft -= placed;
            BuildLandBushes(t, o, pb);
            if (pb.v.Count == 0) return;
            Mesh m = new Mesh();
            m.name = "LandTrees_" + t.i + "_" + t.j;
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
            GameObject tg = new GameObject("LandTrees");
            tg.transform.SetParent(parent, false);
            _objects.Add(tg);
            tg.AddComponent<MeshFilter>().sharedMesh = m;
            MeshRenderer mr = tg.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _mat;
            SetupRenderer(mr);
        }
    
        /// <summary>
        /// Bushes on a land tile (thick along the shore, in patches further in) and reeds along lake and river banks,
        /// into the tile's tree mesh. From streams of their own, so the trees are those they always were.
        /// </summary>
        void BuildLandBushes(LandTileInfo t, Vector2 o, PropBuilder pb)
        {
            if (t.near >= 400f) return;
            LandSpec s = _land.spec;
            Island L = _land.look;
            float vegK = Mathf.Clamp01(L.veg) * Mathf.Clamp(s.treeDensity, 0.3f, 1.5f);
            if (L.kind == IslandKind.Sandy) vegK *= 0.7f;           // dune scrub, sparser
            float k = t.near < 150f ? 1f : 0.5f;
            int want = Mathf.Min(Mathf.RoundToInt(LandTile * LandTile * 0.004f * vegK * k), _landBushesLeft);
            SmallRng rng = new SmallRng(MixSeed(s.seed + 53 * t.i, 12000 + 811 * t.j));
            int placed = 0;
            for (int attempt = 0; attempt < want * 3 && placed < want; attempt++)
            {
                Vector2 p = o + new Vector2(rng.Next01() * LandTile, rng.Next01() * LandTile);
                float keep = rng.Next01(), size = rng.Range(0.6f, 1.5f), tall = rng.Range(0.7f, 1.2f), pick = rng.Next01();
                float w = _land.Water(p.x, p.y);
                if (w > -3f) continue;
                // the bank is thick with them; further in, patches (and hedge lines where the noise ridges)
                float inland = Mathf.Clamp01((-w - 10f) / 110f);
                float patch = Mathf.PerlinNoise(p.x * 0.012f + 31.7f, p.y * 0.012f + 7.3f);
                float ridge = 1f - Mathf.Abs(Mathf.PerlinNoise(p.x * 0.006f + 3.1f, p.y * 0.006f + 91.4f) - 0.5f) * 2f;
                float chance = Mathf.Lerp(0.95f, 0.15f, inland) + 0.5f * Mathf.Max(0f, patch - 0.55f) + (ridge > 0.93f ? 0.7f : 0f);
                if (keep > chance) continue;
                if (TreeBlocked(p.x, p.y)) continue;
                float h = Height(p.x, p.y);
                if (h < Mathf.Max(0.8f, L.sandTop + 0.4f)) continue;
                float sx = Height(p.x + 1.5f, p.y) - h, sz = Height(p.x, p.y + 1.5f) - h;
                if (Mathf.Abs(sx) > 1.1f || Mathf.Abs(sz) > 1.1f) continue;
                if (VegCover(ref L, h, 1f - 1f / Mathf.Sqrt(1f + (sx * sx + sz * sz) / 2.25f), p.x, p.y) < 0.35f) continue;
                Color c = pick < 0.45f ? Color.Lerp(L.treeB, L.grassB, 0.35f) : pick < 0.8f ? Color.Lerp(L.treeA, L.treeB, 0.5f)
                        : Color.Lerp(L.grassB, new Color(0.42f, 0.38f, 0.2f), 0.45f);      // some dry, brownish scrub
                c.a = 1f;
                pb.AddBush(new Vector3(p.x - o.x, h - 0.1f, p.y - o.y), size, size * tall * 1.3f, ref rng, c);
                placed++;
            }
            _landBushesLeft -= placed;

            // reeds: calm, low banks of lakes and rivers (not on rock), standing in the shallows and on the wet edge
            if (_landReedsLeft <= 0 || t.near > 60f || L.kind == IslandKind.Rocky) return;
            int reeds = Mathf.Min(Mathf.RoundToInt(70f * Mathf.Clamp01(L.veg + 0.3f)), _landReedsLeft), made = 0;
            Color reedCol = Color.Lerp(new Color(0.36f, 0.42f, 0.18f), L.grassB, 0.3f), reedTip = new Color(0.62f, 0.55f, 0.32f);
            for (int attempt = 0; attempt < 900 && made < reeds; attempt++)
            {
                Vector2 c0 = o + new Vector2(rng.Next01() * LandTile, rng.Next01() * LandTile);
                float w = _land.Water(c0.x, c0.y);
                if (w < -5f || w > 6f) continue;
                float h = Height(c0.x, c0.y);
                if (h < -0.7f || h > 0.5f) continue;
                if (Mathf.PerlinNoise(c0.x * 0.03f + 5.5f, c0.y * 0.03f + 2.2f) < 0.45f) continue;   // in stretches, not everywhere
                float sx = Height(c0.x + 2f, c0.y) - h, sz = Height(c0.x, c0.y + 2f) - h;
                if (sx * sx + sz * sz > 0.8f) continue;                                               // only low, gentle banks
                pb.AddReeds(new Vector3(c0.x - o.x, Mathf.Max(h, -0.25f), c0.y - o.y), rng.Range(1.2f, 2.8f), ref rng, reedCol, reedTip);
                made++;
            }
            _landReedsLeft -= made;
        }

        // ------------------------------------------------------------------ the river's current

        /// <summary>The river current at a point (m/s, x and z), zero without a flowing channel (see <see cref="LandChannel.flow"/>).</summary>
        public Vector2 GetRiverCurrent(float x, float z)
        {
            return _flow != null ? _flow.CurrentAt(new Vector2(x, z)) : Vector2.zero;
        }

        RiverFlow _flow;

        void SetupRiverFlow()
        {
            var env = EnvironmentManager.Instance;
            if (_flow != null && env != null) env.RemoveCurrent(_flow);
            _flow = null;
            if (_land == null || !_land.HasFlow) return;
            _flow = new RiverFlow(_land, Height, _seabed);
            if (env != null) env.AddCurrent(_flow);
        }

        void RemoveRiverFlow()
        {
            if (_flow != null && EnvironmentManager.Instance != null) EnvironmentManager.Instance.RemoveCurrent(_flow);
            _flow = null;
        }

        /// <summary>
        /// The current of the land's channels as moving water (an <see cref="ISurfaceCurrent"/>): the channel's flow
        /// (<see cref="LandRt.ChanFlow"/>), slackened in the shallows and in the lee of whatever stands in the river
        /// (islands, groynes, sandbars: the terrain up-stream is looked at). It is worked out once per 4 m cell, on
        /// demand, and kept (boats sample it at every hull point every step), and read between the cells.
        /// </summary>
        sealed class RiverFlow : ISurfaceCurrent
        {
            const float Cell = 4f;
            const int Chunk = 16;                                    // cells per side of a cached chunk
            static readonly float[] Lee = { 6f, 14f, 26f, 42f, 64f, 90f };   // m up-stream looked at for the lee

            readonly LandRt _land;
            readonly System.Func<float, float, float> _height;
            readonly float _seabed;
            readonly Dictionary<long, Vector2[]> _chunks = new Dictionary<long, Vector2[]>();

            internal RiverFlow(LandRt land, System.Func<float, float, float> height, float seabed)
            {
                _land = land;
                _height = height;
                _seabed = seabed;
            }

            /// <summary>The current at a point, read between the cached cells (m/s, x and z).</summary>
            public Vector2 CurrentAt(Vector2 p)
            {
                float fx = p.x / Cell - 0.5f, fz = p.y / Cell - 0.5f;
                int i = Mathf.FloorToInt(fx), j = Mathf.FloorToInt(fz);
                float u = fx - i, v = fz - j;
                Vector2 a = CellAt(i, j), b = CellAt(i + 1, j), c = CellAt(i, j + 1), d = CellAt(i + 1, j + 1);
                return Vector2.Lerp(Vector2.Lerp(a, b, u), Vector2.Lerp(c, d, u), v);
            }

            Vector2 CellAt(int i, int j)
            {
                int ci = i >= 0 ? i / Chunk : (i + 1) / Chunk - 1, cj = j >= 0 ? j / Chunk : (j + 1) / Chunk - 1;
                long key = ((long)ci << 32) ^ (uint)cj;
                Vector2[] chunk;
                if (!_chunks.TryGetValue(key, out chunk))
                {
                    chunk = new Vector2[Chunk * Chunk];
                    for (int y = 0; y < Chunk; y++)
                        for (int x = 0; x < Chunk; x++)
                            chunk[y * Chunk + x] = Exact(((ci * Chunk + x) + 0.5f) * Cell, ((cj * Chunk + y) + 0.5f) * Cell);
                    _chunks[key] = chunk;
                }
                return chunk[(j - cj * Chunk) * Chunk + (i - ci * Chunk)];
            }

            /// <summary>The current at a point, worked out afresh.</summary>
            public Vector2 Exact(float x, float z)
            {
                Vector2 f = _land.ChanFlow(x, z);
                float speed = f.magnitude;
                if (speed < 1e-4f) return Vector2.zero;
                // the shallows: slower over the shelf, none on the land
                float depth = -_height(x, z);
                if (depth <= 0f) return Vector2.zero;
                float k = S(0f, Mathf.Max(2f, 0.6f * _seabed), depth);
                // the lee: anything up-stream that stands near or above the water shelters the water behind it (most
                // right behind it, less further off)
                Vector2 up = -f / speed;
                for (int n = 0; n < Lee.Length && k > 0.02f; n++)
                {
                    float d = Lee[n];
                    float h = _height(x + up.x * d, z + up.y * d);
                    if (h > -1f)
                    {
                        float shelter = Mathf.Lerp(0.85f, 0.25f, d / Lee[Lee.Length - 1]) * S(-1f, 0f, h);
                        k = Mathf.Min(k, 1f - shelter);
                    }
                }
                return f * k;
            }
        }
    }
}
