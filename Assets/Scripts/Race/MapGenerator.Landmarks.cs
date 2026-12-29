using System.Collections.Generic;
using UnityEngine;

namespace SailSim
{
    public static partial class MapGenerator
    {
        sealed partial class Builder
        {
            // the landmarks' own stream: the course, islands and hazards are the same with and without them
            SmallRng _lr;
            List<LandmarkSpec> _lms;
            List<MarkSpec> _lmMarks;
            List<int> _lmMarkOwner;     // index in _lms of the landmark each of _lmMarks belongs to
            readonly Dictionary<LandmarkKind, int> _lmCount = new Dictionary<LandmarkKind, int>();
            Rect _lmArea;        // where shore landmarks go: round the course, as far as one sees from it
            Rect _lmGrid;        // the check grid's area: solid things in it must leave the course sailable

            float LR(float a, float b) { return _lr.Range(a, b); }
            int LRInt(int a, int b) { return Mathf.Min(b, a + (int)(_lr.Next01() * (b - a + 1))); }
            bool LChance(float p) { return _lr.Next01() < p; }
            int LSeed() { return (int)(_lr.NextU() & 0x7FFFFFFFu); }
            T LPick<T>(T[] a) { return a[Mathf.Min(a.Length - 1, (int)(_lr.Next01() * a.Length))]; }

            /// <summary>How many of something: mean x the landmarks amount, the fraction by chance.</summary>
            int LCount(float mean)
            {
                float m = mean * _p.landmarks;
                int n = Mathf.FloorToInt(m);
                return n + (LChance(m - n) ? 1 : 0);
            }

            /// <summary>Lighthouses, piers, fish farms, moored boats, ... on and by the shores, fitting the setting.
            /// Drawn from a stream of its own; solid things in the water stay clear of the legs, marks and hazards, and
            /// the course stays sailable round them.</summary>
            void PlaceLandmarks()
            {
                _lr = new SmallRng(Mix(_seed, 0x4C4D4B + 977 * _attempt));
                _lms = new List<LandmarkSpec>();
                _lmMarks = new List<MarkSpec>();
                _lmMarkOwner = new List<int>();
                _lmCount.Clear();
                Rect course = PointBounds(_plan.points);
                _lmArea = Rect.MinMaxRect(course.xMin - 550f, course.yMin - 550f, course.xMax + 550f, course.yMax + 550f);
                float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
                foreach (MarkSpec m in _map.marks) { x0 = Mathf.Min(x0, m.x); x1 = Mathf.Max(x1, m.x); z0 = Mathf.Min(z0, m.z); z1 = Mathf.Max(z1, m.z); }
                foreach (Vector2 s in _map.startSlots) { x0 = Mathf.Min(x0, s.x); x1 = Mathf.Max(x1, s.x); z0 = Mathf.Min(z0, s.y); z1 = Mathf.Max(z1, s.y); }
                _lmGrid = Rect.MinMaxRect(x0 - 150f, z0 - 150f, x1 + 150f, z1 + 150f);

                bool islands = _islands.Count > 0;
                bool sandy = (_map.land != null && _map.land.kind == IslandKind.Sandy);
                switch (_setting)
                {
                    case MapSetting.Coast:
                        Repeat(LCount(1.0f), PlaceLighthouse);
                        Repeat(LCount(0.5f), PlaceBeacon);
                        Repeat(LCount(0.5f), PlaceBreakwater);
                        Repeat(LCount(0.6f), PlaceMarina);
                        Repeat(LCount(1.2f), PlacePier);
                        Repeat(LCount(0.5f), PlaceFishFarm);
                        Repeat(LCount(1.3f), PlaceMoorings);
                        Repeat(LCount(1.2f), PlaceVillage);
                        Repeat(LCount(2.5f), PlaceHouse);
                        Repeat(LCount(0.6f), PlaceBoathouse);
                        Repeat(LCount(sandy ? 1.2f : 0.3f), PlaceBeachHuts);
                        Repeat(LCount(0.4f), PlaceTurbines);
                        Repeat(LCount(0.8f), PlaceShip);
                        break;
                    case MapSetting.Lake:
                        Repeat(LCount(0.3f), PlaceLighthouse);
                        Repeat(LCount(0.3f), PlaceBeacon);
                        Repeat(LCount(0.2f), PlaceBreakwater);
                        Repeat(LCount(0.5f), PlaceMarina);
                        Repeat(LCount(2.0f), PlacePier);
                        Repeat(LCount(0.35f), PlaceFishFarm);
                        Repeat(LCount(1.2f), PlaceMoorings);
                        Repeat(LCount(1.0f), PlaceVillage);
                        Repeat(LCount(3.0f), PlaceHouse);
                        Repeat(LCount(1.5f), PlaceBoathouse);
                        Repeat(LCount(sandy ? 1.0f : 0.25f), PlaceBeachHuts);
                        break;
                    case MapSetting.River:
                        Repeat(Mathf.Min(2, LCount(1.3f)), PlaceBridge);
                        Repeat(LCount(0.2f), PlaceBeacon);
                        Repeat(LCount(0.35f), PlaceMarina);
                        Repeat(LCount(1.5f), PlacePier);
                        Repeat(LCount(1.0f), PlaceMoorings);
                        Repeat(LCount(1.0f), PlaceVillage);
                        Repeat(LCount(2.5f), PlaceHouse);
                        Repeat(LCount(1.5f), PlaceBoathouse);
                        Repeat(LCount(sandy ? 0.6f : 0.15f), PlaceBeachHuts);
                        break;
                    default:   // open water: on and round the islands, and far out
                        if (islands)
                        {
                            Repeat(LCount(0.8f), PlaceLighthouse);
                            Repeat(LCount(0.7f), PlaceBeacon);
                            Repeat(LCount(0.6f), PlacePier);
                            Repeat(LCount(0.7f), PlaceMoorings);
                            Repeat(LCount(0.3f), PlaceVillage);
                            Repeat(LCount(1.0f), PlaceHouse);
                            Repeat(LCount(0.3f), PlaceBoathouse);
                            Repeat(LCount(0.4f), PlaceBeachHuts);
                        }
                        Repeat(LCount(0.4f), PlaceFishFarm);
                        Repeat(LCount(0.35f), PlaceTurbines);
                        Repeat(LCount(0.6f), PlaceShip);
                        break;
                }

                _map.landmarks = _lms.ToArray();
                if (_lmMarks.Count > 0)
                {
                    var all = new List<MarkSpec>(_map.marks);
                    all.AddRange(_lmMarks);
                    _map.marks = all.ToArray();
                }
            }

            /// <summary><see cref="Check"/> of the map as it stands, with the land made ready once (the same answer).</summary>
            string CheckMap()
            {
                if (_checkIslands != _map.islands)
                {
                    _checkIslands = _map.islands;
                    _checkField = _landField != null ? new IslandManager.Field(_map.islands, _map.seabedDepth, _landField)
                                                     : new IslandManager.Field(_map.islands, _map.seabedDepth, _map.land);
                    _checkCells = new ShallowCells();
                }
                return CheckWith(_map, _checkField, Shallow, _checkCells);
            }

            IslandSpec[] _checkIslands;              // CheckMap's field and cell depths, while the islands stay these
            IslandManager.Field _checkField;
            ShallowCells _checkCells;

