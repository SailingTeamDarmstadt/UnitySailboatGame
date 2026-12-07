using System.Collections.Generic;
using UnityEngine;

namespace SailSim
{
    /// <summary>
    /// Procedural steel drum, centred on the origin with its axis along +Y (1.2 m tall, 0.45 m
    /// radius): rolled rims at both ends, two rolling hoops, recessed lids with a bung cap, and
    /// vertex-coloured paint with worn edges and rust streaks (SailSim/VertexLit). A few variants per
    /// colour are cached and shared.
    /// </summary>
    public static class BarrelMesh
    {
        public const float HalfHeight = 0.6f;
        public const float Radius = 0.45f;
        public const int Variants = 3;

        const int Segs = 28;

        static readonly Dictionary<long, Mesh> s_cache = new Dictionary<long, Mesh>();
        static Material s_material;

        public static Material SharedMaterial()
        {
            if (s_material != null) return s_material;
            Shader sh = Shader.Find("SailSim/VertexLit");
            if (sh == null) sh = Shader.Find("Standard");
            s_material = new Material(sh) { name = "SailSimBarrel" };
            if (s_material.HasProperty("_Glossiness")) s_material.SetFloat("_Glossiness", 0.42f);
            if (s_material.HasProperty("_Metallic")) s_material.SetFloat("_Metallic", 0.15f);
            return s_material;
        }

        /// <summary>The drum for a paint colour and variant (0..Variants-1); band: a white stripe round the middle.</summary>
        public static Mesh Get(Color paint, int variant, bool band)
        {
            variant = ((variant % Variants) + Variants) % Variants;
            long key = ((long)ColorKey(paint) << 8) | (long)(variant << 1) | (band ? 1L : 0L);
            Mesh m;
            if (s_cache.TryGetValue(key, out m) && m != null) return m;
            m = Build(paint, variant, band);
            s_cache[key] = m;
            return m;
        }

        static int ColorKey(Color c)
        {
            return (Mathf.RoundToInt(c.r * 255f) << 16) | (Mathf.RoundToInt(c.g * 255f) << 8) | Mathf.RoundToInt(c.b * 255f);
        }

        static float Hash(int a, int b, int seed)
        {
            unchecked
            {
                uint h = (uint)(a * 374761393 + b * 668265263 + seed * 1442695041);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFu) / 65535f;
            }
        }

        // side profile, bottom to top: (y, radius, kind) with kind 0 paint, 1 bare metal rim, 2 hoop
        static readonly float[] ProfY = { -0.6f, -0.585f, -0.565f, -0.55f,
                                          -0.235f, -0.215f, -0.195f, -0.175f,
                                          -0.08f, 0.08f,
                                          0.175f, 0.195f, 0.215f, 0.235f,
                                          0.55f, 0.565f, 0.585f, 0.6f };
        static readonly float[] ProfR = { 0.43f, 0.465f, 0.465f, 0.45f,
                                          0.45f, 0.468f, 0.468f, 0.45f,
                                          0.45f, 0.45f,
                                          0.45f, 0.468f, 0.468f, 0.45f,
                                          0.45f, 0.465f, 0.465f, 0.43f };
        static readonly int[] ProfK = { 1, 1, 1, 0,
                                        0, 2, 2, 0,
                                        0, 0,
                                        0, 2, 2, 0,
                                        0, 1, 1, 1 };

