using System.Collections.Generic;
using UnityEngine;

namespace SailSim
{
    public static partial class RaceMaps
    {
        /// <summary>
        /// "Harbour Run": a 3 minute point-to-point course from the open sea into a harbour town, wind 8 m/s from
        /// the north, arcade boat, evening light. No beating: every leg is a reach or a run, with a gybe at each mark.
        ///
        ///   Start   line running north-south at x = 0; boats start east of it heading west.
        ///   Leg 1   short beam reach west through lost cargo under the stern of a ship at anchor, to Mark 1 off the
        ///           fish farm (leave to port).
        ///   Leg 2   SE through the Gannet Stacks, a maze of rocks with unmarked bends, to Mark 2 (leave to starboard).
        ///   Leg 3   broad reach SW along the Kittiwake Cliffs, between them and The Anvil, a reef just under water with
        ///           a south cardinal, to Mark 3 (leave to port). A whale surfaces right before the mark, and a
        ///           second reef, The Cobbler, lies outside the turn.
        ///   Leg 4   short broad reach SE through a barrel field and under the bridge between the mainland and Kirkholm,
        ///           past a whirlpool, to the finish line off the town.
        /// The landmarks stand on the terrain itself (heights and shores are looked up), so moving the coast moves them.
        /// </summary>
        public static RaceMapDefinition Harbour()
        {
            var map = new RaceMapDefinition();
            map.name = "Harbour Run";
            map.description = "730 m from the open sea into the harbour: a maze of sea stacks, a long cliff and a bridge to sail under, about 3 minutes.";
            map.setting = "coast";
            map.designWindDeg = 0f;
            map.windSpeed = 8f;
            map.tuning = BoatTuning.Arcade();
            map.seabedDepth = 22f;
            map.maxIslandHeight = 60f;
            map.countdownSeconds = 10f;
            map.fogStart = 500f;
            map.fogEnd = 2400f;
            // a clear summer evening, the sun in the north-west: it lights the coast the course sails towards
            map.appearance = new AppearanceSpec
            {
                seed = 11, sunElevation = 24f, sunAzimuth = 292f, cloudCover = 0.28f, visibility = 2400f, haze = 0.12f,
                rain = 0f, turbidity = 0.08f, exposure = 1.05f, waterName = "teal",
            };

            // ---- the mainland in the south: a headland at the bridge, the harbour bay, the lighthouse headland
            map.land = new LandSpec
            {
                seed = 23, kind = IslandKind.Mixed, lookSeed = 5,
                centre = new Vector2(0f, -500f), extent = 1500f,
                shelf = 20f, bankHeight = 2.2f, bankWidth = 14f,
                cliff = 0.35f, cliffHeight = 9f, cliffWidth = 5f,
                hillHeight = 32f, hillScale = 240f, mountainHeight = 130f, mountainDistance = 800f,
                shoreNoise = 6f, shoreScale = 110f,
                seas = new[]
                {
                    Coastline(-620f, 20f, 1600f, new[]
                    {
                        // x, z of the waterline
                        new Vector2(-1600f, -760f), new Vector2(-900f, -660f), new Vector2(-500f, -610f), new Vector2(-300f, -560f),
                        new Vector2(-190f, -495f), new Vector2(-125f, -462f), new Vector2(-75f, -490f), new Vector2(-25f, -565f),
                        new Vector2(20f, -615f), new Vector2(80f, -634f), new Vector2(140f, -618f), new Vector2(190f, -565f),
                        new Vector2(235f, -492f), new Vector2(285f, -484f), new Vector2(340f, -545f), new Vector2(460f, -620f),
                        new Vector2(900f, -700f), new Vector2(1600f, -780f),
                    }),
                },
            };

            // The Anvil: a reef on the seaward side of the cliff passage
            var reef = new IslandSpec("The Anvil", -66f, -238f, 11f, 2.4f, 1.5f, 50f, 17)
                { kind = IslandKind.Rocky, lookSeed = 9, trees = false, roughness = 0.8f, shelfScale = 0.25f };
            Sink(reef, 0.4f, map.seabedDepth);
            // The Cobbler: a second reef outside the turn at Mark 3, for boats that round it too wide
            var cobbler = new IslandSpec("The Cobbler", -181f, -358f, 10f, 2.4f, 1.5f, 160f, 24)
                { kind = IslandKind.Rocky, lookSeed = 9, trees = false, roughness = 0.8f, shelfScale = 0.25f };
            Sink(cobbler, 0.4f, map.seabedDepth);
            map.islands = new[]
            {
                // the Gannet Stacks: a maze of rocks. Three teeth, from the north, the south and the north again, overlap,
                // so there is no straight way through: SE under the first, ENE over the second, SE under the third.
                // Nothing marks the gaps. The northern wall also closes the short cut from the start.
                Rock("Gannet Stack", -88f, -107f, 11f, 17f, 100f, 3), Rock("Stack 2", -66f, -117f, 12f, 22f, 40f, 5),
                Rock("Stack 3", -42f, -118f, 11f, 14f, 80f, 6), Rock("Stack 4", -16f, -117f, 12f, 19f, 90f, 12),
                Rock("Stack 5", 20f, -130f, 11f, 21f, 130f, 14), Rock("Stack 6", 42f, -128f, 7f, 8f, 60f, 15),
                Rock("Stack 7", 41f, -152f, 7f, 12f, 0f, 16),
                Rock("North tooth 1a", -72f, -132f, 11f, 18f, 0f, 7), Rock("North tooth 1b", -70f, -144f, 9f, 11f, 20f, 27),
                Rock("Cormorant Stack", -36f, -162f, 14f, 26f, 0f, 8), Rock("South tooth b", -42f, -176f, 10f, 13f, 90f, 28),
                Rock("North tooth 2a", 2f, -132f, 11f, 16f, 0f, 13), Rock("North tooth 2b", 4f, -146f, 9f, 12f, 10f, 29),
                // the southern wall (Stack 12 fills the corner beside South tooth b: a notch there held boats fast in a northerly)
                Rock("Stack 8", -136f, -161f, 7f, 7f, 100f, 30), Rock("Stack 9", -118f, -154f, 8f, 11f, 130f, 18),
                Rock("Stack 10", -93f, -168f, 11f, 18f, 120f, 19), Rock("Stack 11", -74f, -179f, 9f, 9f, 110f, 20),
                Rock("Stack 12", -56f, -179f, 10.5f, 12f, 70f, 32), Rock("Stack 13", -12f, -180f, 9f, 12f, 100f, 22),
                new IslandSpec("Lantern Rock", 82f, -242f, 17f, 7f, 1.3f, 130f, 14)
                    { kind = IslandKind.Rocky, lookSeed = 9, trees = false, shelfScale = 0.3f },
                // Kirkholm: one tilted block. Its north-west side is a long wall of cliffs (the Kittiwake Cliffs); from the
                // crest the land falls gently to the beach, the kirk and the bridge in the south-east
                new IslandSpec("Kirkholm", -15f, -315f, 52f, 36f, 1.6f, 230f, 19)
                    { kind = IslandKind.Mixed, lookSeed = 5, scarp = 36f, shelfScale = 0.3f, roughness = 0.4f },
                Rock("The Sentinel", -106f, -282f, 9f, 24f, 54f, 26),    // a sea stack off the cliffs
                reef, cobbler,
                // the frame
                new IslandSpec("Westerland", -560f, -120f, 105f, 45f, 1.7f, 10f, 31) { kind = IslandKind.Mixed, lookSeed = 6 },
                new IslandSpec("Easterholm", 440f, -150f, 85f, 34f, 1.8f, 165f, 33) { kind = IslandKind.Green, lookSeed = 7 },
                new IslandSpec("Sandholm", 330f, 130f, 45f, 7f, 1.8f, 60f, 35) { kind = IslandKind.Sandy, lookSeed = 8 },
            };

            map.course = new[]
            {
                new CourseWaypoint(WaypointKind.StartLine, "committee", "pin", "Start"),
                new CourseWaypoint(WaypointKind.RoundPort, "m1", null, "Mark 1"),
                new CourseWaypoint(WaypointKind.RoundStarboard, "m2", null, "Mark 2"),
                new CourseWaypoint(WaypointKind.RoundPort, "m3", null, "Mark 3"),
                new CourseWaypoint(WaypointKind.FinishLine, "finish-boat", "finish-pin", "Finish"),
            };
            map.startSlots = new[] { new Vector2(40f, -72f), new Vector2(40f, -58f), new Vector2(40f, -86f) };
            map.startHeadingDeg = 270f;

            var marks = new List<MarkSpec>
            {
                new MarkSpec("committee", MarkKind.CommitteeBoat, 0f, -48f, "Start boat"),
                new MarkSpec("pin", MarkKind.StartPin, 0f, -96f, "Start pin"),
                new MarkSpec("m1", MarkKind.CourseMark, -130f, -75f, "Mark 1"),
                new MarkSpec("m2", MarkKind.CourseMark, 34f, -192f, "Mark 2"),
                new MarkSpec("m3", MarkKind.CourseMark, -145f, -345f, "Mark 3"),
                new MarkSpec("finish-boat", MarkKind.CommitteeBoat, -1f, -446f, "Finish boat"),
                new MarkSpec("finish-pin", MarkKind.StartPin, -35f, -491f, "Finish pin"),
                // the reef: safe water to the south, between it and the cliffs
                new MarkSpec("anvil-s", MarkKind.CardinalSouth, -60f, -254f, "South cardinal"),
                // the second reef: safe water to the east, between it and Mark 3
                new MarkSpec("cobbler-e", MarkKind.CardinalEast, -168f, -363f, "East cardinal"),
                // the channel into the harbour (IALA A: red to port coming in from the sea)
                new MarkSpec("ch-2", MarkKind.PortHand, -82f, -388f, "Channel 2") { look = Lateral(true, "2") },
                new MarkSpec("ch-1", MarkKind.StarboardHand, -103f, -425f, "Channel 1") { look = Lateral(false, "1") },
            };

            // ---- action on the course
            // leg 1: cargo lost by the ship; leg 4: a field in front of the bridge (weave through or go round the ends)
            map.barrelFields = new[]
            {
                new BarrelFieldSpec { center = new Vector2(-62f, -74f), axisDeg = 270f, across = 34f, depth = 12f,
                                      spacing = 11f, fill = 0.7f, seed = 9 },
                new BarrelFieldSpec { center = new Vector2(-117f, -379f), axisDeg = 133f, across = 46f, depth = 18f,
                                      spacing = 9f, fill = 0.8f, seed = 4 },
            };
            map.boostPickups = new[]
            {
                new BoostPickupSpec { position = new Vector2(-65f, -47f) },    // leg 1, close under the ship's stern, in her calm
                new BoostPickupSpec { position = new Vector2(-93f, -148f) },   // leg 2, the mouth of the maze, close to the southern wall
                new BoostPickupSpec { position = new Vector2(-28f, -136f) },   // leg 2, the middle of the maze
                new BoostPickupSpec { position = new Vector2(-84f, -309f) },   // leg 3, close under the cliffs
                new BoostPickupSpec { position = new Vector2(-126f, -407f) },  // leg 4, south of the barrels
                new BoostPickupSpec { position = new Vector2(-33f, -418f) },   // leg 4, in the whirlpool
            };
            map.whales = new[]
            {
                new WhaleSpec { center = new Vector2(-22f, -222f), loopRadius = 8f, speed = 2.5f, cycle = 10f, timeOffset = 0f },
                new WhaleSpec { center = new Vector2(-120f, -318f), loopRadius = 7f, speed = 2.5f, cycle = 10f, timeOffset = 5f, clockwise = true },   // right before Mark 3
                new WhaleSpec { center = new Vector2(52f, -505f), loopRadius = 6f, speed = 2f, cycle = 10f, timeOffset = 2f, clockwise = true },
            };
            map.whirlpools = new[]
            {
                new WhirlpoolSpec { center = new Vector2(-34f, -417f), radius = 16f, maxCurrent = 6f, clockwise = true },
            };
            map.windPatches = new[]
            {
                new WindPatchSpec { center = new Vector2(-65f, -54f), radius = 16f, factor = 0.5f },      // lee of the ship
                new WindPatchSpec { center = new Vector2(-46f, -144f), radius = 16f, factor = 1.35f },    // through the gap in the maze
                new WindPatchSpec { center = new Vector2(-84f, -290f), radius = 24f, factor = 1.35f },    // along the cliffs
                new WindPatchSpec { center = new Vector2(-70f, -420f), radius = 26f, factor = 1.35f },   // under the bridge
                new WindPatchSpec { center = new Vector2(-40f, -450f), radius = 14f, factor = 1.3f },     // run to the finish
            };
            map.npcRoutes = new[]
            {
                new NpcRouteSpec { name = "Pilot boat", a = new Vector2(-98f, 60f), b = new Vector2(-98f, -62f),
                                   turnRadius = 9f, speed = 6f, startOffset = 40f,
                                   hull = new Color(1f, 0.45f, 0.1f), stripe = new Color(0.1f, 0.12f, 0.2f), pilot = true },
                new NpcRouteSpec { name = "Jet ski", a = new Vector2(66f, -145f), b = new Vector2(66f, -212f),
                                   turnRadius = 8f, speed = 9f, startOffset = 30f, scale = 0.5f,
                                   hull = new Color(1f, 0.8f, 0.1f), stripe = new Color(0.1f, 0.1f, 0.1f) },
                new NpcRouteSpec { name = "Fishing boat", a = new Vector2(-152f, -190f), b = new Vector2(-152f, -280f),
                                   turnRadius = 10f, speed = 5f, startOffset = 0f,
                                   hull = new Color(0.12f, 0.3f, 0.6f), stripe = new Color(0.95f, 0.95f, 0.95f) },
                // behind the finish line
                new NpcRouteSpec { name = "Harbour launch", a = new Vector2(112f, -455f), b = new Vector2(112f, -555f),
                                   turnRadius = 7f, speed = 4f, startOffset = 20f,
                                   hull = new Color(0.25f, 0.27f, 0.3f), stripe = new Color(1f, 0.5f, 0.1f) },
                // off the course, between the lighthouse and the headland
                new NpcRouteSpec { name = "Ferry", a = new Vector2(165f, -190f), b = new Vector2(165f, -420f),
                                   turnRadius = 18f, speed = 3.5f, startOffset = 60f, scale = 2f,
                                   hull = new Color(0.95f, 0.95f, 0.95f), stripe = new Color(0.1f, 0.45f, 0.3f) },
            };

            HarbourLandmarks(map, marks);
            map.marks = marks.ToArray();
            return map;
        }

