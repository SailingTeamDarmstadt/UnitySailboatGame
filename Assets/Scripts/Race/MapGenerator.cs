using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace SailSim
{
    /// <summary>The shape of a generated course.</summary>
    public enum CourseTemplate
    {
        Any = 0,             // one of the others, chosen by the seed
        WindwardLeeward = 1, // beat to a windward mark, run back to a leeward mark or gate, reach to the finish
        Triangle = 2,        // beat, two reaches round a wing mark, a reach away to the finish
        Slalom = 3,          // reaches and runs only, a gybe at every mark (like Island Sprint)
        Random = 4           // 2-5 legs in any direction, beats included
    }

    /// <summary>Where a generated course is sailed: the kind of water and the land round it.</summary>
    public enum MapSetting
    {
        Open = 0,    // open water with islands (the maps as they always were)
        Lake = 1,    // a lake of any shape (oval, long and narrow, lobed, with arms and bays), land all round, islands in it
        River = 2,   // a river (narrow to wide, straight to meandering) with islands, sandbars, side arms and groynes
        Coast = 3,   // land on one side (bays, headlands, inlets), the open sea on the other, islands offshore
        Any = 4      // one of the others, chosen by the seed
    }

    /// <summary>What <see cref="MapGenerator"/> makes. The same parameters and seed always give the same map.</summary>
    [Serializable]
    public class MapGenParams
    {
        public CourseTemplate template = CourseTemplate.Any;
        /// <summary>
        /// The water: open sea (the default, the maps as they always were), a lake, a river or a coast. On a river the
        /// course follows the river: windward_leeward lays it in a wind along the river, slalom in a wind across it, the
        /// others take the wind as it comes; 'islands' sets how much there is in the river (islands, sandbars, groynes).
        /// </summary>
        public MapSetting setting = MapSetting.Open;
        /// <summary>Leg length scale: 1 = legs of about 130-420 m (a 2-5 minute race in the arcade boat).</summary>
        public float size = 1f;
        /// <summary>0 = open water, 1 = crowded island group (Island Sprint is about 1).</summary>
        public float islands = 0.5f;
        /// <summary>
        /// 0 = islands as they always were (rounded blobs of 12-110 m, kept well clear of the legs); 1 = islands of every
        /// size (rocks to big ones) and shape (long, ragged, chains, crescents round a bay, peninsulas, channels between two
        /// long islands, sometimes a mainland coast), closer to the legs. The same seed with variety 0 gives the maps it gave before.
        /// </summary>
        public float variety = 0f;
        /// <summary>
        /// 0 = every island the classic green hill with a beach rim (the maps as they always were); 1 = every island one of
        /// the newer looks (IslandKind): sea stacks and skerries, low sandy islands, rocky cliffs, forested green islands,
        /// rocky headlands with beaches in the bays, in varied colours. In between, that share of the islands. Drawn from
        /// a stream of its own: the course and the island layout are the same as with 0.
        /// </summary>
        public float looks = 0f;
        /// <summary>0 = no hazards, 1 = Island Sprint's amount of barrels, rocks, whales, motorboats, ...</summary>
        public float hazards = 0.5f;
        /// <summary>
        /// The river's current (setting river), as a share of the one drawn from the seed: 1 = 0.3-1.2 m/s in mid-stream
        /// (at most 15 % of minWind, so every leg can be sailed against it), 0 = still water, up to 2.
        /// </summary>
        public float current = 1f;
        /// <summary>
        /// Navigation marks and other buoys besides the course: lateral marks along channels and rivers, cardinal marks
        /// round dangers, safe water and special marks, moorings, fishing floats, channel poles; and course marks of
        /// varied shapes and colours. 0 = none (the course marks as they always were), 1 = plenty. Negative = as 'variety'.
        /// Drawn from a stream of its own: the course, islands and hazards are the same as with 0.
        /// </summary>
        public float navMarks = -1f;
        /// <summary>
        /// Built things: lighthouses, piers and jetties, fish farms, moored boats, breakwaters, houses, bridges, ...
        /// 0 = none, 1 = plenty. Negative = as 'variety'. Drawn from a stream of its own, like navMarks.
        /// </summary>
        public float landmarks = -1f;
        /// <summary>
        /// Shallows under the water, always with the marks that warn of them (IALA): banks and reefs in open water
        /// (isolated danger marks on small ones, cardinals round larger ones), spits running out from the shore
        /// (a cardinal off the tip), banks along a river (lateral marks on their channel side). 0 = none, 1 = plenty.
        /// Negative = as 'variety'. Drawn from a stream of its own, like navMarks.
        /// </summary>
        public float shoals = -1f;
        /// <summary>Arcade boat (like Island Sprint) or the realistic one (like Archipelago).</summary>
        public bool arcade = true;
        /// <summary>Mean wind speed range, m/s; the direction is drawn from the seed (any).</summary>
        public float minWind = 5f;
        public float maxWind = 9f;

        public MapGenParams Clone() { return (MapGenParams)MemberwiseClone(); }

        public void Sanitize()
        {
            size = Mathf.Clamp(float.IsNaN(size) ? 1f : size, 0.4f, 2.5f);
            islands = Mathf.Clamp01(float.IsNaN(islands) ? 0.5f : islands);
            variety = Mathf.Clamp01(float.IsNaN(variety) ? 0f : variety);
            looks = Mathf.Clamp01(float.IsNaN(looks) ? 0f : looks);
            hazards = Mathf.Clamp01(float.IsNaN(hazards) ? 0.5f : hazards);
            current = Mathf.Clamp(float.IsNaN(current) ? 1f : current, 0f, 2f);
            navMarks = float.IsNaN(navMarks) || navMarks < 0f ? variety : Mathf.Clamp01(navMarks);
            landmarks = float.IsNaN(landmarks) || landmarks < 0f ? variety : Mathf.Clamp01(landmarks);
            shoals = float.IsNaN(shoals) || shoals < 0f ? variety : Mathf.Clamp01(shoals);
            minWind = Mathf.Clamp(float.IsNaN(minWind) ? 5f : minWind, 2f, 16f);
            maxWind = Mathf.Clamp(float.IsNaN(maxWind) ? 9f : maxWind, minWind, 16f);
            if (!Enum.IsDefined(typeof(CourseTemplate), template)) template = CourseTemplate.Any;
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

        public static bool TryParseTemplate(string name, out CourseTemplate t)
        {
            string n = (name ?? "").Trim().ToLowerInvariant().Replace("-", "").Replace("_", "");
            switch (n)
            {
                case "": case "any": t = CourseTemplate.Any; return true;
                case "windwardleeward": case "wl": t = CourseTemplate.WindwardLeeward; return true;
                case "triangle": t = CourseTemplate.Triangle; return true;
                case "slalom": t = CourseTemplate.Slalom; return true;
                case "random": t = CourseTemplate.Random; return true;
            }
            t = CourseTemplate.Any;
            return false;
        }

        public static string TemplateName(CourseTemplate t)
        {
            switch (t)
            {
                case CourseTemplate.WindwardLeeward: return "windward_leeward";
                case CourseTemplate.Triangle: return "triangle";
                case CourseTemplate.Slalom: return "slalom";
                case CourseTemplate.Random: return "random";
            }
            return "any";
        }
    }

    /// <summary>
    /// Random race maps from a seed, for training and evaluating controllers on many different courses.
    /// Deterministic: <c>Generate(seed, p)</c> always returns the same map (no UnityEngine.Random, no time).
    ///
    /// Built course first, scenery second: the course (in the frame of a random wind direction) from a
    /// template, then islands round the legs (kept out of a corridor along each leg, wider on beats for
    /// tacking room, and off the marks and the start), then hazards along the legs. Every map is checked
    /// on a 4 m grid over the island terrain (the same height function the game uses) and the solid
    /// hazards: marks, lines and start slots in deep water, room to round every mark, and every leg
    /// sailable without a long detour (A*). A map that fails is drawn again from the next attempt's
    /// stream; a solid hazard that would block a leg is left out.
    /// </summary>
    public static partial class MapGenerator
    {
        /// <summary>Bumped whenever the same seed and parameters give a different map.</summary>
        public const int Version = 3;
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
            // nothing fitted: the same setting without islands and hazards (on open water that always fits)
            MapGenParams open = p.Clone();
            open.islands = 0f;
            open.hazards = 0f;
            for (int attempt = MaxAttempts; attempt < 2 * MaxAttempts; attempt++)
            {
                attempts++;
                RaceMapDefinition m = new Builder(seed, attempt, open).Build();
                if (m != null) return m;
            }
            throw new InvalidOperationException("MapGenerator: no valid map for seed " + seed);
        }

        /// <summary>
        /// Checks a map (generated or hand-made) the way the generator does. Returns null when it is
        /// sailable, else what is wrong.
        /// </summary>
        public static string Check(RaceMapDefinition map, float shallow = Shallow)
        {
            return CheckWith(map, new IslandManager.Field(map.islands, map.seabedDepth, map.land), shallow, null);
        }

        /// <summary>
        /// Check with a field already made for the map (the generator's: its land made ready once). Its grid covers
        /// the course (its marks and start slots, 120 m round), whatever other marks the map has, so it lies the same
        /// from one call to the next and 'shallowCells' can carry its depths while the islands and land stay the same.
        /// </summary>
        static string CheckWith(RaceMapDefinition map, IslandManager.Field field, float shallow, ShallowCells shallowCells)
        {
            var plan = CoursePlan.FromMap(map);
            if (plan == null) return "course needs a start line first and a finish line last";
            var grid = Grid.ForMap(map, field, shallow, 120f, true, shallowCells);
            StampMarks(grid, map);
            StampSolidHazards(grid, map);
            StampLandmarks(grid, map);
            return CheckCourse(grid, field, plan, map.startSlots);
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

        /// <summary>Blocked cells (land or shallows, solid hazards, marks) on a 4 m grid, and A* across it.</summary>
        /// <summary>A grid's cells (0 unknown, 1 deep enough, 2 shallow), kept while grids of the same place are asked for.</summary>
        sealed class ShallowCells
        {
            public sbyte[] v;
            Vector2 _origin;
            int _w, _h;
            /// <summary>Ready for a grid at origin of w x h cells (cleared if it was another's).</summary>
            public void For(Vector2 origin, int w, int h)
            {
                if (v != null && origin == _origin && w == _w && h == _h) return;
                _origin = origin; _w = w; _h = h;
                v = new sbyte[w * h];
            }
        }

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

            Grid(Rect r, IslandManager.Field field, float shallow, ShallowCells cache = null)
            {
                _origin = new Vector2(r.xMin, r.yMin);
                _w = Mathf.Max(2, Mathf.CeilToInt(r.width / Cell));
                _h = Mathf.Max(2, Mathf.CeilToInt(r.height / Cell));
                int n = _w * _h;
                _blocked = new bool[n];
                _g = new float[n];
                _closed = new int[n];
                _seen = new int[n];
                if (cache != null) cache.For(_origin, _w, _h);
                for (int j = 0; j < _h; j++)
                    for (int i = 0; i < _w; i++)
                    {
                        Vector2 p = Centre(i, j);
                        int k = j * _w + i;
                        if (cache == null) { _blocked[k] = field.Depth(p.x, p.y) < shallow; continue; }
                        if (cache.v[k] == 0) cache.v[k] = (sbyte)(field.Depth(p.x, p.y) < shallow ? 2 : 1);
                        _blocked[k] = cache.v[k] == 2;
                    }
            }

            /// <summary>The course's grid round all the map's marks, or with 'courseOnly' round the course's (see CheckWith).</summary>
            public static Grid ForMap(RaceMapDefinition map, IslandManager.Field field, float shallow, float margin,
                                      bool courseOnly = false, ShallowCells cache = null)
            {
                float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
                Action<Vector2> grow = p =>
                {
                    x0 = Mathf.Min(x0, p.x); x1 = Mathf.Max(x1, p.x);
                    z0 = Mathf.Min(z0, p.y); z1 = Mathf.Max(z1, p.y);
                };
                HashSet<string> used = null;
                if (courseOnly && map.course != null && map.course.Length > 0)
                {
                    used = new HashSet<string>();
                    foreach (CourseWaypoint wp in map.course) { if (wp.markA != null) used.Add(wp.markA); if (wp.markB != null) used.Add(wp.markB); }
                }
                foreach (MarkSpec m in map.marks) if (used == null || used.Contains(m.id)) grow(m.Position);
                foreach (Vector2 s in map.startSlots) grow(s);
                if (x0 > x1) { x0 = z0 = -100f; x1 = z1 = 100f; }
                return new Grid(Rect.MinMaxRect(x0 - margin, z0 - margin, x1 + margin, z1 + margin), field, shallow, cache);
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
                    if (!p.solid) continue;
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
            CourseTemplate _template;
            float _wind;                         // from, deg
            readonly RaceMapDefinition _map = new RaceMapDefinition();
            CoursePlan _plan;
            readonly List<float> _legRel = new List<float>();   // per leg: bearing relative to the wind (0 = dead upwind)
            readonly List<Vector2> _keepSegA = new List<Vector2>(), _keepSegB = new List<Vector2>();
            readonly List<float> _keepHalf = new List<float>();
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
            string _courseName;
            string _sceneName;                  // "a winding river", ... (null on open water)

            public Builder(int seed, int attempt, MapGenParams p)
            {
                _seed = seed;
                _attempt = attempt;
                _p = p;
                _rng = new SmallRng(Mix(seed, attempt));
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
                _template = _p.template;
                if (_template == CourseTemplate.Any) _template = (CourseTemplate)RInt(1, 4);
                _courseName = MapGenParams.TemplateName(_template).Replace('_', '-');
                if (_setting == MapSetting.River)
                {
                    if (!LayRiver()) return null;
                }
                else
                {
                    _wind = Mathf.Round(R(0f, 360f));
                    if (!LayCourse()) return null;
                    if (_setting == MapSetting.Lake) MakeLake();
                    else if (_setting == MapSetting.Coast) MakeCoast();
                }
                if (_map.land != null) _landField = new IslandManager.Field(new IslandSpec[0], _map.seabedDepth, _map.land);
                PlaceIslands();
                if (_setting == MapSetting.River) PlaceRiverFeatures();
                if (_setting == MapSetting.Lake || _setting == MapSetting.Coast) PlaceShoreRocks();
                if (_p.looks > 0f || _setting != MapSetting.Open) AssignLooks();
                _map.islands = _islands.ToArray();
                if (_map.land != null) _map.maxIslandHeight = Mathf.Max(_map.maxIslandHeight, LandTop(_map.land));
                _field = _landField != null ? new IslandManager.Field(_map.islands, _map.seabedDepth, _landField)
                                            : new IslandManager.Field(_map.islands, _map.seabedDepth);
                _grid = Grid.ForMap(_map, _field, Shallow, 140f);
                StampMarks(_grid, _map);
                if (CheckCourse(_grid, _field, _plan, _map.startSlots) != null) return null;
                if (_p.hazards > 0f) PlaceHazards();
                int marksBefore = _map.marks.Length;
                if (_p.landmarks > 0f) PlaceLandmarks();
                int marksLandmarks = _map.marks.Length;
                if (_p.shoals > 0f) PlaceShoals();
                int marksShoals = _map.marks.Length;
                if (_p.navMarks > 0f) PlaceNavMarks();
                if (_map.marks.Length > marksBefore || (_map.landmarks != null && _map.landmarks.Length > 0))
                    KeepSailable(marksBefore, marksLandmarks, marksShoals);
                RecordFeatures();
                Finish();
                return _map;
            }

            // ------------------------------------------------------------ course

            struct LegSpec { public float rel, len; public LegSpec(float r, float l) { rel = r; len = l; } }

            List<LegSpec> TemplateLegs()
            {
                float k = _p.size;
                var legs = new List<LegSpec>();
                switch (_template)
                {
                    case CourseTemplate.WindwardLeeward:
                    {
                        float l1 = R(260f, 420f) * k;
                        float s = Sign();
                        legs.Add(new LegSpec(R(-8f, 8f), l1));
                        // the run comes back to one side of the start line
                        legs.Add(new LegSpec(180f + s * R(14f, 24f), l1 + R(70f, 130f) * k));
                        legs.Add(new LegSpec(-s * R(75f, 105f), R(90f, 150f) * k));
                        break;
                    }
                    case CourseTemplate.Triangle:
                    {
                        float l1 = R(260f, 400f) * k;
                        float l2 = l1 * R(0.55f, 0.75f);
                        float s = Sign();
                        legs.Add(new LegSpec(R(-8f, 8f), l1));
                        // wing mark, then a shorter second reach so the leeward mark sits off the first beat
                        legs.Add(new LegSpec(s * R(110f, 130f), l2));
                        legs.Add(new LegSpec(s * R(205f, 222f), l2 * R(0.6f, 0.8f)));
                        legs.Add(new LegSpec(s * R(95f, 115f), l1 * R(0.3f, 0.45f)));   // reach away from the triangle to the finish
                        break;
                    }
                    case CourseTemplate.Slalom:
                    {
                        int n = RInt(3, 5);
                        float s = Sign();
                        legs.Add(new LegSpec(s * R(75f, 110f), R(130f, 230f) * k));
                        for (int i = 1; i < n; i++)
                        {
                            s = -s;   // the other gybe: every mark is a gybe
                            legs.Add(new LegSpec(s * R(110f, 165f), R(130f, 230f) * k));
                        }
                        break;
                    }
                    default:
                    {
                        int n = RInt(2, 5);
                        float prev = R(0f, 360f);
                        legs.Add(new LegSpec(prev, R(130f, 320f) * k));
                        for (int i = 1; i < n; i++)
                        {
                            float rel = prev;
                            for (int t = 0; t < 20; t++)
                            {
                                rel = R(0f, 360f);
                                float turn = Mathf.Abs(Mathf.DeltaAngle(prev, rel));
                                if (turn >= 35f && turn <= 160f) break;
                            }
                            legs.Add(new LegSpec(rel, R(130f, 320f) * k));
                            prev = rel;
                        }
                        break;
                    }
                }
                return legs;
            }

            bool LayCourse()
            {
                List<LegSpec> legs = TemplateLegs();
                var dirs = new List<Vector2>();
                var lens = new List<float>();
                var rels = new List<float>();
                foreach (LegSpec l in legs)
                {
                    dirs.Add(Dir(_wind + l.rel));
                    lens.Add(l.len);
                    rels.Add(l.rel);
                }
                return BuildCourse(Vector2.zero, dirs, lens, rels, null, 1f, 40f);
            }

            /// <summary>
            /// The course from its legs (unit directions, lengths, bearings relative to the wind): the marks, lines and
            /// start slots, the geometry checks, and the corridors the islands keep out of. caps: per waypoint (0 the
            /// start, last the finish) the longest half line that fits there (null: no limit); slotScale squeezes the
            /// start slots across; legClear: m every other leg and slot keeps from a mark.
            /// </summary>
            bool BuildCourse(Vector2 start, List<Vector2> dirs, List<float> lens, List<float> rels, float[] caps, float slotScale, float legClear)
            {
                _plan = new CoursePlan();
                var marks = new List<MarkSpec>();
                var course = new List<CourseWaypoint>();
                int nLegs = dirs.Count;

                // ---- start line square to the first leg, committee boat at its starboard end
                Vector2 d0 = dirs[0];
                float startHalf = R(35f, 60f);
                if (caps != null) startHalf = Mathf.Min(startHalf, caps[0]);
                Vector2 right0 = RightOf(d0);
                marks.Add(new MarkSpec("committee", MarkKind.CommitteeBoat, start.x + right0.x * startHalf, start.y + right0.y * startHalf, "Start boat"));
                marks.Add(new MarkSpec("pin", MarkKind.StartPin, start.x - right0.x * startHalf, start.y - right0.y * startHalf, "Start pin"));
                course.Add(new CourseWaypoint(WaypointKind.StartLine, "committee", "pin", "Start"));
                _plan.points.Add(start);
                _plan.kinds.Add(WaypointKind.StartLine);
                _plan.lineHalf.Add(startHalf);
                _plan.lineAxis.Add(right0);

                // ---- the marks
                Vector2 p = start;
                int markNo = 0;
                for (int i = 0; i < nLegs; i++)
                {
                    Vector2 d = dirs[i];
                    p += d * lens[i];
                    _legRel.Add(Mathf.DeltaAngle(0f, rels[i]));
                    _plan.points.Add(p);
                    if (i == nLegs - 1)
                    {
                        float half = R(20f, 32f);
                        if (caps != null) half = Mathf.Min(half, caps[i + 1]);
                        Vector2 r = RightOf(d);
                        marks.Add(new MarkSpec("finish-boat", MarkKind.CommitteeBoat, p.x + r.x * half, p.y + r.y * half, "Finish boat"));
                        marks.Add(new MarkSpec("finish-pin", MarkKind.StartPin, p.x - r.x * half, p.y - r.y * half, "Finish pin"));
                        course.Add(new CourseWaypoint(WaypointKind.FinishLine, "finish-boat", "finish-pin", "Finish"));
                        _plan.kinds.Add(WaypointKind.FinishLine);
                        _plan.lineHalf.Add(half);
                        _plan.lineAxis.Add(r);
                        break;
                    }
                    markNo++;
                    bool run = Mathf.Abs(Mathf.DeltaAngle(rels[i], 180f)) < 35f;
                    if (run && Chance(0.5f) && (caps == null || caps[i + 1] >= 28f))
                    {
                        float half = R(28f, 40f);
                        if (caps != null) half = Mathf.Min(half, caps[i + 1]);
                        Vector2 r = RightOf(d);
                        string a = "gate" + markNo + "-a", b = "gate" + markNo + "-b";
                        marks.Add(new MarkSpec(a, MarkKind.GateMark, p.x + r.x * half, p.y + r.y * half, "Gate"));
                        marks.Add(new MarkSpec(b, MarkKind.GateMark, p.x - r.x * half, p.y - r.y * half, "Gate"));
                        course.Add(new CourseWaypoint(WaypointKind.Gate, a, b, "Gate"));
                        _plan.kinds.Add(WaypointKind.Gate);
                        _plan.lineHalf.Add(half);
                        _plan.lineAxis.Add(r);
                    }
                    else
                    {
                        Vector2 next = dirs[i + 1];
                        float cross = d.x * next.y - d.y * next.x;   // > 0: a left turn, the mark on the port side
                        WaypointKind k = Mathf.Abs(cross) < 0.05f ? (Chance(0.5f) ? WaypointKind.RoundPort : WaypointKind.RoundStarboard)
                            : cross > 0f ? WaypointKind.RoundPort : WaypointKind.RoundStarboard;
                        string id = "m" + markNo;
                        marks.Add(new MarkSpec(id, MarkKind.CourseMark, p.x, p.y, "Mark " + markNo));
                        course.Add(new CourseWaypoint(k, id, null, "Mark " + markNo));
                        _plan.kinds.Add(k);
                        _plan.lineHalf.Add(0f);
                        _plan.lineAxis.Add(Vector2.zero);
                    }
                }

                // ---- start slots behind the line, two rows of four, 14 m apart
                float[] across = { 0f, -14f, 14f, -28f, -7f, 7f, -21f, 21f };
                var slots = new Vector2[across.Length];
                for (int s = 0; s < slots.Length; s++)
                    slots[s] = start - d0 * (s < 4 ? 45f : 68f) + right0 * (across[s] * slotScale);

                // ---- geometry: marks apart, legs clear of other marks, a sensible size
                for (int a = 0; a < marks.Count; a++)
                    for (int b = a + 1; b < marks.Count; b++)
                    {
                        if (SamePair(marks[a], marks[b])) continue;
                        if ((marks[a].Position - marks[b].Position).magnitude < 60f) return false;
                    }
                for (int w = 0; w < _plan.points.Count; w++)
                    for (int l = 0; l < _plan.Legs; l++)
                    {
                        if (l == w || l + 1 == w) continue;   // its own legs
                        float half = _plan.lineHalf[w];
                        Vector2 c = _plan.points[w];
                        if (caps != null && half > 0f)
                        {
                            // in a river a leg may cross a line (a run back through the start line), clear of both its ends
                            Vector2 ax = _plan.lineAxis[w];
                            if (SegDist(c + ax * half, _plan.points[l], _plan.points[l + 1]) < legClear
                                || SegDist(c - ax * half, _plan.points[l], _plan.points[l + 1]) < legClear) return false;
                            continue;
                        }
                        float dist = SegDist(c, _plan.points[l], _plan.points[l + 1]);
                        if (dist < half + legClear) return false;
                    }
                // (in a river the run back may pass the pre-start slots: they are empty by then)
                if (caps == null)
                    foreach (Vector2 s in slots)
                        for (int l = 1; l < _plan.Legs; l++)
                            if (SegDist(s, _plan.points[l], _plan.points[l + 1]) < legClear) return false;
                Rect bounds = PointBounds(_plan.points);
                if (bounds.width > 1400f || bounds.height > 1400f) return false;

                _map.marks = marks.ToArray();
                _map.course = course.ToArray();
                _map.startSlots = slots;
                float hdg = Bearing(d0);
                float rel0 = Mathf.DeltaAngle(_wind, hdg);
                if (Mathf.Abs(rel0) < 48f) hdg = _wind + (rel0 >= 0f ? 48f : -48f);   // close-hauled, not in irons
                _map.startHeadingDeg = Mathf.Repeat(Mathf.Round(hdg), 360f);

                // ---- corridors the islands keep out of
                AddKeep(slots[slots.Length - 1] - d0 * 20f, start, startHalf + 25f);
                for (int l = 0; l < _plan.Legs; l++)
                {
                    bool beat = Mathf.Abs(_legRel[l]) < 55f;
                    float half = beat ? Mathf.Clamp(0.3f * _plan.LegLength(l), 70f, 140f) : 45f;
                    AddKeep(_plan.points[l], _plan.points[l + 1], half);
                }
                for (int w = 0; w < _plan.points.Count; w++)
                    AddKeep(_plan.points[w], _plan.points[w], 45f + _plan.lineHalf[w]);
                return true;
            }

            static bool SamePair(MarkSpec a, MarkSpec b)
            {
                return (a.id == "committee" && b.id == "pin") || (a.id == "finish-boat" && b.id == "finish-pin")
                    || (a.kind == MarkKind.GateMark && b.kind == MarkKind.GateMark && a.id.Substring(0, a.id.Length - 2) == b.id.Substring(0, b.id.Length - 2));
            }

            void AddKeep(Vector2 a, Vector2 b, float half)
            {
                _keepSegA.Add(a);
                _keepSegB.Add(b);
                _keepHalf.Add(half);
            }

            /// <summary>How far land must stay from the corridors: &gt; 0 means clear by that much.</summary>
            float KeepClearance(Vector2 c, float r)
            {
                // with variety, land may come nearer the legs and marks (the A* check still keeps every leg sailable);
                // the start (corridor 0) keeps its room
                float scale = 1f - 0.6f * _p.variety;
                float best = float.MaxValue;
                for (int i = 0; i < _keepHalf.Count; i++)
                {
                    float half = i == 0 ? _keepHalf[i] : Mathf.Max(25f, _keepHalf[i] * scale);
                    best = Mathf.Min(best, SegDist(c, _keepSegA[i], _keepSegB[i]) - half - r);
                }
                return best;
            }

            static Rect PointBounds(List<Vector2> pts)
            {
                float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
                foreach (Vector2 p in pts)
                {
                    x0 = Mathf.Min(x0, p.x); x1 = Mathf.Max(x1, p.x);
                    z0 = Mathf.Min(z0, p.y); z1 = Mathf.Max(z1, p.y);
                }
                return Rect.MinMaxRect(x0, z0, x1, z1);
            }

            // ------------------------------------------------------------ settings: lake, coast, river

            /// <summary>On the land (of a lake, river or coast): never on the open sea.</summary>
            bool OnLand(Vector2 c) { return _landField != null && _landField.LandWater(c.x, c.y) < 0f; }

            static float LandTop(LandSpec l) { return Mathf.Max(l.bankHeight, l.cliff > 0f ? l.cliffHeight : 0f) + 1.4f * l.hillHeight + l.mountainHeight; }

            /// <summary>Points along the corridors the land keeps out of (as KeepClearance sees them), with their half widths.</summary>
            void CorridorSamples(List<Vector2> pts, List<float> halves)
            {
                float scale = 1f - 0.6f * _p.variety;
                for (int i = 0; i < _keepHalf.Count; i++)
                {
                    float half = i == 0 ? _keepHalf[i] : Mathf.Max(25f, _keepHalf[i] * scale);
                    Vector2 a = _keepSegA[i], b = _keepSegB[i];
                    int n = Mathf.Max(1, Mathf.CeilToInt((b - a).magnitude / 20f));
                    for (int k = 0; k <= n; k++) { pts.Add(Vector2.Lerp(a, b, k / (float)n)); halves.Add(half); }
                }
            }

            LandSpec NewLand()
            {
                Rect course = PointBounds(_plan.points);
                return new LandSpec
                {
                    seed = SubSeed(),
                    lookSeed = SubSeed() | 1,
                    centre = new Vector2(Mathf.Round(course.center.x), Mathf.Round(course.center.y)),
                    extent = 2200f,
                };
            }

            /// <summary>The land's look and relief: kind drawn with the given weights (green, mixed, rocky; the rest sandy).</summary>
            /// <summary>The land's look and relief; coast: a sea coast (higher cliffs more often, more relief near the shore).</summary>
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

            /// <summary>A lake round the course: one oval, a long (bent) finger lake, or lobes round the marks, with arms and bays.</summary>
            void MakeLake()
            {
                LandSpec l = NewLand();
                _map.seabedDepth = Mathf.Round(R(10f, 40f));
                LandLook(l, 0.45f, 0.25f, 0.2f);
                l.shelf = l.kind == IslandKind.Sandy ? R(40f, 90f) : R(15f, 60f);
                l.shoreNoise = R(8f, 30f);
                l.shoreScale = R(100f, 300f);
                float room = LogR(50f, 450f) + l.shoreNoise;      // water beyond the corridors

                var pts = new List<Vector2>();
                var halves = new List<float>();
                CorridorSamples(pts, halves);
                Vector2 c = Vector2.zero;
                foreach (Vector2 q in pts) c += q;
                c /= pts.Count;
                // the course's long axis (principal axis of the corridor points)
                float sxx = 0f, szz = 0f, sxz = 0f;
                foreach (Vector2 q in pts) { Vector2 d = q - c; sxx += d.x * d.x; szz += d.y * d.y; sxz += d.x * d.y; }
                float ang = 0.5f * Mathf.Atan2(2f * sxz, sxx - szz);       // radians from +x
                Vector2 u = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)), v = new Vector2(-u.y, u.x);
                float u0 = float.MaxValue, u1 = float.MinValue, v0 = float.MaxValue, v1 = float.MinValue;
                for (int i = 0; i < pts.Count; i++)
                {
                    float pu = Vector2.Dot(pts[i] - c, u), pv = Vector2.Dot(pts[i] - c, v);
                    u0 = Mathf.Min(u0, pu - halves[i]); u1 = Mathf.Max(u1, pu + halves[i]);
                    v0 = Mathf.Min(v0, pv - halves[i]); v1 = Mathf.Max(v1, pv + halves[i]);
                }
                Vector2 mid = c + u * (0.5f * (u0 + u1)) + v * (0.5f * (v0 + v1));
                float hu = 0.5f * (u1 - u0), hv = 0.5f * (v1 - v0);

                var basins = new List<LandBasin>();
                var chans = new List<LandChannel>();
                float shape = R(0f, 1f);
                if (shape < 0.35f)
                {
                    // one oval round the course's box: the box's corners inside, with the coast's wobbles taken off
                    float rough = R(0.2f, 1.2f), warp = R(0f, 0.15f);
                    float shrink = 0.28f * Mathf.Min(rough, 1f) + 0.28f * Mathf.Max(0f, rough - 1f) + 2f * warp;
                    float A = hu + room, B = hv + room;
                    float f = Mathf.Sqrt((hu / A) * (hu / A) + (hv / B) * (hv / B)) / Mathf.Max(0.3f, 1f - shrink);
                    f = Mathf.Max(1f, f) * 1.05f;
                    A *= f; B *= f;
                    bool alongU = A >= B;
                    basins.Add(new LandBasin
                    {
                        x = Mathf.Round(mid.x), z = Mathf.Round(mid.y),
                        radius = Mathf.Round(Mathf.Min(A, B)), stretch = Mathf.Max(A, B) / Mathf.Min(A, B),
                        axisDeg = Mathf.Round(Bearing(alongU ? u : v)), roughness = rough, warp = warp, seed = SubSeed(),
                    });
                    _sceneName = "an oval lake";
                }
                else if (shape < 0.6f)
                {
                    // a finger lake: a long, gently bent channel along the course's axis, as wide as the course needs there
                    float ext0 = u0 - room - R(300f, 1500f), ext1 = u1 + room + R(300f, 1500f);
                    float amp = R(0f, 0.25f) * room, lam = R(800f, 2500f), ph = R(0f, 6.283f);
                    float baseHw = hv + room;
                    float step = 40f;
                    int n = Mathf.CeilToInt((ext1 - ext0) / step);
                    var cp = new Vector2[n + 1];
                    var hw = new float[n + 1];
                    int ns = SubSeed();
                    for (int k = 0; k <= n; k++)
                    {
                        float t = ext0 + k * step;
                        float off = 0.5f * (v0 + v1) + amp * Mathf.Sin(6.283f * t / lam + ph);
                        cp[k] = c + u * t + v * off;
                        float need = 0f;
                        for (int i = 0; i < pts.Count; i++)
                        {
                            float pu = Vector2.Dot(pts[i] - c, u);
                            if (Mathf.Abs(pu - t) > halves[i] + step) continue;
                            need = Mathf.Max(need, Mathf.Abs(Vector2.Dot(pts[i] - c, v) - off) + halves[i]);
                        }
                        float vary = 0.75f + 0.5f * Noise1(t / 500f, ns);
                        float taper = Mathf.Min(1f, Mathf.Min(t - ext0, ext1 - t) / 600f);
                        hw[k] = Mathf.Max(need > 0f ? need + room * 0.8f : 0f, baseHw * vary * (0.35f + 0.65f * taper));
                    }
                    chans.Add(new LandChannel { points = cp, halfWidths = hw });
                    _sceneName = "a long lake";
                }
                else
                {
                    // lobes: a basin round every waypoint and one along every leg, together a lake that follows the course
                    for (int w = 0; w < _plan.points.Count; w++)
                    {
                        float r = 45f + _plan.lineHalf[w] + room * R(0.6f, 1.3f);
                        basins.Add(new LandBasin
                        {
                            x = Mathf.Round(_plan.points[w].x), z = Mathf.Round(_plan.points[w].y), radius = Mathf.Round(r),
                            stretch = R(1f, 1.6f), axisDeg = Mathf.Round(R(0f, 180f)), roughness = R(0.3f, 1f), warp = R(0f, 0.12f), seed = SubSeed(),
                        });
                    }
                    for (int k = 0; k < _plan.Legs; k++)
                    {
                        Vector2 a = _plan.points[k], b = _plan.points[k + 1];
                        float half = Mathf.Abs(_legRel[k]) < 55f ? Mathf.Clamp(0.3f * _plan.LegLength(k), 70f, 140f) : 45f;
                        float r = (half + room * R(0.5f, 1f)) * 1.25f;
                        float along = 0.5f * (b - a).magnitude + room;
                        basins.Add(new LandBasin
                        {
                            x = Mathf.Round(0.5f * (a.x + b.x)), z = Mathf.Round(0.5f * (a.y + b.y)), radius = Mathf.Round(r),
                            stretch = Mathf.Max(1f, along / r), axisDeg = Mathf.Round(Bearing(b - a)), roughness = R(0.2f, 0.7f), seed = SubSeed(),
                        });
                    }
                    // the start area
                    Vector2 sc = Vector2.zero;
                    foreach (Vector2 q in _map.startSlots) sc += q;
                    sc /= _map.startSlots.Length;
                    basins.Add(new LandBasin { x = Mathf.Round(sc.x), z = Mathf.Round(sc.y), radius = Mathf.Round(90f + room * 0.6f), stretch = 1.2f,
                        axisDeg = Mathf.Round(R(0f, 180f)), roughness = 0.5f, seed = SubSeed() });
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

            /// <summary>Land on one side of the course: a coastline with bays and headlands (it may wrap round the course), inlets.</summary>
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
                var pts = new List<Vector2>();
                var halves = new List<float>();
                CorridorSamples(pts, halves);
                const float spacing = 40f;
                const int count = 151;                 // +-3000 m along the coast
                var req = new float[count];
                for (int k = 0; k < count; k++) req[k] = float.MinValue;
                float tMin = float.MaxValue, tMax = float.MinValue, aMax = float.MinValue;
                for (int i = 0; i < pts.Count; i++)
                {
                    Vector2 q = pts[i] - o;
                    float a = Vector2.Dot(q, n) + halves[i], b = Vector2.Dot(q, t);
                    aMax = Mathf.Max(aMax, a);
                    tMin = Mathf.Min(tMin, b - halves[i]); tMax = Mathf.Max(tMax, b + halves[i]);
                    int k0 = Mathf.Max(0, Mathf.FloorToInt((b - halves[i] - 80f) / spacing + 0.5f * (count - 1)));
                    int k1 = Mathf.Min(count - 1, Mathf.CeilToInt((b + halves[i] + 80f) / spacing + 0.5f * (count - 1)));
                    for (int k = k0; k <= k1; k++) req[k] = Mathf.Max(req[k], a);
                }
                float gapMin = R(25f, 60f) + l.shoreNoise;
                float room = LogR(20f, 280f);
                // the coast's own shape: long swings, shorter bays and points
                float a1 = R(0f, 350f), l1 = R(900f, 2500f), p1 = R(0f, 6.283f);
                float a2 = R(0f, 150f), l2 = R(250f, 700f), p2 = R(0f, 6.283f);
                bool bay = Chance(0.4f);
                float bayDepth = R(250f, 900f), bayHalf = 0.5f * (tMax - tMin) + R(60f, 300f), bayEdge = R(150f, 500f);
                float bayMid = 0.5f * (tMin + tMax);
                bool head = Chance(0.45f);
                float headAt = (Chance(0.5f) ? tMax + R(150f, 900f) : tMin - R(150f, 900f)), headW = R(80f, 300f), headLen = R(200f, 800f);
                var off = new float[count];
                for (int k = 0; k < count; k++)
                {
                    float b = (k - 0.5f * (count - 1)) * spacing;
                    float sh = aMax + room + a1 * Mathf.Sin(6.283f * b / l1 + p1) + a2 * Mathf.Sin(6.283f * b / l2 + p2);
                    if (bay) sh -= bayDepth * Smooth01((Mathf.Abs(b - bayMid) - bayHalf) / bayEdge);
                    if (head) sh -= headLen * Mathf.Exp(-((b - headAt) / headW) * ((b - headAt) / headW));
                    off[k] = sh;
                }
                // never into the corridors: the need spread a little, then the shape, smoothed, then the need again
                var need = new float[count];
                for (int k = 0; k < count; k++)
                {
                    float m = float.MinValue;
                    for (int j = Mathf.Max(0, k - 4); j <= Mathf.Min(count - 1, k + 4); j++) m = Mathf.Max(m, req[j]);
                    need[k] = m == float.MinValue ? float.MinValue : m + gapMin;
                }
                for (int k = 0; k < count; k++) if (need[k] > off[k]) off[k] = need[k];
                for (int pass = 0; pass < 3; pass++)
                {
                    var sm = new float[count];
                    for (int k = 0; k < count; k++)
                        sm[k] = 0.25f * off[Mathf.Max(0, k - 1)] + 0.5f * off[k] + 0.25f * off[Mathf.Min(count - 1, k + 1)];
                    off = sm;
                }
                for (int k = 0; k < count; k++)
                {
                    if (need[k] > off[k]) off[k] = need[k];
                    off[k] = Mathf.Round(off[k]);
                }
                l.seas = new[] { new LandSea { origin = o, landDeg = landDeg, spacing = spacing, offsets = off } };

                // inlets: narrow bays into the land (fjords on a rocky coast)
                var basins = new List<LandBasin>();
                int inlets = RInt(0, l.kind == IslandKind.Rocky ? 4 : 2);
                for (int i = 0; i < inlets; i++)
                {
                    float b = R(-1800f, 1800f);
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
            /// clusters of stacks and skerries in the water just off the shore, clear of the course.
            /// </summary>
            void PlaceShoreRocks()
            {
                LandSpec l = _map.land;
                if (l == null || _landField == null) return;
                int clusters = l.kind == IslandKind.Rocky ? RInt(4, 9) : l.kind == IslandKind.Mixed ? RInt(2, 5)
                             : l.kind == IslandKind.Green ? RInt(0, 2) : 0;
                if (clusters == 0) return;
                Rect course = PointBounds(_plan.points);
                Rect area = Rect.MinMaxRect(course.xMin - 900f, course.yMin - 900f, course.xMax + 900f, course.yMax + 900f);
                int placed = 0;
                for (int t = 0; t < 4000 && placed < clusters; t++)
                {
                    Vector2 p = new Vector2(R(area.xMin, area.xMax), R(area.yMin, area.yMax));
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
            int _rMid;            // the index of the middle (the course's start is near it)
            readonly List<LandBasin> _riverBasins = new List<LandBasin>();
            float _riverFlow;     // m/s, > 0 down the centre line's point order

            Vector2 RNormal(int i) { return new Vector2(-_rt[i].y, _rt[i].x); }   // to the left of the flow

            /// <summary>
            /// A river (narrow to wide, straight to meandering: a sine-generated curve with a slow wobble) and a course
            /// along it, then its land. The wind follows the template (along the river, across it, or any).
            /// </summary>
            bool LayRiver()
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
                _rp[half] = Vector2.zero;
                for (int i = half + 1; i < n; i++) _rp[i] = _rp[i - 1] + Dir(heading((i - half - 0.5f) * _rds)) * _rds;
                for (int i = half - 1; i >= 0; i--) _rp[i] = _rp[i + 1] - Dir(heading((i - half + 0.5f) * _rds)) * _rds;
                for (int i = 0; i < n; i++) _rhw[i] = hw0 * (0.8f + 0.4f * Noise1((i - half) * _rds / 700f + 13f, ns + 1));
                _sceneName = omega < 0.16f ? "a straight river" : omega < 0.55f ? "a winding river" : "a meandering river";

                // ---- the course along it
                int dirS = Chance(0.5f) ? 1 : -1;
                int i0 = half + RInt(-8, 8);
                float k = _p.size;
                var wps = new List<int>();          // centre-line index of each waypoint
                var lat = new List<float>();        // m to the left of the flow
                wps.Add(i0); lat.Add(0f);
                Func<int, float> avail = i => Mathf.Max(0f, _rhw[i] - 38f);
                int idx = i0;
                if (_template == CourseTemplate.WindwardLeeward)
                {
                    int iw = Walk(idx, dirS, R(260f, 420f) * k);
                    _wind = Mathf.Round(Bearing(_rp[iw] - _rp[i0]) + R(-12f, 12f));
                    wps.Add(iw); lat.Add(R(-0.3f, 0.3f) * avail(iw));
                    // the run back down through the start line to a mark or gate below it, then on down to the finish
                    int il = Walk(i0, -dirS, R(80f, 150f) * k);
                    wps.Add(il); lat.Add(R(-0.3f, 0.3f) * avail(il));
                    int ifin = Walk(il, -dirS, R(100f, 170f) * k);
                    wps.Add(ifin); lat.Add(0f);
                    _courseName = "windward-leeward";
                }
                else if (_template == CourseTemplate.Slalom)
                {
                    _wind = Mathf.Round(Bearing(_rt[i0]) + Sign() * R(70f, 110f));
                    int m = RInt(3, 5);
                    float side = Sign();
                    for (int j = 0; j < m; j++)
                    {
                        idx = Walk(idx, dirS, R(130f, 230f) * k);
                        wps.Add(idx); lat.Add(side * R(0.3f, 0.6f) * avail(idx));
                        side = -side;
                    }
                    idx = Walk(idx, dirS, R(100f, 180f) * k);
                    wps.Add(idx); lat.Add(0f);
                    _courseName = "slalom";
                }
                else
                {
                    _wind = Mathf.Round(R(0f, 360f));
                    int m = RInt(2, 4);
                    bool back = Chance(0.5f);
                    int turn = back ? RInt(1, m - 1) : m;      // marks before it go one way, after it come back
                    int sgn = dirS;
                    for (int j = 0; j < m; j++)
                    {
                        if (j == turn) sgn = -sgn;
                        idx = Walk(idx, sgn, R(150f, 400f) * k);
                        wps.Add(idx); lat.Add(R(-0.45f, 0.45f) * avail(idx));
                    }
                    idx = Walk(idx, sgn, R(100f, 200f) * k);
                    wps.Add(idx); lat.Add(0f);
                    _courseName = back ? "up and back" : "along the river";
                }

                var pts = new List<Vector2>();
                for (int j = 0; j < wps.Count; j++) pts.Add(_rp[wps[j]] + RNormal(wps[j]) * lat[j]);
                var dirs = new List<Vector2>();
                var lens = new List<float>();
                var rels = new List<float>();
                for (int j = 0; j + 1 < pts.Count; j++)
                {
                    Vector2 d = pts[j + 1] - pts[j];
                    if (d.magnitude < 60f) return false;
                    dirs.Add(d.normalized);
                    lens.Add(d.magnitude);
                    rels.Add(Bearing(d) - _wind);
                }
                var caps = new float[pts.Count];
                for (int j = 0; j < pts.Count; j++) caps[j] = Mathf.Max(12f, _rhw[wps[j]] - Mathf.Abs(lat[j]) - 28f);
                float slotScale = Mathf.Clamp((_rhw[i0] - 24f) / 28f, 0.5f, 1f);
                if (!BuildCourse(pts[0], dirs, lens, rels, caps, slotScale, 25f)) return false;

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
                float flow = R(0.3f, 1.2f) * Mathf.Clamp(110f / hw0, 0.7f, 1.2f);
                flow = Mathf.Min(flow, 0.15f * _p.minWind) * _p.current;
                _riverFlow = Mathf.Round((R(0f, 1f) < 0.5f ? flow : -flow) * 100f) * 0.01f;
                _map.land = l;
                SetRiverChannel();
                return true;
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

            /// <summary>Distance from a point to the course (legs, lines, start slots).</summary>
            float CourseDistance(Vector2 c)
            {
                float best = MarkClearanceRaw(c);
                for (int l = 0; l < _plan.Legs; l++) best = Mathf.Min(best, SegDist(c, _plan.points[l], _plan.points[l + 1]));
                return best;
            }

            float MarkClearanceRaw(Vector2 c)
            {
                float best = float.MaxValue;
                for (int w = 0; w < _plan.points.Count; w++)
                {
                    Vector2 p = _plan.points[w];
                    float half = _plan.lineHalf[w];
                    Vector2 ax = _plan.lineAxis[w];
                    best = Mathf.Min(best, half > 0f ? SegDist(c, p - ax * half, p + ax * half) : (c - p).magnitude);
                }
                foreach (Vector2 s in _map.startSlots) best = Mathf.Min(best, (c - s).magnitude);
                return best;
            }

            /// <summary>How much a centre-line point's heading turns over +-m metres (deg).</summary>
            float Bend(int i, float m)
            {
                int a = Walk(i, -1, m), b = Walk(i, 1, m);
                return Mathf.Abs(Mathf.DeltaAngle(Bearing(_rt[a]), Bearing(_rt[b])));
            }

            /// <summary>
            /// What is in the river: islands in mid-stream (the river widens round them), islands in side arms, sandbars on
            /// the inside of bends, and groyne fields (rows of short rock jetties from a bank) on straight stretches.
            /// 'islands' sets how many; all of it keeps clear of the course.
            /// </summary>
            void PlaceRiverFeatures()
            {
                float density = _p.islands;
                if (density <= 0f) return;
                int n = _rp.Length;
                int span = (int)(0.8f * _rMid);

                // ---- groyne fields
                int fields = RInt(0, Mathf.RoundToInt(1f + 4f * density));
                for (int f = 0; f < fields; f++)
                {
                    int i = _rMid + RInt(-span, span);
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
                            Vector2 tip = bank + axis * len;
                            if (CourseDistance(tip) < 30f + width || CourseDistance(bank + axis * (0.5f * len)) < 30f + width) continue;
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
                int islands = RInt(Mathf.RoundToInt(density), Mathf.RoundToInt(1f + 5f * density));
                bool widened = false;
                for (int t = 0; t < islands * 6 && islands > 0; t++)
                {
                    int i = _rMid + RInt(-span, span);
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

            /// <summary>Adds pieces of one piece of scenery as they are (they were checked against the course already).</summary>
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

            bool TryAddIsland(IslandSpec s, float minGap, Role role = Role.Plain, bool inWater = true)
            {
                float blk = BlockRadius(s);
                Vector2 c = new Vector2(s.x, s.z);
                if (KeepClearance(c, blk) < 0f) return false;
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

            // ------------------------------------------------------------ varied islands (variety > 0)

            /// <summary>Log-uniform in [a, b]: as many small ones as big ones per factor of size.</summary>
            float LogR(float a, float b) { return a * Mathf.Pow(b / a, _rng.Next01()); }

            IslandSpec Blob(float r, Vector2 c)
            {
                r = Mathf.Max(3f, Mathf.Round(r));
                var s = new IslandSpec("Island", Mathf.Round(c.x), Mathf.Round(c.y), r, 0f, 1f, Mathf.Round(R(0f, 180f)), SubSeed());
                s.height = Mathf.Round(Mathf.Clamp(r * R(0.15f, 0.6f), 2f, 70f));
                s.shelfScale = R(0.2f, 0.7f);
                s.roughness = R(0.3f, 1f);
                s.warp = Chance(0.6f) ? R(0.1f, 0.8f) * _p.variety : 0f;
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
                float v = _p.variety;
                var parts = new List<IslandSpec>();
                whole = false;
                role = Role.Single;
                _pendingCrescent = null;
                _pendingArms = null;
                float k = _rng.Next01();
                if (k < 0.24f)                       // one island: a rock to a big one, round to long, smooth to ragged
                {
                    IslandSpec s = Blob(LogR(5f, 170f), c);
                    s.stretch = Chance(0.3f) ? R(1f, 1.5f) : R(1.5f, 1f + 5f * v);
                    s.roughness = R(0.3f, 1f + 2f * v);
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
                    core.roughness = R(0.8f, 1f + 2f * v);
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

            /// <summary>A mainland coast beyond the course on one side: big overlapping pieces, bays between.</summary>
            void PlaceCoast(Vector2 centre, float extent)
            {
                float a = R(0f, 360f);
                Vector2 n = Dir(a), t = Dir(a + 90f);
                float off = extent + R(60f, 220f), span = R(700f, 1400f);
                int k = RInt(5, 9);
                var parts = new List<IslandSpec>();
                for (int i = 0; i < k; i++)
                {
                    float r = R(110f, 240f);
                    Vector2 c = centre + n * (off + r * R(0.6f, 1.1f)) + t * (-0.5f * span + span * i / (k - 1));
                    IslandSpec b = Blob(r, c);
                    b.roughness = R(1f, 1f + 2f * _p.variety);
                    b.height = Mathf.Round(R(20f, 60f));
                    b.trees = true;
                    parts.Add(b);
                }
                TryAddGroup(parts, 40f, false, Role.Coast);
            }

            /// <summary>Adds the pieces that keep clear of the course and of other islands (all or none when whole).</summary>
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
                        if (KeepClearance(new Vector2(m.x, m.y), m.z) < 0f) { ok = false; break; }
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

            void PlaceIslands()
            {
                if (_setting == MapSetting.Open) _map.seabedDepth = Mathf.Round(R(18f, 30f));
                float density = _p.islands;
                if (_setting == MapSetting.River) density = 0f;      // a river's islands come with the river (PlaceRiverFeatures)
                Rect course = PointBounds(_plan.points);
                Vector2 centre = course.center;
                float extent = 0.5f * Mathf.Max(course.width, course.height);

                if (density > 0f)
                {
                    // channels: an island either side of a reach or run, a narrow gap to sail through
                    for (int l = 0; l < _plan.Legs; l++)
                    {
                        if (Mathf.Abs(_legRel[l]) < 55f || _plan.LegLength(l) < 150f || !Chance(0.45f * density)) continue;
                        Vector2 a = _plan.points[l], b = _plan.points[l + 1];
                        Vector2 m = Vector2.Lerp(a, b, R(0.35f, 0.65f));
                        Vector2 side = RightOf((b - a).normalized);
                        for (int s = -1; s <= 1; s += 2)
                        {
                            IslandSpec isl = RandomIsland(14f, 30f);
                            isl.stretch = 1f;
                            float off = 45f + BlockRadius(isl) + R(2f, 12f);
                            Vector2 c = m + side * (s * off);
                            isl.x = Mathf.Round(c.x);
                            isl.z = Mathf.Round(c.y);
                            TryAddIsland(isl, 10f, Role.LegChannel);
                        }
                    }

                    // the island group round the course
                    Rect area = Rect.MinMaxRect(course.xMin - 220f, course.yMin - 220f, course.xMax + 220f, course.yMax + 220f);
                    int target = Mathf.Clamp(Mathf.RoundToInt(density * area.width * area.height / 70000f), 1, 16);
                    int placed = 0;
                    if (_p.variety > 0f)
                    {
                        if (_setting == MapSetting.Open && Chance(0.5f * _p.variety)) PlaceCoast(centre, extent);
                        for (int t = 0; t < target * 40 && placed < target; t++)
                        {
                            Vector2 c = new Vector2(R(area.xMin, area.xMax), R(area.yMin, area.yMax));
                            bool whole;
                            Role role;
                            List<IslandSpec> parts = Feature(c, out whole, out role);
                            if (TryAddGroup(parts, Mathf.Lerp(35f, 12f, _p.variety), whole, role)) placed++;
                        }
                        target = 0;                                     // the plain islands below: none
                    }
                    for (int t = 0; t < target * 40 && placed < target; t++)
                    {
                        IslandSpec isl = RandomIsland(12f, Mathf.Lerp(50f, 110f, R(0f, 1f)));
                        isl.x = Mathf.Round(R(area.xMin, area.xMax));
                        isl.z = Mathf.Round(R(area.yMin, area.yMax));
                        if (TryAddIsland(isl, 35f)) placed++;
                    }
                }

                // the frame: big land round the outside, landmarks on the horizon (open water and offshore of a coast)
                if ((_setting == MapSetting.Open || _setting == MapSetting.Coast) && (density > 0f ? Chance(0.8f) : Chance(0.4f)))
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
                        float dist = extent + 150f + BlockRadius(isl) + R(0f, 200f);
                        Vector2 c = centre + Dir(a) * dist;
                        isl.x = Mathf.Round(c.x);
                        isl.z = Mathf.Round(c.y);
                        TryAddIsland(isl, 60f, Role.Frame);
                    }
                }
                float maxH = 10f;
                foreach (IslandSpec s in _islands) maxH = Mathf.Max(maxH, s.height);
                _map.maxIslandHeight = maxH;
            }

            // ------------------------------------------------------------ looks (looks > 0)

            /// <summary>What a piece of scenery is, so its islands get a look that suits it.</summary>
            internal enum Role { Plain, Single, Rocks, Chain, Crescent, Peninsula, Channel, LegChannel, Coast, Frame, Groyne, Sandbar, ShoreRock }

            /// <summary>
            /// The islands' looks (IslandKind, colours, and the heights that go with them), from a stream of their own: the
            /// draws that place the course and the islands are untouched, so the layout is the one looks 0 gives. One kind
            /// and one palette per piece of scenery (the overlapping pieces of a chain are one island); a share 'looks' of
            /// the pieces get one, the rest stay classic. Landforms only shrink (lower shelves, coves cut inwards), so every
            /// island stays inside the room it was placed in; the course is checked on the result as always.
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
                    bool on = look.Next01() < _p.looks && !own;
                    IslandKind kind = GroupKind(role, meanR, look.Next01());
                    if (_map.land != null && !own)
                    {
                        // with land round the water the islands are of the same rock and soil: mostly the land's own look
                        on = true;
                        if (look.Next01() < 0.7f) kind = _map.land.kind == IslandKind.Classic ? IslandKind.Green : _map.land.kind;
                    }
                    int lookSeed = (int)(look.NextU() & 0x7FFFFFFFu) | 1;
                    for (int m = i; m < j; m++)
                    {
                        float a = look.Next01(), b = look.Next01();
                        if (!on) continue;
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
                        // At least 4 m across the waterline, so the rock always covers a land-grid
                        // cell (the course is checked on the result as always).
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

            // ------------------------------------------------------------ hazards

            const float HazardMarkGap = 40f;   // m from a mark or line to any solid hazard

            float MarkClearance(Vector2 c)
            {
                float best = float.MaxValue;
                for (int w = 0; w < _plan.points.Count; w++)
                {
                    Vector2 p = _plan.points[w];
                    float half = _plan.lineHalf[w];
                    Vector2 ax = _plan.lineAxis[w];
                    best = Mathf.Min(best, half > 0f ? SegDist(c, p - ax * half, p + ax * half) : (c - p).magnitude);
                }
                foreach (Vector2 s in _map.startSlots) best = Mathf.Min(best, (c - s).magnitude);
                return best;
            }

            bool DeepRing(Vector2 c, float r, float depth)
            {
                if (_field.Depth(c.x, c.y) < depth) return false;
                for (int s = 0; s < 12; s++)
                {
                    Vector2 q = c + r * Dir(s * 30f);
                    if (_field.Depth(q.x, q.y) < depth) return false;
                }
                return true;
            }

            Vector2 OnLeg(int l, float t) { return Vector2.Lerp(_plan.points[l], _plan.points[l + 1], t); }
            Vector2 LegSide(int l) { return RightOf(_plan.LegDir(l)); }

            /// <summary>Stamps a solid hazard and keeps it only if every leg can still be sailed.</summary>
            bool TrySolid(Action<Grid> stamp)
            {
                bool[] before = _grid.Snapshot();
                stamp(_grid);
                if (CheckCourse(_grid, _field, _plan, _map.startSlots) == null) return true;
                _grid.Restore(before);
                return false;
            }

            void PlaceHazards()
            {
                float h = _p.hazards;
                var barrels = new List<BarrelFieldSpec>();
                var rocks = new List<RockClusterSpec>();
                var pools = new List<WhirlpoolSpec>();
                var whales = new List<WhaleSpec>();
                var boosts = new List<BoostPickupSpec>();
                var patches = new List<WindPatchSpec>();
                var npcs = new List<NpcRouteSpec>();
                int maxPools = _setting == MapSetting.Lake ? 0 : h > 0.7f ? 2 : 1;
                bool whalesHere = _setting == MapSetting.Open || _setting == MapSetting.Coast;

                for (int l = 0; l < _plan.Legs; l++)
                {
                    float len = _plan.LegLength(l);
                    bool beat = Mathf.Abs(_legRel[l]) < 55f;
                    Vector2 dir = _plan.LegDir(l), side = LegSide(l);

                    // a barrel field across the line (reaches and runs)
                    if (!beat && len > 140f && barrels.Count < 2 && Chance(0.4f * h))
                    {
                        var f = new BarrelFieldSpec
                        {
                            center = OnLeg(l, R(0.35f, 0.65f)) + side * R(-10f, 10f),
                            axisDeg = Mathf.Round(Bearing(dir)),
                            across = Mathf.Round(R(40f, 75f)),
                            depth = Mathf.Round(R(18f, 30f)),
                            spacing = R(8f, 10f),
                            fill = R(0.75f, 0.9f),
                            seed = SubSeed(),
                        };
                        float reach = 0.5f * Mathf.Sqrt(f.across * f.across + f.depth * f.depth);
                        if (MarkClearance(f.center) > HazardMarkGap + reach && DeepRing(f.center, reach, 6f)
                            && TrySolid(g => StampBarrels(g, f)))
                            barrels.Add(f);
                    }

                    // rock spires on or near the line
                    if (rocks.Count < 3 && Chance(0.35f * h))
                    {
                        var r = new RockClusterSpec
                        {
                            center = OnLeg(l, R(0.3f, 0.7f)) + side * R(-14f, 14f),
                            radius = R(6f, 10f),
                            count = RInt(4, 8),
                            minHeight = 4f,
                            maxHeight = R(8f, 13f),
                            seed = SubSeed(),
                        };
                        if (MarkClearance(r.center) > HazardMarkGap + r.radius && DeepRing(r.center, r.radius * 1.25f, 6f)
                            && TrySolid(g => StampRocks(g, r)))
                            rocks.Add(r);
                    }

                    // a whirlpool beside the line
                    if (pools.Count < maxPools && len > 150f && Chance(0.25f * h))
                    {
                        float rad = R(15f, 24f);
                        var w = new WhirlpoolSpec
                        {
                            center = OnLeg(l, R(0.35f, 0.65f)) + side * (Sign() * (rad + R(12f, 28f))),
                            radius = rad,
                            maxCurrent = R(4f, 7f),
                            clockwise = Chance(0.5f),
                        };
                        if (MarkClearance(w.center) > HazardMarkGap + 20f + rad && DeepRing(w.center, rad + 4f, 8f)
                            && TrySolid(g => StampWhirlpool(g, w)))
                            pools.Add(w);
                    }

                    // whales circling on the line
                    int nWhales = Chance(0.5f * h) ? (Chance(0.4f * h) ? 2 : 1) : 0;
                    if (!whalesHere) nWhales = 0;
                    for (int i = 0; i < nWhales && whales.Count < 6; i++)
                    {
                        var wh = new WhaleSpec
                        {
                            center = OnLeg(l, R(0.2f, 0.8f)) + side * R(-8f, 8f),
                            loopRadius = R(5f, 15f),
                            speed = R(2f, 3f),
                            cycle = R(9f, 12f),
                            timeOffset = R(0f, 10f),
                            clockwise = Chance(0.5f),
                        };
                        if (MarkClearance(wh.center) > 35f + wh.loopRadius && DeepRing(wh.center, wh.loopRadius + 5f, 8f))
                            whales.Add(wh);
                    }

                    // a speed power-up a short detour off the line
                    if (boosts.Count < 6 && Chance(0.55f * h))
                    {
                        Vector2 c = OnLeg(l, R(0.25f, 0.75f)) + side * (Sign() * R(15f, 20f));
                        if (MarkClearance(c) > 20f && !_grid.Blocked(c) && DeepRing(c, 6f, 5f))
                            boosts.Add(new BoostPickupSpec { position = c });
                    }

                    // gusts and calms
                    if (patches.Count < 8 && Chance(0.6f * h))
                    {
                        bool gust = Chance(0.5f);
                        patches.Add(new WindPatchSpec
                        {
                            center = OnLeg(l, R(0.2f, 0.8f)) + side * R(-20f, 20f),
                            radius = R(13f, 20f),
                            factor = gust ? R(1.25f, 1.4f) : R(0.45f, 0.6f),
                        });
                    }

                    // motor traffic crossing the leg
                    if (npcs.Count < 4 && len > 120f && Chance(0.35f * h))
                    {
                        NpcRouteSpec n = RandomNpc();
                        Vector2 cross = OnLeg(l, R(0.3f, 0.7f));
                        Vector2 u = Dir(Bearing(dir) + Sign() * R(60f, 120f));
                        float half = R(50f, 90f);
                        n.a = cross - u * half;
                        n.b = cross + u * half;
                        n.startOffset = R(0f, 4f * half);
                        if (RouteClear(n)) npcs.Add(n);
                    }
                }

                // calms in the lee of islands near the course
                for (int i = 0; i < _islands.Count && patches.Count < 8; i++)
                {
                    if (!Chance(0.4f * h)) continue;
                    IslandSpec s = _islands[i];
                    Vector2 c = new Vector2(s.x, s.z) - Dir(_wind) * (_islandBlock[i] + 15f);
                    if (KeepClearance(c, 0f) > 40f) continue;   // too far from the course to matter
                    patches.Add(new WindPatchSpec { center = c, radius = Mathf.Clamp(0.6f * s.radius, 12f, 30f), factor = R(0.45f, 0.6f) });
                }

                _map.barrelFields = barrels.ToArray();
                _map.rockClusters = rocks.ToArray();
                _map.whirlpools = pools.ToArray();
                _map.whales = whales.ToArray();
                _map.boostPickups = boosts.ToArray();
                _map.windPatches = patches.ToArray();
                _map.npcRoutes = npcs.ToArray();
            }

            NpcRouteSpec RandomNpc()
            {
                switch (RInt(0, 4))
                {
                    case 0: return new NpcRouteSpec { name = "Motorboat", turnRadius = 14f, speed = R(5f, 7f) };
                    case 1: return new NpcRouteSpec { name = "Fishing boat", turnRadius = 14f, speed = R(5f, 7f),
                                                      hull = new Color(0.12f, 0.3f, 0.6f), stripe = new Color(0.95f, 0.95f, 0.95f) };
                    case 2: return new NpcRouteSpec { name = "Jet ski", turnRadius = 8f, speed = R(8f, 10f), scale = 0.5f,
                                                      hull = new Color(1f, 0.8f, 0.1f), stripe = new Color(0.1f, 0.1f, 0.1f) };
                    case 3: return new NpcRouteSpec { name = "Patrol boat", turnRadius = 8f, speed = R(4f, 5.5f), scale = 1.2f,
                                                      hull = new Color(0.25f, 0.27f, 0.3f), stripe = new Color(1f, 0.5f, 0.1f) };
                    default: return new NpcRouteSpec { name = "Ferry", turnRadius = 18f, speed = R(3f, 4f), scale = 2f,
                                                       hull = new Color(0.95f, 0.95f, 0.95f), stripe = new Color(0.1f, 0.45f, 0.3f) };
                }
            }

            /// <summary>The whole loop (both sides and the U-turns) in deep water and clear of the marks.</summary>
            bool RouteClear(NpcRouteSpec n)
            {
                Vector2 side = RightOf((n.b - n.a).normalized) * n.turnRadius;
                for (int s = 0; s <= 10; s++)
                {
                    Vector2 m = Vector2.Lerp(n.a - (n.b - n.a).normalized * n.turnRadius, n.b + (n.b - n.a).normalized * n.turnRadius, s / 10f);
                    for (int k = -1; k <= 1; k++)
                    {
                        Vector2 q = m + side * k;
                        if (_field.Depth(q.x, q.y) < 4f + n.scale) return false;
                        if (MarkClearance(q) < 25f) return false;
                    }
                }
                return true;
            }

            // ------------------------------------------------------------ the rest

            void Finish()
            {
                _map.designWindDeg = _wind;
                _map.windSpeed = Mathf.Round(R(_p.minWind, _p.maxWind) * 2f) * 0.5f;
                _map.tuning = _p.arcade ? BoatTuning.Arcade() : null;
                _map.countdownSeconds = 10f;
                _map.fogStart = Mathf.Round(R(250f, 400f));
                _map.fogEnd = Mathf.Round(R(1300f, 2500f));
                _map.setting = MapGenParams.SettingName(_setting);
                float total = 0f;
                for (int l = 0; l < _plan.Legs; l++) total += _plan.LegLength(l);
                _map.name = _setting == MapSetting.Open ? "Generated " + _seed : "Generated " + MapGenParams.SettingName(_setting) + " " + _seed;
                _map.description = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0}{1}, {2} legs, {3:0.0} km, wind {4:0.#} m/s from the {5}. {6}",
                    _courseName, _sceneName != null ? " on " + _sceneName : "", _plan.Legs, total / 1000f, _map.windSpeed, Compass(_wind), Instruction(_map));
            }
        }
    }
}
