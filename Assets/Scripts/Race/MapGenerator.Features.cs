using System;
using System.Collections.Generic;
using UnityEngine;

namespace SailSim
{
    public static partial class MapGenerator
    {
        sealed partial class Builder
        {
            // what the scenery code noted on the way (geometry it had decided, no draws of its own)
            int _lakeArmFrom = -1;                                   // MakeLake: the first basin that is an arm or bay
            float[] _pendingCrescent;                                // Feature(): a crescent's centre x, z, radius, first bearing, span, blob radius
            List<Vector3> _pendingArms;                              // Feature(): a peninsula's arms (bearing, tip x, tip z)
            readonly Dictionary<int, float[]> _crescentOf = new Dictionary<int, float[]>();
            readonly Dictionary<int, List<Vector3>> _armsOf = new Dictionary<int, List<Vector3>>();

            /// <summary>Called by PlaceIslands when a piece of scenery went in (group _groups - 1): keeps what Feature() noted.</summary>
            void NoteGroupShape(Role role)
            {
                int g = _groups - 1;
                if (role == Role.Crescent && _pendingCrescent != null) _crescentOf[g] = _pendingCrescent;
                if (role == Role.Peninsula && _pendingArms != null) _armsOf[g] = _pendingArms;
                _pendingCrescent = null;
                _pendingArms = null;
            }

            // ------------------------------------------------------------ the features

            /// <summary>One feature while it is being made: its spec, and what its description is made from.</summary>
            sealed class Feat
            {
                public MapFeatureSpec s;
                public string place;          // "north-east of the start", "downstream of the start", "" (needs none)
                public float dist;            // for ordinals: from the start (or along the river)
                public bool river;            // ordinals "first, second" along the river rather than "nearest"
                public bool fixedText;        // description already final
                public List<Vector2> ring;    // outline (for passages)
                public float length;
                public Feat memberOf;          // an island of a chain or crescent: its group
            }

            List<Feat> _feats;
            Vector2 _fStart;
            int _rStart;                       // river: the centre-line index nearest the start

            /// <summary>
            /// The natural places of the map, named for instructions (RaceMapDefinition.features): the lake, its arms and
            /// points, the coast, its bays, headlands and inlets, the river, its bends, side arms, sandbars and groyne
            /// fields, the islands and groups of rocks, and the passages between them. Pure geometry of what was decided:
            /// no random draws, so the map is the one it was without them.
            /// </summary>
            void RecordFeatures()
            {
                try
                {
                    _feats = new List<Feat>();
                    _fStart = _plan.points[0];
                    if (_setting == MapSetting.River) RiverFeatures();
                    else if (_setting == MapSetting.Lake) LakeFeatures();
                    else if (_setting == MapSetting.Coast) CoastFeatures();
                    IslandFeatures();
                    ShoalFeatures();
                    MergeGroynes();
                    Describe();
                    DescribeMembers();
                    PassageFeatures();
                    var counts = new Dictionary<string, int>();
                    var outList = new List<MapFeatureSpec>();
                    foreach (Feat f in _feats)
                    {
                        int c;
                        counts.TryGetValue(f.s.kind, out c);
                        counts[f.s.kind] = ++c;
                        f.s.id = f.s.kind.Replace('_', '-') + "-" + c;
                        outList.Add(f.s);
                    }
                    // passages name their sides by id: fill those in now that the ids exist
                    foreach (Feat f in _feats)
                        for (int k = 0; k < f.s.between.Length; k++)
                        {
                            int ix;
                            if (f.s.between[k].StartsWith("#") && int.TryParse(f.s.between[k].Substring(1), out ix) && ix >= 0 && ix < _feats.Count)
                                f.s.between[k] = _feats[ix].s.id;
                        }
                    _map.features = outList.ToArray();
                }
                catch (Exception)
                {
                    _map.features = new MapFeatureSpec[0];
                }
            }

            Feat AddFeat(string kind, string name, Vector2 at, IList<Vector2> outline)
            {
                var s = new MapFeatureSpec { kind = kind, name = name, x = Mathf.Round(at.x * 10f) * 0.1f, z = Mathf.Round(at.y * 10f) * 0.1f };
                if (outline != null) s.outline = RoundPts(outline);
                var f = new Feat { s = s, place = Place(at), dist = (at - _fStart).magnitude };
                _feats.Add(f);
                return f;
            }

            static Vector2[] RoundPts(IList<Vector2> p)
            {
                var r = new Vector2[p.Count];
                for (int i = 0; i < p.Count; i++) r[i] = new Vector2(Mathf.Round(p[i].x * 10f) * 0.1f, Mathf.Round(p[i].y * 10f) * 0.1f);
                return r;
            }

            string Place(Vector2 p)
            {
                Vector2 d = p - _fStart;
                if (d.magnitude < 80f) return "by the start";
                return Compass(Bearing(d)) + " of the start";
            }

            static string Ordinal(int i, bool along)
            {
                string[] o = { "first", "second", "third", "fourth", "fifth", "sixth", "seventh", "eighth" };
                if (along) return i < o.Length ? o[i] : (i + 1) + "th";
                if (i == 0) return "nearest";
                return (i < o.Length ? o[i] : (i + 1) + "th") + " nearest";
            }

            /// <summary>Descriptions: "the {name}" when it is the only one so named, else with its place, else with an ordinal.</summary>
            void Describe()
            {
                var byName = new Dictionary<string, List<Feat>>();
                foreach (Feat f in _feats)
                {
                    if (f.fixedText || f.memberOf != null) continue;
                    List<Feat> l;
                    if (!byName.TryGetValue(f.s.name, out l)) byName[f.s.name] = l = new List<Feat>();
                    l.Add(f);
                }
                foreach (var kv in byName)
                {
                    if (kv.Value.Count == 1) { kv.Value[0].s.description = "the " + kv.Key; continue; }
                    var byPlace = new Dictionary<string, List<Feat>>();
                    foreach (Feat f in kv.Value)
                    {
                        List<Feat> l;
                        if (!byPlace.TryGetValue(f.place, out l)) byPlace[f.place] = l = new List<Feat>();
                        l.Add(f);
                    }
                    foreach (var pv in byPlace)
                    {
                        string place = pv.Key.Length > 0 ? " " + pv.Key : "";
                        if (pv.Value.Count == 1) { pv.Value[0].s.description = "the " + kv.Key + place; continue; }
                        pv.Value.Sort((a, b) => a.dist.CompareTo(b.dist));
                        for (int i = 0; i < pv.Value.Count; i++)
                        {
                            Feat f = pv.Value[i];
                            bool one = pv.Value.Count == 1;
                            f.s.description = one ? "the " + kv.Key + place : "the " + Ordinal(i, f.river) + " " + kv.Key + place;
                        }
                    }
                }
            }

