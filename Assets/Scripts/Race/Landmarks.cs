using System;
using System.Collections.Generic;
using UnityEngine;

namespace SailSim
{
    /// <summary>Built things on and by the water (MapGenerator.PlaceLandmarks places them, LandmarkBuilder builds them).</summary>
    public enum LandmarkKind
    {
        Lighthouse,    // a tower on a headland, a shore or a small island; banded, striped, plain or stone
        Beacon,        // a small painted tower on a rock or a shoal
        Pier,          // a jetty on piles from the shore, sometimes with a T head and small boats along it
        Marina,        // floating pontoons with fingers and boats in the berths
        Breakwater,    // a rubble mole from the shore with a light at its end
        FishFarm,      // ring pens (sea) or square pens (lake) and a feed barge; yellow special marks at its corners
        MooredBoat,    // a sail or motor boat on a mooring buoy, swinging to the wind
        Village,       // a group of houses near the shore
        House,         // a lone house near the shore
        Church,        // a church with a tall tower and spire
        Boathouse,     // a shed at the waterline, open to the water
        BeachHuts,     // a row of small coloured huts on a beach
        Bridge,        // a bridge over the river, beyond the race area
        WindTurbine,   // an offshore wind turbine, far out
        CargoShip      // a container ship or bulk carrier at anchor, far off
    }

    /// <summary>
    /// One piece of a landmark: a house of a village, a pile row of a pier, a ring of a fish farm, ... Where it stands
    /// (world x, z, ground or base height y), which way it points and how big it is. Solid parts are obstacles at the
    /// waterline: a box length x width turned to heading, or (round) a circle of diameter width.
    /// </summary>
    [Serializable]
    public class LandmarkPart
    {
        public int type;           // what it is, per kind (see LandmarkBuilder)
        public float x;
        public float z;
        public float y;            // m: ground height (on land) or base height (in the water: deck, waterline)
        public float heading;      // deg, compass bearing of the part's length
        public float length;
        public float width;
        public float height;
        public bool solid;         // an obstacle in the water (collider, loaded.land, footprint)
        public bool round;         // the footprint is a circle of diameter width
        public bool keepClear;     // not solid itself (no collider, no footprint), but no way through: the generator, the bot's router and loaded.land treat it as blocked (a marina's berths)

        public LandmarkPart() { }

        public LandmarkPart(int type, Vector2 p, float y, float heading, float length, float width, float height, bool solid, bool round = false)
        {
            this.type = type;
            x = p.x;
            z = p.y;
            this.y = y;
            this.heading = heading;
            this.length = length;
            this.width = width;
            this.height = height;
            this.solid = solid;
            this.round = round;
        }

        public Vector2 Position { get { return new Vector2(x, z); } }
    }

    /// <summary>One landmark of a map: where it stands and how big it is.</summary>
    [Serializable]
    public class LandmarkSpec
    {
        public string id;
        public LandmarkKind kind;
        public float x;
        public float z;
        /// <summary>deg, the direction its main axis points (a pier out into the water, ...).</summary>
        public float heading;
        /// <summary>m: a circle round (x, z) that holds all of it, for keeping other things (buoys, ...) clear.</summary>
        public float radius;
        public int seed;
        /// <summary>m: its top above the water.</summary>
        public float height;
        /// <summary>Style within the kind (lighthouse paint, boat type, ship type, ...).</summary>
        public int variant;
        /// <summary>Main and second colour (a lighthouse's paint and bands, a hull, a house's walls and roof, ...).</summary>
        public Color main = Color.white;
        public Color accent = Color.red;
        /// <summary>In words, for instructions: "white lighthouse with red bands", "fish farm", ...</summary>
        public string description = "";
        public LandmarkPart[] parts = new LandmarkPart[0];

        public Vector2 Position { get { return new Vector2(x, z); } }
    }

    /// <summary>Builds a map's landmarks and reports them to protocol clients.</summary>
    public static class LandmarkBuilder
    {
        /// <summary>Protocol name of a kind: lighthouse, fish_farm, moored_boat, ...</summary>
        public static string KindName(LandmarkKind k)
        {
            string s = k.ToString();
            var sb = new System.Text.StringBuilder(s.Length + 4);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (char.IsUpper(c) && i > 0) sb.Append('_');
                sb.Append(char.ToLowerInvariant(c));
            }
            return sb.ToString();
        }

        /// <summary>Builds every landmark of the map under parent.</summary>
        public static void Build(RaceMapDefinition map, Transform parent)
        {
            if (map == null || map.landmarks == null || map.landmarks.Length == 0) return;
            var root = new GameObject("Landmarks").transform;
            root.SetParent(parent, false);
            foreach (LandmarkSpec s in map.landmarks)
            {
                if (s == null) continue;
                int before = root.childCount;
                try { LandmarkModels.Build(s, root); }
                catch (Exception e) { Debug.LogWarning("SailSim: landmark " + s.id + " (" + s.kind + "): " + e.Message); }
                if (root.childCount > before) GroundTruthTag.Add(root.GetChild(root.childCount - 1).gameObject, GroundTruth.Class.Landmark, s.id, KindName(s.kind), s.description);
            }
        }

