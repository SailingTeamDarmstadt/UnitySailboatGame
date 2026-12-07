using UnityEngine;

namespace SailSim
{
    /// <summary>
    /// Race-course autopilot (the vs-bot opponent): sails a <see cref="RaceEntrant"/> round the course
    /// of the <see cref="RaceManager"/> under the same conditions as a player. It beats upwind in a
    /// corridor around the rhumb line (tacking early for shallows), rounds marks on the required side,
    /// follows the map's via-points when the wind is near the design wind, plans routes round static
    /// hazards (<see cref="CourseRouter"/>) and, a few seconds ahead, steers clear of motorboats,
    /// surfacing whales, rocks, barrels, whirlpools and shallows (<see cref="HazardOffset"/>). It eases
    /// to bear away and when overpowered, and works itself off when it runs aground.
    /// Deterministic: it reads only the boat, the wind, the race's hazards and SimTime.
    /// </summary>
    public class CourseAutopilot : IBoatControlSource
    {
        public float upwindAngle = 48f;        // closest true wind angle it sails
        public float downwindAngle = 155f;     // gybes downwind instead of running dead square beyond this
        public float corridorHalfWidth = 110f; // max distance off the rhumb line while tacking (m)
        public float minTackInterval = 18f;    // s
        public float markOffset = 8f;          // how wide it rounds marks (m): the radius of its arc round the mark
        public float depowerHeelDeg = 22f;     // eases the sheet beyond this heel
        public float recoverSeconds = 8f;      // s it sails for deep water after running aground
        /// <summary>Follow the map's autopilot via-points only while the wind is within this of the
        /// map's design wind (they are routes for that wind; otherwise the router picks the way).</summary>
        public float viaWindTolerance = 45f;
        public float rudderGain = 1f / 22f;    // rudder per degree of heading error
        /// <summary>Offset (m) along the start line of the point it waits at and starts through, so
        /// several boats do not aim for the same spot. Sign follows <see cref="RaceManager.RightOf"/> of the crossing direction.</summary>
        public float startLaneOffset;
        /// <summary>Steer clear of other boats closer than this (m) that are ahead or alongside; 0 = off.</summary>
        public float avoidRadius = 16f;
        public float avoidMaxDeg = 40f;

        /// <summary>Steer round rocks, barrels, motorboats, surfacing whales, whirlpools and shallows
        /// (see <see cref="HazardOffset"/>); off for a boat that sails through them.</summary>
        public bool avoidHazards = true;
        public float hazardLookahead = 7f;     // s of straight-line path checked per candidate heading
        public float hazardMaxDeg = 80f;       // furthest it bends away from the course heading
        public float hazardStepDeg = 5f;
        public float hazardReplan = 0.1f;      // s between plans (the chosen bend is kept in between)
        /// <summary>Plan routes round islands, whirlpools, rocks, barrels and marks (<see cref="CourseRouter"/>).</summary>
        public bool useRouter = true;
        public float routeInterval = 1f;       // s between route plans
        public float boostBonus = 0.8f;        // cost units for a path through a power-up (1 unit = 25 deg off course)

        readonly Sailboat _boat;
        readonly RaceEntrant _entrant;
        readonly RaceManager _race;

        int _targetWaypoint = -1;
        int _via;
        int _phase;                 // 0 = approach point, 1 = apex (rounding marks) / through (lines)
        bool _viasOn = true;        // this leg follows the map's via-points (wind near the design wind)
        bool _recross;              // lines: missed it, get back behind it before trying again
        bool _rounding;             // on the arc round a mark (this frame)
        bool _luffForStart;
        bool _startTargetSet;       // after the gun: the start crossing is planned once (_startTarget)
        Vector2 _startTarget;         // early for the start: sail eased out to lose speed
        Vector2 _legOrigin;
        Vector2 _lastTarget;
        int _tack;                  // +1 = wind on port (heading = wind + angle), -1 = wind on starboard
        float _lastTackTime = -999f;
        float _hazardBend;          // deg, last chosen bend off the course heading
        float _nextPlan = -999f;
        float _nextRoute = -999f;
        float _stuckSince = -1f, _recoverUntil = -999f, _recoverHeading;
        Vector2 _aim, _aimFor;
        readonly System.Collections.Generic.List<Obstacle> _obstacles = new System.Collections.Generic.List<Obstacle>();

        const float PlanDt = 0.5f;
        const float RoundingLead = 40f;        // deg ahead round the mark the rounding arc is steered for

