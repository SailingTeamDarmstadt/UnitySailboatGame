using System.Collections.Generic;
using UnityEngine;

namespace SailSim
{
    /// <summary>
    /// The picture atlas of all plants, drawn once in code: leaf clumps, twigs, needles, reeds, bark, and whole trees for
    /// the far ones. 4 x 4 cells. Channels: r brightness, g leaf (1, takes the plant's tint) or bark (0), b warmth of the
    /// bark, a cutout. The mipmaps keep each cell's coverage, so crowns do not thin out with distance.
    /// </summary>
    static class FoliageAtlas
    {
        public const int Grid = 4, CellPx = 256, Size = Grid * CellPx;

        // cells
        public const int LeavesA = 0, LeavesB = 1, BirchTwigs = 2, BushLeaves = 3, SpruceA = 4, SpruceB = 5, PineTuft = 6, Reeds = 7,
                         Bark = 8, BirchBark = 9, PineBark = 10, FarFirst = 12;      // 12-15: the four species from far

        static readonly int IdTex = Shader.PropertyToID("_SailSimFoliageTex");
        static Texture2D s_tex;

        /// <summary>Atlas coordinates of (u, v) in a cell, held off its edge.</summary>
        public static Vector2 Uv(int cell, float u, float v)
        {
            const float pad = 3f / CellPx;
            return new Vector2((cell % Grid + Mathf.Lerp(pad, 1f - pad, u)) / Grid, (cell / Grid + Mathf.Lerp(pad, 1f - pad, v)) / Grid);
        }

        public static void Ensure()
        {
            if (s_tex == null)
            {
                var a = new Painter();
                a.Leaves(LeavesA, 11, 190, 13f, 3.6f);
                a.Leaves(LeavesB, 12, 210, 12f, 3.6f);
                a.Birch(BirchTwigs, 13);
                a.Leaves(BushLeaves, 14, 230, 11.5f, 2.9f);
                a.Spruce(SpruceA, 15);
                a.Spruce(SpruceB, 16);
                a.Pine(PineTuft, 17);
                a.ReedClump(Reeds, 18);
                a.BarkCell(Bark, 19, 0.42f, 0.45f, false);
                a.BarkCell(BirchBark, 20, 1.05f, 0f, true);
                a.BarkCell(PineBark, 21, 0.72f, 1f, false);
                for (int s = 0; s < TreeModels.Species; s++) a.Far(FarFirst + s, TreeModels.Bare(s), TreeModels.FarWidth(s));
                s_tex = a.Finish();
            }
            Shader.SetGlobalTexture(IdTex, s_tex);
        }

        sealed class Painter
        {
            readonly float[] _r = new float[Size * Size], _g = new float[Size * Size], _b = new float[Size * Size], _a = new float[Size * Size];
            int _x0, _y0;       // the cell being painted

            void Cell(int c) { _x0 = c % Grid * CellPx; _y0 = c / Grid * CellPx; }

            void Put(int x, int y, float r, float g, float b, float a)
            {
                if (a <= 0f || x < 3 || y < 3 || x >= CellPx - 3 || y >= CellPx - 3) return;
                int i = (_y0 + y) * Size + _x0 + x;
                a = Mathf.Min(1f, a);
                float ka = a + _a[i] * (1f - a), k = a / ka;
                _r[i] = Mathf.Lerp(_r[i], r, k); _g[i] = Mathf.Lerp(_g[i], g, k); _b[i] = Mathf.Lerp(_b[i], b, k);
                _a[i] = ka;
            }

            /// <summary>A leaf (pointed oval) or, with taper 0, a stroke, from p along dir.</summary>
            void Leaf(Vector2 p, float ang, float len, float wid, float lum, float g, float b, bool leaf)
            {
                Vector2 d = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)), q = p + d * len;
                float m = wid + 1.5f;
                int x0 = Mathf.FloorToInt(Mathf.Min(p.x, q.x) - m), x1 = Mathf.CeilToInt(Mathf.Max(p.x, q.x) + m);
                int y0 = Mathf.FloorToInt(Mathf.Min(p.y, q.y) - m), y1 = Mathf.CeilToInt(Mathf.Max(p.y, q.y) + m);
                for (int y = y0; y <= y1; y++)
                    for (int x = x0; x <= x1; x++)
                    {
                        float dx = x - p.x, dy = y - p.y;
                        float s = (dx * d.x + dy * d.y) / len, t = dy * d.x - dx * d.y;
                        if (s < 0f || s > 1f) continue;
                        float w = leaf ? wid * Mathf.Sqrt(Mathf.Max(0f, 4f * s * (1f - s))) * (1.15f - 0.4f * s) : wid * (1f - 0.55f * s);
                        float a = w - Mathf.Abs(t) + 0.5f;
                        if (a <= 0f) continue;
                        // one half lighter than the other, a dark midrib
                        float l = leaf ? lum * (t > 0f ? 1.07f : 0.93f) * (Mathf.Abs(t) < 0.6f ? 0.88f : 1f) : lum;
                        Put(x, y, l, g, b, a);
                    }
            }

