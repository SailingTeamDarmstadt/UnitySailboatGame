using System;
using System.Collections.Generic;
using UnityEngine;

namespace SailSim
{
    public static partial class MapGenerator
    {
        sealed partial class Builder
        {
            // ------------------------------------------------------------ shoals

            /// <summary>One shallow that went in: its landform, the rocks breaking the surface on a reef, its marks.</summary>
            sealed class Shoal
            {
                public IslandSpec spec;
                public readonly List<IslandSpec> rocks = new List<IslandSpec>();
                public readonly List<MarkSpec> marks = new List<MarkSpec>();
                public string type;             // bank, reef, spit, river_bank
                public float top;               // m of water over its shallowest point
                public float length, width;     // m, of the part shallower than DangerDepth
                public Vector2 tip;             // a spit's outer end
                public float axisDeg;           // bearing of the long axis; a spit's: from the shore out
                public IslandManager.Field field;   // the shoal and its rocks alone (ShoalDepth)
            }

            const float DangerDepth = 2f;       // m: the shoal's outline in features (the keel draws 1.3 m)

            readonly List<Shoal> _shoals = new List<Shoal>();
            SmallRng _srng;
            bool _sRegionB;

            float SR(float a, float b) { return _srng.Range(a, b); }
            bool SChance(float p) { return _srng.Next01() < p; }
            int SSeed() { return (int)(_srng.NextU() & 0x7FFFFFFFu); }

            /// <summary>
            /// Shallows under the water near the course, each with the marks that warn of it, on a stream of its own (the
            /// course, islands, hazards and landmarks are those of shoals 0). A shoal is an island of the map lowered
            /// as a whole (IslandSpec.submerge) so its top is 0.2 to 1.1 m under water: it shows as lighter water in clear
            /// conditions, the keel grounds on it, and the course check routes round it. Marks follow IALA: an isolated
            /// danger mark on a small bank, cardinals round a larger one on the sides towards the course, a cardinal off
            /// the tip of a spit, lateral marks along the channel side of a river bank (region as PlaceNavMarks draws it).
            /// A shoal whose marks cannot go in, or that leaves the course unsailable, is not added.
            /// </summary>
            void PlaceShoals()
            {
                _srng = new SmallRng(Mix(_seed, 0x53484F4C + 7919 * (int)_setting + 104729 * (int)_template) ^ (uint)(_attempt * 0x2545F491));
                _sRegionB = NavRegionB();
                float n = Mathf.Clamp01(_p.shoals);
                int target = Mathf.Max(1, Mathf.RoundToInt(Mathf.Lerp(1f, 4f, n) * SR(0.7f, 1.3f)));
                string[] types; float[] w;
                switch (_setting)
                {
                    case MapSetting.River: types = new[] { "river_bank", "bank" }; w = new[] { 0.75f, 0.25f }; break;
                    case MapSetting.Lake: types = new[] { "bank", "spit", "reef" }; w = new[] { 0.45f, 0.4f, 0.15f }; break;
                    case MapSetting.Coast: types = new[] { "bank", "reef", "spit" }; w = new[] { 0.35f, 0.3f, 0.35f }; break;
                    default: types = new[] { "bank", "reef", "spit" }; w = new[] { 0.45f, 0.3f, 0.25f }; break;
                }
                for (int t = 0; t < target * 30 && _shoals.Count < target; t++)
                {
                    float sum = 0f; foreach (float x in w) sum += x;
                    float u = _srng.Next01() * sum;
                    string type = types[types.Length - 1];
                    for (int i = 0; i < types.Length; i++) { u -= w[i]; if (u < 0f) { type = types[i]; break; } }
                    if (type == "bank") TryBank(false);
                    else if (type == "reef") TryBank(true);
                    else if (type == "spit") TrySpit();
                    else TryRiverBank();
                }
                if (_shoals.Count == 0) return;
                var islands = new List<IslandSpec>(_map.islands);
                foreach (Shoal s in _shoals) { islands.Add(s.spec); islands.AddRange(s.rocks); }
                _map.islands = islands.ToArray();
                _field = _landField != null ? new IslandManager.Field(_map.islands, _map.seabedDepth, _landField)
                                            : new IslandManager.Field(_map.islands, _map.seabedDepth);
            }

