using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEngine;

namespace SailSim.Protocol
{
    /// <summary>A request that fails: answered with an error of this code (docs/sim_protocol.md, "Errors").</summary>
    public class ProtocolError : Exception
    {
        public readonly string Code;
        public ProtocolError(string code, string message) : base(message) { Code = code; }
    }

    /// <summary>One boat of a load, as the client asked for it.</summary>
    public class BoatRequest
    {
        public string id;
        public bool hasStart;
        public Vector3 start;
        public float heading;
        public SessionController controller = SessionController.External;

        public string ControllerName
        {
            get
            {
                return controller == SessionController.Builtin ? "builtin"
                     : controller == SessionController.Human ? "human" : "external";
            }
        }
    }

    /// <summary>Everything a load decided: the world to build and what the loaded reply says.</summary>
    public class LoadPlan
    {
        public SessionSetup setup;
        public string scenarioName;
        public string mapName;
        public object course;           // as the client sees it (scenarios/README.md format), or null
        public float? startTime;        // gun, s after reset; null without a course
        public string profile;
        public int seed;
        /// <summary>loaded.buoys: every mark of the world the course does not use.</summary>
        public readonly List<object> buoys = new List<object>();
        /// <summary>Scenario buoys drawn in their own colour (mark id to colour), applied once the world is built.</summary>
        public readonly Dictionary<string, Color> tints = new Dictionary<string, Color>();
        public bool randomiseHazards;
        /// <summary>loaded.instruction: the course in words (built-in and generated maps; null for inline scenarios,
        /// whose instruction is the harness's).</summary>
        public object instruction;
        public readonly List<BoatRequest> boats = new List<BoatRequest>();
        // to rebuild with another seed (randomise_hazards)
        public Func<int, RaceMapDefinition> buildMap;
    }

    /// <summary>
    /// Scenarios the Unity simulator knows: its built-in maps by name ("sprint", "archipelago") and
    /// inline scenarios (the scenario YAML as JSON, scenarios/README.md) on one of those maps. Checks
    /// what a load asks for completely before anything changes, so a refused load leaves the session
    /// as it was.
    /// </summary>
    public static class Scenarios
    {
        public const int MaxBoats = 8;
        public const float DefaultRoundingRadius = 250f;
        public static readonly string[] Options = { "physics", "hazards", "wave_height", "wind_speed", "wind_direction", "boat_collisions", "randomise_hazards", "generator", "appearance" };
        /// <summary>The scenario name of <see cref="MapGenerator"/>'s maps (options.generator sets what it makes).</summary>
        public const string GeneratedName = "generated";
        public static readonly string[] Profiles = { "arcade", "realistic" };

        static readonly Regex Name = new Regex("^[A-Za-z][A-Za-z0-9_-]*$");

        /// <summary>Unity maps by protocol name; a scenario file's `map` must be one of these.</summary>
        static RaceMapDefinition UnityMap(string name)
        {
            switch (name)
            {
                case "sprint": return RaceMaps.Sprint();
                case "archipelago": return RaceMaps.Archipelago();
                case "harbour": return RaceMaps.Harbour();
            }
            return null;
        }

