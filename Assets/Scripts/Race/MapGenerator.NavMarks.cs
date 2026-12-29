using System.Collections.Generic;
using UnityEngine;

namespace SailSim
{
    public static partial class MapGenerator
    {
        sealed partial class Builder
        {
            // ------------------------------------------------------------ navigation marks and other buoys

            /// <summary>
            /// Navigation marks and other buoys round the course, and the course marks' own look. Drawn from a stream of
            /// its own (the course, islands and hazards are those of navMarks 0); _p.navMarks scales how many:
            ///   course marks   racing inflatables of varied shapes and colours (all alike, or each its own), numbered at times
            ///   lateral marks  along the river (numbered upstream) and across narrows, IALA region A or B for the whole map
            ///   cardinals      on the side of a rock or small island towards the course; isolated danger marks on lone rocks
            ///   safe water     red and white in open water off the course
            ///   special marks  yellow: a line of them off a beach, single ones in open water
            ///   moorings       fields of balls in sheltered water near the shore
            ///   fishing floats strings of small floats with flags
            ///   channel poles  withies or painted poles along the edge of the shallows
            ///   spare marks    racing marks of a course mark's colour in another shape, so an instruction has to say which
            /// Every buoy keeps clear of the legs, the marks, lines and start, the hazards and the landmarks; the course is
            /// checked again with them all, and the ones nearest the legs go until it passes.
            /// </summary>
            void PlaceNavMarks()
            {
                var nav = new NavPlacer(this, new SmallRng(NavSeed()));
                nav.Run();
            }

            uint NavSeed() { return Mix(_seed, 0x4E41564D + 7919 * (int)_setting + 104729 * (int)_template) ^ (uint)(_attempt * 0x2545F491); }

            /// <summary>The map's IALA region, as PlaceNavMarks draws it (its stream's first draw), so all marks agree.</summary>
            bool NavRegionB() { return new SmallRng(NavSeed()).Next01() < 0.3f; }

            sealed class NavPlacer
            {
                readonly Builder _b;
                SmallRng _rng;
                readonly float _n;
                readonly List<MarkSpec> _added = new List<MarkSpec>();
                readonly List<float> _addedLeg = new List<float>();   // distance from the legs, for dropping the nearest
                readonly bool _regionB;
                int _id;

                // depth samples over the area round the course, and the distance to the shore
                const float Cell = 12f;
                Rect _area;
                int _w, _h;
                float[] _depth, _shore;

                public NavPlacer(Builder b, SmallRng rng)
                {
                    _b = b;
                    _rng = rng;
                    _n = Mathf.Clamp01(b._p.navMarks);
                    _regionB = _rng.Next01() < 0.3f;
                }

                float R(float a, float c) { return _rng.Range(a, c); }
                int RInt(int a, int c) { return Mathf.Min(c, a + (int)(_rng.Next01() * (c - a + 1))); }
                bool Chance(float p) { return _rng.Next01() < p; }
                T Pick<T>(T[] xs, float[] w)
                {
                    float sum = 0f;
                    foreach (float x in w) sum += x;
                    float u = _rng.Next01() * sum;
                    for (int i = 0; i < xs.Length; i++) { u -= w[i]; if (u < 0f) return xs[i]; }
                    return xs[xs.Length - 1];
                }

                public void Run()
                {
                    StyleCourse();
                    Sample();
                    MapSetting st = _b._setting;
                    if (st == MapSetting.River) RiverLaterals();
                    Narrows(st == MapSetting.River ? 0 : (Chance(0.7f * _n) ? (Chance(0.4f) ? 2 : 1) : 0));
                    Dangers();
                    if (Chance(0.55f * _n)) SafeWater();
                    if (st != MapSetting.Open && Chance(0.5f * _n)) SwimArea();
                    if (Chance(0.4f * _n)) SingleSpecial();
                    if (Chance((st == MapSetting.Open ? 0.35f : st == MapSetting.River ? 0.35f : 0.7f) * _n)) Moorings();
                    if (st != MapSetting.River && Chance(0.6f * _n)) FishingFloats();
                    if (st != MapSetting.Open && Chance(0.55f * _n)) ChannelPoles();
                    Spares();
                    Commit();
                }

                // -------------------------------------------------------- the course marks

                static readonly string[] RacingColours = { "yellow", "orange", "pink", "red", "green", "white", "blue" };
                static readonly float[] RacingColourW = { 0.3f, 0.25f, 0.13f, 0.1f, 0.09f, 0.08f, 0.05f };
                static readonly BuoyShape[] RacingShapes = { BuoyShape.Inflatable, BuoyShape.Cylinder, BuoyShape.Tetrahedron, BuoyShape.Sphere, BuoyShape.Cone };
                static readonly float[] RacingShapeW = { 0.22f, 0.32f, 0.26f, 0.12f, 0.08f };