        // ------------------------------------------------------------------ landmarks

        static readonly Color PaintRed = new Color(0.78f, 0.1f, 0.08f);
        static readonly Color PaintWhite = new Color(0.93f, 0.93f, 0.91f);
        static readonly Color RoofTile = new Color(0.58f, 0.22f, 0.16f);
        static readonly Color RoofSlate = new Color(0.24f, 0.25f, 0.27f);

        static void HarbourLandmarks(RaceMapDefinition map, List<MarkSpec> marks)
        {
            var field = new IslandManager.Field(map.islands, map.seabedDepth, map.land);
            var list = new List<LandmarkSpec>();
            const float wind = 0f;
            Vector2 south = new Vector2(0f, -1f), north = new Vector2(0f, 1f);

            // the ship at anchor north of leg 1, bow to the wind
            Add(list, LandmarkKind.CargoShip, new Vector2(-65f, 28f), wind, 0, new Color(0.1f, 0.16f, 0.32f), new Color(0.7f, 0.12f, 0.1f),
                "blue container ship", 41, new LandmarkPart(0, new Vector2(-65f, 28f), 0f, wind, 130f, 20f, 8f, true)).height = 38f;

            // lighthouses: on Lantern Rock behind Mark 2, and on the headland east of the harbour
            Vector2 p = Top(field, new Vector2(82f, -242f), 8f);
            Lighthouse(list, field, p, 19f, 0, PaintWhite, PaintRed, "white lighthouse with red bands");
            p = Shore(field, new Vector2(258f, -430f), south) + south * 22f;
            Lighthouse(list, field, p, 22f, 4, new Color(0.72f, 0.68f, 0.6f), PaintRed, "stone lighthouse");

            FishFarm(list, marks, new Vector2(-204f, -108f), 180f);
            Bridge(list, field, new Vector2(-70f, -420f), 37f);

            // ---- the harbour
            Vector2 s = Shore(field, new Vector2(100f, -540f), south);
            Marina(list, s, north, 42f);
            s = Shore(field, new Vector2(158f, -540f), south);
            {
                const float L = 34f, W = 4f;
                Vector2 c = s + north * (0.5f * L - 2f), end = s + north * (L - 1f);
                Add(list, LandmarkKind.Pier, c, 0f, 0, PaintWhite, PaintRed, "wooden pier", 43,
                    new LandmarkPart(0, c, 1.5f, 0f, L + 2f, W, 0.4f, true),
                    new LandmarkPart(1, end + north * (0.5f * W), 1.5f, 90f, W + 1f, 12f, 0.4f, true),
                    new LandmarkPart(2, s + north * (0.65f * L) + new Vector2(3.9f, 0f), 0f, 0f, 6.5f, 2.6f, 1f, true));
            }
            s = Shore(field, new Vector2(30f, -560f), south);
            Add(list, LandmarkKind.Boathouse, s + north * 2f, 0f, 0, new Color(0.55f, 0.16f, 0.12f), RoofSlate, "red boathouse", 44,
                new LandmarkPart(1, s + north * 2f, 0.3f, 0f, 10f, 6f, 3f, true));
            {
                // the breakwater from the lighthouse headland; coming in from the sea it is left to port: a red light
                Vector2 d1 = MapGenerator.Dir(285f), d2 = MapGenerator.Dir(262f);
                Vector2 foot = Shore(field, new Vector2(170f, -487f), new Vector2(1f, 0f));
                const float l1 = 34f, l2 = 20f, crest = 2.6f, top = 3.5f;
                float ww = top + 2f * crest * 1.4f, wb = top + 2f * (crest + 4f) * 1.4f;
                Vector2 k = foot + d1 * l1;
                Add(list, LandmarkKind.Breakwater, k, 285f, 0, new Color(0.48f, 0.47f, 0.45f), PaintRed, "breakwater with a red light", 45,
                    new LandmarkPart(0, foot + d1 * (0.5f * l1 - 3f), crest, 285f, l1 + 6f, wb, 0f, false),
                    new LandmarkPart(0, k + d2 * (0.5f * l2), crest, 262f, l2, wb, 0f, false),
                    new LandmarkPart(1, k + d2 * (l2 - 1f), crest, 0f, 2.6f, 2.6f, 6f, false),
                    new LandmarkPart(9, foot + d1 * (0.5f * l1), 0f, 285f, l1 + 2f * crest, ww, 0f, true),
                    new LandmarkPart(9, k + d2 * (0.5f * l2), 0f, 262f, l2 + 2f * crest * 1.4f, ww, 0f, true));
            }

            // ---- the town: rows of houses up the slope behind the bay, a church above them
            var rng = new SmallRng(77u);
            Church(list, field, new Vector2(70f, -735f), 0f, 22f);
            float turn = 50f;
            Vector2 kirk = Plot(list, field, new Vector2(28f, -304f), 24f, ref turn);
            Church(list, field, kirk, turn, 14f);                       // the kirk of Kirkholm
            Color[] walls = { PaintWhite, new Color(0.92f, 0.86f, 0.7f), new Color(0.55f, 0.16f, 0.12f), new Color(0.85f, 0.7f, 0.35f), new Color(0.62f, 0.7f, 0.75f) };
            for (int row = 0; row < 4; row++)
                Houses(list, field, ref rng, new Vector2(-20f + 12f * row, -640f), 205f - 15f * row, 16f + 21f * row, 15f, walls[row], row % 2 == 0 ? RoofTile : RoofSlate, 50 + row);
            Houses(list, field, ref rng, new Vector2(0f, -341f), 42f, -1f, 14f, walls[2], RoofSlate, 60);
            Houses(list, field, ref rng, new Vector2(400f, -170f), 90f, -1f, 26f, walls[1], RoofTile, 61);

            // boats on moorings in the bay, clear of the line and the run-out behind it
            Vector2[] moor = { new Vector2(2f, -566f), new Vector2(22f, -578f), new Vector2(48f, -588f), new Vector2(190f, -528f), new Vector2(172f, -550f), new Vector2(196f, -505f) };
            Color[] hulls = { PaintWhite, new Color(0.1f, 0.16f, 0.32f), PaintWhite, new Color(0.55f, 0.1f, 0.08f), PaintWhite, new Color(0.12f, 0.3f, 0.2f) };
            for (int i = 0; i < moor.Length; i++)
            {
                float bl = 7f + 1.3f * (i % 4), r = 3f + bl;
                if (field.Depth(moor[i].x, moor[i].y) < 1.8f) continue;
                bool sail = i % 3 != 2;
                Add(list, LandmarkKind.MooredBoat, moor[i], wind, sail ? 0 : 1, hulls[i], new Color(0.1f, 0.2f, 0.45f),
                    sail ? "sailboat on a mooring" : "motorboat on a mooring", 70 + i,
                    new LandmarkPart(sail ? 0 : 1, moor[i], 0f, wind, bl, 2f * r, sail ? 1.3f * bl + 1.5f : 2.5f, true, true));
                marks.Add(new MarkSpec("moor-" + (i + 1), MarkKind.Mooring, moor[i].x, moor[i].y, "Mooring"));
            }

            // a wind farm on the northern horizon, and a second ship
            for (int i = 0; i < 6; i++)
            {
                var q = new Vector2(-560f + 260f * i, 640f + 70f * (i % 2));
                LandmarkSpec t = Add(list, LandmarkKind.WindTurbine, q, wind, 0, PaintWhite, PaintRed, "wind turbine", 80 + i,
                    new LandmarkPart(0, q, 0f, wind, 120f, 6.6f, 95f, true, true));
                t.radius = 66f;
                t.height = 155f;
            }
            Add(list, LandmarkKind.CargoShip, new Vector2(-620f, 330f), 20f, 1, new Color(0.45f, 0.1f, 0.08f), new Color(0.8f, 0.6f, 0.15f),
                "red bulk carrier", 42, new LandmarkPart(0, new Vector2(-620f, 330f), 0f, 20f, 170f, 26f, 9f, true)).height = 39f;

            LandmarkBuilder.Settle(list, field);
            map.landmarks = list.ToArray();
        }