        static Mesh Build(Color paint, int variant, bool band)
        {
            var v = new List<Vector3>();
            var c = new List<Color>();
            var t = new List<int>();
            int seed = variant * 7919 + ColorKey(paint);
            Color metal = new Color(0.32f, 0.31f, 0.3f);
            Color rust = new Color(0.42f, 0.22f, 0.1f);
            Color white = new Color(0.9f, 0.9f, 0.88f);
            // where the rust streaks run (angle bands), different per variant
            float streakA = Hash(1, 2, seed) * 6.283f, streakB = Hash(3, 4, seed) * 6.283f;

            // side: a lathe, shared vertices round each ring (smooth), the seam duplicated
            int rows = ProfY.Length;
            for (int r = 0; r < rows; r++)
            {
                float y = ProfY[r];
                for (int s = 0; s <= Segs; s++)
                {
                    float a = 2f * Mathf.PI * s / Segs;
                    v.Add(new Vector3(Mathf.Cos(a) * ProfR[r], y, Mathf.Sin(a) * ProfR[r]));
                    Color col = paint;
                    if (band && Mathf.Abs(y) < 0.09f) col = white;
                    if (ProfK[r] == 2) col *= 0.82f;
                    // worn paint: noise, more wear on the rims and hoops
                    float n = Hash(r, s % Segs, seed);
                    float wear = (ProfK[r] == 1 ? 0.75f : ProfK[r] == 2 ? 0.35f : 0.08f) + 0.25f * n;
                    if (ProfK[r] == 1) col = Color.Lerp(col, metal, 0.7f);
                    // rust streaks running down from the top rim, strongest near it
                    float da = Mathf.Min(Mathf.Abs(Mathf.DeltaAngle(a * Mathf.Rad2Deg, streakA * Mathf.Rad2Deg)),
                                         Mathf.Abs(Mathf.DeltaAngle(a * Mathf.Rad2Deg, streakB * Mathf.Rad2Deg)));
                    float streak = Mathf.Clamp01(1f - da / 14f) * Mathf.Clamp01((y + 0.2f) / 0.8f);
                    col = Color.Lerp(col, rust, Mathf.Clamp01(wear * 0.45f + streak * 0.55f) * (0.6f + 0.4f * n));
                    col *= 0.92f + 0.1f * Hash(r * 31, s % Segs, seed + 5);
                    col.a = 1f;
                    c.Add(col);
                }
            }
            int row = Segs + 1;
            for (int r = 0; r + 1 < rows; r++)
                for (int s = 0; s < Segs; s++)
                {
                    int i0 = r * row + s;
                    // outward-facing (counter-clockwise seen from outside)
                    t.Add(i0); t.Add(i0 + row); t.Add(i0 + 1);
                    t.Add(i0 + 1); t.Add(i0 + row); t.Add(i0 + row + 1);
                }

            // lids: a flat ring down into a recessed disc, own vertices (flat shading)
            for (int end = -1; end <= 1; end += 2)
            {
                float yRim = end * HalfHeight, yLid = end * (HalfHeight - 0.03f);
                int ringOuter = v.Count;
                for (int s = 0; s < Segs; s++)
                {
                    float a = 2f * Mathf.PI * s / Segs;
                    v.Add(new Vector3(Mathf.Cos(a) * 0.43f, yRim, Mathf.Sin(a) * 0.43f));
                    c.Add(Color.Lerp(paint, metal, 0.6f));
                }
                int ringInner = v.Count;
                for (int s = 0; s < Segs; s++)
                {
                    float a = 2f * Mathf.PI * s / Segs;
                    v.Add(new Vector3(Mathf.Cos(a) * 0.41f, yLid, Mathf.Sin(a) * 0.41f));
                    Color col = Color.Lerp(paint, rust, 0.25f + 0.3f * Hash(s, end + 9, seed));
                    col.a = 1f;
                    c.Add(col);
                }
                int centre = v.Count;
                v.Add(new Vector3(0f, yLid, 0f));
                c.Add(Color.Lerp(paint, rust, 0.2f));
                for (int s = 0; s < Segs; s++)
                {
                    int sn = (s + 1) % Segs;
                    Tri(t, v, ringOuter + s, ringInner + s, ringOuter + sn, end);
                    Tri(t, v, ringOuter + sn, ringInner + s, ringInner + sn, end);
                    Tri(t, v, centre, ringInner + s, ringInner + sn, end);
                }
                // bung cap on the top lid
                if (end == 1) Bung(v, c, t, new Vector3(0.24f, yLid, 0.08f), metal);
            }

            var m = new Mesh { name = "SteelDrum" };
            m.SetVertices(v);
            m.SetColors(c);
            m.SetTriangles(t, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        // triangle facing +Y for the top lid, -Y for the bottom one
        static void Tri(List<int> t, List<Vector3> v, int a, int b, int c, float up)
        {
            Vector3 n = Vector3.Cross(v[b] - v[a], v[c] - v[a]);
            if (n.y * up < 0f) { int x = b; b = c; c = x; }
            t.Add(a); t.Add(b); t.Add(c);
        }

        static void Bung(List<Vector3> v, List<Color> c, List<int> t, Vector3 at, Color col)
        {
            const int seg = 8;
            const float r = 0.05f, h = 0.035f;
            int bottom = v.Count;
            for (int s = 0; s < seg; s++)
            {
                float a = 2f * Mathf.PI * s / seg;
                v.Add(at + new Vector3(Mathf.Cos(a) * r, 0f, Mathf.Sin(a) * r)); c.Add(col);
            }
            int top = v.Count;
            for (int s = 0; s < seg; s++)
            {
                float a = 2f * Mathf.PI * s / seg;
                v.Add(at + new Vector3(Mathf.Cos(a) * r, h, Mathf.Sin(a) * r)); c.Add(col * 1.2f);
            }
            int cap = v.Count;
            v.Add(at + new Vector3(0f, h, 0f)); c.Add(col * 1.2f);
            for (int s = 0; s < seg; s++)
            {
                int sn = (s + 1) % seg;
                // sides outward, cap up
                t.Add(bottom + s); t.Add(top + s); t.Add(bottom + sn);
                t.Add(bottom + sn); t.Add(top + s); t.Add(top + sn);
                Tri(t, v, cap, top + s, top + sn, 1f);
            }
        }
    }
}