            /// <summary>
            /// A clump of leaves: small sprays (a twig end with five to seven leaves) scattered over a ragged disc, pointing
            /// more or less outwards, the back ones darker.
            /// </summary>
            public void Leaves(int cell, uint seed, int sprays, float len, float wid)
            {
                Cell(cell);
                SmallRng rng = new SmallRng(seed);
                Vector2 mid = new Vector2(CellPx * 0.5f, CellPx * 0.5f);
                float w1 = rng.Next01() * 6.28f, w2 = rng.Next01() * 6.28f;
                for (int k = 0; k < 7; k++) Leaf(mid, k * 0.9f + rng.Next01(), CellPx * rng.Range(0.3f, 0.42f), 1.6f, 0.3f, 0f, 0.6f, false);
                for (int k = 0; k < sprays; k++)
                {
                    float f = k / (float)sprays, a = k * 2.39996f + rng.Range(-0.5f, 0.5f);
                    float rim = CellPx * 0.43f * (0.86f + 0.09f * Mathf.Sin(3f * a + w1) + 0.09f * Mathf.Sin(5f * a + w2));
                    Vector2 p = mid + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * rim * Mathf.Sqrt(rng.Next01()) * (1f - 0.2f * f);
                    float dir = a + rng.Range(-1.3f, 1.3f), lum = Mathf.Lerp(0.34f, 0.66f, f) * rng.Range(0.85f, 1.15f);
                    Vector2 d = new Vector2(Mathf.Cos(dir), Mathf.Sin(dir));
                    int n = 5 + (int)(rng.Next01() * 2.99f);
                    for (int q = 0; q < n; q++)
                    {
                        float side = q == n - 1 ? 0f : q % 2 == 0 ? 1f : -1f;
                        Leaf(p + d * (q * len * 0.38f - len), dir + side * rng.Range(0.5f, 1.2f), len * rng.Range(0.75f, 1.15f), wid * rng.Range(0.8f, 1.1f), lum * rng.Range(0.8f, 1.22f), 1f, 0f, true);
                    }
                }
            }

            /// <summary>Birch: long thin twigs hanging down with small leaves.</summary>
            public void Birch(int cell, uint seed)
            {
                Cell(cell);
                SmallRng rng = new SmallRng(seed);
                for (int k = 0; k < 26; k++)
                {
                    float x = CellPx * (0.12f + 0.76f * ((k * 7) % 26 + rng.Next01()) / 26f);
                    float edge = Mathf.Abs(x / CellPx - 0.5f) * 2f;
                    Vector2 p = new Vector2(x, CellPx * (0.97f - 0.25f * edge * edge - 0.12f * rng.Next01()));
                    float len = CellPx * rng.Range(0.45f, 0.9f) * (1f - 0.35f * edge), dir = -Mathf.PI * 0.5f + rng.Range(-0.18f, 0.18f) + (x / CellPx - 0.5f) * 0.4f;
                    float lum = Mathf.Lerp(0.38f, 0.66f, k / 26f), curl = rng.Range(-0.25f, 0.25f);
                    for (float s = 0f; s < len; s += 5f)
                    {
                        float a = dir + curl * s / len;
                        Leaf(p, a, 6f, 0.8f, 0.3f, 0f, 0.7f, false);
                        Leaf(p, a + rng.Range(0.3f, 1.2f), rng.Range(8f, 12f), 3f, lum * rng.Range(0.8f, 1.25f), 1f, 0f, true);
                        Leaf(p, a - rng.Range(0.3f, 1.2f), rng.Range(8f, 12f), 3f, lum * rng.Range(0.8f, 1.25f), 1f, 0f, true);
                        p += new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 5f;
                    }
                }
            }