        /// <summary>Adds a landmark: id, radius and height from its parts.</summary>
        static LandmarkSpec Add(List<LandmarkSpec> list, LandmarkKind kind, Vector2 at, float heading, int variant, Color main, Color accent,
            string description, int seed, params LandmarkPart[] parts)
        {
            int n = 1;
            foreach (LandmarkSpec o in list) if (o.kind == kind) n++;
            float r = 0f, top = 0f;
            foreach (LandmarkPart p in parts)
            {
                r = Mathf.Max(r, (p.Position - at).magnitude + 0.5f * Mathf.Sqrt(p.length * p.length + p.width * p.width));
                top = Mathf.Max(top, p.y + p.height);
            }
            var s = new LandmarkSpec
            {
                id = LandmarkBuilder.KindName(kind) + "-" + n, kind = kind, x = at.x, z = at.y, heading = Mathf.Repeat(heading, 360f),
                radius = Mathf.Ceil(r + 1f), seed = seed, height = top, variant = variant, main = main, accent = accent,
                description = description, parts = parts,
            };
            list.Add(s);
            return s;
        }

        static void Lighthouse(List<LandmarkSpec> list, IslandManager.Field field, Vector2 p, float h, int variant, Color main, Color accent, string words)
        {
            float y = Lowest(field, p, 0f, 5f, 5f), w = 0.27f * h;
            Add(list, LandmarkKind.Lighthouse, p, 0f, variant, main, accent, words, 90 + list.Count,
                new LandmarkPart(0, p, y, 0f, w, w, h, false, true)).height = y + h + 4.5f;
        }