            /// <summary>
            /// The last word on the extras: the map must pass <see cref="Check"/> exactly as a user would run it (its
            /// own grid, landmarks' solid parts included). The placements check on the generator's grid, which lies
            /// a little differently, so a gap a cell wide can be open there and shut here. First, without any added
            /// buoy: if that is blocked too, a shoal or a landmark is in the way, and the one that is goes (each tried
            /// alone, the shoals first, then all of them). Then the added buoys come back, less the third nearest the
            /// legs at a time, until it passes. Draws nothing, so a map that passes is unchanged.
            /// </summary>
            void KeepSailable(int marksBefore, int marksLandmarks, int marksShoals)
            {
                if (CheckMap() == null) return;
                MarkSpec[] all = _map.marks;
                var course = new List<MarkSpec>();
                for (int i = 0; i < marksBefore; i++) course.Add(all[i]);
                var lmMarks = new List<MarkSpec>(_lmMarks ?? new List<MarkSpec>());
                var owner = new List<int>(_lmMarkOwner ?? new List<int>());
                var lms = new List<LandmarkSpec>(_map.landmarks ?? new LandmarkSpec[0]);
                var nav = new List<int>();
                for (int i = marksShoals; i < all.Length; i++) nav.Add(i);

                // the marks: the course's, the landmarks' still in, the shoals' still in, and these added buoys
                System.Action<List<int>> setMarks = keepNav =>
                {
                    var marks = new List<MarkSpec>(course);
                    for (int j = 0; j < lmMarks.Count; j++) if (owner[j] >= 0) marks.Add(lmMarks[j]);
                    foreach (Shoal sh in _shoals) marks.AddRange(sh.marks);
                    var rest = new List<int>(keepNav);
                    rest.Sort();
                    foreach (int i in rest) marks.Add(all[i]);
                    _map.marks = marks.ToArray();
                    var kept = new List<LandmarkSpec>();
                    for (int k = 0; k < lms.Count; k++) if (lms[k] != null) kept.Add(lms[k]);
                    _map.landmarks = kept.ToArray();
                };
                System.Action<int> dropLandmark = k =>
                {
                    lms[k] = null;
                    for (int j = 0; j < owner.Count; j++) if (owner[j] == k) owner[j] = -1;
                };

                setMarks(new List<int>());
                bool removed = false;
                if (CheckMap() != null)
                {
                    removed = true;
                    bool ok = false;
                    for (int k = _shoals.Count - 1; k >= 0 && !ok; k--)
                    {
                        Shoal sh = _shoals[k];
                        RemoveShoal(sh);
                        setMarks(new List<int>());
                        if (CheckMap() == null) ok = true;
                        else { RestoreShoal(sh, k); setMarks(new List<int>()); }
                    }
                    for (int k = lms.Count - 1; k >= 0 && !ok; k--)
                    {
                        if (lms[k] == null) continue;
                        LandmarkSpec keepLm = lms[k];
                        var keepOwner = new List<int>(owner);
                        dropLandmark(k);
                        setMarks(new List<int>());
                        if (CheckMap() == null) ok = true;
                        else { lms[k] = keepLm; owner = keepOwner; setMarks(new List<int>()); }
                    }
                    for (int k = lms.Count - 1; k >= 0 && !ok; k--)
                    {
                        if (lms[k] == null) continue;
                        dropLandmark(k);
                        setMarks(new List<int>());
                        if (CheckMap() == null) ok = true;
                    }
                    while (!ok && _shoals.Count > 0)
                    {
                        RemoveShoal(_shoals[_shoals.Count - 1]);
                        setMarks(new List<int>());
                        if (CheckMap() == null) ok = true;
                    }
                    if (!ok) return;      // the course itself (cannot happen: it was checked before any extra)
                }

                // the added buoys back, less the third nearest the legs at a time
                var legDist = new Dictionary<int, float>();
                foreach (int i in nav)
                {
                    float best = float.MaxValue;
                    for (int l = 0; l < _plan.Legs; l++)
                        best = Mathf.Min(best, SegDist(all[i].Position, _plan.points[l], _plan.points[l + 1]));
                    legDist[i] = best;
                }
                nav.Sort((a, b) => legDist[a] != legDist[b] ? legDist[a].CompareTo(legDist[b]) : a.CompareTo(b));
                if (!removed && nav.Count > 0) nav.RemoveRange(0, Mathf.Max(1, nav.Count / 3));   // all of them failed already
                while (nav.Count > 0)
                {
                    setMarks(nav);
                    if (CheckMap() == null) return;
                    nav.RemoveRange(0, Mathf.Max(1, nav.Count / 3));
                }
                setMarks(nav);
            }

            static void Repeat(int n, System.Func<bool> place)
            {
                for (int i = 0; i < n; i++) place();
            }

            // ------------------------------------------------------------ terrain helpers

            float Hgt(Vector2 p) { return _field.Height(p.x, p.y); }

            /// <summary>Unit vector downhill (towards the water at a shore); zero on flat ground.</summary>
            Vector2 Downhill(Vector2 p)
            {
                const float e = 2f;
                var g = new Vector2(Hgt(p + new Vector2(e, 0f)) - Hgt(p - new Vector2(e, 0f)), Hgt(p + new Vector2(0f, e)) - Hgt(p - new Vector2(0f, e)));
                return g.sqrMagnitude < 1e-8f ? Vector2.zero : -g.normalized;
            }

            Vector2 RandIn(Rect r) { return new Vector2(LR(r.xMin, r.xMax), LR(r.yMin, r.yMax)); }

            /// <summary>A point on the waterline (p) and the way to the water (n), from random tries in an area.</summary>
            bool FindShore(Rect area, out Vector2 p, out Vector2 n)
            {
                p = n = Vector2.zero;
                for (int t = 0; t < 40; t++)
                {
                    Vector2 q = RandIn(area);
                    float h = Hgt(q);
                    if (h < -10f || h > 12f) continue;
                    Vector2 d = Downhill(q);
                    if (d == Vector2.zero) continue;
                    Vector2 a = q, b = q;
                    bool found = false;
                    for (float s = 4f; s <= 80f; s += 4f)
                    {
                        if (h > 0f) { b = q + d * s; if (Hgt(b) < 0f) { a = b - d * 4f; found = true; break; } }
                        else { a = q - d * s; if (Hgt(a) > 0f) { b = a + d * 4f; found = true; break; } }
                    }
                    if (!found) continue;
                    for (int i = 0; i < 10; i++)
                    {
                        Vector2 m = 0.5f * (a + b);
                        if (Hgt(m) > 0f) a = m; else b = m;
                    }
                    p = 0.5f * (a + b);
                    n = Downhill(p);
                    if (n == Vector2.zero) continue;
                    if (Hgt(p + n * 8f) > -0.3f || Hgt(p - n * 8f) < 0.3f) continue;   // a clear shore, not a sliver
                    return true;
                }
                return false;
            }

            /// <summary>Share of 16 directions from a point by the shore (or in the water) that stay on the water for 150 m.</summary>
            float Exposure(Vector2 p)
            {
                int open = 0;
                for (int r = 0; r < 16; r++)
                {
                    Vector2 d = Dir(r * 22.5f);
                    bool ok = true;
                    for (float s = 25f; s <= 150f && ok; s += 25f) ok = Hgt(p + d * s) < -1f;
                    if (ok) open++;
                }
                return open / 16f;
            }

            /// <summary>Water all the way along d from p (6 m out) to len, and its depth at the end.</summary>
            bool WaterRun(Vector2 p, Vector2 d, float len, out float endDepth)
            {
                endDepth = 0f;
                for (float s = 6f; s <= len; s += 4f)
                    if (Hgt(p + d * s) > -0.6f) return false;
                endDepth = -Hgt(p + d * len);
                return true;
            }

            /// <summary>Ground height and how flat it is round p (the spread of 5 samples r apart).</summary>
            float Ground(Vector2 p, float r, out float spread)
            {
                float h0 = Hgt(p), lo = h0, hi = h0;
                for (int i = 0; i < 4; i++)
                {
                    float h = Hgt(p + r * Dir(45f + 90f * i));
                    lo = Mathf.Min(lo, h);
                    hi = Mathf.Max(hi, h);
                }
                spread = hi - lo;
                return lo;
            }