            /// <summary>A spruce branch from its foot (left) to its tip (right): side twigs in a flat spray, thick with needles.</summary>
            public void Spruce(int cell, uint seed)
            {
                Cell(cell);
                SmallRng rng = new SmallRng(seed);
                float my = CellPx * 0.5f;
                const int n = 24;
                for (int k = 0; k < n; k++)
                {
                    float u = (k + 0.5f * rng.Next01()) / n;
                    float reach = CellPx * 0.47f * Mathf.Pow(1f - u, 0.75f) * Mathf.SmoothStep(0.45f, 1f, u * 5f) * rng.Range(0.75f, 1f);
                    for (int side = -1; side <= 1; side += 2)
                        NeedleTwig(ref rng, new Vector2(CellPx * (0.02f + 0.86f * u), my), side * rng.Range(0.75f, 1.0f), side * -0.25f, reach * rng.Range(0.85f, 1.15f), 9f, rng.Range(0.4f, 0.62f));
                }
                NeedleTwig(ref rng, new Vector2(4f, my), 0f, 0f, CellPx * 0.94f, 9f, 0.6f);
            }

            void NeedleTwig(ref SmallRng rng, Vector2 p, float ang, float curl, float len, float needle, float lum)
            {
                for (float s = 0f; s < len; s += 2.6f)
                {
                    float a = ang + curl * s / Mathf.Max(1f, len);
                    float nl = needle * Mathf.Min(1f, 0.45f + (len - s) / 24f);
                    Leaf(p, a, 3.5f, 1.4f, 0.28f, 0f, 0.6f, false);
                    for (int side = -1; side <= 1; side += 2)
                        Leaf(p, a + side * rng.Range(0.5f, 1.0f), nl * rng.Range(0.8f, 1.2f), 1.5f, lum * rng.Range(0.75f, 1.3f) * Mathf.Lerp(0.85f, 1.2f, s / Mathf.Max(1f, len)), 1f, 0f, false);
                    p += new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 2.6f;
                }
            }

            /// <summary>Scots pine: round tufts of long needles at the ends of short twigs.</summary>
            public void Pine(int cell, uint seed)
            {
                Cell(cell);
                SmallRng rng = new SmallRng(seed);
                Vector2 mid = new Vector2(CellPx * 0.5f, CellPx * 0.5f);
                for (int k = 0; k < 34; k++)
                {
                    float a = k * 2.39996f, d = CellPx * 0.375f * Mathf.Sqrt((33.5f - k) / 34f);
                    Vector2 c = mid + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * d + new Vector2(rng.Range(-8f, 8f), rng.Range(-8f, 8f));
                    float lum = Mathf.Lerp(0.36f, 0.66f, k / 34f);
                    if (k < 20) Leaf(mid, Mathf.Atan2(c.y - mid.y, c.x - mid.x), (c - mid).magnitude, 1.8f, 0.42f, 0f, 1f, false);
                    for (int q = 0; q < 46; q++)
                        Leaf(c, rng.Next01() * Mathf.PI * 2f, rng.Range(15f, 27f), 1.3f, lum * rng.Range(0.7f, 1.35f), 1f, 0f, false);
                }
            }

            /// <summary>Reeds: tall blades with hanging leaves, brown feathery plumes on top. The foot of the cell is the water.</summary>
            public void ReedClump(int cell, uint seed)
            {
                Cell(cell);
                SmallRng rng = new SmallRng(seed);
                for (int k = 0; k < 34; k++)
                {
                    float x = CellPx * (0.12f + 0.76f * ((k * 11) % 34 + rng.Next01()) / 34f), h = CellPx * rng.Range(0.55f, 0.88f);
                    float lean = rng.Range(-0.1f, 0.1f) + (x / CellPx - 0.5f) * 0.18f, lum = Mathf.Lerp(0.38f, 0.66f, k / 34f);
                    Vector2 p = new Vector2(x, 3f);
                    float a = Mathf.PI * 0.5f - lean;
                    Leaf(p, a, h, 2.1f, lum, 0.75f, 0.35f, false);
                    Vector2 d = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                    for (int q = 0; q < 5; q++)
                    {
                        float side = q % 2 == 0 ? 1f : -1f;
                        Leaf(p + d * h * rng.Range(0.15f, 0.85f), a + side * rng.Range(0.25f, 0.7f), rng.Range(30f, 62f), 2.4f, lum * rng.Range(0.85f, 1.25f), 1f, 0.3f, true);
                    }
                    if (rng.Next01() < 0.6f)
                    {
                        Vector2 tip = p + d * h * 0.96f;
                        for (int q = 0; q < 12; q++) Leaf(tip + d * q * 1.6f, a + rng.Range(-0.5f, 0.5f), rng.Range(6f, 12f), 1.5f, rng.Range(0.5f, 0.75f), 0f, 0.6f, false);
                    }
                }
            }