            /// <summary>The islands of a chain or crescent by where they lie in it: "the eastern island of the chain of islands
            /// north of the start" (an ordinal when two lie the same way).</summary>
            void DescribeMembers()
            {
                var byGroup = new Dictionary<Feat, List<Feat>>();
                foreach (Feat f in _feats)
                {
                    if (f.memberOf == null) continue;
                    List<Feat> l;
                    if (!byGroup.TryGetValue(f.memberOf, out l)) byGroup[f.memberOf] = l = new List<Feat>();
                    l.Add(f);
                }
                string[] four = { "northern", "eastern", "southern", "western" };
                string[] eight = { "northern", "north-eastern", "eastern", "south-eastern", "southern", "south-western", "western", "north-western" };
                foreach (var kv in byGroup)
                {
                    Vector2 gc = new Vector2(kv.Key.s.x, kv.Key.s.z);
                    string of = kv.Key.s.description.StartsWith("the ") ? kv.Key.s.description.Substring(4) : kv.Key.s.description;
                    foreach (string[] words in new[] { four, eight })
                    {
                        var got = new Dictionary<string, int>();
                        var names = new List<string>();
                        foreach (Feat f in kv.Value)
                        {
                            Vector2 d = new Vector2(f.s.x, f.s.z) - gc;
                            int i = Mathf.RoundToInt(Mathf.Repeat(Bearing(d), 360f) / (360f / words.Length)) % words.Length;
                            names.Add(words[i]);
                            int c; got.TryGetValue(words[i], out c); got[words[i]] = c + 1;
                        }
                        bool unique = true;
                        foreach (var c in got) if (c.Value > 1) unique = false;
                        if (!unique && words == four) continue;
                        if (!unique)
                        {
                            // two lie the same way: by how near the start they are
                            var order = new List<Feat>(kv.Value);
                            order.Sort((x, y) => x.dist.CompareTo(y.dist));
                            for (int k = 0; k < order.Count; k++)
                                order[k].s.description = "the " + Ordinal(k, false) + " " + order[k].s.kind + (kv.Key.s.kind == "side_arm" ? " in the " : " of the ") + of;
                            break;
                        }
                        for (int k = 0; k < kv.Value.Count; k++)
                        {
                            Feat f = kv.Value[k];
                            string noun = f.s.kind == "island" ? "island" : f.s.kind;
                            string prep = kv.Key.s.kind == "side_arm" ? " in the " : " of the ";
                            f.s.description = kv.Value.Count == 1 ? "the " + noun + prep + of : "the " + names[k] + " " + noun + prep + of;
                        }
                        break;
                    }
                }
            }

            /// <summary>A copy of the map's land with other water shapes (to tell an arm from the lake it opens off).</summary>
            static LandSpec LandWith(LandSpec l, LandBasin[] basins, LandChannel[] channels, LandSea[] seas)
            {
                return new LandSpec
                {
                    seed = l.seed, kind = l.kind, lookSeed = l.lookSeed, centre = l.centre, extent = l.extent, shelf = l.shelf,
                    bankHeight = l.bankHeight, bankWidth = l.bankWidth, cliff = l.cliff, cliffHeight = l.cliffHeight, cliffWidth = l.cliffWidth,
                    hillHeight = l.hillHeight, hillScale = l.hillScale, mountainHeight = l.mountainHeight, mountainDistance = l.mountainDistance,
                    shoreNoise = l.shoreNoise, shoreScale = l.shoreScale, trees = l.trees, treeDensity = l.treeDensity,
                    basins = basins, channels = channels, seas = seas,
                };
            }

            static Rect Grow(Rect r, float m) { return Rect.MinMaxRect(r.xMin - m, r.yMin - m, r.xMax + m, r.yMax + m); }

            static Rect Clip(Rect r, Rect to)
            {
                return Rect.MinMaxRect(Mathf.Max(r.xMin, to.xMin), Mathf.Max(r.yMin, to.yMin), Mathf.Min(r.xMax, to.xMax), Mathf.Min(r.yMax, to.yMax));
            }

            static Rect Around(IList<Vector2> pts)
            {
                float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
                foreach (Vector2 p in pts) { x0 = Mathf.Min(x0, p.x); z0 = Mathf.Min(z0, p.y); x1 = Mathf.Max(x1, p.x); z1 = Mathf.Max(z1, p.y); }
                return Rect.MinMaxRect(x0, z0, x1, z1);
            }

            static float CellFor(Rect box, float want, int maxCells = 90000)
            {
                float c = want;
                while ((box.width / c) * (box.height / c) > maxCells) c *= 1.25f;
                return c;
            }

            static Vector2 Mid(Vector2 a, Vector2 b) { return 0.5f * (a + b); }

            /// <summary>The two points of a set farthest apart.</summary>
            static void FarPair(IList<Vector2> p, out Vector2 a, out Vector2 b)
            {
                a = b = p.Count > 0 ? p[0] : Vector2.zero;
                float best = -1f;
                for (int i = 0; i < p.Count; i++)
                    for (int j = i + 1; j < p.Count; j++)
                    {
                        float d = (p[i] - p[j]).sqrMagnitude;
                        if (d > best) { best = d; a = p[i]; b = p[j]; }
                    }
            }

            static List<Vector2> Hull(List<Vector2> pts)
            {
                List<int> h = MapFeatures.HullIndices(pts);
                // HullIndices keeps the ring order; for a loose point set sort the hull by angle round its centre
                var r = new List<Vector2>();
                foreach (int i in h) r.Add(pts[i]);
                Vector2 c = Vector2.zero;
                foreach (Vector2 p in r) c += p;
                c /= Mathf.Max(1, r.Count);
                r.Sort((a, b) => Mathf.Atan2(a.y - c.y, a.x - c.x).CompareTo(Mathf.Atan2(b.y - c.y, b.x - c.x)));
                return r;
            }

            // ------------------------------------------------------------ lake

            void LakeFeatures()
            {
                LandSpec l = _map.land;
                if (l == null || _landField == null) return;
                Rect course = PointBounds(_plan.points);
                Rect box = Grow(course, 3000f);
                float cell = CellFor(box, 25f, 60000);
                List<MapFeatures.Piece> lake = MapFeatures.Pieces((x, z) => _landField.LandWater(x, z) > 0f, box, cell, 4, _fStart);
                if (lake.Count == 0) return;
                MapFeatures.Piece w = lake[0];
                float len, wid; Vector2 ax;
                MapFeatures.Extent(w.outline, out len, out wid, out ax);
                string shape = _sceneName != null && _sceneName.Contains("long") ? "long lake" : "lake";
                Feat lf = AddFeat("lake", shape, MapFeatures.Centroid(w.outline), w.outline);
                lf.s.length = Mathf.Round(len); lf.s.width = Mathf.Round(wid);
                lf.s.description = "the lake";
                lf.fixedText = true;

                // arms and bays: the water an arm basin adds to the lake without it
                if (_lakeArmFrom >= 0 && _lakeArmFrom < l.basins.Length)
                {
                    var main = new LandBasin[_lakeArmFrom];
                    Array.Copy(l.basins, main, _lakeArmFrom);
                    var mainField = new IslandManager.Field(new IslandSpec[0], _map.seabedDepth, LandWith(l, main, l.channels, l.seas));
                    for (int b = _lakeArmFrom; b < l.basins.Length; b++)
                        ReachFeature(l.basins[b], mainField, "lake");
                }

                // points and headlands: the land reaching into the lake (pockets of its outline under its hull)
                foreach (MapFeatures.Pocket p in MapFeatures.Pockets(w.outline, 70f))
                {
                    float mouth = (p.a - p.b).magnitude;
                    if (p.area < 6000f || mouth < 60f) continue;
                    if (CourseDistance(p.deepest) > 1500f) continue;
                    // the land round the tip: the shores either side of it back to where it is as wide as it is long
                    List<Vector2> wedge = TipWedge(p.ring, p.deepest, Mathf.Min(p.depth, 350f));
                    float baseW = wedge.Count >= 2 ? (wedge[0] - wedge[wedge.Count - 1]).magnitude : mouth;
                    HeadlandFeature(wedge, wedge[0], wedge[wedge.Count - 1], p.deepest, Mathf.Min(p.depth, 350f), baseW);
                }
            }