        static void FishFarm(List<LandmarkSpec> list, List<MarkSpec> marks, Vector2 c, float heading)
        {
            const float D = 24f, pitch = 34f, barge = 18f;
            Vector2 a = MapGenerator.Dir(heading), b = MapGenerator.RightOf(a);
            var parts = new List<LandmarkPart>();
            for (int i = -1; i <= 1; i += 2)
                for (int j = -1; j <= 1; j += 2)
                {
                    parts.Add(new LandmarkPart(0, c + a * (0.5f * i * pitch) + b * (0.5f * j * pitch), 0f, heading, D + 1.4f, D + 1.4f, 1.2f, true, true));
                    Vector2 m = c + a * (i > 0 ? pitch + barge + 18f : -pitch - 12f) + b * (j * (pitch + 12f));
                    marks.Add(new MarkSpec("ff-1-" + (i + 2 + (j + 1) / 2), MarkKind.SpecialMark, m.x, m.y, "Fish farm marker"));
                }
            parts.Add(new LandmarkPart(1, c + a * (pitch + 0.5f * barge + 6f), 0f, heading + 90f, barge, 0.45f * barge, 9f, true));
            Add(list, LandmarkKind.FishFarm, c, heading, 0, new Color(0.15f, 0.35f, 0.25f), new Color(0.85f, 0.85f, 0.82f), "fish farm", 46, parts.ToArray());
        }