        struct Obstacle
        {
            public Vector2 p, v;    // position now (x, z) and velocity (m/s)
            public float r;         // m, the boat's centre must stay this far away
            public float weight;
            public Vector2[] path;  // positions at each plan step (moving along a known route), else p + v t
            public float from, to;  // s from now it is there (whales: only while up)
            public int group;       // >= 0: a motorboat, costed once per path (see _groupCost), else per moment inside
        }

        // Motorboats cost what running into one costs - one bump - not more the longer a path overlaps
        // where it will be: a long overlap (running beside its lane) would otherwise make a long detour
        // look cheaper than a short bump.
        readonly System.Collections.Generic.List<float> _groupCost = new System.Collections.Generic.List<float>();
        float[] _groupSev = new float[0];
        readonly System.Collections.Generic.Dictionary<NpcBoat, Vector2[]> _npcPaths = new System.Collections.Generic.Dictionary<NpcBoat, Vector2[]>();
        const float NpcHitCost = 3.5f;         // cost units (1 = 25 deg off course for one plan)

        public float DesiredHeading { get; private set; }
        /// <summary>Deg the hazard planner currently bends the course heading by.</summary>
        public float HazardBend { get { return _hazardBend; } }
        public Vector2 CurrentTarget { get; private set; }
        /// <summary>Where it steers for: the target, or a point on the route round static hazards to it.</summary>
        public Vector2 CurrentAim { get; private set; }

        public CourseAutopilot(Sailboat boat, RaceEntrant entrant, RaceManager race)
        {
            _boat = boat;
            _entrant = entrant;
            _race = race;
        }