            /// <summary>Takes a shoal out of the map (its landform, rocks and marks: KeepSailable re-lists the marks).</summary>
            void RemoveShoal(Shoal s)
            {
                _shoals.Remove(s);
                var isl = new List<IslandSpec>(_map.islands);
                isl.Remove(s.spec);
                foreach (IslandSpec r in s.rocks) isl.Remove(r);
                _map.islands = isl.ToArray();
            }

            /// <summary>Puts back a shoal RemoveShoal took out, where it was.</summary>
            void RestoreShoal(Shoal s, int index)
            {
                _shoals.Insert(Mathf.Min(index, _shoals.Count), s);
                var isl = new List<IslandSpec>(_map.islands);
                isl.Add(s.spec);
                isl.AddRange(s.rocks);
                _map.islands = isl.ToArray();
            }

            // ------------------------------------------------------------ the kinds

            /// <summary>A bank (sand or mud) or a reef (rock, a few heads breaking the surface) in open water.</summary>
            bool TryBank(bool reef)
            {
                Vector2 c;
                if (!SpotNearCourse(60f, 360f, out c)) return false;
                float hw = reef ? SR(8f, 26f) : SR(9f, 32f);
                float stretch = SChance(0.6f) ? SR(1f, 1.8f) : SR(1.8f, 3.5f);
                IslandSpec spec = ShoalSpec(c, hw, stretch, SR(0f, 180f), reef);
                float top = reef ? SR(0.2f, 0.8f) : SR(0.4f, 1.1f);
                float ext = hw * stretch;
                if (CourseDistance(c) < ext + 30f || !ClearOfThings(c, ext + 15f) || !OpenWater(c, spec, 6f)) return false;
                Shoal s;
                if (!Lower(spec, top, reef ? "reef" : "bank", out s)) return false;
                if (reef)
                {
                    int heads = Mathf.RoundToInt(SR(1.5f, 5.4f));
                    for (int k = 0; k < heads; k++)
                    {
                        Vector2 at = c + Rot(new Vector2(SR(-0.6f, 0.6f) * hw, SR(-0.7f, 0.7f) * ext), spec.axisDeg);
                        var r = new IslandSpec("Reef rock " + (_shoals.Count + 1) + "." + (k + 1), Mathf.Round(at.x * 10f) * 0.1f, Mathf.Round(at.y * 10f) * 0.1f,
                                               SR(1.2f, 3.2f), Mathf.Round(SR(0.6f, 1.6f) * 10f) * 0.1f, SR(1f, 1.6f), Mathf.Round(SR(0f, 180f)), SSeed())
                        { kind = IslandKind.Stack, trees = false, roughness = SR(0.6f, 1.2f), shelfScale = 0.2f, lookSeed = spec.lookSeed };
                        s.rocks.Add(r);
                    }
                    s.field = null;      // ShoalDepth with the rocks from here on
                }
                // marks: one isolated danger mark on a bank of limited extent, else cardinals on the sides towards the course
                if (ext < 22f && SChance(0.85f))
                {
                    BuoyLook l = BuoyLook.Danger(SChance(0.6f) ? BuoyShape.Pillar : BuoyShape.Spar);
                    l.scale = Mathf.Round(SR(0.85f, 1.15f) * 20f) / 20f;
                    if (!AddShoalMark(s, MarkKind.IsolatedDanger, c, l, "Isolated danger")) return false;
                }
                else
                {
                    Vector2 toCourse = NearestCoursePoint(c) - c;
                    int q = Quadrant(toCourse);
                    var order = new List<int> { q };
                    float second = Mathf.DeltaAngle(q * 90f, Bearing(toCourse));
                    order.Add((q + (second >= 0f ? 1 : 3)) % 4);
                    order.Add((q + (second >= 0f ? 3 : 1)) % 4);
                    order.Add((q + 2) % 4);
                    int want = 1 + (ext > 40f && SChance(0.6f) ? 1 : 0) + (ext > 70f && SChance(0.45f) ? 1 : 0) + (ext > 90f && SChance(0.3f) ? 1 : 0);
                    int got = 0;
                    foreach (int k in order)
                    {
                        if (got >= want) break;
                        if (CardinalOff(s, c, Dir(k * 90f + SR(-20f, 20f)), k)) got++;
                    }
                    if (got == 0) return false;
                }
                return Commit(s, c, ext + 45f);
            }