                BuoyLook RacingLook(float scaleMin, float scaleMax)
                {
                    string c = Pick(RacingColours, RacingColourW);
                    var l = new BuoyLook { shape = Pick(RacingShapes, RacingShapeW), colors = new[] { c }, scale = Mathf.Round(R(scaleMin, scaleMax) * 20f) / 20f };
                    if (Chance(0.35f)) l.flag = c == "yellow" || c == "white" ? (Chance(0.5f) ? "red" : "blue") : (Chance(0.5f) ? "white" : "yellow");
                    return l;
                }

                void StyleCourse()
                {
                    if (!Chance(0.45f + 0.5f * _n)) return;   // sometimes the classic yellow and orange marks
                    RaceMapDefinition map = _b._map;
                    var round = new List<MarkSpec>();
                    var gates = new List<MarkSpec[]>();
                    var pins = new List<MarkSpec>();
                    foreach (CourseWaypoint wp in map.course)
                    {
                        MarkSpec a = map.FindMark(wp.markA);
                        MarkSpec c = wp.IsLine ? map.FindMark(wp.markB) : null;
                        if (wp.kind == WaypointKind.RoundPort || wp.kind == WaypointKind.RoundStarboard) { if (a != null && !round.Contains(a)) round.Add(a); }
                        else if (wp.kind == WaypointKind.Gate) gates.Add(new[] { a, c });
                        else
                        {
                            if (a != null && a.kind == MarkKind.StartPin && !pins.Contains(a)) pins.Add(a);
                            if (c != null && c.kind == MarkKind.StartPin && !pins.Contains(c)) pins.Add(c);
                        }
                    }
                    bool alike = Chance(0.55f);
                    BuoyLook common = RacingLook(1f, 1.4f);
                    bool numbered = Chance(0.3f);
                    for (int i = 0; i < round.Count; i++)
                    {
                        BuoyLook l = alike ? common.Clone() : RacingLook(1f, 1.4f);
                        if (numbered) l.number = (i + 1).ToString();
                        round[i].look = l;
                    }
                    BuoyLook gate = Chance(0.5f) && !alike ? common.Clone() : RacingLook(0.9f, 1.3f);
                    gate.number = null;
                    foreach (MarkSpec[] g in gates)
                        foreach (MarkSpec m in g) if (m != null) m.look = gate.Clone();
                    BuoyLook pin = new BuoyLook
                    {
                        shape = Pick(new[] { BuoyShape.Sphere, BuoyShape.Inflatable, BuoyShape.Cylinder, BuoyShape.Can }, new[] { 0.35f, 0.3f, 0.2f, 0.15f }),
                        colors = new[] { Pick(new[] { "orange", "yellow", "pink", "white", "red" }, new[] { 0.45f, 0.2f, 0.12f, 0.12f, 0.11f }) },
                        scale = Mathf.Round(R(0.8f, 1.05f) * 20f) / 20f,
                        flag = Chance(0.7f) ? Pick(new[] { "orange", "blue", "yellow", "red" }, new[] { 0.4f, 0.25f, 0.2f, 0.15f }) : null,
                    };
                    foreach (MarkSpec m in pins) m.look = pin.Clone();
                }

                // -------------------------------------------------------- the area, depths and shore distance

                void Sample()
                {
                    RaceMapDefinition map = _b._map;
                    float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
                    foreach (MarkSpec m in map.marks) { x0 = Mathf.Min(x0, m.x); x1 = Mathf.Max(x1, m.x); z0 = Mathf.Min(z0, m.z); z1 = Mathf.Max(z1, m.z); }
                    foreach (Vector2 s in map.startSlots) { x0 = Mathf.Min(x0, s.x); x1 = Mathf.Max(x1, s.x); z0 = Mathf.Min(z0, s.y); z1 = Mathf.Max(z1, s.y); }
                    const float m0 = 260f;
                    _area = Rect.MinMaxRect(x0 - m0, z0 - m0, x1 + m0, z1 + m0);
                    _w = Mathf.CeilToInt(_area.width / Cell);
                    _h = Mathf.CeilToInt(_area.height / Cell);
                    _depth = new float[_w * _h];
                    _shore = new float[_w * _h];
                    for (int j = 0; j < _h; j++)
                        for (int i = 0; i < _w; i++)
                        {
                            Vector2 p = CellPos(i, j);
                            float d = _b._field.Depth(p.x, p.y);
                            _depth[j * _w + i] = d;
                            _shore[j * _w + i] = d < 0.5f ? 0f : 1e6f;
                        }
                    // chamfer distance to the shore (cells shallower than 0.5 m)
                    const float D1 = Cell, D2 = Cell * 1.41421356f;
                    for (int j = 0; j < _h; j++)
                        for (int i = 0; i < _w; i++)
                        {
                            int k = j * _w + i;
                            float v = _shore[k];
                            if (i > 0) v = Mathf.Min(v, _shore[k - 1] + D1);
                            if (j > 0) v = Mathf.Min(v, _shore[k - _w] + D1);
                            if (i > 0 && j > 0) v = Mathf.Min(v, _shore[k - _w - 1] + D2);
                            if (i < _w - 1 && j > 0) v = Mathf.Min(v, _shore[k - _w + 1] + D2);
                            _shore[k] = v;
                        }
                    for (int j = _h - 1; j >= 0; j--)
                        for (int i = _w - 1; i >= 0; i--)
                        {
                            int k = j * _w + i;
                            float v = _shore[k];
                            if (i < _w - 1) v = Mathf.Min(v, _shore[k + 1] + D1);
                            if (j < _h - 1) v = Mathf.Min(v, _shore[k + _w] + D1);
                            if (i < _w - 1 && j < _h - 1) v = Mathf.Min(v, _shore[k + _w + 1] + D2);
                            if (i > 0 && j < _h - 1) v = Mathf.Min(v, _shore[k + _w - 1] + D2);
                            _shore[k] = v;
                        }
                }

