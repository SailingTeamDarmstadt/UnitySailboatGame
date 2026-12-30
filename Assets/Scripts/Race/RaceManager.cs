using System;
using System.Collections.Generic;
using UnityEngine;

namespace SailSim
{
    /// <summary>One boat's progress through the course.</summary>
    public class RaceEntrant
    {
        public Sailboat Boat { get; internal set; }
        public string Name { get; internal set; }
        public int Index { get; internal set; }

        /// <summary>Index into the course of the waypoint the boat must pass next (0 = start line).</summary>
        public int NextWaypoint { get; internal set; }
        public bool Started { get { return NextWaypoint > 0; } }
        public bool Finished { get; internal set; }
        /// <summary>On the course side of the start line at the gun: must return below the line and start again.</summary>
        public bool Ocs { get; internal set; }
        /// <summary>Race clock (s after the gun) when each waypoint was passed; NaN if not yet.</summary>
        public float[] PassTimes { get; internal set; }
        public float FinishTime { get { return Finished ? PassTimes[PassTimes.Length - 1] : float.NaN; } }
        public int MarkTouches { get; internal set; }
        /// <summary>HUD colour (minimap arrow, name tag). Set by whoever registers the boat.</summary>
        public Color Color { get; set; }

        internal Vector2 lastPos;
        internal bool hasLast;
        internal bool gunChecked;
        internal float lastTouchTime = -999f;
        internal string lastTouchId;
    }

    /// <summary>
    /// Runs a race on a <see cref="RaceMapDefinition"/>: builds the marks, keeps the race clock
    /// (countdown to the gun, then elapsed time) and tracks every registered boat through the
    /// course. Works for any number of boats; register each with <see cref="Register"/>.
    /// Uses EnvironmentManager.SimTime only, so it is deterministic.
    /// </summary>
    [DefaultExecutionOrder(50)]
    public class RaceManager : MonoBehaviour
    {
        public static RaceManager Instance { get; private set; }

        /// <summary>How far from a mark a crossing of its rounding ray still counts (m).</summary>
        public float roundingRadius = 250f;
        public bool logEvents = true;

        public RaceMapDefinition Map { get; private set; }
        public float CountdownSeconds { get; set; }
        public float RestartSimTime { get; private set; }

        /// <summary>(entrant, waypoint index) after a boat passes a waypoint.</summary>
        public event Action<RaceEntrant, int> WaypointPassed;
        public event Action<RaceEntrant> EntrantFinished;

        readonly List<RaceEntrant> _entrants = new List<RaceEntrant>();
        readonly Dictionary<string, FloatingMark> _marks = new Dictionary<string, FloatingMark>();
        readonly List<FloatingMark> _markList = new List<FloatingMark>();
        readonly List<FloatingBarrel> _barrels = new List<FloatingBarrel>();
        readonly List<BoostPickup> _pickups = new List<BoostPickup>();
        readonly List<Vector3> _rocks = new List<Vector3>();
        readonly List<Whale> _whales = new List<Whale>();
        readonly List<Whirlpool> _whirlpools = new List<Whirlpool>();
        readonly List<WindPatchMarker> _windPatches = new List<WindPatchMarker>();
        readonly HashSet<Sailboat> _hazardImmune = new HashSet<Sailboat>();
        readonly List<NpcBoat> _npcBoats = new List<NpcBoat>();
        Transform _hazardRoot;

        // per-waypoint geometry
        Vector2[] _wpPoint;    // mark position or line midpoint
        Vector2[] _lineA, _lineB;
        Vector2[] _forward;    // lines: crossing direction (unit normal); marks: unused
        Vector2[] _ray;        // marks: unit direction of the rounding ray (outside of the turn)