        /// <summary>A steel bridge over the strait at mid, its deck along the bearing; 13.5 m clear of the water for the 8.5 m masts.</summary>
        static void Bridge(List<LandmarkSpec> list, IslandManager.Field field, Vector2 mid, float bearing)
        {
            const float W = 9f;
            Vector2 across = MapGenerator.Dir(bearing);
            Vector2 bl = Shore(field, mid, across), br = Shore(field, mid, -across);
            mid = 0.5f * (bl + br);
            float span = (bl - br).magnitude;
            Vector2 footL = bl + across * 4f, footR = br - across * 4f;
            float deck = Mathf.Max(15f, Mathf.Max(field.Height(footL.x, footL.y), field.Height(footR.x, footR.y)) + 5f);
            var parts = new List<LandmarkPart> { new LandmarkPart(0, mid, deck, bearing, span + 8f, W, 1.2f, false) };
            for (int side = -1; side <= 1; side += 2)
            {
                Vector2 q = mid + across * (side * 0.36f * span);
                if (field.Height(q.x, q.y) < -0.5f) parts.Add(new LandmarkPart(1, q, deck, bearing, 3f, 3f, 0f, true, true));
                Vector2 outw = across * side, bank = side > 0 ? footL : footR;
                // the ramp ends where it meets the ground
                float len = 24f;
                while (len < 90f && field.Height(bank.x + outw.x * len, bank.y + outw.y * len) < deck - len / 7f) len += 3f;
                float far = Mathf.Max(0f, field.Height(bank.x + outw.x * len, bank.y + outw.y * len));
                parts.Add(new LandmarkPart(3, bank, deck, bearing, 6f, W + 1f, 0f, false));
                parts.Add(new LandmarkPart(2, bank + outw * (0.5f * len + 3f), deck, MapGenerator.Bearing(-outw), len, W, Mathf.Min(far, deck), false));
            }
            Add(list, LandmarkKind.Bridge, mid, bearing, 1, new Color(0.64f, 0.63f, 0.6f), new Color(0.55f, 0.15f, 0.12f), "steel bridge", 47, parts.ToArray())
                .height = deck + 7f;
        }

