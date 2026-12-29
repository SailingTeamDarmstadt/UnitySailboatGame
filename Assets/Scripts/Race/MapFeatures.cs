using System;
using System.Collections.Generic;
using SailSim.Protocol;
using UnityEngine;

namespace SailSim
{
    /// <summary>
    /// A named natural place of a map, for instructions: a lake, a bay, an inlet, a headland, a river, a bend in it, a side
    /// arm, an island, a group of rocks, a passage between two islands, ... (MapGenerator records them, see
    /// MapGenerator.Features.cs). Positions are world (east, north) metres. The fields past <see cref="outline"/> are what
    /// the kind has (see <see cref="MapFeatures.ProtocolJson"/> for which).
    /// </summary>
    [Serializable]
    public class MapFeatureSpec
    {
        public string id;
        /// <summary>snake_case: lake, arm, bay, cove, inlet, headland, peninsula, coast, river, river_bend, side_arm,
        /// island, islet, rock, rocks, island_chain, island_group, sandbar, groyne_field, narrows, channel.</summary>
        public string kind;
        /// <summary>Words for instructions, unique on the map ("the long rocky island north-east of the start").</summary>
        public string description = "";
        /// <summary>The short name without the place ("long rocky island"), for paraphrases.</summary>
        public string name = "";
        public float x;
        public float z;
        /// <summary>Its outline (a closed polygon, east and north, without the first point repeated); empty for a point.</summary>
        public Vector2[] outline = new Vector2[0];

        public float length;      // m, along its longest axis
        public float width;       // m, across (a passage: its narrowest; a river: its mean width)
        public float depth;       // m, a bay's or inlet's reach in from its mouth
        public float height;      // m, an island's top
        /// <summary>deg (compass) or -1: a bay's opening, a headland's point, a river's flow, a coast's land side.</summary>
        public float bearing = -1f;
        public float angle;       // deg, how far a bend turns
        public float current;     // m/s, a river's current in mid-stream
        public int count;         // pieces: rocks of a group, islands of a chain, groynes of a field
        /// <summary>A line: a bay's mouth (2 points), a passage's ends (2), a side arm's entrances (2), a river's centre
        /// line, a coast's shore line.</summary>
        public Vector2[] line = new Vector2[0];
        /// <summary>Points: a headland's tip, a bend's apex; a river's upstream and downstream ends.</summary>
        public Vector2[] points = new Vector2[0];
        public string side = "";  // a bend's turn (left/right going downstream), an island's look (rocky, sandy, ...)
        public string bank = "";  // a bank or shore by compass ("north"), for bends (inside), side arms, groyne fields
        /// <summary>A passage's sides: feature ids, or "shore".</summary>
        public string[] between = new string[0];
    }