            /// <summary>A spit: a long tongue of shallows running out from the shore of the land or an island; a cardinal off its tip.</summary>
            bool TrySpit()
            {
                Vector2 p;
                if (!SpotNearCourse(70f, 320f, out p)) return false;
                // the nearest shore from there
                Vector2 shore = Vector2.zero, toLand = Vector2.zero;
                float best = float.MaxValue;
                for (int k = 0; k < 16; k++)
                {
                    Vector2 d = Dir(k * 22.5f);
                    for (float t = 4f; t < best && t < 260f; t += 4f)
                        if (_field.Depth(p.x + d.x * t, p.y + d.y * t) < 0.3f) { best = t; shore = p + d * t; toLand = d; break; }
                }
                if (best > 259f) return false;
                Vector2 dir = Dir(Bearing(-toLand) + SR(-35f, 35f));
                float hw = SR(9f, 20f), length = SR(50f, 150f);
                Vector2 centre = shore + dir * (0.5f * length - hw);
                IslandSpec spec = ShoalSpec(centre, hw, Mathf.Max(1.2f, 0.5f * length / hw), Mathf.Repeat(Bearing(dir), 180f), SChance(0.3f));
                Shoal s;
                if (!Lower(spec, SR(0.4f, 1.0f), "spit", out s)) return false;
                Vector2 tip = centre + dir * 0.5f * length;
                s.tip = tip;
                s.axisDeg = Mathf.Round(Mathf.Repeat(Bearing(dir), 360f));
                if (_field.Depth(tip.x + dir.x * 15f, tip.y + dir.y * 15f) < 5f) return false;      // runs into other land
                if (CourseDistance(tip) < 45f || !ClearOfThings(tip, 0.5f * length + 10f) || !ClearOfThings(centre, 0.5f * length + 10f)) return false;
                if (!CardinalOff(s, tip, dir, Quadrant(dir))) return false;
                return Commit(s, centre, 0.5f * length + 45f);
            }

            /// <summary>A bank along one side of a river; lateral marks on its channel side (buoyage upstream).</summary>
            bool TryRiverBank()
            {
                if (_rp == null || _rp.Length < 3) return false;
                int i = Mathf.Min(_rp.Length - 2, 1 + (int)(_srng.Next01() * (_rp.Length - 2)));
                if (CourseDistance(_rp[i]) > 240f) return false;
                float hwR = _rhw[i];
                float side = SChance(0.5f) ? 1f : -1f;
                Vector2 nrm = RNormal(i) * side;                       // towards the bank the shoal hangs off
                float hw = Mathf.Clamp(SR(0.16f, 0.3f) * hwR, 8f, 45f);
                float stretch = SR(2.2f, 4.5f);
                Vector2 centre = _rp[i] + nrm * (hwR - 0.5f * hw);
                IslandSpec spec = ShoalSpec(centre, hw, stretch, Mathf.Repeat(Bearing(_rt[i]), 180f), false);
                Shoal s;
                if (!Lower(spec, SR(0.4f, 1.0f), "river_bank", out s)) return false;
                s.axisDeg = Mathf.Round(Mathf.Repeat(Bearing(_rt[i]), 180f));
                if (!ClearOfThings(centre, hw * stretch + 10f)) return false;
                // the side of the channel it marks, going upstream: the left bank is the port hand
                Vector2 up = _riverFlow >= 0f ? -_rt[i] : _rt[i];
                bool port = Vector2.Dot(nrm, -RightOf(up)) > 0f;
                int marks = hw * stretch > 50f ? 3 : 2;
                int got = 0;
                for (int k = 0; k < marks; k++)
                {
                    float a = marks == 2 ? (k == 0 ? -0.45f : 0.45f) : (k - 1) * 0.6f;
                    Vector2 from = centre + _rt[i] * a * hw * stretch;
                    Vector2 e;
                    if (!EdgeOf(s, from, -nrm, 5f, 2f * hwR, out e)) continue;
                    BuoyShape shape = SChance(0.7f) ? (port ? BuoyShape.Can : BuoyShape.Cone) : (SChance(0.6f) ? BuoyShape.Pillar : BuoyShape.Spar);
                    BuoyLook l = BuoyLook.Lateral(port, _sRegionB, shape);
                    l.scale = Mathf.Round(SR(0.8f, 1.2f) * 20f) / 20f;
                    if (AddShoalMark(s, port ? MarkKind.PortHand : MarkKind.StarboardHand, e + (-nrm) * SR(2f, 6f), l, port ? "Port hand" : "Starboard hand")) got++;
                }
                if (got == 0) return false;
                return Commit(s, centre, hw * stretch + 45f);
            }