            // ------------------------------------------------------------ clearances and committing

            bool ClearOfLandmarks(Vector2 c, float r, float gap)
            {
                foreach (LandmarkSpec s in _lms)
                    if ((s.Position - c).magnitude < s.radius + r + gap) return false;
                return true;
            }

            /// <summary>A solid thing in the water: clear of the legs, the marks, the hazards and the other landmarks.</summary>
            bool WaterClear(Vector2 c, float r)
            {
                if (KeepClearance(c, r) < 8f) return false;
                if (MarkClearance(c) < HazardMarkGap + r) return false;
                foreach (MarkSpec m in _map.marks) if ((m.Position - c).magnitude < r + 20f) return false;
                foreach (MarkSpec m in _lmMarks) if ((m.Position - c).magnitude < r + 12f) return false;
                foreach (RockClusterSpec h in _map.rockClusters) if ((h.center - c).magnitude < 1.25f * h.radius + r + 15f) return false;
                foreach (WhirlpoolSpec h in _map.whirlpools) if ((h.center - c).magnitude < h.radius + r + 25f) return false;
                foreach (BarrelFieldSpec h in _map.barrelFields)
                    if ((h.center - c).magnitude < 0.5f * Mathf.Sqrt(h.across * h.across + h.depth * h.depth) + r + 15f) return false;
                foreach (WhaleSpec h in _map.whales) if ((h.center - c).magnitude < h.loopRadius + r + 25f) return false;
                foreach (BoostPickupSpec h in _map.boostPickups) if ((h.position - c).magnitude < h.radius + r + 10f) return false;
                foreach (NpcRouteSpec h in _map.npcRoutes) if (SegDist(c, h.a, h.b) < h.turnRadius * h.scale + r + 15f) return false;
                return ClearOfLandmarks(c, r, 12f);
            }

            static string LabelOf(LandmarkKind k)
            {
                switch (k)
                {
                    case LandmarkKind.FishFarm: return "Fish farm";
                    case LandmarkKind.MooredBoat: return "Moored boat";
                    case LandmarkKind.BeachHuts: return "Beach huts";
                    case LandmarkKind.WindTurbine: return "Wind turbine";
                    case LandmarkKind.CargoShip: return "Cargo ship";
                }
                return k.ToString();
            }

            /// <summary>Adds a landmark (and its marks) if the course stays sailable round its solid parts.</summary>
            bool Commit(LandmarkSpec s, List<MarkSpec> marks = null)
            {
                bool solid = false;
                foreach (LandmarkPart p in s.parts) solid |= p.solid;
                bool near = s.x + s.radius > _lmGrid.xMin && s.x - s.radius < _lmGrid.xMax && s.z + s.radius > _lmGrid.yMin && s.z - s.radius < _lmGrid.yMax;
                if ((solid || marks != null) && near)
                {
                    bool[] before = _grid.Snapshot();
                    foreach (LandmarkPart p in s.parts)
                    {
                        if (!p.solid) continue;
                        if (p.round) _grid.StampCircle(p.Position, 0.5f * p.width + 2f);
                        else _grid.StampRect(p.Position, Dir(p.heading), 0.5f * p.length + 2f, 0.5f * p.width + 2f);
                    }
                    if (marks != null) foreach (MarkSpec m in marks) _grid.StampCircle(m.Position, MarkStampRadius(m.kind));
                    if (CheckCourse(_grid, _field, _plan, _map.startSlots) != null) { _grid.Restore(before); return false; }
                }
                int n;
                _lmCount.TryGetValue(s.kind, out n);
                _lmCount[s.kind] = ++n;
                s.id = LandmarkBuilder.KindName(s.kind) + "-" + n;
                s.x = Mathf.Round(s.x * 10f) / 10f;
                s.z = Mathf.Round(s.z * 10f) / 10f;
                s.radius = Mathf.Ceil(s.radius);
                if (s.seed == 0) s.seed = LSeed();
                _lms.Add(s);
                if (marks != null)
                {
                    _lmMarks.AddRange(marks);
                    foreach (MarkSpec m in marks) _lmMarkOwner.Add(_lms.Count - 1);
                }
                return true;
            }

            LandmarkSpec NewSpec(LandmarkKind k, Vector2 c, float heading)
            {
                return new LandmarkSpec { kind = k, x = c.x, z = c.y, heading = Mathf.Repeat(Mathf.Round(heading), 360f), seed = LSeed() };
            }

            static void Finish(LandmarkSpec s, List<LandmarkPart> parts)
            {
                s.parts = parts.ToArray();
                float r = 0f, top = 0f;
                foreach (LandmarkPart p in parts)
                {
                    float ext = 0.5f * Mathf.Sqrt(p.length * p.length + p.width * p.width);
                    r = Mathf.Max(r, (p.Position - s.Position).magnitude + ext);
                    top = Mathf.Max(top, p.y + p.height);
                }
                s.radius = Mathf.Max(s.radius, r + 1f);
                if (s.height <= 0f) s.height = Mathf.Round(top * 10f) / 10f;
            }

            // ------------------------------------------------------------ colours and words

            static readonly Color Red = new Color(0.78f, 0.1f, 0.08f);
            static readonly Color Green = new Color(0.1f, 0.45f, 0.22f);
            static readonly Color BlackC = new Color(0.08f, 0.08f, 0.09f);
            static readonly Color Yellow = new Color(0.95f, 0.78f, 0.1f);
            static readonly Color WhiteC = new Color(0.93f, 0.93f, 0.91f);

            static readonly Color[] WallPalette =
            {
                new Color(0.93f, 0.92f, 0.88f), new Color(0.92f, 0.86f, 0.7f), new Color(0.55f, 0.16f, 0.12f), new Color(0.85f, 0.7f, 0.35f),
                new Color(0.62f, 0.7f, 0.75f), new Color(0.72f, 0.7f, 0.66f),
            };
            static readonly string[] WallWords = { "white", "cream", "red", "yellow", "blue", "grey" };
            static readonly Color[] RoofPalette =
            {
                new Color(0.58f, 0.22f, 0.16f), new Color(0.24f, 0.25f, 0.27f), new Color(0.14f, 0.14f, 0.15f), new Color(0.4f, 0.3f, 0.22f),
            };
            static readonly Color[] HullPalette =
            {
                new Color(0.95f, 0.95f, 0.94f), new Color(0.95f, 0.95f, 0.94f), new Color(0.95f, 0.95f, 0.94f), new Color(0.1f, 0.16f, 0.32f),
                new Color(0.55f, 0.1f, 0.08f), new Color(0.12f, 0.3f, 0.2f), new Color(0.15f, 0.15f, 0.16f),
            };
            static readonly string[] HullWords = { "white", "white", "white", "blue", "red", "green", "black" };
            static readonly Color[] CoverPalette =
            {
                new Color(0.1f, 0.2f, 0.45f), new Color(0.85f, 0.8f, 0.68f), new Color(0.15f, 0.15f, 0.16f), new Color(0.6f, 0.12f, 0.1f),
            };

            // ------------------------------------------------------------ lighthouses and beacons

            bool IslandUsable(int i, float maxRadius)
            {
                Role r = _islandRole[i];
                if (r == Role.Groyne || r == Role.Sandbar || r == Role.Coast || r == Role.Frame) return false;
                IslandSpec s = _islands[i];
                return s.radius <= maxRadius && _lmArea.Contains(new Vector2(s.x, s.z));
            }

