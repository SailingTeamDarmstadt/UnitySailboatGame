using System.Collections.Generic;
using UnityEngine;

namespace SailSim
{
    /// <summary>
    /// Route planning round the static hazards of a race (islands and shallows, whirlpools, rock
    /// spires, barrels, marks) for the <see cref="CourseAutopilot"/>: a grid over the course built once
    /// per race, and A* from the boat to its target on it. Moving hazards (whales, motorboats, boats)
    /// are left to the autopilot's short-range planner. Deterministic.
    /// </summary>
    public class CourseRouter
    {
        public const float Cell = 4f;           // m
        const float Margin = 160f;              // m of water round the course bounds
        readonly float _shallow;                // m, shallower than this is blocked (see CourseAutopilot.ShallowDepth)
        const int MaxExpand = 40000;

        readonly Vector2 _origin;
        readonly int _w, _h;
        readonly bool[] _blocked;
        readonly float[] _extra;                // extra cost per m near a hazard (keeps routes off the edges)

        // A* scratch
        readonly float[] _g;
        readonly int[] _from;
        readonly int[] _stamp;
        int _search;
        readonly List<int> _path = new List<int>();

        static CourseRouter s_cached;
        static RaceManager s_cachedFor;
        static RaceMapDefinition s_cachedMap;

        /// <summary>The router for the race's current map (built on first use).</summary>
        public static CourseRouter For(RaceManager race)
        {
            if (race == null || race.Map == null) return null;
            float shallow = CourseAutopilot.ShallowDepth();
            if (s_cached == null || s_cachedFor != race || s_cachedMap != race.Map || Mathf.Abs(s_cached._shallow - shallow) > 0.25f)
            {
                s_cached = new CourseRouter(race, IslandManager.Instance, shallow);
                s_cachedFor = race;
                s_cachedMap = race.Map;
            }
            return s_cached;
        }

        CourseRouter(RaceManager race, IslandManager islands, float shallow)
        {
            _shallow = shallow;
            Rect b = race.CourseBounds();
            _origin = new Vector2(b.xMin - Margin, b.yMin - Margin);
            _w = Mathf.CeilToInt((b.width + 2f * Margin) / Cell);
            _h = Mathf.CeilToInt((b.height + 2f * Margin) / Cell);
            int n = _w * _h;
            _blocked = new bool[n];
            _extra = new float[n];
            _g = new float[n];
            _from = new int[n];
            _stamp = new int[n];

            // (centre, blocked radius, soft band beyond it)
            var circles = new List<Vector4>();
            foreach (Whirlpool w in race.Whirlpools) if (w != null) circles.Add(new Vector4(w.center.x, w.center.y, w.radius + 3f, 8f));
            foreach (Vector3 r in race.Rocks) circles.Add(new Vector4(r.x, r.y, r.z + 4f, 4f));
            foreach (FloatingBarrel bl in race.Barrels) if (bl != null) circles.Add(new Vector4(bl.anchor.x, bl.anchor.y, bl.driftRadius + BarrelMesh.Radius + 3.5f, 3f));   // overlapping: a field is one block
            foreach (FloatingMark m in race.Marks)
                if (m != null) circles.Add(new Vector4(m.anchor.x, m.anchor.y, m.kind == MarkKind.CommitteeBoat ? 8f : 4.5f, 3f));

            // piers, ships, bridge piers, fish pens, ...: their solid parts, each grown by a boat's half length
            var solid = new List<LandmarkPart>();
            if (race.Map.landmarks != null)
                foreach (LandmarkSpec s in race.Map.landmarks)
                    if (s != null)
                        foreach (LandmarkPart lp in s.parts)
                            if (lp.solid || lp.keepClear) solid.Add(new LandmarkPart(0, lp.Position, 0f, lp.heading, lp.length + 8f, lp.width + 8f, 0f, true, lp.round));

            for (int j = 0; j < _h; j++)
                for (int i = 0; i < _w; i++)
                {
                    int k = j * _w + i;
                    Vector2 p = CellCentre(i, j);
                    if (islands != null)
                    {
                        float depth = islands.GetWaterDepth(new Vector3(p.x, 0f, p.y));
                        if (depth < _shallow) { _blocked[k] = true; continue; }
                        if (depth < _shallow + 2f) _extra[k] += 0.5f;
                    }
                    foreach (LandmarkPart lp in solid)
                        if (LandmarkBuilder.Inside(lp, p.x, p.y)) { _blocked[k] = true; break; }
                    if (_blocked[k]) continue;
                    foreach (Vector4 c in circles)
                    {
                        float d = (p - new Vector2(c.x, c.y)).magnitude;
                        if (d < c.z) { _blocked[k] = true; break; }
                        if (d < c.z + c.w) _extra[k] += 0.5f * (1f - (d - c.z) / c.w);
                    }
                }
        }