    /// <summary>Reports a map's features to protocol clients, and the geometry the generator uses to find them.</summary>
    public static class MapFeatures
    {
        /// <summary>
        /// loaded.features: one object per feature, always {id, kind, description, name, east, north, outline}, plus what
        /// its kind has:
        /// lake: length, width; arm, bay, cove, inlet: mouth [[e,n],[e,n]], opens_to (deg), depth, width;
        /// headland, peninsula: tip [e,n], points_to (deg), length, width; coast: land_side (deg), shore [[e,n],...];
        /// river: centerline, flow (deg downstream, null in still water), current (m/s), width, upstream and downstream
        /// [e,n] (null in still water), ends; river_bend: apex, turn (left / right going downstream, null in still water),
        /// angle, inside_bank; side_arm: entrances, bank, length, width; narrows, channel: ends, width, between;
        /// groyne_field: bank, count, length; island, islet, rock, rocks, island_chain, island_group, sandbar: length,
        /// width, height, look, count.
        /// </summary>
        public static List<object> ProtocolJson(RaceMapDefinition map)
        {
            var list = new List<object>();
            if (map == null || map.features == null) return list;
            foreach (MapFeatureSpec f in map.features)
            {
                if (f == null) continue;
                var o = new JsonObject().Add("id", f.id).Add("kind", f.kind).Add("description", f.description).Add("name", f.name)
                    .Add("east", R1(f.x)).Add("north", R1(f.z)).Add("outline", Pts(f.outline));
                switch (f.kind)
                {
                    case "lake":
                        o.Add("length", R1(f.length)).Add("width", R1(f.width));
                        break;
                    case "arm": case "bay": case "cove": case "inlet":
                        o.Add("mouth", Pts(f.line)).Add("opens_to", Deg(f.bearing)).Add("depth", R1(f.depth)).Add("width", R1(f.width));
                        break;
                    case "headland": case "peninsula":
                        o.Add("tip", f.points.Length > 0 ? Pt(f.points[0]) : null).Add("points_to", Deg(f.bearing))
                         .Add("length", R1(f.length)).Add("width", R1(f.width));
                        break;
                    case "coast":
                        o.Add("land_side", Deg(f.bearing)).Add("shore", Pts(f.line));
                        break;
                    case "river":
                        bool flows = f.bearing >= 0f;
                        o.Add("centerline", Pts(f.line)).Add("flow", Deg(f.bearing)).Add("current", Math.Round(f.current, 2))
                         .Add("width", R1(f.width))
                         .Add("upstream", flows && f.points.Length > 1 ? Pt(f.points[0]) : null)
                         .Add("downstream", flows && f.points.Length > 1 ? Pt(f.points[1]) : null)
                         .Add("ends", Pts(f.points));
                        break;
                    case "river_bend":
                        o.Add("apex", f.points.Length > 0 ? Pt(f.points[0]) : null).Add("turn", f.side.Length > 0 ? f.side : null)
                         .Add("angle", Mathf.Round(f.angle)).Add("inside_bank", f.bank);
                        break;
                    case "side_arm":
                        o.Add("entrances", Pts(f.line)).Add("bank", f.bank).Add("length", R1(f.length)).Add("width", R1(f.width));
                        break;
                    case "narrows": case "channel":
                        o.Add("ends", Pts(f.line)).Add("width", R1(f.width)).Add("between", new List<object>(f.between));
                        break;
                    case "groyne_field":
                        o.Add("bank", f.bank).Add("count", f.count).Add("length", R1(f.length));
                        break;
                    case "shoal":   // type bank, reef, spit, river_bank; outline: shallower than 2 m
                        o.Add("type", f.side).Add("least_depth", Math.Round(f.depth, 1)).Add("length", R1(f.length)).Add("width", R1(f.width))
                         .Add(f.side == "spit" ? "points_to" : "axis", Deg(f.bearing))
                         .Add("tip", f.side == "spit" && f.points.Length > 0 ? Pt(f.points[0]) : null)
                         .Add("rocks_awash", f.count).Add("marked_by", new List<object>(f.between));
                        break;
                    default:   // island, islet, rock, rocks, island_chain, island_group, sandbar
                        o.Add("length", R1(f.length)).Add("width", R1(f.width)).Add("height", R1(f.height))
                         .Add("look", f.side.Length > 0 ? f.side : null).Add("count", f.count);
                        break;
                }
                list.Add(o);
            }
            return list;
        }

        static double R1(float v) { return Math.Round(v, 1); }
        static object Deg(float b) { return b < 0f ? null : (object)Mathf.Round(b); }
        static List<object> Pt(Vector2 p) { return new List<object> { R1(p.x), R1(p.y) }; }

        static List<object> Pts(Vector2[] ps)
        {
            var l = new List<object>(ps != null ? ps.Length : 0);
            if (ps != null) foreach (Vector2 p in ps) l.Add(Pt(p));
            return l;
        }

        // ================================================================== geometry

        /// <summary>One connected piece of a grid mask: its outline (cell centres, simplified), area and centroid.</summary>
        public class Piece
        {
            public List<Vector2> outline;
            public float area;
            public Vector2 centroid;
            public Rect bounds;
        }

        /// <summary>
        /// The connected pieces (8-neighbours) of the cells of box where inside holds, sampled at cell centres, each with
        /// its outer outline traced and simplified to about a cell. Pieces of fewer than minCells cells are left out.
        /// </summary>
        public static List<Piece> Pieces(Func<float, float, bool> inside, Rect box, float cell, int minCells = 1, Vector2? seed = null)
        {
            int nx = Mathf.Max(1, Mathf.CeilToInt(box.width / cell)), ny = Mathf.Max(1, Mathf.CeilToInt(box.height / cell));
            var grid = new bool[nx * ny];
            for (int j = 0; j < ny; j++)
            {
                float z = box.yMin + (j + 0.5f) * cell;
                for (int i = 0; i < nx; i++) grid[j * nx + i] = inside(box.xMin + (i + 0.5f) * cell, z);
            }
            return PiecesOf(grid, nx, ny, box.xMin, box.yMin, cell, minCells, seed);
        }