        public IList<RaceEntrant> Entrants { get { return _entrants.AsReadOnly(); } }
        public IList<FloatingMark> Marks { get { return _markList.AsReadOnly(); } }
        public IList<FloatingBarrel> Barrels { get { return _barrels.AsReadOnly(); } }
        public IList<BoostPickup> BoostPickups { get { return _pickups.AsReadOnly(); } }
        /// <summary>Rock spires: (x, z, waterline radius).</summary>
        public IList<Vector3> Rocks { get { return _rocks.AsReadOnly(); } }
        public IList<Whale> Whales { get { return _whales.AsReadOnly(); } }
        public IList<Whirlpool> Whirlpools { get { return _whirlpools.AsReadOnly(); } }
        public IList<WindPatchMarker> WindPatches { get { return _windPatches.AsReadOnly(); } }

        /// <summary>True for boats that sail through hazards (see <see cref="IgnoreHazards"/>): whales and whirlpools leave them alone.</summary>
        public bool IsHazardImmune(Sailboat boat) { return boat != null && _hazardImmune.Contains(boat); }
        public IList<NpcBoat> NpcBoats { get { return _npcBoats.AsReadOnly(); } }
        public int WaypointCount { get { return Map != null ? Map.course.Length : 0; } }

        public float SimTime
        {
            get { return EnvironmentManager.Instance != null ? EnvironmentManager.Instance.SimTime : 0f; }
        }

        public float GunSimTime { get { return RestartSimTime + CountdownSeconds; } }

        /// <summary>Seconds since the starting signal (negative during the countdown).</summary>
        public float RaceClock { get { return SimTime - GunSimTime; } }

        public bool GunFired { get { return RaceClock >= 0f; } }

        void Awake()
        {
            Instance = this;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        // ------------------------------------------------------------------ setup

        public void Build(RaceMapDefinition map)
        {
            Map = map;
            CountdownSeconds = map.countdownSeconds;

            foreach (var m in _markList)
                if (m != null) Destroy(m.gameObject);
            _marks.Clear();
            _markList.Clear();
            for (int i = 0; i < map.marks.Length; i++)
            {
                FloatingMark fm = MarkBuilder.Create(map.marks[i], transform);
                _marks[fm.id] = fm;
                _markList.Add(fm);
            }

            if (_hazardRoot != null) Destroy(_hazardRoot.gameObject);
            _barrels.Clear();
            _pickups.Clear();
            _rocks.Clear();
            _npcBoats.Clear();
            _hazardRoot = new GameObject("Hazards").transform;
            _hazardRoot.SetParent(transform, false);
            HazardBuilder.Build(map, _hazardRoot, _barrels, _pickups, _npcBoats, _rocks);
            LandmarkBuilder.Build(map, _hazardRoot);
            _whales.Clear();
            _whirlpools.Clear();
            _windPatches.Clear();
            if (map.whales != null)
                foreach (WhaleSpec w in map.whales) _whales.Add(Whale.Create(w, _hazardRoot));
            if (map.whirlpools != null)
                foreach (WhirlpoolSpec w in map.whirlpools) _whirlpools.Add(Whirlpool.Create(w, _hazardRoot));
            EnvironmentManager env = EnvironmentManager.Instance;
            if (env != null) env.ClearWindPatches();
            if (map.windPatches != null)
                foreach (WindPatchSpec w in map.windPatches)
                {
                    _windPatches.Add(WindPatchMarker.Create(w, _hazardRoot));
                    if (env != null) env.AddWindPatch(w.center, w.radius, w.factor);
                }

            int n = map.course.Length;
            _wpPoint = new Vector2[n];
            _lineA = new Vector2[n];
            _lineB = new Vector2[n];
            _forward = new Vector2[n];
            _ray = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                CourseWaypoint wp = map.course[i];
                _lineA[i] = MarkPos(wp.markA);
                _lineB[i] = wp.IsLine ? MarkPos(wp.markB) : _lineA[i];
                _wpPoint[i] = 0.5f * (_lineA[i] + _lineB[i]);
            }
            for (int i = 0; i < n; i++)
            {
                CourseWaypoint wp = map.course[i];
                Vector2 prev = i > 0 ? _wpPoint[i - 1] : _wpPoint[i] - Vector2.up;
                Vector2 next = i < n - 1 ? _wpPoint[i + 1] : _wpPoint[i] + Vector2.up;
                if (wp.IsLine)
                {
                    Vector2 dir = wp.kind == WaypointKind.StartLine ? next - _wpPoint[i] : _wpPoint[i] - prev;
                    Vector2 ab = _lineB[i] - _lineA[i];
                    Vector2 nrm = new Vector2(-ab.y, ab.x).normalized;
                    if (Vector2.Dot(nrm, dir) < 0f) nrm = -nrm;
                    _forward[i] = nrm;
                }
                else
                {
                    Vector2 a = (_wpPoint[i] - prev).normalized;    // incoming
                    Vector2 b = (next - _wpPoint[i]).normalized;    // outgoing
                    Vector2 d = a - b;                               // points to the outside of the turn
                    if (d.sqrMagnitude < 0.01f)
                    {
                        // straight through: the ray points to the side the boat passes on
                        d = wp.kind == WaypointKind.RoundPort ? RightOf(a) : -RightOf(a);
                    }
                    _ray[i] = d.normalized;
                }
            }
            Restart();
        }

