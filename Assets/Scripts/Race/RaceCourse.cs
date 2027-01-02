using System;
using UnityEngine;

namespace SailSim
{
    /// <summary>What a mark looks like and how it floats. Lateral marks follow IALA region A (Europe).</summary>
    public enum MarkKind
    {
        CourseMark,      // big yellow inflatable, rounded during the race
        GateMark,        // orange inflatable, one of a pair the boats sail between
        StartPin,        // orange buoy at the port end of the start / finish line
        CommitteeBoat,   // anchored motor boat at the starboard end of the line
        PortHand,        // red can: keep on port when following the buoyage direction
        StarboardHand,   // green cone: keep on starboard
        IsolatedDanger,  // black / red pillar with two balls: rock with navigable water around it
        // navigation marks and other buoys of the generated maps (MapGenerator.NavMarks, MarkBuilder)
        CardinalNorth,   // black over yellow, two cones pointing up: safe water to the north
        CardinalEast,    // black yellow black, cones base to base
        CardinalSouth,   // yellow over black, two cones pointing down
        CardinalWest,    // yellow black yellow, cones point to point
        SafeWater,       // red and white vertical stripes, a red ball on top: fairway, channel entrance
        SpecialMark,     // yellow, a yellow X on top: fish farms, swimming areas, cables
        Mooring,         // white or orange ball a boat ties up to
        FishingFloat,    // small float with a flag pole: pots and nets
        ChannelPole,     // pole or withy standing in shallow water
        RacingMark       // an inflatable racing mark the course does not use (laid for another course)
    }

    [Serializable]
    public class MarkSpec
    {
        public string id;
        public MarkKind kind;
        public float x;
        public float z;
        public string label;
        /// <summary>How the buoy looks (shape, colours, size, a number on it); null = its kind's own look.</summary>
        public BuoyLook look;
        /// <summary>No light on it, whatever its kind: a scenario's own buoys, told apart by their paint alone.</summary>
        public bool unlit;

        public MarkSpec() { }

        public MarkSpec(string id, MarkKind kind, float x, float z, string label = null)
        {
            this.id = id;
            this.kind = kind;
            this.x = x;
            this.z = z;
            this.label = label ?? id;
        }

        public Vector2 Position { get { return new Vector2(x, z); } }
    }

    public enum WaypointKind
    {
        StartLine,       // cross between markA and markB towards the first mark, after the gun
        RoundPort,       // round markA leaving it to port (counter-clockwise seen from above)
        RoundStarboard,  // round markA leaving it to starboard (clockwise)
        Gate,            // sail between markA and markB in the direction of the leg
        FinishLine       // cross between markA and markB in the direction of the leg
    }

    [Serializable]
    public class CourseWaypoint
    {
        public WaypointKind kind;
        public string markA;
        public string markB;
        public string label;
        /// <summary>
        /// Optional points the course autopilot sails through on the way to this waypoint
        /// (e.g. around an island). Not part of the racing rules.
        /// </summary>
        public Vector2[] autopilotVia = new Vector2[0];

        public CourseWaypoint() { }

        public CourseWaypoint(WaypointKind kind, string markA, string markB, string label, params Vector2[] via)
        {
            this.kind = kind;
            this.markA = markA;
            this.markB = markB;
            this.label = label;
            autopilotVia = via ?? new Vector2[0];
        }

        public bool IsLine
        {
            get { return kind == WaypointKind.StartLine || kind == WaypointKind.Gate || kind == WaypointKind.FinishLine; }
        }
    }

    /// <summary>
    /// A field of floating barrels to weave through: staggered rows across the direction boats
    /// sail through it, some gaps left out at random (seeded).
    /// </summary>
    [Serializable]
    public class BarrelFieldSpec
    {
        public Vector2 center;
        public float axisDeg;              // compass direction boats sail through the field
        public float across = 70f;         // m, field width across that direction
        public float depth = 36f;          // m, along it
        public float spacing = 9f;         // m between neighbouring barrels
        public float fill = 0.85f;         // fraction of grid spots that get a barrel
        public float jitter = 0.2f;        // random offset, fraction of spacing
        public float driftRadius = 1f;     // m, each barrel wanders on a small circle
        public int seed = 1;
    }

    /// <summary>A floating power-up: the first boat to touch it gets one speed kick, then it is gone until the restart.</summary>
    [Serializable]
    public class BoostPickupSpec
    {
        public Vector2 position;
        public float kick = 3.5f;          // m/s added along the bow
        public float radius = 4f;          // m, pick-up distance from the boat's centre
    }

    /// <summary>A cluster of rocks awash: weathered boulders 1-4 m above the water (seeded), solid.</summary>
    [Serializable]
    public class RockClusterSpec
    {
        public Vector2 center;
        public float radius = 10f;         // m, the rocks are spread within this
        public int count = 7;
        public float minHeight = 4f;       // the boulders' build: taller for their width with more (4-13; they stand 1-4 m out of the water)
        public float maxHeight = 12f;
        public int seed = 1;
    }

    /// <summary>
    /// A motorboat driving a fixed loop: from a to b on one side, a U-turn of turnRadius round b,
    /// back on the other side and round a. Position follows SimTime, so it is deterministic.
    /// </summary>
    [Serializable]
    public class NpcRouteSpec
    {
        public string name = "Motorboat";
        public Vector2 a;
        public Vector2 b;
        public float turnRadius = 14f;     // m
        public float speed = 6f;           // m/s
        public float startOffset;          // m along the loop at SimTime 0
        public float scale = 1f;           // 1 = 5.5 m motorboat; 0.5 = jet ski size, 2 = small ferry
        public Color hull = new Color(0.95f, 0.95f, 0.97f);
        public Color stripe = new Color(0.8f, 0.1f, 0.08f);
        public bool pilot;                 // a pilot vessel on duty: white over red lights at the masthead
    }