        public static LoadPlan Plan(Dictionary<string, object> req, bool lockstep)
        {
            object scenario;
            if (!req.TryGetValue("scenario", out scenario) || scenario == null)
                throw new ProtocolError("bad_request", "load needs a scenario: a name or the scenario as an object");
            int seed = (int)Req.OptInt(req, "seed", 0);
            string name = null;
            if (Req.Has(req, "name"))
            {
                name = Req.String(req, "name", "name");
                if (name.Length == 0) throw new ProtocolError("bad_request", "name must not be empty");
            }
            Dictionary<string, object> options = Req.OptObject(req, "options") ?? new Dictionary<string, object>();

            var plan = new LoadPlan { seed = seed };
            List<object> boatsJson = Req.OptList(req, "boats");

            // ---- options (unknown ones are unsupported)
            foreach (string key in options.Keys)
                if (Array.IndexOf(Options, key) < 0)
                    throw new ProtocolError("unsupported", "unknown option '" + key + "' (known: " + string.Join(", ", Options) + ")");
            string physics = options.ContainsKey("physics") ? Req.String(options, "physics", "options.physics") : null;
            if (physics != null && Array.IndexOf(Profiles, physics) < 0)
                throw new ProtocolError("unsupported", "unknown physics profile '" + physics + "' (known: " + string.Join(", ", Profiles) + ")");
            bool hazards = options.ContainsKey("hazards") ? Req.Bool(options, "hazards", "options.hazards") : true;
            float? waveHeight = null;
            if (options.ContainsKey("wave_height"))
            {
                double h = Req.Number(options, "wave_height", "options.wave_height");
                if (h < 0 || h > 10) throw new ProtocolError("bad_request", "options.wave_height must be in [0, 10] m, got " + Fmt(h));
                waveHeight = (float)h;
            }
            float? windSpeed = null, windDirection = null;
            if (options.ContainsKey("wind_speed"))
            {
                double v = Req.Number(options, "wind_speed", "options.wind_speed");
                if (v < 0 || v > 25) throw new ProtocolError("bad_request", "options.wind_speed must be in [0, 25] m/s, got " + Fmt(v));
                windSpeed = (float)v;
            }
            if (options.ContainsKey("wind_direction"))
            {
                double v = Req.Number(options, "wind_direction", "options.wind_direction");
                if (v < 0 || v > 360) throw new ProtocolError("bad_request", "options.wind_direction must be in [0, 360], got " + Fmt(v));
                windDirection = (float)(v % 360.0);
            }
            if ((windSpeed.HasValue || windDirection.HasValue) && !(scenario is string))
                throw new ProtocolError("bad_request", "options.wind_speed and wind_direction are for named scenarios; an inline scenario has its own wind");
            bool collisions = options.ContainsKey("boat_collisions") ? Req.Bool(options, "boat_collisions", "options.boat_collisions") : true;
            plan.randomiseHazards = options.ContainsKey("randomise_hazards") && Req.Bool(options, "randomise_hazards", "options.randomise_hazards");
            Dictionary<string, object> generator = Req.Has(options, "generator") ? Req.Object(options, "generator", "options.generator") : null;
            AppearanceSpec appearance = null;
            if (Req.Has(options, "appearance"))
            {
                try { appearance = AppearanceSpec.Parse(Req.Object(options, "appearance", "options.appearance"), "options.appearance"); }
                catch (ArgumentException e) { throw new ProtocolError("bad_request", e.Message); }
            }
            var inlineProbe = scenario as Dictionary<string, object>;
            bool generatedBase = GeneratedName.Equals(scenario as string)
                || (inlineProbe != null && GeneratedName.Equals(inlineProbe.ContainsKey("map") ? inlineProbe["map"] as string : null));
            if (generator != null && !generatedBase)
                throw new ProtocolError("bad_request", "options.generator is for scenario '" + GeneratedName + "' or an inline scenario on map '" + GeneratedName + "' only");

            // ---- the scenario
            var setup = new SessionSetup();
            Func<RaceMapDefinition> baseMap;
            Dictionary<string, InlineScenario.BuoySpec> inlineBuoys = null;
            Vector3 defaultStart = Vector3.zero;
            float defaultHeading = 0f;
            bool haveDefaultStart = false;
            bool useSlots;
            string scenarioName = scenario as string;
            if (scenarioName != null)
            {
                bool generated = scenarioName == GeneratedName;
                if (!generated && UnityMap(scenarioName) == null)
                    throw new ProtocolError("unknown_scenario", "no scenario '" + scenarioName + "' (known: sprint, archipelago, " + GeneratedName + ")");
                string n = scenarioName;
                if (generated)
                {
                    // the map follows the load's seed unless options.generator.seed fixes it
                    int mapSeed = generator != null && Req.Has(generator, "seed") ? (int)Req.OptInt(generator, "seed", 0) : seed;
                    if (mapSeed < 0) throw new ProtocolError("bad_request", "options.generator.seed must be >= 0");
                    MapGenParams gp = GeneratorParams(generator);
                    baseMap = () => MapGenerator.Generate(mapSeed, gp);
                }
                else baseMap = () => UnityMap(n);
                RaceMapDefinition probe = baseMap();
                plan.scenarioName = scenarioName;
                plan.mapName = scenarioName;
                plan.course = CourseJson(probe, DefaultRoundingRadius);
                plan.startTime = probe.course.Length > 0 ? (float?)probe.countdownSeconds : null;
                setup.wind = new WindSettings();
                if (probe.windSpeed > 0f) setup.wind.speed = probe.windSpeed;
                setup.wind.directionDeg = probe.designWindDeg;   // 0 on the built-in maps, the default
                setup.roundingRadius = DefaultRoundingRadius;
                useSlots = true;
            }
            else
            {
                var inline = scenario as Dictionary<string, object>;
                if (inline == null) throw new ProtocolError("bad_request", "scenario must be a name or an object");
                InlineScenario s = InlineScenario.Parse(inline);
                bool onGenerated = s.map == GeneratedName;
                if (!onGenerated && UnityMap(s.map) == null)
                    throw new ProtocolError("unknown_map", "map '" + s.map + "' is not a Unity map (Unity knows sprint, archipelago and " +
                        GeneratedName + "; the catalog's KML maps come with shared maps, roadmap step 7)");
                InlineScenario sc = s;
                if (onGenerated)
                {
                    // a generated map under the scenario's own course and buoys;
                    // the world follows the load's seed unless options.generator.seed fixes it
                    int worldSeed = generator != null && Req.Has(generator, "seed") ? (int)Req.OptInt(generator, "seed", 0) : seed;
                    if (worldSeed < 0) throw new ProtocolError("bad_request", "options.generator.seed must be >= 0");
                    MapGenParams gp = GeneratorParams(generator);
                    baseMap = () => sc.ToMap(MapGenerator.Generate(worldSeed, gp));
                }
                else baseMap = () => sc.ToMap(UnityMap(sc.map));
                inlineBuoys = new Dictionary<string, InlineScenario.BuoySpec>();
                foreach (InlineScenario.BuoySpec b in s.buoys) inlineBuoys[b.id] = b;
                plan.scenarioName = name ?? "inline";
                plan.mapName = s.map;
                plan.course = s.CourseJsonUsedMarks();
                plan.startTime = s.course != null ? (float?)s.startTime : null;
                setup.wind = new WindSettings { directionDeg = s.windDirection, speed = s.windSpeed };
                setup.roundingRadius = s.course != null ? s.roundingRadius : DefaultRoundingRadius;
                defaultStart = new Vector3(s.boat.x, 0f, s.boat.y);
                defaultHeading = s.StartHeading();
                haveDefaultStart = true;
                useSlots = false;
            }

            // ---- the world: the map with the options applied (hazard seeds may follow the seed)
            bool randomise = plan.randomiseHazards;
            plan.buildMap = sd =>
            {
                RaceMapDefinition m = baseMap();
                if (!hazards) RemoveHazards(m);
                if (randomise) ShiftHazardSeeds(m, sd);
                if (physics == "arcade") m.tuning = BoatTuning.Arcade();
                else if (physics == "realistic") m.tuning = BoatTuning.Realistic();
                return m;
            };
            setup.map = plan.buildMap(seed);
            if (scenarioName != null && setup.map.course.Length > 0) plan.instruction = InstructionJson(setup.map);
            Dictionary<string, InlineScenario.BuoySpec> scenarioBuoys = inlineBuoys;
            foreach (MarkSpec m in BuoyMarks(setup.map))
            {
                InlineScenario.BuoySpec sb;
                if (scenarioBuoys != null && scenarioBuoys.TryGetValue(m.id, out sb))
                {
                    if (sb.tint) plan.tints[m.id] = sb.rgb;
                    plan.buoys.Add(BuoyJson(m, sb.color, "buoy"));
                }
                else plan.buoys.Add(BuoyJson(m, null, null));
            }
            // the maps' own boats: Island Sprint sails the arcade boat, Archipelago the realistic one (no tuning)
            plan.profile = physics ?? (setup.map.tuning != null ? "arcade" : "realistic");
            setup.waves = new WaveSettings();
            if (waveHeight.HasValue) setup.waves.height = waveHeight.Value;
            if (windSpeed.HasValue) setup.wind.speed = windSpeed.Value;
            if (windDirection.HasValue) setup.wind.directionDeg = windDirection.Value;
            setup.boatCollisions = collisions;
            setup.appearance = appearance;
            bool hasCourse = setup.map.course.Length > 0;

            // ---- boats
            if (boatsJson == null)
            {
                boatsJson = new List<object> { new Dictionary<string, object> { { "id", "boat" } } };
            }
            if (boatsJson.Count == 0) throw new ProtocolError("bad_request", "boats: at least one boat");
            if (boatsJson.Count > MaxBoats)
                throw new ProtocolError("bad_request", "boats: at most " + MaxBoats + " (max_boats), got " + boatsJson.Count);
            var ids = new HashSet<string>();
            int nextSlot = 0, humans = 0;
            for (int i = 0; i < boatsJson.Count; i++)
            {
                string where = "boats[" + i + "]";
                var bj = boatsJson[i] as Dictionary<string, object>;
                if (bj == null) throw new ProtocolError("bad_request", where + ": expected an object");
                var b = new BoatRequest { id = Req.String(bj, "id", where + ".id") };
                if (!Name.IsMatch(b.id))
                    throw new ProtocolError("bad_request", where + ".id '" + b.id + "': a letter, then letters, digits, _ or -");
                if (!ids.Add(b.id)) throw new ProtocolError("bad_request", "boat id '" + b.id + "' is used twice");
                string ctl = bj.ContainsKey("controller") && bj["controller"] != null ? Req.String(bj, "controller", where + ".controller") : "external";
                if (ctl == "external") b.controller = SessionController.External;
                else if (ctl == "builtin") b.controller = SessionController.Builtin;
                else if (ctl == "human") b.controller = SessionController.Human;
                else throw new ProtocolError("bad_request", where + ".controller must be external, builtin or human, got '" + ctl + "'");
                if (b.controller == SessionController.Human)
                {
                    if (lockstep) throw new ProtocolError("bad_request", "boat '" + b.id + "': a human sails in real time only, not in lockstep");
                    if (++humans > 2) throw new ProtocolError("unsupported", "at most two human boats (one keyboard: WASD and arrows)");
                }
                if (b.controller == SessionController.Builtin && !hasCourse)
                    throw new ProtocolError("bad_request", "boat '" + b.id + "': the builtin bot sails a course, and this scenario has none");

                var st = bj.ContainsKey("start") && bj["start"] != null ? Req.Object(bj, "start", where + ".start") : null;
                if (st != null)
                {
                    b.hasStart = true;
                    float e = (float)Req.Number(st, "east", where + ".start.east");
                    float nn = (float)Req.Number(st, "north", where + ".start.north");
                    double h = Req.Number(st, "heading", where + ".start.heading");
                    if (h < 0 || h > 360) throw new ProtocolError("bad_request", where + ".start.heading must be in [0, 360], got " + Fmt(h));
                    b.start = new Vector3(e, 0f, nn);
                    b.heading = (float)(h % 360.0);
                }
                else if (useSlots)
                {
                    RaceMapDefinition m = setup.map;
                    if (m.startSlots == null || nextSlot >= m.startSlots.Length)
                        throw new ProtocolError("bad_request", "boat '" + b.id + "' has no start and the scenario's " +
                            (m.startSlots != null ? m.startSlots.Length : 0) + " start slots are taken; give it a start");
                    b.start = m.StartPosition(nextSlot++);
                    b.heading = m.startHeadingDeg;
                }
                else
                {
                    if (!haveDefaultStart)
                        throw new ProtocolError("bad_request", "boat '" + b.id + "' has no start; only the first boat may use the scenario's");
                    haveDefaultStart = false;
                    b.start = defaultStart;
                    b.heading = defaultHeading;
                }
                plan.boats.Add(b);
            }
            foreach (BoatRequest b in plan.boats)
                setup.boats.Add(new SessionBoat { name = b.id, start = b.start, headingDeg = b.heading, controller = b.controller });
            plan.setup = setup;
            return plan;
        }