                Vector2 CellPos(int i, int j) { return new Vector2(_area.xMin + (i + 0.5f) * Cell, _area.yMin + (j + 0.5f) * Cell); }

                bool ToCell(Vector2 p, out int i, out int j)
                {
                    i = Mathf.FloorToInt((p.x - _area.xMin) / Cell);
                    j = Mathf.FloorToInt((p.y - _area.yMin) / Cell);
                    return i >= 0 && j >= 0 && i < _w && j < _h;
                }

                float ShoreDist(Vector2 p)
                {
                    int i, j;
                    return ToCell(p, out i, out j) ? _shore[j * _w + i] : 0f;
                }

                float Depth(Vector2 p) { return _b._field.Depth(p.x, p.y); }

                /// <summary>Along the shore at p (unit), from the gradient of the shore distance; zero in open water.</summary>
                Vector2 ShoreTangent(Vector2 p)
                {
                    float gx = ShoreDist(p + new Vector2(Cell, 0f)) - ShoreDist(p - new Vector2(Cell, 0f));
                    float gz = ShoreDist(p + new Vector2(0f, Cell)) - ShoreDist(p - new Vector2(0f, Cell));
                    var g = new Vector2(gx, gz);
                    if (g.sqrMagnitude < 1e-4f) return Vector2.zero;
                    g.Normalize();
                    return new Vector2(-g.y, g.x);
                }

                /// <summary>How many of 8 directions meet the shore within reach (shelter).</summary>
                int Shelter(Vector2 p, float reach)
                {
                    int hits = 0;
                    for (int s = 0; s < 8; s++)
                    {
                        Vector2 d = Dir(s * 45f);
                        for (float t = Cell; t <= reach; t += Cell)
                        {
                            int i, j;
                            if (!ToCell(p + d * t, out i, out j)) break;
                            if (_depth[j * _w + i] < 0.5f) { hits++; break; }
                        }
                    }
                    return hits;
                }

                /// <summary>A random water cell whose depth and shore distance fall in the ranges (tries times), or false.</summary>
                bool RandomSpot(float dMin, float dMax, float sMin, float sMax, out Vector2 p, int tries = 80)
                {
                    for (int t = 0; t < tries; t++)
                    {
                        int i = RInt(0, _w - 1), j = RInt(0, _h - 1);
                        int k = j * _w + i;
                        if (_depth[k] < dMin || _depth[k] > dMax || _shore[k] < sMin || _shore[k] > sMax) continue;
                        p = CellPos(i, j) + new Vector2(R(-0.5f, 0.5f), R(-0.5f, 0.5f)) * Cell;
                        return true;
                    }
                    p = Vector2.zero;
                    return false;
                }

                // -------------------------------------------------------- keeping clear

                float LegDist(Vector2 p)
                {
                    CoursePlan plan = _b._plan;
                    float best = float.MaxValue;
                    for (int l = 0; l < plan.Legs; l++) best = Mathf.Min(best, SegDist(p, plan.points[l], plan.points[l + 1]));
                    return best;
                }

