using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;

namespace SailSim
{
    /// <summary>
    /// The plants as seeded prototype meshes, built once: spruce, Scots pine, beech or oak, birch (a few shapes each), bush and
    /// reed clump. Leaf cards from <see cref="FoliageAtlas"/> on a branching trunk, normals pointing out of the crown.
    /// </summary>
    static class TreeModels
    {
        public const int Spruce = 0, Pine = 1, Beech = 2, Birch = 3, Species = 4;
        const int Shapes = 4;

        /// <summary>A prototype: foot at the origin, in metres (bush and reeds: 1 m radius, 1 m high).</summary>
        public sealed class Model
        {
            public readonly List<Vector3> p = new List<Vector3>(), n = new List<Vector3>();
            public readonly List<Vector2> uv = new List<Vector2>();
            public readonly List<float> open = new List<float>(), leaf = new List<float>();
            public readonly List<int> t = new List<int>();
            public float height = 1f;

            void Vert(Vector3 pos, Vector3 nrm, Vector2 tex, float op, float lf) { p.Add(pos); n.Add(nrm); uv.Add(tex); open.Add(op); leaf.Add(lf); }

            /// <summary>A card with its middle at c, half axes x and y; normals n0 at the middle, spread towards the rim.</summary>
            public void Card(int cell, Vector3 c, Vector3 x, Vector3 y, Vector3 n0, float op0, float op1, float lf = 1f, bool flip = false)
            {
                int i = p.Count;
                for (int k = 0; k < 4; k++)
                {
                    float u = k == 0 || k == 3 ? 0f : 1f, v = k < 2 ? 0f : 1f;
                    Vector3 off = x * (2f * u - 1f) + y * (2f * v - 1f);
                    Vert(c + off, (n0 + 0.45f * off.normalized).normalized, FoliageAtlas.Uv(cell, flip ? 1f - u : u, v), v == 0f ? op0 : op1, lf);
                }
                t.Add(i); t.Add(i + 1); t.Add(i + 2); t.Add(i); t.Add(i + 2); t.Add(i + 3);
            }

            /// <summary>A trunk or branch through the points with these radii.</summary>
            public void Limb(int cell, Vector3[] pts, float[] r, int sides, float op)
            {
                int i = p.Count;
                Vector3 axis = (pts[pts.Length - 1] - pts[0]).normalized;
                Vector3 sx = Vector3.Cross(axis, Mathf.Abs(axis.z) < 0.9f ? Vector3.forward : Vector3.right).normalized, sy = Vector3.Cross(axis, sx);
                for (int k = 0; k < pts.Length; k++)
                    for (int s = 0; s <= sides; s++)
                    {
                        float a = Mathf.PI * 2f * s / sides;
                        Vector3 d = sx * Mathf.Cos(a) + sy * Mathf.Sin(a);
                        Vert(pts[k] + d * r[k], d, FoliageAtlas.Uv(cell, s / (float)sides, k / (float)(pts.Length - 1)), op, 0f);
                    }
                int w = sides + 1;
                for (int k = 0; k + 1 < pts.Length; k++)
                    for (int s = 0; s < sides; s++)
                    {
                        int q = i + k * w + s;
                        t.Add(q); t.Add(q + w); t.Add(q + 1); t.Add(q + 1); t.Add(q + w); t.Add(q + w + 1);
                    }
            }
        }

        static Model[][] s_trees, s_bare;
        static Model s_bush, s_reeds;

        /// <summary>A shape without the filling inside the crown (the far picture is drawn from it).</summary>
        public static Model Bare(int species) { Build(); return s_bare[species][0]; }

        /// <summary>Metres across (and up) the picture of a species from far.</summary>
        public static float FarWidth(int species) { return s_far[species]; }
        static readonly float[] s_far = { 10.4f, 11f, 10.4f, 11f };

        public static Model Tree(int species, int shape) { Build(); return s_trees[species][shape % Shapes]; }
        public static Model Bush { get { Build(); return s_bush; } }
        public static Model Reeds { get { Build(); return s_reeds; } }