            /// <summary>The highest point found near an island's centre and its height.</summary>
            Vector2 IslandTop(IslandSpec s, out float top)
            {
                Vector2 c = new Vector2(s.x, s.z), best = c;
                top = Hgt(c);
                for (int i = 0; i < 24; i++)
                {
                    Vector2 q = c + new Vector2(LR(-1f, 1f), LR(-1f, 1f)) * (0.5f * s.radius);
                    float h = Hgt(q);
                    if (h > top) { top = h; best = q; }
                }
                return best;
            }

            bool PlaceLighthouse()
            {
                bool small = _setting == MapSetting.Lake;
                int v = small ? LPick(new[] { 0, 3, 5, 5 }) : LPick(new[] { 0, 0, 1, 1, 2, 3, 4 });
                float H = small ? LR(8f, 14f) : (v == 4 ? LR(12f, 20f) : LR(15f, 30f));
                Color accent = LChance(0.75f) ? Red : (LChance(0.5f) ? Green : BlackC);
                if (v == 2) accent = BlackC;
                Vector2 pos = Vector2.zero, n = Vector2.up;
                float ground = 0f;
                bool ok = false;
                // a small island or a rock, else a headland
                if (_islands.Count > 0 && LChance(_setting == MapSetting.Open ? 0.8f : 0.45f))
                {
                    for (int t = 0; t < 12 && !ok; t++)
                    {
                        int i = LRInt(0, _islands.Count - 1);
                        if (!IslandUsable(i, 60f)) continue;
                        float top;
                        Vector2 q = IslandTop(_islands[i], out top);
                        float spread;
                        Ground(q, 3f, out spread);
                        if (top < 1.2f || top > 45f || spread > 3.5f) continue;
                        if (!ClearOfLandmarks(q, 10f, 40f) || KeepClearance(q, 6f) < 0f) continue;
                        pos = q; ground = top; ok = true;
                        n = (q - new Vector2(_islands[i].x, _islands[i].z)).sqrMagnitude > 1f ? (q - new Vector2(_islands[i].x, _islands[i].z)).normalized : Dir(LR(0f, 360f));
                    }
                }
                for (int t = 0; t < 10 && !ok; t++)
                {
                    Vector2 p, nn;
                    if (!FindShore(_lmArea, out p, out nn)) continue;
                    if (Exposure(p + nn * 6f) < 0.45f) continue;
                    for (float s = 8f; s <= 40f && !ok; s += 6f)
                    {
                        Vector2 q = p - nn * s;
                        float spread, g = Ground(q, 4f, out spread);
                        if (g < 1.2f || g > 30f || spread > 3f) continue;
                        if (!ClearOfLandmarks(q, 10f, 40f) || KeepClearance(q, 6f) < 0f) continue;
                        pos = q; ground = g; n = nn; ok = true;
                    }
                }
                if (!ok) return false;
                float width = v == 5 ? LR(2.2f, 3f) : Mathf.Clamp(H * LR(0.24f, 0.32f), 3f, 7f);
                var s0 = NewSpec(LandmarkKind.Lighthouse, pos, Bearing(n));
                s0.variant = v;
                s0.accent = accent;
                s0.main = v == 4 ? LPick(new[] { new Color(0.6f, 0.58f, 0.54f), new Color(0.72f, 0.68f, 0.6f), new Color(0.5f, 0.47f, 0.43f) }) : WhiteC;
                var parts = new List<LandmarkPart> { new LandmarkPart(0, pos, ground, 0f, width, width, H, false, true) };
                if ((v == 0 || v == 3 || v == 4) && LChance(0.5f))
                {
                    Vector2 side = RightOf(n) * (LChance(0.5f) ? 1f : -1f);
                    Vector2 hp = pos + side * (0.5f * width + 7f) - n * 3f;
                    float spread, g = Ground(hp, 5f, out spread);
                    if (g > 0.8f && spread < 3f)
                        parts.Add(new LandmarkPart(0, hp, g, Bearing(side), LR(7f, 10f), LR(5f, 6.5f), LR(2.6f, 3.2f), false));
                }
                string col = ColourWord(accent);
                string[] words =
                {
                    "white lighthouse with " + col + " bands", col + " and white striped lighthouse", "black and white striped lighthouse",
                    "white lighthouse with a " + col + " top", "stone lighthouse", "small " + col + " lighthouse",
                };
                s0.description = words[v];
                Finish(s0, parts);
                s0.height = Mathf.Round((ground + H + 4.5f) * 10f) / 10f;
                return Commit(s0);
            }

            static string ColourWord(Color c)
            {
                if (c == Red) return "red";
                if (c == Green) return "green";
                if (c == BlackC) return "black";
                if (c == Yellow) return "yellow";
                return "white";
            }

            bool PlaceBeacon()
            {
                Color[][] pairs =
                {
                    new[] { BlackC, Yellow }, new[] { Red, WhiteC }, new[] { Green, WhiteC }, new[] { BlackC, Red }, new[] { Yellow, BlackC },
                };
                Color[] pc = LPick(pairs);
                float h = LR(5f, 9f);
                Vector2 pos = Vector2.zero;
                float baseY = 0f;
                bool onRock = false, ok = false;
                // on a rock (a small island), else on a shoal off the shore
                for (int t = 0; t < 12 && !ok; t++)
                {
                    if (_islands.Count == 0) break;
                    int i = LRInt(0, _islands.Count - 1);
                    if (!IslandUsable(i, 16f)) continue;
                    float top;
                    Vector2 q = IslandTop(_islands[i], out top);
                    if (top < 0.5f || top > 14f || !ClearOfLandmarks(q, 3f, 30f) || KeepClearance(q, 3f) < 0f) continue;
                    pos = q; baseY = top; onRock = ok = true;
                }
                for (int t = 0; t < 300 && !ok; t++)
                {
                    Vector2 q = RandIn(_lmArea);
                    float y = Hgt(q);
                    if (y < -2.5f || y > -0.8f) continue;
                    if (!WaterClear(q, 3f)) continue;
                    pos = q; ok = true;
                }
                if (!ok) return false;
                var s = NewSpec(LandmarkKind.Beacon, pos, 0f);
                s.main = pc[0];
                s.accent = pc[1];
                s.description = ColourWord(pc[0]) + " and " + ColourWord(pc[1]) + " beacon";
                var parts = new List<LandmarkPart> { new LandmarkPart(0, pos, baseY, 0f, 3.4f, 3.4f, h, !onRock, true) };
                Finish(s, parts);
                return Commit(s);
            }

            // ------------------------------------------------------------ piers, marinas, breakwaters

            /// <summary>A shore for something built out into the water: low bank, exposure in range.</summary>
            bool LowShore(float minExp, float maxExp, out Vector2 p, out Vector2 n)
            {
                for (int t = 0; t < 8; t++)
                {
                    if (!FindShore(_lmArea, out p, out n)) continue;
                    float bank = Hgt(p - n * 5f);
                    if (bank < 0.2f || bank > 3.5f) continue;
                    float e = Exposure(p + n * 6f);
                    if (e < minExp || e > maxExp) continue;
                    return true;
                }
                p = n = Vector2.zero;
                return false;
            }