                /// <summary>Clear of the legs, the course marks, lines and start, every other buoy, the hazards and landmarks.</summary>
                bool Free(Vector2 p, float r, float minLeg, float minCourse = 30f)
                {
                    if (!_area.Contains(p)) return false;
                    if (LegDist(p) < minLeg || _b.MarkClearanceRaw(p) < minCourse) return false;
                    RaceMapDefinition map = _b._map;
                    foreach (MarkSpec m in map.marks)
                        if ((m.Position - p).magnitude < r + BuoyLook.MarkRadius(m) + 4f) return false;
                    foreach (MarkSpec m in _added)
                        if ((m.Position - p).magnitude < r + BuoyLook.MarkRadius(m) + 4f) return false;
                    foreach (RockClusterSpec rc in map.rockClusters) if ((rc.center - p).magnitude < rc.radius * 1.25f + r + 6f) return false;
                    foreach (BarrelFieldSpec f in map.barrelFields)
                        if ((f.center - p).magnitude < 0.5f * Mathf.Sqrt(f.across * f.across + f.depth * f.depth) + r + 10f) return false;
                    foreach (WhirlpoolSpec wp in map.whirlpools) if ((wp.center - p).magnitude < wp.radius + r + 12f) return false;
                    foreach (WhaleSpec wh in map.whales) if ((wh.center - p).magnitude < wh.loopRadius + r + 12f) return false;
                    foreach (NpcRouteSpec n in map.npcRoutes) if (SegDist(p, n.a, n.b) < r + 14f) return false;
                    foreach (BoostPickupSpec bp in map.boostPickups) if ((bp.position - p).magnitude < r + 8f) return false;
                    if (map.landmarks != null)
                        foreach (LandmarkSpec lm in map.landmarks)
                            if ((new Vector2(lm.x, lm.z) - p).magnitude < lm.radius + r + 5f) return false;
                    return true;
                }

                MarkSpec Add(MarkKind kind, Vector2 p, BuoyLook look, string label)
                {
                    var m = new MarkSpec("nav-" + (++_id), kind, Mathf.Round(p.x * 10f) * 0.1f, Mathf.Round(p.y * 10f) * 0.1f, label) { look = look };
                    _added.Add(m);
                    _addedLeg.Add(LegDist(p));
                    return m;
                }

                bool TryAdd(MarkKind kind, Vector2 p, BuoyLook look, string label, float minLeg, float dMin, float dMax = 1e6f, float minCourse = 30f)
                {
                    float d = Depth(p);
                    if (d < dMin || d > dMax) return false;
                    if (!Free(p, look.Radius, minLeg, minCourse)) return false;
                    Add(kind, p, look, label);
                    return true;
                }

                // -------------------------------------------------------- lateral marks

                int _redNo = 2, _greenNo = 1;

                BuoyLook LateralLook(bool port)
                {
                    BuoyShape shape = Chance(0.7f) ? (port ? BuoyShape.Can : BuoyShape.Cone)
                                    : Chance(0.6f) ? BuoyShape.Pillar : BuoyShape.Spar;
                    BuoyLook l = BuoyLook.Lateral(port, _regionB, shape);
                    l.region = _regionB ? "B" : "A";
                    l.scale = Mathf.Round(R(0.8f, 1.25f) * 20f) / 20f;
                    if (shape == BuoyShape.Can || shape == BuoyShape.Cone) l.topmark = Chance(0.4f) ? l.topmark : BuoyTopmark.None;
                    return l;
                }

                bool PlaceLateral(Vector2 p, bool port, bool numbered)
                {
                    BuoyLook l = LateralLook(port);
                    bool red = l.colors[0] == "red";
                    if (numbered) l.number = (red ? _redNo : _greenNo).ToString();
                    string side = port ? "Port hand" : "Starboard hand";
                    if (!TryAdd(port ? MarkKind.PortHand : MarkKind.StarboardHand, p, l, side + (numbered ? " " + l.number : ""), 9f, 3f, 1e6f, 28f)) return false;
                    if (numbered) { if (red) _redNo += 2; else _greenNo += 2; }
                    return true;
                }

                /// <summary>From c along d: the last point (4 m inside) before the water gets shallower than depth.</summary>
                bool Edge(Vector2 c, Vector2 d, float depth, float reach, out Vector2 p)
                {
                    p = c;
                    for (float t = 3f; t <= reach; t += 3f)
                    {
                        if (Depth(c + d * t) < depth)
                        {
                            if (t < 10f) return false;
                            p = c + d * (t - 4f);
                            return true;
                        }
                    }
                    return false;
                }