            /// <summary>
            /// The shoals as features (kind "shoal", named shoal, reef, spit or sandbank): the outline where the water is
            /// shallower than DangerDepth, the least depth, the long axis (a spit's from the shore out, its tip), the
            /// rocks breaking the surface, and the ids of the marks that warn of it.
            /// </summary>
            void ShoalFeatures()
            {
                foreach (Shoal s in _shoals)
                {
                    Vector2 c = new Vector2(s.spec.x, s.spec.z);
                    var ring = new List<Vector2>();
                    for (int k = 0; k < 24; k++)
                    {
                        Vector2 d = Dir(k * 15f);
                        ring.Add(c + d * Extent(s, c, d));
                    }
                    string name = s.type == "reef" ? "reef" : s.type == "spit" ? "spit" : s.type == "river_bank" ? "sandbank" : "shoal";
                    Feat f = AddFeat("shoal", name, s.type == "spit" ? Vector2.Lerp(c, s.tip, 0.5f) : c, ring);
                    f.s.side = s.type;
                    f.s.depth = s.top;
                    f.s.length = s.length;
                    f.s.width = s.width;
                    f.s.bearing = s.axisDeg;
                    f.s.count = s.rocks.Count;
                    if (s.type == "spit") f.s.points = new[] { new Vector2(Mathf.Round(s.tip.x * 10f) * 0.1f, Mathf.Round(s.tip.y * 10f) * 0.1f) };
                    var ids = new List<string>();
                    foreach (MarkSpec m in s.marks) ids.Add(m.id);
                    f.s.between = ids.ToArray();
                }
            }

            // ------------------------------------------------------------ helpers

            IslandSpec ShoalSpec(Vector2 c, float hw, float stretch, float axisDeg, bool rocky)
            {
                int seed = SSeed();
                return new IslandSpec("Shoal " + (_shoals.Count + 1), Mathf.Round(c.x * 10f) * 0.1f, Mathf.Round(c.y * 10f) * 0.1f,
                                      Mathf.Round(hw * 10f) * 0.1f, Mathf.Round((rocky ? SR(1.5f, 3f) : SR(0.8f, 1.8f)) * 10f) * 0.1f,
                                      Mathf.Round(stretch * 100f) * 0.01f, Mathf.Round(axisDeg), seed)
                {
                    kind = rocky ? IslandKind.Rocky : IslandKind.Sandy,
                    lookSeed = seed | 1,
                    trees = false,
                    roughness = rocky ? SR(0.6f, 1.2f) : SR(0.2f, 0.6f),
                    shelfScale = rocky ? SR(0.15f, 0.3f) : SR(0.3f, 0.6f),
                    warp = Mathf.Round(SR(0f, 0.5f) * 100f) * 0.01f,
                };
            }

            /// <summary>Sinks the landform so its highest point is 'top' under water; its size where shallower than DangerDepth.</summary>
            bool Lower(IslandSpec spec, float top, string type, out Shoal s)
            {
                s = null;
                var alone = new IslandManager.Field(new[] { spec }, _map.seabedDepth);
                float ext = spec.radius * Mathf.Max(1f, spec.stretch) * 1.4f + 6f;
                float step = Mathf.Max(1.5f, ext / 40f), peak = float.MinValue;
                for (float x = -ext; x <= ext; x += step)
                    for (float z = -ext; z <= ext; z += step)
                        peak = Mathf.Max(peak, alone.Height(spec.x + x, spec.z + z));
                if (peak < 0.2f) return false;
                spec.submerge = Mathf.Round((peak + top) * 100f) * 0.01f;
                s = new Shoal { spec = spec, type = type, top = Mathf.Round(top * 10f) * 0.1f, axisDeg = spec.axisDeg };
                Vector2 c = new Vector2(spec.x, spec.z), u = Dir(spec.axisDeg);
                s.length = Extent(s, c, u) + Extent(s, c, -u);
                s.width = Extent(s, c, RightOf(u)) + Extent(s, c, -RightOf(u));
                return s.length > 4f && s.width > 4f;
            }