        static void Marina(List<LandmarkSpec> list, Vector2 p, Vector2 n, float L)
        {
            const float finger = 9f, wm = 2.6f, pitch = 7f;
            float hd = MapGenerator.Bearing(n);
            Vector2 t = MapGenerator.RightOf(n);
            var parts = new List<LandmarkPart> { new LandmarkPart(0, p + n * (0.5f * L - 2f), 0f, hd, L + 4f, wm, 0.35f, true) };
            for (int side = -1; side <= 1; side += 2)
            {
                int k = 0;
                for (float z = 10f; z <= L - 1f; z += pitch, k++)
                {
                    parts.Add(new LandmarkPart(1, p + n * z + t * (side * 0.5f * (wm + finger)), 0f, hd + 90f, finger, 0.9f, 0.35f, true));
                    if (z + 0.5f * pitch > L - 2f) continue;
                    if (k == (side > 0 ? 3 : 2)) continue;      // a free berth on either side
                    float bl = 8f + 0.8f * ((k * 3 + side + 1) % 4);
                    parts.Add(new LandmarkPart((k + side) % 4 == 0 ? 3 : 2, p + n * (z + 0.5f * pitch) + t * (side * (0.5f * wm + 0.5f * bl + 0.3f)), 0f,
                        hd + 90f * side, bl, 0.36f * bl, 1f, true));
                }
                parts.Add(new LandmarkPart(9, p + n * (0.5f * L + 4f) + t * (side * (0.5f * (wm + finger) + 1f)), 0f, hd, L - 6f, finger + 3f, 0f, false) { keepClear = true });   // the bot keeps out of the berths
            }
            Add(list, LandmarkKind.Marina, p + n * (0.5f * L), hd, 0, PaintWhite, PaintRed, "marina", 48, parts.ToArray()).height = 14f;
        }