        public static List<Piece> PiecesOf(bool[] grid, int nx, int ny, float x0, float z0, float cell, int minCells, Vector2? seed)
        {
            var label = new int[nx * ny];
            var pieces = new List<Piece>();
            var stack = new Stack<int>();
            int seedCell = -1;
            if (seed.HasValue)
            {
                int si = Mathf.FloorToInt((seed.Value.x - x0) / cell), sj = Mathf.FloorToInt((seed.Value.y - z0) / cell);
                if (si >= 0 && sj >= 0 && si < nx && sj < ny && grid[sj * nx + si]) seedCell = sj * nx + si;
                else return pieces;
            }
            int next = 0;
            for (int start = 0; start < grid.Length; start++)
            {
                int s0 = seedCell >= 0 ? seedCell : start;
                if (!grid[s0] || label[s0] != 0) { if (seedCell >= 0) break; continue; }
                next++;
                int cells = 0;
                float sx = 0f, sz = 0f;
                int minI = nx, maxI = -1, minJ = ny, maxJ = -1;
                label[s0] = next;
                stack.Push(s0);
                while (stack.Count > 0)
                {
                    int c = stack.Pop();
                    int ci = c % nx, cj = c / nx;
                    cells++;
                    sx += ci; sz += cj;
                    minI = Mathf.Min(minI, ci); maxI = Mathf.Max(maxI, ci); minJ = Mathf.Min(minJ, cj); maxJ = Mathf.Max(maxJ, cj);
                    for (int dj = -1; dj <= 1; dj++)
                        for (int di = -1; di <= 1; di++)
                        {
                            int ni = ci + di, nj = cj + dj;
                            if ((di == 0 && dj == 0) || ni < 0 || nj < 0 || ni >= nx || nj >= ny) continue;
                            int q = nj * nx + ni;
                            if (grid[q] && label[q] == 0) { label[q] = next; stack.Push(q); }
                        }
                }
                if (cells >= minCells)
                {
                    List<Vector2> ring = Trace(label, next, nx, ny, x0, z0, cell);
                    pieces.Add(new Piece
                    {
                        outline = Simplify(ring, 0.75f * cell),
                        area = cells * cell * cell,
                        centroid = new Vector2(x0 + (sx / cells + 0.5f) * cell, z0 + (sz / cells + 0.5f) * cell),
                        bounds = Rect.MinMaxRect(x0 + minI * cell, z0 + minJ * cell, x0 + (maxI + 1) * cell, z0 + (maxJ + 1) * cell),
                    });
                }
                if (seedCell >= 0) break;
            }
            return pieces;
        }

        // clockwise with y up: N, NE, E, SE, S, SW, W, NW
        static readonly int[] DI = { 0, 1, 1, 1, 0, -1, -1, -1 };
        static readonly int[] DJ = { 1, 1, 0, -1, -1, -1, 0, 1 };

        /// <summary>Moore-neighbour trace of the outer boundary of the cells labelled lab (cell centres, in order).</summary>
        static List<Vector2> Trace(int[] label, int lab, int nx, int ny, float x0, float z0, float cell)
        {
            int start = -1;
            for (int c = 0; c < label.Length && start < 0; c++) if (label[c] == lab) start = c;
            var pts = new List<Vector2>();
            int si = start % nx, sj = start / nx;
            Func<int, int, bool> In = (i, j) => i >= 0 && j >= 0 && i < nx && j < ny && label[j * nx + i] == lab;
            int ci = si, cj = sj;
            int back = 6;                    // the backtrack: west of the start (raster order: nothing west of it or below)
            int firstNext = -1;
            for (int guard = 0; guard < 4 * label.Length + 8; guard++)
            {
                pts.Add(new Vector2(x0 + (ci + 0.5f) * cell, z0 + (cj + 0.5f) * cell));
                int found = -1, prev = back;
                for (int k = 1; k <= 8; k++)
                {
                    int d = (back + k) & 7;
                    if (In(ci + DI[d], cj + DJ[d])) { found = d; break; }
                    prev = d;
                }
                if (found < 0) break;        // a single cell
                if (ci == si && cj == sj)
                {
                    if (firstNext < 0) firstNext = found;
                    else if (found == firstNext) { pts.RemoveAt(pts.Count - 1); break; }
                }
                int bi = ci + DI[prev], bj = cj + DJ[prev];      // the last cell looked at before the one found
                ci += DI[found]; cj += DJ[found];
                back = 6;
                for (int d = 0; d < 8; d++) if (ci + DI[d] == bi && cj + DJ[d] == bj) { back = d; break; }
            }
            return pts;
        }