            /// <summary>Bark, the whole cell: upright furrows, or a birch's white with dark bands and a black foot.</summary>
            public void BarkCell(int cell, uint seed, float lum, float warm, bool birch)
            {
                Cell(cell);
                SmallRng rng = new SmallRng(seed);
                float ox = rng.Next01() * 100f;
                for (int y = 0; y < CellPx; y++)
                    for (int x = 0; x < CellPx; x++)
                    {
                        float n = Mathf.PerlinNoise(ox + x * 0.11f, y * (birch ? 0.3f : 0.025f)), n2 = Mathf.PerlinNoise(ox + x * 0.4f, 9f + y * 0.09f);
                        float l = lum * (0.65f + 0.5f * n + 0.2f * n2);
                        if (birch)
                        {
                            float band = Mathf.PerlinNoise(ox + x * 0.02f, y * 0.22f + 40f);
                            l = lum * (0.88f + 0.15f * n2) * (band > 0.66f ? 0.35f : 1f) * Mathf.Lerp(0.4f, 1f, y / 40f);
                        }
                        float w = warm;
                        if (warm >= 1f) { float up = Mathf.SmoothStep(0f, 1f, y / 150f); w = Mathf.Lerp(0.5f, 1f, up); l *= Mathf.Lerp(0.6f, 1.15f, up); }
                        int i = (_y0 + y) * Size + _x0 + x;
                        _r[i] = Mathf.Clamp01(l); _g[i] = 0f; _b[i] = w; _a[i] = 1f;
                    }
            }