        public RaceEntrant Register(Sailboat boat, string name)
        {
            var e = new RaceEntrant();
            e.Boat = boat;
            e.Name = name;
            e.Index = _entrants.Count;
            e.Color = Color.white;
            ResetEntrant(e);
            _entrants.Add(e);
            return e;
        }

        /// <summary>Let this boat sail through barrels, motorboats and rock spires, untouched by whales and
        /// whirlpools (the bot, test autopilots). Gusts and calms still apply: they are wind.</summary>
        public void IgnoreHazards(Sailboat boat)
        {
            if (boat == null || _hazardRoot == null) return;
            _hazardImmune.Add(boat);
            boat.ignoreSurfaceCurrents = true;
            Collider[] mine = boat.GetComponentsInChildren<Collider>();
            foreach (Collider h in _hazardRoot.GetComponentsInChildren<Collider>())
                foreach (Collider c in mine)
                    Physics.IgnoreCollision(c, h, true);
        }

        public RaceEntrant FindEntrant(Sailboat boat)
        {
            for (int i = 0; i < _entrants.Count; i++)
                if (_entrants[i].Boat == boat) return _entrants[i];
            return null;
        }

        /// <summary>Restart the countdown now and clear everyone's progress (boats are not moved).</summary>
        public void Restart()
        {
            RestartSimTime = SimTime;
            for (int i = 0; i < _entrants.Count; i++) ResetEntrant(_entrants[i]);
            for (int i = 0; i < _barrels.Count; i++) if (_barrels[i] != null) _barrels[i].ResetDrift();
            for (int i = 0; i < _pickups.Count; i++) if (_pickups[i] != null) _pickups[i].Respawn();
            if (logEvents && Map != null)
                Debug.Log("RACE restart: " + Map.name + ", gun in " + CountdownSeconds.ToString("F0") + " s");
        }

        void ResetEntrant(RaceEntrant e)
        {
            e.NextWaypoint = 0;
            e.Finished = false;
            e.Ocs = false;
            e.MarkTouches = 0;
            e.hasLast = false;
            e.gunChecked = false;
            e.lastTouchTime = -999f;
            e.lastTouchId = null;
            BoatBoost boost = e.Boat != null ? e.Boat.GetComponent<BoatBoost>() : null;
            if (boost != null) boost.Clear();
            e.PassTimes = new float[WaypointCount];
            for (int i = 0; i < e.PassTimes.Length; i++) e.PassTimes[i] = float.NaN;
        }

        // ------------------------------------------------------------------ queries

        public Vector2 MarkPos(string id)
        {
            FloatingMark m;
            if (id != null && _marks.TryGetValue(id, out m)) return m.anchor;
            MarkSpec s = Map != null ? Map.FindMark(id) : null;
            return s != null ? s.Position : Vector2.zero;
        }

        public FloatingMark GetMark(string id)
        {
            FloatingMark m;
            return id != null && _marks.TryGetValue(id, out m) ? m : null;
        }

