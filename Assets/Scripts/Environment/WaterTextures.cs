using UnityEngine;

namespace SailSim
{
    /// <summary>
    /// The two tiling textures of the water's fine detail, computed once: the slopes of small wind waves and the lace of foam.
    /// </summary>
    public static class WaterTextures
    {
        const int N = 256;
        static Texture2D s_ripples, s_foam;

        /// <summary>
        /// Slopes of a sum of wind waves that fit the tile, running mostly along +y with crests of all lengths: rg = slope
        /// across and along the wind (rms 1), b = their squares added up. Averaged in the mip levels, b less the squares of rg
        /// is the roughness that a far pixel can no longer show as shape.
        /// </summary>
        public static Texture2D Ripples()
        {
            if (s_ripples != null) return s_ripples;
            var rng = new SmallRng(4711u);
            var sin = new float[N];
            for (int i = 0; i < N; i++) sin[i] = Mathf.Sin(2f * Mathf.PI * i / N);
            var gx = new float[N * N];
            var gy = new float[N * N];
            const int waves = 110;
            for (int w = 0; w < waves; w++)
            {
                // even steps of wavelength from a third of the tile to four pixels, directions spread round the wind
                float cycles = 3f * Mathf.Pow(N / 12f, (w + rng.Next01()) / waves);
                float ang = (rng.Next01() + rng.Next01() + rng.Next01() - 1.5f) * 1.5f;
                int kx = Mathf.RoundToInt(cycles * Mathf.Sin(ang)), ky = Mathf.RoundToInt(cycles * Mathf.Cos(ang));
                int phase = (int)(rng.Next01() * N);
                float len = Mathf.Sqrt(kx * kx + ky * ky);
                if (len < 1f) continue;
                float ax = kx / len, ay = ky / len;
                for (int y = 0; y < N; y++)
                    for (int x = 0; x < N; x++)
                    {
                        float s = sin[(kx * x + ky * y + phase) & (N - 1)];
                        gx[y * N + x] += ax * s;
                        gy[y * N + x] += ay * s;
                    }
            }
            double sum = 0;
            for (int i = 0; i < gx.Length; i++) sum += gx[i] * gx[i] + gy[i] * gy[i];
            float k = 1f / Mathf.Sqrt((float)(sum / gx.Length));
            var px = new Color[N * N];
            for (int i = 0; i < px.Length; i++)
            {
                float x = gx[i] * k, y = gy[i] * k;
                px[i] = new Color(x, y, x * x + y * y, 1f);
            }
            s_ripples = Make("SailSimRipples", TextureFormat.RGBAHalf, px);
            return s_ripples;
        }

        /// <summary>Foam as it lies on water: r = a lace of bubbles round open cells, g = finer froth; both 0..1, evenly spread.</summary>
        public static Texture2D Foam()
        {
            if (s_foam != null) return s_foam;
            var rng = new SmallRng(815u);
            float[] coarse = Cells(ref rng, 14), mid = Cells(ref rng, 31), fine = Cells(ref rng, 62);
            var px = new Color[N * N];
            for (int i = 0; i < px.Length; i++)
                px[i] = new Color(Mathf.Clamp01(0.6f * coarse[i] + 0.4f * mid[i]), Mathf.Clamp01(0.45f * mid[i] + 0.55f * fine[i]), 0f, 1f);
            s_foam = Make("SailSimFoam", TextureFormat.RGBA32, px);
            return s_foam;
        }

        // distance to the nearest of a jittered grid of points: 0 in the middle of a cell, 1 on the walls between cells
        static float[] Cells(ref SmallRng rng, int n)
        {
            var p = new Vector2[n * n];
            for (int i = 0; i < p.Length; i++) p[i] = new Vector2(rng.Next01(), rng.Next01());
            var o = new float[N * N];
            for (int y = 0; y < N; y++)
                for (int x = 0; x < N; x++)
                {
                    float fx = (x + 0.5f) * n / N, fy = (y + 0.5f) * n / N, best = 9f, second = 9f;
                    int cx = (int)fx, cy = (int)fy;
                    for (int j = -1; j <= 1; j++)
                        for (int i = -1; i <= 1; i++)
                        {
                            Vector2 q = p[(cy + j + n) % n * n + (cx + i + n) % n];
                            float dx = cx + i + q.x - fx, dy = cy + j + q.y - fy, d = Mathf.Sqrt(dx * dx + dy * dy);
                            if (d < best) { second = best; best = d; }
                            else if (d < second) second = d;
                        }
                    o[y * N + x] = Mathf.Clamp01(1f - 1.4f * (second - best));
                }
            return o;
        }

        static Texture2D Make(string name, TextureFormat format, Color[] px)
        {
            var t = new Texture2D(N, N, format, true, true)
                { name = name, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 8, hideFlags = HideFlags.HideAndDontSave };
            t.SetPixels(px);
            t.Apply(true, false);
            return t;
        }
    }
}