            bool PlacePier()
            {
                Vector2 p, n;
                if (!LowShore(0.15f, 0.9f, out p, out n)) return false;
                bool concrete = _setting == MapSetting.Coast && LChance(0.35f);
                float L = LR(22f, 85f) * (_setting == MapSetting.Coast ? 1f : 0.8f);
                float depth;
                if (!WaterRun(p, n, L + 4f, out depth) || depth < 1.2f) return false;
                float W = concrete ? LR(3.5f, 6f) : LR(1.8f, 3.2f);
                bool tHead = L > 35f && LChance(0.4f);
                float tLen = tHead ? LR(10f, 22f) : 0f;
                Vector2 c = p + n * (0.5f * L - 2f);
                if (!WaterClear(p + n * (0.5f * L + 3f), 0.5f * L + 0.5f * tLen + 4f)) return false;
                float deckY = LR(1.2f, 1.8f);
                var s = NewSpec(LandmarkKind.Pier, c, Bearing(n));
                s.variant = concrete ? 1 : 0;
                s.description = concrete ? "concrete pier" : L < 40f ? "wooden jetty" : "wooden pier";
                float hd = Bearing(n);
                var parts = new List<LandmarkPart> { new LandmarkPart(0, c, deckY, hd, L + 2f, W, 0.4f, true) };
                Vector2 end = p + n * (L - 1f);
                if (tHead) parts.Add(new LandmarkPart(1, end + n * (0.5f * W), deckY, hd + 90f, W + 1f, tLen, 0.4f, true));
                int boats = LRInt(0, L > 40f ? 3 : 1);
                for (int b = 0; b < boats; b++)
                {
                    float bl = LR(4.5f, 8.5f), side = LChance(0.5f) ? 1f : -1f;
                    Vector2 bp = p + n * LR(0.35f * L, L - 0.6f * bl) + RightOf(n) * side * (0.5f * W + 0.2f * bl + 0.9f);
                    if (Hgt(bp) > -1f) continue;
                    parts.Add(new LandmarkPart(LChance(0.5f) ? 2 : 3, bp, 0f, hd + (LChance(0.5f) ? 0f : 180f), bl, 0.4f * bl, 1f, true));
                }
                Finish(s, parts);
                return Commit(s);
            }

            bool PlaceMarina()
            {
                Vector2 p, n;
                if (!LowShore(0.1f, 0.7f, out p, out n)) return false;
                float L = LR(45f, 110f), finger = LR(8f, 11f), Wm = LR(2.4f, 3.2f), pitch = LR(6.5f, 8f);
                float depth;
                if (!WaterRun(p, n, L + 2f * finger, out depth) || depth < 2f) return false;
                Vector2 t = RightOf(n);
                if (!WaterRun(p + t * (finger + 3f), n, L, out depth) || !WaterRun(p - t * (finger + 3f), n, L, out depth)) return false;
                Vector2 c = p + n * (0.5f * L);
                if (!WaterClear(c, 0.5f * L + finger + 8f)) return false;
                float hd = Bearing(n);
                var s = NewSpec(LandmarkKind.Marina, c, hd);
                s.variant = LChance(0.4f) ? 1 : 0;
                s.description = "marina";
                var parts = new List<LandmarkPart> { new LandmarkPart(0, p + n * (0.5f * L - 2f), 0f, hd, L + 4f, Wm, 0.35f, true) };
                int sails = 0, all = 0;
                for (int side = -1; side <= 1; side += 2)
                {
                    float off = 0.5f * Wm + 0.5f * finger;
                    for (float z = 10f; z <= L - 1f; z += pitch)
                    {
                        parts.Add(new LandmarkPart(1, p + n * z + t * (side * off), 0f, hd, 0.9f, finger, 0.35f, false) { heading = hd + 90f, length = finger, width = 0.9f });
                        float zb = z + 0.5f * pitch;
                        if (zb > L - 2f || !LChance(0.75f)) continue;
                        float bl = Mathf.Min(finger + LR(-1f, 2f), pitch * 2.6f);
                        bool sail = LChance(0.7f);
                        sails += sail ? 1 : 0; all++;
                        float bh = hd + 90f * side + (LChance(0.5f) ? 0f : 180f);
                        parts.Add(new LandmarkPart(sail ? 2 : 3, p + n * zb + t * (side * (0.5f * Wm + 0.5f * bl + 0.3f)), 0f, bh, bl, 0.36f * bl, 1f, false));
                    }
                    // the fingers and boats on this side, as one solid block
                    parts.Add(new LandmarkPart(9, p + n * (0.5f * L + 4f) + t * (side * (0.5f * Wm + 0.5f * finger + 1f)), 0f, hd, L - 6f, finger + 3f, 0f, true));
                }
                Finish(s, parts);
                s.height = Mathf.Round(1.3f * finger * 1.25f);
                return Commit(s);
            }

            bool PlaceBreakwater()
            {
                Vector2 p, n;
                if (!LowShore(0.35f, 1f, out p, out n)) return false;
                float L = LR(60f, 170f), crest = LR(2.2f, 4f), Wt = LR(3f, 5f);
                float Ww = Wt + 2f * crest * 1.4f;              // at the waterline
                Vector2 d1 = Dir(Bearing(n) + LR(-30f, 30f));
                float l1 = L * LR(0.55f, 0.75f), l2 = L - l1;
                Vector2 d2 = Dir(Bearing(d1) + (LChance(0.5f) ? 1f : -1f) * LR(20f, 50f));
                float depth;
                if (!WaterRun(p, d1, l1, out depth)) return false;
                Vector2 k = p + d1 * l1;
                if (!WaterRun(k, d2, l2, out depth) || depth < 2f) return false;
                if (!WaterClear(p + d1 * (0.5f * l1), 0.5f * l1 + Ww) || !WaterClear(k + d2 * (0.5f * l2), 0.5f * l2 + Ww)) return false;
                var s = NewSpec(LandmarkKind.Breakwater, k, Bearing(d1));
                bool red = LChance(0.5f);
                s.accent = red ? Red : Green;
                s.main = LPick(new[] { new Color(0.48f, 0.47f, 0.45f), new Color(0.55f, 0.52f, 0.48f), new Color(0.42f, 0.4f, 0.38f) });
                s.description = "breakwater with a " + (red ? "red" : "green") + " light";
                float wb = Wt + 2f * (crest + 4f) * 1.4f;
                var parts = new List<LandmarkPart>
                {
                    new LandmarkPart(0, p + d1 * (0.5f * l1 - 3f), crest, Bearing(d1), l1 + 6f, wb, 0f, false),
                    new LandmarkPart(0, k + d2 * (0.5f * l2), crest, Bearing(d2), l2, wb, 0f, false),
                    new LandmarkPart(1, k + d2 * (l2 - 1f), crest, 0f, 2.6f, 2.6f, LR(5f, 7f), false),
                    new LandmarkPart(9, p + d1 * (0.5f * l1), 0f, Bearing(d1), l1 + 2f * crest, Ww, 0f, true),
                    new LandmarkPart(9, k + d2 * (0.5f * l2), 0f, Bearing(d2), l2 + 2f * crest * 1.4f, Ww, 0f, true),
                };
                Finish(s, parts);
                s.height = Mathf.Round(crest + parts[2].height + 2f);
                return Commit(s);
            }

            // ------------------------------------------------------------ fish farms and moorings