        Vector2 CellCentre(int i, int j) { return _origin + new Vector2((i + 0.5f) * Cell, (j + 0.5f) * Cell); }

        bool ToCell(Vector2 p, out int i, out int j)
        {
            i = Mathf.FloorToInt((p.x - _origin.x) / Cell);
            j = Mathf.FloorToInt((p.y - _origin.y) / Cell);
            return i >= 0 && j >= 0 && i < _w && j < _h;
        }

        public bool Blocked(Vector2 p)
        {
            int i, j;
            return ToCell(p, out i, out j) && _blocked[j * _w + i];
        }

        /// <summary>Is the straight line from a to b clear of blocked cells (a's own blocked surroundings excepted)?</summary>
        public bool Clear(Vector2 a, Vector2 b)
        {
            float len = (b - a).magnitude;
            int steps = Mathf.CeilToInt(len / (Cell * 0.5f));
            bool leftStart = !Blocked(a);
            for (int s = 1; s <= steps; s++)
            {
                Vector2 p = Vector2.Lerp(a, b, s / (float)steps);
                bool bl = Blocked(p);
                if (!bl) leftStart = true;
                else if (leftStart) return false;   // a boat inside a hazard may sail out of it
            }
            return true;
        }

        /// <summary>
        /// Where to steer for now to reach 'target' round the static hazards: the farthest point of the
        /// A* route that can be reached in a straight line. The target itself when the line to it is
        /// clear or no route is found.
        /// </summary>
        public Vector2 Steer(Vector2 from, Vector2 target, float windFromDeg, float upwindAngle)
        {
            if (Clear(from, target)) return target;
            SetPolar(windFromDeg, upwindAngle);
            if (!FindPath(from, target)) return target;
            // _path runs goal -> start; take the farthest node visible from the boat
            for (int n = 0; n < _path.Count; n++)
            {
                Vector2 p = n == 0 ? target : CellCentre(_path[n] % _w, _path[n] / _w);
                if (Clear(from, p)) return p;
            }
            int last = _path[_path.Count - 1];
            return CellCentre(last % _w, last / _w);
        }

        // Time per metre (relative) for each of the 8 grid steps in this wind: upwind of the closest
        // angle the boat beats (about twice the distance through the water, slower), a close reach a
        // little slower, a dead run a little slower than a reach.
        // 16 step directions: the 8 neighbours and the 8 knight's moves between them (26.6 and 63.4 deg),
        // so a route at 60 deg to the wind is not costed as a beat because the grid only has 45 deg
        static readonly int[] StepI = { 1, 1, 0, -1, -1, -1, 0, 1, 2, 1, -1, -2, -2, -1, 1, 2 };
        static readonly int[] StepJ = { 0, 1, 1, 1, 0, -1, -1, -1, 1, 2, 2, 1, -1, -2, -2, -1 };
        static readonly float[] StepLen = new float[16];
        readonly float[] _polar = new float[16];

        static CourseRouter()
        {
            for (int d = 0; d < 16; d++) StepLen[d] = new Vector2(StepI[d], StepJ[d]).magnitude * Cell;
        }