        /// <summary>loaded.instruction: {"text": canonical, "steps": one per course element, "paraphrases": [...]}.</summary>
        static JsonObject InstructionJson(RaceMapDefinition map)
        {
            var paraphrases = new List<object>();
            for (int k = 1; k <= CourseInstruction.Paraphrases; k++) paraphrases.Add(CourseInstruction.Text(map, k));
            // what each course mark looks like (the words name them by it)
            var marks = new JsonObject();
            foreach (string id in CourseMarkIds(map))
            {
                MarkSpec m = map.FindMark(id);
                if (m != null) marks.Add(id, BuoyJson(m, null, null));
            }
            return new JsonObject()
                .Add("text", CourseInstruction.Text(map, 0))
                .Add("steps", new List<object>(CourseInstruction.Steps(map).ToArray()))
                .Add("paraphrases", paraphrases)
                .Add("marks", marks);
        }

        static readonly string[] GeneratorKeys = { "seed", "setting", "area_size", "islands", "landmarks", "shoals", "nav_marks", "current" };

        /// <summary>options.generator: what MapGenerator makes (its seed is read by the caller).</summary>
        static MapGenParams GeneratorParams(Dictionary<string, object> g)
        {
            var p = new MapGenParams();
            if (g == null) return p;
            foreach (string key in g.Keys)
                if (Array.IndexOf(GeneratorKeys, key) < 0)
                    throw new ProtocolError("unsupported", "unknown options.generator field '" + key + "' (known: " + string.Join(", ", GeneratorKeys) + ")");
            if (Req.Has(g, "setting"))
            {
                string t = Req.String(g, "setting", "options.generator.setting");
                MapSetting st;
                if (!MapGenParams.TryParseSetting(t, out st))
                    throw new ProtocolError("bad_request", "options.generator.setting must be open, lake, river, coast or any, got '" + t + "'");
                p.setting = st;
            }
            p.areaSize = GenNumber(g, "area_size", MapGenParams.MinArea, MapGenParams.MaxArea, p.areaSize);
            p.islands = GenNumber(g, "islands", 0, 1, p.islands);
            p.landmarks = GenNumber(g, "landmarks", 0, 1, p.landmarks);
            p.shoals = GenNumber(g, "shoals", 0, 1, p.shoals);
            p.navMarks = GenNumber(g, "nav_marks", 0, 1, p.navMarks);
            p.current = GenNumber(g, "current", 0, 2, p.current);
            return p;
        }

        static float GenNumber(Dictionary<string, object> g, string key, double min, double max, float def)
        {
            if (!Req.Has(g, key)) return def;
            double v = Req.Number(g, key, "options.generator." + key);
            if (v < min || v > max) throw new ProtocolError("bad_request", "options.generator." + key + " must be in [" + Fmt(min) + ", " + Fmt(max) + "], got " + Fmt(v));
            return (float)v;
        }

        /// <summary>hazards: false. Barrels, power-ups, rock spires, motorboats, whales and whirlpools go;
        /// gusts and calms stay (they are wind, not obstacles).</summary>
        static void RemoveHazards(RaceMapDefinition m)
        {
            m.barrelFields = new BarrelFieldSpec[0];
            m.boostPickups = new BoostPickupSpec[0];
            m.rockClusters = new RockClusterSpec[0];
            m.npcRoutes = new NpcRouteSpec[0];
            m.whales = new WhaleSpec[0];
            m.whirlpools = new WhirlpoolSpec[0];
        }

        /// <summary>randomise_hazards: every authored hazard seed h becomes h + seed (layouts; routes stay).</summary>
        static void ShiftHazardSeeds(RaceMapDefinition m, int seed)
        {
            foreach (BarrelFieldSpec f in m.barrelFields) f.seed = unchecked(f.seed + seed);
            foreach (RockClusterSpec r in m.rockClusters) r.seed = unchecked(r.seed + seed);
        }

