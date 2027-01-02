using System;
using System.Collections.Generic;
using UnityEngine;

namespace SailSim.Protocol
{
    /// <summary>
    /// One client connection = one session (docs/sim_protocol.md in sailboat-simulator): its mode, its
    /// scenario and boats, its clock. Runs on the main thread; requests are handled strictly in order,
    /// and a request that spans frames (load, a reset that rebuilds, step) holds back the ones after it.
    ///
    /// Lockstep clock: between requests the world is frozen (Time.timeScale = 0). A step of n ticks runs
    /// with Time.captureDeltaTime = k * tick (k = ticks still to go, at most MaxTicksPerFrame), so a frame
    /// advances game time by exactly k ticks and Unity runs exactly k FixedUpdates in it (never more:
    /// the fixed-step backlog is always below one tick). TickStart / TickEnd count the ticks and bracket
    /// each one, so Unity's own FixedUpdate order (EnvironmentManager, Sailboat, hazards, RaceManager,
    /// physics) is untouched. Rigidbody interpolation is off in lockstep: interpolated transforms depend
    /// on the frame timing and are read in FixedUpdate (autopilot, whales, power-ups).
    /// </summary>
    public class ProtocolSession
    {
        public const string Version = "0.2";
        const int MaxTicksPerFrame = 50;
        const int MaxImageSide = 4096;

        readonly ProtocolServer _host;
        readonly int _conn;
        readonly Queue<Dictionary<string, object>> _requests = new Queue<Dictionary<string, object>>();

        // hello
        bool _hello;
        bool _lockstep;
        float _realtimeFactor = 1f;
        float _observeHz;
        bool _closed;

        // world
        LoadPlan _plan;
        GameBootstrap _boot;
        bool _resetDone;
        bool _running;          // real time: the clock runs
        int _builtSeed;
        readonly List<BoatState> _boats = new List<BoatState>();
        readonly Dictionary<string, BoatState> _byId = new Dictionary<string, BoatState>();
        readonly Dictionary<Sailboat, BoatState> _byBoat = new Dictionary<Sailboat, BoatState>();
        readonly HashSet<string> _courseMarks = new HashSet<string>();
        int _seed;

        // clock
        long _ticks;
        double _ticksPerSecond = 50.0;
        bool _uncommittedStep;
        bool _gunFired;
        readonly List<JsonObject> _events = new List<JsonObject>();

        // a request in progress
        enum Busy { None, Loading, Stepping }
        Busy _busy;
        long _busyId;
        long _stepTarget;
        LoadPlan _pendingPlan;
        int? _pendingResetSeed;   // a reset that rebuilt the world: reset with this seed when it is built
        Dictionary<BoatState, Pose> _pendingPoses;   // and these boats where that reset asked
        int _framesSinceBuilt;
        GameBootstrap _oldBoot;   // the world being replaced
        float _nextPush;

        // time settings to restore when the session ends
        readonly float _savedTimeScale, _savedCapture, _savedMaxDelta;

        class BoatState
        {
            public string id;
            public BoatRequest request;
            public Racer racer;
            public AgentControlSource agent;
            public BoatProbe probe;
            public bool aground, capsized, ocs;
            public int touches;          // course marks touched (buoys do not count)
            public int seenTouches;      // RaceEntrant.MarkTouches, which counts every mark
            public readonly HashSet<string> contacts = new HashSet<string>();
            public double?[] passed = new double?[0];
        }

        public ProtocolSession(ProtocolServer host, int connection)
        {
            _host = host;
            _conn = connection;
            _savedTimeScale = Time.timeScale;
            _savedCapture = Time.captureDeltaTime;
            _savedMaxDelta = Time.maximumDeltaTime;
            double fdt = Time.fixedDeltaTime;
            if (fdt > 0 && Math.Abs(1.0 / fdt - Math.Round(1.0 / fdt)) < 1e-3) _ticksPerSecond = Math.Round(1.0 / fdt);
            else _ticksPerSecond = 1.0 / fdt;
            Whale.BoatThrown += OnWhaleThrew;
        }

        public bool Closed { get { return _closed; } }
        public bool Idle { get { return _busy == Busy.None && _requests.Count == 0; } }
        public bool FrozenLockstep { get { return _lockstep && _busy != Busy.Stepping; } }

        public void Dispose()
        {
            _closed = true;
            Whale.BoatThrown -= OnWhaleThrew;
            UnhookWorld();
            Time.timeScale = _savedTimeScale > 0f ? _savedTimeScale : 1f;
            Time.captureDeltaTime = _savedCapture;
            Time.maximumDeltaTime = _savedMaxDelta;
        }

        // ------------------------------------------------------------------ input

        public void OnText(string text)
        {
            if (_closed) return;
            object parsed;
            try { parsed = Json.Parse(text); }
            catch (Exception e)
            {
                SendError(null, "bad_request", "malformed JSON: " + e.Message);
                return;
            }
            var req = parsed as Dictionary<string, object>;
            if (req == null)
            {
                SendError(null, "bad_request", "a message is one JSON object");
                return;
            }
            _requests.Enqueue(req);
        }