            /// <summary>Depth over the shoal alone (and its rocks), as the map will have it.</summary>
            float ShoalDepth(Shoal s, float x, float z)
            {
                if (s.field == null)
                {
                    var parts = new List<IslandSpec> { s.spec };
                    parts.AddRange(s.rocks);
                    s.field = new IslandManager.Field(parts.ToArray(), _map.seabedDepth);
                }
                return s.field.Depth(x, z);
            }

            float Extent(Shoal s, Vector2 c, Vector2 d)
            {
                float t = 0f;
                for (float k = 1f; k < 400f; k += 1f) { if (ShoalDepth(s, c.x + d.x * k, c.y + d.y * k) >= DangerDepth) break; t = k; }
                return t;
            }

            /// <summary>From c along d: the first point where the water (the map's and the shoal's) is at least 'depth' deep.</summary>
            bool EdgeOf(Shoal s, Vector2 c, Vector2 d, float depth, float reach, out Vector2 p)
            {
                for (float t = 2f; t <= reach; t += 2f)
                {
                    Vector2 q = c + d * t;
                    if (Mathf.Min(_field.Depth(q.x, q.y), ShoalDepth(s, q.x, q.y)) >= depth) { p = q; return true; }
                }
                p = c;
                return false;
            }

            /// <summary>A cardinal off the shoal on the side d points to (quadrant 0 north .. 3 west): safe water lies that way.</summary>
            bool CardinalOff(Shoal s, Vector2 from, Vector2 d, int quadrant)
            {
                Vector2 e;
                if (!EdgeOf(s, from, d, 6f, 400f, out e)) return false;
                MarkKind k = quadrant == 0 ? MarkKind.CardinalNorth : quadrant == 1 ? MarkKind.CardinalEast : quadrant == 2 ? MarkKind.CardinalSouth : MarkKind.CardinalWest;
                BuoyLook l = BuoyLook.Cardinal(k, SChance(0.65f) ? BuoyShape.Pillar : BuoyShape.Spar);
                l.scale = Mathf.Round(SR(0.85f, 1.2f) * 20f) / 20f;
                string label = (quadrant == 0 ? "North" : quadrant == 1 ? "East" : quadrant == 2 ? "South" : "West") + " cardinal";
                return AddShoalMark(s, k, e + d * SR(3f, 10f), l, label);
            }

            bool AddShoalMark(Shoal s, MarkKind kind, Vector2 p, BuoyLook look, string label)
            {
                if (CourseDistance(p) < 14f || MarkClearanceRaw(p) < 25f) return false;
                if (_field.Depth(p.x, p.y) < 1.5f) return false;
                float r = look.Radius;
                foreach (MarkSpec m in _map.marks) if ((m.Position - p).magnitude < r + BuoyLook.MarkRadius(m) + 6f) return false;
                foreach (MarkSpec m in s.marks) if ((m.Position - p).magnitude < r + BuoyLook.MarkRadius(m) + 6f) return false;
                if (!ClearOfThings(p, r + 4f)) return false;
                var mark = new MarkSpec("shoal-" + (_shoals.Count + 1) + "-" + (s.marks.Count + 1), kind,
                                        Mathf.Round(p.x * 10f) * 0.1f, Mathf.Round(p.y * 10f) * 0.1f, label) { look = look };
                s.marks.Add(mark);
                return true;
            }

            /// <summary>Into the map if the course stays sailable round the shoal and its marks.</summary>
            bool Commit(Shoal s, Vector2 c, float reach)
            {
                bool[] before = _grid.Snapshot();
                // stricter than Check (deeper, wider marks): this grid's cells lie elsewhere than Check's, and a gap a
                // cell wide must not pass here and fail there
                _grid.StampShallow(c, reach + 8f, (x, z) => ShoalDepth(s, x, z), Shallow + 1.5f);
                foreach (MarkSpec m in s.marks) _grid.StampCircle(m.Position, MarkStampRadius(m.kind) + 2f);
                if (CheckCourse(_grid, _field, _plan, _map.startSlots) != null) { _grid.Restore(before); return false; }
                var all = new List<MarkSpec>(_map.marks);
                all.AddRange(s.marks);
                _map.marks = all.ToArray();
                _shoals.Add(s);
                return true;
            }