        /// <summary>Marks of a map that no course element uses: its buoys (channel buoys, danger marks, a scenario's buoys).</summary>
        public static List<MarkSpec> BuoyMarks(RaceMapDefinition map)
        {
            var used = CourseMarkIds(map);
            var list = new List<MarkSpec>();
            foreach (MarkSpec m in map.marks) if (m != null && !used.Contains(m.id)) list.Add(m);
            return list;
        }

        public static HashSet<string> CourseMarkIds(RaceMapDefinition map)
        {
            var used = new HashSet<string>();
            foreach (CourseWaypoint wp in map.course)
            {
                if (wp.markA != null) used.Add(wp.markA);
                if (wp.IsLine && wp.markB != null) used.Add(wp.markB);
            }
            return used;
        }

        /// <summary>The colour name a mark is reported in: its paint (the first band of a banded buoy).</summary>
        /// <summary>The first paint colour as the spec has it: one of its colour names, else [r, g, b].</summary>
        static object MarkColor(MarkSpec m)
        {
            if (m.kind == MarkKind.CommitteeBoat) return "white";
            BuoyLook l = BuoyLook.Of(m);
            if (l == null || l.colors.Length == 0) return "orange";
            // the classic danger mark has always been reported as black
            if (Array.IndexOf(SpecColors, l.colors[0]) >= 0) return l.colors[0];
            UnityEngine.Color c = BuoyLook.Paint(l.colors[0]);
            return new List<object> { Math.Round(c.r, 2), Math.Round(c.g, 2), Math.Round(c.b, 2) };
        }

        static readonly string[] SpecColors = { "orange", "red", "green", "yellow", "blue", "white", "black" };

        static readonly string[] KindNames =
        {
            "course_mark", "gate_mark", "start_pin", "committee_boat", "port_hand", "starboard_hand", "isolated_danger",
            "cardinal_north", "cardinal_east", "cardinal_south", "cardinal_west", "safe_water", "special", "mooring",
            "fishing_float", "channel_pole", "racing_mark",
        };

        /// <summary>The protocol name of a mark kind ("port_hand", "cardinal_north", ...).</summary>
        public static string KindName(MarkKind k)
        {
            int i = (int)k;
            return i >= 0 && i < KindNames.Length ? KindNames[i] : k.ToString().ToLowerInvariant();
        }

        /// <summary>
        /// One mark as loaded.buoys (and instruction.marks) report it: where it is, its colour and waterline radius as
        /// before, and what it looks like: kind, shape, colors (paint, top to bottom, or the stripes), stripes, topmark,
        /// number, flag, region (lateral marks: IALA A or B). color/kind override the mark's own (scenario buoys).
        /// </summary>
        public static JsonObject BuoyJson(MarkSpec m, object color, string kind)
        {
            // id: the mark's, as ground truth objects and features (a shoal's marked_by) name it
            var o = new JsonObject().Add("id", m.id).Add("east", m.x).Add("north", m.z).Add("color", color ?? MarkColor(m)).Add("radius", BuoyLook.MarkRadius(m));
            o.Add("kind", kind ?? KindName(m.kind));
            BuoyLook l = BuoyLook.Of(m);
            if (l == null) return o;   // the committee boat
            var cols = new List<object>();
            string words;
            if (color is List<object>)
            {
                // a scenario buoy in its own [r, g, b]: no colour name for it
                cols.Add(color);
                words = (BuoyLook.Noun(l.shape) + (string.IsNullOrEmpty(l.number) ? "" : " number " + l.number));
            }
            else if (color is string && m.look == null)
            {
                // a scenario buoy drawn in its colour (the classic can or cone, tinted)
                l = l.Clone();
                l.colors = new[] { (string)color };
                cols.Add(color);
                words = l.Words();
            }
            else
            {
                foreach (string c in l.colors) cols.Add(c);
                words = l.Words();
            }
            o.Add("shape", BuoyLook.ShapeName(l.shape)).Add("colors", cols).Add("stripes", l.stripes)
             .Add("topmark", BuoyLook.TopmarkName(l.topmark))
             .Add("number", string.IsNullOrEmpty(l.number) ? null : l.number)
             .Add("flag", l.flag)
             .Add("height", Math.Round(l.Height, 2));
            if (l.region != null && kind == null) o.Add("region", l.region);
            o.Add("description", words);
            return o;
        }

        /// <summary>A built-in course in the scenario format (scenarios/README.md, "Course").</summary>
        public static object CourseJson(RaceMapDefinition map, float roundingRadius)
        {
            if (map.course.Length == 0) return null;
            var marks = new JsonObject();
            var seen = new HashSet<string>();
            var seq = new List<object>();
            for (int i = 0; i < map.course.Length; i++)
            {
                CourseWaypoint wp = map.course[i];
                foreach (string id in wp.IsLine ? new[] { wp.markA, wp.markB } : new[] { wp.markA })
                {
                    if (!seen.Add(id)) continue;
                    MarkSpec m = map.FindMark(id);
                    marks.Add(id, new List<object> { m.x, m.z });
                }
                var e = new JsonObject();
                switch (wp.kind)
                {
                    case WaypointKind.StartLine: e.Add("start", new List<object> { wp.markA, wp.markB }).Add("time", map.countdownSeconds); break;
                    case WaypointKind.RoundPort: e.Add("round", wp.markA).Add("side", "port"); break;
                    case WaypointKind.RoundStarboard: e.Add("round", wp.markA).Add("side", "starboard"); break;
                    case WaypointKind.Gate: e.Add("gate", new List<object> { wp.markA, wp.markB }); break;
                    case WaypointKind.FinishLine: e.Add("finish", new List<object> { wp.markA, wp.markB }); break;
                }
                if (wp.autopilotVia != null && wp.autopilotVia.Length > 0)
                {
                    var via = new List<object>();
                    foreach (Vector2 v in wp.autopilotVia) via.Add(new List<object> { v.x, v.y });
                    e.Add("via", via);
                }
                seq.Add(e);
            }
            var course = new JsonObject();
            if (roundingRadius != DefaultRoundingRadius) course.Add("rounding_radius", roundingRadius);
            course.Add("marks", marks).Add("sequence", seq);
            return course;
        }

        static string Fmt(double d) { return d.ToString("R", CultureInfo.InvariantCulture); }
    }