        /// <summary>Main thread, every frame: progress what is in flight, then handle queued requests in order.</summary>
        public void Update()
        {
            if (_closed) return;
            try
            {
                if (_busy == Busy.Loading) ContinueLoad();
                if (_busy == Busy.Stepping) ContinueStep();
                while (_busy == Busy.None && _requests.Count > 0 && !_closed)
                    Handle(_requests.Dequeue());
                if (!_lockstep && _running && _observeHz > 0f && _busy == Busy.None && Time.unscaledTime >= _nextPush)
                {
                    float period = 1f / _observeHz;
                    _nextPush = Mathf.Max(_nextPush + period, Time.unscaledTime + 0.25f * period);
                    Send(Observation(null, false));
                }
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                SendError(_busy != Busy.None ? (long?)_busyId : null, "internal", "the simulator failed: " + e.Message);
                _host.CloseConnection(_conn, 1011);
                _closed = true;
            }
        }

        void Handle(Dictionary<string, object> req)
        {
            long? id = null;
            object idv;
            if (req.TryGetValue("id", out idv))
            {
                if (idv is long) id = (long)idv;
                else if (idv is double && Math.Floor((double)idv) == (double)idv) id = (long)(double)idv;
            }
            object tv;
            string type = req.TryGetValue("type", out tv) ? tv as string : null;
            if (type == null) { SendError(id, "bad_request", "every message needs a string 'type'"); return; }
            if (type != "hello" && type != "load" && type != "reset" && type != "act" && type != "step" && type != "observe" && type != "render")
            {
                SendError(id, "unknown_type", "unknown message type '" + type + "'");
                return;
            }
            if (!id.HasValue) { SendError(null, "bad_request", "a request needs an integer 'id'"); return; }
            try
            {
                if (type != "hello" && !_hello) throw new ProtocolError("not_ready", "send hello first");
                switch (type)
                {
                    case "hello": Hello(id.Value, req); break;
                    case "load": Load(id.Value, req); break;
                    case "reset": Reset(id.Value, req); break;
                    case "act": Act(id.Value, req); break;
                    case "step": Step(id.Value, req); break;
                    case "observe": NeedReset(); Send(Observation(id.Value, true)); break;
                    case "render": Render(id.Value, req); break;
                }
            }
            catch (ProtocolError e)
            {
                SendError(id, e.Code, e.Message);
                if (e.Code == "version_mismatch") { _host.CloseConnection(_conn, 1002); _closed = true; }
            }
        }

        // ------------------------------------------------------------------ hello

        void Hello(long id, Dictionary<string, object> req)
        {
            if (_hello) throw new ProtocolError("bad_request", "hello was already sent; the mode is fixed for the session");
            string protocol = Req.String(req, "protocol", "protocol");   // required (a missing one is a bad_request)
            if (!VersionCompatible(protocol))
                throw new ProtocolError("version_mismatch", "client speaks protocol " + protocol + ", this simulator speaks " + Version);
            Req.String(req, "client", "client");
            string mode = Req.String(req, "mode", "mode");
            if (mode != "lockstep" && mode != "realtime") throw new ProtocolError("bad_request", "mode must be lockstep or realtime");
            float factor = 1f, hz = 0f;
            if (Req.Has(req, "realtime_factor"))
            {
                factor = (float)Req.Number(req, "realtime_factor", "realtime_factor");
                if (factor <= 0f || factor > 100f) throw new ProtocolError("bad_request", "realtime_factor must be in (0, 100]");
            }
            if (Req.Has(req, "observe_hz"))
            {
                hz = (float)Req.Number(req, "observe_hz", "observe_hz");
                if (hz < 0f || hz > 1000f) throw new ProtocolError("bad_request", "observe_hz must be in [0, 1000]");
            }
            _hello = true;
            _lockstep = mode == "lockstep";
            _realtimeFactor = factor;
            _observeHz = hz;
            Freeze();
            Debug.Log("SAILSIM protocol: session " + _conn + " (" + Req.String(req, "client", "client") + "), " + mode);
            Send(new JsonObject()
                .Add("type", "hello").Add("re", id).Add("protocol", Version)
                .Add("simulator", "unity-sailboat").Add("simulator_version", ProtocolServer.SimulatorVersion)
                .Add("mode", mode).Add("tick", 1.0 / _ticksPerSecond)   // the project's 2822399/141120000 s, i.e. 0.02 s
                .Add("cameras", ProtocolCameras.Available ? new List<object>(ProtocolCameras.Names) : new List<object>())
                .Add("render_layers", ProtocolCameras.Available ? new List<object>(Layers) : new List<object>())
                .Add("options", new List<object>(Scenarios.Options))
                .Add("max_boats", Scenarios.MaxBoats));
        }

        static bool VersionCompatible(string client)
        {
            string[] c = client.Split('.'), s = Version.Split('.');
            int cMaj, cMin, sMaj, sMin;
            if (c.Length != 2 || !int.TryParse(c[0], out cMaj) || !int.TryParse(c[1], out cMin)) return false;
            sMaj = int.Parse(s[0]);
            sMin = int.Parse(s[1]);
            if (cMaj != sMaj) return false;
            return sMaj == 0 ? cMin == sMin : cMin <= sMin;
        }

        // ------------------------------------------------------------------ load / reset

        void Load(long id, Dictionary<string, object> req)
        {
            LoadPlan plan = Scenarios.Plan(req, _lockstep);   // throws before anything changes
            _pendingPoses = null;
            StartBuild(id, plan, null);
        }