            /// <summary>A point in deep enough water between dMin and dMax from the course.</summary>
            bool SpotNearCourse(float dMin, float dMax, out Vector2 p)
            {
                int leg = Mathf.Min(_plan.Legs - 1, (int)(_srng.Next01() * _plan.Legs));
                Vector2 on = Vector2.Lerp(_plan.points[leg], _plan.points[leg + 1], _srng.Next01());
                p = on + Dir(SR(0f, 360f)) * SR(dMin, dMax);
                float d = CourseDistance(p);
                return d >= dMin * 0.8f && d <= dMax && _field.Depth(p.x, p.y) >= 6f;
            }

            /// <summary>Deep water round the shoal (it stands on its own, not on another island's shelf).</summary>
            bool OpenWater(Vector2 c, IslandSpec spec, float depth)
            {
                if (_field.Depth(c.x, c.y) < depth) return false;
                float a = spec.radius * 1.35f + 8f, b = spec.radius * Mathf.Max(1f, spec.stretch) * 1.35f + 8f;
                for (int k = 0; k < 16; k++)
                {
                    float t = k * Mathf.PI / 8f;
                    Vector2 q = c + Rot(new Vector2(Mathf.Cos(t) * a, Mathf.Sin(t) * b), spec.axisDeg);
                    if (_field.Depth(q.x, q.y) < depth) return false;
                }
                return true;
            }

            /// <summary>Clear of the hazards, the landmarks, the other boats' routes and the other shoals.</summary>
            bool ClearOfThings(Vector2 p, float r)
            {
                RaceMapDefinition map = _map;
                foreach (RockClusterSpec rc in map.rockClusters) if ((rc.center - p).magnitude < rc.radius * 1.25f + r + 8f) return false;
                foreach (BarrelFieldSpec f in map.barrelFields)
                    if ((f.center - p).magnitude < 0.5f * Mathf.Sqrt(f.across * f.across + f.depth * f.depth) + r + 10f) return false;
                foreach (WhirlpoolSpec wp in map.whirlpools) if ((wp.center - p).magnitude < wp.radius + r + 15f) return false;
                foreach (WhaleSpec wh in map.whales) if ((wh.center - p).magnitude < wh.loopRadius + r + 15f) return false;
                foreach (NpcRouteSpec n in map.npcRoutes) if (SegDist(p, n.a, n.b) < r + 18f) return false;
                foreach (BoostPickupSpec bp in map.boostPickups) if ((bp.position - p).magnitude < r + 10f) return false;
                if (map.landmarks != null)
                    foreach (LandmarkSpec lm in map.landmarks) if ((new Vector2(lm.x, lm.z) - p).magnitude < lm.radius + r + 8f) return false;
                foreach (Shoal s in _shoals)
                    if ((new Vector2(s.spec.x, s.spec.z) - p).magnitude < 0.5f * Mathf.Max(s.length, s.width) + r + 40f) return false;
                return true;
            }

            Vector2 NearestCoursePoint(Vector2 p)
            {
                Vector2 best = _plan.points[0];
                float bd = float.MaxValue;
                for (int l = 0; l < _plan.Legs; l++)
                {
                    Vector2 a = _plan.points[l], ab = _plan.points[l + 1] - a;
                    float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-6f, ab.sqrMagnitude));
                    Vector2 q = a + t * ab;
                    if ((q - p).sqrMagnitude < bd) { bd = (q - p).sqrMagnitude; best = q; }
                }
                return best;
            }

            static int Quadrant(Vector2 d) { return Mathf.RoundToInt(Mathf.Repeat(Bearing(d), 360f) / 90f) % 4; }

            /// <summary>v (x across, y along) turned so 'along' points to the bearing axisDeg.</summary>
            static Vector2 Rot(Vector2 v, float axisDeg)
            {
                Vector2 along = Dir(axisDeg), across = RightOf(along);
                return across * v.x + along * v.y;
            }
        }
    }
}