                void RiverLaterals()
                {
                    RaceMapDefinition map = _b._map;
                    if (map.land == null || map.land.channels == null || map.land.channels.Length == 0) return;
                    LandChannel ch = map.land.channels[0];
                    Vector2[] pts = ch.points;
                    if (pts.Length < 3) return;
                    // buoyage runs upstream (against the current); in still water one way or the other
                    bool upFirstToLast = ch.flow < 0f || (ch.flow == 0f && Chance(0.5f));
                    float spacing = Mathf.Lerp(330f, 170f, _n) * R(0.85f, 1.15f);
                    bool numbered = Chance(0.75f);
                    float stagger = Chance(0.5f) ? 0.5f : 0f;
                    // stations by arc length, walked in the buoyage direction
                    var line = new List<Vector2>(pts);
                    if (!upFirstToLast) line.Reverse();
                    float acc = R(0f, spacing), along = 0f;
                    int placed = 0, maxPlaced = Mathf.RoundToInt(Mathf.Lerp(4f, 22f, _n));
                    for (int i = 1; i < line.Count && placed < maxPlaced; i++)
                    {
                        Vector2 a = line[i - 1], b = line[i];
                        float len = (b - a).magnitude;
                        if (len < 1e-3f) continue;
                        Vector2 u = (b - a) / len;
                        while (acc <= along + len)
                        {
                            float t = (acc - along) / len;
                            Vector2 c = Vector2.Lerp(a, b, t);
                            if (_area.Contains(c) && _b.CourseDistance(c) < 220f)
                            {
                                Vector2 left = -RightOf(u);
                                // port side going upstream is the left bank; the starboard ones staggered by half a station
                                Vector2 e;
                                if (Chance(0.8f) && Edge(c, left, 5f, 200f, out e) && PlaceLateral(e, true, numbered)) placed++;
                                Vector2 c2 = stagger > 0f ? Vector2.Lerp(a, b, Mathf.Clamp01(t + stagger * Mathf.Min(1f, spacing / len))) : c;
                                if (Chance(0.8f) && Edge(c2, -left, 5f, 200f, out e) && PlaceLateral(e, false, numbered)) placed++;
                            }
                            acc += spacing;
                        }
                        along += len;
                    }
                }

                /// <summary>Pairs of lateral marks across narrow passages (between islands, into a bay).</summary>
                void Narrows(int pairs)
                {
                    for (int p = 0, tries = 0; p < pairs && tries < 160; tries++)
                    {
                        Vector2 c;
                        if (!RandomSpot(7f, 1e6f, 20f, 90f, out c, 20)) continue;
                        // the narrowest direction across, with open water along
                        float bestW = float.MaxValue; Vector2 bestD = Vector2.zero; float hitA = 0f, hitB = 0f;
                        for (int s = 0; s < 8; s++)
                        {
                            Vector2 d = Dir(s * 22.5f);
                            float ta = Reach(c, d, 120f), tb = Reach(c, -d, 120f);
                            if (ta >= 120f || tb >= 120f) continue;
                            if (ta + tb < bestW) { bestW = ta + tb; bestD = d; hitA = ta; hitB = tb; }
                        }
                        if (bestW < 40f || bestW > 190f) continue;
                        Vector2 along = RightOf(bestD);
                        if (Reach(c, along, 160f) < 160f || Reach(c, -along, 160f) < 160f) continue;
                        // buoyage enters from the open side: towards the course
                        Vector2 into = Vector2.Dot(along, _b._plan.points[0] - c) >= 0f ? along : -along;
                        Vector2 portSide = -RightOf(into);
                        bool aIsPort = Vector2.Dot(bestD, portSide) > 0f;
                        Vector2 ea = c + bestD * Mathf.Max(6f, hitA - 8f), eb = c - bestD * Mathf.Max(6f, hitB - 8f);
                        int before = _added.Count;
                        bool numbered = Chance(0.6f);
                        PlaceLateral(ea, aIsPort, numbered);
                        PlaceLateral(eb, !aIsPort, numbered);
                        if (_added.Count > before) p++;
                    }
                }

                /// <summary>How far from c along d before the water is shallower than 3 m (up to reach).</summary>
                float Reach(Vector2 c, Vector2 d, float reach)
                {
                    for (float t = 6f; t <= reach; t += 6f)
                    {
                        int i, j;
                        if (!ToCell(c + d * t, out i, out j)) return reach;
                        if (_depth[j * _w + i] < 3f) return t;
                    }
                    return reach;
                }

                // -------------------------------------------------------- dangers