        void StartBuild(long id, LoadPlan plan, int? resetSeed)
        {
            UnhookWorld();
            Freeze();
            _pendingPlan = plan;
            _pendingResetSeed = resetSeed;
            _busy = Busy.Loading;
            _busyId = id;
            _framesSinceBuilt = -1;
            _oldBoot = GameBootstrap.Instance;
            GameBootstrap.Session = plan.setup;
            IslandManager.Keep(plan.setup.map);
            // lockstep: a new physics scene for every world. The default one outlives the reload, and contacts in it can
            // come out differently depending on the worlds before (PhysicsStep steps the new one)
            GameBootstrap.ReloadScene(_lockstep);
        }

        void ContinueLoad()
        {
            GameBootstrap boot = GameBootstrap.Instance;
            if (boot == null || ReferenceEquals(boot, _oldBoot) || boot.ActiveSession != _pendingPlan.setup || boot.Env == null) return;
            // one frame after the scene is built, so every Start() has run
            if (_framesSinceBuilt < 1) { _framesSinceBuilt++; return; }
            _busy = Busy.None;
            _oldBoot = null;
            HookWorld(boot, _pendingPlan);
            if (_pendingResetSeed.HasValue)
            {
                var poses = _pendingPoses;
                _pendingPoses = null;
                if (poses != null)
                {
                    // the rebuilt world has new BoatStates: match them by id
                    var byId = new Dictionary<BoatState, Pose>();
                    foreach (var kv in poses) byId[_byId[kv.Key.id]] = kv.Value;
                    poses = byId;
                }
                DoReset(_pendingResetSeed.Value, poses);
                Send(Observation(_busyId, true));
                return;
            }
            var boats = new List<object>();
            foreach (BoatState b in _boats)
            {
                Sailboat s = b.racer.Boat;
                boats.Add(new JsonObject()
                    .Add("id", b.id).Add("controller", b.request.ControllerName).Add("profile", _plan.profile)
                    .Add("limits", new JsonObject()
                        .Add("rudder_max", s.maxRudderAngle)
                        .Add("boom_range", new List<object> { s.minBoomAngle, s.maxBoomAngle })
                        .Add("rudder_rate", s.rudderRateDegPerSec)
                        .Add("sheet_rate", s.sheetRateDegPerSec)));
            }
            var loadedMsg = new JsonObject()
                .Add("type", "loaded").Add("re", _busyId)
                .Add("scenario", _plan.scenarioName).Add("map", _plan.mapName)
                .Add("boats", boats).Add("course", _plan.course)
                .Add("start_time", _plan.startTime.HasValue ? (object)_plan.startTime.Value : null)
                .Add("buoys", _plan.buoys)
                .Add("hazards", Hazards(boot))
                .Add("landmarks", LandmarkBuilder.ProtocolJson(boot.Race != null ? boot.Race.Map : null))
                .Add("features", MapFeatures.ProtocolJson(boot.Race != null ? boot.Race.Map : null))
                .Add("land", LandGrid(boot));
            // a generated map's area: the square its things are in and tasks belong in
            if (boot.RaceMap != null && boot.RaceMap.areaSize > 0f)
                loadedMsg.Add("area", new JsonObject().Add("east", boot.RaceMap.Area.xMin).Add("north", boot.RaceMap.Area.yMin).Add("size", boot.RaceMap.areaSize));
            object look = Appearance.ProtocolJson();
            if (look != null) loadedMsg.Add("appearance", look);
            if (_plan.instruction != null) loadedMsg.Add("instruction", _plan.instruction);   // absent for inline scenarios
            Send(loadedMsg);
        }

        const float RockReach = 1.25f;      // a rock's waterline ring reaches up to 1.25 x its radius (HazardBuilder.Boulder)

        /// <summary>loaded.hazards: the static hazards of the world as built (rocks, barrels at their
        /// anchors), each with how far from its point it reaches at the waterline. Whales, motorboats and
        /// whirlpools move and are not listed; with hazards off the list is empty.</summary>
        static List<object> Hazards(GameBootstrap boot)
        {
            var list = new List<object>();
            RaceManager race = boot.Race;
            if (race == null) return list;
            foreach (Vector3 r in race.Rocks)
                list.Add(new JsonObject().Add("kind", "rock")
                    .Add("east", Round2(r.x)).Add("north", Round2(r.y)).Add("radius", Round2(RockReach * r.z)));
            float barrelReach = Mathf.Max(BarrelMesh.Radius, BarrelMesh.HalfHeight) + 0.03f;   // its collider, lying or upright
            foreach (FloatingBarrel b in race.Barrels)
            {
                if (b == null) continue;
                list.Add(new JsonObject().Add("kind", "barrel")
                    .Add("east", Round2(b.anchor.x)).Add("north", Round2(b.anchor.y))
                    .Add("radius", Round2(barrelReach + b.driftRadius)));   // it drifts on a circle round its anchor
            }
            return list;
        }

        static double Round2(float v) { return Math.Round(v, 2); }

        const float LandCell = 4f;          // m per grid cell
        const float LandMargin = 200f;      // m of grid round the course (or round the start); generated maps: their area
        const float LandDepth = 3f;         // m: shallower is marked, CourseAutopilot.ShallowDepth on flat water