        public BoatControls GetControls()
        {
            if (_boat == null || _race == null || _entrant == null || _race.Map == null)
                return BoatControls.Neutral;

            Vector3 p3 = _boat.transform.position;
            Vector2 pos = new Vector2(p3.x, p3.z);
            float now = _race.SimTime;

            if (_entrant.Finished)
            {
                // ease off and coast
                return new BoatControls { rudder = 0f, sheet = 1f };
            }

            // aground and stopped: sail for the deepest water nearby before anything else
            if (Recovering(pos, now))
            {
                float rh = _recoverHeading;
                float rErr = Mathf.DeltaAngle(_boat.HeadingDeg, rh);
                float rRudder = Mathf.Clamp(rErr * rudderGain, -1f, 1f);
                if (_boat.SpeedMps < -0.3f) rRudder = -rRudder;
                DesiredHeading = Mathf.Repeat(rh, 360f);
                return new BoatControls { rudder = rRudder, sheet = SheetFor(Mathf.Abs(Mathf.DeltaAngle(WindFrom(), _boat.HeadingDeg))) };
            }

            _luffForStart = false;
            _rounding = false;
            Vector2 target = Target(pos);
            if ((target - _lastTarget).sqrMagnitude > 1f)
            {
                _legOrigin = pos;
                _lastTarget = target;
            }
            CurrentTarget = target;

            float windFrom = WindFrom();
            Vector2 toT = target - pos;
            Vector2 aim = Aim(pos, target, windFrom, now);
            CurrentAim = aim;
            float bearing = Mathf.Atan2(aim.x - pos.x, aim.y - pos.y) * Mathf.Rad2Deg;
            float rel = Mathf.DeltaAngle(windFrom, bearing);   // + = target to the right of the wind

            float heading;
            if (Mathf.Abs(rel) >= upwindAngle && Mathf.Abs(rel) <= downwindAngle)
            {
                heading = bearing;
                _tack = rel >= 0f ? 1 : -1;
            }
            else
            {
                bool upwind = Mathf.Abs(rel) < upwindAngle;
                float angle = upwind ? upwindAngle : downwindAngle;
                if (_tack == 0) _tack = rel >= 0f ? 1 : -1;

                // stay within a corridor around the line from the leg origin to the target
                Vector2 legDir = (target - _legOrigin).sqrMagnitude > 1f ? (target - _legOrigin).normalized : toT.normalized;
                float off = Cross(legDir, pos - _legOrigin);   // + = left of the rhumb line
                float dist = toT.magnitude;
                // beating to a line, keep the tacks narrow enough to cross it between its ends
                float minCorridor = _race.GetWaypoint(_entrant.NextWaypoint).IsLine ? 10f : 25f;
                float corridor = Mathf.Clamp(dist * 0.4f, minCorridor, corridorHalfWidth);
                float h = windFrom + _tack * angle;
                Vector2 hv = new Vector2(Mathf.Sin(h * Mathf.Deg2Rad), Mathf.Cos(h * Mathf.Deg2Rad));
                float drift = Cross(legDir, hv);                // + = this tack moves us left
                if (Mathf.Abs(off) > corridor && drift * off > 0f && now - _lastTackTime > minTackInterval)
                {
                    _tack = -_tack;
                    _lastTackTime = now;
                    h = windFrom + _tack * angle;
                }
                else if (now - _lastTackTime > 4f && BlockedAhead(pos, h) && !BlockedAhead(pos, windFrom - _tack * angle))
                {
                    // shallows, an island or a whirlpool ahead on this tack and clear water on the other
                    _tack = -_tack;
                    _lastTackTime = now;
                    h = windFrom + _tack * angle;
                }
                heading = h;
            }
            heading += HazardOffset(pos, heading, windFrom, now);
            heading += AvoidanceOffset(pos);
            DesiredHeading = Mathf.Repeat(heading, 360f);

            float err = Mathf.DeltaAngle(_boat.HeadingDeg, heading);
            float rudder = Mathf.Clamp(err * rudderGain, -1f, 1f);
            // going astern (in irons, knocked back) the water hits the rudder from behind: it turns the other way
            if (_boat.SpeedMps < -0.3f) rudder = -rudder;

            float twa = Mathf.Abs(Mathf.DeltaAngle(windFrom, _boat.HeadingDeg));
            // bearing away with way on, ease for the new heading first (a sail sheeted in hard holds the
            // bow up); heading up, trim as the boat comes round. Nearly stopped (knocked down, stopped by a
            // whale), trim for where it points: a luffing sail gives no drive and the rudder no grip.
            float twaWanted = Mathf.Abs(Mathf.DeltaAngle(windFrom, heading));
            float sheet = SheetFor(_boat.SpeedMps > 0.8f ? Mathf.Max(twa, twaWanted) : twa);
            // gybing (stern through the wind): sheet in part way so the boom does not slam across and broach the boat
            float relNow = Mathf.DeltaAngle(windFrom, _boat.HeadingDeg), relWanted = Mathf.DeltaAngle(windFrom, heading);
            if (twa > 140f && twaWanted > 110f && relNow * relWanted < 0f) sheet = Mathf.Min(sheet, 0.45f);
            // nearly head to wind and slow: ease the sheet so the bow falls off
            if (twa < 30f && _boat.SpeedMps < 0.8f) sheet = 0.6f;
            // overpowered (strong wind, gust): ease to spill wind before the boat rounds up into it
            float heel = Mathf.Abs(_boat.HeelDeg);
            if (heel > depowerHeelDeg) sheet = Mathf.Min(1f, sheet + (heel - depowerHeelDeg) / 12f);
            if (_luffForStart) sheet = 1f;
            return new BoatControls { rudder = rudder, sheet = sheet };
        }

        /// <summary>Sheet setting for a true wind angle (deg), matching the smoke-test trim.</summary>
        public static float SheetFor(float twa)
        {
            if (twa <= 50f) return 0.12f;
            if (twa <= 90f) return Mathf.Lerp(0.12f, 0.45f, (twa - 50f) / 40f);
            if (twa <= 135f) return Mathf.Lerp(0.45f, 0.8f, (twa - 90f) / 45f);
            return Mathf.Lerp(0.8f, 1f, (twa - 135f) / 45f);
        }