            void HeadlandFeature(List<Vector2> ring, Vector2 a, Vector2 b, Vector2 tip, float depth, float baseWidth)
            {
                string kind = depth >= 1.3f * baseWidth ? "peninsula" : "headland";
                string name = kind == "peninsula" ? (depth > 3f * baseWidth ? "long peninsula" : "peninsula")
                            : depth < 130f && baseWidth < 220f ? "point" : "headland";
                Feat f = AddFeat(kind, name, tip, ring);
                f.s.points = new[] { Round(tip) };
                f.s.bearing = Mathf.Round(Bearing(tip - Mid(a, b)));
                f.s.length = Mathf.Round(depth);
                f.s.width = Mathf.Round(baseWidth);
            }

            /// <summary>The run of a ring round its point tip, out to reach from it either way (in ring order).</summary>
            static List<Vector2> TipWedge(List<Vector2> ring, Vector2 tip, float reach)
            {
                int n = ring.Count, ti = 0;
                for (int i = 0; i < n; i++) if ((ring[i] - tip).sqrMagnitude < (ring[ti] - tip).sqrMagnitude) ti = i;
                int lo = ti, hi = ti;
                while (lo > 0 && (ring[lo - 1] - tip).magnitude <= reach) lo--;
                while (hi < n - 1 && (ring[hi + 1] - tip).magnitude <= reach) hi++;
                // a point either side on the reach circle (the ring's edges are long where it was simplified)
                var r = new List<Vector2>();
                if (lo > 0) r.Add(Cut(ring[lo], ring[lo - 1], tip, reach));
                for (int i = lo; i <= hi; i++) r.Add(ring[i]);
                if (hi < n - 1) r.Add(Cut(ring[hi], ring[hi + 1], tip, reach));
                return r;
            }

            /// <summary>The point of segment a-b (a within reach of c, b beyond) at distance reach from c.</summary>
            static Vector2 Cut(Vector2 a, Vector2 b, Vector2 c, float reach)
            {
                float t0 = 0f, t1 = 1f;
                for (int k = 0; k < 20; k++)
                {
                    float t = 0.5f * (t0 + t1);
                    if ((Vector2.Lerp(a, b, t) - c).magnitude <= reach) t0 = t; else t1 = t;
                }
                return Vector2.Lerp(a, b, t0);
            }

            /// <summary>The compass bearing a mouth a-b faces, away from a point inside (the bay's head).</summary>
            static float OpensTo(Vector2 a, Vector2 b, Vector2 inner)
            {
                Vector2 d = (b - a).normalized, nrm = new Vector2(-d.y, d.x);
                if (Vector2.Dot(nrm, Mid(a, b) - inner) < 0f) nrm = -nrm;
                return Mathf.Round(Bearing(nrm));
            }

            static Vector2 Round(Vector2 p) { return new Vector2(Mathf.Round(p.x * 10f) * 0.1f, Mathf.Round(p.y * 10f) * 0.1f); }

            /// <summary>An arm, bay or inlet: the water of basin bs that the water without it (main) does not have.</summary>
            void ReachFeature(LandBasin bs, IslandManager.Field main, string of)
            {
                float reach = bs.radius * Mathf.Max(1f, bs.stretch) * 1.4f + 60f;
                var c = new Vector2(bs.x, bs.z);
                Rect box = Rect.MinMaxRect(c.x - reach, c.y - reach, c.x + reach, c.y + reach);
                float cell = CellFor(box, Mathf.Clamp(bs.radius / 8f, 3f, 15f), 40000);
                Func<float, float, bool> inArm = (x, z) => _landField.LandWater(x, z) > 0f && main.LandWater(x, z) <= 0f;
                // the seed: the basin's centre, or the arm cell nearest it
                Vector2 seed = c;
                if (!inArm(seed.x, seed.y))
                {
                    bool got = false;
                    for (float r = cell; r < reach && !got; r += cell)
                        for (int k = 0; k < 16 && !got; k++)
                        {
                            Vector2 q = c + Dir(k * 22.5f) * r;
                            if (inArm(q.x, q.y)) { seed = q; got = true; }
                        }
                    if (!got) return;
                }
                List<MapFeatures.Piece> ps = MapFeatures.Pieces(inArm, box, cell, 3, seed);
                if (ps.Count == 0 || ps[0].area < 3000f) return;
                MapFeatures.Piece p = ps[0];
                // the mouth: the outline's points next to the main water
                var near = new List<Vector2>();
                foreach (Vector2 q in p.outline) if (main.LandWater(q.x, q.y) > -2.5f * cell) near.Add(q);
                if (near.Count < 2) return;
                Vector2 ma, mb;
                FarPair(near, out ma, out mb);
                float len, wid; Vector2 ax;
                MapFeatures.Extent(p.outline, out len, out wid, out ax);
                float mouth = (ma - mb).magnitude;
                Vector2 mm = Mid(ma, mb);
                float depth = 0f;
                foreach (Vector2 q in p.outline) depth = Mathf.Max(depth, MapGeom.SegDist(q, ma, mb));
                if (depth < 40f) return;
                string kind, name;
                if (of == "coast")
                {
                    kind = "inlet";
                    name = _map.land.kind == IslandKind.Rocky && depth > 2.5f * Mathf.Max(mouth, 1f) ? "fjord" : depth > 2f * mouth ? "narrow inlet" : "inlet";
                }
                else if (depth > 1.8f * mouth) { kind = "arm"; name = depth > 600f ? "long arm of the lake" : "arm of the lake"; }
                else if (mouth < 90f) { kind = "cove"; name = "cove"; }
                else { kind = "bay"; name = mouth > 500f ? "large bay" : "bay"; }
                Vector2 cen = MapFeatures.Centroid(p.outline);
                Feat f = AddFeat(kind, name, cen, p.outline);
                f.s.line = new[] { Round(ma), Round(mb) };
                f.s.bearing = OpensTo(ma, mb, cen);
                f.s.depth = Mathf.Round(depth);
                f.s.width = Mathf.Round(mouth);
                f.s.length = Mathf.Round(len);
            }

            // ------------------------------------------------------------ coast