    /// <summary>
    /// An inline scenario, checked as scripts/scenarios/scenario.py's load_scenario checks a file (structure,
    /// ranges, course well-formedness); failures are invalid_scenario. Positions on land are not checked
    /// (check_positions needs the map's water polygons).
    /// </summary>
    public class InlineScenario
    {
        public string name;
        public string map;
        public Vector2 boat;
        public float windDirection, windSpeed;
        public List<Vector2> waypoints = new List<Vector2>();
        public Course course;
        public object courseJson;
        public float startTime;
        public float roundingRadius = Scenarios.DefaultRoundingRadius;
        public readonly List<BuoySpec> buoys = new List<BuoySpec>();

        /// <summary>One of the scenario's buoys: spawned as a floating mark (a green cone, or a can in its colour).</summary>
        public class BuoySpec
        {
            public string id;              // internal mark id, never shown to clients
            public Vector2 position;
            public object color = "orange"; // as loaded.buoys reports it: a colour name or [r, g, b]
            public Color rgb = new Color(1f, 0.5f, 0f);
            public bool tint;              // drawn in rgb rather than the mark kind's own colour
            /// <summary>shape / topmark / number / colors / stripes given: the buoy is built to this look; else null
            /// (a green cone, or a can in its colour, as always).</summary>
            public BuoyLook look;
            public MarkKind Kind
            {
                get
                {
                    if (look != null) return MarkKind.RacingMark;
                    return color as string == "green" ? MarkKind.StarboardHand : MarkKind.PortHand;
                }
            }
        }

        // scripts/scenarios/scenario.py COLORS
        static readonly Dictionary<string, Color> ColorRgb = new Dictionary<string, Color>
        {
            { "orange", new Color(1f, 0.5f, 0f) }, { "red", new Color(1f, 0f, 0f) }, { "green", new Color(0f, 0.8f, 0f) },
            { "yellow", new Color(1f, 1f, 0f) }, { "blue", new Color(0f, 0f, 1f) }, { "white", new Color(1f, 1f, 1f) },
            { "black", new Color(0.1f, 0.1f, 0.1f) },
        };

        public class Element
        {
            public string kind;              // start, round, gate, finish
            public string[] marks;
            public string side;
            public List<Vector2> via = new List<Vector2>();
            public bool IsLine { get { return kind != "round"; } }
        }

        public class Course
        {
            public readonly List<KeyValuePair<string, Vector2>> marks = new List<KeyValuePair<string, Vector2>>();
            public readonly List<Element> sequence = new List<Element>();

            public Vector2 Mark(string n)
            {
                foreach (var kv in marks) if (kv.Key == n) return kv.Value;
                throw new KeyNotFoundException(n);
            }

            public Vector2 Point(int i)
            {
                Element e = sequence[i];
                Vector2 s = Vector2.zero;
                foreach (string m in e.marks) s += Mark(m);
                return s / e.marks.Length;
            }

            public void Legs(int i, out Vector2 into, out Vector2 outOf)
            {
                Vector2 here = Point(i);
                Vector2 prev = i > 0 ? Point(i - 1) : here - Vector2.up;
                Vector2 next = i < sequence.Count - 1 ? Point(i + 1) : here + Vector2.up;
                into = Unit(here - prev);
                outOf = Unit(next - here);
            }
        }

        static readonly Regex MarkName = new Regex("^[A-Za-z][A-Za-z0-9_-]*$");
        // sensors, chart and instruction say what a policy may know (sim_protocol.sensors); they are the
        // harness's business, so a simulator accepts and ignores them: the connection stays full-information.
        static readonly string[] TopKeys = { "description", "map", "boat", "wind", "buoys", "waypoints", "planner", "video", "course",
                                             "sensors", "chart", "instruction" };
        static readonly string[] Colors = { "orange", "red", "green", "yellow", "blue", "white", "black" };

        static ProtocolError Bad(string msg) { return new ProtocolError("invalid_scenario", msg); }

        public static InlineScenario Parse(Dictionary<string, object> d)
        {
            var s = new InlineScenario();
            foreach (string k in d.Keys)
                if (Array.IndexOf(TopKeys, k) < 0)
                    throw Bad("unknown key '" + k + "' (allowed: " + string.Join(", ", TopKeys) + ")");
            foreach (string k in new[] { "map", "boat", "wind", "waypoints" })
                if (!d.ContainsKey(k)) throw Bad("missing required key '" + k + "'");
            s.map = d["map"] as string;
            if (string.IsNullOrEmpty(s.map)) throw Bad("map: expected a map name");
            s.name = "inline";   // a scenario file's name is its file name; inline it has none

            var wind = d["wind"] as Dictionary<string, object>;
            if (wind == null || wind.Count != 2 || !wind.ContainsKey("direction") || !wind.ContainsKey("speed"))
                throw Bad("wind: expected {direction, speed}");
            s.windDirection = (float)(Num(wind["direction"], "wind direction", 0, 360) % 360.0);
            s.windSpeed = (float)Num(wind["speed"], "wind speed", 0, 25);

            var wps = d["waypoints"] as List<object>;
            if (wps == null || wps.Count == 0) throw Bad("waypoints: expected a non-empty list of [east, north]");
            for (int i = 0; i < wps.Count; i++) s.waypoints.Add(Pos(wps[i], "waypoint " + (i + 1)));
            s.boat = Pos(d["boat"], "boat");

            object buoys;
            if (d.TryGetValue("buoys", out buoys) && buoys != null)
            {
                var bl = buoys as List<object>;
                if (bl == null) throw Bad("buoys: expected a list");
                for (int i = 0; i < bl.Count; i++) s.buoys.Add(Buoy(bl[i], "buoy " + (i + 1)));
            }
            Section(d, "planner", new[] { "grid_spacing", "max_leg_distance", "planning_delay" });
            var video = Section(d, "video", new[] { "speedup", "fps", "enabled" });
            if (video != null)
            {
                if (video.ContainsKey("enabled") && !(video["enabled"] is bool)) throw Bad("video enabled: expected true or false");
                if (video.ContainsKey("speedup") && Num(video["speedup"], "video speedup", null, null) <= 0) throw Bad("video speedup: must be positive");
                if (video.ContainsKey("fps")) Num(video["fps"], "video fps", 1, 120);
            }
            object c;
            if (d.TryGetValue("course", out c) && c != null)
            {
                s.ParseCourse(c);
                s.courseJson = c;
            }
            // internal ids for the buoys, clear of the course's mark names
            var taken = new HashSet<string>();
            if (s.course != null) foreach (var kv in s.course.marks) taken.Add(kv.Key);
            for (int i = 0; i < s.buoys.Count; i++)
            {
                string id = "buoy" + (i + 1);
                while (taken.Contains(id)) id += "_";
                taken.Add(id);
                s.buoys[i].id = id;
            }
            return s;
        }