        /// <summary>The best plot for a church within r of p: level, dry and near, clear of the other landmarks; heading: turned
        /// to lie along the slope.</summary>
        static Vector2 Plot(List<LandmarkSpec> list, IslandManager.Field field, Vector2 p, float r, ref float heading)
        {
            Vector2 best = p;
            float least = float.MaxValue, first = heading;
            for (float x = -r; x <= r; x += 2f)
                for (float z = -r; z <= r; z += 2f)
                {
                    Vector2 q = p + new Vector2(x, z);
                    if (x * x + z * z > r * r) continue;
                    bool free = true;
                    foreach (LandmarkSpec o in list)
                        foreach (LandmarkPart e in o.parts)
                            free &= !LandmarkBuilder.Inside(new LandmarkPart(0, e.Position, 0f, e.heading, e.length + 40f, e.width + 40f, 0f, false), q.x, q.y);
                    if (!free) continue;
                    for (int k = -2; k <= 2; k++)
                    {
                        float hd = first + 25f * k, hi, lo = Lowest(field, q, hd, 28f, 14f, out hi);
                        if (lo < 2.2f) continue;
                        float score = hi - lo + 0.06f * Mathf.Sqrt(x * x + z * z) + 0.1f * Mathf.Abs(k);
                        if (score < least) { least = score; best = q; heading = hd; }
                    }
                }
            return best;
        }

        static void Church(List<LandmarkSpec> list, IslandManager.Field field, Vector2 q, float hd, float tower)
        {
            const float L = 17f, W = 8.5f, T = 4.5f;
            Vector2 a = MapGenerator.Dir(hd);
            float y = Lowest(field, q, hd, L + T, W);
            Add(list, LandmarkKind.Church, q, hd, 0, PaintWhite, RoofSlate, "white church", 49 + list.Count,
                new LandmarkPart(0, q + a * (0.5f * T), y, hd, L, W, 7f, false),
                new LandmarkPart(1, q - a * (0.5f * L - 0.2f * T), y, hd, T, T, tower, false)).height = y + 1.82f * tower;
        }