        public CourseWaypoint GetWaypoint(int i)
        {
            return Map.course[Mathf.Clamp(i, 0, Map.course.Length - 1)];
        }

        /// <summary>Mark position, or midpoint of a line / gate (x, z).</summary>
        public Vector2 WaypointPoint(int i)
        {
            return _wpPoint[Mathf.Clamp(i, 0, _wpPoint.Length - 1)];
        }

        public Vector3 WaypointWorld(int i)
        {
            Vector2 p = WaypointPoint(i);
            return new Vector3(p.x, 0f, p.y);
        }

        public void GetLine(int i, out Vector2 a, out Vector2 b)
        {
            i = Mathf.Clamp(i, 0, _wpPoint.Length - 1);
            a = _lineA[i];
            b = _lineB[i];
        }

        /// <summary>Lines and gates: unit direction boats must cross in.</summary>
        public Vector2 LineForward(int i)
        {
            return _forward[Mathf.Clamp(i, 0, _forward.Length - 1)];
        }

        /// <summary>Unit directions of the legs into and out of waypoint i (between waypoint positions).</summary>
        public void LegDirections(int i, out Vector2 inDir, out Vector2 outDir)
        {
            int n = _wpPoint.Length;
            i = Mathf.Clamp(i, 0, n - 1);
            Vector2 prev = i > 0 ? _wpPoint[i - 1] : _wpPoint[i] - Vector2.up;
            Vector2 next = i < n - 1 ? _wpPoint[i + 1] : _wpPoint[i] + Vector2.up;
            inDir = (_wpPoint[i] - prev).normalized;
            outDir = (next - _wpPoint[i]).normalized;
        }

        /// <summary>Marks: unit direction from the mark to the outside of the turn.</summary>
        public Vector2 RoundingRay(int i)
        {
            return _ray[Mathf.Clamp(i, 0, _ray.Length - 1)];
        }

        /// <summary>
        /// Entrants in race order: finishers by finish time, then by waypoints passed and
        /// distance to the next waypoint.
        /// </summary>
        public List<RaceEntrant> Standings()
        {
            var list = new List<RaceEntrant>(_entrants);
            list.Sort(CompareProgress);
            return list;
        }

        /// <summary>1-based place of the entrant in <see cref="Standings"/>, 0 if not registered.</summary>
        public int Place(RaceEntrant e)
        {
            if (e == null || !_entrants.Contains(e)) return 0;
            int place = 1;
            for (int i = 0; i < _entrants.Count; i++)
                if (_entrants[i] != e && CompareProgress(_entrants[i], e) < 0) place++;
            return place;
        }

        int CompareProgress(RaceEntrant a, RaceEntrant b)
        {
            if (a.Finished != b.Finished) return a.Finished ? -1 : 1;
            if (a.Finished) return a.FinishTime.CompareTo(b.FinishTime);
            if (a.NextWaypoint != b.NextWaypoint) return b.NextWaypoint.CompareTo(a.NextWaypoint);
            float da = DistanceToNext(a), db = DistanceToNext(b);
            if (da != db) return da.CompareTo(db);
            return a.Index.CompareTo(b.Index);
        }

        /// <summary>Horizontal distance (m) from the entrant's boat to its next waypoint.</summary>
        public float DistanceToNext(RaceEntrant e)
        {
            if (e == null || e.Boat == null || Map == null) return float.MaxValue;
            Vector3 p = e.Boat.transform.position;
            return (WaypointPoint(e.NextWaypoint) - new Vector2(p.x, p.z)).magnitude;
        }

        public static string Ordinal(int n)
        {
            int t = n % 100;
            if (t >= 11 && t <= 13) return n + "th";
            switch (n % 10)
            {
                case 1: return n + "st";
                case 2: return n + "nd";
                case 3: return n + "rd";
            }
            return n + "th";
        }