        static Dictionary<string, object> Section(Dictionary<string, object> d, string key, string[] allowed)
        {
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return null;
            var sec = v as Dictionary<string, object>;
            if (sec == null) throw Bad(key + ": expected a mapping");
            foreach (string k in sec.Keys)
                if (Array.IndexOf(allowed, k) < 0) throw Bad(key + ": unknown key '" + k + "' (allowed: " + string.Join(", ", allowed) + ")");
            foreach (var kv in sec)
                if (!(kv.Value is bool)) Num(kv.Value, key + " " + kv.Key, null, null);
            return sec;
        }

        static BuoySpec Buoy(object v, string where)
        {
            var b = v as Dictionary<string, object>;
            if (b == null) throw Bad(where + ": expected {east, north, color}");
            foreach (string k in b.Keys)
                if (Array.IndexOf(BuoyKeys, k) < 0) throw Bad(where + ": unknown key '" + k + "' (allowed: " + string.Join(", ", BuoyKeys) + ")");
            if (!b.ContainsKey("east") || !b.ContainsKey("north")) throw Bad(where + ": expected {east, north}");
            var spec = new BuoySpec
            {
                position = new Vector2((float)Num(b["east"], where + " east", null, null), (float)Num(b["north"], where + " north", null, null)),
                tint = true,
            };
            object col;
            if (b.TryGetValue("color", out col))
            {
                var cs = col as string;
                if (cs != null)
                {
                    cs = cs.ToLowerInvariant();
                    if (Array.IndexOf(Colors, cs) < 0) throw Bad(where + ": unknown colour '" + cs + "'");
                    spec.color = cs;
                    spec.rgb = ColorRgb[cs];
                    spec.tint = cs != "red" && cs != "green";    // the red can and the green cone have those colours
                }
                else
                {
                    var cl = col as List<object>;
                    if (cl == null || cl.Count != 3) throw Bad(where + ": color must be a name or [r, g, b]");
                    var rgb = new float[3];
                    for (int i = 0; i < 3; i++) rgb[i] = (float)Num(cl[i], where + " color", 0, 1);
                    spec.color = cl;
                    spec.rgb = new Color(rgb[0], rgb[1], rgb[2]);
                }
            }
            spec.look = BuoyLookOf(b, spec, where);
            if (spec.look != null && spec.color is string) spec.tint = false;   // painted in its colours
            return spec;
        }

        static readonly string[] BuoyKeys = { "east", "north", "color", "shape", "topmark", "number", "colors", "stripes" };

        /// <summary>The look a scenario buoy asks for (shape, topmark, number, colors, stripes), or null for none.</summary>
        static BuoyLook BuoyLookOf(Dictionary<string, object> b, BuoySpec spec, string where)
        {
            if (!b.ContainsKey("shape") && !b.ContainsKey("topmark") && !b.ContainsKey("number") && !b.ContainsKey("colors") && !b.ContainsKey("stripes"))
                return null;
            string named = spec.color as string ?? "orange";
            var l = new BuoyLook { shape = named == "green" ? BuoyShape.Cone : BuoyShape.Can, colors = new[] { named } };
            object v;
            if (b.TryGetValue("shape", out v))
            {
                BuoyShape s;
                if (!(v is string) || !BuoyLook.TryParseShape((string)v, out s))
                    throw Bad(where + ": shape must be one of " + string.Join(", ", BuoyLook.ShapeNames));
                l.shape = s;
            }
            if (b.TryGetValue("topmark", out v))
            {
                BuoyTopmark t;
                if (!(v is string) || !BuoyLook.TryParseTopmark((string)v, out t))
                    throw Bad(where + ": topmark must be one of " + string.Join(", ", BuoyLook.TopmarkNames));
                l.topmark = t;
            }
            if (b.TryGetValue("colors", out v))
            {
                var list = v as List<object>;
                if (list == null || list.Count < 1 || list.Count > 4) throw Bad(where + ": colors must be a list of 1 to 4 colour names (top to bottom)");
                var names = new string[list.Count];
                for (int i = 0; i < list.Count; i++)
                {
                    string c = (list[i] as string ?? "").ToLowerInvariant();
                    if (!BuoyLook.IsColour(c))
                        throw Bad(where + ": colors: unknown colour '" + list[i] + "' (known: " + string.Join(", ", new List<string>(BuoyLook.Palette.Keys).ToArray()) + ")");
                    names[i] = c;
                }
                l.colors = names;
                if (!b.ContainsKey("color")) spec.color = names[0];
            }
            if (b.TryGetValue("stripes", out v))
            {
                if (!(v is bool)) throw Bad(where + ": stripes must be true or false");
                l.stripes = (bool)v;
            }
            if (b.TryGetValue("number", out v) && v != null)
            {
                string n = v is string ? (string)v : Convert.ToString(v, CultureInfo.InvariantCulture);
                if (n.Length < 1 || n.Length > 3) throw Bad(where + ": number must be 1 to 3 digits or letters");
                foreach (char c in n) if (!BuoyBuilder.CanPaint(c)) throw Bad(where + ": number: cannot paint '" + c + "' (digits and letters A-Z)");
                l.number = n.ToUpperInvariant();
            }
            return l;
        }

        /// <summary>The course for loaded: as sent, with only the marks the sequence uses (the others are not placed).</summary>
        public object CourseJsonUsedMarks()
        {
            var c = courseJson as Dictionary<string, object>;
            if (c == null || course == null) return courseJson;
            var used = new HashSet<string>();
            foreach (Element e in course.sequence) foreach (string m in e.marks) used.Add(m);
            var copy = new Dictionary<string, object>();
            foreach (var kv in c)
            {
                var marks = kv.Value as Dictionary<string, object>;
                if (kv.Key != "marks" || marks == null) { copy[kv.Key] = kv.Value; continue; }
                var kept = new Dictionary<string, object>();
                foreach (var m in marks) if (used.Contains(m.Key)) kept[m.Key] = m.Value;
                copy[kv.Key] = kept;
            }
            return copy;
        }

        static double Num(object v, string where, double? lo, double? hi)
        {
            double d;
            if (v is long) d = (long)v;
            else if (v is double) d = (double)v;
            else throw Bad(where + ": expected a number");
            if (double.IsNaN(d) || double.IsInfinity(d)) throw Bad(where + ": expected a finite number");
            if ((lo.HasValue && d < lo.Value) || (hi.HasValue && d > hi.Value))
                throw Bad(where + ": " + d.ToString("R", CultureInfo.InvariantCulture) + " is outside [" + lo + ", " + hi + "]");
            return d;
        }

