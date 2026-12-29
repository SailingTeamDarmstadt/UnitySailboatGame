using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace SailSim
{
    /// <summary>The body of a buoy (MarkBuilder builds each from procedural meshes).</summary>
    public enum BuoyShape
    {
        Can,          // float with a flat topped cylinder on it (lateral port hand in IALA)
        Cone,         // float with a cone on it (lateral starboard hand)
        Sphere,       // ball (safe water, special marks, big inflatable balls)
        Pillar,       // float with a slim tower and a platform (cardinals, danger marks, big laterals)
        Spar,         // a thin pole floating upright
        Tetrahedron,  // three sided inflatable racing mark
        Cylinder,     // tall inflatable racing cylinder with a rounded top edge
        Inflatable,   // inflatable racing mark with a dome top and a band (the classic yellow course mark)
        MooringBall,  // small ball a boat ties up to
        Float,        // small float of a fishing pot or net, with a flag pole
        Pole          // pole or withy standing on the bottom in shallow water
    }

    /// <summary>What sits on top of a buoy (IALA topmarks).</summary>
    public enum BuoyTopmark
    {
        None,
        Can,                // port hand (region A: red, B: green)
        Cone,               // starboard hand, point up
        ConesUp,            // north cardinal
        ConesDown,          // south cardinal
        ConesBaseToBase,    // east cardinal
        ConesPointToPoint,  // west cardinal
        TwoBalls,           // isolated danger
        Ball,               // safe water
        Cross               // special mark (an X)
    }

    /// <summary>
    /// How a buoy looks, beyond its <see cref="MarkKind"/>: shape, paint, size, topmark, a flag and a number or
    /// letter painted on it. Null on a <see cref="MarkSpec"/> = the kind's own look (<see cref="Default"/>).
    /// Colours are paint names (<see cref="Palette"/>): what an instruction calls the buoy, whatever the light
    /// makes of it. Weathering (fading, dirt, weed at the waterline) is drawn when the buoy is built.
    /// </summary>
    [Serializable]
    public class BuoyLook
    {
        public BuoyShape shape = BuoyShape.Can;
        /// <summary>Paint, top to bottom in horizontal bands; with stripes, the colours of the vertical stripes.</summary>
        public string[] colors = { "yellow" };
        public bool stripes;
        public BuoyTopmark topmark = BuoyTopmark.None;
        /// <summary>Colour of the topmark; null = the first paint colour (black on cardinals).</summary>
        public string topmarkColor;
        /// <summary>Size, 1 = the usual size of its shape (0.5 to 2).</summary>
        public float scale = 1f;
        /// <summary>Digits or letters painted on (at most 3), or null.</summary>
        public string number;
        /// <summary>Colour of a flag on a short pole on top, or null for none.</summary>
        public string flag;
        /// <summary>Lateral marks: the IALA buoyage region, "A" (red to port, Europe, Africa, Asia) or "B" (red to
        /// starboard, the Americas, Japan, Korea, the Philippines), going with the buoyage direction; else null.</summary>
        public string region;

        public BuoyLook Clone()
        {
            var l = (BuoyLook)MemberwiseClone();
            l.colors = (string[])colors.Clone();
            return l;
        }

        // ------------------------------------------------------------------ paint

        /// <summary>The paint colours a look may use, by name.</summary>
        public static readonly Dictionary<string, Color> Palette = new Dictionary<string, Color>
        {
            { "red", new Color(0.8f, 0.07f, 0.06f) },
            { "green", new Color(0.05f, 0.55f, 0.18f) },
            { "yellow", new Color(1f, 0.82f, 0.05f) },
            { "orange", new Color(1f, 0.42f, 0.05f) },
            { "pink", new Color(1f, 0.35f, 0.62f) },
            { "white", new Color(0.94f, 0.94f, 0.95f) },
            { "black", new Color(0.06f, 0.06f, 0.07f) },
            { "blue", new Color(0.08f, 0.2f, 0.65f) },
            { "grey", new Color(0.45f, 0.46f, 0.48f) },
            { "brown", new Color(0.36f, 0.25f, 0.15f) },
        };

        public static Color Paint(string name)
        {
            Color c;
            return name != null && Palette.TryGetValue(name, out c) ? c : Palette["yellow"];
        }

        public static bool IsColour(string name) { return name != null && Palette.ContainsKey(name); }

        public static readonly string[] ShapeNames =
            { "can", "cone", "sphere", "pillar", "spar", "tetrahedron", "cylinder", "inflatable", "mooring_ball", "float", "pole" };
        public static readonly string[] TopmarkNames =
            { "none", "can", "cone", "cones_up", "cones_down", "cones_base_to_base", "cones_point_to_point", "two_balls", "ball", "cross" };

        public static string ShapeName(BuoyShape s) { return ShapeNames[(int)s]; }
        public static string TopmarkName(BuoyTopmark t) { return TopmarkNames[(int)t]; }

        public static bool TryParseShape(string name, out BuoyShape s)
        {
            int i = Array.IndexOf(ShapeNames, (name ?? "").Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_'));
            s = i >= 0 ? (BuoyShape)i : BuoyShape.Can;
            return i >= 0;
        }

        public static bool TryParseTopmark(string name, out BuoyTopmark t)
        {
            int i = Array.IndexOf(TopmarkNames, (name ?? "").Trim().ToLowerInvariant().Replace(' ', '_').Replace('-', '_'));
            t = i >= 0 ? (BuoyTopmark)i : BuoyTopmark.None;
            return i >= 0;
        }

        // ------------------------------------------------------------------ size

        /// <summary>m: radius at the waterline (the collider's), at scale 1.</summary>
        public static float ShapeRadius(BuoyShape s)
        {
            switch (s)
            {
                case BuoyShape.Can: return 0.85f;
                case BuoyShape.Cone: return 0.85f;
                case BuoyShape.Sphere: return 0.8f;
                case BuoyShape.Pillar: return 1.0f;
                case BuoyShape.Spar: return 0.22f;
                case BuoyShape.Tetrahedron: return 1.25f;
                case BuoyShape.Cylinder: return 0.9f;
                case BuoyShape.Inflatable: return 0.95f;
                case BuoyShape.MooringBall: return 0.45f;
                case BuoyShape.Float: return 0.25f;
                default: return 0.1f;   // pole
            }
        }

        /// <summary>m: height of the body above the waterline (without topmark or flag), at scale 1.</summary>
        public static float ShapeHeight(BuoyShape s)
        {
            switch (s)
            {
                case BuoyShape.Can: return 1.8f;
                case BuoyShape.Cone: return 2.4f;
                case BuoyShape.Sphere: return 1.5f;
                case BuoyShape.Pillar: return 3.3f;
                case BuoyShape.Spar: return 3.0f;
                case BuoyShape.Tetrahedron: return 2.4f;
                case BuoyShape.Cylinder: return 2.2f;
                case BuoyShape.Inflatable: return 2.6f;
                case BuoyShape.MooringBall: return 0.7f;
                case BuoyShape.Float: return 0.35f;
                default: return 3.2f;
            }
        }

        public float Radius { get { return ShapeRadius(shape) * Mathf.Clamp(scale, 0.5f, 2f); } }
        public float Height { get { return ShapeHeight(shape) * Mathf.Clamp(scale, 0.5f, 2f); } }

        /// <summary>m: radius at the waterline of a mark as built (its look, else its kind's).</summary>
        public static float MarkRadius(MarkSpec m)
        {
            BuoyLook l = m.look;
            if (l != null) return Mathf.Round(l.Radius * 100f) / 100f;
            switch (m.kind)
            {
                case MarkKind.CourseMark: return 1.0f;
                case MarkKind.GateMark: return 0.9f;
                case MarkKind.StartPin: return 0.75f;
                case MarkKind.CommitteeBoat: return 5.2f;   // a 3.2 x 10 m launch: half its diagonal
                case MarkKind.PortHand: case MarkKind.StarboardHand: case MarkKind.IsolatedDanger: return 0.8f;
            }
            l = Default(m.kind);
            return l != null ? Mathf.Round(l.Radius * 100f) / 100f : 0.8f;
        }

        // ------------------------------------------------------------------ the kinds' own looks

        /// <summary>
        /// What a mark of this kind looks like when its spec has no look (IALA region A for the lateral marks);
        /// null for the committee boat. The classic kinds (course, gate, pin, lateral, danger marks) are drawn by
        /// their own builders as they always were; these looks describe them.
        /// </summary>
        public static BuoyLook Default(MarkKind k)
        {
            switch (k)
            {
                case MarkKind.CourseMark: return new BuoyLook { shape = BuoyShape.Inflatable, colors = new[] { "yellow" }, flag = "red" };
                case MarkKind.GateMark: return new BuoyLook { shape = BuoyShape.Inflatable, colors = new[] { "orange" }, flag = "yellow" };
                case MarkKind.StartPin: return new BuoyLook { shape = BuoyShape.Sphere, colors = new[] { "orange" }, flag = "orange", scale = 0.9f };
                case MarkKind.CommitteeBoat: return null;
                case MarkKind.PortHand: return Lateral(true, false, BuoyShape.Can);
                case MarkKind.StarboardHand: return Lateral(false, false, BuoyShape.Cone);
                case MarkKind.IsolatedDanger: return Danger(BuoyShape.Pillar);
                case MarkKind.CardinalNorth: return Cardinal(k, BuoyShape.Pillar);
                case MarkKind.CardinalEast: return Cardinal(k, BuoyShape.Pillar);
                case MarkKind.CardinalSouth: return Cardinal(k, BuoyShape.Pillar);
                case MarkKind.CardinalWest: return Cardinal(k, BuoyShape.Pillar);
                case MarkKind.SafeWater: return new BuoyLook { shape = BuoyShape.Sphere, colors = new[] { "red", "white" }, stripes = true, topmark = BuoyTopmark.Ball, topmarkColor = "red" };
                case MarkKind.SpecialMark: return new BuoyLook { shape = BuoyShape.Can, colors = new[] { "yellow" }, topmark = BuoyTopmark.Cross };
                case MarkKind.Mooring: return new BuoyLook { shape = BuoyShape.MooringBall, colors = new[] { "white" } };
                case MarkKind.FishingFloat: return new BuoyLook { shape = BuoyShape.Float, colors = new[] { "orange" }, flag = "black" };
                case MarkKind.ChannelPole: return new BuoyLook { shape = BuoyShape.Pole, colors = new[] { "brown" } };
                case MarkKind.RacingMark: return new BuoyLook { shape = BuoyShape.Cylinder, colors = new[] { "yellow" } };
            }
            return null;
        }

        /// <summary>A lateral mark: port or starboard hand, IALA region A (red to port) or B (red to starboard).</summary>
        public static BuoyLook Lateral(bool port, bool regionB, BuoyShape shape)
        {
            string c = port != regionB ? "red" : "green";
            return new BuoyLook { shape = shape, colors = new[] { c }, topmark = port ? BuoyTopmark.Can : BuoyTopmark.Cone, region = regionB ? "B" : "A" };
        }

        public static BuoyLook Cardinal(MarkKind k, BuoyShape shape)
        {
            var l = new BuoyLook { shape = shape, topmarkColor = "black" };
            switch (k)
            {
                case MarkKind.CardinalNorth: l.colors = new[] { "black", "yellow" }; l.topmark = BuoyTopmark.ConesUp; break;
                case MarkKind.CardinalSouth: l.colors = new[] { "yellow", "black" }; l.topmark = BuoyTopmark.ConesDown; break;
                case MarkKind.CardinalEast: l.colors = new[] { "black", "yellow", "black" }; l.topmark = BuoyTopmark.ConesBaseToBase; break;
                default: l.colors = new[] { "yellow", "black", "yellow" }; l.topmark = BuoyTopmark.ConesPointToPoint; break;
            }
            return l;
        }

        public static BuoyLook Danger(BuoyShape shape)
        {
            return new BuoyLook { shape = shape, colors = new[] { "black", "red", "black" }, topmark = BuoyTopmark.TwoBalls, topmarkColor = "black" };
        }

        /// <summary>The look a mark is drawn with (its own, else its kind's), or null (the committee boat).</summary>
        public static BuoyLook Of(MarkSpec m) { return m.look ?? Default(m.kind); }

        // ------------------------------------------------------------------ in words

        /// <summary>"red", "black and yellow", "red and white striped".</summary>
        public string ColourWords()
        {
            var names = new List<string>();
            foreach (string c in colors) if (c != null && !names.Contains(c)) names.Add(c);
            if (names.Count == 0) return "";
            string s = names.Count == 1 ? names[0]
                     : string.Join(", ", names.GetRange(0, names.Count - 1).ToArray()) + " and " + names[names.Count - 1];
            return stripes && names.Count > 1 ? s + " striped" : s;
        }

        /// <summary>"can", "cone", "ball", "pillar buoy", ...</summary>
        public static string Noun(BuoyShape s)
        {
            switch (s)
            {
                case BuoyShape.Can: return "can";
                case BuoyShape.Cone: return "cone";
                case BuoyShape.Sphere: return "ball";
                case BuoyShape.Pillar: return "pillar buoy";
                case BuoyShape.Spar: return "spar buoy";
                case BuoyShape.Tetrahedron: return "tetrahedron";
                case BuoyShape.Cylinder: return "cylinder";
                case BuoyShape.Inflatable: return "buoy";
                case BuoyShape.MooringBall: return "mooring buoy";
                case BuoyShape.Float: return "float";
                default: return "pole";
            }
        }

        /// <summary>"red can", "pink tetrahedron", "yellow buoy number 3" (no article).</summary>
        public string Words()
        {
            string s = ColourWords() + " " + Noun(shape);
            if (!string.IsNullOrEmpty(number)) s += " number " + number;
            return s.Trim();
        }

        /// <summary>A short key of everything that changes the meshes (for caching).</summary>
        public string MeshKey()
        {
            var sb = new StringBuilder();
            sb.Append((int)shape).Append(stripes ? 's' : 'b').Append(colors.Length).Append(':').Append((int)topmark);
            sb.Append(':').Append(flag != null ? 1 : 0);
            return sb.ToString();
        }
    }
}