        static void Build()
        {
            if (s_trees != null) return;
            s_bare = new Model[Species][];
            var trees = new Model[Species][];
            for (int s = 0; s < Species; s++)
            {
                s_bare[s] = new Model[1];
                trees[s] = new Model[Shapes];
                for (int k = 0; k < Shapes; k++)
                {
                    SmallRng rng = new SmallRng((uint)(100 + 17 * s + k));
                    Model m = Make(s, ref rng);
                    if (k == 0) { rng = new SmallRng((uint)(100 + 17 * s)); s_bare[s][0] = Make(s, ref rng); }
                    // inside the crown: the species' far picture, crossed, smaller and dark, so there is no daylight through it
                    float w = 0.5f * FarWidth(s) * 0.8f;
                    for (int q = 0; q < 2 && s != Pine; q++)
                    {
                        float a = 0.6f + k + q * Mathf.PI * 0.5f;
                        m.Card(FoliageAtlas.FarFirst + s, new Vector3(0f, w * 1.06f, 0f), new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * w * 0.92f, Vector3.up * w, Vector3.up, 0.15f, 0.3f, 0f);
                    }
                    trees[s][k] = m;
                }
            }
            s_bush = MakeBush();
            s_reeds = MakeReeds();
            s_trees = trees;
        }

        static Model Make(int species, ref SmallRng rng)
        {
            return species == Spruce ? MakeSpruce(ref rng) : species == Pine ? MakePine(ref rng) : species == Beech ? MakeBeech(ref rng) : MakeBirch(ref rng);
        }

        static Vector3 Dir(float a, float y = 0f) { return new Vector3(Mathf.Cos(a), y, Mathf.Sin(a)); }

        static Model MakeSpruce(ref SmallRng rng)
        {
            const float H = 9.8f;
            var m = new Model { height = H };
            m.Limb(FoliageAtlas.Bark, new[] { Vector3.zero, new Vector3(0f, H * 0.5f, 0f), new Vector3(0f, H * 0.93f, 0f) }, new[] { 0.19f, 0.09f, 0.01f }, 5, 0.6f);
            const int whorls = 14;
            float turn = rng.Next01() * 6f;
            for (int w = 0; w < whorls; w++)
            {
                float f = w / (float)(whorls - 1), y = Mathf.Lerp(1.1f, H * 0.93f, Mathf.Pow(f, 0.92f));
                float reach = Mathf.Lerp(2.45f, 0.6f, Mathf.Pow(f, 0.9f)) * (w == 0 ? 0.85f : 1f);
                int n = w < 5 ? 7 : w < 11 ? 6 : 5;
                turn += 0.7f;
                for (int k = 0; k < n; k++)
                {
                    float a = turn + Mathf.PI * 2f * (k + rng.Range(-0.2f, 0.2f)) / n, r = reach * rng.Range(0.75f, 1.15f);
                    // the lower ones hang, the upper ones reach up
                    float slope = Mathf.Lerp(-0.55f, 0.35f, f * f) + rng.Range(-0.12f, 0.12f), roll = rng.Range(-0.6f, 0.6f);
                    Vector3 along = Dir(a, slope).normalized, side = Vector3.Cross(Vector3.up, along).normalized;
                    Vector3 across = (side * Mathf.Cos(roll) + Vector3.Cross(along, side) * Mathf.Sin(roll)) * r * 0.52f;
                    Vector3 foot = new Vector3(0f, y + rng.Range(-0.2f, 0.2f), 0f);
                    BranchCard(m, rng.Next01() < 0.5f ? FoliageAtlas.SpruceA : FoliageAtlas.SpruceB, foot, along * r, across, (Dir(a) * 0.8f + Vector3.up * 0.55f).normalized, Mathf.Lerp(0.3f, 0.6f, f));
                }
            }
            // the leader
            for (int q = 0; q < 2; q++) m.Card(FoliageAtlas.SpruceA, new Vector3(0f, H * 0.93f, 0f), Vector3.up * 0.7f, Dir(q * 1.57f) * 0.36f, Vector3.up, 0.9f, 0.9f);
            return m;
        }

        /// <summary>A card along a branch, foot (left in the cell, darker) to tip.</summary>
        static void BranchCard(Model m, int cell, Vector3 foot, Vector3 along, Vector3 across, Vector3 n, float footOpen)
        {
            int i = m.p.Count;
            m.Card(cell, foot + along * 0.5f, along * 0.5f, across, n, 1f, 1f);
            m.open[i] = m.open[i + 3] = footOpen;
        }