        /// <summary>Douglas-Peucker on a closed ring.</summary>
        public static List<Vector2> Simplify(List<Vector2> ring, float tol)
        {
            if (ring.Count <= 4) return new List<Vector2>(ring);
            // split at the point farthest from the first
            int far = 0;
            float best = -1f;
            for (int i = 1; i < ring.Count; i++)
            {
                float d = (ring[i] - ring[0]).sqrMagnitude;
                if (d > best) { best = d; far = i; }
            }
            var a = ring.GetRange(0, far + 1);
            var b = ring.GetRange(far, ring.Count - far);
            b.Add(ring[0]);
            var ra = Rdp(a, tol);
            var rb = Rdp(b, tol);
            ra.RemoveAt(ra.Count - 1);
            rb.RemoveAt(rb.Count - 1);
            ra.AddRange(rb);
            return ra;
        }

        public static List<Vector2> Rdp(List<Vector2> p, float tol)
        {
            var keep = new bool[p.Count];
            keep[0] = keep[p.Count - 1] = true;
            var st = new Stack<Vector2Int>();
            st.Push(new Vector2Int(0, p.Count - 1));
            while (st.Count > 0)
            {
                Vector2Int s = st.Pop();
                float dm = -1f;
                int im = -1;
                for (int i = s.x + 1; i < s.y; i++)
                {
                    float d = MapGeom.SegDist(p[i], p[s.x], p[s.y]);
                    if (d > dm) { dm = d; im = i; }
                }
                if (im >= 0 && dm > tol)
                {
                    keep[im] = true;
                    st.Push(new Vector2Int(s.x, im));
                    st.Push(new Vector2Int(im, s.y));
                }
            }
            var r = new List<Vector2>();
            for (int i = 0; i < p.Count; i++) if (keep[i]) r.Add(p[i]);
            return r;
        }

        /// <summary>Signed area of a ring (&gt; 0 counter-clockwise, east-north).</summary>
        public static float Area(IList<Vector2> r)
        {
            float a = 0f;
            for (int i = 0; i < r.Count; i++)
            {
                Vector2 p = r[i], q = r[(i + 1) % r.Count];
                a += p.x * q.y - q.x * p.y;
            }
            return 0.5f * a;
        }

        public static Vector2 Centroid(IList<Vector2> r)
        {
            float a = 0f, cx = 0f, cz = 0f;
            for (int i = 0; i < r.Count; i++)
            {
                Vector2 p = r[i], q = r[(i + 1) % r.Count];
                float c = p.x * q.y - q.x * p.y;
                a += c; cx += (p.x + q.x) * c; cz += (p.y + q.y) * c;
            }
            if (Mathf.Abs(a) < 1e-3f)
            {
                Vector2 m = Vector2.zero;
                foreach (Vector2 p in r) m += p;
                return r.Count > 0 ? m / r.Count : m;
            }
            return new Vector2(cx / (3f * a), cz / (3f * a));
        }

        public static bool Contains(IList<Vector2> r, Vector2 p)
        {
            bool inside = false;
            for (int i = 0, j = r.Count - 1; i < r.Count; j = i++)
            {
                if ((r[i].y > p.y) != (r[j].y > p.y) && p.x < (r[j].x - r[i].x) * (p.y - r[i].y) / (r[j].y - r[i].y) + r[i].x)
                    inside = !inside;
            }
            return inside;
        }

        /// <summary>Indices of the convex hull of a ring's points, in the ring's own order.</summary>
        public static List<int> HullIndices(IList<Vector2> r)
        {
            int n = r.Count;
            var idx = new List<int>();
            for (int i = 0; i < n; i++) idx.Add(i);
            idx.Sort((a, b) => r[a].x != r[b].x ? r[a].x.CompareTo(r[b].x) : r[a].y.CompareTo(r[b].y));
            var h = new List<int>();
            for (int pass = 0; pass < 2; pass++)
            {
                int start = h.Count;
                for (int k = 0; k < n; k++)
                {
                    int i = pass == 0 ? idx[k] : idx[n - 1 - k];
                    while (h.Count >= start + 2 && Cross(r[h[h.Count - 2]], r[h[h.Count - 1]], r[i]) <= 0f) h.RemoveAt(h.Count - 1);
                    h.Add(i);
                }
                h.RemoveAt(h.Count - 1);
            }
            var set = new HashSet<int>(h);
            var ordered = new List<int>();
            for (int i = 0; i < n; i++) if (set.Contains(i)) ordered.Add(i);
            return ordered;
        }