        Vector2 Target(Vector2 pos)
        {
            int i = _entrant.NextWaypoint;
            if (i != _targetWaypoint)
            {
                _targetWaypoint = i;
                _via = 0;
                _phase = 0;
                _recross = false;
                _startTargetSet = false;
                // decided once per leg: the wind swings, and switching routes half way is worse than either
                _viasOn = ViasFit();
            }
            CourseWaypoint wp = _race.GetWaypoint(i);

            if (wp.kind == WaypointKind.StartLine)
            {
                Vector2 fwd = _race.LineForward(i);
                Vector2 mid = _race.WaypointPoint(i) + RaceManager.RightOf(fwd) * startLaneOffset;
                float side = Vector2.Dot(pos - mid, fwd);
                // over early: back below the line; long before the gun: wait well below it
                if (_entrant.Ocs || (!_race.GunFired && _race.RaceClock < -25f))
                    return mid - fwd * 60f;
                // past the line without the start counting (crossed outside an end, pushed over): back behind it
                if (side > 3f) { _startTargetSet = false; return mid - fwd * 30f; }
                // after the gun the crossing is planned once and kept: a target that moves with the boat
                // would reset the tacking corridor every frame (beating to an upwind start it never tacked)
                if (_race.GunFired && _startTargetSet) return _startTarget;
                if (!_race.GunFired)
                {
                    // the last 25 s: sail for the line and time it, easing the sail out to lose speed
                    // whenever it would get there before the gun; right at the line, run along it
                    Vector3 v3 = _boat.Body != null ? _boat.Body.linearVelocity : Vector3.zero;
                    float toLine = Mathf.Max(0.5f, Vector2.Dot(new Vector2(v3.x, v3.z), fwd));
                    float toGun = -_race.RaceClock;
                    _luffForStart = -side / toLine < toGun - 0.5f;
                    if (side > -4f && toGun > 1f)
                    {
                        _luffForStart = true;
                        Vector2 lineDir = RaceManager.RightOf(fwd);
                        Vector2 hdg = new Vector2(Mathf.Sin(_boat.HeadingDeg * Mathf.Deg2Rad), Mathf.Cos(_boat.HeadingDeg * Mathf.Deg2Rad));
                        if (Vector2.Dot(lineDir, hdg) < 0f) lineDir = -lineDir;
                        return pos + lineDir * 30f - fwd * 6f;
                    }
                }
                // to the first mark through the line (kept 10 m inside its ends)
                Vector2 a, b;
                _race.GetLine(i, out a, out b);
                // for the first leg's route: its first via-point when it has one and the wind is right
                Vector2 goal = _race.WaypointPoint(i + 1);
                Vector2[] firstVias = _race.GetWaypoint(i + 1).autopilotVia;
                if (firstVias != null && firstVias.Length > 0 && ViasFit()) goal = firstVias[0];
                float s0 = Vector2.Dot(pos - a, fwd), s1 = Vector2.Dot(goal - a, fwd);
                Vector2 cross = s1 - s0 > 1e-3f ? pos + (goal - pos) * (-s0 / (s1 - s0)) : mid;
                Vector2 ab = b - a;
                float len = Mathf.Max(1e-3f, ab.magnitude);
                float along = Mathf.Clamp(Vector2.Dot(cross - a, ab / len), Mathf.Min(10f, len * 0.5f), Mathf.Max(len - 10f, len * 0.5f));
                cross = a + ab / len * along;
                Vector2 dir = (goal - cross).sqrMagnitude > 1f ? (goal - cross).normalized : fwd;
                if (Vector2.Dot(dir, fwd) < 0.3f) dir = fwd;
                Vector2 startTarget = cross + dir * 40f;
                if (_race.GunFired) { _startTarget = startTarget; _startTargetSet = true; }
                return startTarget;
            }

            Vector2[] vias = _viasOn ? wp.autopilotVia : null;
            while (vias != null && _via < vias.Length)
            {
                Vector2 v = vias[_via];
                Vector2 next = _via + 1 < vias.Length ? vias[_via + 1] : _race.WaypointPoint(i);
                bool reached = (pos - v).sqrMagnitude < 40f * 40f;
                bool passed = Vector2.Dot(pos - v, (next - v).normalized) > 0f && (pos - v).sqrMagnitude < 150f * 150f;
                if (!reached && !passed) return v;
                _via++;
            }

            Vector2 p = _race.WaypointPoint(i);
            Vector2 prev = PreviousPoint(i, _viasOn);
            Vector2 inDir = (p - prev).sqrMagnitude > 1f ? (p - prev).normalized : Vector2.up;

            if (wp.IsLine)
            {
                Vector2 fwd = _race.LineForward(i);
                Vector2 approach = p - fwd * 30f;
                float side = Vector2.Dot(pos - p, fwd);       // + = past the line
                // well past the line without it counting (went round an end, pushed off): back behind it, then cross again
                if (_phase == 1 && side > 20f) { _phase = 0; _recross = true; }
                // straight for a crossing between the ends; the approach point behind the middle only
                // to get back behind the line after missing it
                if (_phase == 0 && (!_recross || side < -3f)) { _phase = 1; _recross = false; }
                if (_phase == 0) return approach;
                Vector2 through = p + fwd * 40f;
                // behind the line, the straight run to 'through' must cross it between its ends (13 m in,
                // clear of a committee boat);
                // otherwise cross at the nearest such point: aim just past the line there
                Vector2 a, b;
                _race.GetLine(i, out a, out b);
                Vector2 ab = b - a;
                float len = Mathf.Max(1e-3f, ab.magnitude);
                Vector2 u = ab / len;
                float inset = Mathf.Min(13f, len * 0.3f);
                Vector2 to = through - pos;
                float sa = Vector2.Dot(pos - a, fwd), st = Vector2.Dot(through - a, fwd);
                if (sa < 0f && st > sa)
                {
                    Vector2 hit = pos + to * (-sa / (st - sa));
                    float along = Vector2.Dot(hit - a, u);
                    if (along < inset || along > len - inset)
                        return a + u * Mathf.Clamp(along, inset, len - inset) + fwd * 3f;
                }
                return through;
            }

            // rounding: approach on the correct side of the incoming leg, then follow an arc of radius
            // markOffset round the mark (clockwise to leave it to starboard) until the rounding counts:
            // the boat turns as it goes round instead of overshooting and turning afterwards. An arc
            // always crosses the rounding ray the right way, so a boat pushed off simply carries on round.
            float sideSign = wp.kind == WaypointKind.RoundPort ? 1f : -1f;
            Vector2 approachPt = p + RaceManager.RightOf(inDir) * (sideSign * markOffset) - inDir * markOffset;
            // start the rounding at the approach point, or once level with it, but only from the side of
            // the incoming leg the mark is rounded on (arriving on the wrong side, it would cut across the mark)
            bool correctSide = Vector2.Dot(pos - p, RaceManager.RightOf(inDir)) * sideSign > markOffset * 0.5f;
            if (_phase == 0 && ((pos - approachPt).sqrMagnitude < 12f * 12f || (correctSide && Vector2.Dot(pos - approachPt, inDir) > 0f)))
                _phase = 1;
            if (_phase == 0) return approachPt;
            _rounding = true;
            Vector2 radial = pos - p;
            float ang = radial.sqrMagnitude > 0.01f ? Mathf.Atan2(radial.y, radial.x) : Mathf.Atan2(-inDir.y, -inDir.x);
            ang += sideSign * RoundingLead * Mathf.Deg2Rad;   // port: counter-clockwise, starboard: clockwise
            return p + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * markOffset;
        }