            void CoastFeatures()
            {
                LandSpec l = _map.land;
                if (l == null || l.seas == null || l.seas.Length == 0 || _landField == null) return;
                LandSea sea = l.seas[0];
                Vector2 n = Dir(sea.landDeg), t = RightOf(n), o = sea.origin;
                int count = sea.offsets.Length;
                float half = 0.5f * (count - 1);
                Rect course = PointBounds(_plan.points);
                float bc = Vector2.Dot(course.center - o, t);
                int k0 = Mathf.Max(0, Mathf.FloorToInt((bc - 2600f) / sea.spacing + half));
                int k1 = Mathf.Min(count - 1, Mathf.CeilToInt((bc + 2600f) / sea.spacing + half));
                if (k1 - k0 < 10) return;
                float[] off = sea.offsets;
                Func<int, Vector2> S = k => o + t * ((k - half) * sea.spacing) + n * off[k];

                // the coast itself: its shore line and the land behind it
                var shore = new List<Vector2>();
                for (int k = k0; k <= k1; k++) shore.Add(S(k));
                List<Vector2> shoreS = MapFeatures.Rdp(shore, 6f);
                var land = new List<Vector2>(shoreS);
                land.Add(S(k1) + n * 900f);
                land.Add(S(k0) + n * 900f);
                Vector2 near = shore[0];
                float nd = float.MaxValue;
                foreach (Vector2 q in shore) { float d = CourseDistance(q); if (d < nd) { nd = d; near = q; } }
                Feat cf = AddFeat("coast", "coast", near, land);
                cf.s.bearing = Mathf.Round(Mathf.Repeat(sea.landDeg, 360f));
                cf.s.line = RoundPts(shoreS);
                cf.s.description = "the coast";
                cf.s.length = Mathf.Round((k1 - k0) * sea.spacing);
                cf.fixedText = true;

                // headlands (the shore out towards the sea: minima of the offset) and bays (maxima), by prominence
                const int W = 38;                           // +-1.5 km
                const int L = 8;                            // +-320 m: a real extreme, not a wobble
                // candidates first, then the most prominent of those that overlap (a flat, wobbly bay head has many maxima)
                var cands = new List<Vector4>();          // x: k, y: a, z: b, w: prominence (> 0 bay, < 0 headland)
                for (int k = k0 + 1; k < k1; k++)
                {
                    bool isMin = true, isMax = true;
                    for (int j = Mathf.Max(k0, k - L); j <= Mathf.Min(k1, k + L); j++)
                    {
                        if (off[j] < off[k] || (off[j] == off[k] && j < k)) isMin = false;
                        if (off[j] > off[k] || (off[j] == off[k] && j < k)) isMax = false;
                    }
                    if (!isMin && !isMax) continue;
                    int a = k, b = k;
                    for (int j = Mathf.Max(k0, k - W); j < k; j++) if (a == k || (isMin ? off[j] > off[a] : off[j] < off[a])) a = j;
                    for (int j = k + 1; j <= Mathf.Min(k1, k + W); j++) if (b == k || (isMin ? off[j] > off[b] : off[j] < off[b])) b = j;
                    float prom = isMin ? Mathf.Min(off[a], off[b]) - off[k] : off[k] - Mathf.Max(off[a], off[b]);
                    if (prom < 90f || a == k || b == k) continue;
                    cands.Add(new Vector4(k, a, b, isMin ? -prom : prom));
                }
                cands.Sort((x, y) => Mathf.Abs(y.w).CompareTo(Mathf.Abs(x.w)) != 0 ? Mathf.Abs(y.w).CompareTo(Mathf.Abs(x.w)) : x.x.CompareTo(y.x));
                var taken = new List<Vector4>();
                foreach (Vector4 cd in cands)
                {
                    bool clash = false;
                    foreach (Vector4 t2 in taken)
                    {
                        if (Mathf.Sign(t2.w) != Mathf.Sign(cd.w)) { if (Mathf.Abs(t2.x - cd.x) < L) clash = true; continue; }
                        float ov = Mathf.Min(t2.z, cd.z) - Mathf.Max(t2.y, cd.y);
                        if (ov > 0.4f * Mathf.Min(t2.z - t2.y, cd.z - cd.y) || Mathf.Abs(t2.x - cd.x) < 2 * L) clash = true;
                    }
                    if (clash) continue;
                    taken.Add(cd);
                    int k = (int)cd.x, a = (int)cd.y, b = (int)cd.z;
                    float prom = Mathf.Abs(cd.w);
                    if (cd.w < 0f)
                    {
                        if (CourseDistance(S(k)) > 1800f) continue;
                        var ring = new List<Vector2>();
                        for (int j = a; j <= b; j++) ring.Add(S(j));
                        float reach = Mathf.Min(prom, 350f);
                        List<Vector2> wedge = TipWedge(MapFeatures.Rdp(ring, 5f), S(k), reach);
                        HeadlandFeature(wedge, wedge[0], wedge[wedge.Count - 1], S(k), reach, (wedge[0] - wedge[wedge.Count - 1]).magnitude);
                        Feat hf = _feats[_feats.Count - 1];
                        hf.s.length = Mathf.Round(prom);
                    }
                    else
                    {
                        var ring = new List<Vector2>();
                        for (int j = a; j <= b; j++) ring.Add(S(j));
                        Vector2 ma = S(a), mb = S(b);
                        float mouth = (ma - mb).magnitude;
                        Vector2 head = S(k);
                        if (CourseDistance(head) > 2000f && CourseDistance(Mid(ma, mb)) > 1500f) continue;
                        string name = mouth < 120f ? "cove" : mouth > 1500f ? "wide bay" : mouth > 600f ? "large bay" : "bay";
                        Feat f = AddFeat(mouth < 120f ? "cove" : "bay", name, MapFeatures.Centroid(ring), MapFeatures.Rdp(ring, 5f));
                        f.s.line = new[] { Round(ma), Round(mb) };
                        f.s.bearing = OpensTo(ma, mb, head);
                        f.s.depth = Mathf.Round(prom);
                        f.s.width = Mathf.Round(mouth);
                        f.s.length = Mathf.Round(mouth);
                    }
                }

                // inlets: the water a basin cuts into the land behind the shore line
                if (l.basins != null && l.basins.Length > 0)
                {
                    var mainField = new IslandManager.Field(new IslandSpec[0], _map.seabedDepth, LandWith(l, new LandBasin[0], l.channels, l.seas));
                    foreach (LandBasin bs in l.basins)
                        if (CourseDistance(new Vector2(bs.x, bs.z)) < 2500f) ReachFeature(bs, mainField, "coast");
                }
            }

            // ------------------------------------------------------------ river

            /// <summary>+1 downstream along the centre line's order, -1 against it, 0 in still water.</summary>
            int FlowSign { get { return _riverFlow > 0f ? 1 : _riverFlow < 0f ? -1 : 0; } }

            int NearestRiverIndex(Vector2 p)
            {
                int best = 0;
                float bd = float.MaxValue;
                for (int i = 0; i < _rp.Length; i++)
                {
                    float d = (_rp[i] - p).sqrMagnitude;
                    if (d < bd) { bd = d; best = i; }
                }
                return best;
            }

            /// <summary>"downstream of the start" / "upstream of the start" / "by the start", or by compass in still water.</summary>
            void RiverPlace(Feat f, Vector2 p)
            {
                f.river = true;
                int i = NearestRiverIndex(p);
                float along = (i - _rStart) * _rds;
                f.dist = Mathf.Abs(along);
                int sg = FlowSign;
                if (Mathf.Abs(along) < 60f) { f.place = "by the start"; return; }
                if (sg == 0) { f.place = Compass(Bearing(_rp[i] - _fStart)) + " of the start"; return; }
                f.place = along * sg > 0f ? "downstream of the start" : "upstream of the start";
            }

            /// <summary>The bank a point is on (compass word of the direction from the river's centre to it).</summary>
            string BankOf(Vector2 p)
            {
                int i = NearestRiverIndex(p);
                Vector2 nrm = RNormal(i);
                float s = Vector2.Dot(p - _rp[i], nrm);
                return Compass(Bearing(nrm * (s >= 0f ? 1f : -1f)));
            }