        static float Cross(Vector2 o, Vector2 a, Vector2 b) { return (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x); }

        /// <summary>A pocket of a ring: the part of it between two hull points that are not neighbours on the ring, and the
        /// hull edge across (the mouth).</summary>
        public class Pocket
        {
            public List<Vector2> ring;       // the ring from mouth end to mouth end (the mouth closes it)
            public Vector2 a, b;             // the mouth
            public Vector2 deepest;          // the ring point farthest from the mouth
            public float depth, area;
        }

        public static List<Pocket> Pockets(IList<Vector2> r, float minDepth)
        {
            var res = new List<Pocket>();
            if (r.Count < 4) return res;
            List<int> h = HullIndices(r);
            int n = r.Count;
            for (int k = 0; k < h.Count; k++)
            {
                int i = h[k], j = h[(k + 1) % h.Count];
                int span = (j - i + n) % n;
                if (span < 2) continue;
                var ring = new List<Vector2>();
                float dm = 0f;
                Vector2 deep = r[i];
                for (int s = 0; s <= span; s++)
                {
                    Vector2 p = r[(i + s) % n];
                    ring.Add(p);
                    float d = MapGeom.SegDist(p, r[i], r[j]);
                    if (d > dm) { dm = d; deep = p; }
                }
                if (dm < minDepth) continue;
                res.Add(new Pocket { ring = ring, a = r[i], b = r[j], deepest = deep, depth = dm, area = Mathf.Abs(Area(ring)) });
            }
            return res;
        }

        /// <summary>Length and width of a point set along its principal axis (axis: unit, east-north).</summary>
        public static void Extent(IList<Vector2> pts, out float length, out float width, out Vector2 axis)
        {
            Vector2 c = Vector2.zero;
            foreach (Vector2 p in pts) c += p;
            c /= Mathf.Max(1, pts.Count);
            float sxx = 0f, szz = 0f, sxz = 0f;
            foreach (Vector2 p in pts) { Vector2 d = p - c; sxx += d.x * d.x; szz += d.y * d.y; sxz += d.x * d.y; }
            float ang = 0.5f * Mathf.Atan2(2f * sxz, sxx - szz);
            axis = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
            Vector2 v = new Vector2(-axis.y, axis.x);
            float u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue;
            foreach (Vector2 p in pts)
            {
                float pu = Vector2.Dot(p - c, axis), pv = Vector2.Dot(p - c, v);
                u0 = Mathf.Min(u0, pu); u1 = Mathf.Max(u1, pu); v0 = Mathf.Min(v0, pv); v1 = Mathf.Max(v1, pv);
            }
            length = Mathf.Max(0f, u1 - u0);
            width = Mathf.Max(0f, v1 - v0);
        }

        /// <summary>Closest points of two rings (vertex to segment, both ways): distance, and the points on a and b.</summary>
        public static float Gap(IList<Vector2> a, IList<Vector2> b, out Vector2 pa, out Vector2 pb)
        {
            float best = float.MaxValue;
            pa = pb = Vector2.zero;
            for (int pass = 0; pass < 2; pass++)
            {
                IList<Vector2> p = pass == 0 ? a : b, q = pass == 0 ? b : a;
                for (int i = 0; i < p.Count; i++)
                    for (int j = 0; j < q.Count; j++)
                    {
                        Vector2 s0 = q[j], s1 = q[(j + 1) % q.Count];
                        Vector2 ab = s1 - s0;
                        float l2 = ab.sqrMagnitude;
                        float t = l2 < 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(p[i] - s0, ab) / l2);
                        Vector2 c = s0 + t * ab;
                        float d = (p[i] - c).sqrMagnitude;
                        if (d < best)
                        {
                            best = d;
                            if (pass == 0) { pa = p[i]; pb = c; } else { pa = c; pb = p[i]; }
                        }
                    }
            }
            return Mathf.Sqrt(best);
        }
    }

    /// <summary>Small geometry helpers shared by the features code.</summary>
    static class MapGeom
    {
        public static float SegDist(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float l2 = ab.sqrMagnitude;
            float t = l2 < 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, ab) / l2);
            return (p - (a + t * ab)).magnitude;
        }
    }
}