        static Model MakePine(ref SmallRng rng)
        {
            const float H = 10.4f;
            var m = new Model { height = H };
            Vector3 lean = Dir(rng.Next01() * 6.28f) * rng.Range(0.2f, 0.6f), top = lean * 1.1f + Vector3.up * H * 0.86f;
            Vector3 mid = lean * 0.2f + Dir(rng.Next01() * 6.28f) * 0.2f + Vector3.up * H * 0.42f, fork = lean * 0.75f + Vector3.up * H * 0.66f;
            m.Limb(FoliageAtlas.PineBark, new[] { Vector3.zero, mid, fork, top }, new[] { 0.23f, 0.17f, 0.13f, 0.05f }, 6, 0.9f);
            int n = 8 + (int)(rng.Next01() * 2.99f);
            float turn = rng.Next01() * 6f;
            for (int k = 0; k < n; k++)
            {
                float f = k / (float)(n - 1);
                float a = turn + k * 2.4f + rng.Range(-0.3f, 0.3f), r = Mathf.Lerp(2.3f, 0.3f, f * f) * rng.Range(0.65f, 1.1f);
                Vector3 c = Vector3.Lerp(fork - Vector3.up * 0.9f, top + Vector3.up * 0.5f, Mathf.Pow(f, 0.75f)) + Dir(a) * r;
                Vector3 from = Vector3.Lerp(mid, top, Mathf.Lerp(0.42f, 0.9f, f));
                m.Limb(FoliageAtlas.PineBark, new[] { from, Vector3.Lerp(from, c, 0.55f) + Vector3.down * 0.12f, c }, new[] { 0.07f, 0.05f, 0.025f }, 3, 0.7f);
                float s = rng.Range(0.95f, 1.3f);
                Pad(m, FoliageAtlas.PineTuft, FoliageAtlas.PineTuft, c, new Vector3(s, 0.42f * s, s), 7, 0.95f, new Vector3(lean.x, H * 0.62f, lean.z), ref rng);
            }
            return m;
        }

        /// <summary>A lump of foliage: cards on an ellipsoid round c, lying against its surface, darker underneath.</summary>
        static void Pad(Model m, int cellA, int cellB, Vector3 c, Vector3 r, int cards, float size, Vector3 crown, ref SmallRng rng)
        {
            float turn = rng.Next01() * 6.28f;
            for (int k = 0; k < cards; k++)
            {
                float y = Mathf.Lerp(-0.55f, 0.95f, (k + 0.5f) / cards), q = Mathf.Sqrt(1f - y * y), a = turn + k * 2.39996f;
                Vector3 d = new Vector3(Mathf.Cos(a) * q, y, Mathf.Sin(a) * q);
                Vector3 pos = c + Vector3.Scale(d, r) * rng.Range(0.6f, 0.95f);
                Vector3 face = (d + new Vector3(rng.Range(-0.6f, 0.6f), rng.Range(-0.3f, 0.6f), rng.Range(-0.6f, 0.6f))).normalized;
                Vector3 x = Vector3.Cross(face, Dir(rng.Next01() * 6.28f, 0.3f)).normalized, yy = Vector3.Cross(x, face);
                Vector3 n = (0.55f * (pos - crown).normalized + 0.45f * d + Vector3.up * 0.25f).normalized;
                float s = 0.5f * size * r.x * rng.Range(0.9f, 1.2f) * 1.45f, op = Mathf.Clamp01(0.68f + 0.4f * y + 0.1f * (pos.y - crown.y));
                m.Card(rng.Next01() < 0.5f ? cellA : cellB, pos, x * s, yy * s, n, op, op, 1f, rng.Next01() < 0.5f);
            }
        }