            void RiverFeatures()
            {
                if (_rp == null || _rp.Length < 10) return;
                _rStart = NearestRiverIndex(_fStart);
                int i0 = -1, i1 = -1;
                for (int i = 0; i < _rp.Length; i++)
                    if (CourseDistance(_rp[i]) <= 2500f) { if (i0 < 0) i0 = i; i1 = i; }
                if (i0 < 0 || i1 - i0 < 4) return;
                int sg = FlowSign;

                // the river: centre line, banks, flow
                var centre = new List<Vector2>();
                var left = new List<Vector2>();
                var right = new List<Vector2>();
                float hwSum = 0f;
                for (int i = i0; i <= i1; i++)
                {
                    centre.Add(_rp[i]);
                    left.Add(_rp[i] + RNormal(i) * _rhw[i]);
                    right.Add(_rp[i] - RNormal(i) * _rhw[i]);
                    hwSum += _rhw[i];
                }
                var banks = MapFeatures.Rdp(left, 4f);
                var rr = MapFeatures.Rdp(right, 4f);
                rr.Reverse();
                banks.AddRange(rr);
                string rname = _sceneName != null && _sceneName.Contains("meander") ? "meandering river" : "river";
                Feat rf = AddFeat("river", rname, _rp[_rStart], banks);
                rf.s.line = RoundPts(MapFeatures.Rdp(centre, 3f));
                rf.s.width = Mathf.Round(2f * hwSum / (i1 - i0 + 1));
                rf.s.length = Mathf.Round((i1 - i0) * _rds);
                rf.s.current = Mathf.Abs(_riverFlow);
                Vector2 e0 = _rp[i0], e1 = _rp[i1];
                if (sg != 0)
                {
                    rf.s.bearing = Mathf.Round(Bearing(_rt[_rStart] * sg));
                    rf.s.points = sg > 0 ? new[] { Round(e0), Round(e1) } : new[] { Round(e1), Round(e0) };
                }
                else rf.s.points = new[] { Round(e0), Round(e1) };
                rf.s.description = "the river";
                rf.fixedText = true;

                // bends: where the heading turns most over a stretch
                float hw0 = rf.s.width * 0.5f;
                float span = Mathf.Max(200f, 4f * hw0);
                int m = Mathf.Max(2, Mathf.RoundToInt(span / _rds));
                var turn = new float[_rp.Length];
                for (int i = i0; i <= i1; i++)
                {
                    int a = Mathf.Max(0, i - m), b = Mathf.Min(_rp.Length - 1, i + m);
                    turn[i] = Mathf.DeltaAngle(Bearing(_rt[a]), Bearing(_rt[b]));
                }
                var bends = new List<int>();
                for (int i = i0; i <= i1; i++)
                {
                    if (Mathf.Abs(turn[i]) < 40f) continue;
                    bool best = true;
                    for (int j = Mathf.Max(i0, i - m); j <= Mathf.Min(i1, i + m); j++)
                        if (Mathf.Abs(turn[j]) > Mathf.Abs(turn[i]) || (Mathf.Abs(turn[j]) == Mathf.Abs(turn[i]) && j < i)) { best = false; break; }
                    if (best) bends.Add(i);
                }
                for (int bi = 0; bi < bends.Count; bi++)
                {
                    int i = bends[bi];
                    float ang = turn[i];
                    // its own stretch: out to halfway to the next bend either side
                    int lo = Mathf.Max(0, i - m), hi = Mathf.Min(_rp.Length - 1, i + m);
                    if (bi > 0) lo = Mathf.Max(lo, (bends[bi - 1] + i + 1) / 2);
                    if (bi < bends.Count - 1) hi = Mathf.Min(hi, (i + bends[bi + 1]) / 2);
                    // right turn (bearing grows) along the centre line's order: the inside is on the right of it
                    Vector2 inside = -RNormal(i) * (ang > 0f ? 1f : -1f);
                    var wl = new List<Vector2>();
                    var wr = new List<Vector2>();
                    for (int j = lo; j <= hi; j++)
                    {
                        wl.Add(_rp[j] + RNormal(j) * _rhw[j]);
                        wr.Add(_rp[j] - RNormal(j) * _rhw[j]);
                    }
                    var ring = MapFeatures.Rdp(wl, 4f);
                    var r2 = MapFeatures.Rdp(wr, 4f);
                    r2.Reverse();
                    ring.AddRange(r2);
                    string dirWord = sg == 0 ? "" : (ang * sg > 0f ? "right" : "left");
                    float aa = Mathf.Abs(ang);
                    // named by its order along the river ("the second bend downstream of the start"): left and right
                    // swap for a boat going up, so they are in the fields (turn, inside_bank), not the words
                    Feat f = AddFeat("river_bend", "bend", _rp[i], ring);
                    RiverPlace(f, _rp[i]);
                    f.s.points = new[] { Round(_rp[i]) };
                    f.s.side = dirWord;
                    f.s.angle = Mathf.Round(aa);
                    f.s.bank = Compass(Bearing(inside));
                    f.s.length = Mathf.Round((hi - lo) * _rds);
                    f.s.width = Mathf.Round(2f * _rhw[i]);
                }

                // side arms: the water the arm lobes add to the river
                if (_map.land.basins != null && _map.land.basins.Length > 0)
                {
                    var mainField = new IslandManager.Field(new IslandSpec[0], _map.seabedDepth, LandWith(_map.land, new LandBasin[0], _map.land.channels, _map.land.seas));
                    foreach (LandBasin bs in _map.land.basins) SideArm(bs, mainField);
                }
            }

            readonly List<List<Vector2>> _sideArmRings = new List<List<Vector2>>();
            readonly List<Feat> _sideArmFeats = new List<Feat>();

            void SideArm(LandBasin bs, IslandManager.Field main)
            {
                float reach = bs.radius * Mathf.Max(1f, bs.stretch) * 1.3f + 40f;
                var c = new Vector2(bs.x, bs.z);
                Rect box = Rect.MinMaxRect(c.x - reach, c.y - reach, c.x + reach, c.y + reach);
                float cell = CellFor(box, 4f, 40000);
                Func<float, float, bool> inArm = (x, z) => _landField.LandWater(x, z) > 0f && main.LandWater(x, z) <= 0f;
                List<MapFeatures.Piece> ps = MapFeatures.Pieces(inArm, box, cell, 3);
                if (ps.Count == 0) return;
                ps.Sort((a, b) => b.area.CompareTo(a.area));
                MapFeatures.Piece p = ps[0];
                if (p.area < 1500f) return;
                int ic = NearestRiverIndex(p.centroid);
                Vector2 flow = _rt[ic];
                // entrances: the outline's points by the river, the most upstream and downstream of them
                var near = new List<Vector2>();
                foreach (Vector2 q in p.outline) if (main.LandWater(q.x, q.y) > -2.5f * cell) near.Add(q);
                if (near.Count < 2) return;
                Vector2 ea = near[0], eb = near[0];
                float pa = float.MaxValue, pb = float.MinValue;
                foreach (Vector2 q in near)
                {
                    float pr = Vector2.Dot(q, flow);
                    if (pr < pa) { pa = pr; ea = q; }
                    if (pr > pb) { pb = pr; eb = q; }
                }
                int sg = FlowSign;
                if (sg < 0) { Vector2 tmp = ea; ea = eb; eb = tmp; }     // upstream entrance first
                float len, wid; Vector2 ax;
                MapFeatures.Extent(p.outline, out len, out wid, out ax);
                Feat f = AddFeat("side_arm", "side arm", p.centroid, p.outline);
                RiverPlace(f, p.centroid);
                f.s.line = new[] { Round(ea), Round(eb) };
                f.s.bank = BankOf(p.centroid);
                f.s.length = Mathf.Round(len);
                f.s.width = Mathf.Round(wid);
                f.s.name = "side arm on the " + f.s.bank + " bank";
                _sideArmRings.Add(p.outline);
                _sideArmFeats.Add(f);
            }

            // ------------------------------------------------------------ islands

            struct IslandPiece
            {
                public List<Vector2> ring;
                public float area;
                public Vector2 c;
                public Feat feat;
                public int group;
                public Role role;
            }

            readonly List<IslandPiece> _pieces = new List<IslandPiece>();