        Vector2 PreviousPoint(int i, bool useVias)
        {
            CourseWaypoint wp = _race.GetWaypoint(i);
            if (useVias && wp.autopilotVia != null && wp.autopilotVia.Length > 0) return wp.autopilotVia[wp.autopilotVia.Length - 1];
            return i > 0 ? _race.WaypointPoint(i - 1) : _race.WaypointPoint(i) - Vector2.up * 100f;
        }

        // Water this deep or shallower is treated as ground: 3 m plus the wave height (a trough lowers
        // the boat), the keel is about 1.5 m.
        public static float ShallowDepth()
        {
            EnvironmentManager env = EnvironmentManager.Instance;
            return 3f + (env != null ? Mathf.Max(0f, env.waves.height) : 0f);
        }

        bool BlockedAhead(Vector2 pos, float headingDeg)
        {
            if (!avoidHazards) return false;
            CourseRouter router = CourseRouter.For(_race);
            if (router == null) return false;
            float look = Mathf.Max(30f, Mathf.Abs(_boat.SpeedMps) * 8f);
            float cog = (headingDeg + Drift()) * Mathf.Deg2Rad;
            Vector2 d = new Vector2(Mathf.Sin(cog), Mathf.Cos(cog));
            return !router.Clear(pos, pos + d * look);
        }