        static Model MakeBeech(ref SmallRng rng)
        {
            const float H = 9.8f;
            var m = new Model { height = H };
            Vector3 fork = Dir(rng.Next01() * 6.28f) * 0.25f + Vector3.up * H * rng.Range(0.27f, 0.36f), crown = new Vector3(0f, H * 0.56f, 0f);
            m.Limb(FoliageAtlas.Bark, new[] { Vector3.zero, fork * 0.25f, fork }, new[] { 0.42f, 0.27f, 0.22f }, 6, 0.8f);
            int n = 8;
            float turn = rng.Next01() * 6f;
            for (int k = 0; k < n; k++)
            {
                // six round the crown at two heights, two on top
                float a = turn + k * 2.4f + rng.Range(-0.35f, 0.35f);
                float y = k < 3 ? rng.Range(0.42f, 0.5f) : k < 6 ? rng.Range(0.56f, 0.68f) : rng.Range(0.76f, 0.84f);
                float r = (k < 3 ? 2.0f : k < 6 ? 1.7f : 0.6f) * rng.Range(0.8f, 1.15f), s = rng.Range(1.3f, 1.7f);
                Vector3 c = Dir(a) * r + Vector3.up * H * y;
                m.Limb(FoliageAtlas.Bark, new[] { fork - Vector3.up * 0.2f, Vector3.Lerp(fork, c, 0.5f) + Dir(a) * 0.15f, c }, new[] { 0.13f, 0.08f, 0.03f }, 3, 0.4f);
                Pad(m, FoliageAtlas.LeavesA, FoliageAtlas.LeavesB, c, new Vector3(s, 0.82f * s, s), 10, 0.88f, crown, ref rng);
            }
            return m;
        }

        static Model MakeBirch(ref SmallRng rng)
        {
            const float H = 10.4f;
            var m = new Model { height = H };
            Vector3 lean = Dir(rng.Next01() * 6.28f) * rng.Range(0.1f, 0.5f), mid = Dir(rng.Next01() * 6.28f) * 0.15f + Vector3.up * H * 0.45f, top = lean + Vector3.up * H * 0.93f;
            m.Limb(FoliageAtlas.BirchBark, new[] { Vector3.zero, mid, top }, new[] { 0.17f, 0.11f, 0.02f }, 5, 1f);
            const int n = 15;
            float turn = rng.Next01() * 6f;
            for (int k = 0; k < n; k++)
            {
                float f = k / (float)(n - 1), a = turn + k * 2.4f + rng.Range(-0.3f, 0.3f);
                float y = Mathf.Lerp(0.38f, 0.96f, f), r = 1.55f * Mathf.Sin(Mathf.PI * Mathf.Lerp(0.28f, 0.93f, f)) * rng.Range(0.75f, 1.15f);
                Vector3 axis = Vector3.Lerp(mid, top, (y - 0.45f) / 0.48f), tip = new Vector3(axis.x, H * y, axis.z) + Dir(a) * r;
                if (k % 2 == 0) m.Limb(FoliageAtlas.Bark, new[] { axis + Vector3.down * 0.7f, tip }, new[] { 0.045f, 0.015f }, 3, 0.6f);
                float s = Mathf.Lerp(1.25f, 0.8f, f) * rng.Range(0.9f, 1.1f);
                Vector3 nn = (Dir(a) + Vector3.up * 0.45f).normalized;
                // two curtains of twigs hanging from the branch: one across it, one along it
                m.Card(FoliageAtlas.BirchTwigs, tip + Vector3.down * s * 0.55f, Dir(a + 1.57f + rng.Range(-0.4f, 0.4f)) * s * 0.85f, Vector3.up * s, nn, 0.65f, 1f);
                m.Card(FoliageAtlas.BirchTwigs, tip - Dir(a) * r * 0.4f + Vector3.down * s * 0.5f, Dir(a + rng.Range(-0.4f, 0.4f)) * s * 0.85f, Vector3.up * s, nn, 0.5f, 0.85f);
            }
            for (int q = 0; q < 2; q++)
                m.Card(FoliageAtlas.BirchTwigs, new Vector3(lean.x, H * 0.92f, lean.z), Dir(q * 1.57f) * 0.6f, Vector3.up * 0.85f, Vector3.up, 0.8f, 1f);
            return m;
        }

