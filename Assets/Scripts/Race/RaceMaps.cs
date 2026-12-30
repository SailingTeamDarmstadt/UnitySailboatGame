using UnityEngine;

namespace SailSim
{
    /// <summary>Hand-made race areas.</summary>
    public static partial class RaceMaps
    {
        /// <summary>
        /// "Island Sprint": a 2-3 minute point-to-point minigame course, wind 8 m/s from the north,
        /// arcade boat. No beating: every leg is a reach or a run, with a gybe at each mark.
        ///
        ///   Start   line running north-south at x = 0; boats start west of it heading east.
        ///   Leg 1   beam reach east to Mark 1 (leave to starboard).
        ///   Leg 2   broad reach SW through the Narrows (Northpoint / Kettle) to Mark 2 (leave to port).
        ///   Leg 3   broad reach ESE to Mark 3 (leave to starboard).
        ///   Leg 4   broad reach SW through the Needle (two rocks) to the finish line.
        /// Action: a barrel field on leg 1, five speed power-ups off the direct lines, rock spires
        /// after Mark 2, five motor boats (jet ski to ferry) crossing the course, two whales, a
        /// whirlpool on leg 4 and gust / calm patches.
        /// </summary>
        public static RaceMapDefinition Sprint()
        {
            var map = new RaceMapDefinition();
            map.name = "Island Sprint";
            map.description = "650 m downwind slalom through an island group, 2-3 minutes.";
            map.designWindDeg = 0f;
            map.windSpeed = 8f;
            map.tuning = BoatTuning.Arcade();
            map.seabedDepth = 20f;
            map.maxIslandHeight = 45f;
            map.countdownSeconds = 10f;
            map.fogStart = 250f;
            map.fogEnd = 1400f;

            map.islands = new[]
            {
                new IslandSpec("Northpoint", 45f, -50f, 18f, 9f, 1.2f, 40f, 3) { shelfScale = 0.35f },
                new IslandSpec("Kettle", 150f, -75f, 20f, 12f, 1.3f, 150f, 7) { shelfScale = 0.35f },
                new IslandSpec("Needle West", 100f, -232f, 13f, 7f, 1.2f, 20f, 11) { shelfScale = 0.3f, roughness = 1f },
                new IslandSpec("Needle East", 142f, -292f, 13f, 6f, 1.2f, 100f, 13) { shelfScale = 0.3f, roughness = 1f },
                // the frame
                new IslandSpec("Westland", -260f, -150f, 110f, 30f, 1.5f, 0f, 21),
                new IslandSpec("Eastland", 420f, -120f, 120f, 40f, 1.6f, 10f, 31),
                new IslandSpec("Northcape", 60f, 330f, 150f, 45f, 1.8f, 90f, 41),
                new IslandSpec("Southholm", 100f, -620f, 130f, 25f, 1.8f, 95f, 51),
            };

            map.marks = new[]
            {
                new MarkSpec("committee", MarkKind.CommitteeBoat, 0f, -25f, "Start boat"),
                new MarkSpec("pin", MarkKind.StartPin, 0f, 25f, "Start pin"),
                new MarkSpec("m1", MarkKind.CourseMark, 145f, 32f, "Mark 1"),
                new MarkSpec("m2", MarkKind.CourseMark, 48f, -120f, "Mark 2"),
                new MarkSpec("m3", MarkKind.CourseMark, 185f, -208f, "Mark 3"),
                new MarkSpec("finish-boat", MarkKind.CommitteeBoat, 62f, -337f, "Finish boat"),
                new MarkSpec("finish-pin", MarkKind.StartPin, 34f, -303f, "Finish pin"),
            };

            map.course = new[]
            {
                new CourseWaypoint(WaypointKind.StartLine, "committee", "pin", "Start"),
                // bot route: round the north end of the barrel field (a close reach) and over the power-up
                new CourseWaypoint(WaypointKind.RoundStarboard, "m1", null, "Mark 1", new Vector2(78f, 72f)),
                new CourseWaypoint(WaypointKind.RoundPort, "m2", null, "Mark 2"),
                new CourseWaypoint(WaypointKind.RoundStarboard, "m3", null, "Mark 3"),
                // bot route: between the whirlpool and Needle West, then through the Needle clear of its calm
                new CourseWaypoint(WaypointKind.FinishLine, "finish-boat", "finish-pin", "Finish",
                    new Vector2(132f, -224f), new Vector2(108f, -268f)),
            };

            // ---- action on the course
            // leg 1: a barrel field across the line to Mark 1 (weave through or go round the ends)
            map.barrelFields = new[]
            {
                new BarrelFieldSpec { center = new Vector2(88f, 19f), axisDeg = 77.6f, across = 70f, depth = 27f,
                                      spacing = 9f, fill = 0.85f, seed = 7 },
            };
            // speed power-ups, each 15-20 m off the direct line: a small detour for a kick
            map.boostPickups = new[]
            {
                new BoostPickupSpec { position = new Vector2(40f, -14f) },    // leg 1, south of the line, motorboat lane
                new BoostPickupSpec { position = new Vector2(120f, 48f) },    // leg 1, north, past the barrels
                new BoostPickupSpec { position = new Vector2(114f, -42f) },   // leg 2, east side of the Narrows
                new BoostPickupSpec { position = new Vector2(172f, -185f) },  // leg 3, north of the line
                new BoostPickupSpec { position = new Vector2(160f, -252f) },  // leg 4, before the Needle
            };
            // rock spires on the line just after Mark 2: go left or right
            map.rockClusters = new[]
            {
                new RockClusterSpec { center = new Vector2(75f, -138f), radius = 9f, count = 7,
                                      minHeight = 4f, maxHeight = 12f, seed = 5 },
            };
            // whales circling on the direct lines; each comes up every 9-11 s, aimed at the nearest boat
            // within 35 m (bubbles 2.5 s before: hold your course and it gets you)
            map.whales = new[]
            {
                new WhaleSpec { center = new Vector2(62f, -5f), loopRadius = 9f, speed = 2.5f, cycle = 10f, timeOffset = 3f },     // leg 1
                new WhaleSpec { center = new Vector2(130f, 5f), loopRadius = 12f, speed = 2.5f, cycle = 9f, timeOffset = 5f,
                                clockwise = true },                                                                                  // leg 2, after Mark 1
                new WhaleSpec { center = new Vector2(140f, -192f), loopRadius = 20f, speed = 3f, cycle = 10f, timeOffset = 0f },   // leg 3
                // leg 4: just after Mark 3, in the Needle gap, halfway to the finish, just before it
                new WhaleSpec { center = new Vector2(170f, -222f), loopRadius = 8f, speed = 2.5f, cycle = 10f, timeOffset = 8f,
                                clockwise = true },
                new WhaleSpec { center = new Vector2(121f, -262f), loopRadius = 5f, speed = 2f, cycle = 9f, timeOffset = 2f },
                new WhaleSpec { center = new Vector2(98f, -280f), loopRadius = 8f, speed = 2.5f, cycle = 10f, timeOffset = 6f,
                                clockwise = true },
                new WhaleSpec { center = new Vector2(70f, -302f), loopRadius = 7f, speed = 2.5f, cycle = 9f, timeOffset = 4f },
            };
            // a whirlpool beside the line on leg 4, with the leg-4 power-up inside it
            map.whirlpools = new[]
            {
                new WhirlpoolSpec { center = new Vector2(157f, -246f), radius = 24f, maxCurrent = 7f, clockwise = true },
            };
            // gusts (dark, ruffled water) and calms (pale, glassy) - calms in the lee of islands
            map.windPatches = new[]
            {
                new WindPatchSpec { center = new Vector2(110f, -8f), radius = 16f, factor = 1.35f },    // south of the barrels
                new WindPatchSpec { center = new Vector2(55f, -82f), radius = 18f, factor = 0.45f },    // lee of Northpoint
                new WindPatchSpec { center = new Vector2(150f, -172f), radius = 18f, factor = 1.35f },  // leg 3, north side
                new WindPatchSpec { center = new Vector2(138f, -205f), radius = 16f, factor = 0.5f },   // leg 3, south side
                new WindPatchSpec { center = new Vector2(95f, -256f), radius = 13f, factor = 0.45f },   // lee of the Needle
                new WindPatchSpec { center = new Vector2(80f, -292f), radius = 16f, factor = 1.35f },   // run to the finish
            };
            // motor traffic crossing the course
            map.npcRoutes = new[]
            {
                new NpcRouteSpec { name = "Motorboat", a = new Vector2(35f, 92f), b = new Vector2(35f, 12f),
                                   turnRadius = 14f, speed = 6f, startOffset = 60f },
                new NpcRouteSpec { name = "Fishing boat", a = new Vector2(230f, -150f), b = new Vector2(20f, -185f),
                                   turnRadius = 14f, speed = 7f, startOffset = 0f,
                                   hull = new Color(0.12f, 0.3f, 0.6f), stripe = new Color(0.95f, 0.95f, 0.95f) },
                new NpcRouteSpec { name = "Jet ski", a = new Vector2(80f, -28f), b = new Vector2(165f, -28f),
                                   turnRadius = 8f, speed = 10f, startOffset = 40f, scale = 0.5f,
                                   hull = new Color(1f, 0.8f, 0.1f), stripe = new Color(0.1f, 0.1f, 0.1f) },
                new NpcRouteSpec { name = "Patrol boat", a = new Vector2(70f, -95f), b = new Vector2(115f, -95f),
                                   turnRadius = 6f, speed = 4.5f, startOffset = 20f, scale = 1.2f,
                                   hull = new Color(0.25f, 0.27f, 0.3f), stripe = new Color(1f, 0.5f, 0.1f) },
                new NpcRouteSpec { name = "Ferry", a = new Vector2(-60f, -262f), b = new Vector2(70f, -262f),
                                   turnRadius = 18f, speed = 3.5f, startOffset = 100f, scale = 2f,
                                   hull = new Color(0.95f, 0.95f, 0.95f), stripe = new Color(0.1f, 0.45f, 0.3f) },
            };

            map.startSlots = new[]
            {
                new Vector2(-45f, 0f),
                new Vector2(-45f, -14f),
                new Vector2(-45f, 14f),
            };
            map.startHeadingDeg = 90f;
            return map;
        }