            bool PlaceFishFarm()
            {
                bool lake = _setting == MapSetting.Lake;
                for (int t = 0; t < 150; t++)
                {
                    Vector2 c = RandIn(_lmArea);
                    if (Hgt(c) > (lake ? -6f : -9f)) continue;
                    float exp = Exposure(c);
                    if (exp > (_setting == MapSetting.Open ? 0.95f : 0.85f)) continue;   // near some shore
                    float hd = LR(0f, 180f);
                    Vector2 a = Dir(hd), b = RightOf(a);
                    int nx = LRInt(2, lake ? 5 : 4), nz = 2;
                    float D = lake ? LR(10f, 14f) : LR(20f, 32f);
                    float pitch = lake ? D : D * LR(1.35f, 1.6f);
                    float halfA = 0.5f * nx * pitch, halfB = 0.5f * nz * pitch;
                    float barge = lake ? 0f : LR(18f, 26f);
                    float reach = Mathf.Sqrt((halfA + barge + 10f) * (halfA + barge + 10f) + halfB * halfB) + 20f;
                    if (!WaterClear(c, reach)) continue;
                    bool deep = true;
                    for (int i = 0; i < 8 && deep; i++) deep = Hgt(c + Dir(i * 45f) * reach) < -4f;
                    if (!deep) continue;
                    var s = NewSpec(LandmarkKind.FishFarm, c, hd);
                    s.main = LPick(new[] { new Color(0.15f, 0.35f, 0.25f), new Color(0.15f, 0.25f, 0.45f), new Color(0.35f, 0.37f, 0.4f) });
                    s.accent = LPick(new[] { new Color(0.85f, 0.85f, 0.82f), new Color(0.3f, 0.5f, 0.35f), new Color(0.75f, 0.6f, 0.25f) });
                    s.description = "fish farm";
                    s.variant = lake ? 1 : 0;
                    var parts = new List<LandmarkPart>();
                    for (int i = 0; i < nx; i++)
                        for (int j = 0; j < nz; j++)
                        {
                            Vector2 q = c + a * ((i + 0.5f) * pitch - halfA) + b * ((j + 0.5f) * pitch - halfB);
                            parts.Add(lake ? new LandmarkPart(2, q, 0f, hd, D, D, 1.5f, true) : new LandmarkPart(0, q, 0f, hd, D + 1.4f, D + 1.4f, 1.2f, true, true));
                        }
                    if (lake) parts.Add(new LandmarkPart(3, c + a * (halfA + 6f), 0f, hd, 12f, 1.4f, 0.4f, true) { heading = hd + 90f, length = 12f, width = 1.4f });
                    else parts.Add(new LandmarkPart(1, c + a * (halfA + 0.5f * barge + 12f), 0f, hd + 90f, barge, 0.45f * barge, 11f, true));
                    float ext = halfA + (lake ? 12f : barge + 12f) + 15f;
                    var marks = new List<MarkSpec>();
                    int fn = (_lmCount.ContainsKey(LandmarkKind.FishFarm) ? _lmCount[LandmarkKind.FishFarm] : 0) + 1;
                    int k = 0;
                    foreach (float sa in new[] { -1f, 1f })
                        foreach (float sb in new[] { -1f, 1f })
                        {
                            Vector2 q = c + a * (sa > 0f ? ext : -(halfA + 15f)) + b * (sb * (halfB + 15f));
                            marks.Add(new MarkSpec("ff-" + fn + "-" + (++k), MarkKind.SpecialMark, Mathf.Round(q.x * 10f) / 10f, Mathf.Round(q.y * 10f) / 10f, "Fish farm marker"));
                        }
                    Finish(s, parts);
                    s.radius = Mathf.Max(s.radius, reach);
                    if (Commit(s, marks)) return true;
                }
                return false;
            }

            /// <summary>How many of 16 directions from a water point meet land within 250 m (a bay: many).</summary>
            int Shelter(Vector2 p)
            {
                int n = 0;
                for (int r = 0; r < 16; r++)
                {
                    Vector2 d = Dir(r * 22.5f);
                    for (float s = 20f; s <= 250f; s += 20f)
                        if (Hgt(p + d * s) > 0f) { n++; break; }
                }
                return n;
            }

            /// <summary>A group of boats on moorings in a sheltered spot near a shore.</summary>
            bool PlaceMoorings()
            {
                for (int t = 0; t < 120; t++)
                {
                    Vector2 c = RandIn(_lmArea);
                    float h = Hgt(c);
                    if (h > -2f || h < -14f) continue;
                    if (Shelter(c) < 6) continue;
                    int want = LRInt(3, 9);
                    float hd = LR(0f, 360f);
                    Vector2 a = Dir(hd), b = RightOf(a);
                    int placed = 0;
                    for (int i = 0; i < want * 3 && placed < want; i++)
                    {
                        Vector2 q = c + a * LR(-70f, 70f) + b * LR(-45f, 45f);
                        float bl = LR(6f, 12f);
                        float r = 3f + bl;
                        bool deep = Hgt(q) < -1.8f;
                        for (int k = 0; k < 8 && deep; k++) deep = Hgt(q + Dir(k * 45f) * r) < -1.2f;
                        if (!deep || !WaterClear(q, r)) continue;
                        bool sail = LChance(0.65f);
                        int hi = Mathf.Min(HullPalette.Length - 1, (int)(_lr.Next01() * HullPalette.Length));
                        var s = NewSpec(LandmarkKind.MooredBoat, q, _wind);
                        s.main = HullPalette[hi];
                        s.accent = LPick(CoverPalette);
                        s.variant = sail ? 0 : 1;
                        s.description = HullWords[hi] + (sail ? " sailboat on a mooring" : " motorboat on a mooring");
                        var parts = new List<LandmarkPart> { new LandmarkPart(sail ? 0 : 1, q, 0f, _wind, bl, 2f * r, sail ? 1.3f * bl + 1.5f : 2.5f, true, true) };
                        Finish(s, parts);
                        int mn = (_lmCount.ContainsKey(LandmarkKind.MooredBoat) ? _lmCount[LandmarkKind.MooredBoat] : 0) + 1;
                        var marks = new List<MarkSpec> { new MarkSpec("moor-" + mn, MarkKind.Mooring, Mathf.Round(q.x * 10f) / 10f, Mathf.Round(q.y * 10f) / 10f, "Mooring") };
                        // the landmark stands at its mooring: the boat lies downwind of it, inside the circle
                        if (Commit(s, marks)) placed++;
                    }
                    if (placed > 0) return true;
                }
                return false;
            }

            // ------------------------------------------------------------ buildings

            /// <summary>A building site: ground height under a footprint L x W turned to heading, if flat enough.</summary>
            bool Site(Vector2 c, float heading, float L, float W, out float y)
            {
                Vector2 a = Dir(heading), b = RightOf(a);
                float lo = float.MaxValue, hi = float.MinValue;
                for (int i = 0; i < 5; i++)
                {
                    Vector2 q = i == 4 ? c : c + a * (((i & 1) == 0 ? -0.5f : 0.5f) * L) + b * (((i & 2) == 0 ? -0.5f : 0.5f) * W);
                    float h = Hgt(q);
                    lo = Mathf.Min(lo, h);
                    hi = Mathf.Max(hi, h);
                }
                y = lo;
                return lo > 0.6f && hi - lo < 2.2f;
            }

            LandmarkPart HousePart(Vector2 q, float heading, float y)
            {
                float L = LR(7f, 13f), W = LR(5f, 8f), H = LChance(0.4f) ? LR(4.8f, 6.2f) : LR(2.7f, 3.8f);
                return new LandmarkPart(0, q, y, heading, L, W, H, false);
            }