                void Dangers()
                {
                    RaceMapDefinition map = _b._map;
                    var dangers = new List<Vector3>();   // x, z, extent
                    foreach (RockClusterSpec r in map.rockClusters) dangers.Add(new Vector3(r.center.x, r.center.y, r.radius * 1.25f));
                    for (int i = 0; i < _b._islands.Count; i++)
                    {
                        IslandSpec s = _b._islands[i];
                        Role role = _b._islandRole[i];
                        float ext = s.radius * Mathf.Max(1f, s.stretch);
                        if (role == Role.Groyne || role == Role.Sandbar) continue;
                        if (ext < 32f || role == Role.Rocks || role == Role.ShoreRock) dangers.Add(new Vector3(s.x, s.z, ext));
                    }
                    int cardinals = 0, maxCardinals = Mathf.RoundToInt(Mathf.Lerp(1f, 5f, _n)), isolated = 0;
                    // nearest the course first
                    dangers.Sort((a, c) => _b.CourseDistance(new Vector2(a.x, a.y)).CompareTo(_b.CourseDistance(new Vector2(c.x, c.y))));
                    foreach (Vector3 dz in dangers)
                    {
                        Vector2 c = new Vector2(dz.x, dz.y);
                        if (!_area.Contains(c) || _b.CourseDistance(c) > 260f) continue;
                        if (dz.z < 14f && isolated < 2 && Chance(0.35f * _n))
                        {
                            BuoyLook l = BuoyLook.Danger(Chance(0.6f) ? BuoyShape.Pillar : BuoyShape.Spar);
                            l.scale = Mathf.Round(R(0.85f, 1.15f) * 20f) / 20f;
                            Vector2 off = Dir(R(0f, 360f));
                            if (TryAdd(MarkKind.IsolatedDanger, c + off * (dz.z + R(3f, 6f)), l, "Isolated danger", 12f, 2f)) { isolated++; continue; }
                        }
                        if (cardinals >= maxCardinals || !Chance(0.7f * _n + 0.1f)) continue;
                        // on the side of the danger the course is on: safe water there
                        Vector2 toCourse = NearestCoursePoint(c) - c;
                        int q = Mathf.RoundToInt(Mathf.Repeat(Bearing(toCourse), 360f) / 90f) % 4;
                        if (PlaceCardinal(c, dz.z, q)) cardinals++;
                        if (cardinals < maxCardinals && Chance(0.25f) && PlaceCardinal(c, dz.z, (q + (Chance(0.5f) ? 1 : 3)) % 4)) cardinals++;
                    }
                }

                bool PlaceCardinal(Vector2 c, float ext, int quadrant)
                {
                    MarkKind k = quadrant == 0 ? MarkKind.CardinalNorth : quadrant == 1 ? MarkKind.CardinalEast : quadrant == 2 ? MarkKind.CardinalSouth : MarkKind.CardinalWest;
                    BuoyLook l = BuoyLook.Cardinal(k, Chance(0.65f) ? BuoyShape.Pillar : BuoyShape.Spar);
                    l.scale = Mathf.Round(R(0.85f, 1.2f) * 20f) / 20f;
                    string label = (quadrant == 0 ? "North" : quadrant == 1 ? "East" : quadrant == 2 ? "South" : "West") + " cardinal";
                    for (int t = 0; t < 6; t++)
                    {
                        Vector2 p = c + Dir(quadrant * 90f + R(-25f, 25f)) * (ext + R(10f, 30f));
                        if (TryAdd(k, p, l, label, 12f, 4f)) return true;
                    }
                    return false;
                }

                Vector2 NearestCoursePoint(Vector2 p)
                {
                    CoursePlan plan = _b._plan;
                    Vector2 best = plan.points[0];
                    float bd = float.MaxValue;
                    for (int l = 0; l < plan.Legs; l++)
                    {
                        Vector2 a = plan.points[l], b = plan.points[l + 1], ab = b - a;
                        float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
                        Vector2 q = a + t * ab;
                        float d = (q - p).sqrMagnitude;
                        if (d < bd) { bd = d; best = q; }
                    }
                    return best;
                }

                // -------------------------------------------------------- safe water, special marks

                void SafeWater()
                {
                    int count = Chance(0.3f * _n) ? 2 : 1;
                    for (int k = 0, t = 0; k < count && t < 60; t++)
                    {
                        Vector2 p;
                        if (!RandomSpot(9f, 1e6f, 70f, 1e6f, out p, 10)) continue;
                        BuoyShape shape = Pick(new[] { BuoyShape.Sphere, BuoyShape.Pillar, BuoyShape.Spar }, new[] { 0.45f, 0.4f, 0.15f });
                        var l = new BuoyLook { shape = shape, colors = new[] { "red", "white" }, stripes = true, topmark = Chance(0.8f) ? BuoyTopmark.Ball : BuoyTopmark.None, topmarkColor = "red", scale = Mathf.Round(R(0.85f, 1.2f) * 20f) / 20f };
                        if (TryAdd(MarkKind.SafeWater, p, l, "Safe water", 35f, 8f, 1e6f, 50f)) k++;
                    }
                }