        // Stuck in shallow water for a few seconds: for recoverSeconds steer the sailable heading with
        // the deepest water ahead (probes at 6 and 12 m).
        bool Recovering(Vector2 pos, float now)
        {
            if (!avoidHazards) return false;
            if (now < _recoverUntil) return true;
            IslandManager islands = IslandManager.Instance;
            if (islands == null) return false;
            float depth = islands.GetWaterDepth(new Vector3(pos.x, 0f, pos.y));
            bool stuck = depth < ShallowDepth() - 0.5f && Mathf.Abs(_boat.SpeedMps) < 0.6f;
            if (!stuck) { _stuckSince = -1f; return false; }
            if (_stuckSince < 0f) _stuckSince = now;
            if (now - _stuckSince < 3f) return false;
            float windFrom = WindFrom();
            float best = -1f, bestH = _boat.HeadingDeg + 180f;
            for (float h = 0f; h < 360f; h += 15f)
            {
                if (Mathf.Abs(Mathf.DeltaAngle(windFrom, h)) < upwindAngle + 10f) continue;
                Vector2 d = new Vector2(Mathf.Sin(h * Mathf.Deg2Rad), Mathf.Cos(h * Mathf.Deg2Rad));
                float score = islands.GetWaterDepth(new Vector3(pos.x + d.x * 6f, 0f, pos.y + d.y * 6f))
                            + islands.GetWaterDepth(new Vector3(pos.x + d.x * 12f, 0f, pos.y + d.y * 12f))
                            - 0.01f * Mathf.Abs(Mathf.DeltaAngle(_boat.HeadingDeg, h));
                if (score > best) { best = score; bestH = h; }
            }
            _recoverHeading = bestH;
            _recoverUntil = now + recoverSeconds;
            _stuckSince = -1f;
            return true;
        }

        // The point to steer for on the way to the target: the router's next straight-line point round
        // static hazards (replanned every routeInterval s or when the target moves), unless that lies
        // in the no-go zone (beating: the tacking logic sails to the target itself) or it is the start.
        Vector2 Aim(Vector2 pos, Vector2 target, float windFrom, float now)
        {
            if (!useRouter || !avoidHazards || _race.GetWaypoint(_entrant.NextWaypoint).kind == WaypointKind.StartLine) return target;
            CourseRouter router = CourseRouter.For(_race);
            if (router == null) return target;
            if (now >= _nextRoute || (target - _aimFor).sqrMagnitude > 1f)
            {
                _nextRoute = now + routeInterval;
                _aimFor = target;
                _aim = router.Steer(pos, target, windFrom, upwindAngle);
            }
            Vector2 d = _aim - pos;
            if (d.sqrMagnitude < 1f) return target;
            float rel = Mathf.DeltaAngle(windFrom, Mathf.Atan2(d.x, d.y) * Mathf.Rad2Deg);
            return Mathf.Abs(rel) < upwindAngle ? target : _aim;
        }

        // Bend (deg) off the course heading that keeps the next few seconds clear of hazards. Every
        // hazardReplan s it tries headings within hazardMaxDeg of the course heading, sails each one
        // ahead (turning at a typical rate, at the current speed) against where the hazards will be,
        // and keeps the cheapest: cost for bending off course, for every moment inside a hazard
        // (more for sooner ones) or close to it, minus a bonus for a path through a power-up.
        float HazardOffset(Vector2 pos, float courseHeading, float windFrom, float now)
        {
            if (!avoidHazards) return 0f;
            if (now < _nextPlan) return _hazardBend;
            _nextPlan = now + hazardReplan;

            const float Dt = PlanDt, TurnRate = 25f, Margin = 3f;
            float speed = Mathf.Max(_boat.SpeedMps, 2.5f);
            float range = speed * hazardLookahead + 30f;
            CollectObstacles(pos, range);
            if (_groupSev.Length < _groupCost.Count) _groupSev = new float[_groupCost.Count * 2];
            IslandManager islands = IslandManager.Instance;
            float shallow = ShallowDepth() - 0.5f;
            BoostPickup boost = NearestBoost(pos, range);

            float drift = Drift();
            float bestCost = float.MaxValue, best = 0f;
            int steps = Mathf.Max(1, Mathf.RoundToInt(hazardLookahead / Dt));
            for (float d = -hazardMaxDeg; d <= hazardMaxDeg + 0.01f; d += hazardStepDeg)
            {
                float h = courseHeading + d;
                // a bend into the no-go zone cannot be sailed (the course heading itself may sit on its edge)
                if (Mathf.Abs(d) > 0.01f && Mathf.Abs(Mathf.DeltaAngle(windFrom, h)) < upwindAngle - 2f) continue;
                float cost = Mathf.Abs(d) / 25f + Mathf.Abs(d - _hazardBend) / 40f;
                float hd = _boat.HeadingDeg;
                Vector2 p = pos;
                bool boosted = false;
                for (int g = 0; g < _groupCost.Count; g++) _groupSev[g] = 0f;
                for (int s = 1; s <= steps; s++)
                {
                    float t = s * Dt;
                    hd = Mathf.MoveTowardsAngle(hd, h, TurnRate * Dt);
                    float cog = (hd + drift) * Mathf.Deg2Rad;   // the track: leeway and current set it off the heading
                    p += new Vector2(Mathf.Sin(cog), Mathf.Cos(cog)) * (speed * Dt);
                    float urgency = 1f + 1.5f * (1f - t / hazardLookahead);
                    for (int k = 0; k < _obstacles.Count; k++)
                    {
                        Obstacle o = _obstacles[k];
                        if (t < o.from || t > o.to) continue;
                        Vector2 q = o.path != null ? o.path[s - 1] : o.p + o.v * t;
                        float c = (p - q).magnitude - o.r;
                        if (o.group >= 0)
                        {
                            // how deep the path gets in: the radii carry a safety margin, so a clip of the edge is nearly free
                            if (c < 0f) _groupSev[o.group] = Mathf.Max(_groupSev[o.group], urgency * Mathf.Min(1f, -c / (0.6f * o.r)));
                            else if (c < Margin) cost += o.weight * (1f - c / Margin) * 0.3f * Dt;
                            continue;
                        }
                        // deeper in costs more, so skimming the edge of a big hazard beats crossing it
                        if (c < 0f) cost += o.weight * urgency * Dt * 4f * (0.3f + 0.7f * Mathf.Min(1f, -c / Mathf.Max(2f, 0.5f * o.r)));
                        else if (c < Margin) cost += o.weight * (1f - c / Margin) * 0.3f * Dt;
                    }
                    if (islands != null)
                    {
                        // aground the boat stops dead, so shallows outweigh everything but rocks
                        float depth = islands.GetWaterDepth(new Vector3(p.x, 0f, p.y));
                        if (depth < shallow) cost += 5f * urgency * Dt * 4f;
                        else if (depth < shallow + 3f) cost += 5f * (shallow + 3f - depth) / 3f * 0.3f * Dt;
                    }
                    if (boost != null && !boosted && (p - boost.position).sqrMagnitude < (boost.radius - 0.5f) * (boost.radius - 0.5f))
                    {
                        boosted = true;
                        cost -= boostBonus;
                    }
                }
                for (int g = 0; g < _groupCost.Count; g++) cost += _groupCost[g] * _groupSev[g];
                if (cost < bestCost) { bestCost = cost; best = d; }
            }
            _hazardBend = best;
            return best;
        }

