using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace SailSim
{
    /// <summary>
    /// The course of a race map in words, for a language-conditioned policy that also has a compass, GPS
    /// and a chart: compass directions and distances from one course element to the next, which side to
    /// leave each mark on, what the marks look like, and landmarks (islands, hazards) near them.
    ///
    ///   Text(map, 0)    the canonical wording
    ///   Text(map, k)    a paraphrase (k &gt; 0): the same content, other wording, chosen by k
    ///   Steps(map)      one sentence per course element (start, every mark or gate, finish), for a
    ///                   planner that hands a low-level policy one step at a time
    ///
    /// Deterministic: the same map and k give the same text. Works for any map with a course, hand-made
    /// ones included.
    /// </summary>
    public static class CourseInstruction
    {
        public const int Paraphrases = 5;

        public static string Text(RaceMapDefinition map, int variant = 0)
        {
            List<Element> els = Elements(map);
            if (els == null) return "";
            var w = new Wording(map, variant);
            var sb = new StringBuilder();
            for (int i = 0; i < els.Count; i++)
            {
                if (i > 0) sb.Append(' ');
                sb.Append(Sentence(map, els, i, w, true));
            }
            return sb.ToString();
        }

        public static List<string> Steps(RaceMapDefinition map)
        {
            var steps = new List<string>();
            List<Element> els = Elements(map);
            if (els == null) return steps;
            var w = new Wording(map, 0);
            for (int i = 0; i < els.Count; i++) steps.Add(Sentence(map, els, i, w, false));
            return steps;
        }

        // ------------------------------------------------------------------ the course

        sealed class Element
        {
            public CourseWaypoint wp;
            public Vector2 point;        // a mark, or the middle of a line
            public MarkSpec a, b;
        }

        static List<Element> Elements(RaceMapDefinition map)
        {
            if (map == null || map.course == null || map.course.Length < 2) return null;
            var list = new List<Element>();
            foreach (CourseWaypoint wp in map.course)
            {
                var e = new Element { wp = wp, a = map.FindMark(wp.markA) };
                if (e.a == null) return null;
                if (wp.IsLine)
                {
                    e.b = map.FindMark(wp.markB);
                    if (e.b == null) return null;
                    e.point = 0.5f * (e.a.Position + e.b.Position);
                }
                else e.point = e.a.Position;
                list.Add(e);
            }
            return list;
        }

        // ------------------------------------------------------------------ sentences

        static string Sentence(RaceMapDefinition map, List<Element> els, int i, Wording w, bool joined)
        {
            Element e = els[i];
            string s;
            if (e.wp.kind == WaypointKind.StartLine)
            {
                Vector2 d = els[1].point - e.point;
                s = w.Pick(
                    "After the start signal, cross the start line between " + LineEnds(e) + ", heading " + Compass(d) + ".",
                    "When the countdown ends, sail " + Compass(d) + " across the start line between " + LineEnds(e) + ".",
                    "Start by crossing the line between " + LineEnds(e) + " towards the " + Compass(d) + " once the start signal has gone.");
                return s;
            }
            Vector2 leg = e.point - els[i - 1].point;
            string go = w.Go(leg);
            string hazards = HazardClause(map, els[i - 1].point, e.point, w);
            string then = joined ? w.Then() : "";
            switch (e.wp.kind)
            {
                case WaypointKind.RoundPort:
                case WaypointKind.RoundStarboard:
                {
                    bool port = e.wp.kind == WaypointKind.RoundPort;
                    string mark = MarkLook(e.a) + Landmark(map, e.point, w);
                    s = w.Pick(
                        then + go + " to " + mark + " and leave it to " + (port ? "port" : "starboard") + ".",
                        then + go + " to " + mark + " and round it, keeping it on your " + (port ? "left (port) side" : "right (starboard) side") + ".",
                        then + "round " + mark + " " + (port ? "to port, counter-clockwise" : "to starboard, clockwise") + "; it lies " + w.Where(leg) + ".");
                    break;
                }
                case WaypointKind.Gate:
                    s = w.Pick(
                        then + go + " and pass between the two " + GateWords(e, true) + Landmark(map, e.point, w) + ".",
                        then + "sail through the gate formed by two " + GateWords(e, false) + ", " + w.Where(leg) + ".",
                        then + go + " to the gate and sail between its two " + GateWords(e, false) + ".");
                    break;
                default:   // finish
                    s = w.Pick(
                        then + go + " and cross the finish line between " + LineEnds(e) + ".",
                        then + "finish by crossing the line between " + LineEnds(e) + ", " + w.Where(leg) + ".",
                        then + go + " to the finish and cross the line between " + LineEnds(e) + ".");
                    break;
            }
            string wind = WindClause(map, leg, w);
            if (wind != null) s += " " + wind;
            if (hazards != null) s += " " + hazards;
            return Capitalise(s);
        }

        static string LineEnds(Element e)
        {
            MarkSpec boat = e.a.kind == MarkKind.CommitteeBoat ? e.a : e.b.kind == MarkKind.CommitteeBoat ? e.b : null;
            MarkSpec other = boat == e.a ? e.b : e.a;
            if (boat != null) return "the white committee boat and " + MarkLook(other);
            return MarkLook(e.a) + " and " + MarkLook(e.b);
        }

        static string Colour(MarkSpec m)
        {
            switch (m.kind)
            {
                case MarkKind.CourseMark: return "yellow";
                case MarkKind.GateMark: return "orange";
                case MarkKind.StartPin: return "orange";
                case MarkKind.CommitteeBoat: return "white";
                case MarkKind.PortHand: return "red";
                case MarkKind.StarboardHand: return "green";
                default: return "black and red";
            }
        }

        /// <summary>"orange gate buoys" (the classic gate marks), else the pair as they look: "pink cylinders".</summary>
        static string GateWords(Element e, bool gate)
        {
            if (e.a.look == null && (e.b == null || e.b.look == null)) return Colour(e.a) + (gate ? " gate buoys" : " buoys");
            BuoyLook a = BuoyLook.Of(e.a), b = e.b != null ? BuoyLook.Of(e.b) : null;
            if (b != null && a != null && b.Words() != a.Words()) return "buoys, " + Article(a.Words()) + " and " + Article(b.Words());
            return a != null ? Plural(a.ColourWords() + " " + BuoyLook.Noun(a.shape)) : Colour(e.a) + " buoys";
        }

        static string Plural(string s)
        {
            if (s.EndsWith("s")) return s + "es";
            return s + "s";
        }

        static string Article(string words)
        {
            return "the " + words;
        }

        static string MarkLook(MarkSpec m)
        {
            if (m.look != null && m.kind != MarkKind.CommitteeBoat) return "the " + m.look.Words();
            switch (m.kind)
            {
                case MarkKind.CourseMark: return "the yellow buoy";
                case MarkKind.GateMark: return "the orange gate buoy";
                case MarkKind.StartPin: return "the orange pin buoy";
                case MarkKind.CommitteeBoat: return "the white committee boat";
                case MarkKind.PortHand: return "the red buoy";
                case MarkKind.StarboardHand: return "the green buoy";
                default: return "the danger mark";
            }
        }

        /// <summary>", which has an island about 120 m to its east" for the nearest island close to a mark.</summary>
        static string Landmark(RaceMapDefinition map, Vector2 p, Wording w)
        {
            IslandSpec best = null;
            float bestGap = float.MaxValue;
            if (map.islands != null)
                foreach (IslandSpec s in map.islands)
                {
                    if (s.name != null && s.name.StartsWith("Groyne")) continue;   // a jetty from the bank, not an island
                    if (s.submerge > 0f || (s.name != null && s.name.StartsWith("Reef rock"))) continue;   // shallows, not islands
                    float gap = (new Vector2(s.x, s.z) - p).magnitude - s.radius * Mathf.Max(1f, s.stretch);
                    if (gap < bestGap) { bestGap = gap; best = s; }
                }
            if (best == null || bestGap > 220f) return "";
            Vector2 toIsland = new Vector2(best.x, best.z) - p;
            string size = best.radius < 25f ? "a small island" : best.radius < 80f ? "an island" : "a large island";
            string dist = Metres(Mathf.Max(20f, bestGap));
            return w.Pick(
                " (with " + size + " about " + dist + " to its " + Compass(toIsland) + ")",
                " (" + size + " lies about " + dist + " " + Compass(toIsland) + " of it)",
                " (about " + dist + " from " + size + " to its " + Compass(toIsland) + ")");
        }

        /// <summary>Hazards close to the line of a leg, as a sentence, or null.</summary>
        static string HazardClause(RaceMapDefinition map, Vector2 a, Vector2 b, Wording w)
        {
            var seen = new List<string>();
            float Near(Vector2 c) { return MapGeometry.SegDist(c, a, b); }
            foreach (RockClusterSpec r in map.rockClusters) if (Near(r.center) < r.radius + 25f) Add(seen, "rocks");
            foreach (BarrelFieldSpec f in map.barrelFields) if (Near(f.center) < 0.5f * f.across + 15f) Add(seen, "a field of floating barrels");
            foreach (WhirlpoolSpec p in map.whirlpools) if (Near(p.center) < p.radius + 30f) Add(seen, "a whirlpool");
            foreach (WhaleSpec h in map.whales) if (Near(h.center) < h.loopRadius + 20f) Add(seen, "whales");
            foreach (NpcRouteSpec n in map.npcRoutes)
                if (MapGeometry.SegmentsCross(a, b, n.a, n.b)) Add(seen, "motorboat traffic");
            // shoals by the marks that warn of them: their marks are "shoal-<n>-<k>" for the island "Shoal <n>"
            if (map.islands != null)
                foreach (IslandSpec s in map.islands)
                {
                    if (s.submerge <= 0f || s.name == null || !s.name.StartsWith("Shoal ")) continue;
                    if (Near(new Vector2(s.x, s.z)) > s.radius * Mathf.Max(1f, s.stretch) + 40f) continue;
                    string prefix = "shoal-" + s.name.Substring(6) + "-";
                    MarkSpec mark = null;
                    float md = float.MaxValue;
                    foreach (MarkSpec m in map.marks)
                        if (m.id != null && m.id.StartsWith(prefix) && Near(m.Position) < md) { md = Near(m.Position); mark = m; }
                    Add(seen, mark != null ? "shallows marked by " + MarkLook(mark) : "shallows");
                }
            if (seen.Count == 0) return null;
            string list = seen.Count == 1 ? seen[0] : string.Join(", ", seen.GetRange(0, seen.Count - 1).ToArray()) + " and " + seen[seen.Count - 1];
            return w.Pick("Watch out for " + list + " on the way.", "Expect " + list + " on this leg.", "Look out for " + list + ".");
        }

        /// <summary>A leg too close to the wind (the map's design wind) to sail straight: it needs tacking.</summary>
        static string WindClause(RaceMapDefinition map, Vector2 leg, Wording w)
        {
            float bearing = Mathf.Atan2(leg.x, leg.y) * Mathf.Rad2Deg;
            if (Mathf.Abs(Mathf.DeltaAngle(bearing, map.designWindDeg)) >= 45f) return null;
            return w.Pick("This leg is upwind, so you will have to tack.",
                          "The wind is against you here: tack your way up.",
                          "It is a beat into the wind, so zigzag (tack) towards it.");
        }

        static void Add(List<string> l, string s) { if (!l.Contains(s)) l.Add(s); }

        // ------------------------------------------------------------------ words

        static readonly string[] Compass16 =
        {
            "north", "north-north-east", "north-east", "east-north-east", "east", "east-south-east", "south-east", "south-south-east",
            "south", "south-south-west", "south-west", "west-south-west", "west", "west-north-west", "north-west", "north-north-west",
        };

        static string Compass(Vector2 d)
        {
            float b = Mathf.Repeat(Mathf.Atan2(d.x, d.y) * Mathf.Rad2Deg, 360f);
            return Compass16[Mathf.RoundToInt(b / 22.5f) % 16];
        }

        static string Metres(float m)
        {
            float step = m < 100f ? 10f : m < 500f ? 25f : 50f;
            return (Mathf.Round(m / step) * step).ToString("0", CultureInfo.InvariantCulture) + " m";
        }

        static string Capitalise(string s) { return s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s.Substring(1); }

        /// <summary>Chooses among equivalent wordings: always the first for variant 0, else by a stream seeded from the map and the variant.</summary>
        sealed class Wording
        {
            readonly bool _canonical;
            SmallRng _rng;

            public Wording(RaceMapDefinition map, int variant)
            {
                _canonical = variant == 0;
                unchecked
                {
                    uint h = 2166136261u;
                    foreach (char c in map.name ?? "") h = (h ^ c) * 16777619u;
                    h = (h ^ (uint)variant) * 16777619u;
                    // avalanche, so neighbouring variants do not draw correlated streams
                    h ^= h >> 16; h *= 0x7FEB352Du; h ^= h >> 15; h *= 0x846CA68Bu; h ^= h >> 16;
                    _rng = new SmallRng(h);
                }
            }

            public string Pick(params string[] options)
            {
                if (_canonical) return options[0];
                return options[Mathf.Min(options.Length - 1, (int)(_rng.Next01() * options.Length))];
            }

            public string Then() { return Pick("then ", "next, ", "after that, ", "then "); }

            public string Go(Vector2 leg)
            {
                string dist = Metres(leg.magnitude), dir = Compass(leg);
                return Pick("sail about " + dist + " " + dir,
                            "head " + dir + " for about " + dist,
                            "sail " + dir + " for roughly " + dist,
                            "steer " + dir + " for about " + dist);
            }

            public string Where(Vector2 leg)
            {
                return Pick("about " + Metres(leg.magnitude) + " to the " + Compass(leg),
                            "roughly " + Metres(leg.magnitude) + " further " + Compass(leg));
            }
        }
    }

    /// <summary>Small 2-D helpers (x = east, y = north).</summary>
    public static class MapGeometry
    {
        public static float SegDist(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float l2 = ab.sqrMagnitude;
            float t = l2 < 1e-6f ? 0f : Mathf.Clamp01(Vector2.Dot(p - a, ab) / l2);
            return (p - (a + t * ab)).magnitude;
        }

        public static bool SegmentsCross(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            float Cross(Vector2 u, Vector2 v) { return u.x * v.y - u.y * v.x; }
            float d1 = Cross(b - a, c - a), d2 = Cross(b - a, d - a), d3 = Cross(d - c, a - c), d4 = Cross(d - c, b - c);
            return d1 * d2 < 0f && d3 * d4 < 0f;
        }
    }
}