        /// <summary>loaded.land: which cells round the course are land or too shallow to sail, sampled at
        /// each cell's centre from the same terrain the boat grounds on. Rows run south to north, each a
        /// string of '0' (water) and '1' (land), west to east.</summary>
        static JsonObject LandGrid(GameBootstrap boot)
        {
            IslandManager islands = boot.Islands;
            if (islands == null) return null;
            Rect r;
            if (boot.Race != null) r = boot.Race.CourseBounds();
            else
            {
                Vector3 p = boot.Racers.Count > 0 ? boot.Racers[0].Boat.transform.position : Vector3.zero;
                r = new Rect(p.x, p.z, 0f, 0f);
            }
            // a generated map: its area and no more, so all water on the grid is water a task may use
            float margin = boot.RaceMap != null && boot.RaceMap.areaSize > 0f ? 0f : LandMargin;
            float e0 = Mathf.Floor((r.xMin - margin) / LandCell) * LandCell;
            float n0 = Mathf.Floor((r.yMin - margin) / LandCell) * LandCell;
            int cols = Mathf.CeilToInt((r.xMax + margin - e0) / LandCell);
            int rows = Mathf.CeilToInt((r.yMax + margin - n0) / LandCell);
            var mask = new List<object>(rows);
            var sb = new System.Text.StringBuilder(cols);
            RaceMapDefinition map = boot.Race != null ? boot.Race.Map : null;
            for (int i = 0; i < rows; i++)
            {
                sb.Length = 0;
                float z = n0 + (i + 0.5f) * LandCell;
                for (int j = 0; j < cols; j++)
                {
                    float x = e0 + (j + 0.5f) * LandCell;
                    bool solid = islands.GetWaterDepth(new Vector3(x, 0f, z)) < LandDepth
                              || (map != null && LandmarkBuilder.Solid(map, x, z));
                    sb.Append(solid ? '1' : '0');
                }
                mask.Add(sb.ToString());
            }
            return new JsonObject()
                .Add("east", e0).Add("north", n0).Add("cell", LandCell)
                .Add("cols", cols).Add("rows", rows).Add("depth", LandDepth)
                .Add("mask", mask);
        }

        void HookWorld(GameBootstrap boot, LoadPlan plan)
        {
            _boot = boot;
            _plan = plan;
            _builtSeed = plan.seed;
            _seed = plan.seed;
            _resetDone = false;
            _running = false;
            _boats.Clear();
            _byId.Clear();
            _byBoat.Clear();
            int n = Math.Min(plan.boats.Count, boot.Racers.Count);
            int courseLength = boot.Race != null ? boot.Race.WaypointCount : 0;
            for (int i = 0; i < n; i++)
            {
                var b = new BoatState { id = plan.boats[i].id, request = plan.boats[i], racer = boot.Racers[i] };
                if (b.request.controller == SessionController.External)
                {
                    b.agent = new AgentControlSource();
                    b.agent.action = BoatControls.Neutral;
                    b.racer.Boat.ControlSource = b.agent;
                }
                b.probe = b.racer.Boat.gameObject.AddComponent<BoatProbe>();
                b.probe.BoatId = s => { BoatState o; return s != null && _byBoat.TryGetValue(s, out o) ? o.id : null; };
                b.probe.IsCourseMark = m => m != null && _courseMarks.Contains(m.id);
                b.passed = new double?[courseLength];
                _boats.Add(b);
                _byId[b.id] = b;
                _byBoat[b.racer.Boat] = b;
            }
            _courseMarks.Clear();
            if (boot.Race != null)
            {
                boot.Race.WaypointPassed += OnWaypointPassed;
                _courseMarks.UnionWith(Scenarios.CourseMarkIds(boot.Race.Map));
                // a scenario's buoys in their own colour (visual only)
                foreach (FloatingMark m in boot.Race.Marks)
                {
                    Color c;
                    if (m == null || !plan.tints.TryGetValue(m.id, out c)) continue;
                    foreach (MeshRenderer r in m.GetComponentsInChildren<MeshRenderer>())
                        foreach (Material mat in r.materials) mat.color = c;
                }
            }
            if (_lockstep) SetInterpolation(RigidbodyInterpolation.None);
        }

        void UnhookWorld()
        {
            if (_boot != null && _boot.Race != null) _boot.Race.WaypointPassed -= OnWaypointPassed;
            _boot = null;
            _resetDone = false;
            _running = false;
            _boats.Clear();
            _byId.Clear();
            _byBoat.Clear();
        }

        // Interpolation shifts transforms by the frame timing; lockstep reads them in FixedUpdate, so it is off.
        void SetInterpolation(RigidbodyInterpolation mode)
        {
            var bodies = new List<Rigidbody>();
            foreach (BoatState b in _boats) bodies.Add(b.racer.Boat.Body);
            RaceManager race = _boot.Race;
            if (race != null)
            {
                foreach (FloatingMark m in race.Marks) if (m != null) bodies.Add(m.GetComponent<Rigidbody>());
                foreach (FloatingBarrel m in race.Barrels) if (m != null) bodies.Add(m.GetComponent<Rigidbody>());
                foreach (NpcBoat m in race.NpcBoats) if (m != null) bodies.Add(m.GetComponent<Rigidbody>());
                foreach (Whale m in race.Whales) if (m != null) bodies.Add(m.GetComponent<Rigidbody>());
            }
            foreach (Rigidbody r in bodies) if (r != null) r.interpolation = mode;
        }

        void NeedLoad()
        {
            if (_boot == null || _plan == null) throw new ProtocolError("not_ready", "load a scenario first");
        }

        void NeedReset()
        {
            NeedLoad();
            if (!_resetDone) throw new ProtocolError("not_ready", "reset after load");
        }

        struct Pose { public float east, north, heading; }