        void CollectObstacles(Vector2 pos, float range)
        {
            _obstacles.Clear();
            _groupCost.Clear();
            float r2 = range * range;
            foreach (Vector3 r in _race.Rocks)
                Add(pos, r2, new Vector2(r.x, r.y), Vector2.zero, r.z + 3.5f, 3f);
            foreach (FloatingBarrel b in _race.Barrels)
                if (b != null) Add(pos, r2, b.Position, Vector2.zero, BarrelMesh.Radius + 2.5f, 1.5f);
            int steps = Mathf.Max(1, Mathf.RoundToInt(hazardLookahead / PlanDt));
            foreach (NpcBoat n in _race.NpcBoats)
            {
                if (n == null || n.route == null) continue;
                float reach = n.route.speed * hazardLookahead;
                if ((n.Position - pos).sqrMagnitude > (range + reach) * (range + reach)) continue;
                Vector2[] path;
                if (!_npcPaths.TryGetValue(n, out path) || path.Length != steps) _npcPaths[n] = path = new Vector2[steps];
                for (int s = 0; s < steps; s++) path[s] = n.PredictPosition((s + 1) * PlanDt);
                _obstacles.Add(new Obstacle { p = n.Position, r = 2.75f * n.route.scale + 4f, weight = 3f, path = path, to = float.MaxValue, group = _groupCost.Count });
                _groupCost.Add(NpcHitCost);
            }
            foreach (Whale w in _race.Whales)
            {
                if (w == null || !(w.Warning || w.Surfaced)) continue;
                // the body breaks the surface over the spot and rolls on along its heading
                float a = w.SurfaceHeadingDeg * Mathf.Deg2Rad;
                Vector2 hv = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
                // solid from just before it breaks the surface until it is gone again
                float from = Mathf.Max(0f, w.SurfaceIn - 0.7f), to = w.SurfaceIn + w.SurfaceDuration;
                // costed per moment inside (not as one event): the body rolls along its path for
                // seconds, so the longer a path stays in its way the likelier the hit
                for (int k = -1; k <= 3; k++)
                    Add(pos, r2, w.SurfaceSpot + hv * (k * 5f), Vector2.zero, 6.5f, 3f, from, to);
            }
            // the mark it is rounding only as the buoy itself: the arc keeps its own distance, and with
            // the usual margin the straight paths tried here would all run into the mark it curves round
            Vector2 rounding = _rounding ? _race.WaypointPoint(_targetWaypoint) : new Vector2(float.NaN, float.NaN);
            foreach (FloatingMark m in _race.Marks)
            {
                if (m == null) continue;
                bool rounded = (m.anchor - rounding).sqrMagnitude < 1f;
                Add(pos, r2, m.anchor, Vector2.zero, rounded ? 2.5f : m.kind == MarkKind.CommitteeBoat ? 7f : 4f, 1.5f);
            }
            foreach (Whirlpool w in _race.Whirlpools)
                if (w != null) Add(pos, (range + w.radius) * (range + w.radius), w.center, Vector2.zero, w.radius + 2f, 1f);
        }

