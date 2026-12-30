using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SailSim
{
    /// <summary>What grows and lies on the islands and the land: trees, bushes, reeds, boulders.</summary>
    public partial class IslandManager
    {
        // ------------------------------------------------------------------ decorations

        sealed class PropBuilder
        {
            public readonly List<Vector3> v = new List<Vector3>();
            public readonly List<Vector3> n = new List<Vector3>();
            public readonly List<Color> c = new List<Color>();
            public readonly List<int> t = new List<int>();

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

        // the shapes of bushes and reeds once drew from the stream that also places them: these take the same number of
        // draws, so everything still stands where it always stood
        static void SkipBushDraws(ref SmallRng rng)
        {
            int lobes = 1 + (int)(rng.Next01() * 2.6f);
            for (int k = 40 + 43 * (lobes - 1); k > 0; k--) rng.NextU();
        }

        static void SkipReedDraws(ref SmallRng rng)
        {
            for (int k = 7 * (9 + (int)(rng.Next01() * 9f)); k > 0; k--) rng.NextU();
        }

        const int MaxNearVerts = 1200000;

        Material _leafMat;

        /// <summary>The material of everything with leaves, its fog as the terrain's.</summary>
        Material LeafMaterial()
        {
            FoliageBuilder.s_watch.Start();
            FoliageAtlas.Ensure();
            FoliageBuilder.s_watch.Stop();
            if (_leafMat == null)
            {
                Shader sh = Shader.Find("SailSim/Foliage");
                _leafMat = new Material(sh != null ? sh : Shader.Find("Legacy Shaders/Diffuse")) { name = "SailSimFoliage" };
            }
            UpdateLeafMaterial();
            return _leafMat;
        }

        void UpdateLeafMaterial()
        {
            if (_leafMat == null) return;
            _leafMat.SetColor(IdHorizon, horizonColor);
            _leafMat.SetFloat(IdFogStart, fogStart);
            _leafMat.SetFloat(IdFogEnd, Mathf.Max(fogStart + 1f, fogEnd));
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
            FoliageBuilder trees = new FoliageBuilder(true), low = new FoliageBuilder(true);
            float pineShare = isl.kind == IslandKind.Sandy ? 1f : isl.kind == IslandKind.Rocky ? 0.7f : 0.45f;
            float area = isl.radius * isl.radius * isl.stretch;

            // trees in clumps on the vegetated, gentle ground; never fewer than three on an island (a lone conifer on an
            // islet reads like a conical buoy). Their own budget (maxLookTrees), not the classic one.
            int want = isl.trees ? Mathf.Min(Mathf.RoundToInt(area * 0.006f * isl.treeDensity), 160) : 0;
            want = Mathf.Min(want, _lookTreesLeft);
            int placedTrees = 0;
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
                    float squat = isl.kind == IslandKind.Rocky ? 0.8f : 1f;                  // wind-bent, squat on bare rock
                    trees.Tree(b, q, conifer, scale, Scale(conifer ? isl.treeA : isl.treeB, shade), pick, SeaWind(h), pineShare, squat);
                    placedTrees++;
                }
            }
            if (placedTrees < 3)
            {
                trees = new FoliageBuilder(true);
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
                low.Bush(new Vector3(q.x - isl.cx, h - 0.1f, q.y - isl.cz), q, size, 0.55f * size + 0.3f, Scale(isl.grassB, shade));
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
                    low.Bush(new Vector3(q.x - isl.cx, h - 0.1f, q.y - isl.cz), q, size, size * tall * 1.3f, c);
                    SkipBushDraws(ref brng);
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

            trees.Finish("Trees_" + index, parent, LeafMaterial(), _objects, _meshes);
            low.Finish("Bushes_" + index, parent, LeafMaterial(), _objects, _meshes);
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

        /// <summary>How much the sea wind has shaped a tree standing h metres up on an island (0-1).</summary>
        static float SeaWind(float h) { return Mathf.Lerp(0.85f, 0.35f, Mathf.Clamp01(h / 25f)); }

        void BuildTrees(int index, Transform parent, ref int treesLeft)
        {
            Island isl = _islands[index];
            int want = Mathf.Min(Mathf.RoundToInt(isl.radius * isl.radius * isl.stretch * 0.0015f), 40);
            want = Mathf.Min(want, treesLeft);
            if (want <= 0) return;

            SmallRng rng = new SmallRng(MixSeed(settings.seed, 5000 + index));
            FoliageBuilder trees = new FoliageBuilder(true);
            int placedCount = 0;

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
                Color g = conifer ? new Color(0.12f, 0.30f, 0.14f) : new Color(0.22f, 0.50f, 0.15f);
                trees.Tree(b, new Vector2(wx, wz), conifer, scale, Scale(g, shade), pick, SeaWind(h), 0.5f);
                placedCount++;
            }

            treesLeft -= placedCount;
            trees.Finish("Trees_" + index, parent, LeafMaterial(), _objects, _meshes);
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
            // four pieces a tile, each with its own change from near to far; no boat comes near the ground beyond 250 m inland,
            // and on a thickly wooded map the detail ends when it has used its vertices (the tiles come nearest the water first)
            bool detail = t.near < 250f && FoliageBuilder.NearVerts < MaxNearVerts;
            var parts = new FoliageBuilder[4];
            for (int i = 0; i < 4; i++) parts[i] = new FoliageBuilder(detail);
            float pineShare = L.kind == IslandKind.Sandy ? 1f : L.kind == IslandKind.Rocky ? 0.7f : 0.4f;
            bool atSea = s.seas != null && s.seas.Length > 0;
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
                    float coast = (atSea ? 0.9f : 0.25f) * Mathf.Clamp01(1.1f + w / 90f);     // w is negative inland
                    LandPart(parts, p, o).Tree(b, p, conifer, scale, Scale(conifer ? L.treeA : L.treeB, shade), pick, coast, pineShare);
                    placed++;
                }
            }
            treesLeft -= placed;
            BuildLandBushes(t, o, parts);
            for (int i = 0; i < 4; i++) parts[i].Finish("LandTrees_" + t.i + "_" + t.j + "_" + i, parent, LeafMaterial(), _objects, _meshes);
        }

        static FoliageBuilder LandPart(FoliageBuilder[] parts, Vector2 p, Vector2 o)
        {
            return parts[(p.x - o.x >= 0.5f * LandTile ? 1 : 0) + (p.y - o.y >= 0.5f * LandTile ? 2 : 0)];
        }

        /// <summary>
        /// Bushes on a land tile (thick along the shore, in patches further in) and reeds along lake and river banks,
        /// into the tile's tree meshes. From streams of their own, so the trees are those they always were.
        /// </summary>
        void BuildLandBushes(LandTileInfo t, Vector2 o, FoliageBuilder[] parts)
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
                LandPart(parts, p, o).Bush(new Vector3(p.x - o.x, h - 0.1f, p.y - o.y), p, size, size * tall * 1.3f, c);
                SkipBushDraws(ref rng);
                placed++;
            }
            _landBushesLeft -= placed;

            // reeds: calm, low banks of lakes and rivers (not on rock), standing in the shallows and on the wet edge
            if (_landReedsLeft <= 0 || t.near > 60f || L.kind == IslandKind.Rocky) return;
            int reeds = Mathf.Min(Mathf.RoundToInt(70f * Mathf.Clamp01(L.veg + 0.3f)), _landReedsLeft), made = 0;
            Color reedCol = Color.Lerp(new Color(0.36f, 0.42f, 0.18f), L.grassB, 0.3f);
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
                float wide = rng.Range(1.2f, 2.8f);
                LandPart(parts, c0, o).Reeds(new Vector3(c0.x - o.x, Mathf.Max(h, -0.25f), c0.y - o.y), c0, wide, 1.75f + 0.25f * wide, reedCol);
                SkipReedDraws(ref rng);
                made++;
            }
            _landReedsLeft -= made;
        }
    }
}