                void SwimArea()
                {
                    for (int t = 0; t < 30; t++)
                    {
                        Vector2 p;
                        if (!RandomSpot(2.5f, 9f, 30f, 60f, out p, 10)) continue;
                        Vector2 tan = ShoreTangent(p);
                        if (tan == Vector2.zero) continue;
                        int n = RInt(3, 6);
                        float gap = R(22f, 38f);
                        BuoyShape shape = Chance(0.6f) ? BuoyShape.Sphere : BuoyShape.Can;
                        bool cross = Chance(0.4f);
                        float scale = Mathf.Round(R(0.6f, 0.85f) * 20f) / 20f;
                        int before = _added.Count;
                        for (int i = 0; i < n; i++)
                        {
                            Vector2 q = p + tan * ((i - 0.5f * (n - 1)) * gap) + new Vector2(R(-2f, 2f), R(-2f, 2f));
                            var l = new BuoyLook { shape = shape, colors = new[] { "yellow" }, topmark = cross ? BuoyTopmark.Cross : BuoyTopmark.None, scale = scale };
                            TryAdd(MarkKind.SpecialMark, q, l, "Special mark", 25f, 1.8f);
                        }
                        if (_added.Count - before >= 2) return;
                        Drop(before);
                    }
                }

                void SingleSpecial()
                {
                    for (int t = 0; t < 40; t++)
                    {
                        Vector2 p;
                        if (!RandomSpot(5f, 1e6f, 40f, 1e6f, out p, 10)) continue;
                        BuoyShape shape = Pick(new[] { BuoyShape.Pillar, BuoyShape.Can, BuoyShape.Spar, BuoyShape.Sphere }, new[] { 0.4f, 0.3f, 0.15f, 0.15f });
                        var l = new BuoyLook { shape = shape, colors = new[] { "yellow" }, topmark = Chance(0.75f) ? BuoyTopmark.Cross : BuoyTopmark.None, scale = Mathf.Round(R(0.85f, 1.2f) * 20f) / 20f };
                        if (Chance(0.25f)) l.number = ((char)('A' + RInt(0, 5))).ToString();
                        if (TryAdd(MarkKind.SpecialMark, p, l, "Special mark", 25f, 4f)) return;
                    }
                }

                // -------------------------------------------------------- moorings, floats, poles

                void Moorings()
                {
                    int fields = Chance(0.35f * _n) ? 2 : 1;
                    for (int f = 0, t = 0; f < fields && t < 60; t++)
                    {
                        Vector2 p;
                        if (!RandomSpot(3f, 12f, 25f, 110f, out p, 10)) continue;
                        if (Shelter(p, 300f) < 3) continue;
                        Vector2 tan = ShoreTangent(p);
                        if (tan == Vector2.zero) continue;
                        Vector2 outw = RightOf(tan);
                        if (ShoreDist(p + outw * Cell) < ShoreDist(p)) outw = -outw;
                        string colour = Pick(new[] { "white", "orange", "blue", "yellow", "red" }, new[] { 0.5f, 0.2f, 0.14f, 0.1f, 0.06f });
                        bool numbered = Chance(0.4f);
                        int rows = RInt(1, 3), per = RInt(3, 7);
                        float gap = R(17f, 26f);
                        float scale = Mathf.Round(R(0.9f, 1.3f) * 20f) / 20f;
                        int before = _added.Count, no = 1;
                        for (int r = 0; r < rows; r++)
                            for (int i = 0; i < per; i++)
                            {
                                Vector2 q = p + tan * ((i - 0.5f * (per - 1)) * gap + (r % 2) * 0.5f * gap) + outw * (r * gap) + new Vector2(R(-3f, 3f), R(-3f, 3f));
                                var l = new BuoyLook { shape = BuoyShape.MooringBall, colors = new[] { colour }, scale = scale };
                                if (numbered) l.number = no.ToString();
                                if (TryAdd(MarkKind.Mooring, q, l, "Mooring", 30f, 2.5f, 14f)) no++;
                            }
                        if (_added.Count - before >= 3) f++;
                        else Drop(before);
                    }
                }

                void FishingFloats()
                {
                    int strings = RInt(1, Mathf.Max(1, Mathf.RoundToInt(3f * _n)));
                    for (int s = 0, t = 0; s < strings && t < 60; t++)
                    {
                        Vector2 p;
                        if (!RandomSpot(4f, 1e6f, 20f, 400f, out p, 10)) continue;
                        Vector2 d = Dir(R(0f, 360f));
                        string colour = Pick(new[] { "orange", "red", "yellow", "white", "pink" }, new[] { 0.4f, 0.2f, 0.15f, 0.15f, 0.1f });
                        string flag = Chance(0.7f) ? Pick(new[] { "black", "orange", "red" }, new[] { 0.5f, 0.3f, 0.2f }) : null;
                        int n = RInt(2, 4);
                        float gap = R(15f, 32f);
                        int before = _added.Count;
                        for (int i = 0; i < n; i++)
                        {
                            var l = new BuoyLook { shape = BuoyShape.Float, colors = new[] { colour }, flag = flag, scale = Mathf.Round(R(0.9f, 1.4f) * 20f) / 20f };
                            TryAdd(MarkKind.FishingFloat, p + d * (i * gap) + new Vector2(R(-3f, 3f), R(-3f, 3f)), l, "Fishing float", 25f, 3f);
                        }
                        if (_added.Count > before) s++;
                    }
                }