        static Vector2 Pos(object v, string where)
        {
            var dict = v as Dictionary<string, object>;
            if (dict != null)
            {
                if (dict.Count != 2 || !dict.ContainsKey("east") || !dict.ContainsKey("north"))
                    throw Bad(where + ": expected {east, north}");
                return new Vector2((float)Num(dict["east"], where + " east", null, null), (float)Num(dict["north"], where + " north", null, null));
            }
            var list = v as List<object>;
            if (list != null && list.Count == 2)
                return new Vector2((float)Num(list[0], where + " east", null, null), (float)Num(list[1], where + " north", null, null));
            throw Bad(where + ": expected [east, north] or {east, north}");
        }

        static Vector2 Unit(Vector2 v)
        {
            float l = v.magnitude;
            return l > 0f ? v / l : Vector2.zero;
        }

        static readonly string[] Kinds = { "start", "round", "gate", "finish" };

        void ParseCourse(object v)
        {
            var c = v as Dictionary<string, object>;
            if (c == null) throw Bad("course: expected a mapping with marks and sequence");
            foreach (string k in c.Keys)
                if (k != "marks" && k != "sequence" && k != "rounding_radius")
                    throw Bad("course: unknown key '" + k + "' (allowed: marks, rounding_radius, sequence)");
            if (!c.ContainsKey("marks") || !c.ContainsKey("sequence")) throw Bad("course: missing marks or sequence");
            var marks = c["marks"] as Dictionary<string, object>;
            if (marks == null || marks.Count == 0) throw Bad("course marks: expected a mapping of name: [east, north]");
            course = new Course();
            foreach (var kv in marks)
            {
                if (!MarkName.IsMatch(kv.Key)) throw Bad("course marks: '" + kv.Key + "' is not a mark name (a letter, then letters, digits, _ or -)");
                course.marks.Add(new KeyValuePair<string, Vector2>(kv.Key, Pos(kv.Value, "course mark " + kv.Key)));
            }
            var seq = c["sequence"] as List<object>;
            if (seq == null || seq.Count < 2) throw Bad("course sequence: expected a list from a start to a finish");
            for (int i = 0; i < seq.Count; i++)
            {
                string where = "course element " + (i + 1);
                var e = seq[i] as Dictionary<string, object>;
                if (e == null) throw Bad(where + ": expected a mapping such as {round: <mark>, side: port}");
                string kind = null;
                int found = 0;
                foreach (string k in Kinds) if (e.ContainsKey(k)) { kind = k; found++; }
                if (found != 1) throw Bad(where + ": expected exactly one of start, round, gate, finish");
                where += " (" + kind + ")";
                string[] allowed = kind == "start" ? new[] { "time" } : kind == "round" ? new[] { "side", "via" } : new[] { "via" };
                foreach (string k in e.Keys)
                    if (k != kind && Array.IndexOf(allowed, k) < 0) throw Bad(where + ": unknown key '" + k + "'");
                var el = new Element { kind = kind };
                if (kind == "round")
                {
                    var m = e[kind] as string;
                    if (string.IsNullOrEmpty(m)) throw Bad(where + ": expected a mark name");
                    el.marks = new[] { m };
                    object side;
                    e.TryGetValue("side", out side);
                    el.side = side as string;
                    if (el.side != "port" && el.side != "starboard") throw Bad(where + ": side must be port or starboard");
                }
                else
                {
                    var l = e[kind] as List<object>;
                    if (l == null || l.Count != 2 || !(l[0] is string) || !(l[1] is string) || ((string)l[0]).Length == 0 || ((string)l[1]).Length == 0)
                        throw Bad(where + ": expected two mark names [a, b]");
                    if ((string)l[0] == (string)l[1]) throw Bad(where + ": a line needs two different marks");
                    el.marks = new[] { (string)l[0], (string)l[1] };
                }
                object via;
                if (e.TryGetValue("via", out via) && via != null)
                {
                    var vl = via as List<object>;
                    if (vl == null) throw Bad(where + ": via must be a list of [east, north]");
                    for (int j = 0; j < vl.Count; j++) el.via.Add(Pos(vl[j], where + " via " + (j + 1)));
                }
                if (e.ContainsKey("time")) startTime = (float)Num(e["time"], where + " time", 0, null);
                foreach (string m in el.marks)
                {
                    bool known = false;
                    foreach (var kv in course.marks) if (kv.Key == m) known = true;
                    if (!known) throw Bad(where + ": no mark '" + m + "'");
                }
                course.sequence.Add(el);
            }
            int n = course.sequence.Count;
            for (int i = 0; i < n; i++)
            {
                string k = course.sequence[i].kind;
                string expected = i == 0 ? "start" : i == n - 1 ? "finish" : null;
                if (expected != null && k != expected)
                    throw Bad("course element " + (i + 1) + ": the course must " + (i == 0 ? "begin" : "end") + " with a " + expected + ", got " + k);
                if (expected == null && (k == "start" || k == "finish"))
                    throw Bad("course element " + (i + 1) + ": a " + k + " may only come " + (k == "start" ? "first" : "last"));
            }
            if (course.sequence[0].via.Count > 0) throw Bad("course element 1 (start): via points lead to an element; the start has none");
            if (c.ContainsKey("rounding_radius"))
            {
                roundingRadius = (float)Num(c["rounding_radius"], "course rounding_radius", 0, null);
                if (roundingRadius <= 0f) throw Bad("course rounding_radius: must be positive");
            }
            // geometry
            for (int i = 0; i < n; i++)
            {
                Element el = course.sequence[i];
                string where = "course element " + (i + 1) + " (" + el.kind + ")";
                if (i > 0 && Vector2.Distance(course.Point(i - 1), course.Point(i)) < 1f)
                    throw Bad(where + ": lies on element " + i + "; there is no leg between them");
                if (el.IsLine && Vector2.Distance(course.Mark(el.marks[0]), course.Mark(el.marks[1])) < 1f)
                    throw Bad(where + ": its ends are less than 1 m apart");
            }
            for (int i = 0; i < n; i++)
            {
                Element el = course.sequence[i];
                if (!el.IsLine) continue;
                Vector2 line = Unit(course.Mark(el.marks[1]) - course.Mark(el.marks[0]));
                Vector2 into, outOf;
                course.Legs(i, out into, out outOf);
                Vector2 leg = el.kind == "start" ? outOf : into;
                float angle = Mathf.Asin(Mathf.Min(1f, Mathf.Abs(line.x * leg.y - line.y * leg.x))) * Mathf.Rad2Deg;
                if (angle < 10f)
                    throw Bad("course element " + (i + 1) + " (" + el.kind + "): the leg crosses the line at " +
                        angle.ToString("F0", CultureInfo.InvariantCulture) + " deg (at least 10), so the crossing direction is unclear");
            }
        }

        /// <summary>Default start heading: towards the first course element, or the first waypoint without a course.</summary>
        public float StartHeading()
        {
            Vector2 target = course != null ? course.Point(0) : waypoints[0];
            Vector2 d = target - boat;
            if (d.sqrMagnitude < 1e-6f) return 0f;
            return Mathf.Repeat(Mathf.Atan2(d.x, d.y) * Mathf.Rad2Deg, 360f);
        }