    /// <summary>
    /// A whale swimming a circle under water. Every 'cycle' seconds a ring of bubbles marks where it
    /// will come up - aimed at where the nearest boat is heading - and 'warning' seconds later it
    /// bursts out, blows a spout and throws boats it comes up under off their line.
    /// </summary>
    [Serializable]
    public class WhaleSpec
    {
        public Vector2 center;
        public float loopRadius = 22f;     // m, the circle it swims
        public float speed = 3f;           // m/s
        public float cycle = 18f;          // s between surfacings
        public float warning = 2.5f;       // s of bubbles before it comes up
        public float bounceRadius = 9f;    // m, size of the warning oval (0.8x long along its path, 0.4x wide)
        public float timeOffset;           // s, shifts its schedule
        public bool clockwise;
    }

    /// <summary>A whirlpool: a current spiralling inwards, fastest at the centre, that carries boats round and in.</summary>
    [Serializable]
    public class WhirlpoolSpec
    {
        public Vector2 center;
        public float radius = 15f;         // m
        public float maxCurrent = 6f;      // m/s near the centre (falls off ~1/r towards the rim)
        public bool clockwise = true;      // seen from above
    }

    /// <summary>A patch of stronger (gust) or weaker (calm) wind, factor applied to the wind speed.</summary>
    [Serializable]
    public class WindPatchSpec
    {
        public Vector2 center;
        public float radius = 20f;         // m (full effect in the inner half, fading to the rim)
        public float factor = 1.35f;       // > 1 gust, < 1 calm
    }

    /// <summary>A complete race area: islands, marks, the course and where boats start.</summary>
    [Serializable]
    public class RaceMapDefinition
    {
        public string name = "Map";
        public string description = "";
        /// <summary>Wind direction (from) the course is laid for.</summary>
        public float designWindDeg = 0f;
        public IslandSpec[] islands = new IslandSpec[0];
        public float seabedDepth = 25f;
        public float maxIslandHeight = 40f;
        public MarkSpec[] marks = new MarkSpec[0];
        /// <summary>First entry must be a StartLine, last a FinishLine.</summary>
        public CourseWaypoint[] course = new CourseWaypoint[0];
        /// <summary>Pre-start positions, one per boat (x, z).</summary>
        public Vector2[] startSlots = new Vector2[0];
        public float startHeadingDeg = 45f;
        /// <summary>Seconds from (re)start to the starting signal.</summary>
        public float countdownSeconds = 60f;
        public float fogStart = 300f;
        public float fogEnd = 2200f;
        /// <summary>Mean wind speed for this map (m/s); 0 keeps the environment default.</summary>
        public float windSpeed = 0f;
        /// <summary>Boat performance for this map; null keeps the realistic boat.</summary>
        public BoatTuning tuning;
        /// <summary>Action on the course: barrels, speed power-ups, motorboats crossing, rocks.</summary>
        public BarrelFieldSpec[] barrelFields = new BarrelFieldSpec[0];
        public BoostPickupSpec[] boostPickups = new BoostPickupSpec[0];
        public NpcRouteSpec[] npcRoutes = new NpcRouteSpec[0];
        public RockClusterSpec[] rockClusters = new RockClusterSpec[0];
        public WhaleSpec[] whales = new WhaleSpec[0];
        public WhirlpoolSpec[] whirlpools = new WhirlpoolSpec[0];
        public WindPatchSpec[] windPatches = new WindPatchSpec[0];
        /// <summary>Land round the water (lakes, rivers, coasts); none (no water shapes in it) = the open sea.</summary>
        public LandSpec land;
        /// <summary>Built things: lighthouses, piers, fish farms, moored boats, ... (LandmarkBuilder). Scenery and obstacles.</summary>
        public LandmarkSpec[] landmarks = new LandmarkSpec[0];
        /// <summary>Named natural places (bays, headlands, river bends, ...) for instructions; MapFeatures.</summary>
        public MapFeatureSpec[] features = new MapFeatureSpec[0];
        /// <summary>The generator's setting ("open", "lake", "river", "coast"), for the appearance (water colour, ...).</summary>
        public string setting = "open";
        /// <summary>The look the game shows this map in (the config or command line wins); null = the default look. Sessions choose their own.</summary>
        [NonSerialized] public AppearanceSpec appearance;
        /// <summary>Side of a generated map's area, m (a square centred on the origin, MapGenParams.areaSize); 0 = none (hand-made maps).</summary>
        public float areaSize = 0f;
        public Rect Area { get { return new Rect(-0.5f * areaSize, -0.5f * areaSize, areaSize, areaSize); } }

        public Vector3 StartPosition(int slot)
        {
            if (startSlots == null || startSlots.Length == 0) return Vector3.zero;
            Vector2 p = startSlots[Mathf.Clamp(slot, 0, startSlots.Length - 1)];
            return new Vector3(p.x, 0f, p.y);
        }

        public MarkSpec FindMark(string id)
        {
            if (marks == null || id == null) return null;
            for (int i = 0; i < marks.Length; i++)
                if (marks[i] != null && marks[i].id == id) return marks[i];
            return null;
        }
    }
}