            /// <summary>A whole tree from the side (its mesh drawn with the cells painted so far), 2 x 2 samples a pixel.</summary>
            public void Far(int cell, TreeModels.Model m, float width)
            {
                const int ss = 2, n = CellPx * ss;
                var z = new float[n * n];
                var hit = new int[n * n];
                var shade = new float[n * n];
                for (int i = 0; i < z.Length; i++) { z[i] = float.MaxValue; hit[i] = -1; }
                float px = n / width;
                for (int k = 0; k < m.t.Count; k += 3)
                {
                    int a = m.t[k], b = m.t[k + 1], c = m.t[k + 2];
                    Vector3 A = m.p[a], B = m.p[b], C = m.p[c];
                    float ax = (A.x + 0.5f * width) * px, ay = A.y * px, bx = (B.x + 0.5f * width) * px, by = B.y * px, cx = (C.x + 0.5f * width) * px, cy = C.y * px;
                    float area = (bx - ax) * (cy - ay) - (cx - ax) * (by - ay);
                    if (Mathf.Abs(area) < 0.01f) continue;
                    int x0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(ax, Mathf.Min(bx, cx)))), x1 = Mathf.Min(n - 1, Mathf.CeilToInt(Mathf.Max(ax, Mathf.Max(bx, cx))));
                    int y0 = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(ay, Mathf.Min(by, cy)))), y1 = Mathf.Min(n - 1, Mathf.CeilToInt(Mathf.Max(ay, Mathf.Max(by, cy))));
                    for (int y = y0; y <= y1; y++)
                        for (int x = x0; x <= x1; x++)
                        {
                            float X = x + 0.5f, Y = y + 0.5f;
                            float wb = ((X - ax) * (cy - ay) - (cx - ax) * (Y - ay)) / area, wc = ((bx - ax) * (Y - ay) - (X - ax) * (by - ay)) / area, wa = 1f - wb - wc;
                            if (wa < 0f || wb < 0f || wc < 0f) continue;
                            int i = y * n + x;
                            float d = wa * A.z + wb * B.z + wc * C.z;
                            if (d >= z[i]) continue;
                            Vector2 uv = m.uv[a] * wa + m.uv[b] * wb + m.uv[c] * wc;
                            int j = (int)(uv.y * Size) * Size + (int)(uv.x * Size);
                            if (_a[j] < 0.5f) continue;
                            z[i] = d; hit[i] = j;
                            float open = wa * m.open[a] + wb * m.open[b] + wc * m.open[c];
                            shade[i] = 0.5f + 0.5f * open;
                        }
                }
                Cell(cell);
                for (int y = 0; y < CellPx; y++)
                    for (int x = 0; x < CellPx; x++)
                    {
                        float r = 0f, g = 0f, b = 0f, s = 0f;
                        for (int q = 0; q < ss * ss; q++)
                        {
                            int i = (y * ss + q / ss) * n + x * ss + q % ss;
                            if (hit[i] < 0) continue;
                            r += _r[hit[i]] * shade[i]; g += _g[hit[i]]; b += _b[hit[i]]; s++;
                        }
                        if (s > 0f) Put(x, y, r / s, g / s, b / s, s / (ss * ss));
                    }
            }

            /// <summary>The texture with its mipmaps, down to 8 pixels a cell.</summary>
            public Texture2D Finish()
            {
                int mips = 1;
                for (int s = CellPx; s > 8; s >>= 1) mips++;
                var tex = new Texture2D(Size, Size, TextureFormat.RGBA32, mips, true)
                {
                    name = "SailSimFoliage", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = 1,
                };
                float[] r = _r, g = _g, b = _b, a = _a;
                var want = new float[Grid * Grid];
                int size = Size;
                for (int mip = 0; mip < mips; mip++)
                {
                    int cp = size / Grid;
                    var px = new Color32[size * size];
                    for (int c = 0; c < Grid * Grid; c++)
                    {
                        int cx = c % Grid * cp, cy = c / Grid * cp;
                        // the brightness behind the cutout: the cell's mean, so the rims do not go dark
                        float mr = 0f, mg = 0f, mb = 0f, ma = 1e-4f;
                        var hist = new int[256];
                        for (int y = 0; y < cp; y++)
                            for (int x = 0; x < cp; x++)
                            {
                                int i = (cy + y) * size + cx + x;
                                mr += r[i] * a[i]; mg += g[i] * a[i]; mb += b[i] * a[i]; ma += a[i];
                                hist[Mathf.Clamp((int)(a[i] * 255f), 0, 255)]++;
                            }
                        mr /= ma; mg /= ma; mb /= ma;
                        float k = 1f;
                        if (mip == 0) { int n = 0; for (int h = 128; h < 256; h++) n += hist[h]; want[c] = n / (float)(cp * cp); }
                        else
                        {
                            int need = Mathf.RoundToInt(want[c] * cp * cp), n = 0, h = 255;
                            for (; h > 12; h--) { n += hist[h]; if (n >= need) break; }
                            k = Mathf.Clamp(127.5f / h, 0.6f, 4f);
                        }
                        for (int y = 0; y < cp; y++)
                            for (int x = 0; x < cp; x++)
                            {
                                int i = (cy + y) * size + cx + x;
                                float t = Mathf.Clamp01(a[i] * 4f);
                                px[i] = new Color(Mathf.Lerp(mr, r[i], t), Mathf.Lerp(mg, g[i], t), Mathf.Lerp(mb, b[i], t), Mathf.Clamp01(a[i] * k));
                            }
                    }
                    tex.SetPixels32(px, mip);
                    if (mip == mips - 1) break;
                    int half = size / 2;
                    float[] r2 = new float[half * half], g2 = new float[half * half], b2 = new float[half * half], a2 = new float[half * half];
                    for (int y = 0; y < half; y++)
                        for (int x = 0; x < half; x++)
                        {
                            int o = y * half + x;
                            float sr = 0f, sg = 0f, sb = 0f, sa = 0f;
                            for (int q = 0; q < 4; q++)
                            {
                                int i = (2 * y + q / 2) * size + 2 * x + q % 2;
                                sr += r[i] * a[i]; sg += g[i] * a[i]; sb += b[i] * a[i]; sa += a[i];
                            }
                            if (sa > 0f) { r2[o] = sr / sa; g2[o] = sg / sa; b2[o] = sb / sa; a2[o] = 0.25f * sa; }
                        }
                    r = r2; g = g2; b = b2; a = a2;
                    size = half;
                }
                tex.Apply(false, true);
                return tex;
            }
        }
    }
}