        /// <summary>
        /// A row of houses from 'from' eastwards, each 'back' m behind the shore south of it (back &lt; 0: on the line itself);
        /// a house without flat ground, or in the way of another landmark, is left out.
        /// </summary>
        static void Houses(List<LandmarkSpec> list, IslandManager.Field field, ref SmallRng rng, Vector2 from, float width, float back, float pitch,
            Color wall, Color roof, int seed)
        {
            var parts = new List<LandmarkPart>();
            for (float u = 0f; u <= width; u += pitch)
            {
                float jx = rng.Range(-2f, 2f), jz = rng.Range(-3f, 3f), turn = rng.Range(-8f, 8f);
                float L = rng.Range(8f, 11f), W = rng.Range(6f, 7.5f), H = rng.Next01() < 0.4f ? 5.2f : 3.2f;
                Vector2 q = new Vector2(from.x + u + jx, from.y);
                if (back >= 0f) q = Shore(field, new Vector2(q.x, -520f), new Vector2(0f, -1f)) - new Vector2(0f, back);
                q.y += jz;
                float hi, y = Lowest(field, q, 90f + turn, L + 2f, W + 2f, out hi);
                if (y < 0.8f || hi - y > 4f) continue;
                bool free = true;
                foreach (LandmarkSpec o in list)
                    foreach (LandmarkPart e in o.parts)
                        free &= (e.Position - q).magnitude > 0.5f * (Mathf.Max(e.length, e.width) + L) + 2f;
                if (free) parts.Add(new LandmarkPart(0, q, y, 90f + turn, L, W, H, false));
            }
            if (parts.Count == 0) return;
            Vector2 c = Vector2.zero;
            foreach (LandmarkPart e in parts) c += e.Position / parts.Count;
            Add(list, LandmarkKind.Village, c, 0f, 0, wall, roof, "village", seed, parts.ToArray());
        }

        // ------------------------------------------------------------------ terrain

        static IslandSpec Rock(string name, float x, float z, float radius, float height, float axis, int seed)
        {
            return new IslandSpec(name, x, z, radius, height, 1.25f, axis, seed)
                { kind = IslandKind.Stack, lookSeed = 9, trees = false, roughness = 0.9f, shelfScale = 0.25f };
        }

        static BuoyLook Lateral(bool port, string number)
        {
            BuoyLook l = BuoyLook.Lateral(port, false, port ? BuoyShape.Can : BuoyShape.Cone);
            l.number = number;
            return l;
        }

        /// <summary>A coastline (land to the south) through points (x, z of the waterline, west to east), smoothed between them.</summary>
        static LandSea Coastline(float z0, float spacing, float half, Vector2[] pts)
        {
            int count = 2 * Mathf.RoundToInt(half / spacing) + 1;
            var off = new float[count];
            for (int k = 0; k < count; k++)
            {
                float x = half - k * spacing;       // entries run to the right of 'towards the land': east to west
                int i = 0;
                while (i < pts.Length - 2 && x > pts[i + 1].x) i++;
                float t = Mathf.Clamp01((x - pts[i].x) / (pts[i + 1].x - pts[i].x));
                off[k] = z0 - Mathf.Lerp(pts[i].y, pts[i + 1].y, t * t * (3f - 2f * t));
            }
            return new LandSea { origin = new Vector2(0f, z0), landDeg = 180f, spacing = spacing, offsets = off };
        }

        /// <summary>Lowers a landform until its highest point is 'top' m under water.</summary>
        static void Sink(IslandSpec s, float top, float seabed)
        {
            var alone = new IslandManager.Field(new[] { s }, seabed);
            float ext = 1.4f * s.radius * s.stretch, peak = 0f;
            for (float x = -ext; x <= ext; x += 1f)
                for (float z = -ext; z <= ext; z += 1f) peak = Mathf.Max(peak, alone.Height(s.x + x, s.z + z));
            s.submerge = peak + top;
        }

        /// <summary>The waterline from a point in the water along d (within 300 m).</summary>
        static Vector2 Shore(IslandManager.Field f, Vector2 p, Vector2 d)
        {
            float t = 0f;
            while (t < 300f && f.Height(p.x + d.x * t, p.y + d.y * t) < 0f) t += 0.5f;
            return p + d * t;
        }

        /// <summary>The highest point within r of p.</summary>
        static Vector2 Top(IslandManager.Field f, Vector2 p, float r)
        {
            Vector2 best = p;
            float top = float.MinValue;
            for (float x = -r; x <= r; x += 1f)
                for (float z = -r; z <= r; z += 1f)
                {
                    float h = f.Height(p.x + x, p.y + z);
                    if (h > top) { top = h; best = p + new Vector2(x, z); }
                }
            return best;
        }

        static float Lowest(IslandManager.Field f, Vector2 c, float heading, float L, float W)
        {
            float hi;
            return Lowest(f, c, heading, L, W, out hi);
        }

        /// <summary>The lowest and highest ground under a footprint L x W turned to heading.</summary>
        static float Lowest(IslandManager.Field f, Vector2 c, float heading, float L, float W, out float hi)
        {
            Vector2 a = MapGenerator.Dir(heading), b = MapGenerator.RightOf(a);
            float lo = float.MaxValue;
            hi = float.MinValue;
            for (int i = -1; i <= 1; i++)
                for (int j = -1; j <= 1; j++)
                {
                    Vector2 q = c + a * (0.5f * i * L) + b * (0.5f * j * W);
                    float h = f.Height(q.x, q.y);
                    lo = Mathf.Min(lo, h);
                    hi = Mathf.Max(hi, h);
                }
            return lo;
        }
    }
}