        /// <summary>Human-readable instruction for the entrant's next waypoint.</summary>
        public string Instruction(RaceEntrant e)
        {
            if (e == null || Map == null) return "";
            if (e.Finished) return "Finished";
            CourseWaypoint wp = GetWaypoint(e.NextWaypoint);
            switch (wp.kind)
            {
                case WaypointKind.StartLine:
                    if (e.Ocs) return "OVER EARLY: return below the start line";
                    return GunFired ? "Cross the start line" : "Start: stay below the line until the gun";
                case WaypointKind.RoundPort: return wp.label + ": leave to port";
                case WaypointKind.RoundStarboard: return wp.label + ": leave to starboard";
                case WaypointKind.Gate: return wp.label + ": sail between the marks";
                case WaypointKind.FinishLine: return "Finish: cross the line";
            }
            return wp.label;
        }

        /// <summary>Bounding box (x, z) of all marks and start slots.</summary>
        public Rect CourseBounds()
        {
            if (Map == null) return new Rect(-300f, -300f, 600f, 600f);
            float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
            if (Map.areaSize > 0f) { Rect a = Map.Area; x0 = a.xMin; z0 = a.yMin; x1 = a.xMax; z1 = a.yMax; }   // a generated map: its area
            for (int i = 0; i < Map.marks.Length; i++)
            {
                x0 = Mathf.Min(x0, Map.marks[i].x); x1 = Mathf.Max(x1, Map.marks[i].x);
                z0 = Mathf.Min(z0, Map.marks[i].z); z1 = Mathf.Max(z1, Map.marks[i].z);
            }
            for (int i = 0; i < Map.startSlots.Length; i++)
            {
                x0 = Mathf.Min(x0, Map.startSlots[i].x); x1 = Mathf.Max(x1, Map.startSlots[i].x);
                z0 = Mathf.Min(z0, Map.startSlots[i].y); z1 = Mathf.Max(z1, Map.startSlots[i].y);
            }
            return Rect.MinMaxRect(x0, z0, x1, z1);
        }

        // ------------------------------------------------------------------ tracking

        void FixedUpdate()
        {
            if (Map == null) return;
            for (int i = 0; i < _entrants.Count; i++) Step(_entrants[i]);
        }

        void Step(RaceEntrant e)
        {
            if (e.Boat == null) return;
            Vector3 wp3 = e.Boat.Body != null ? e.Boat.Body.position : e.Boat.transform.position;
            Vector2 p1 = new Vector2(wp3.x, wp3.z);
            if (!e.hasLast)
            {
                e.lastPos = p1;
                e.hasLast = true;
                return;
            }
            Vector2 p0 = e.lastPos;
            e.lastPos = p1;
            if (e.Finished) return;
            // teleports (resets) never count as crossings
            if ((p1 - p0).sqrMagnitude > 25f) return;

            int i = e.NextWaypoint;
            CourseWaypoint wp = Map.course[i];
            switch (wp.kind)
            {
                case WaypointKind.StartLine:
                {
                    if (!GunFired) break;
                    float side = Vector2.Dot(p1 - _wpPoint[i], _forward[i]);
                    if (!e.gunChecked)
                    {
                        e.gunChecked = true;
                        if (side > 0f)
                        {
                            e.Ocs = true;
                            if (logEvents) Debug.Log("RACE " + e.Name + " over the line early (OCS)");
                        }
                    }
                    if (e.Ocs && side < 0f)
                    {
                        e.Ocs = false;
                        if (logEvents) Debug.Log("RACE " + e.Name + " returned below the line");
                    }
                    if (!e.Ocs && CrossesLine(p0, p1, i)) Pass(e, i);
                    break;
                }
                case WaypointKind.Gate:
                case WaypointKind.FinishLine:
                    if (CrossesLine(p0, p1, i)) Pass(e, i);
                    break;
                case WaypointKind.RoundPort:
                case WaypointKind.RoundStarboard:
                    if (CrossesRay(p0, p1, i, wp.kind == WaypointKind.RoundPort)) Pass(e, i);
                    break;
            }
        }