        /// <summary>reset.boats: {id: {east, north, heading}}, boats to put there instead of on their
        /// starts (for sampling states without sailing to them). All checked before anything changes.</summary>
        Dictionary<BoatState, Pose> Poses(Dictionary<string, object> req)
        {
            Dictionary<string, object> boats = Req.OptObject(req, "boats");
            if (boats == null) return null;
            var poses = new Dictionary<BoatState, Pose>();
            foreach (var kv in boats)
            {
                BoatState b;
                if (!_byId.TryGetValue(kv.Key, out b)) throw new ProtocolError("unknown_boat", "no boat '" + kv.Key + "' in this session");
                var d = kv.Value as Dictionary<string, object>;
                if (d == null) throw new ProtocolError("bad_request", "boats." + kv.Key + " must be {east, north, heading}");
                string where = "boats." + kv.Key;
                double h = Req.Number(d, "heading", where + ".heading");
                if (h < 0 || h > 360) throw new ProtocolError("bad_request", where + ".heading must be in [0, 360], got " + h.ToString(System.Globalization.CultureInfo.InvariantCulture));
                poses[b] = new Pose { east = (float)Req.Number(d, "east", where + ".east"),
                                      north = (float)Req.Number(d, "north", where + ".north"),
                                      heading = (float)(h % 360.0) };
            }
            return poses;
        }

        void Reset(long id, Dictionary<string, object> req)
        {
            NeedLoad();
            int seed = (int)Req.OptInt(req, "seed", _seed);
            Dictionary<BoatState, Pose> poses = Poses(req);
            if (_plan.randomiseHazards && seed != _builtSeed)
            {
                // the hazard layouts follow the seed: build the world again with the new one
                LoadPlan plan = _plan;
                plan.seed = seed;
                plan.setup.map = plan.buildMap(seed);
                _pendingPoses = poses;
                StartBuild(id, plan, seed);
                return;
            }
            DoReset(seed, poses);
            Send(Observation(id, true));
        }

        /// <summary>Every boat on its start (or where `poses` puts it), the race cleared, SimTime 0,
        /// the weather from the seed.</summary>
        void DoReset(int seed, Dictionary<BoatState, Pose> poses = null)
        {
            _seed = seed;
            EnvironmentManager env = _boot.Environment;
            env.wind.seed = seed;
            env.waves.seed = seed + 1;
            env.ResetSim();
            _boot.ResetBoat();   // boats to their starts (zero velocity, neutral controls), fresh autopilots, race restarted
            if (poses != null)
                foreach (var kv in poses)
                    kv.Key.racer.Boat.ResetState(new Vector3(kv.Value.east, 0f, kv.Value.north), kv.Value.heading);
            RaceManager race = _boot.Race;
            if (race != null)
            {
                foreach (FloatingMark m in race.Marks) if (m != null) m.ResetEpisode();
                foreach (FloatingBarrel m in race.Barrels) if (m != null) m.ResetEpisode();
                foreach (NpcBoat m in race.NpcBoats) if (m != null) m.ResetEpisode();
                foreach (Whale m in race.Whales) if (m != null) m.ResetEpisode();
            }
            foreach (BoatState b in _boats)
            {
                if (b.agent != null) b.agent.action = BoatControls.Neutral;
                b.probe.Clear();
                b.aground = b.capsized = b.ocs = false;
                b.touches = 0;
                b.seenTouches = 0;
                b.contacts.Clear();
                for (int i = 0; i < b.passed.Length; i++) b.passed[i] = null;
            }
            _ticks = 0;
            _uncommittedStep = false;
            _gunFired = false;
            _events.Clear();
            _resetDone = true;
            if (!_lockstep)
            {
                _running = true;
                Time.captureDeltaTime = 0f;
                Time.maximumDeltaTime = Mathf.Max(1f / 3f, 0.1f * _realtimeFactor);
                Time.timeScale = _realtimeFactor;
                _nextPush = Time.unscaledTime;
            }
        }

        // ------------------------------------------------------------------ act / step

        void Act(long id, Dictionary<string, object> req)
        {
            NeedReset();
            Dictionary<string, object> boats = Req.Object(req, "boats", "boats");
            ApplyActions(boats);
            Send(new JsonObject().Add("type", "ok").Add("re", id));
        }

