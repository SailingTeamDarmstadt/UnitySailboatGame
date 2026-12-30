using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace SailSim
{
    /// <summary>The kind of water of a generated map and the land round it.</summary>
    public enum MapSetting
    {
        Open = 0,    // open water with islands
        Lake = 1,    // a lake of any shape (oval, long and narrow, lobed, with arms and bays), land all round, islands in it
        River = 2,   // a river (narrow to wide, straight to meandering) with islands, sandbars, side arms and groynes
        Coast = 3,   // land on one side (bays, headlands, inlets), the open sea on the other, islands offshore
        Any = 4      // one of the others, chosen by the seed
    }

    /// <summary>What <see cref="MapGenerator"/> makes. The same parameters and seed always give the same map.</summary>
    [Serializable]
    public class MapGenParams
    {
        public const float MinArea = 500f, MaxArea = 2000f;

        /// <summary>The water: open sea, a lake, a river or a coast.</summary>
        public MapSetting setting = MapSetting.Open;
        /// <summary>
        /// Side of the map area, m: a square centred on the origin that holds the islands, shoals, landmarks and buoys.
        /// Water and land go on beyond it as scenery. Amounts are per km2, so a larger area holds more, not larger, things.
        /// </summary>
        public float areaSize = 1000f;
        /// <summary>0 = none, 1 = crowded: islands on open water, lakes and coasts; in a river islands, sandbars and groynes.</summary>
        public float islands = 0.5f;
        /// <summary>Built things: lighthouses, piers and jetties, fish farms, moored boats, breakwaters, houses, bridges, ... 0 = none, 1 = plenty.</summary>
        public float landmarks = 0.5f;
        /// <summary>
        /// Shallows under the water, always with the marks that warn of them (IALA): banks and reefs in open water
        /// (isolated danger marks on small ones, cardinals round larger ones), spits running out from the shore
        /// (a cardinal off the tip), banks along a river (lateral marks on their channel side). 0 = none, 1 = plenty.
        /// </summary>
        public float shoals = 0.5f;
        /// <summary>
        /// Navigation marks and other buoys: lateral marks along rivers and narrows, cardinal marks round dangers, safe
        /// water and special marks, moorings, fishing floats, channel poles. 0 = none, 1 = plenty.
        /// </summary>
        public float navMarks = 0.5f;
        /// <summary>The river's current, times the one drawn from the seed (at most 0.75 m/s in mid-stream at 1): 0 = still water, up to 2.</summary>
        public float current = 1f;
        /// <summary>Arcade boat (like Island Sprint) or the realistic one (like Archipelago). Does not change the map.</summary>
        public bool arcade = true;

        public MapGenParams Clone() { return (MapGenParams)MemberwiseClone(); }

        static float Clean(float v, float def, float min, float max) { return float.IsNaN(v) ? def : Mathf.Clamp(v, min, max); }

        public void Sanitize()
        {
            areaSize = Clean(areaSize, 1000f, MinArea, MaxArea);
            islands = Clean(islands, 0.5f, 0f, 1f);
            landmarks = Clean(landmarks, 0.5f, 0f, 1f);
            shoals = Clean(shoals, 0.5f, 0f, 1f);
            navMarks = Clean(navMarks, 0.5f, 0f, 1f);
            current = Clean(current, 1f, 0f, 2f);
            if (!Enum.IsDefined(typeof(MapSetting), setting)) setting = MapSetting.Open;
        }

        public static bool TryParseSetting(string name, out MapSetting s)
        {
            string n = (name ?? "").Trim().ToLowerInvariant().Replace("-", "").Replace("_", "");
            switch (n)
            {
                case "": case "open": case "sea": case "openwater": s = MapSetting.Open; return true;
                case "lake": s = MapSetting.Lake; return true;
                case "river": s = MapSetting.River; return true;
                case "coast": case "coastal": s = MapSetting.Coast; return true;
                case "any": s = MapSetting.Any; return true;
            }
            s = MapSetting.Open;
            return false;
        }

        public static string SettingName(MapSetting s)
        {
            switch (s)
            {
                case MapSetting.Lake: return "lake";
                case MapSetting.River: return "river";
                case MapSetting.Coast: return "coast";
                case MapSetting.Any: return "any";
            }
            return "open";
        }
    }

    /// <summary>
    /// Random maps from a seed, for collecting data and for training and evaluating controllers.
    /// Deterministic: <c>Generate(seed, p)</c> always returns the same map (no UnityEngine.Random, no time).
    ///
    /// The map comes first and knows nothing of courses or tasks: the water of its setting in and round a square map
    /// area, islands in clusters, their looks, landmarks, shoals, and the buoys that mark what is there. Then a start
    /// in open water. Whoever uses the map sets the task in it (a course, goals, buoys: the protocol's inline scenarios).
    /// Every map is checked on a 4 m grid over the terrain the game uses: enough of the area must be one connected
    /// stretch of navigable water. A layout that fails is drawn again; a thing that would cut water off is left out.
    /// </summary>
    public static partial class MapGenerator
    {
        /// <summary>Bumped whenever the same seed and parameters give a different map.</summary>
        public const int Version = 5;
        public const int MaxAttempts = 100;
        /// <summary>m: shallower water counts as land in the checks (3 m, the bot's limit on flat water, + 1.5 m waves).</summary>
        public const float Shallow = 4.5f;

        public static RaceMapDefinition Generate(int seed, MapGenParams p = null)
        {
            int attempts;
            return Generate(seed, p, out attempts);
        }

        /// <summary>As <see cref="Generate(int, MapGenParams)"/>; attempts = how many layouts were drawn (diagnostics).</summary>
        public static RaceMapDefinition Generate(int seed, MapGenParams p, out int attempts)
        {
            p = p != null ? p.Clone() : new MapGenParams();
            p.Sanitize();
            attempts = 0;
            for (int attempt = 0; attempt < MaxAttempts; attempt++)
            {
                attempts++;
                RaceMapDefinition m = new Builder(seed, attempt, p).Build();
                if (m != null) return m;
            }
            // nothing fitted: the same setting without islands
            MapGenParams open = p.Clone();
            open.islands = 0f;
            for (int attempt = MaxAttempts; attempt < 2 * MaxAttempts; attempt++)
            {
                attempts++;
                RaceMapDefinition m = new Builder(seed, attempt, open).Build();
                if (m != null) return m;
            }
            throw new InvalidOperationException("MapGenerator: no valid map for seed " + seed);
        }

        /// <summary>
        /// Null when a map is fit to sail, else what is wrong. A map with a course: every leg can be sailed and every
        /// mark rounded. A generated map without one: enough connected navigable water, the start in it.
        /// </summary>
        public static string Check(RaceMapDefinition map, float shallow = Shallow)
        {
            var field = new IslandManager.Field(map.islands, map.seabedDepth, map.land);
            if ((map.course == null || map.course.Length == 0) && map.areaSize > 0f)
            {
                Grid area = Grid.ForArea(map.Area, field, shallow);
                StampMarks(area, map);
                StampSolidHazards(area, map);
                StampLandmarks(area, map);
                return CheckWater(area.FindWater(), map, map.startSlots);
            }
            var plan = CoursePlan.FromMap(map);
            if (plan == null) return "course needs a start line first and a finish line last";
            var grid = Grid.ForMap(map, field, shallow, 120f);
            StampMarks(grid, map);
            StampSolidHazards(grid, map);
            StampLandmarks(grid, map);
            return CheckCourse(grid, field, plan, map.startSlots);
        }

        /// <summary>Least share of the map area that must be one connected stretch of navigable water.</summary>
        static float MinWaterShare(string setting)
        {
            switch (setting)
            {
                case "river": return 0.04f;
                case "lake": return 0.25f;
                case "coast": return 0.3f;
            }
            return 0.45f;
        }

        /// <summary>The map area's navigable water: enough of it, a river open from end to end, the start (if any) in it.</summary>
        static string CheckWater(Water w, RaceMapDefinition map, Vector2[] slots)
        {
            float need = MinWaterShare(map.setting);
            if (w.Share < need)
                return string.Format(System.Globalization.CultureInfo.InvariantCulture, "only {0:0.00} of the map area is connected navigable water (needs {1:0.00})", w.Share, need);
            if (map.setting == "river" && map.land != null && map.land.channels.Length > 0)
            {
                // the stretch of the river through the middle of the area: water at both its ends
                LandChannel ch = map.land.channels[0];
                Rect inner = map.Area;
                int mid = 0;
                for (int i = 1; i < ch.points.Length; i++) if (ch.points[i].sqrMagnitude < ch.points[mid].sqrMagnitude) mid = i;
                int a = mid, b = mid;
                while (a > 0 && inner.Contains(ch.points[a - 1])) a--;
                while (b < ch.points.Length - 1 && inner.Contains(ch.points[b + 1])) b++;
                if (!w.Near(ch.points[a], ch.halfWidths[a]) || !w.Near(ch.points[b], ch.halfWidths[b])) return "the river is blocked";
            }
            if (slots != null)
                for (int i = 0; i < slots.Length; i++) if (!w.In(slots[i])) return "start slot " + i + " is not in the navigable water";
            return null;
        }

        /// <summary>The course in words (canonical wording); see <see cref="CourseInstruction"/>.</summary>
        public static string Instruction(RaceMapDefinition map)
        {
            return CourseInstruction.Text(map, 0);
        }

        // ================================================================== geometry helpers

        public static Vector2 Dir(float bearingDeg)
        {
            float a = bearingDeg * Mathf.Deg2Rad;
            return new Vector2(Mathf.Sin(a), Mathf.Cos(a));
        }

        internal static float Bearing(Vector2 v)
        {
            return Mathf.Repeat(Mathf.Atan2(v.x, v.y) * Mathf.Rad2Deg, 360f);
        }

        /// <summary>Starboard of a direction (x = east, y = north).</summary>
        public static Vector2 RightOf(Vector2 d) { return new Vector2(d.y, -d.x); }

        internal static float SegDist(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float l2 = ab.sqrMagnitude;
            float t = l2 < 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, ab) / l2);
            return (p - (a + t * ab)).magnitude;
        }

        static readonly string[] CompassNames = { "north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west" };

        internal static string Compass(float bearing)
        {
            int i = Mathf.RoundToInt(Mathf.Repeat(bearing, 360f) / 45f) % 8;
            return CompassNames[i];
        }

        static uint Mix(int seed, int salt)
        {
            unchecked
            {
                uint h = (uint)seed * 2654435761u ^ ((uint)salt + 0x7F4A7C15u) * 2246822519u;
                h ^= h >> 15;
                h *= 2246822519u;
                h ^= h >> 13;
                h *= 3266489917u;
                h ^= h >> 16;
                return h;
            }
        }

        /// <summary>Smooth 1-D value noise in [0, 1].</summary>
        static float Noise1(float x, int seed)
        {
            int i = Mathf.FloorToInt(x);
            float f = x - i;
            f = f * f * (3f - 2f * f);
            float a = (Mix(seed, i) & 0xFFFFFF) / 16777215f, b = (Mix(seed, i + 1) & 0xFFFFFF) / 16777215f;
            return a + (b - a) * f;
        }

        // ================================================================== the course as points

        /// <summary>
        /// The course as a polyline: points[0] the middle of the start line, then one point per
        /// rounding mark or gate, last the middle of the finish line.
        /// </summary>
        sealed class CoursePlan
        {
            public readonly List<Vector2> points = new List<Vector2>();
            public readonly List<WaypointKind> kinds = new List<WaypointKind>();
            public readonly List<float> lineHalf = new List<float>();     // half length of start / gate / finish lines
            public readonly List<Vector2> lineAxis = new List<Vector2>(); // unit, along the line

            public int Legs { get { return points.Count - 1; } }
            public Vector2 LegDir(int i) { return (points[i + 1] - points[i]).normalized; }
            public float LegLength(int i) { return (points[i + 1] - points[i]).magnitude; }

            /// <summary>Where a boat goes to pass the waypoint: a rounding mark's outside, a line's middle.</summary>
            public Vector2 PassPoint(int i, float off)
            {
                WaypointKind k = kinds[i];
                if (k != WaypointKind.RoundPort && k != WaypointKind.RoundStarboard) return points[i];
                return points[i] + off * Outside(i);
            }

            public Vector2 Outside(int i)
            {
                Vector2 a = (points[i] - points[i - 1]).normalized;
                Vector2 b = (points[i + 1] - points[i]).normalized;
                Vector2 d = a - b;
                if (d.sqrMagnitude < 0.01f) d = kinds[i] == WaypointKind.RoundPort ? RightOf(a) : -RightOf(a);
                return d.normalized;
            }

            public static CoursePlan FromMap(RaceMapDefinition map)
            {
                if (map.course == null || map.course.Length < 2) return null;
                if (map.course[0].kind != WaypointKind.StartLine || map.course[map.course.Length - 1].kind != WaypointKind.FinishLine) return null;
                var plan = new CoursePlan();
                foreach (CourseWaypoint wp in map.course)
                {
                    MarkSpec a = map.FindMark(wp.markA);
                    if (a == null) return null;
                    Vector2 pa = a.Position;
                    if (wp.IsLine)
                    {
                        MarkSpec b = map.FindMark(wp.markB);
                        if (b == null) return null;
                        Vector2 pb = b.Position;
                        plan.points.Add(0.5f * (pa + pb));
                        plan.lineHalf.Add(0.5f * (pb - pa).magnitude);
                        plan.lineAxis.Add((pb - pa).normalized);
                    }
                    else
                    {
                        plan.points.Add(pa);
                        plan.lineHalf.Add(0f);
                        plan.lineAxis.Add(Vector2.zero);
                    }
                    plan.kinds.Add(wp.kind);
                }
                return plan;
            }
        }

        // ================================================================== the checking grid

        /// <summary>The largest connected stretch of navigable water on a grid (a boat's room, 8 m, from anything blocked).</summary>
        sealed class Water
        {
            public Grid grid;
            public bool[] open, main;      // per cell: room for a boat; and part of the largest stretch
            public int count;              // cells in main
            public float Share { get { return count / (float)main.Length; } }
            public bool In(Vector2 p) { int k = grid.Index(p); return k >= 0 && main[k]; }
            /// <summary>Whether any of it lies within r of p.</summary>
            public bool Near(Vector2 p, float r)
            {
                for (float x = -r; x <= r; x += Grid.Cell)
                    for (float z = -r; z <= r; z += Grid.Cell)
                        if (x * x + z * z <= r * r && In(p + new Vector2(x, z))) return true;
                return false;
            }
        }

        /// <summary>Blocked cells (land or shallows, solid hazards, marks) on a 4 m grid, and A* across it.</summary>
        sealed class Grid
        {
            public const float Cell = 4f;
            readonly Vector2 _origin;
            readonly int _w, _h;
            bool[] _blocked;
            readonly float[] _g;
            readonly int[] _closed, _seen;
            int _search;
            readonly List<int> _heapIdx = new List<int>();
            readonly List<float> _heapKey = new List<float>();

            Grid(Rect r, IslandManager.Field field, float shallow)
            {
                _origin = new Vector2(r.xMin, r.yMin);
                _w = Mathf.Max(2, Mathf.CeilToInt(r.width / Cell));
                _h = Mathf.Max(2, Mathf.CeilToInt(r.height / Cell));
                int n = _w * _h;
                _blocked = new bool[n];
                _g = new float[n];
                _closed = new int[n];
                _seen = new int[n];
                for (int j = 0; j < _h; j++)
                    for (int i = 0; i < _w; i++)
                    {
                        Vector2 p = Centre(i, j);
                        _blocked[j * _w + i] = field.Depth(p.x, p.y) < shallow;
                    }
            }

            public static Grid ForArea(Rect area, IslandManager.Field field, float shallow) { return new Grid(area, field, shallow); }

            /// <summary>The grid round a map's course marks and start slots (whatever other marks it has).</summary>
            public static Grid ForMap(RaceMapDefinition map, IslandManager.Field field, float shallow, float margin)
            {
                float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
                Action<Vector2> grow = p =>
                {
                    x0 = Mathf.Min(x0, p.x); x1 = Mathf.Max(x1, p.x);
                    z0 = Mathf.Min(z0, p.y); z1 = Mathf.Max(z1, p.y);
                };
                var used = new HashSet<string>();
                foreach (CourseWaypoint wp in map.course) { if (wp.markA != null) used.Add(wp.markA); if (wp.markB != null) used.Add(wp.markB); }
                foreach (MarkSpec m in map.marks) if (used.Contains(m.id)) grow(m.Position);
                foreach (Vector2 s in map.startSlots) grow(s);
                return new Grid(Rect.MinMaxRect(x0 - margin, z0 - margin, x1 + margin, z1 + margin), field, shallow);
            }

            public int Width { get { return _w; } }
            public int Height { get { return _h; } }

            /// <summary>The cell p is in, or -1 off the grid.</summary>
            public int Index(Vector2 p)
            {
                int i, j;
                return ToCell(p, out i, out j) ? j * _w + i : -1;
            }

            public Vector2 CentreOf(int k) { return Centre(k % _w, k / _w); }

            static readonly int[] RoomI = { 0, 1, -1, 0, 0, 1, 1, -1, -1, 2, -2, 0, 0 }, RoomJ = { 0, 0, 0, 1, -1, 1, -1, 1, -1, 0, 0, 2, -2 };

            /// <summary>The navigable water as the grid stands now.</summary>
            public Water FindWater()
            {
                int n = _w * _h;
                var w = new Water { grid = this, open = new bool[n], main = new bool[n] };
                for (int k = 0; k < n; k++) w.open[k] = true;
                for (int j = 0; j < _h; j++)
                    for (int i = 0; i < _w; i++)
                    {
                        if (!_blocked[j * _w + i]) continue;
                        for (int q = 0; q < RoomI.Length; q++)
                        {
                            int ni = i + RoomI[q], nj = j + RoomJ[q];
                            if (ni >= 0 && nj >= 0 && ni < _w && nj < _h) w.open[nj * _w + ni] = false;
                        }
                    }
                var label = new int[n];
                var stack = new int[n];
                int labels = 0, best = 0;
                for (int s0 = 0; s0 < n; s0++)
                {
                    if (!w.open[s0] || label[s0] != 0) continue;
                    labels++;
                    int top = 0, count = 0;
                    stack[top++] = s0;
                    label[s0] = labels;
                    while (top > 0)
                    {
                        int k = stack[--top], i = k % _w;
                        count++;
                        if (i > 0 && w.open[k - 1] && label[k - 1] == 0) { label[k - 1] = labels; stack[top++] = k - 1; }
                        if (i < _w - 1 && w.open[k + 1] && label[k + 1] == 0) { label[k + 1] = labels; stack[top++] = k + 1; }
                        if (k >= _w && w.open[k - _w] && label[k - _w] == 0) { label[k - _w] = labels; stack[top++] = k - _w; }
                        if (k < n - _w && w.open[k + _w] && label[k + _w] == 0) { label[k + _w] = labels; stack[top++] = k + _w; }
                    }
                    if (count > w.count) { w.count = count; best = labels; }
                }
                if (best > 0) for (int k = 0; k < n; k++) w.main[k] = label[k] == best;
                return w;
            }

            Vector2 Centre(int i, int j) { return _origin + new Vector2((i + 0.5f) * Cell, (j + 0.5f) * Cell); }

            bool ToCell(Vector2 p, out int i, out int j)
            {
                i = Mathf.FloorToInt((p.x - _origin.x) / Cell);
                j = Mathf.FloorToInt((p.y - _origin.y) / Cell);
                return i >= 0 && j >= 0 && i < _w && j < _h;
            }

            /// <summary>Blocked, or off the grid.</summary>
            public bool Blocked(Vector2 p)
            {
                int i, j;
                return !ToCell(p, out i, out j) || _blocked[j * _w + i];
            }

            public bool[] Snapshot() { return (bool[])_blocked.Clone(); }

            /// <summary>Blocks the cells within r of c where depth(x, z) is under shallow.</summary>
            public void StampShallow(Vector2 c, float r, Func<float, float, float> depth, float shallow)
            {
                int i0, j0, i1, j1;
                ToCell(c - new Vector2(r, r), out i0, out j0);
                ToCell(c + new Vector2(r, r), out i1, out j1);
                for (int j = Mathf.Max(0, j0); j <= Mathf.Min(_h - 1, j1); j++)
                    for (int i = Mathf.Max(0, i0); i <= Mathf.Min(_w - 1, i1); i++)
                    {
                        Vector2 p = Centre(i, j);
                        if ((p - c).sqrMagnitude <= r * r && depth(p.x, p.y) < shallow) _blocked[j * _w + i] = true;
                    }
            }
            public void Restore(bool[] s) { _blocked = s; }

            public void StampCircle(Vector2 c, float r)
            {
                int i0, j0, i1, j1;
                ToCell(c - new Vector2(r, r), out i0, out j0);
                ToCell(c + new Vector2(r, r), out i1, out j1);
                for (int j = Mathf.Max(0, j0); j <= Mathf.Min(_h - 1, j1); j++)
                    for (int i = Mathf.Max(0, i0); i <= Mathf.Min(_w - 1, i1); i++)
                        if ((Centre(i, j) - c).sqrMagnitude <= r * r) _blocked[j * _w + i] = true;
            }

            /// <summary>A rectangle centred on c, halfAlong along the unit vector 'along', halfAcross across it.</summary>
            public void StampRect(Vector2 c, Vector2 along, float halfAlong, float halfAcross)
            {
                float r = Mathf.Sqrt(halfAlong * halfAlong + halfAcross * halfAcross);
                Vector2 across = RightOf(along);
                int i0, j0, i1, j1;
                ToCell(c - new Vector2(r, r), out i0, out j0);
                ToCell(c + new Vector2(r, r), out i1, out j1);
                for (int j = Mathf.Max(0, j0); j <= Mathf.Min(_h - 1, j1); j++)
                    for (int i = Mathf.Max(0, i0); i <= Mathf.Min(_w - 1, i1); i++)
                    {
                        Vector2 d = Centre(i, j) - c;
                        if (Mathf.Abs(Vector2.Dot(d, along)) <= halfAlong && Mathf.Abs(Vector2.Dot(d, across)) <= halfAcross)
                            _blocked[j * _w + i] = true;
                    }
            }

            /// <summary>Length of the shortest 8-connected route from a to b round blocked cells; -1 if there is none.</summary>
            public float Route(Vector2 a, Vector2 b)
            {
                int si, sj, gi, gj;
                if (!ToCell(a, out si, out sj) || !ToCell(b, out gi, out gj)) return -1f;
                int start = sj * _w + si, goal = gj * _w + gi;
                if (_blocked[start] || _blocked[goal]) return -1f;
                _search++;
                _heapIdx.Clear();
                _heapKey.Clear();
                _g[start] = 0f;
                _seen[start] = _search;
                Push(start, H(start, goal));
                const float diag = Cell * 1.41421356f;
                while (_heapIdx.Count > 0)
                {
                    int cur = Pop();
                    if (_closed[cur] == _search) continue;
                    _closed[cur] = _search;
                    if (cur == goal) return _g[cur];
                    int ci = cur % _w, cj = cur / _w;
                    for (int dj = -1; dj <= 1; dj++)
                        for (int di = -1; di <= 1; di++)
                        {
                            if (di == 0 && dj == 0) continue;
                            int ni = ci + di, nj = cj + dj;
                            if (ni < 0 || nj < 0 || ni >= _w || nj >= _h) continue;
                            int nk = nj * _w + ni;
                            if (_blocked[nk] || _closed[nk] == _search) continue;
                            if (di != 0 && dj != 0 && (_blocked[cj * _w + ni] || _blocked[nj * _w + ci])) continue;
                            float g = _g[cur] + (di != 0 && dj != 0 ? diag : Cell);
                            if (_seen[nk] == _search && g >= _g[nk]) continue;
                            _seen[nk] = _search;
                            _g[nk] = g;
                            Push(nk, g + H(nk, goal));
                        }
                }
                return -1f;
            }

            float H(int a, int b)
            {
                int dx = Mathf.Abs(a % _w - b % _w), dy = Mathf.Abs(a / _w - b / _w);
                int mn = Mathf.Min(dx, dy), mx = Mathf.Max(dx, dy);
                return Cell * (mx - mn + 1.41421356f * mn);
            }

            void Push(int idx, float key)
            {
                _heapIdx.Add(idx);
                _heapKey.Add(key);
                int c = _heapIdx.Count - 1;
                while (c > 0)
                {
                    int p = (c - 1) >> 1;
                    if (_heapKey[p] <= _heapKey[c]) break;
                    Swap(p, c);
                    c = p;
                }
            }

            int Pop()
            {
                int top = _heapIdx[0];
                int last = _heapIdx.Count - 1;
                _heapIdx[0] = _heapIdx[last];
                _heapKey[0] = _heapKey[last];
                _heapIdx.RemoveAt(last);
                _heapKey.RemoveAt(last);
                int c = 0, n = _heapIdx.Count;
                while (true)
                {
                    int l = 2 * c + 1, r = l + 1, m = c;
                    if (l < n && _heapKey[l] < _heapKey[m]) m = l;
                    if (r < n && _heapKey[r] < _heapKey[m]) m = r;
                    if (m == c) break;
                    Swap(m, c);
                    c = m;
                }
                return top;
            }

            void Swap(int a, int b)
            {
                int ti = _heapIdx[a]; _heapIdx[a] = _heapIdx[b]; _heapIdx[b] = ti;
                float tk = _heapKey[a]; _heapKey[a] = _heapKey[b]; _heapKey[b] = tk;
            }
        }

        // ================================================================== checks shared by Generate and Check

        const float PassOffset = 16f;       // m outside a rounding mark where the check routes the boat
        const float MarkDepth = 5f;         // m of water a mark (and a start slot) needs

        static float MarkStampRadius(MarkKind k) { return k == MarkKind.CommitteeBoat ? 9f : 5.5f; }

        static void StampMarks(Grid grid, RaceMapDefinition map)
        {
            foreach (MarkSpec m in map.marks) grid.StampCircle(m.Position, MarkStampRadius(m.kind));
        }

        static void StampSolidHazards(Grid grid, RaceMapDefinition map)
        {
            foreach (RockClusterSpec r in map.rockClusters) StampRocks(grid, r);
            foreach (WhirlpoolSpec w in map.whirlpools) StampWhirlpool(grid, w);
            foreach (BarrelFieldSpec b in map.barrelFields) StampBarrels(grid, b);
        }

        /// <summary>The solid parts of the landmarks (piers, pens, bases), as PlaceLandmarks stamps them.</summary>
        static void StampLandmarks(Grid grid, RaceMapDefinition map)
        {
            if (map.landmarks == null) return;
            foreach (LandmarkSpec s in map.landmarks)
            {
                if (s.parts == null) continue;
                foreach (LandmarkPart p in s.parts)
                {
                    if (!p.solid && !p.keepClear) continue;
                    if (p.round) grid.StampCircle(p.Position, 0.5f * p.width + 2f);
                    else grid.StampRect(p.Position, Dir(p.heading), 0.5f * p.length + 2f, 0.5f * p.width + 2f);
                }
            }
        }

        static void StampRocks(Grid g, RockClusterSpec r) { g.StampCircle(r.center, r.radius * 1.25f + 4f); }
        static void StampWhirlpool(Grid g, WhirlpoolSpec w) { g.StampCircle(w.center, w.radius + 4f); }
        static void StampBarrels(Grid g, BarrelFieldSpec b)
        {
            g.StampRect(b.center, Dir(b.axisDeg), 0.5f * b.depth + 5f, 0.5f * b.across + 5f);
        }

        /// <summary>Null when every leg can be sailed, else the reason it cannot.</summary>
        static string CheckCourse(Grid grid, IslandManager.Field field, CoursePlan plan, Vector2[] slots)
        {
            int n = plan.points.Count;
            // marks and lines in deep water, lines open in their middle
            for (int i = 0; i < n; i++)
            {
                WaypointKind k = plan.kinds[i];
                Vector2 p = plan.points[i];
                if (k == WaypointKind.RoundPort || k == WaypointKind.RoundStarboard)
                {
                    if (field.Depth(p.x, p.y) < MarkDepth) return "waypoint " + i + ": mark in shallow water";
                    for (int s = 0; s < 16; s++)
                    {
                        Vector2 q = p + PassOffset * Dir(s * 22.5f);
                        if (grid.Blocked(q)) return "waypoint " + i + ": no room to round the mark";
                    }
                }
                else
                {
                    Vector2 ax = plan.lineAxis[i];
                    float half = plan.lineHalf[i];
                    if (field.Depth(p.x + ax.x * half, p.y + ax.y * half) < MarkDepth ||
                        field.Depth(p.x - ax.x * half, p.y - ax.y * half) < MarkDepth)
                        return "waypoint " + i + ": line end in shallow water";
                    float span = Mathf.Max(0f, half - 14f);   // clear of the end marks' own blocked circles
                    for (int s = -3; s <= 3; s++)
                        if (grid.Blocked(p + ax * (span * s / 3f))) return "waypoint " + i + ": line blocked";
                }
            }
            // the start: every slot can reach the line
            Vector2 beyondStart = plan.points[0] + 12f * plan.LegDir(0);
            for (int s = 0; s < slots.Length; s++)
            {
                if (field.Depth(slots[s].x, slots[s].y) < MarkDepth || grid.Blocked(slots[s])) return "start slot " + s + " blocked";
                float straight = (beyondStart - slots[s]).magnitude;
                float len = grid.Route(slots[s], beyondStart);
                if (len < 0f || len > 2f * straight + 40f) return "start slot " + s + " cannot reach the line";
            }
            // every leg, without a long detour
            for (int i = 0; i < n - 1; i++)
            {
                string why = CheckLeg(grid, plan, i);
                if (why != null) return why;
            }
            return null;
        }

        static string CheckLeg(Grid grid, CoursePlan plan, int i)
        {
            Vector2 a = i == 0 ? plan.points[0] + 12f * plan.LegDir(0) : plan.PassPoint(i, PassOffset);
            Vector2 b = plan.PassPoint(i + 1, PassOffset);
            float straight = (b - a).magnitude;
            float len = grid.Route(a, b);
            if (len < 0f) return "leg " + (i + 1) + " is blocked";
            if (len > 1.6f * straight + 60f) return "leg " + (i + 1) + " needs a long detour";
            return null;
        }

        // ================================================================== the builder

        sealed partial class Builder
        {
            readonly int _seed;
            readonly int _attempt;
            readonly MapGenParams _p;
            SmallRng _rng;
            float _wind;                         // from, deg: the default wind, which ships and turbines face
            readonly RaceMapDefinition _map = new RaceMapDefinition();
            Rect _area;                          // the map area
            float _half, _km2;                   // half its side, m; its size, km2
            Water _water;                        // its navigable water as things stand (null before the islands are in)
            readonly List<IslandSpec> _islands = new List<IslandSpec>();
            readonly List<float> _islandBlock = new List<float>();
            readonly List<Vector3> _islandCircles = new List<Vector3>();   // (x, z, radius) covering each island, for the varied layout
            readonly List<int> _islandGroup = new List<int>();   // per island: the piece of scenery it belongs to (for the looks)
            readonly List<Role> _islandRole = new List<Role>();
            int _groups;
            IslandManager.Field _field;
            Grid _grid;
            MapSetting _setting;
            IslandManager.Field _landField;     // the land alone (no islands), for placing things in the water
            string _sceneName;                  // "a winding river", ... (null on open water)

            public Builder(int seed, int attempt, MapGenParams p)
            {
                _seed = seed;
                _attempt = attempt;
                _p = p;
                _rng = new SmallRng(Mix(seed, attempt));
                _half = 0.5f * p.areaSize;
                _km2 = p.areaSize * p.areaSize * 1e-6f;
                _area = new Rect(-_half, -_half, p.areaSize, p.areaSize);
            }

            float R(float a, float b) { return _rng.Range(a, b); }
            int RInt(int a, int b) { return Mathf.Min(b, a + (int)(_rng.Next01() * (b - a + 1))); }
            bool Chance(float p) { return _rng.Next01() < p; }
            float Sign() { return _rng.Next01() < 0.5f ? -1f : 1f; }
            int SubSeed() { return (int)(_rng.NextU() & 0x7FFFFFFFu); }

            public RaceMapDefinition Build()
            {
                _setting = _p.setting;
                if (_setting == MapSetting.Any) _setting = (MapSetting)RInt(0, 3);
                _map.setting = MapGenParams.SettingName(_setting);
                _map.areaSize = _p.areaSize;
                _wind = Mathf.Round(R(0f, 359f));

                // ---- the water, then what stands in it
                if (_setting == MapSetting.River) LayRiver();
                else if (_setting == MapSetting.Lake) MakeLake();
                else if (_setting == MapSetting.Coast) MakeCoast();
                if (_map.land != null) _landField = new IslandManager.Field(new IslandSpec[0], _map.seabedDepth, _map.land);
                PlaceIslands();
                if (_setting == MapSetting.River) PlaceRiverFeatures();
                if (_setting == MapSetting.Lake || _setting == MapSetting.Coast) PlaceShoreRocks();
                AssignLooks();
                _map.islands = _islands.ToArray();
                if (_map.land != null) _map.maxIslandHeight = Mathf.Max(_map.maxIslandHeight, LandTop(_map.land));
                _field = MakeField();

                // ---- enough navigable water, and a start in it
                _grid = Grid.ForArea(_area, _field, Shallow);
                _water = _grid.FindWater();
                if (CheckWater(_water, _map, null) != null) return null;
                if (!PlaceStart()) return null;

                // ---- what people put there; whatever would cut water off is left out
                if (_p.landmarks > 0f) PlaceLandmarks();
                if (_p.shoals > 0f) PlaceShoals();
                if (_p.navMarks > 0f) PlaceNavMarks();
                if (CheckWater(_water, _map, _map.startSlots) != null) return null;
                RecordFeatures();
                Finish();
                return _map;
            }

            IslandManager.Field MakeField()
            {
                return _landField != null ? new IslandManager.Field(_map.islands, _map.seabedDepth, _landField)
                                          : new IslandManager.Field(_map.islands, _map.seabedDepth);
            }

            /// <summary>A number of things for the map area: 'perKm2' of them per km2, the fraction by chance.</summary>
            int Amount(float perKm2)
            {
                float m = perKm2 * _km2;
                int n = Mathf.FloorToInt(m);
                return n + (Chance(m - n) ? 1 : 0);
            }

            /// <summary>m outside the map area (0 in it).</summary>
            float AreaDistance(Vector2 c)
            {
                float dx = Mathf.Max(0f, Mathf.Abs(c.x) - _half), dz = Mathf.Max(0f, Mathf.Abs(c.y) - _half);
                return Mathf.Sqrt(dx * dx + dz * dz);
            }

            // ------------------------------------------------------------ the start and the open water

            const float StartRoom = 45f;         // m round the start slots kept free of anything solid

            float StartDistance(Vector2 c)
            {
                float best = float.MaxValue;
                foreach (Vector2 s in _map.startSlots) best = Mathf.Min(best, (c - s).magnitude);
                return best;
            }

            /// <summary>
            /// Where boats start when the task gives no start: eight slots (two columns, 14 m apart) in roomy water, heading
            /// along a river, else across the wind towards the more open side.
            /// </summary>
            bool PlaceStart()
            {
                var cells = new List<int>();
                for (int k = 0; k < _water.main.Length; k++) if (_water.main[k]) cells.Add(k);
                Vector2 best = Vector2.zero;
                Vector2[] bestSlots = null;
                float bestScore = float.MinValue, bestHeading = 0f;
                for (int t = 0; t < 160; t++)
                {
                    Vector2 p = _grid.CentreOf(cells[Mathf.Min(cells.Count - 1, (int)(_rng.Next01() * cells.Count))]);
                    float room = 100f;
                    for (int s = 0; s < 16; s++) room = Mathf.Min(room, FreeRun(p, Dir(s * 22.5f), room));
                    float score = room - 0.03f * p.magnitude;
                    if (score <= bestScore) continue;
                    float heading;
                    if (_setting == MapSetting.River)
                    {
                        // along the river, the way that is not into the wind
                        heading = Bearing(_rt[NearestRiverIndex(p)]);
                        if (Mathf.Abs(Mathf.DeltaAngle(heading, _wind)) < 90f) heading += 180f;
                    }
                    else heading = _wind + (FreeRun(p, Dir(_wind + 90f), 400f) >= FreeRun(p, Dir(_wind - 90f), 400f) ? 90f : -90f);
                    Vector2 d = Dir(heading), side = RightOf(d);
                    var slots = new Vector2[8];
                    bool ok = true;
                    for (int i = 0; i < slots.Length && ok; i++)
                    {
                        slots[i] = p + side * ((i % 2) * 14f) - d * ((i / 2) * 18f);
                        slots[i] = new Vector2(Mathf.Round(slots[i].x * 10f) * 0.1f, Mathf.Round(slots[i].y * 10f) * 0.1f);
                        ok = _water.In(slots[i]);
                    }
                    if (!ok) continue;
                    best = p; bestScore = score; bestSlots = slots; bestHeading = heading;
                }
                if (bestSlots == null) return false;
                _map.startSlots = bestSlots;
                _map.startHeadingDeg = Mathf.Repeat(Mathf.Round(bestHeading), 360f);
                return true;
            }

            /// <summary>m from p along d to the first blocked cell or the edge of the area, at most reach.</summary>
            float FreeRun(Vector2 p, Vector2 d, float reach)
            {
                for (float t = Grid.Cell; t < reach; t += Grid.Cell) if (_grid.Blocked(p + d * t)) return t;
                return reach;
            }

            /// <summary>The side of a place the open water is on (unit): where the free runs round it are longest.</summary>
            Vector2 OpenSide(Vector2 c, float from)
            {
                Vector2 sum = Vector2.zero;
                for (int s = 0; s < 16; s++) { Vector2 d = Dir(s * 22.5f); sum += d * FreeRun(c + d * from, d, 250f); }
                return sum.sqrMagnitude > 1f ? sum.normalized : Dir(_wind);
            }

            /// <summary>
            /// Puts something solid on the grid, unless it cuts navigable water off from the rest (more than 1600 m2 of it,
            /// besides what it covers itself) or reaches the start.
            /// </summary>
            bool TryStamp(Action<Grid> stamp)
            {
                bool[] before = _grid.Snapshot();
                stamp(_grid);
                Water now = _grid.FindWater();
                int lost = 0;
                for (int k = 0; k < now.main.Length; k++) if (_water.main[k] && now.open[k] && !now.main[k]) lost++;
                bool ok = lost <= 100;
                foreach (Vector2 s in _map.startSlots) ok &= now.In(s);
                if (!ok) { _grid.Restore(before); return false; }
                _water = now;
                return true;
            }

            // ------------------------------------------------------------ settings: lake, coast, river

            /// <summary>On the land (of a lake, river or coast): never on the open sea.</summary>
            bool OnLand(Vector2 c) { return _landField != null && _landField.LandWater(c.x, c.y) < 0f; }

            static float LandTop(LandSpec l) { return Mathf.Max(l.bankHeight, l.cliff > 0f ? l.cliffHeight : 0f) + 1.4f * l.hillHeight + l.mountainHeight; }

            LandSpec NewLand()
            {
                return new LandSpec
                {
                    seed = SubSeed(),
                    lookSeed = SubSeed() | 1,
                    centre = Vector2.zero,
                    extent = 2200f,
                };
            }

            /// <summary>The land's look and relief: kind drawn with the given weights (green, mixed, rocky; the rest sandy);
            /// coast: a sea coast (higher cliffs more often, more relief near the shore).</summary>
            void LandLook(LandSpec l, float green, float mixed, float rocky, bool coast = false)
            {
                float k = R(0f, 1f);
                l.bankHeight = R(0.8f, 3f);
                l.bankWidth = R(6f, 20f);
                l.hillScale = R(150f, 400f);
                l.treeDensity = R(0.6f, 1.4f);
                if (k < green)
                {
                    l.kind = IslandKind.Green;
                    l.hillHeight = R(8f, 45f);
                    l.cliff = Chance(0.5f) ? 0f : R(0f, 0.35f);
                    l.cliffHeight = R(3f, 8f);
                    if (Chance(0.25f)) { l.mountainHeight = R(60f, 200f); l.mountainDistance = R(600f, 1400f); }
                }
                else if (k < green + mixed)
                {
                    l.kind = IslandKind.Mixed;
                    l.hillHeight = R(15f, 55f);
                    l.cliff = R(0.3f, 0.65f);
                    l.cliffHeight = R(4f, 15f);
                    if (Chance(0.3f)) { l.mountainHeight = R(80f, 220f); l.mountainDistance = R(600f, 1400f); }
                }
                else if (k < green + mixed + rocky)
                {
                    l.kind = IslandKind.Rocky;
                    l.hillHeight = R(20f, 70f);
                    l.cliff = R(0.55f, 0.95f);
                    l.cliffHeight = R(6f, 25f);
                    l.cliffWidth = R(3f, 7f);
                    if (Chance(0.6f)) { l.mountainHeight = R(100f, 280f); l.mountainDistance = R(500f, 1200f); }
                }
                else
                {
                    l.kind = IslandKind.Sandy;
                    l.hillHeight = R(2f, 9f);
                    l.cliff = 0f;
                    l.bankHeight = R(0.8f, 2f);
                    l.bankWidth = R(12f, 35f);
                    l.treeDensity = R(0.2f, 0.8f);
                }
                if (coast && l.kind != IslandKind.Sandy)
                {
                    // the sea cuts cliffs: in stretches on green coasts, most of the way on mixed and rocky ones, and the
                    // land climbs close behind them
                    switch (l.kind)
                    {
                        case IslandKind.Green: l.cliff = Mathf.Max(l.cliff, R(0.2f, 0.5f)); l.cliffHeight = R(5f, 14f); break;
                        case IslandKind.Mixed: l.cliff = R(0.45f, 0.8f); l.cliffHeight = R(8f, 22f); l.cliffWidth = R(3f, 8f); break;
                        default: l.cliff = R(0.65f, 1f); l.cliffHeight = R(14f, 40f); l.cliffWidth = R(3f, 7f); break;
                    }
                    l.hillHeight *= R(1.1f, 1.5f);
                    l.hillScale *= R(0.5f, 0.8f);
                }
            }

            // ---- lake

            /// <summary>
            /// A lake in the map area, its shores mostly inside or just beyond it: one oval, a long (bent) finger lake that
            /// runs on out of the area, or overlapping lobes, with arms and bays.
            /// </summary>
            void MakeLake()
            {
                LandSpec l = NewLand();
                _map.seabedDepth = Mathf.Round(R(10f, 40f));
                LandLook(l, 0.45f, 0.25f, 0.2f);
                l.shelf = Mathf.Min(l.kind == IslandKind.Sandy ? R(40f, 90f) : R(15f, 60f), 0.12f * _half);
                l.shoreNoise = Mathf.Min(R(8f, 30f), 0.05f * _half);
                l.shoreScale = R(100f, 300f);

                Vector2 mid = new Vector2(R(-0.15f, 0.15f), R(-0.15f, 0.15f)) * _half;
                var basins = new List<LandBasin>();
                var chans = new List<LandChannel>();
                float shape = R(0f, 1f);
                if (shape < 0.35f)
                {
                    float r = _half * R(0.65f, 0.95f);
                    basins.Add(new LandBasin
                    {
                        x = Mathf.Round(mid.x), z = Mathf.Round(mid.y), radius = Mathf.Round(r), stretch = R(1f, 1.6f),
                        axisDeg = Mathf.Round(R(0f, 180f)), roughness = R(0.2f, 1.2f), warp = R(0f, 0.15f), seed = SubSeed(),
                    });
                    _sceneName = "an oval lake";
                }
                else if (shape < 0.6f)
                {
                    // a finger lake: a long, gently bent channel of varying width through the area
                    Vector2 u = Dir(R(0f, 360f)), v = new Vector2(-u.y, u.x);
                    float ext0 = -_half - R(200f, 1300f), ext1 = _half + R(200f, 1300f);
                    float amp = R(0f, 0.25f) * _half, lam = R(800f, 2500f), ph = R(0f, 6.283f);
                    float baseHw = _half * R(0.3f, 0.6f);
                    const float step = 40f;
                    int n = Mathf.CeilToInt((ext1 - ext0) / step);
                    var cp = new Vector2[n + 1];
                    var hw = new float[n + 1];
                    int ns = SubSeed();
                    for (int k = 0; k <= n; k++)
                    {
                        float t = ext0 + k * step;
                        cp[k] = mid + u * t + v * (amp * Mathf.Sin(6.283f * t / lam + ph));
                        float vary = 0.75f + 0.5f * Noise1(t / 500f + 100f, ns);
                        float taper = Mathf.Clamp01(Mathf.Min(t - ext0, ext1 - t) / 600f);
                        hw[k] = baseHw * vary * (0.35f + 0.65f * taper);
                    }
                    chans.Add(new LandChannel { points = cp, halfWidths = hw });
                    _sceneName = "a long lake";
                }
                else
                {
                    // lobes: a basin in the middle and more round it, each overlapping one before it
                    int n = RInt(3, 6);
                    for (int k = 0; k < n; k++)
                    {
                        float r = _half * (k == 0 ? R(0.35f, 0.55f) : R(0.22f, 0.45f));
                        Vector2 c = mid;
                        if (k > 0)
                        {
                            LandBasin on = basins[RInt(0, basins.Count - 1)];
                            c = new Vector2(on.x, on.z) + Dir(R(0f, 360f)) * ((on.radius + r) * R(0.6f, 0.8f));
                            c = new Vector2(Mathf.Clamp(c.x, -_half, _half), Mathf.Clamp(c.y, -_half, _half));
                        }
                        basins.Add(new LandBasin
                        {
                            x = Mathf.Round(c.x), z = Mathf.Round(c.y), radius = Mathf.Round(r), stretch = R(1f, 1.6f),
                            axisDeg = Mathf.Round(R(0f, 180f)), roughness = R(0.3f, 1f), warp = R(0f, 0.12f), seed = SubSeed(),
                        });
                    }
                    _sceneName = "a lobed lake";
                }
                l.basins = basins.ToArray();
                l.channels = chans.ToArray();

                // arms and bays reaching into the land (they only add water)
                var probe = new IslandManager.Field(new IslandSpec[0], _map.seabedDepth, l);
                _lakeArmFrom = basins.Count;
                int arms = RInt(0, 4);
                for (int a = 0; a < arms; a++)
                {
                    Vector2 dir = Dir(R(0f, 360f));
                    float dist = 0f;
                    while (dist < 4000f && probe.LandWater(mid.x + dir.x * dist, mid.y + dir.y * dist) > 0f) dist += 20f;
                    if (dist >= 4000f) continue;
                    float r = LogR(30f, 200f), st = R(1.3f, 5f);
                    Vector2 axis = Dir(Bearing(dir) + R(-35f, 35f));
                    Vector2 bc = mid + dir * dist + axis * (r * st * R(0.4f, 0.85f));
                    basins.Add(new LandBasin { x = Mathf.Round(bc.x), z = Mathf.Round(bc.y), radius = Mathf.Round(r), stretch = st,
                        axisDeg = Mathf.Round(Bearing(axis)), roughness = R(0.3f, 1.2f), warp = R(0f, 0.3f), seed = SubSeed() });
                }
                l.basins = basins.ToArray();
                _map.land = l;
            }

            // ---- coast

            /// <summary>Land on one side of the map area: a coastline with bays, headlands and inlets through it.</summary>
            void MakeCoast()
            {
                LandSpec l = NewLand();
                _map.seabedDepth = Mathf.Round(R(15f, 35f));
                LandLook(l, 0.25f, 0.3f, 0.33f, true);
                l.shelf = l.kind == IslandKind.Sandy ? R(60f, 130f) : R(25f, 80f);
                l.shoreNoise = R(10f, 40f);
                l.shoreScale = R(120f, 350f);

                float landDeg = Mathf.Round(R(0f, 360f));
                Vector2 n = Dir(landDeg), t = RightOf(n);
                Vector2 o = l.centre;
                const float spacing = 40f;
                const int count = 151;                 // +-3000 m along the coast
                // the coast's own shape: long swings, shorter bays and points
                float a1 = R(0f, 0.5f) * _half, l1 = R(900f, 2500f), p1 = R(0f, 6.283f);
                float a2 = R(0f, 0.25f) * _half, l2 = R(250f, 700f), p2 = R(0f, 6.283f);
                bool bay = Chance(0.4f);
                float bayDepth = R(0.4f, 1.2f) * _half, bayHalf = R(0.25f, 0.6f) * _half, bayEdge = R(0.2f, 0.6f) * _half, bayMid = R(-0.4f, 0.4f) * _half;
                bool head = Chance(0.45f);
                float headAt = R(-0.9f, 0.9f) * _half, headW = R(0.15f, 0.45f) * _half, headLen = R(0.3f, 0.9f) * _half;
                var off = new float[count];
                for (int k = 0; k < count; k++)
                {
                    float b = (k - 0.5f * (count - 1)) * spacing;
                    float sh = a1 * Mathf.Sin(6.283f * b / l1 + p1) + a2 * Mathf.Sin(6.283f * b / l2 + p2);
                    if (bay) sh -= bayDepth * Smooth01((Mathf.Abs(b - bayMid) - bayHalf) / bayEdge);
                    if (head) sh -= headLen * Mathf.Exp(-((b - headAt) / headW) * ((b - headAt) / headW));
                    off[k] = sh;
                }
                for (int pass = 0; pass < 2; pass++)
                {
                    var sm = new float[count];
                    for (int k = 0; k < count; k++)
                        sm[k] = 0.25f * off[Mathf.Max(0, k - 1)] + 0.5f * off[k] + 0.25f * off[Mathf.Min(count - 1, k + 1)];
                    off = sm;
                }
                // moved in or out until the land takes its share of the area
                float share = R(0.15f, 0.5f), lo = -4f * _half, hi = 4f * _half;
                for (int it = 0; it < 24; it++)
                {
                    float shift = 0.5f * (lo + hi), land = 0f;
                    int seen = 0;
                    for (int k = 0; k < count; k++)
                    {
                        if (Mathf.Abs((k - 0.5f * (count - 1)) * spacing) > _half) continue;
                        land += Mathf.Clamp01((_half - off[k] - shift) / (2f * _half));
                        seen++;
                    }
                    if (land / seen > share) lo = shift; else hi = shift;
                }
                for (int k = 0; k < count; k++) off[k] = Mathf.Round(off[k] + 0.5f * (lo + hi));
                l.seas = new[] { new LandSea { origin = o, landDeg = landDeg, spacing = spacing, offsets = off } };

                // inlets: narrow bays into the land (fjords on a rocky coast)
                var basins = new List<LandBasin>();
                int inlets = RInt(0, l.kind == IslandKind.Rocky ? 4 : 2);
                for (int i = 0; i < inlets; i++)
                {
                    float b = R(-1.3f, 1.3f) * _half;
                    int k = Mathf.Clamp(Mathf.RoundToInt(b / spacing + 0.5f * (count - 1)), 0, count - 1);
                    float r = LogR(30f, 160f), st = l.kind == IslandKind.Rocky ? R(2f, 6f) : R(1.3f, 3.5f);
                    Vector2 axis = Dir(landDeg + R(-30f, 30f));
                    Vector2 bc = o + t * b + n * off[k] + axis * (r * st * R(0.45f, 0.85f));
                    basins.Add(new LandBasin { x = Mathf.Round(bc.x), z = Mathf.Round(bc.y), radius = Mathf.Round(r), stretch = st,
                        axisDeg = Mathf.Round(Bearing(axis)), roughness = R(0.3f, 1f), warp = R(0f, 0.3f), seed = SubSeed() });
                }
                l.basins = basins.ToArray();
                _sceneName = bay ? "a coast, in a bay" : head ? "a coast, by a headland" : "a coast";
                _map.land = l;
            }

            /// <summary>
            /// Rocks along a lake's or coast's shore (rocky land: many, mixed: some, green: now and then, sandy: none):
            /// clusters of stacks and skerries in the water just off the shore, clear of other islands.
            /// </summary>
            void PlaceShoreRocks()
            {
                LandSpec l = _map.land;
                if (l == null || _landField == null) return;
                int clusters = l.kind == IslandKind.Rocky ? Amount(R(3f, 6f)) : l.kind == IslandKind.Mixed ? Amount(R(1f, 3f))
                             : l.kind == IslandKind.Green ? Amount(R(0f, 1.2f)) : 0;
                if (clusters == 0) return;
                int placed = 0;
                for (int t = 0; t < 4000 && placed < clusters; t++)
                {
                    Vector2 p = InArea();
                    float w = _landField.LandWater(p.x, p.y);
                    if (w < 3f || w > 45f) continue;            // just off the shore
                    int n = RInt(1, 6);
                    float spread = R(8f, 35f);
                    int lookSeed = SubSeed();
                    var parts = new List<IslandSpec>();
                    for (int k = 0; k < n; k++)
                    {
                        Vector2 q = p + new Vector2(R(-1f, 1f), R(-1f, 1f)) * spread;
                        var s = new IslandSpec("Rock", Mathf.Round(q.x), Mathf.Round(q.y), Mathf.Round(R(3f, 10f)), 0f, R(1f, 2f), Mathf.Round(R(0f, 180f)), SubSeed());
                        s.roughness = R(0.5f, 1.5f);
                        s.shelfScale = R(0.2f, 0.5f);
                        ApplyKind(s, k == 0 && Chance(0.4f) ? IslandKind.Rocky : IslandKind.Stack, lookSeed, R(0f, 1f), R(0f, 1f));
                        parts.Add(s);
                    }
                    if (TryAddGroup(parts, 2f, false, Role.ShoreRock)) placed++;
                }
            }

            static float Smooth01(float x)
            {
                if (x <= 0f) return 0f;
                if (x >= 1f) return 1f;
                return x * x * (3f - 2f * x);
            }

            // ---- river

            Vector2[] _rp;        // the river's centre line, every _rds m
            Vector2[] _rt;        // unit direction of the flow there
            float[] _rhw;         // half width there
            float _rds;
            int _rMid;            // the index of the middle (near the origin)
            int _r0, _r1;         // the first and last index in the map area
            readonly List<LandBasin> _riverBasins = new List<LandBasin>();
            float _riverFlow;     // m/s, > 0 down the centre line's point order

            Vector2 RNormal(int i) { return new Vector2(-_rt[i].y, _rt[i].x); }   // to the left of the flow

            /// <summary>
            /// A river (narrow to wide, straight to meandering: a sine-generated curve with a slow wobble) through the map
            /// area, its banks and its current.
            /// </summary>
            void LayRiver()
            {
                float hw0 = LogR(40f, 170f);
                float b0 = R(0f, 360f);
                float style = R(0f, 1f);
                float omega = style < 0.3f ? R(0.03f, 0.15f) : style < 0.7f ? R(0.2f, 0.5f) : R(0.6f, 1.1f);
                float lambda = 2f * hw0 * R(5f, 8f);
                float phase = R(0f, 6.283f), wob = R(0.05f, 0.25f), wobScale = R(400f, 1200f);
                int ns = SubSeed();
                _rds = Mathf.Clamp(0.5f * hw0, 15f, 40f);
                int half = Mathf.CeilToInt(3300f / _rds);
                int n = 2 * half + 1;
                _rMid = half;
                _rp = new Vector2[n];
                _rt = new Vector2[n];
                _rhw = new float[n];
                Func<float, float> heading = sArc => b0 + Mathf.Rad2Deg * (omega * Mathf.Sin(6.283f * sArc / lambda + phase)
                    + wob * 2f * (Noise1(sArc / wobScale + 40f, ns) - 0.5f));
                for (int i = 0; i < n; i++) _rt[i] = Dir(heading((i - half) * _rds));
                _rp[half] = RNormal(half) * (R(-0.25f, 0.25f) * _half);
                for (int i = half + 1; i < n; i++) _rp[i] = _rp[i - 1] + Dir(heading((i - half - 0.5f) * _rds)) * _rds;
                for (int i = half - 1; i >= 0; i--) _rp[i] = _rp[i + 1] - Dir(heading((i - half + 0.5f) * _rds)) * _rds;
                for (int i = 0; i < n; i++) _rhw[i] = hw0 * (0.8f + 0.4f * Noise1((i - half) * _rds / 700f + 13f, ns + 1));
                _sceneName = omega < 0.16f ? "a straight river" : omega < 0.55f ? "a winding river" : "a meandering river";

                _r0 = _r1 = half;
                for (int i = 0; i < n; i++) if (_area.Contains(_rp[i])) { _r0 = Mathf.Min(_r0, i); _r1 = Mathf.Max(_r1, i); }

                // ---- its land
                LandSpec l = NewLand();
                LandLook(l, 0.6f, 0.2f, 0.1f);
                _map.seabedDepth = Mathf.Round(Mathf.Clamp(hw0 * R(0.06f, 0.12f), 6f, 16f));
                l.shelf = Mathf.Clamp(hw0 * R(0.25f, 0.5f), 8f, 45f);
                l.shoreNoise = Mathf.Min(0.1f * hw0, R(3f, 12f));
                l.shoreScale = R(60f, 200f);
                // gentle grassy banks (a river's are rarely bare), here and there a steeper one
                l.bankHeight = R(1f, 3.5f);
                l.bankWidth = l.bankHeight * R(3f, 6f) + 3f;
                // the current: either way along the river, faster on a narrow one
                float flow = Mathf.Min(0.75f, R(0.3f, 1.2f) * Mathf.Clamp(110f / hw0, 0.7f, 1.2f)) * _p.current;
                _riverFlow = Mathf.Round((R(0f, 1f) < 0.5f ? flow : -flow) * 100f) * 0.01f;
                _map.land = l;
                SetRiverChannel();
            }

            /// <summary>The centre-line index about 'metres' along the river from i (dir +1 or -1), clamped to its ends.</summary>
            int Walk(int i, int dir, float metres)
            {
                int j = i + dir * Mathf.Max(1, Mathf.RoundToInt(metres / _rds));
                return Mathf.Clamp(j, 2, _rp.Length - 3);
            }

            void SetRiverChannel()
            {
                // every other point is enough for the outline (it is smooth at that spacing)
                int step = _rds < 25f ? 2 : 1;
                var cp = new List<Vector2>();
                var hw = new List<float>();
                for (int i = 0; i < _rp.Length; i += step)
                {
                    cp.Add(new Vector2(Mathf.Round(_rp[i].x * 10f) * 0.1f, Mathf.Round(_rp[i].y * 10f) * 0.1f));
                    hw.Add(Mathf.Round(_rhw[i] * 10f) * 0.1f);
                }
                _map.land.channels = new[] { new LandChannel { points = cp.ToArray(), halfWidths = hw.ToArray(), flow = _riverFlow } };
                _map.land.basins = _riverBasins.ToArray();
                _landField = new IslandManager.Field(new IslandSpec[0], _map.seabedDepth, _map.land);
            }

            /// <summary>A place along the river: mostly in the map area, now and then further off.</summary>
            int RiverSpot() { return Chance(0.8f) ? RInt(_r0, _r1) : _rMid + RInt(-(int)(0.7f * _rMid), (int)(0.7f * _rMid)); }

            /// <summary>How much a centre-line point's heading turns over +-m metres (deg).</summary>
            float Bend(int i, float m)
            {
                int a = Walk(i, -1, m), b = Walk(i, 1, m);
                return Mathf.Abs(Mathf.DeltaAngle(Bearing(_rt[a]), Bearing(_rt[b])));
            }

            /// <summary>
            /// What is in the river: islands in mid-stream (the river widens round them), islands in side arms, sandbars on
            /// the inside of bends, and groyne fields (rows of short rock jetties from a bank) on straight stretches.
            /// 'islands' sets how many.
            /// </summary>
            void PlaceRiverFeatures()
            {
                float density = _p.islands;
                if (density <= 0f) return;
                int n = _rp.Length;
                float km = (_r1 - _r0) * _rds * 0.001f;          // of river in the area

                // ---- groyne fields
                int fields = Mathf.RoundToInt(R(0f, 0.5f + 2.5f * density) * km);
                for (int f = 0; f < fields; f++)
                {
                    int i = RiverSpot();
                    if (Bend(i, 200f) > 25f) continue;
                    float hw = _rhw[i];
                    float len = Mathf.Min(60f, 2f * hw * R(0.12f, 0.28f));
                    if (len < 10f) continue;
                    float width = R(2.5f, 5f), spacing = len * R(1.8f, 3.2f), slant = R(-15f, 15f);
                    int count = RInt(3, 8);
                    bool both = Chance(0.3f);
                    float side0 = Sign();
                    var parts = new List<IslandSpec>();
                    for (int g = 0; g < count; g++)
                    {
                        int j = Walk(i, 1, g * spacing);
                        for (int sd = 0; sd < (both ? 2 : 1); sd++)
                        {
                            float side = sd == 0 ? side0 : -side0;
                            Vector2 nrm = RNormal(j) * side;
                            Vector2 bank = _rp[j] + nrm * _rhw[j];
                            Vector2 axis = Dir(Bearing(-nrm) + slant);
                            const float rootIn = 14f;
                            Vector2 cen = bank + axis * (0.5f * (len - rootIn));
                            float halfLen = 0.5f * (len + rootIn);
                            var s = new IslandSpec("Groyne", Mathf.Round(cen.x * 10f) * 0.1f, Mathf.Round(cen.y * 10f) * 0.1f, Mathf.Round(width * 10f) * 0.1f,
                                Mathf.Round(R(1.2f, 2.4f) * 10f) * 0.1f, halfLen / width, Mathf.Round(Mathf.Repeat(Bearing(axis), 180f)), SubSeed());
                            s.shelfScale = 0.2f;
                            s.roughness = R(0.1f, 0.3f);
                            s.trees = false;
                            s.kind = IslandKind.Stack;
                            s.lookSeed = SubSeed() | 1;
                            parts.Add(s);
                        }
                    }
                    if (parts.Count >= 2) AddRaw(parts, Role.Groyne, "Groyne");
                }

                // ---- islands: in mid-stream, in a side arm, sandbars on the inside of bends
                int islands = Mathf.Max(1, Mathf.RoundToInt(R(density, 1f + 4f * density) * km));
                bool widened = false;
                for (int t = 0, tries = islands * 8; t < tries && islands > 0; t++)
                {
                    int i = RiverSpot();
                    float hw = _rhw[i];
                    Vector2 flow = _rt[i], nrm = RNormal(i);
                    float pick = R(0f, 1f);
                    if (pick < 0.4f && hw >= 60f)
                    {
                        // mid-stream: the river widens round it, a channel either side
                        float rI = hw * R(0.3f, 0.55f), st = R(2f, 5f);
                        var s = RiverIsland(_rp[i], rI, st, flow);
                        if (!TryAddIsland(s, 10f, Role.Single)) continue;
                        float grow = rI + R(20f, 45f), reach = rI * st * 1.5f;
                        for (int j = 0; j < n; j++)
                        {
                            float d = Mathf.Abs(j - i) * _rds;
                            if (d < reach) _rhw[j] += grow * (1f - Smooth01(d / reach - 0.3f));
                        }
                        widened = true;
                        islands--;
                    }
                    else if (pick < 0.7f)
                    {
                        // a side arm: a lobe of water beyond one bank, an island between it and the river
                        float side = Sign(), rA = R(40f, 100f), stA = R(3f, 6f);
                        Vector2 lobe = _rp[i] + nrm * side * (hw + 0.35f * rA);
                        var s = RiverIsland(_rp[i] + nrm * side * (hw + 0.1f * rA), 0.55f * rA, stA * 0.8f, flow);
                        var arm = new LandBasin { x = Mathf.Round(lobe.x), z = Mathf.Round(lobe.y), radius = Mathf.Round(rA), stretch = stA,
                            axisDeg = Mathf.Round(Bearing(flow)), roughness = R(0.2f, 0.6f), seed = SubSeed() };
                        // the island is in the arm's water by construction (the arm is added with it)
                        if (!TryAddIsland(s, 5f, Role.Single, false)) continue;
                        _riverBasins.Add(arm);
                        islands--;
                    }
                    else
                    {
                        // a sandbar on the inside of a bend
                        if (Bend(i, 150f) < 20f) continue;
                        int a = Walk(i, -1, 150f), b = Walk(i, 1, 150f);
                        float turn = _rt[a].x * _rt[b].y - _rt[a].y * _rt[b].x;     // > 0: the river turns left
                        float inner = turn > 0f ? 1f : -1f;
                        float rS = Mathf.Min(R(15f, 50f), 0.45f * hw);
                        var s = RiverIsland(_rp[i] + nrm * inner * (hw - 0.6f * rS), rS, R(2f, 4f), flow);
                        s.kind = IslandKind.Sandy;
                        s.lookSeed = SubSeed() | 1;
                        s.height = Mathf.Round(R(0.8f, 2.2f) * 10f) * 0.1f;
                        s.shelfScale = R(0.3f, 0.6f);
                        s.trees = false;
                        if (!TryAddIsland(s, 5f, Role.Sandbar)) continue;
                        islands--;
                    }
                }
                if (widened || _riverBasins.Count > 0) SetRiverChannel();
            }

            IslandSpec RiverIsland(Vector2 c, float r, float stretch, Vector2 flow)
            {
                IslandSpec s = Blob(r, c);
                s.stretch = stretch;
                s.axisDeg = Mathf.Round(Mathf.Repeat(Bearing(flow), 180f));
                s.warp = 0f;
                s.roughness = R(0.3f, 0.8f);
                s.height = Mathf.Round(Mathf.Clamp(r * R(0.1f, 0.3f), 2f, 15f));
                s.shelfScale = R(0.2f, 0.4f);
                return s;
            }

            /// <summary>Adds pieces of one piece of scenery as they are.</summary>
            void AddRaw(List<IslandSpec> parts, Role role, string name)
            {
                foreach (IslandSpec s in parts)
                {
                    s.name = name + " " + (_islands.Count + 1);
                    _islands.Add(s);
                    _islandBlock.Add(BlockRadius(s));
                    _islandCircles.AddRange(Circles(s));
                    _islandGroup.Add(_groups);
                    _islandRole.Add(role);
                }
                _groups++;
            }

            // ------------------------------------------------------------ islands

            /// <summary>Radius round its centre inside which an island (with its shallows) can be.</summary>
            static float BlockRadius(IslandSpec s)
            {
                float shelf = (60f + 0.8f * s.radius) * Mathf.Max(0.2f, s.shelfScale);
                float coast = s.roughness <= 1f ? 1.28f : 1f + 0.28f * s.roughness;   // the coast's furthest wobble
                return (s.radius * coast + 1.45f * s.warp * s.radius) * Mathf.Max(1f, s.stretch) + 0.3f * shelf;
            }

            /// <summary>Circles covering an island with its shallows: one, or a row along a long island's axis.</summary>
            static List<Vector3> Circles(IslandSpec s)
            {
                var list = new List<Vector3>();
                float stretch = Mathf.Max(1f, s.stretch);
                float shelf = (60f + 0.8f * s.radius) * Mathf.Max(0.2f, s.shelfScale);
                float coast = s.roughness <= 1f ? 1.28f : 1f + 0.28f * s.roughness;
                float r = s.radius * coast + 1.45f * s.warp * s.radius + 0.3f * shelf;
                int n = stretch < 1.5f ? 1 : Mathf.CeilToInt(stretch * 1.5f);
                float half = s.radius * coast * (stretch - 1f);   // the end circles' centres
                Vector2 u = Dir(s.axisDeg);
                for (int i = 0; i < n; i++)
                {
                    float t = n == 1 ? 0f : -half + 2f * half * i / (n - 1);
                    list.Add(new Vector3(s.x + u.x * t, s.z + u.y * t, n == 1 ? BlockRadius(s) : r));
                }
                return list;
            }

            Vector2 InArea() { return new Vector2(R(_area.xMin, _area.xMax), R(_area.yMin, _area.yMax)); }

            IslandSpec RandomIsland(float minR, float maxR)
            {
                float u = _rng.Next01();
                float r = minR + (maxR - minR) * u * u;
                var s = new IslandSpec("Island", 0f, 0f, Mathf.Round(r), 0f, 1f, Mathf.Round(R(0f, 180f)), SubSeed());
                s.height = Mathf.Round(Mathf.Clamp(r * R(0.2f, 0.55f), 3f, 60f));
                s.stretch = Chance(0.5f) ? R(1f, 1.3f) : R(1.3f, 2f);
                s.shelfScale = R(0.3f, 0.8f);
                s.roughness = R(0.5f, 1f);
                s.trees = r > 12f && Chance(0.8f);
                return s;
            }

            bool TryAddIsland(IslandSpec s, float minGap, Role role, bool inWater = true)
            {
                float blk = BlockRadius(s);
                Vector2 c = new Vector2(s.x, s.z);
                if (inWater && OnLand(c)) return false;
                for (int i = 0; i < _islands.Count; i++)
                {
                    float d = (new Vector2(_islands[i].x, _islands[i].z) - c).magnitude;
                    if (d < blk + _islandBlock[i] + minGap) return false;
                }
                s.name = IslandName(_islands.Count);
                _islands.Add(s);
                _islandBlock.Add(blk);
                _islandCircles.Add(new Vector3(c.x, c.y, blk));
                _islandGroup.Add(_groups++);
                _islandRole.Add(role);
                return true;
            }

            /// <summary>Log-uniform in [a, b]: as many small ones as big ones per factor of size.</summary>
            float LogR(float a, float b) { return a * Mathf.Pow(b / a, _rng.Next01()); }

            IslandSpec Blob(float r, Vector2 c)
            {
                r = Mathf.Max(3f, Mathf.Round(r));
                var s = new IslandSpec("Island", Mathf.Round(c.x), Mathf.Round(c.y), r, 0f, 1f, Mathf.Round(R(0f, 180f)), SubSeed());
                s.height = Mathf.Round(Mathf.Clamp(r * R(0.15f, 0.6f), 2f, 70f));
                s.shelfScale = R(0.2f, 0.7f);
                s.roughness = R(0.3f, 1f);
                s.warp = Chance(0.6f) ? R(0.1f, 0.8f) : 0f;
                s.trees = r > 12f && Chance(0.75f);
                return s;
            }

            /// <summary>
            /// One piece of scenery round c: an island of any size and shape, rocks, a chain, a crescent, an island with
            /// peninsulas or a channel. Overlapping pieces are one island (the terrain is the highest of them). whole: place
            /// all pieces or none (else the ones that fit).
            /// </summary>
            List<IslandSpec> Feature(Vector2 c, out bool whole, out Role role)
            {
                var parts = new List<IslandSpec>();
                whole = false;
                role = Role.Single;
                _pendingCrescent = null;
                _pendingArms = null;
                float k = _rng.Next01();
                if (k < 0.24f)                       // one island: a rock to a big one, round to long, smooth to ragged
                {
                    IslandSpec s = Blob(LogR(5f, 170f), c);
                    s.stretch = Chance(0.3f) ? R(1f, 1.5f) : R(1.5f, 6f);
                    s.roughness = R(0.3f, 3f);
                    parts.Add(s);
                }
                else if (k < 0.34f)                  // rocks and islets
                {
                    role = Role.Rocks;
                    int n = RInt(3, 9);
                    float spread = R(30f, 110f);
                    for (int i = 0; i < n; i++)
                        parts.Add(Blob(LogR(3f, 14f), c + Dir(R(0f, 360f)) * spread * Mathf.Sqrt(_rng.Next01())));
                }
                else if (k < 0.52f)                  // a chain along a winding line: joined pieces (a long, bent island), gaps (straits)
                {
                    role = Role.Chain;
                    int n = RInt(3, 7);
                    float dir = R(0f, 360f), r = LogR(14f, 60f);
                    Vector2 p = c;
                    float rPrev = r * R(0.7f, 1.3f);
                    for (int i = 0; i < n; i++)
                    {
                        IslandSpec s = Blob(rPrev, p);
                        s.stretch = R(1f, 1.8f);
                        s.axisDeg = Mathf.Round(Mathf.Repeat(dir, 180f));
                        parts.Add(s);
                        float rNext = r * R(0.7f, 1.3f);
                        float step = Chance(0.3f) ? R(1.6f, 2.6f) : R(0.6f, 1.1f);     // > ~1.5: water between them
                        p += Dir(dir) * (rPrev + rNext) * 0.5f * step * s.stretch;
                        rPrev = rNext;
                        dir += R(-40f, 40f);
                    }
                }
                else if (k < 0.64f)                  // a crescent round a bay
                {
                    role = Role.Crescent;
                    float rc = R(70f, 240f), span = R(110f, 250f), a0 = R(0f, 360f);
                    int n = RInt(4, 9);
                    float r = rc * R(0.18f, 0.32f);
                    for (int i = 0; i < n; i++)
                        parts.Add(Blob(r * R(0.75f, 1.2f), c + Dir(a0 + span * i / (n - 1)) * rc));
                    _pendingCrescent = new[] { c.x, c.y, rc, a0, span, r };
                }
                else if (k < 0.78f)                  // a big island with headlands and peninsulas
                {
                    role = Role.Peninsula;
                    float r0 = LogR(50f, 200f);
                    IslandSpec core = Blob(r0, c);
                    core.stretch = R(1f, 2f);
                    core.roughness = R(0.8f, 3f);
                    parts.Add(core);
                    int n = RInt(2, 5);
                    for (int i = 0; i < n; i++)
                    {
                        float a = R(0f, 360f), r = r0 * R(0.15f, 0.45f), out0 = R(0.8f, 1.3f);
                        int m = RInt(1, 3);
                        for (int j = 0; j < m; j++)
                            parts.Add(Blob(r * (1f - 0.2f * j), c + Dir(a + R(-12f, 12f)) * (r0 * out0 + 1.3f * r * j)));
                        Vector2 tip = c + Dir(a) * (r0 * out0 + 1.3f * r * (m - 1) + r * (1f - 0.2f * (m - 1)));
                        (_pendingArms ?? (_pendingArms = new List<Vector3>())).Add(new Vector3(a, tip.x, tip.y));
                    }
                }
                else                                 // a channel: two long islands side by side, a narrow passage between
                {
                    role = Role.Channel;
                    float axis = R(0f, 180f), w = R(15f, 45f), len = R(60f, 240f), gap = R(25f, 80f);
                    Vector2 along = Dir(axis), across = Dir(axis + 90f);
                    for (int s = -1; s <= 1; s += 2)
                    {
                        // each side an island of its own: its own width, length, angle, offset along the passage and
                        // ragged outline, with bulges and points on its outer side (the passage side stays clear)
                        float ws = w * R(0.65f, 1.3f), ls = Mathf.Max(ws, len * R(0.55f, 1.15f));
                        float maxTurn = Mathf.Asin(Mathf.Clamp01(0.35f * gap / (0.5f * ls))) * Mathf.Rad2Deg;
                        Vector2 cs = c + across * (s * (ws + 0.5f * gap)) + along * (R(-0.25f, 0.25f) * len);
                        IslandSpec b = Blob(ws, cs);
                        b.stretch = Mathf.Clamp(ls / ws, 1f, 6f);
                        b.axisDeg = Mathf.Round(axis + R(-1f, 1f) * Mathf.Min(10f, maxTurn));
                        b.shelfScale = R(0.15f, 0.35f);          // steep sides: the passage is deep
                        b.roughness = R(0.9f, 1.6f);
                        b.warp = R(0.05f, 0.3f);                 // a little bent, the passage still a passage
                        parts.Add(b);
                        int lumps = RInt(0, 3);
                        for (int q = 0; q < lumps; q++)
                        {
                            Vector2 lc = cs + along * (R(-0.45f, 0.45f) * ls) + across * (s * R(0.4f, 1.1f) * ws);
                            IslandSpec lump = Blob(ws * R(0.35f, 0.8f), lc);
                            lump.stretch = R(1f, 2.5f);
                            lump.roughness = R(0.6f, 1.4f);
                            parts.Add(lump);
                        }
                    }
                    whole = true;
                }
                return parts;
            }

            /// <summary>A mainland coast along one side of the map area: big overlapping pieces, bays between.</summary>
            void PlaceCoast()
            {
                float a = R(0f, 360f);
                Vector2 n = Dir(a), t = Dir(a + 90f);
                float off = _half + R(0f, 200f), span = R(700f, 1400f);
                int k = RInt(5, 9);
                var parts = new List<IslandSpec>();
                for (int i = 0; i < k; i++)
                {
                    float r = R(110f, 240f);
                    Vector2 c = n * (off + r * R(0.6f, 1.1f)) + t * (-0.5f * span + span * i / (k - 1));
                    IslandSpec b = Blob(r, c);
                    b.roughness = R(1f, 3f);
                    b.height = Mathf.Round(R(20f, 60f));
                    b.trees = true;
                    parts.Add(b);
                }
                TryAddGroup(parts, 40f, false, Role.Coast);
            }

            /// <summary>Adds the pieces that keep clear of the other islands (all or none when whole).</summary>
            bool TryAddGroup(List<IslandSpec> parts, float minGap, bool whole, Role role)
            {
                var fits = new List<IslandSpec>();
                var circles = new List<List<Vector3>>();
                foreach (IslandSpec s in parts)
                {
                    List<Vector3> mine = Circles(s);
                    bool ok = !OnLand(new Vector2(s.x, s.z));
                    foreach (Vector3 m in mine)
                    {
                        foreach (Vector3 o in _islandCircles)
                            if (new Vector2(o.x - m.x, o.y - m.y).magnitude < o.z + m.z + minGap) { ok = false; break; }
                        if (!ok) break;
                    }
                    if (ok) { fits.Add(s); circles.Add(mine); }
                    else if (whole) return false;
                }
                if (fits.Count == 0) return false;
                for (int i = 0; i < fits.Count; i++)
                {
                    fits[i].name = IslandName(_islands.Count);
                    _islands.Add(fits[i]);
                    _islandBlock.Add(BlockRadius(fits[i]));
                    _islandCircles.AddRange(circles[i]);
                    _islandGroup.Add(_groups);
                    _islandRole.Add(role);
                }
                _groups++;
                NoteGroupShape(role);
                return true;
            }

            static readonly string[] Names =
            {
                "Holm", "Skerry", "Kettle", "Northpoint", "Gull Rock", "Pine Island", "Needle", "Hook", "Lantern Isle",
                "Seal Rock", "Driftwood", "Heron Isle", "Saddle", "Little Holm", "Gannet", "Fog Island", "Crow Rock", "Tern Isle",
            };

            static string IslandName(int i)
            {
                return i < Names.Length ? Names[i] : "Island " + (i + 1);
            }

            /// <summary>
            /// The islands of the map area (a river's come with the river: PlaceRiverFeatures): pieces of scenery of every
            /// size and shape (Feature), most of them in clusters with open water between, a share scattered on their own.
            /// How many clusters, how tight and how large that share is differ from map to map. Two pieces keep at least
            /// 30 m between their shallows, so a passage between them can be sailed; within a piece they may join.
            /// </summary>
            void PlaceIslands()
            {
                if (_setting == MapSetting.Open) _map.seabedDepth = Mathf.Round(R(18f, 30f));
                float density = _p.islands;
                bool sea = _setting == MapSetting.Open || _setting == MapSetting.Coast;
                if (density > 0f && _setting != MapSetting.River)
                {
                    if (_setting == MapSetting.Open && Chance(0.35f)) PlaceCoast();
                    int target = Mathf.Max(1, Amount(14f * density));
                    int clusters = Mathf.Clamp(Mathf.RoundToInt(target / R(2.5f, 6f)), 1, target);
                    float alone = R(0.1f, 0.45f), spread = R(80f, 200f);
                    var centres = new Vector2[clusters];
                    for (int i = 0; i < clusters; i++) centres[i] = InArea();
                    int placed = 0;
                    for (int t = 0; t < target * 40 && placed < target; t++)
                    {
                        Vector2 c = InArea();
                        if (!Chance(alone))
                        {
                            // round a cluster's centre, thinning out; later tries reach further, as the middle fills up
                            float far = spread * (1f + t / (target * 20f));
                            c = centres[RInt(0, clusters - 1)] + Dir(R(0f, 360f)) * (far * Mathf.Sqrt(-2f * Mathf.Log(Mathf.Max(1e-4f, 1f - _rng.Next01()))));
                            if (!_area.Contains(c)) continue;
                        }
                        bool whole;
                        Role role;
                        List<IslandSpec> parts = Feature(c, out whole, out role);
                        if (TryAddGroup(parts, 30f, whole, role)) placed++;
                    }
                }

                // a few big ones beyond the area, on the horizon
                if (sea && Chance(density > 0f ? 0.8f : 0.4f))
                {
                    int n = RInt(3, 6);
                    float a0 = R(0f, 360f);
                    for (int i = 0; i < n; i++)
                    {
                        float a = a0 + i * 360f / n + R(-20f, 20f);
                        IslandSpec isl = RandomIsland(90f, 200f);
                        isl.height = Mathf.Round(R(25f, 65f));
                        isl.stretch = R(1.2f, 1.8f);
                        isl.trees = true;
                        Vector2 d = Dir(a);
                        float edge = _half / Mathf.Max(Mathf.Abs(d.x), Mathf.Abs(d.y));
                        Vector2 c = d * (edge + 100f + BlockRadius(isl) + R(0f, 500f));
                        isl.x = Mathf.Round(c.x);
                        isl.z = Mathf.Round(c.y);
                        TryAddIsland(isl, 60f, Role.Frame);
                    }
                }
                float maxH = 10f;
                foreach (IslandSpec s in _islands) maxH = Mathf.Max(maxH, s.height);
                _map.maxIslandHeight = maxH;
            }

            // ------------------------------------------------------------ looks

            /// <summary>What a piece of scenery is, so its islands get a look that suits it.</summary>
            internal enum Role { Single, Rocks, Chain, Crescent, Peninsula, Channel, Coast, Frame, Groyne, Sandbar, ShoreRock }

            /// <summary>
            /// The islands' looks (IslandKind, colours, and the heights that go with them), from a stream of their own. One
            /// kind and one palette per piece of scenery (the overlapping pieces of a chain are one island), drawn with
            /// weights that suit what it is and its size (GroupKind); with land round the water 7 in 10 take the land's
            /// kind instead. Landforms only shrink (lower shelves, coves cut inwards), so passages stay open.
            /// </summary>
            void AssignLooks()
            {
                SmallRng look = new SmallRng(Mix(_seed ^ 0x4C4F4F4B, _attempt + 7777));
                int i = 0;
                while (i < _islands.Count)
                {
                    int j = i;
                    float meanR = 0f;
                    while (j < _islands.Count && _islandGroup[j] == _islandGroup[i]) { meanR += _islands[j].radius; j++; }
                    meanR /= j - i;
                    Role role = _islandRole[i];
                    bool own = role == Role.Groyne || role == Role.Sandbar || role == Role.ShoreRock;   // those have their own look
                    IslandKind kind = GroupKind(role, meanR, look.Next01());
                    // with land round the water the islands are of the same rock and soil: mostly the land's own look
                    if (_map.land != null && !own && look.Next01() < 0.7f) kind = _map.land.kind;
                    int lookSeed = (int)(look.NextU() & 0x7FFFFFFFu) | 1;
                    for (int m = i; m < j; m++)
                    {
                        float a = look.Next01(), b = look.Next01();
                        if (own) continue;
                        IslandSpec s = _islands[m];
                        IslandKind km = kind;
                        if (role == Role.Rocks) km = s.radius <= 9f || b < 0.6f ? IslandKind.Stack : IslandKind.Rocky;
                        else if ((km == IslandKind.Rocky || km == IslandKind.Mixed) && s.radius < 7f) km = IslandKind.Stack;
                        ApplyKind(s, km, lookSeed, a, b);
                    }
                    i = j;
                }
                float maxH = 10f;
                foreach (IslandSpec s in _islands) maxH = Mathf.Max(maxH, s.height);
                _map.maxIslandHeight = maxH;
            }

            static IslandKind Weighted(float x, float green, float sandy, float rocky)
            {
                if (x < green) return IslandKind.Green;
                if (x < green + sandy) return IslandKind.Sandy;
                if (x < green + sandy + rocky) return IslandKind.Rocky;
                return IslandKind.Mixed;
            }

            static IslandKind GroupKind(Role role, float r, float x)
            {
                switch (role)
                {
                    case Role.Rocks: return IslandKind.Stack;
                    case Role.Chain:
                    case Role.Crescent: return r < 9f ? IslandKind.Stack : Weighted(x, 0.2f, 0.25f, 0.35f);
                    case Role.Peninsula: return Weighted(x, 0.3f, 0f, 0.25f);
                    case Role.Channel: return Weighted(x, 0.35f, 0f, 0.4f);
                    case Role.Coast:
                    case Role.Frame: return Weighted(x, 0.4f, 0f, 0.25f);
                }
                if (r < 9f) return IslandKind.Stack;
                return r < 30f ? Weighted(x, 0.15f, 0.35f, 0.35f) : Weighted(x, 0.3f, 0.15f, 0.25f);
            }

            /// <summary>One island's look; a and b in [0, 1) from the look stream.</summary>
            static void ApplyKind(IslandSpec s, IslandKind k, int lookSeed, float a, float b)
            {
                s.kind = k;
                s.lookSeed = lookSeed;
                float r = s.radius;
                switch (k)
                {
                    case IslandKind.Stack:
                    {
                        // mostly tall stacks and spires, a fifth low wave-washed skerries (still showing at 100 m and more).
                        // At least 4 m across the waterline, so the rock always covers a land-grid cell.
                        s.radius = Mathf.Max(s.radius, 4f);
                        float c = Mathf.Repeat(a * 7.31f + b * 3.7f, 1f);
                        s.height = c < 0.2f ? Mathf.Round(Mathf.Lerp(1.5f, 3.5f, a) * 2f) * 0.5f
                                            : Mathf.Round(Mathf.Clamp(s.radius * Mathf.Lerp(1f, 3.5f, a), 5f, 40f));
                        s.stretch = Mathf.Min(s.stretch, 2.5f);
                        s.trees = false;
                        break;
                    }
                    case IslandKind.Sandy:
                        s.height = Mathf.Floor(Mathf.Clamp(r * Mathf.Lerp(0.07f, 0.16f, a), 3f, 9f) + 0.5f);
                        break;
                    case IslandKind.Rocky:
                        s.height = Mathf.Max(s.height, Mathf.Round(Mathf.Clamp(r * Mathf.Lerp(0.3f, 0.6f, a), 6f, 60f)));
                        break;
                    case IslandKind.Green:
                        s.height = Mathf.Max(s.height, Mathf.Round(Mathf.Clamp(r * Mathf.Lerp(0.2f, 0.4f, a), 4f, 40f)));
                        break;
                    case IslandKind.Mixed:
                        s.height = Mathf.Max(s.height, Mathf.Round(Mathf.Clamp(r * Mathf.Lerp(0.25f, 0.5f, a), 5f, 60f)));
                        break;
                }
            }

            // ------------------------------------------------------------ the rest

            void Finish()
            {
                _map.designWindDeg = _wind;
                _map.windSpeed = Mathf.Round(R(5f, 9f) * 2f) * 0.5f;
                _map.tuning = _p.arcade ? BoatTuning.Arcade() : null;
                _map.countdownSeconds = 0f;
                _map.fogStart = Mathf.Round(R(250f, 400f));
                _map.fogEnd = Mathf.Round(R(1300f, 2500f));
                _map.name = _setting == MapSetting.Open ? "Generated " + _seed : "Generated " + MapGenParams.SettingName(_setting) + " " + _seed;
                int near = 0;
                foreach (IslandSpec s in _islands) if (_area.Contains(new Vector2(s.x, s.z))) near++;
                _map.description = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0}, map area {1:0} x {1:0} m, {2} island pieces, {3} shoals, {4} landmarks, {5} buoys, {6:0} % navigable, wind {7:0.#} m/s from the {8}.",
                    _sceneName ?? "open water", _p.areaSize, near, _shoals.Count, _map.landmarks.Length, _map.marks.Length, 100f * _water.Share,
                    _map.windSpeed, Compass(_wind));
            }
        }
    }
}