            bool PlaceVillage()
            {
                for (int t = 0; t < 8; t++)
                {
                    Vector2 p, n;
                    if (!FindShore(_lmArea, out p, out n)) continue;
                    Vector2 c = p - n * LR(30f, 110f);
                    float spread, g = Ground(c, 20f, out spread);
                    if (g < 1f || g > 30f || spread > 8f) continue;
                    if (!ClearOfLandmarks(c, 60f, 15f)) continue;
                    Vector2 street = RightOf(n);
                    float baseH = Bearing(n);
                    int want = LRInt(4, 12);
                    var parts = new List<LandmarkPart>();
                    for (int i = 0; i < want * 4 && parts.Count < want; i++)
                    {
                        Vector2 q = c + street * LR(-70f, 70f) + n * LR(-40f, 40f);
                        float hd = baseH + (LChance(0.5f) ? 0f : 90f) + LR(-12f, 12f);
                        LandmarkPart hp = HousePart(q, hd, 0f);
                        float y;
                        if (!Site(q, hd, hp.length + 2f, hp.width + 2f, out y)) continue;
                        bool free = true;
                        foreach (LandmarkPart o in parts) free &= (o.Position - q).magnitude > 0.5f * (o.length + hp.length) + 4f;
                        if (!free) continue;
                        hp.y = y;
                        parts.Add(hp);
                    }
                    if (parts.Count < 3) continue;
                    int wi = (int)(_lr.Next01() * WallPalette.Length) % WallPalette.Length;
                    var s = NewSpec(LandmarkKind.Village, c, baseH);
                    s.main = WallPalette[wi];
                    s.accent = LPick(RoofPalette);
                    s.description = "village";
                    Finish(s, parts);
                    if (!Commit(s)) continue;
                    if (LChance(_setting == MapSetting.Open ? 0.3f : 0.55f)) PlaceChurch(c, n);
                    return true;
                }
                return false;
            }

            void PlaceChurch(Vector2 c, Vector2 n)
            {
                for (int t = 0; t < 20; t++)
                {
                    Vector2 q = c + RightOf(n) * LR(-60f, 60f) - n * LR(10f, 70f);
                    float hd = Bearing(n) + LR(-20f, 20f) + (LChance(0.5f) ? 90f : 0f);
                    float L = LR(16f, 24f), W = LR(8f, 11f), T = LR(4f, 5.5f);
                    float y;
                    if (!Site(q, hd, L + T + 2f, W + 2f, out y)) continue;
                    // clear of the village's houses
                    LandmarkSpec v = _lms[_lms.Count - 1];
                    bool free = true;
                    foreach (LandmarkPart o in v.parts) free &= (o.Position - q).magnitude > 0.5f * (o.length + L + T) + 3f;
                    if (!free) continue;
                    Vector2 a = Dir(hd);
                    var s = NewSpec(LandmarkKind.Church, q, hd);
                    s.variant = LRInt(0, 2);
                    s.main = LPick(new[] { new Color(0.93f, 0.92f, 0.88f), new Color(0.62f, 0.58f, 0.52f), new Color(0.6f, 0.3f, 0.22f) });
                    s.accent = LPick(new[] { new Color(0.24f, 0.25f, 0.27f), new Color(0.55f, 0.2f, 0.15f) });
                    s.description = "church";
                    float th = LR(14f, 26f);
                    var parts = new List<LandmarkPart>
                    {
                        new LandmarkPart(0, q + a * (0.5f * T), y, hd, L, W, LR(6f, 8.5f), false),
                        new LandmarkPart(1, q - a * (0.5f * L - 0.2f * T), y, hd, T, T, th, false),
                    };
                    Finish(s, parts);
                    s.height = Mathf.Round(y + th * (s.variant == 2 ? 1.55f : 1.82f));
                    if (Commit(s)) return;
                }
            }

            bool PlaceHouse()
            {
                for (int t = 0; t < 8; t++)
                {
                    Vector2 p, n;
                    if (!FindShore(_lmArea, out p, out n)) continue;
                    Vector2 q = p - n * LR(14f, 70f);
                    float hd = Bearing(n) + LR(-15f, 15f) + (LChance(0.3f) ? 90f : 0f);
                    LandmarkPart hp = HousePart(q, hd, 0f);
                    float y;
                    if (!Site(q, hd, hp.length + 2f, hp.width + 2f, out y)) continue;
                    if (!ClearOfLandmarks(q, 10f, 25f)) continue;
                    hp.y = y;
                    int wi = (int)(_lr.Next01() * WallPalette.Length) % WallPalette.Length;
                    var s = NewSpec(LandmarkKind.House, q, hd);
                    s.main = WallPalette[wi];
                    s.accent = LPick(RoofPalette);
                    s.description = WallWords[wi] + " house";
                    var parts = new List<LandmarkPart> { hp };
                    if (LChance(0.4f))   // a shed beside it
                    {
                        Vector2 sp = q + RightOf(Dir(hd)) * (0.5f * hp.width + 5f);
                        float sy;
                        if (Site(sp, hd, 5f, 4f, out sy)) parts.Add(new LandmarkPart(0, sp, sy, hd, LR(3.5f, 5f), LR(3f, 3.8f), LR(2.1f, 2.6f), false));
                    }
                    Finish(s, parts);
                    if (Commit(s)) return true;
                }
                return false;
            }

            bool PlaceBoathouse()
            {
                for (int t = 0; t < 8; t++)
                {
                    Vector2 p, n;
                    if (!LowShore(0f, 0.75f, out p, out n)) continue;
                    if (Hgt(p - n * 6f) > 1.8f) continue;
                    float L = LR(8f, 12f), W = LR(4.5f, 7f);
                    Vector2 c = p + n * (0.2f * L);
                    float depth;
                    if (!WaterRun(p, n, 0.7f * L + 6f, out depth) || !WaterClear(c, 0.5f * L + 2f)) continue;
                    float hd = Bearing(n);
                    bool red = LChance(0.6f);
                    var s = NewSpec(LandmarkKind.Boathouse, c, hd);
                    s.main = red ? new Color(0.55f, 0.16f, 0.12f) : new Color(0.5f, 0.38f, 0.26f);
                    s.accent = LPick(RoofPalette);
                    s.description = red ? "red boathouse" : "wooden boathouse";
                    var parts = new List<LandmarkPart> { new LandmarkPart(1, c, 0.3f, hd, L, W, LR(2.6f, 3.4f), true) };
                    Finish(s, parts);
                    if (Commit(s)) return true;
                }
                return false;
            }

            /// <summary>A row of beach huts above a sandy shore (sandy land, or a sandy island).</summary>
            bool PlaceBeachHuts()
            {
                Rect area = _lmArea;
                if (_map.land == null || _map.land.kind != IslandKind.Sandy)
                {
                    var sandy = new List<int>();
                    for (int i = 0; i < _islands.Count; i++)
                        if (_islands[i].kind == IslandKind.Sandy && _islands[i].radius > 25f && IslandUsable(i, 1e5f)) sandy.Add(i);
                    if (sandy.Count == 0) return false;
                    IslandSpec isl = _islands[sandy[LRInt(0, sandy.Count - 1)]];
                    float r = isl.radius * isl.stretch + 30f;
                    area = Rect.MinMaxRect(isl.x - r, isl.z - r, isl.x + r, isl.z + r);
                }
                for (int t = 0; t < 10; t++)
                {
                    Vector2 p, n;
                    if (!FindShore(area, out p, out n)) continue;
                    Vector2 tg = RightOf(n);
                    float back = LR(8f, 16f), pitch = LR(3.2f, 4.2f);
                    int want = LRInt(4, 10);
                    float hd = Bearing(n);
                    var parts = new List<LandmarkPart>();
                    for (int i = 0; i < want; i++)
                    {
                        Vector2 q = p - n * back + tg * ((i - 0.5f * (want - 1)) * pitch);
                        float y;
                        if (!Site(q, hd, 2.6f, 2.4f, out y) || y > 4f) { if (parts.Count >= 3) break; parts.Clear(); continue; }
                        parts.Add(new LandmarkPart(2, q, y, hd, 2.4f, 2.2f, 2.1f, false));
                    }
                    if (parts.Count < 3 || !ClearOfLandmarks(p - n * back, 0.5f * want * pitch, 15f)) continue;
                    var s = NewSpec(LandmarkKind.BeachHuts, p - n * back, hd);
                    s.main = new Color(0.9f, 0.2f, 0.18f);
                    s.accent = WhiteC;
                    s.description = "row of beach huts";
                    Finish(s, parts);
                    if (Commit(s)) return true;
                }
                return false;
            }