        /// <summary>Circles (x, z, radius) round every part of the map's landmarks, kept free of trees.</summary>
        public static Vector3[] TreeClearings(RaceMapDefinition map)
        {
            var list = new List<Vector3>();
            if (map != null && map.landmarks != null)
                foreach (LandmarkSpec l in map.landmarks)
                {
                    if (l == null || l.parts == null) continue;
                    foreach (LandmarkPart p in l.parts)
                    {
                        // a long part (a bridge's deck and ramps): circles along it, not one round it all
                        int n = p.round ? 1 : Mathf.Max(1, Mathf.FloorToInt(p.length / Mathf.Max(12f, 1.5f * p.width)));
                        float len = p.round ? p.length : p.length / n;
                        for (int i = 0; i < n; i++)
                        {
                            Vector2 c = p.Position + MapGenerator.Dir(p.heading) * ((i + 0.5f - 0.5f * n) * len);
                            list.Add(new Vector3(c.x, c.y, 0.5f * Mathf.Sqrt(len * len + p.width * p.width) + 2.5f));
                        }
                    }
                }
            return list.ToArray();
        }

        /// <summary>
        /// loaded.landmarks: each landmark with its kind, position and footprint:
        /// {id, kind, description, east, north, heading, radius, height, footprint: [[[e, n], ...], ...]}, the
        /// footprint the polygons of its solid parts in the water (empty for things on land).
        /// </summary>
        public static List<object> ProtocolJson(RaceMapDefinition map)
        {
            var list = new List<object>();
            if (map == null || map.landmarks == null) return list;
            foreach (LandmarkSpec s in map.landmarks)
            {
                if (s == null) continue;
                var polys = new List<object>();
                foreach (LandmarkPart p in s.parts)
                {
                    if (!p.solid) continue;
                    var poly = new List<object>();
                    foreach (Vector2 q in Outline(p)) poly.Add(new List<object> { R2(q.x), R2(q.y) });
                    polys.Add(poly);
                }
                list.Add(new Protocol.JsonObject()
                    .Add("id", s.id).Add("kind", KindName(s.kind)).Add("description", s.description)
                    .Add("east", R2(s.x)).Add("north", R2(s.z)).Add("heading", R2(s.heading))
                    .Add("radius", R2(s.radius)).Add("height", R2(s.height))
                    .Add("footprint", polys));
            }
            return list;
        }

        static double R2(float v) { return Math.Round(v, 2); }

        /// <summary>The footprint of a solid part: a box's four corners, or 12 points round a circle.</summary>
        public static Vector2[] Outline(LandmarkPart p)
        {
            Vector2 c = p.Position;
            if (p.round)
            {
                var pts = new Vector2[12];
                float r = 0.5f * p.width;
                for (int i = 0; i < 12; i++) pts[i] = c + r * MapGenerator.Dir(i * 30f);
                return pts;
            }
            Vector2 a = MapGenerator.Dir(p.heading), b = MapGenerator.RightOf(a);
            float hl = 0.5f * p.length, hw = 0.5f * p.width;
            return new[] { c + a * hl + b * hw, c + a * hl - b * hw, c - a * hl - b * hw, c - a * hl + b * hw };
        }

        /// <summary>True where (x, z) is inside the footprint of a solid part.</summary>
        public static bool Inside(LandmarkPart p, float x, float z)
        {
            Vector2 d = new Vector2(x - p.x, z - p.z);
            if (p.round) return d.sqrMagnitude <= 0.25f * p.width * p.width;
            Vector2 a = MapGenerator.Dir(p.heading);
            return Mathf.Abs(Vector2.Dot(d, a)) <= 0.5f * p.length && Mathf.Abs(Vector2.Dot(d, MapGenerator.RightOf(a))) <= 0.5f * p.width;
        }

        /// <summary>True where a landmark's solid parts stand in the water at (x, z), or in a marina's berths (loaded.land marks those cells).</summary>
        public static bool Solid(RaceMapDefinition map, float x, float z)
        {
            if (map == null || map.landmarks == null) return false;
            foreach (LandmarkSpec s in map.landmarks)
            {
                if (s == null) continue;
                float dx = x - s.x, dz = z - s.z;
                if (dx * dx + dz * dz > (s.radius + 2f) * (s.radius + 2f)) continue;
                foreach (LandmarkPart p in s.parts)
                    if ((p.solid || p.keepClear) && Inside(p, x, z)) return true;
            }
            return false;
        }
    }
}