        void SetPolar(float windFromDeg, float upwindAngle)
        {
            for (int d = 0; d < 16; d++)
            {
                float hdg = Mathf.Atan2(StepI[d], StepJ[d]) * Mathf.Rad2Deg;
                float twa = Mathf.Abs(Mathf.DeltaAngle(windFromDeg, hdg));
                float f;
                if (twa < upwindAngle) f = 2.2f;
                else if (twa < upwindAngle + 15f) f = 1.25f;
                else if (twa > 160f) f = 1.15f;
                else f = 1f;
                _polar[d] = f;
            }
        }

        bool FindPath(Vector2 from, Vector2 to)
        {
            int si, sj, gi, gj;
            if (!ToCell(from, out si, out sj) || !ToCell(to, out gi, out gj)) return false;
            int start = sj * _w + si;
            int goal = NearestOpen(gj * _w + gi);
            if (goal < 0) return false;
            _search++;
            var open = new SortedSet<(float, int)>();
            _g[start] = 0f; _from[start] = -1; _stamp[start] = _search;
            open.Add((Heuristic(start, goal), start));
            int expanded = 0;
            while (open.Count > 0 && expanded++ < MaxExpand)
            {
                var top = open.Min;
                open.Remove(top);
                int cur = top.Item2;
                if (cur == goal)
                {
                    _path.Clear();
                    for (int k = goal; k >= 0; k = _from[k]) _path.Add(k);
                    return true;
                }
                int ci = cur % _w, cj = cur / _w;
                for (int d = 0; d < 16; d++)
                {
                    int di = StepI[d], dj = StepJ[d];
                    int ni = ci + di, nj = cj + dj;
                    if (ni < 0 || nj < 0 || ni >= _w || nj >= _h) continue;
                    int nk = nj * _w + ni;
                    // leaving a blocked start area is allowed, entering a blocked cell is not
                    if (_blocked[nk] && !_blocked[cur]) continue;
                    if (d >= 8 && !_blocked[cur])
                    {
                        // a knight's move passes two cells on the way
                        int ai = ci + (Mathf.Abs(di) == 2 ? (int)Mathf.Sign(di) : 0), aj = cj + (Mathf.Abs(dj) == 2 ? (int)Mathf.Sign(dj) : 0);
                        int bi = ci + (int)Mathf.Sign(di), bj = cj + (int)Mathf.Sign(dj);
                        if (_blocked[aj * _w + ai] || _blocked[bj * _w + bi]) continue;
                    }
                    float step = StepLen[d] * (_polar[d] + _extra[nk]);
                    float g = _g[cur] + step;
                    if (_stamp[nk] == _search && g >= _g[nk]) continue;
                    if (_stamp[nk] == _search) open.Remove((_g[nk] + Heuristic(nk, goal), nk));
                    _stamp[nk] = _search;
                    _g[nk] = g;
                    _from[nk] = cur;
                    open.Add((g + Heuristic(nk, goal), nk));
                }
            }
            return false;
        }

        float Heuristic(int a, int b)
        {
            int ax = a % _w, ay = a / _w, bx = b % _w, by = b / _w;
            return new Vector2(ax - bx, ay - by).magnitude * Cell;
        }

        int NearestOpen(int k)
        {
            if (!_blocked[k]) return k;
            int ci = k % _w, cj = k / _w;
            for (int r = 1; r < 12; r++)
                for (int dj = -r; dj <= r; dj++)
                    for (int di = -r; di <= r; di++)
                    {
                        if (Mathf.Max(Mathf.Abs(di), Mathf.Abs(dj)) != r) continue;
                        int ni = ci + di, nj = cj + dj;
                        if (ni < 0 || nj < 0 || ni >= _w || nj >= _h) continue;
                        if (!_blocked[nj * _w + ni]) return nj * _w + ni;
                    }
            return -1;
        }
    }
}