            // ------------------------------------------------------------ the river's bridges

            bool PlaceBridge()
            {
                if (_rp == null) return false;
                for (int t = 0; t < 30; t++)
                {
                    int i = LRInt(2, _rp.Length - 3);
                    Vector2 c = _rp[i];
                    float near = float.MaxValue;
                    foreach (Vector2 q in _plan.points) near = Mathf.Min(near, (q - c).magnitude);
                    if (near < 650f || near > 1700f) continue;
                    if (KeepClearance(c, _rhw[i] + 60f) < 0f) continue;
                    Vector2 nrm = RNormal(i);
                    if (Hgt(c) > -1f) continue;
                    // the banks either side
                    Vector2 bl = Vector2.zero, br = Vector2.zero;
                    bool fl = false, fr = false;
                    for (float u = 4f; u < 3f * _rhw[i] + 80f; u += 2f)
                    {
                        if (!fl && Hgt(c + nrm * u) > 0.5f) { bl = c + nrm * u; fl = true; }
                        if (!fr && Hgt(c - nrm * u) > 0.5f) { br = c - nrm * u; fr = true; }
                    }
                    if (!fl || !fr) continue;
                    Vector2 mid = 0.5f * (bl + br), across = (bl - br).normalized;
                    float span = (bl - br).magnitude;
                    if (span < 20f || !ClearOfLandmarks(mid, 0.5f * span + 70f, 30f)) continue;
                    float gl = Mathf.Max(0f, Hgt(bl + across * 4f)), gr = Mathf.Max(0f, Hgt(br - across * 4f));
                    float deck = Mathf.Max(gl, gr) + LR(5f, 11f);
                    float W = LR(8f, 14f);
                    float hd = Bearing(across);
                    var s = NewSpec(LandmarkKind.Bridge, mid, hd);
                    s.variant = LRInt(0, 2);
                    s.main = s.variant == 2 ? new Color(0.58f, 0.52f, 0.45f) : new Color(0.64f, 0.63f, 0.6f);
                    s.accent = LPick(new[] { new Color(0.25f, 0.4f, 0.3f), new Color(0.45f, 0.47f, 0.5f), new Color(0.55f, 0.15f, 0.12f) });
                    s.description = s.variant == 1 ? "steel bridge" : s.variant == 2 ? "stone bridge" : "bridge";
                    var parts = new List<LandmarkPart> { new LandmarkPart(0, mid, deck, hd, span + 8f, W, 1.2f, false) };
                    int piers = Mathf.FloorToInt(span / LR(35f, 60f));
                    for (int k = 1; k <= piers; k++)
                    {
                        Vector2 q = Vector2.Lerp(br, bl, k / (piers + 1f));
                        if (Hgt(q) > -0.5f) continue;
                        parts.Add(new LandmarkPart(1, q, deck, hd, LR(2.5f, 4f), LR(2.5f, 4f), 0f, true, true));
                    }
                    foreach (float side in new[] { 1f, -1f })
                    {
                        Vector2 bank = side > 0f ? bl + across * 4f : br - across * 4f;
                        Vector2 outw = across * side;
                        float len = LR(35f, 60f);
                        float far = Mathf.Max(0f, Hgt(bank + outw * len));
                        parts.Add(new LandmarkPart(3, bank, deck, hd, 6f, W + 1f, 0f, false));
                        parts.Add(new LandmarkPart(2, bank + outw * (0.5f * len + 3f), deck, Bearing(-outw), len, W, far, false));
                    }
                    Finish(s, parts);
                    s.height = Mathf.Round(deck + (s.variant == 1 ? 7f : 1.2f));
                    if (Commit(s)) return true;
                }
                return false;
            }

            // ------------------------------------------------------------ far out

            bool PlaceTurbines()
            {
                Rect course = PointBounds(_plan.points);
                Vector2 cc = course.center;
                for (int t = 0; t < 20; t++)
                {
                    Vector2 o = cc + Dir(LR(0f, 360f)) * LR(800f, 1700f);
                    if (_map.land != null && _landField.LandWater(o.x, o.y) < 500f) continue;
                    Vector2 d = Dir(LR(0f, 180f));
                    int want = LRInt(3, 7);
                    float pitch = LR(320f, 450f), hub = LR(85f, 110f), rotor = LR(110f, 150f);
                    int placed = 0;
                    for (int i = 0; i < want; i++)
                    {
                        Vector2 q = o + d * ((i - 0.5f * (want - 1)) * pitch);
                        if (Hgt(q) > -8f || KeepClearance(q, 80f) < 0f || MarkClearance(q) < 450f || !ClearOfLandmarks(q, 80f, 40f)) continue;
                        if ((_map.land != null && _landField.LandWater(q.x, q.y) < 300f) || Exposure(q) < 1f) continue;   // well out, open water all round
                        var s = NewSpec(LandmarkKind.WindTurbine, q, _wind);
                        s.description = "wind turbine";
                        var parts = new List<LandmarkPart> { new LandmarkPart(0, q, 0f, _wind, rotor, 6.6f, hub, true, true) };
                        Finish(s, parts);
                        s.radius = Mathf.Ceil(0.5f * rotor + 6f);
                        s.height = Mathf.Round(hub + 0.5f * rotor);
                        if (Commit(s)) placed++;
                    }
                    if (placed > 0) return true;
                }
                return false;
            }

            bool PlaceShip()
            {
                Rect course = PointBounds(_plan.points);
                Vector2 cc = course.center;
                for (int t = 0; t < 30; t++)
                {
                    Vector2 c = cc + Dir(LR(0f, 360f)) * LR(700f, 1900f);
                    if (_map.land != null && _landField.LandWater(c.x, c.y) < 350f) continue;
                    float L = LR(110f, 210f), B = L * LR(0.14f, 0.17f);
                    float hd = _wind + LR(-15f, 15f);
                    if (Hgt(c) > -10f || KeepClearance(c, 0.5f * L + 60f) < 0f || MarkClearance(c) < 400f || !ClearOfLandmarks(c, 0.5f * L, 60f)) continue;
                    bool deep = true;
                    for (int k = -1; k <= 1 && deep; k += 2) deep = Hgt(c + Dir(hd) * (0.5f * L * k)) < -8f;
                    if (!deep) continue;
                    int v = LPick(new[] { 0, 0, 0, 1, 1, 2 });
                    Color[] hulls = { new Color(0.1f, 0.1f, 0.11f), new Color(0.1f, 0.16f, 0.32f), new Color(0.45f, 0.1f, 0.08f), new Color(0.13f, 0.28f, 0.2f), new Color(0.35f, 0.4f, 0.46f) };
                    string[] hw = { "black", "blue", "red", "green", "grey" };
                    int hi = Mathf.Min(hulls.Length - 1, (int)(_lr.Next01() * hulls.Length));
                    var s = NewSpec(LandmarkKind.CargoShip, c, hd);
                    s.variant = v;
                    s.main = hulls[hi];
                    s.accent = LPick(new[] { new Color(0.8f, 0.6f, 0.15f), new Color(0.7f, 0.12f, 0.1f), new Color(0.2f, 0.35f, 0.6f), new Color(0.9f, 0.9f, 0.88f) });
                    s.description = hw[hi] + (v == 0 ? " container ship" : v == 1 ? " bulk carrier" : " tanker");
                    float F = LR(6f, 10f);
                    var parts = new List<LandmarkPart> { new LandmarkPart(0, c, 0f, hd, L, B, F, true) };
                    Finish(s, parts);
                    s.height = Mathf.Round(F + 30f);
                    if (Commit(s)) return true;
                }
                return false;
            }
        }
    }
}