            void IslandFeatures()
            {
                int i = 0;
                bool river = _setting == MapSetting.River;
                while (i < _islands.Count)
                {
                    int j = i;
                    while (j < _islands.Count && _islandGroup[j] == _islandGroup[i]) j++;
                    int group = _islandGroup[i];
                    Role role = _islandRole[i];
                    var specs = new List<IslandSpec>();
                    for (int k = i; k < j; k++) specs.Add(_islands[k]);
                    i = j;
                    Rect box = new Rect();
                    bool first = true;
                    float maxR = 0f;
                    foreach (IslandSpec s in specs)
                    {
                        float br = BlockRadius(s);
                        maxR = Mathf.Max(maxR, s.radius);
                        Rect r = Rect.MinMaxRect(s.x - br, s.z - br, s.x + br, s.z + br);
                        box = first ? r : Rect.MinMaxRect(Mathf.Min(box.xMin, r.xMin), Mathf.Min(box.yMin, r.yMin), Mathf.Max(box.xMax, r.xMax), Mathf.Max(box.yMax, r.yMax));
                        first = false;
                    }
                    if (first) continue;
                    Vector2 bc = box.center;
                    if (CourseDistance(bc) - 0.5f * Mathf.Max(box.width, box.height) > (role == Role.Frame || role == Role.Coast ? 3200f : 2500f)) continue;
                    var field = new IslandManager.Field(specs.ToArray(), _map.seabedDepth);
                    float cell = CellFor(box, Mathf.Clamp(maxR / 12f, 0.8f, 10f), 40000);
                    List<MapFeatures.Piece> ps = MapFeatures.Pieces((x, z) => field.Height(x, z) > 0f, box, cell, 2);
                    if (ps.Count == 0) continue;
                    ps.Sort((a, b) => b.area.CompareTo(a.area));
                    IslandKind kind = MainKind(specs);
                    float top = 0f;
                    foreach (IslandSpec s in specs) top = Mathf.Max(top, s.height);

                    if (role == Role.Groyne) { GroyneField(specs, ps); continue; }
                    if (role == Role.Coast)
                    {
                        // a mainland beyond the course on open water: its shore and the bays between its pieces
                        foreach (MapFeatures.Piece p in ps)
                        {
                            if (p.area < 20000f) continue;
                            Feat cf = AddFeat("coast", "mainland coast", p.centroid, p.outline);
                            cf.s.bearing = Mathf.Round(Bearing(p.centroid - _fStart));
                            cf.s.line = RoundPts(p.outline);
                            NotePiece(p, cf, group, role);
                            foreach (MapFeatures.Pocket q in MapFeatures.Pockets(p.outline, 50f)) IslandBay(q, cf);
                        }
                        continue;
                    }
                    if ((role == Role.Rocks || role == Role.ShoreRock) && ps.Count >= 2)
                    {
                        var all = new List<Vector2>();
                        foreach (MapFeatures.Piece p in ps) all.AddRange(p.outline);
                        List<Vector2> hull = Hull(all);
                        float len, wid; Vector2 ax;
                        MapFeatures.Extent(all, out len, out wid, out ax);
                        string name = role == Role.ShoreRock ? "rocks off the shore" : ps.Count >= 6 ? "group of rocks" : "rocks";
                        Feat f = AddFeat("rocks", name, MapFeatures.Centroid(hull), hull);
                        if (river) RiverPlace(f, f.s.outline.Length > 0 ? new Vector2(f.s.x, f.s.z) : bc);
                        f.s.count = ps.Count;
                        f.s.length = Mathf.Round(len); f.s.width = Mathf.Round(wid); f.s.height = Mathf.Round(top * 10f) * 0.1f;
                        f.s.side = LookWord(kind, false);
                        foreach (MapFeatures.Piece p in ps) NotePiece(p, f, group, role);
                        continue;
                    }
                    if ((role == Role.Chain || role == Role.Crescent) && ps.Count >= 2)
                    {
                        var all = new List<Vector2>();
                        foreach (MapFeatures.Piece p in ps) all.AddRange(p.outline);
                        List<Vector2> hull = Hull(all);
                        float len, wid; Vector2 ax;
                        MapFeatures.Extent(all, out len, out wid, out ax);
                        Feat g = AddFeat(role == Role.Chain ? "island_chain" : "island_group",
                            role == Role.Chain ? "chain of islands" : "crescent of islands", MapFeatures.Centroid(hull), hull);
                        g.s.count = ps.Count;
                        g.s.length = Mathf.Round(len); g.s.width = Mathf.Round(wid); g.s.height = Mathf.Round(top * 10f) * 0.1f;
                        g.s.side = LookWord(kind, false);
                        // its bigger pieces are islands of their own
                        foreach (MapFeatures.Piece p in ps)
                        {
                            if (p.area >= 2500f) { Feat mf = OneIsland(p, specs, kind, role, group, river); mf.memberOf = g; NotePiece(p, mf, group, role); }
                            else NotePiece(p, g, group, role);
                        }
                        if (role == Role.Crescent) CrescentBay(group, g);
                        continue;
                    }
                    foreach (MapFeatures.Piece p in ps)
                    {
                        if (p.area < 6f) continue;
                        Feat f = OneIsland(p, specs, kind, role, group, river);
                        NotePiece(p, f, group, role);
                        if (role == Role.Crescent) CrescentBay(group, f);
                        // big islands: the bays of their outline, and the headlands of an island with peninsulas
                        if (p.area > 15000f && role != Role.Sandbar)
                            foreach (MapFeatures.Pocket q in MapFeatures.Pockets(p.outline, 35f)) IslandBay(q, f);
                        if (role == Role.Peninsula && p == ps[0]) IslandHeadlands(group, p, f);
                    }
                }
            }

            void NotePiece(MapFeatures.Piece p, Feat f, int group, Role role)
            {
                _pieces.Add(new IslandPiece { ring = p.outline, area = p.area, c = p.centroid, feat = f, group = group, role = role });
            }

            static IslandKind MainKind(List<IslandSpec> specs)
            {
                var w = new float[8];
                foreach (IslandSpec s in specs) w[Mathf.Clamp((int)s.kind, 0, 7)] += s.radius * s.radius * s.stretch;
                int best = 0;
                for (int k = 1; k < w.Length; k++) if (w[k] > w[best]) best = k;
                return (IslandKind)best;
            }

            static string LookWord(IslandKind k, bool trees)
            {
                switch (k)
                {
                    case IslandKind.Rocky: return "rocky";
                    case IslandKind.Stack: return "rocky";
                    case IslandKind.Sandy: return "sandy";
                    case IslandKind.Green: return "wooded";
                    case IslandKind.Mixed: return "rocky and green";
                }
                return trees ? "wooded" : "green";
            }

            Feat OneIsland(MapFeatures.Piece p, List<IslandSpec> specs, IslandKind kind, Role role, int group, bool river)
            {
                float len, wid; Vector2 ax;
                MapFeatures.Extent(p.outline, out len, out wid, out ax);
                float top = 0f;
                bool trees = false;
                foreach (IslandSpec s in specs)
                    if (p.bounds.Contains(new Vector2(s.x, s.z)) || MapFeatures.Contains(p.outline, new Vector2(s.x, s.z)))
                    {
                        top = Mathf.Max(top, s.height);
                        trees |= s.trees;
                    }
                if (top <= 0f) foreach (IslandSpec s in specs) top = Mathf.Max(top, s.height);
                string kindName, noun;
                if (role == Role.Sandbar) { kindName = "sandbar"; noun = "sandbar"; }
                else if (p.area < 250f) { kindName = "rock"; noun = kind == IslandKind.Sandy ? "sandbank" : "rock"; }
                else if (p.area < 2500f) { kindName = "islet"; noun = "islet"; }
                else { kindName = "island"; noun = "island"; }
                string look = LookWord(kind, trees);
                var words = new List<string>();
                if (kindName == "island")
                {
                    if (p.area < 15000f) words.Add("small");
                    else if (p.area > 150000f) words.Add("large");
                }
                if ((kindName == "island" || kindName == "islet") && len >= 2.6f * Mathf.Max(wid, 1f)) words.Add("long");
                if (kindName != "sandbar" && !(kindName == "rock" && (look == "rocky" || look == "sandy")))
                {
                    if (look == "rocky and green") words.Add(kindName == "island" ? "rocky green" : "rocky");
                    else if (!(kindName == "rock" && look == "green")) words.Add(look);
                }
                words.Add(noun);
                string name = string.Join(" ", words);
                if (river && role == Role.Sandbar) name = "sandbar";
                if (river && kindName != "sandbar")
                {
                    Feat arm = null;
                    for (int k = 0; k < _sideArmRings.Count; k++) if (MapFeatures.Contains(_sideArmRings[k], p.centroid)) arm = _sideArmFeats[k];
                    name += arm != null ? " in the side arm" : " in mid-stream";
                    if (arm != null && _sideArmFeats.Count > 1) { Feat fa = AddFeat(kindName, name, p.centroid, p.outline); fa.memberOf = arm; IslandFields(fa, p, len, wid, top, kindName, look); RiverPlace(fa, p.centroid); return fa; }
                }
                Feat f = AddFeat(kindName, name, p.centroid, p.outline);
                if (river) RiverPlace(f, p.centroid);
                IslandFields(f, p, len, wid, top, kindName, look);
                return f;
            }