        static Model MakeBush()
        {
            var m = new Model();
            SmallRng rng = new SmallRng(77);
            for (int k = 0; k < 9; k++)
            {
                float y = k < 5 ? 0.38f : k < 8 ? 0.62f : 0.72f, a = k * 2.4f, r = k < 5 ? 0.55f : k < 8 ? 0.28f : 0f;
                Vector3 c = Dir(a) * r + Vector3.up * y, d = (Dir(a) * (k == 8 ? 0.2f : 1f) + Vector3.up * (k < 5 ? 0.35f : 1f)).normalized;
                Vector3 face = (d + new Vector3(rng.Range(-0.4f, 0.4f), rng.Range(-0.2f, 0.2f), rng.Range(-0.4f, 0.4f))).normalized;
                Vector3 x = Vector3.Cross(face, Vector3.up).normalized, yy = Vector3.Cross(x, face);
                m.Card(FoliageAtlas.BushLeaves, c, x * 0.62f, yy * 0.56f, (d + Vector3.up * 0.4f).normalized, k < 5 ? 0.4f : 0.75f, 1f, 1f, k % 2 == 0);
            }
            return m;
        }

        static Model MakeReeds()
        {
            var m = new Model();
            for (int k = 0; k < 5; k++)
            {
                float a = k * 1.256f;
                m.Card(FoliageAtlas.Reeds, Dir(a) * 0.42f + Vector3.up * (0.5f - 0.04f * (k % 3)), Dir(a + 1.2f) * 0.75f, Vector3.up * (0.5f - 0.04f * (k % 3)), Vector3.up, 0.45f, 1f, 0.5f, k % 2 == 0);
            }
            return m;
        }
    }

    /// <summary>Collects the plants of one piece of ground into a near mesh (the prototypes) and a far one (a card each).</summary>
    sealed class FoliageBuilder
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Vert
        {
            public Vector3 p;
            public sbyte nx, ny, nz, nw;
            public Color32 c;
            public ushort u, v, bend, leaf;
            public ushort cx, cy;
        }