        void Pass(RaceEntrant e, int i)
        {
            float clock = RaceClock;
            e.PassTimes[i] = clock;
            CourseWaypoint wp = Map.course[i];
            if (logEvents)
                Debug.Log(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "RACE {0} passed {1} at {2}", e.Name, wp.label, FormatClock(clock)));
            if (i == Map.course.Length - 1)
            {
                e.Finished = true;
                if (EntrantFinished != null) EntrantFinished(e);
            }
            else
            {
                e.NextWaypoint = i + 1;
            }
            if (WaypointPassed != null) WaypointPassed(e, i);
        }

        // Segment p0->p1 crosses the line segment of waypoint i, moving in its forward direction.
        bool CrossesLine(Vector2 p0, Vector2 p1, int i)
        {
            Vector2 a = _lineA[i], b = _lineB[i];
            Vector2 f = _forward[i];
            float s0 = Vector2.Dot(p0 - a, f);
            float s1 = Vector2.Dot(p1 - a, f);
            if (!(s0 < 0f && s1 >= 0f)) return false;
            float t = s0 / (s0 - s1);
            Vector2 q = p0 + (p1 - p0) * t;
            Vector2 ab = b - a;
            float u = Vector2.Dot(q - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude);
            return u >= 0f && u <= 1f;
        }

        // Segment p0->p1 crosses the rounding ray of mark i in the rounding direction:
        // counter-clockwise around the mark (seen from above) for port, clockwise for starboard.
        bool CrossesRay(Vector2 p0, Vector2 p1, int i, bool port)
        {
            Vector2 m = _wpPoint[i];
            Vector2 d = _ray[i];
            float c0 = Cross(d, p0 - m);
            float c1 = Cross(d, p1 - m);
            bool ok = port ? (c0 < 0f && c1 >= 0f) : (c0 > 0f && c1 <= 0f);
            if (!ok) return false;
            float t = c0 / (c0 - c1);
            Vector2 q = p0 + (p1 - p0) * t;
            float s = Vector2.Dot(q - m, d);
            return s >= 0f && s <= roundingRadius;
        }

        static float Cross(Vector2 a, Vector2 b) { return a.x * b.y - a.y * b.x; }

        /// <summary>Unit vector 90 degrees to starboard of a heading vector (x, z).</summary>
        public static Vector2 RightOf(Vector2 v) { return new Vector2(v.y, -v.x); }

        public void ReportMarkTouch(Sailboat boat, FloatingMark mark)
        {
            RaceEntrant e = FindEntrant(boat);
            if (e == null) return;
            if (e.lastTouchId == mark.id && SimTime - e.lastTouchTime < 5f) return;
            e.lastTouchId = mark.id;
            e.lastTouchTime = SimTime;
            e.MarkTouches++;
            if (logEvents) Debug.Log("RACE " + e.Name + " touched " + mark.label);
        }

        // ------------------------------------------------------------------ best times (per map, this machine)

        static string BestKey(string mapName) { return "SailSim.Best." + mapName; }

        /// <summary>Best finish time recorded for a map, or NaN.</summary>
        public static float GetBestTime(string mapName)
        {
            return PlayerPrefs.HasKey(BestKey(mapName)) ? PlayerPrefs.GetFloat(BestKey(mapName)) : float.NaN;
        }

        /// <summary>Stores the time if it beats the record; returns true for a new record.</summary>
        public static bool SubmitTime(string mapName, float seconds)
        {
            float best = GetBestTime(mapName);
            if (!float.IsNaN(best) && best <= seconds) return false;
            PlayerPrefs.SetFloat(BestKey(mapName), seconds);
            PlayerPrefs.Save();
            return true;
        }

        public static string FormatClock(float seconds)
        {
            if (float.IsNaN(seconds)) return "--:--";
            bool neg = seconds < 0f;
            float a = Mathf.Round(Mathf.Abs(seconds) * 10f) / 10f;   // round first: 239.97 s is 4:00.0, not 3:60.0
            int m = Mathf.FloorToInt(a / 60f);
            float s = a - m * 60f;
            return (neg ? "-" : "") + m.ToString("0") + ":" + s.ToString("00.0", System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