            static void IslandFields(Feat f, MapFeatures.Piece p, float len, float wid, float top, string kindName, string look)
            {
                f.s.length = Mathf.Round(len);
                f.s.width = Mathf.Round(wid);
                f.s.height = Mathf.Round(top * 10f) * 0.1f;
                f.s.side = kindName == "sandbar" ? "sandy" : look;
                f.s.count = 1;
            }

            /// <summary>A bay of an island's (or a mainland's) outline: a pocket under its hull, if it is a real one.</summary>
            void IslandBay(MapFeatures.Pocket q, Feat of)
            {
                float mouth = (q.a - q.b).magnitude;
                if (q.area < 2500f || mouth < 40f || q.depth < 0.3f * mouth || q.depth < 35f) return;
                if (CourseDistance(Mid(q.a, q.b)) > 2000f) return;
                string kind = mouth < 90f ? "cove" : "bay";
                Feat f = AddFeat(kind, kind + " of the " + of.s.name, MapFeatures.Centroid(q.ring), q.ring);
                f.s.line = new[] { Round(q.a), Round(q.b) };
                f.s.bearing = OpensTo(q.a, q.b, q.deepest);
                f.s.depth = Mathf.Round(q.depth);
                f.s.width = Mathf.Round(mouth);
                f.s.length = Mathf.Round(mouth);
            }

            void CrescentBay(int group, Feat of)
            {
                float[] c;
                if (!_crescentOf.TryGetValue(group, out c)) return;
                Vector2 cc = new Vector2(c[0], c[1]);
                float rc = c[2], a0 = c[3], span = c[4], r = c[5];
                float rin = rc - 1.1f * r;
                if (rin < 20f || span < 100f) return;
                var ring = new List<Vector2>();
                int n = 12;
                for (int k = 0; k <= n; k++) ring.Add(cc + Dir(a0 + span * k / n) * rin);
                Vector2 a = ring[0], b = ring[n];
                float depth = 0f;
                Vector2 deep = a;
                foreach (Vector2 q in ring) { float d = MapGeom.SegDist(q, a, b); if (d > depth) { depth = d; deep = q; } }
                if (depth < 25f) return;
                // the bay's water must be water
                Vector2 inner = Vector2.Lerp(Mid(a, b), deep, 0.5f);
                if (_field != null && _field.Height(inner.x, inner.y) > -1f) return;
                Feat f = AddFeat("bay", "bay inside the " + of.s.name, MapFeatures.Centroid(ring), ring);
                f.s.line = new[] { Round(a), Round(b) };
                f.s.bearing = OpensTo(a, b, deep);
                f.s.depth = Mathf.Round(depth);
                f.s.width = Mathf.Round((a - b).magnitude);
                f.s.length = f.s.width;
            }

            void IslandHeadlands(int group, MapFeatures.Piece p, Feat of)
            {
                List<Vector3> arms;
                if (!_armsOf.TryGetValue(group, out arms)) return;
                var used = new List<string>();
                foreach (Vector3 arm in arms)
                {
                    Vector2 tip = new Vector2(arm.y, arm.z);
                    if (!MapFeatures.Contains(p.outline, tip - Dir(arm.x) * 3f)) continue;   // the arm went in with the island
                    string side = Compass(arm.x);
                    if (used.Contains(side)) continue;
                    used.Add(side);
                    // the outline round the tip: the ring's points within reach of it
                    float reach = Mathf.Max(30f, 0.25f * Mathf.Sqrt(p.area));
                    var ring = new List<Vector2>();
                    foreach (Vector2 q in p.outline) if ((q - tip).magnitude < reach) ring.Add(q);
                    Feat f = AddFeat("headland", side + " headland of the " + of.s.name, tip, ring.Count >= 3 ? ring : null);
                    f.s.points = new[] { Round(tip) };
                    f.s.bearing = Mathf.Round(Mathf.Repeat(arm.x, 360f));
                    f.s.length = Mathf.Round(reach);
                    f.s.width = Mathf.Round(reach);
                }
            }

            /// <summary>Groyne fields laid over each other (one per bank, on the same stretch) are one field.</summary>
            void MergeGroynes()
            {
                for (int i = 0; i < _feats.Count; i++)
                {
                    Feat a = _feats[i];
                    if (a.s.kind != "groyne_field") continue;
                    for (int j = i + 1; j < _feats.Count; j++)
                    {
                        Feat b = _feats[j];
                        if (b.s.kind != "groyne_field") continue;
                        if (!MapFeatures.Contains(a.s.outline, new Vector2(b.s.x, b.s.z)) && !MapFeatures.Contains(b.s.outline, new Vector2(a.s.x, a.s.z))) continue;
                        var all = new List<Vector2>(a.s.outline);
                        all.AddRange(b.s.outline);
                        List<Vector2> hull = Hull(all);
                        Vector2 c = MapFeatures.Centroid(hull);
                        string bank = a.s.bank == b.s.bank ? a.s.bank : "both";
                        a.s.outline = RoundPts(hull);
                        a.s.x = Mathf.Round(c.x * 10f) * 0.1f; a.s.z = Mathf.Round(c.y * 10f) * 0.1f;
                        a.s.length = Mathf.Round((a.s.length * a.s.count + b.s.length * b.s.count) / Mathf.Max(1, a.s.count + b.s.count));
                        a.s.count += b.s.count;
                        a.s.bank = bank;
                        a.s.name = bank == "both" ? "groyne field on both banks" : "groyne field on the " + bank + " bank";
                        RiverPlace(a, c);
                        _feats.RemoveAt(j);
                        j = i;     // look again with the bigger field
                    }
                }
            }

            void GroyneField(List<IslandSpec> specs, List<MapFeatures.Piece> ps)
            {
                var all = new List<Vector2>();
                foreach (MapFeatures.Piece p in ps) all.AddRange(p.outline);
                if (all.Count < 3) return;
                List<Vector2> hull = Hull(all);
                Vector2 c = MapFeatures.Centroid(hull);
                var sides = new HashSet<string>();
                float len = 0f;
                foreach (IslandSpec s in specs)
                {
                    sides.Add(BankOf(new Vector2(s.x, s.z)));
                    len += 2f * s.radius * s.stretch;
                }
                string bank = sides.Count > 1 ? "both" : BankOf(c);
                string name = bank == "both" ? "groyne field on both banks" : "groyne field on the " + bank + " bank";
                Feat f = AddFeat("groyne_field", name, c, hull);
                if (_setting == MapSetting.River) RiverPlace(f, c);
                f.s.bank = bank;
                f.s.count = specs.Count;
                f.s.length = Mathf.Round(len / Mathf.Max(1, specs.Count));
            }

            // ------------------------------------------------------------ passages