        static readonly VertexAttributeDescriptor[] Layout =
        {
            new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new VertexAttributeDescriptor(VertexAttribute.Normal, VertexAttributeFormat.SNorm8, 4),
            new VertexAttributeDescriptor(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float16, 4),
            new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float16, 2),
        };

        /// <summary>Vertices and plants built since the last <see cref="ResetCounts"/>, for the log.</summary>
        public static int NearVerts, FarVerts, Plants;
        public static readonly System.Diagnostics.Stopwatch s_watch = new System.Diagnostics.Stopwatch();
        public static void ResetCounts() { NearVerts = FarVerts = Plants = 0; s_watch.Reset(); }
        public static void LogCounts()
        {
            if (Plants > 0) Debug.Log("SailSim: " + Plants + " plants, " + NearVerts + " near and " + FarVerts + " far vertices, meshes and atlas in " + s_watch.ElapsedMilliseconds + " ms");
        }

        readonly List<Vert> _near = new List<Vert>(), _far = new List<Vert>();
        readonly List<int> _nearT = new List<int>(), _farT = new List<int>();
        readonly bool _detail;
        Vector3 _min = Vector3.one * float.MaxValue, _max = Vector3.one * float.MinValue;

        /// <summary>detail false: only the far mesh (ground no camera comes near).</summary>
        public FoliageBuilder(bool detail) { _detail = detail; }

        public int Count { get; private set; }

        /// <summary>
        /// A tree: conifer or broadleaf, the species from the place (they stand in groups) and pick. coast 0-1: how much the
        /// wind from the west has bent and lowered it. place: world (x, z).
        /// </summary>
        public void Tree(Vector3 foot, Vector2 place, bool conifer, float scale, Color tint, float pick, float coast, float pineShare, float squat = 1f)
        {
            SmallRng rng = Own(place);
            float grove = Mathf.PerlinNoise(place.x * 0.017f + 51.3f, place.y * 0.017f + 17.9f) * 0.75f + 0.25f * rng.Next01();
            int sp = conifer ? (grove < Mathf.Lerp(0.25f, 0.75f, pineShare) ? TreeModels.Pine : TreeModels.Spruce) : grove > 0.55f ? TreeModels.Birch : TreeModels.Beech;
            if (sp == TreeModels.Pine) tint = Color.Lerp(tint, new Color(tint.r * 1.15f, tint.g * 1.02f, tint.b * 1.25f), 0.8f);
            else if (sp == TreeModels.Birch) tint = Color.Lerp(tint, new Color(0.40f, 0.50f, 0.17f), 0.25f);
            else if (sp == TreeModels.Beech) tint = Color.Lerp(tint, new Color(0.22f, 0.36f, 0.13f), 0.4f);
            // each tree its own green: a little towards yellow or blue
            float hue = rng.Range(-0.09f, 0.09f);
            tint = new Color(tint.r * (1f + hue), tint.g, tint.b * (1f - hue), 1f);
            float wide = scale * rng.Range(0.88f, 1.14f), tall = scale * squat * rng.Range(0.9f, 1.12f) * Mathf.Lerp(1f, 0.8f, coast);
            Vector2 lean = new Vector2(rng.Range(-0.035f, 0.035f) + coast * rng.Range(0.08f, 0.24f), rng.Range(-0.035f, 0.035f) + coast * rng.Range(-0.05f, 0.05f));
            Plant(TreeModels.Tree(sp, (int)(rng.Next01() * 4f)), foot, rng.Next01() * Mathf.PI * 2f, wide, tall, lean, tint, 0.45f);
            float w = TreeModels.FarWidth(sp);
            Far(FoliageAtlas.FarFirst + sp, foot, w * wide, w * tall, lean, tint, 0.45f, rng.Next01() < 0.5f, 1f);
        }

        /// <summary>A bush of radius r and height h.</summary>
        public void Bush(Vector3 foot, Vector2 place, float r, float h, Color tint)
        {
            SmallRng rng = Own(place);
            float hue = rng.Range(-0.08f, 0.08f);
            tint = new Color(tint.r * (1f + hue), tint.g, tint.b * (1f - hue), 1f);
            foot.y -= 0.08f * h;
            Plant(TreeModels.Bush, foot, rng.Next01() * Mathf.PI * 2f, r * 1.1f, h * 1.1f, Vector2.zero, tint, 0.1f);
            Far(FoliageAtlas.BushLeaves, foot, r * 2.3f, h * 1.2f, Vector2.zero, tint, 0.1f, rng.Next01() < 0.5f, 0.8f);
        }

        /// <summary>A clump of reeds of radius r and height h.</summary>
        public void Reeds(Vector3 foot, Vector2 place, float r, float h, Color tint)
        {
            SmallRng rng = Own(place);
            Plant(TreeModels.Reeds, foot, rng.Next01() * Mathf.PI * 2f, r, h, Vector2.zero, tint, 0.45f);
            Far(FoliageAtlas.Reeds, foot, r * 2.2f, h, Vector2.zero, tint, 0.4f, rng.Next01() < 0.5f, 0.85f);
        }

        static SmallRng Own(Vector2 place)
        {
            unchecked { return new SmallRng((uint)Mathf.RoundToInt(place.x * 50f) * 73856093u ^ (uint)Mathf.RoundToInt(place.y * 50f) * 19349663u); }
        }

        static sbyte S8(float f) { return (sbyte)Mathf.RoundToInt(Mathf.Clamp(f, -1f, 1f) * 127f); }
        static byte U8(float f) { return (byte)Mathf.RoundToInt(Mathf.Clamp01(f) * 255f); }

        void Plant(TreeModels.Model m, Vector3 foot, float yaw, float wide, float tall, Vector2 lean, Color tint, float bend)
        {
            Count++;
            if (!_detail) return;
            float ca = Mathf.Cos(yaw), sa = Mathf.Sin(yaw), iy = wide / Mathf.Max(0.01f, tall);
            int b = _near.Count;
            Color32 col = new Color32(U8(tint.r), U8(tint.g), U8(tint.b), 255);
            for (int i = 0, n = m.p.Count; i < n; i++)
            {
                Vector3 p = m.p[i], q = m.n[i];
                float f = p.y / m.height, y = p.y * tall, k = f > 0f ? f * Mathf.Sqrt(f) : 0f;
                var v = new Vert { p = new Vector3(foot.x + (p.x * ca - p.z * sa) * wide + lean.x * y * f, foot.y + y, foot.z + (p.x * sa + p.z * ca) * wide + lean.y * y * f) };
                Vector3 nn = new Vector3(q.x * ca - q.z * sa, q.y * iy, q.x * sa + q.z * ca).normalized;
                v.nx = S8(nn.x); v.ny = S8(nn.y); v.nz = S8(nn.z);
                col.a = U8(m.open[i]);
                v.c = col;
                v.u = Mathf.FloatToHalf(m.uv[i].x); v.v = Mathf.FloatToHalf(m.uv[i].y);
                v.bend = Mathf.FloatToHalf(bend * k); v.leaf = Mathf.FloatToHalf(m.leaf[i] * 0.6f);
                _near.Add(v);
            }
            foreach (int t in m.t) _nearT.Add(b + t);
        }

        void Far(int cell, Vector3 foot, float w, float h, Vector2 lean, Color tint, float bend, bool flip, float open)
        {
            Vector3 c = foot + new Vector3(lean.x * h * 0.4f, 0.5f * h, lean.y * h * 0.4f);
            int b = _far.Count;
            var col = new Color32(U8(tint.r), U8(tint.g), U8(tint.b), U8(open));
            for (int k = 0; k < 4; k++)
            {
                float u = k == 0 || k == 3 ? 0f : 1f, v = k < 2 ? 0f : 1f;
                Vector2 uv = FoliageAtlas.Uv(cell, flip ? 1f - u : u, v);
                _far.Add(new Vert
                {
                    p = c, ny = 127, c = col, u = Mathf.FloatToHalf(uv.x), v = Mathf.FloatToHalf(uv.y), bend = Mathf.FloatToHalf(bend * v),
                    cx = Mathf.FloatToHalf((u - 0.5f) * w), cy = Mathf.FloatToHalf((v - 0.5f) * h),
                });
            }
            _farT.Add(b); _farT.Add(b + 1); _farT.Add(b + 2); _farT.Add(b); _farT.Add(b + 2); _farT.Add(b + 3);
            float r = 0.5f * w + 0.3f * h + 0.5f;
            _min = Vector3.Min(_min, foot - new Vector3(r, 0.5f, r));
            _max = Vector3.Max(_max, foot + new Vector3(r, h + 0.5f, r));
        }

        Mesh ToMesh(string name, List<Vert> v, List<int> t)
        {
            var m = new Mesh { name = name, indexFormat = v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            const MeshUpdateFlags quiet = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;
            m.SetVertexBufferParams(v.Count, Layout);
            m.SetVertexBufferData(v, 0, 0, v.Count, 0, quiet);
            m.SetTriangles(t, 0, false);
            var box = new Bounds();
            box.SetMinMax(_min, _max);
            m.bounds = box;
            m.UploadMeshData(true);
            return m;
        }

        /// <summary>The meshes as children of parent (detail near, cards from about 200 m on); adds what it made to the lists.</summary>
        public void Finish(string name, Transform parent, Material mat, List<GameObject> objects, List<Mesh> meshes)
        {
            if (Count == 0) return;
            s_watch.Start();
            var root = new GameObject(name);
            root.transform.SetParent(parent, false);
            objects.Add(root);
            Renderer far = Part(root, "Far", _far, _farT, mat, meshes);
            NearVerts += _near.Count; FarVerts += _far.Count; Plants += Count;
            if (!_detail) { s_watch.Stop(); return; }
            Renderer near = Part(root, "Near", _near, _nearT, mat, meshes);
            near.shadowCastingMode = ShadowCastingMode.On;
            // LODGroup goes by size on the screen: this size makes the change 200 m from the edge of the piece (60 degree lens,
            // LOD bias 2; nearer on the lower quality levels, further through a long lens)
            var lod = root.AddComponent<LODGroup>();
            lod.SetLODs(new[] { new LOD(NearHeight, new[] { near }), new LOD(0f, new[] { far }) });
            Vector3 size = _max - _min;
            lod.localReferencePoint = 0.5f * (_min + _max);
            lod.size = (200f + 0.5f * Mathf.Max(size.x, size.z)) * NearHeight * 0.57735f;
            s_watch.Stop();
        }

        const float NearHeight = 0.7f;

        Renderer Part(GameObject root, string name, List<Vert> v, List<int> t, Material mat, List<Mesh> meshes)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root.transform, false);
            Mesh m = ToMesh(root.name + "_" + name, v, t);
            meshes.Add(m);
            go.AddComponent<MeshFilter>().sharedMesh = m;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = true;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return r;
        }
    }
}