        void Add(Vector2 pos, float range2, Vector2 p, Vector2 v, float r, float weight, float from = 0f, float to = float.MaxValue, int group = -1)
        {
            if ((p - pos).sqrMagnitude > range2 + r * r) return;
            _obstacles.Add(new Obstacle { p = p, v = v, r = r, weight = weight, from = from, to = to, group = group });
        }

        BoostPickup NearestBoost(Vector2 pos, float range)
        {
            BoostPickup best = null;
            float bestD = range * range;
            foreach (BoostPickup b in _race.BoostPickups)
            {
                if (b == null || !b.Available) continue;
                float d = (b.position - pos).sqrMagnitude;
                if (d < bestD) { bestD = d; best = b; }
            }
            return best;
        }

        // Heading change (deg) away from nearby boats ahead or alongside, stronger the closer they are,
        // so the bot does not sail into other boats or stay pressed against them.
        float AvoidanceOffset(Vector2 pos)
        {
            if (avoidRadius <= 0f) return 0f;
            float hdg = _boat.HeadingDeg * Mathf.Deg2Rad;
            Vector2 ahead = new Vector2(Mathf.Sin(hdg), Mathf.Cos(hdg));
            Vector2 right = RaceManager.RightOf(ahead);
            float offset = 0f;
            foreach (RaceEntrant other in _race.Entrants)
            {
                if (other == _entrant || other.Boat == null) continue;
                Vector3 o3 = other.Boat.transform.position;
                Vector2 rel = new Vector2(o3.x, o3.z) - pos;
                float dist = rel.magnitude;
                if (dist >= avoidRadius) continue;
                float along = Vector2.Dot(rel, ahead);
                float side = Vector2.Dot(rel, right);
                if (along < -4f || Mathf.Abs(side) > 12f) continue;   // behind, or well clear abeam
                if (along < 3f && dist > 7f) continue;                // alongside: only when nearly touching
                float away = side > 0.5f ? -1f : side < -0.5f ? 1f : (_entrant.Index < other.Index ? 1f : -1f);
                offset += away * avoidMaxDeg * (1f - dist / avoidRadius);
            }
            // close to a mark, rounding it matters more than keeping clear
            float toMark = (CurrentTarget - pos).magnitude;
            if (toMark < 35f) offset *= 0.4f;
            return Mathf.Clamp(offset, -avoidMaxDeg, avoidMaxDeg);
        }

        // Deg the boat's track runs off its heading (leeway, current), from its velocity; up to 25 deg.
        float Drift()
        {
            Rigidbody body = _boat.Body;
            if (body == null) return 0f;
            Vector3 v = body.linearVelocity;
            if (v.x * v.x + v.z * v.z < 1.5f * 1.5f) return 0f;
            return Mathf.Clamp(Mathf.DeltaAngle(_boat.HeadingDeg, Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg), -25f, 25f);
        }

        // the map's via-points are routes for its design wind
        bool ViasFit()
        {
            return !useRouter || Mathf.Abs(Mathf.DeltaAngle(WindFrom(), _race.Map.designWindDeg)) < viaWindTolerance;
        }

        // compass direction (deg) the true wind blows from at the boat
        float WindFrom()
        {
            Vector3 tw = _boat.TrueWind;
            return tw.sqrMagnitude > 0.01f ? Mathf.Atan2(-tw.x, -tw.z) * Mathf.Rad2Deg : 0f;
        }

        static float Cross(Vector2 a, Vector2 b) { return a.x * b.y - a.y * b.x; }
    }
}