        /// <summary>
        /// "Archipelago": a counter-clockwise triangle-and-gate course laid for a northerly wind.
        ///
        ///   Start   between the committee boat (east end) and the pin, z = 0.
        ///   Leg 1   beat north up the Main Channel between Westholm and Easterholm to Mark 1.
        ///   Leg 2   broad reach WSW through Skerry Sound (Westholm vs. the Skerry) to Mark 2.
        ///   Leg 3   run back south-east; Westholm sits on the direct line, so go round its west
        ///           side or gybe back through the Main Channel, then through the leeward gate.
        ///   Leg 4   short beat back to the line to finish.
        ///
        /// All marks are left to port. Larger islands around the edge frame the area.
        /// </summary>
        public static RaceMapDefinition Archipelago()
        {
            var map = new RaceMapDefinition();
            map.name = "Archipelago";
            map.description = "Triangle course through an island group, 3 to 3.5 km, wind from the north.";
            map.designWindDeg = 0f;
            map.seabedDepth = 25f;
            map.maxIslandHeight = 70f;
            map.countdownSeconds = 60f;
            map.fogStart = 300f;
            map.fogEnd = 2200f;

            map.islands = new[]
            {
                // the race area
                new IslandSpec("Westholm", -295f, 300f, 115f, 32f, 1.7f, 0f, 3),
                new IslandSpec("Easterholm", 290f, 430f, 105f, 26f, 1.6f, 15f, 7),
                new IslandSpec("Skerry", -245f, 745f, 14f, 4f, 1.3f, 60f, 11) { trees = false, roughness = 1f, shelfScale = 0.6f },
                new IslandSpec("Gull Island", 440f, -200f, 90f, 18f, 1.3f, 120f, 5),
                new IslandSpec("Gull Rock", 312f, -88f, 7f, 1.2f, 1.2f, 30f, 13) { trees = false, roughness = 1f, shelfScale = 0.35f },
                new IslandSpec("Pine Rock", -240f, -380f, 30f, 9f, 1f, 0f, 9) { roughness = 1f },
                // the frame
                new IslandSpec("Northcape", -150f, 1560f, 380f, 70f, 1.5f, 80f, 21),
                new IslandSpec("Eastland", 1250f, 300f, 350f, 55f, 1.8f, 10f, 31),
                new IslandSpec("Westland", -1350f, 200f, 320f, 45f, 1.6f, 175f, 41),
                new IslandSpec("Southholm", 150f, -1250f, 280f, 35f, 2f, 95f, 51),
            };

            map.marks = new[]
            {
                new MarkSpec("committee", MarkKind.CommitteeBoat, 70f, 0f, "Committee"),
                new MarkSpec("pin", MarkKind.StartPin, -70f, 0f, "Pin"),
                new MarkSpec("m1", MarkKind.CourseMark, 0f, 800f, "Mark 1"),
                new MarkSpec("m2", MarkKind.CourseMark, -560f, 500f, "Mark 2"),
                new MarkSpec("gate-w", MarkKind.GateMark, -45f, -320f, "Gate"),
                new MarkSpec("gate-e", MarkKind.GateMark, 45f, -320f, "Gate"),

                // Main Channel, buoyed northwards (red = west side, green = east side)
                new MarkSpec("ch-r1", MarkKind.PortHand, -152f, 190f, "R1"),
                new MarkSpec("ch-g1", MarkKind.StarboardHand, 136f, 290f, "G1"),
                new MarkSpec("ch-r2", MarkKind.PortHand, -165f, 450f, "R2"),
                new MarkSpec("ch-g2", MarkKind.StarboardHand, 185f, 570f, "G2"),

                // Skerry Sound, buoyed westwards (red = Westholm side, green = Skerry side)
                new MarkSpec("ss-r", MarkKind.PortHand, -330f, 560f, "R3"),
                new MarkSpec("ss-g", MarkKind.StarboardHand, -238f, 718f, "G3"),

                // rock off Gull Island
                new MarkSpec("gull-rock", MarkKind.IsolatedDanger, 300f, -90f, "Danger"),
            };

            map.course = new[]
            {
                new CourseWaypoint(WaypointKind.StartLine, "pin", "committee", "Start"),
                new CourseWaypoint(WaypointKind.RoundPort, "m1", null, "Mark 1"),
                new CourseWaypoint(WaypointKind.RoundPort, "m2", null, "Mark 2"),
                new CourseWaypoint(WaypointKind.Gate, "gate-w", "gate-e", "Leeward gate",
                    new Vector2(-590f, 300f), new Vector2(-530f, 40f)),
                new CourseWaypoint(WaypointKind.FinishLine, "pin", "committee", "Finish"),
            };

            map.startSlots = new[]
            {
                new Vector2(0f, -110f),
                new Vector2(-45f, -110f),
                new Vector2(45f, -110f),
            };
            map.startHeadingDeg = 45f;
            return map;
        }
    }
}