        /// <summary>
        /// The Unity map with this scenario's course, start and wind (scenarios/README.md, "In Unity"):
        /// line ends become a committee boat (the starboard end, seen crossing the line) and a pin,
        /// gate ends gate marks, rounded marks course marks; via points the autopilot's via points.
        /// designWindDeg is the scenario's wind, so the builtin bot follows those via points.
        /// </summary>
        public RaceMapDefinition ToMap(RaceMapDefinition m)
        {
            m.name = name;
            m.designWindDeg = windDirection;
            m.windSpeed = windSpeed;
            m.startSlots = new[] { boat };
            m.startHeadingDeg = StartHeading();
            // the map's own buoys stay (channel buoys, danger marks), its course marks go;
            // then the scenario's course marks and its buoys
            var marks = new List<MarkSpec>();
            var names = new HashSet<string>();
            if (course != null) foreach (var kv in course.marks) names.Add(kv.Key);
            foreach (BuoySpec b in buoys) names.Add(b.id);
            foreach (MarkSpec own in Scenarios.BuoyMarks(m))
                if (!names.Contains(own.id)) marks.Add(own);
            foreach (BuoySpec b in buoys)
                marks.Add(new MarkSpec(b.id, b.Kind, b.position.x, b.position.y, "Buoy") { look = b.look, unlit = true });
            if (course == null)
            {
                m.marks = marks.ToArray();
                m.course = new CourseWaypoint[0];
                m.countdownSeconds = 0f;
                return m;
            }
            var kinds = new Dictionary<string, MarkKind>();
            var wps = new List<CourseWaypoint>();
            for (int i = 0; i < course.sequence.Count; i++)
            {
                Element el = course.sequence[i];
                Vector2[] via = el.via.ToArray();
                if (el.kind == "round")
                {
                    if (!kinds.ContainsKey(el.marks[0])) kinds[el.marks[0]] = MarkKind.CourseMark;
                    wps.Add(new CourseWaypoint(el.side == "port" ? WaypointKind.RoundPort : WaypointKind.RoundStarboard,
                        el.marks[0], null, el.marks[0], via));
                    continue;
                }
                if (el.kind == "gate")
                {
                    foreach (string mk in el.marks) if (!kinds.ContainsKey(mk)) kinds[mk] = MarkKind.GateMark;
                    wps.Add(new CourseWaypoint(WaypointKind.Gate, el.marks[0], el.marks[1], "Gate", via));
                    continue;
                }
                // start / finish line: the committee boat at the starboard end
                Vector2 into, outOf;
                course.Legs(i, out into, out outOf);
                Vector2 f = el.kind == "start" ? outOf : into;
                Vector2 right = new Vector2(f.y, -f.x);
                Vector2 mid = course.Point(i);
                bool firstIsStarboard = Vector2.Dot(course.Mark(el.marks[0]) - mid, right) > 0f;
                string boatEnd = firstIsStarboard ? el.marks[0] : el.marks[1];
                foreach (string mk in el.marks)
                    if (!kinds.ContainsKey(mk)) kinds[mk] = mk == boatEnd ? MarkKind.CommitteeBoat : MarkKind.StartPin;
                wps.Add(new CourseWaypoint(el.kind == "start" ? WaypointKind.StartLine : WaypointKind.FinishLine,
                    el.marks[0], el.marks[1], el.kind == "start" ? "Start" : "Finish", via));
            }
            foreach (var kv in course.marks)
            {
                MarkKind k;
                if (!kinds.TryGetValue(kv.Key, out k)) continue;   // a mark no element uses is not placed
                marks.Add(new MarkSpec(kv.Key, k, kv.Value.x, kv.Value.y, kv.Key));
            }
            m.marks = marks.ToArray();
            m.course = wps.ToArray();
            m.countdownSeconds = startTime;
            return m;
        }
    }

    /// <summary>Typed access to request fields; a missing or mistyped field is a bad_request.</summary>
    public static class Req
    {
        public static bool Has(Dictionary<string, object> d, string key)
        {
            object v;
            return d.TryGetValue(key, out v) && v != null;
        }

        public static object Get(Dictionary<string, object> d, string key, string where)
        {
            object v;
            if (!d.TryGetValue(key, out v) || v == null) throw new ProtocolError("bad_request", "missing field '" + where + "'");
            return v;
        }

        public static string String(Dictionary<string, object> d, string key, string where)
        {
            var s = Get(d, key, where) as string;
            if (s == null) throw new ProtocolError("bad_request", "'" + where + "' must be a string");
            return s;
        }

        public static bool Bool(Dictionary<string, object> d, string key, string where)
        {
            object v = Get(d, key, where);
            if (!(v is bool)) throw new ProtocolError("bad_request", "'" + where + "' must be true or false");
            return (bool)v;
        }

        public static double Number(Dictionary<string, object> d, string key, string where)
        {
            object v = Get(d, key, where);
            double x;
            if (v is long) x = (long)v;
            else if (v is double) x = (double)v;
            else throw new ProtocolError("bad_request", "'" + where + "' must be a number");
            if (double.IsNaN(x) || double.IsInfinity(x)) throw new ProtocolError("bad_request", "'" + where + "' must be finite");
            return x;
        }

        public static long Int(Dictionary<string, object> d, string key, string where)
        {
            object v = Get(d, key, where);
            if (v is long) return (long)v;
            if (v is double && Math.Floor((double)v) == (double)v && Math.Abs((double)v) < 9e15) return (long)(double)v;
            throw new ProtocolError("bad_request", "'" + where + "' must be an integer");
        }

        public static long OptInt(Dictionary<string, object> d, string key, long def)
        {
            if (!Has(d, key)) return def;
            long v = Int(d, key, key);
            if (v < int.MinValue || v > int.MaxValue) throw new ProtocolError("bad_request", "'" + key + "' is out of range");
            return v;
        }

        public static Dictionary<string, object> Object(Dictionary<string, object> d, string key, string where)
        {
            var o = Get(d, key, where) as Dictionary<string, object>;
            if (o == null) throw new ProtocolError("bad_request", "'" + where + "' must be an object");
            return o;
        }

        public static Dictionary<string, object> OptObject(Dictionary<string, object> d, string key)
        {
            return Has(d, key) ? Object(d, key, key) : null;
        }

        public static List<object> OptList(Dictionary<string, object> d, string key)
        {
            if (!Has(d, key)) return null;
            var l = d[key] as List<object>;
            if (l == null) throw new ProtocolError("bad_request", "'" + key + "' must be a list");
            return l;
        }
    }
}