            /// <summary>
            /// Narrows: a passage of 12-140 m between two islands (or an island and the shore) near the course, as long as it
            /// is wide; "channel" for the passage of a channel pair. Named after its sides, so made once those are described.
            /// </summary>
            void PassageFeatures()
            {
                var cand = new List<KeyValuePair<float, Action>>();
                var shoreGroups = new HashSet<int>();
                for (int a = 0; a < _pieces.Count; a++)
                {
                    IslandPiece A = _pieces[a];
                    if (A.role == Role.Groyne || A.role == Role.Sandbar || A.area < 200f) continue;
                    if (CourseDistance(A.c) > 1500f) continue;
                    for (int b = a + 1; b < _pieces.Count; b++)
                    {
                        IslandPiece B = _pieces[b];
                        if (B.role == Role.Groyne || B.role == Role.Sandbar || B.area < 200f || B.feat == A.feat) continue;
                        if (A.group == B.group && A.role != Role.Channel) continue;     // within a chain or crescent: part of it
                        if ((A.c - B.c).magnitude > Mathf.Sqrt(A.area) + Mathf.Sqrt(B.area) + 400f) continue;
                        Vector2 pa, pb;
                        float gap = MapFeatures.Gap(A.ring, B.ring, out pa, out pb);
                        if (gap < 12f || gap > 140f) continue;
                        Vector2 mid = Mid(pa, pb);
                        if (!OpenWater(pa, pb)) continue;
                        Vector2 across = (pb - pa).normalized, along = new Vector2(-across.y, across.x);
                        float lo, hi;
                        if (!Overlap(A.ring, B.ring, along, mid, out lo, out hi) || hi - lo < 0.8f * gap) continue;
                        IslandPiece AA = A, BB = B;
                        float g = gap;
                        cand.Add(new KeyValuePair<float, Action>(CourseDistance(mid), () =>
                        {
                            bool channel = AA.group == BB.group && AA.role == Role.Channel;
                            Vector2 e0 = mid + along * lo, e1 = mid + along * hi;
                            var ring = new List<Vector2> { e0 - across * 0.5f * g, e1 - across * 0.5f * g, e1 + across * 0.5f * g, e0 + across * 0.5f * g };
                            Feat f = AddFeat(channel ? "channel" : "narrows",
                                (channel ? "channel between " : "narrow passage between ") + AA.feat.s.description + " and " + BB.feat.s.description,
                                Mid(e0, e1), ring);
                            f.s.description = "the " + f.s.name;
                            f.s.name = channel ? "channel" : g < 40f ? "narrow gap" : "narrow passage";
                            f.fixedText = true;
                            f.s.line = new[] { Round(e0), Round(e1) };
                            f.s.width = Mathf.Round(g);
                            f.s.length = Mathf.Round(hi - lo);
                            f.s.between = new[] { "#" + _feats.IndexOf(AA.feat), "#" + _feats.IndexOf(BB.feat) };
                        }));
                    }
                    // an island and the shore
                    if (_landField != null && _landField.HasLand)
                    {
                        float best = float.MaxValue;
                        Vector2 bp = A.c;
                        foreach (Vector2 q in A.ring)
                        {
                            float w = _landField.LandWater(q.x, q.y);
                            if (w < best) { best = w; bp = q; }
                        }
                        if (best >= 12f && best <= 140f)
                        {
                            const float h = 2f;
                            Vector2 grad = new Vector2(_landField.LandWater(bp.x + h, bp.y) - _landField.LandWater(bp.x - h, bp.y),
                                                       _landField.LandWater(bp.x, bp.y + h) - _landField.LandWater(bp.x, bp.y - h));
                            if (grad.sqrMagnitude < 1e-6f) continue;
                            Vector2 toShore = -grad.normalized;
                            Vector2 mid = bp + toShore * (0.5f * best);
                            if (!OpenWater(bp, bp + toShore * best)) continue;
                            Vector2 beyond = bp + toShore * (best + 4f);
                            if (_field != null && _field.Height(beyond.x, beyond.y) <= 0f) continue;
                            Vector2 along = new Vector2(-toShore.y, toShore.x);
                            // as long as the island's side facing the shore
                            float lo = 0f, hi = 0f;
                            foreach (Vector2 q in A.ring)
                            {
                                if (_landField.LandWater(q.x, q.y) > best + 0.6f * best + 10f) continue;
                                float pr = Vector2.Dot(q - mid, along);
                                lo = Mathf.Min(lo, pr); hi = Mathf.Max(hi, pr);
                            }
                            if (hi - lo < 0.8f * best) continue;
                            if (shoreGroups.Contains(A.group)) continue;
                            shoreGroups.Add(A.group);
                            IslandPiece AA = A;
                            float g = best;
                            string shore = _setting == MapSetting.River ? BankOf(mid + toShore * best) + " bank" : Compass(Bearing(toShore)) + " shore";
                            cand.Add(new KeyValuePair<float, Action>(CourseDistance(mid), () =>
                            {
                                Vector2 e0 = mid + along * lo, e1 = mid + along * hi;
                                var ring = new List<Vector2> { e0 - toShore * 0.5f * g, e1 - toShore * 0.5f * g, e1 + toShore * 0.5f * g, e0 + toShore * 0.5f * g };
                                Feat f = AddFeat("narrows", "narrow passage between " + AA.feat.s.description + " and the " + shore, Mid(e0, e1), ring);
                                f.s.description = "the " + f.s.name;
                                f.s.name = g < 40f ? "narrow gap" : "narrow passage";
                                f.fixedText = true;
                                f.s.line = new[] { Round(e0), Round(e1) };
                                f.s.width = Mathf.Round(g);
                                f.s.length = Mathf.Round(hi - lo);
                                f.s.between = new[] { "#" + _feats.IndexOf(AA.feat), "shore" };
                            }));
                        }
                    }
                }
                cand.Sort((x, y) => x.Key.CompareTo(y.Key));
                var names = new HashSet<string>();
                foreach (Feat f in _feats) names.Add(f.s.description);
                int nMade = 0;
                for (int k = 0; k < cand.Count && nMade < 10; k++)
                {
                    int before = _feats.Count;
                    cand[k].Value();
                    Feat nf = _feats[_feats.Count - 1];
                    if (_feats.Count > before && !names.Add(nf.s.description)) _feats.RemoveAt(_feats.Count - 1);   // the same two sides again
                    else nMade++;
                }
            }

            /// <summary>Whether the water from a to b (an island's shore to another's, or to the land) is open: deeper than
            /// the shallows between its ends.</summary>
            bool OpenWater(Vector2 a, Vector2 b)
            {
                if (_field == null) return true;
                for (int k = 0; k < 3; k++)
                {
                    Vector2 q = Vector2.Lerp(a, b, 0.35f + 0.15f * k);
                    if (_field.Height(q.x, q.y) > (k == 1 ? -1.5f : -0.5f)) return false;
                }
                return true;
            }

            static bool Overlap(List<Vector2> a, List<Vector2> b, Vector2 along, Vector2 mid, out float lo, out float hi)
            {
                float a0 = float.MaxValue, a1 = float.MinValue, b0 = float.MaxValue, b1 = float.MinValue;
                // only the near sides: points within reach of the passage line
                foreach (Vector2 q in a) { float pr = Vector2.Dot(q - mid, along); a0 = Mathf.Min(a0, pr); a1 = Mathf.Max(a1, pr); }
                foreach (Vector2 q in b) { float pr = Vector2.Dot(q - mid, along); b0 = Mathf.Min(b0, pr); b1 = Mathf.Max(b1, pr); }
                lo = Mathf.Max(a0, b0);
                hi = Mathf.Min(a1, b1);
                return hi > lo;
            }
        }
    }
}