                void ChannelPoles()
                {
                    for (int t = 0; t < 40; t++)
                    {
                        Vector2 p;
                        if (!RandomSpot(1.0f, 3.2f, 8f, 1e6f, out p, 15)) continue;
                        Vector2 tan = ShoreTangent(p);
                        if (tan == Vector2.zero) continue;
                        bool withy = Chance(0.65f);
                        bool port = Chance(0.5f);
                        int n = RInt(3, 7);
                        float gap = R(24f, 40f);
                        int before = _added.Count;
                        Vector2 q = p;
                        for (int i = 0; i < n; i++)
                        {
                            BuoyLook l = withy ? new BuoyLook { shape = BuoyShape.Pole, colors = new[] { "brown" } }
                                               : new BuoyLook { shape = BuoyShape.Pole, colors = new[] { port != _regionB ? "red" : "green" }, topmark = port ? BuoyTopmark.Can : BuoyTopmark.Cone, region = _regionB ? "B" : "A" };
                            l.scale = Mathf.Round(R(0.85f, 1.2f) * 20f) / 20f;
                            TryAdd(MarkKind.ChannelPole, q, l, "Channel pole", 15f, 0.6f, 3.6f, 30f);
                            // follow the depth contour
                            Vector2 tq = ShoreTangent(q);
                            if (tq == Vector2.zero) break;
                            if (Vector2.Dot(tq, tan) < 0f) tq = -tq;
                            tan = tq;
                            q += tan * gap;
                        }
                        if (_added.Count - before >= 2) return;
                        Drop(before);
                    }
                }

                // -------------------------------------------------------- spares

                /// <summary>Racing marks the course does not use, in a course mark's colour but another shape.</summary>
                void Spares()
                {
                    RaceMapDefinition map = _b._map;
                    var seen = new List<string>();
                    foreach (CourseWaypoint wp in map.course)
                    {
                        if (wp.kind != WaypointKind.RoundPort && wp.kind != WaypointKind.RoundStarboard) continue;
                        MarkSpec m = map.FindMark(wp.markA);
                        BuoyLook look = m != null ? BuoyLook.Of(m) : null;
                        if (look == null || seen.Contains(look.colors[0])) continue;
                        seen.Add(look.colors[0]);
                        if (!Chance(0.5f * _n)) continue;
                        for (int t = 0; t < 25; t++)
                        {
                            Vector2 p = m.Position + Dir(R(0f, 360f)) * R(60f, 220f);
                            BuoyShape shape;
                            do shape = Pick(RacingShapes, RacingShapeW); while (shape == look.shape);
                            var l = new BuoyLook { shape = shape, colors = new[] { look.colors[0] }, scale = Mathf.Round(R(0.9f, 1.3f) * 20f) / 20f };
                            if (TryAdd(MarkKind.RacingMark, p, l, "Racing mark", 30f, 6f, 1e6f, 50f)) break;
                        }
                    }
                }

                // -------------------------------------------------------- the course stays sailable

                void Drop(int from)
                {
                    _added.RemoveRange(from, _added.Count - from);
                    _addedLeg.RemoveRange(from, _addedLeg.Count - from);
                }

                void Commit()
                {
                    if (_added.Count == 0) return;
                    Grid grid = _b._grid;
                    bool[] before = grid.Snapshot();
                    for (int round = 0; round < 6 && _added.Count > 0; round++)
                    {
                        grid.Restore((bool[])before.Clone());
                        foreach (MarkSpec m in _added) grid.StampCircle(m.Position, MarkStampRadius(m.kind));
                        if (CheckCourse(grid, _b._field, _b._plan, _b._map.startSlots) == null) break;
                        // drop the third nearest the legs (all of them in the last round)
                        var order = new List<int>();
                        for (int i = 0; i < _added.Count; i++) order.Add(i);
                        order.Sort((a, c) => _addedLeg[a].CompareTo(_addedLeg[c]));
                        int drop = round == 5 ? _added.Count : Mathf.Max(1, _added.Count / 3);
                        var gone = new HashSet<int>(order.GetRange(0, drop));
                        var keep = new List<MarkSpec>(); var keepLeg = new List<float>();
                        for (int i = 0; i < _added.Count; i++) if (!gone.Contains(i)) { keep.Add(_added[i]); keepLeg.Add(_addedLeg[i]); }
                        _added.Clear(); _added.AddRange(keep);
                        _addedLeg.Clear(); _addedLeg.AddRange(keepLeg);
                        if (_added.Count == 0) grid.Restore(before);
                    }
                    if (_added.Count == 0) return;
                    var all = new List<MarkSpec>(_b._map.marks);
                    all.AddRange(_added);
                    _b._map.marks = all.ToArray();
                }
            }
        }
    }
}