        /// <summary>Checks every action first (none applies if one is wrong), then applies them all.</summary>
        void ApplyActions(Dictionary<string, object> boats)
        {
            var parsed = new List<KeyValuePair<BoatState, double?[]>>();
            foreach (var kv in boats)
            {
                BoatState b;
                if (!_byId.TryGetValue(kv.Key, out b)) throw new ProtocolError("unknown_boat", "no boat '" + kv.Key + "' in this session");
                if (b.agent == null)
                    throw new ProtocolError("bad_request", "boat '" + kv.Key + "' is sailed by its " + b.request.ControllerName + " controller; actions are for external boats");
                var a = kv.Value as Dictionary<string, object>;
                if (a == null) throw new ProtocolError("bad_request", "boats." + kv.Key + " must be {rudder, sail}");
                double? rudder = null, sail = null;
                if (Req.Has(a, "rudder"))
                {
                    rudder = Req.Number(a, "rudder", "boats." + kv.Key + ".rudder");
                    if (rudder < -45 || rudder > 45)
                        throw new ProtocolError("bad_request", "boats." + kv.Key + ".rudder " + rudder.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) + " is outside [-45, 45] deg");
                }
                if (Req.Has(a, "sail"))
                {
                    sail = Req.Number(a, "sail", "boats." + kv.Key + ".sail");
                    if (sail < 0 || sail > 90)
                        throw new ProtocolError("bad_request", "boats." + kv.Key + ".sail " + sail.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) + " is outside [0, 90] deg");
                }
                parsed.Add(new KeyValuePair<BoatState, double?[]>(b, new[] { rudder, sail }));
            }
            foreach (var kv in parsed)
            {
                BoatState b = kv.Key;
                Sailboat s = b.racer.Boat;
                BoatControls c = b.agent.action;
                // the boat saturates at its own limits (35 deg rudder, boom 5-85 deg)
                if (kv.Value[0].HasValue) c.rudder = Mathf.Clamp((float)kv.Value[0].Value / Mathf.Max(1e-3f, s.maxRudderAngle), -1f, 1f);
                if (kv.Value[1].HasValue)
                    c.sheet = Mathf.Clamp01(((float)kv.Value[1].Value - s.minBoomAngle) / Mathf.Max(1e-3f, s.maxBoomAngle - s.minBoomAngle));
                b.agent.action = c;
            }
        }

        void Step(long id, Dictionary<string, object> req)
        {
            double seconds = Req.Number(req, "seconds", "seconds");
            if (seconds <= 0) throw new ProtocolError("bad_request", "seconds must be > 0");
            Dictionary<string, object> boats = Req.Has(req, "boats") ? Req.Object(req, "boats", "boats") : null;
            if (!_lockstep) throw new ProtocolError("wrong_mode", "step is for lockstep sessions; this one runs in real time");
            NeedReset();
            double n = Math.Round(seconds * _ticksPerSecond, MidpointRounding.AwayFromZero);
            if (n > 1e7) throw new ProtocolError("bad_request", "seconds too large (at most " + (1e7 / _ticksPerSecond) + " per step)");
            if (boats != null) ApplyActions(boats);
            _stepTarget = _ticks + Math.Max(1, (long)n);
            _busy = Busy.Stepping;
            _busyId = id;
            ContinueStep();
        }

        void ContinueStep()
        {
            long left = _stepTarget - _ticks;
            if (left <= 0)
            {
                Freeze();
                _busy = Busy.None;
                Send(Observation(_busyId, true));
                return;
            }
            int k = (int)Math.Min(left, MaxTicksPerFrame);
            float dt = Time.fixedDeltaTime;
            Time.maximumDeltaTime = Mathf.Max(1f / 3f, (k + 1) * dt);
            Time.captureDeltaTime = k * dt;
            Time.timeScale = 1f;
        }

        void Freeze()
        {
            if (!_lockstep && _running) return;
            Time.timeScale = 0f;
            Time.captureDeltaTime = 0f;
        }

        // ------------------------------------------------------------------ ticks and events

        /// <summary>First thing in every physics tick.</summary>
        public void OnTickStart()
        {
            if (_boot == null || !_resetDone) return;
            if (_lockstep && _busy != Busy.Stepping) return;
            _ticks++;
        }

        /// <summary>Last script in every physics tick: contacts of the previous physics step, race state of this tick.</summary>
        public void OnTickEnd()
        {
            if (_boot == null || !_resetDone) return;
            if (_lockstep && _busy != Busy.Stepping) return;
            if (_uncommittedStep) CommitContacts(_ticks - 1);
            _uncommittedStep = true;

            RaceManager race = _boot.Race;
            bool hasCourse = race != null && race.WaypointCount > 0;
            double t = Seconds(_ticks);
            if (hasCourse && !_gunFired && race.GunFired)
            {
                _gunFired = true;
                Emit(Event(t, "gun", null));
            }
            foreach (BoatState b in _boats)
            {
                RaceEntrant e = b.racer.Entrant;
                if (e != null && hasCourse)
                {
                    if (e.Ocs != b.ocs)
                    {
                        b.ocs = e.Ocs;
                        Emit(Event(t, b.ocs ? "ocs" : "ocs_cleared", b.id).Add("element", 0));
                    }
                    if (e.MarkTouches > b.seenTouches)
                    {
                        b.seenTouches = e.MarkTouches;
                        if (e.lastTouchId != null && _courseMarks.Contains(e.lastTouchId))
                        {
                            b.touches++;
                            Emit(Event(t, "mark_touched", b.id).Add("mark", e.lastTouchId));
                        }
                    }
                }
                bool cap = b.racer.Boat.IsCapsized;
                if (cap != b.capsized)
                {
                    b.capsized = cap;
                    Emit(Event(t, cap ? "capsized" : "righted", b.id));
                }
            }
        }

        // Contacts the physics step after tick 'tick' reported (BoatProbe), as state and as events.
        void CommitContacts(long tick)
        {
            double t = Seconds(tick);
            foreach (BoatState b in _boats)
            {
                BoatProbe p = b.probe;
                if (p.pendingAground != b.aground)
                {
                    b.aground = p.pendingAground;
                    Emit(Event(t, b.aground ? "aground" : "afloat", b.id));
                }
                foreach (string other in p.pending)
                    if (!b.contacts.Contains(other)) Emit(Event(t, "collision", b.id).Add("other", other));
                b.contacts.Clear();
                b.contacts.UnionWith(p.pending);
                p.Clear();
            }
        }

        void OnWaypointPassed(RaceEntrant e, int i)
        {
            if (_boot == null || !_resetDone) return;
            BoatState b;
            if (e == null || e.Boat == null || !_byBoat.TryGetValue(e.Boat, out b)) return;
            double t = Seconds(_ticks);
            if (i >= 0 && i < b.passed.Length) b.passed[i] = Math.Round(t - StartTime, 6);
            string kind;
            switch (_boot.Race.GetWaypoint(i).kind)
            {
                case WaypointKind.StartLine: kind = "started"; break;
                case WaypointKind.Gate: kind = "gate"; break;
                case WaypointKind.FinishLine: kind = "finished"; break;
                default: kind = "rounded"; break;
            }
            Emit(Event(t, kind, b.id).Add("element", i));
        }

        void OnWhaleThrew(Whale w, Sailboat boat)
        {
            BoatState b;
            if (_boot == null || !_resetDone || boat == null || !_byBoat.TryGetValue(boat, out b)) return;
            b.probe.pending.Add("whale");   // a hit for this physics step, like a contact
        }

        // lockstep: an entry of observe.events; real time: an event message (the same with its type)
        JsonObject Event(double t, string kind, string boat)
        {
            var o = new JsonObject();
            if (!_lockstep) o.Add("type", "event");
            return o.Add("time", t).Add("kind", kind).Add("boat", boat);
        }

        void Emit(JsonObject ev)
        {
            if (_lockstep) _events.Add(ev);
            else Send(ev);
        }

        double Seconds(long ticks) { return ticks / _ticksPerSecond; }

        double StartTime { get { return _plan != null && _plan.startTime.HasValue ? _plan.startTime.Value : 0.0; } }

        // ------------------------------------------------------------------ observe

        JsonObject Observation(long? re, bool takeEvents)
        {
            if (_uncommittedStep)
            {
                CommitContacts(_ticks);
                _uncommittedStep = false;
            }
            double time = Seconds(_ticks);
            bool hasCourse = _boot.Race != null && _boot.Race.WaypointCount > 0;
            WindSettings w = _boot.Environment.wind;
            var o = new JsonObject().Add("type", "observe");
            if (re.HasValue) o.Add("re", re.Value);
            o.Add("time", time)
             .Add("race_clock", hasCourse ? (object)Math.Round(time - StartTime, 6) : null)
             .Add("wind", new JsonObject().Add("direction", Mathf.Repeat(w.directionDeg, 360f)).Add("speed", w.speed));
            var boats = new JsonObject();
            foreach (BoatState b in _boats) boats.Add(b.id, BoatJson(b, hasCourse));
            o.Add("boats", boats);
            var events = new List<object>();
            if (_lockstep && takeEvents)
            {
                events.AddRange(_events.ToArray());
                _events.Clear();
            }
            o.Add("events", events);
            return o;
        }

        /// <summary>The surface current at the boat (rivers, whirlpools), m/s east and north; zero for a boat they leave alone.</summary>
        static JsonObject CurrentJson(Vector3 p, Sailboat s)
        {
            EnvironmentManager env = EnvironmentManager.Instance;
            Vector3 c = env != null && !s.ignoreSurfaceCurrents ? env.GetSurfaceCurrent(p) : Vector3.zero;
            return new JsonObject().Add("east", c.x).Add("north", c.z);
        }

        JsonObject BoatJson(BoatState b, bool hasCourse)
        {
            Sailboat s = b.racer.Boat;
            Rigidbody rb = s.Body;
            Vector3 p = rb.position;
            Vector3 v = rb.linearVelocity;
            Vector3 tw = s.TrueWind;
            float twFrom = Mathf.Repeat(Mathf.Atan2(-tw.x, -tw.z) * Mathf.Rad2Deg, 360f);
            float awa = s.ApparentWindAngleDeg;
            if (awa <= -180f) awa = 180f;
            IslandManager islands = _boot.Islands;
            var o = new JsonObject()
                .Add("east", p.x).Add("north", p.z)
                .Add("heading", s.HeadingDeg)
                .Add("speed", new Vector2(v.x, v.z).magnitude)
                .Add("velocity", new JsonObject().Add("east", v.x).Add("north", v.z))
                .Add("yaw_rate", rb.angularVelocity.y * Mathf.Rad2Deg)   // Unity: + about up = clockwise from above
                .Add("heel", s.HeelDeg)
                .Add("rudder", s.RudderAngleDeg)
                .Add("sail", s.BoomLimitDeg)
                .Add("boom", s.BoomAngleDeg)
                .Add("wind", new JsonObject().Add("direction", twFrom).Add("speed", new Vector2(tw.x, tw.z).magnitude))
                .Add("apparent_wind", new JsonObject().Add("angle", awa).Add("speed", s.ApparentWindSpeed))
                .Add("depth", islands != null ? (object)islands.GetWaterDepth(p) : null)
                .Add("current", CurrentJson(p, s))
                .Add("aground", b.aground)
                .Add("collision", b.contacts.Count > 0)
                .Add("capsized", s.IsCapsized);
            RaceEntrant e = b.racer.Entrant;
            if (!hasCourse || e == null) { o.Add("race", null); return o; }
            var passed = new List<object>();
            foreach (double? t in b.passed) passed.Add(t.HasValue ? (object)t.Value : null);
            o.Add("race", new JsonObject()
                .Add("next", e.Finished ? b.passed.Length : e.NextWaypoint)
                .Add("ocs", e.Ocs)
                .Add("finished", e.Finished)
                .Add("passed", passed)
                .Add("mark_touches", b.touches));
            return o;
        }

        // ------------------------------------------------------------------ render

        void Render(long id, Dictionary<string, object> req)
        {
            string boat = Req.String(req, "boat", "boat");
            string camera = Req.String(req, "camera", "camera");
            if (Array.IndexOf(ProtocolCameras.Names, camera) < 0)
                throw new ProtocolError("bad_request", "camera must be onboard, chase or chart");
            long width = Req.Has(req, "width") ? Req.Int(req, "width", "width") : 224;
            long height = Req.Has(req, "height") ? Req.Int(req, "height", "height") : 224;
            if (width <= 0 || height <= 0 || width > MaxImageSide || height > MaxImageSide)
                throw new ProtocolError("bad_request", "width and height must be in 1.." + MaxImageSide);
            string format = Req.Has(req, "format") ? Req.String(req, "format", "format") : "jpeg";
            if (format != "jpeg" && format != "png") throw new ProtocolError("bad_request", "format must be jpeg or png");
            if (!ProtocolCameras.Available) throw new ProtocolError("unsupported", "no cameras: the simulator runs without graphics (-nographics)");
            NeedReset();
            BoatState b;
            if (!_byId.TryGetValue(boat, out b)) throw new ProtocolError("unknown_boat", "no boat '" + boat + "' in this session");
            bool rgb, seg, inst, depth, boxes;
            RenderLayers(req, out rgb, out seg, out inst, out depth, out boxes);
            bool gtWanted = seg || inst || depth || boxes;
            if (gtWanted && !GroundTruth.Available) throw new ProtocolError("unsupported", "ground truth layers cannot be rendered on this graphics device");
            GroundTruth.Frame gt;
            byte[] img = ProtocolCameras.Render(_boot.Env, b.racer.Boat, camera, (int)width, (int)height, format == "png", rgb, gtWanted,
                                                sb => { BoatState st; return _byBoat.TryGetValue(sb, out st) ? st.id : null; }, out gt);
            if (rgb && img == null) throw new ProtocolError("unsupported", "could not render (no camera)");
            if (gtWanted && gt == null) throw new ProtocolError("unsupported", "could not render the ground truth");
            var msg = new JsonObject()
                .Add("type", "render").Add("re", id).Add("time", Seconds(_ticks))
                .Add("boat", boat).Add("camera", camera).Add("width", width).Add("height", height);
            if (rgb) msg.Add("format", format).Add("data", Convert.ToBase64String(img));
            if (gtWanted)
            {
                // images are PNGs, top row first; pixel (x, y) from the top left
                msg.Add("classes", GroundTruth.ClassLegend());
                string segPng = null, instPng = null, depthPng = null;
                System.Threading.Tasks.Parallel.Invoke(      // packing the images is most of the work
                    () => { if (seg) segPng = Convert.ToBase64String(GroundTruth.ClassPng(gt)); },
                    () => { if (inst) instPng = Convert.ToBase64String(GroundTruth.InstancePng(gt)); },
                    () => { if (depth) depthPng = Convert.ToBase64String(GroundTruth.DistancePng(gt, DepthUnit)); });
                if (seg) msg.Add("segmentation", new JsonObject().Add("encoding", "png").Add("bits", 8)
                    .Add("data", segPng));
                if (inst) msg.Add("instance", new JsonObject().Add("encoding", "png").Add("bits", 16)
                    .Add("data", instPng));
                if (depth) msg.Add("depth", new JsonObject().Add("encoding", "png").Add("bits", 16).Add("unit", DepthUnit)
                    .Add("meaning", "distance from the camera along the view ray, m = value * unit; 0 = sky, 65535 = that far or more")
                    .Add("data", depthPng));
                if (inst || boxes) msg.Add("objects", ObjectsJson(GroundTruth.Objects(gt)));
            }
            Send(msg);
        }

        public static readonly string[] Layers = { "rgb", "segmentation", "instance", "depth", "boxes" };
        const float DepthUnit = 0.1f;   // m per depth step: 0.1 m up to 6.5 km

        /// <summary>render.layers: which images come back (default ["rgb"], the camera image alone).</summary>
        static void RenderLayers(Dictionary<string, object> req, out bool rgb, out bool seg, out bool inst, out bool depth, out bool boxes)
        {
            rgb = true; seg = inst = depth = boxes = false;
            if (!Req.Has(req, "layers")) return;
            List<object> layers = Req.OptList(req, "layers");
            if (layers == null || layers.Count == 0) throw new ProtocolError("bad_request", "layers: a non-empty list of " + string.Join(", ", Layers));
            rgb = false;
            foreach (object o in layers)
            {
                string l = o as string;
                if (l == null || Array.IndexOf(Layers, l) < 0)
                    throw new ProtocolError("bad_request", "unknown layer '" + o + "' (known: " + string.Join(", ", Layers) + ")");
                if (l == "rgb") rgb = true;
                else if (l == "segmentation") seg = true;
                else if (l == "instance") inst = true;
                else if (l == "depth") depth = true;
                else boxes = true;
            }
        }

        static List<object> ObjectsJson(List<Dictionary<string, object>> objects)
        {
            var list = new List<object>(objects.Count);
            foreach (Dictionary<string, object> d in objects)
            {
                var o = new JsonObject();
                foreach (KeyValuePair<string, object> kv in d) o.Add(kv.Key, kv.Value);
                list.Add(o);
            }
            return list;
        }

        // ------------------------------------------------------------------ output

        void Send(JsonObject msg)
        {
            _host.Send(_conn, msg.ToString());
        }

        void SendError(long? re, string code, string message)
        {
            var o = new JsonObject().Add("type", "error");
            if (re.HasValue) o.Add("re", re.Value);
            o.Add("code", code).Add("message", message);
            Send(o);
        }
    }
}
