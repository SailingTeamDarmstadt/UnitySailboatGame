using System.Collections.Generic;
using UnityEngine;

namespace SailSim
{
    /// <summary>
    /// A flat, alpha-blended mesh lying on the waves (SailSim/Marker shader), rebuilt from (x, z)
    /// points and colours whenever its owner calls <see cref="Upload"/>.
    /// </summary>
    class WaterDecal
    {
        public readonly List<Vector2> xz = new List<Vector2>();
        public readonly List<Color> colors = new List<Color>();
        public readonly List<int> tris = new List<int>();
        readonly List<Vector3> _verts = new List<Vector3>();
        readonly Mesh _mesh;
        readonly Bounds _bounds;
        readonly float _lift;

        public WaterDecal(Transform parent, string name, Vector2 center, float extent, float lift)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = Vector3.zero;
            go.transform.rotation = Quaternion.identity;
            _mesh = new Mesh { name = name };
            _mesh.MarkDynamic();
            _bounds = new Bounds(new Vector3(center.x, 0f, center.y), new Vector3(2f * extent, 30f, 2f * extent));
            _lift = lift;
            go.AddComponent<MeshFilter>().sharedMesh = _mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = HazardMaterials.Marker();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            Renderer = mr;
        }

        public MeshRenderer Renderer { get; private set; }

        public void Clear()
        {
            xz.Clear();
            colors.Clear();
            tris.Clear();
        }

        public int Vertex(Vector2 p, Color c)
        {
            xz.Add(p);
            colors.Add(c);
            return xz.Count - 1;
        }

        public void Tri(int a, int b, int c) { tris.Add(a); tris.Add(b); tris.Add(c); }

        /// <summary>Quad a-b-c-d (a, b on one edge, c, d on the other).</summary>
        public void Quad(Vector2 a, Vector2 b, Vector2 c, Vector2 d, Color ab, Color cd)
        {
            int i0 = Vertex(a, ab), i1 = Vertex(b, ab), i2 = Vertex(c, cd), i3 = Vertex(d, cd);
            Tri(i0, i1, i2);
            Tri(i1, i3, i2);
        }

        public void Upload()
        {
            EnvironmentManager env = EnvironmentManager.Instance;
            _verts.Clear();
            for (int i = 0; i < xz.Count; i++)
            {
                Vector2 p = xz[i];
                float y = env != null ? env.GetWaterHeight(new Vector3(p.x, 0f, p.y)) : 0f;
                _verts.Add(new Vector3(p.x, y + _lift, p.y));
            }
            _mesh.Clear();
            _mesh.SetVertices(_verts);
            _mesh.SetColors(colors);
            _mesh.SetTriangles(tris, 0);
            _mesh.bounds = _bounds;
        }

        public void Destroy()
        {
            if (_mesh != null) Object.Destroy(_mesh);
        }
    }

    /// <summary>
    /// A whirlpool: water flowing inwards along an Archimedean spiral, strongest in a band round each
    /// drawn line and faster towards the centre. It is real moving water (an <see cref="ISurfaceCurrent"/>
    /// registered with the EnvironmentManager): boats keep their speed through the water but are
    /// carried along the lines, and keel and rudder feel the flow. The surface sinks into a funnel
    /// (an EnvironmentManager surface dip: boats ride down into it), and SailSim/Water draws it dark
    /// with the stream bands and foam lines turning slowly.
    /// </summary>
    public class Whirlpool : MonoBehaviour, ISurfaceCurrent
    {
        public Vector2 center;
        public float radius = 15f;
        public float maxCurrent = 6f;          // m/s near the centre
        public bool clockwise = true;

        const float CoreRadius = 3.5f;        // current stops growing inside this
        const float SpinRate = 0.3f;          // rad/s the spiral pattern (and its stream bands) turns
        const float BandWidth = 1.6f;         // m, the stream is strongest within about this of a line
        const float BetweenLines = 0.3f;      // current between the lines, fraction of the on-line current
        const int Arms = 2;
        const float Turns = 2.5f;             // spiral turns from rim to centre
        const float DepthPerRadius = 0.13f;   // funnel depth at the centre, per m of radius

        EnvironmentManager.SurfaceDip _dip;

        public static Whirlpool Create(WhirlpoolSpec spec, Transform parent)
        {
            var go = new GameObject("Whirlpool");
            go.transform.SetParent(parent, false);
            var w = go.AddComponent<Whirlpool>();
            w.center = spec.center;
            w.radius = spec.radius;
            w.maxCurrent = spec.maxCurrent;
            w.clockwise = spec.clockwise;
            w._dip = new EnvironmentManager.SurfaceDip
            {
                center = spec.center,
                radius = spec.radius,
                depth = spec.radius * DepthPerRadius,
                spinDir = spec.clockwise ? -1f : 1f,
                spinRate = SpinRate,
                turns = Turns,
                arms = Arms,
            };
            if (EnvironmentManager.Instance != null)
            {
                EnvironmentManager.Instance.AddCurrent(w);
                EnvironmentManager.Instance.AddSurfaceDip(w._dip);
            }
            return w;
        }

        float OuterR { get { return radius * 0.97f; } }
        float ArmLength { get { return OuterR - 0.6f; } }                     // radial run of an arm
        float LineSpacing { get { return ArmLength / (Turns * Arms); } }      // m between neighbouring lines

        static float SimNow()
        {
            return EnvironmentManager.Instance != null ? EnvironmentManager.Instance.SimTime : Time.time;
        }

        /// <summary>
        /// Surface current (x, z) at a point at the current time, zero outside. It flows along the
        /// spiral lines towards the centre, is strongest on a band round each line (weaker between
        /// them) and grows from the rim to the centre.
        /// </summary>
        public Vector2 CurrentAt(Vector2 p)
        {
            return CurrentAt(p, SimNow());
        }

        public Vector2 CurrentAt(Vector2 p, float time)
        {
            Vector2 rel = p - center;
            float d = rel.magnitude;
            if (d >= radius || d < 1e-3f) return Vector2.zero;
            float dir = clockwise ? -1f : 1f;                                  // +1 = counter-clockwise from above
            Vector2 rn = rel / d;
            Vector2 ccw = new Vector2(-rn.y, rn.x);
            // direction of travel along the Archimedean spiral (r falls linearly with the angle)
            float r = Mathf.Max(d, 0.6f);
            Vector2 flow = (-rn * ArmLength + ccw * (dir * 2f * Mathf.PI * Turns * r)).normalized;
            // band: how close to a spiral line (its phase at this radius and time)
            float sArm = Mathf.Clamp01((OuterR - d) / ArmLength);
            float x = 2f * Mathf.PI * Turns * sArm + time * SpinRate;
            float phi = Mathf.Atan2(rel.y, rel.x);
            float q = (phi - dir * x) / (2f * Mathf.PI / Arms);
            float f = Mathf.Abs(q - Mathf.Round(q));                           // 0 on a line, 0.5 halfway between
            float lineDist = f * LineSpacing;
            float band = Mathf.Lerp(BetweenLines, 1f, Mathf.Exp(-(lineDist / BandWidth) * (lineDist / BandWidth)));
            float closeness = 1f - Mathf.Max(0f, d - CoreRadius) / Mathf.Max(1f, radius - CoreRadius);
            float speed = maxCurrent * Mathf.Lerp(0.4f, 1f, closeness);
            float edge = Mathf.Clamp01((radius - d) / (radius * 0.1f));
            return flow * (speed * band * edge);
        }

        void OnDestroy()
        {
            if (EnvironmentManager.Instance == null) return;
            EnvironmentManager.Instance.RemoveCurrent(this);
            EnvironmentManager.Instance.RemoveSurfaceDip(_dip);
        }
    }

    /// <summary>
    /// A whale swimming a circle under water (see <see cref="WhaleSpec"/>). Schedule from SimTime:
    /// an oval of bubbles for 'warning' seconds where it will come up, then it bursts out (a boat the
    /// body comes up under is thrown up and away, once per surfacing), arcs over and blows a spout, then
    /// rolls into a dive along an arched path (back humped over the surface, flukes up last). Uses Resources/Models/Whale (FBX) as its body if
    /// present, else the procedural <see cref="WhaleModel"/> (tail and flukes beat as it swims).
    /// </summary>
    public class Whale : MonoBehaviour
    {
        public WhaleSpec spec;

        const float MaxSurfaceSeconds = 6f;  // from bursting out to gone again (less if the cycle is short)
        const float HiddenDepth = -6f;

        // The dive: the spine follows one path in the vertical plane along the heading, crest over the
        // surfacing spot. It rises at RiseDeg, bends over the crest (radius RiseR before it, DiveR
        // after it) and goes down at DiveDeg; nose first, so the back rolls up into an arch as it
        // passes over the crest and the flukes come up last.
        const float CrestY = 0.1f;           // m above the water, spine at the crest
        const float RiseDeg = 30f, RiseR = 8f;
        const float DiveDeg = 80f, DiveR = 4.5f;
        // nose position along the path (m from the crest) at fractions of the surfacing: bursts up,
        // cruises over the top while it blows, then rolls down
        static readonly float[] HeadU = { 0f, 0.1f, 0.43f, 1f };
        static readonly float[] HeadArc = { -6f, -1f, 3f, 19f };

        float _headArc, _midH, _midY, _midPitch;   // the current dive pose (see SpineLocal)
        bool _onPath;
        WhaleModel.Spine _spine;
        const float Length = 12f;            // m

        Transform _body;
        WhaleModel _model;
        Rigidbody _rb;
        WaterDecal _bubbles;
        WaterDecal _foam;
        Transform _spout;
        Mesh _spoutMesh;
        int _hitIndex = int.MinValue;                                  // surfacing _hitThisRise is for
        readonly HashSet<Sailboat> _hitThisRise = new HashSet<Sailboat>();
        float _surfaceHeadingDeg;                                      // heading for the planned surfacing
        const float AimDelay = 1.5f;          // s after the warning: aim where the boat will be when the back is up
        const float HullClear = 0.9f;         // m, half the boat's beam: added to the whale's half width
        int _plannedIndex = int.MinValue;
        Vector2 _plannedSpot;
        bool _plannedSkip;                    // no deep water to come up in: stays down this cycle
        public float aimRange = 35f;          // m from the circle's centre: boats closer than this get targeted
        public float minDepth = 7f;           // m of water it needs all along its rise and dive (it swims 6 m down)
        static readonly float[] HeadingTries = { 0f, 30f, -30f, 60f, -60f, 90f, -90f, 135f, -135f, 180f };
        public const float HitCooldown = 20f; // s a thrown boat is left alone by every whale

        // last time each boat was thrown by any whale (SimTime)
        static readonly Dictionary<Sailboat, float> s_lastHit = new Dictionary<Sailboat, float>();

        static bool Resting(Sailboat boat, float now)
        {
            float t;
            return s_lastHit.TryGetValue(boat, out t) && now - t < HitCooldown;
        }
        readonly List<Vector3> _bubbleSeeds = new List<Vector3>();   // angle, radius fraction, phase

        public Vector2 Position { get; private set; }
        public float HeadingDeg { get; private set; }
        /// <summary>Bubbles up: where it will surface, and whether it is warning / up right now.</summary>
        public Vector2 SurfaceSpot { get; private set; }
        public bool Warning { get; private set; }
        public bool Surfaced { get; private set; }
        /// <summary>Seconds until it breaks the surface (negative while it is up).</summary>
        public float SurfaceIn { get; private set; }
        /// <summary>Seconds it stays up once it has broken the surface.</summary>
        public float SurfaceDuration { get { return SurfaceSeconds; } }
        /// <summary>Heading (deg) the body will roll along at the planned surfacing (set once it is planned).</summary>
        public float SurfaceHeadingDeg { get { return _surfaceHeadingDeg; } }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() { s_lastHit.Clear(); BoatThrown = null; }

        /// <summary>(whale, boat) when a surfacing whale throws a boat.</summary>
        public static event System.Action<Whale, Sailboat> BoatThrown;

        /// <summary>
        /// A new episode after SimTime went back to 0 (the simulator protocol's reset): forget planned
        /// surfacings, hits and every boat's cooldown, and put the body where it is at the current SimTime.
        /// </summary>
        public void ResetEpisode()
        {
            s_lastHit.Clear();
            _plannedIndex = int.MinValue;
            _hitIndex = int.MinValue;
            _hitThisRise.Clear();
            Vector3 p0; Quaternion r0; float u0, ph0;
            Pose(Now(), out p0, out r0, out u0, out ph0);
            transform.SetPositionAndRotation(p0, r0);
            _rb.position = p0;
            _rb.rotation = r0;
        }

        public static Whale Create(WhaleSpec spec, Transform parent)
        {
            // forget boats from an earlier scene (mode switch reloads it)
            var dead = new List<Sailboat>();
            foreach (Sailboat b in s_lastHit.Keys) if (b == null) dead.Add(b);
            foreach (Sailboat b in dead) s_lastHit.Remove(b);
            var go = new GameObject("Whale");
            go.transform.SetParent(parent, false);
            var w = go.AddComponent<Whale>();
            w.spec = spec;
            w.Build();
            return w;
        }

        void Build()
        {
            _body = new GameObject("Body").transform;
            _body.SetParent(transform, false);
            if (!TryLoadModel()) _model = WhaleModel.Create(_body);

            // solid when it is up (swimming 6 m down it is well below any keel)
            _rb = gameObject.AddComponent<Rigidbody>();
            _rb.isKinematic = true;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
            var capsule = gameObject.AddComponent<CapsuleCollider>();
            capsule.direction = 2;                 // along +Z, the body
            capsule.radius = 1.25f;
            capsule.height = 11.5f;
            capsule.center = new Vector3(0f, 0f, -0.2f);

            // decals are world-space meshes: hang them off the (static) parent, not the moving whale
            Transform still = transform.parent;
            _bubbles = new WaterDecal(still, "Whale bubbles", spec.center, spec.loopRadius + spec.bounceRadius + 4f, 0.1f);
            _foam = new WaterDecal(still, "Whale foam", spec.center, spec.loopRadius + spec.bounceRadius + 4f, 0.12f);
            var rng = new System.Random(spec.center.GetHashCode());
            for (int i = 0; i < 60; i++)
                _bubbleSeeds.Add(new Vector3((float)rng.NextDouble() * 6.2832f, Mathf.Sqrt((float)rng.NextDouble()), (float)rng.NextDouble() * 6.2832f));

            // spout: a tall see-through cone of spray, scaled over time
            var spoutGo = new GameObject("Spout");
            spoutGo.transform.SetParent(still, false);   // not under the pitching whale: keeps the spray upright
            _spoutMesh = SpoutMesh();
            spoutGo.AddComponent<MeshFilter>().sharedMesh = _spoutMesh;
            var mr = spoutGo.AddComponent<MeshRenderer>();
            mr.sharedMaterial = HazardMaterials.Marker();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _spout = spoutGo.transform;
            _spout.gameObject.SetActive(false);

            _spine = SpineLocal;
            Vector3 p0; Quaternion r0; float u0, ph0;
            Pose(Now(), out p0, out r0, out u0, out ph0);
            transform.SetPositionAndRotation(p0, r0);
            _rb.position = p0;
            _rb.rotation = r0;
        }

        bool TryLoadModel()
        {
            GameObject prefab = Resources.Load<GameObject>("Models/Whale");
            if (prefab == null) return false;
            GameObject inst = Instantiate(prefab, _body, false);
            foreach (Collider c in inst.GetComponentsInChildren<Collider>()) Destroy(c);
            // point the long axis along +Z, scale it to Length, centre it on the body
            Bounds b;
            if (!ModelBounds(inst, out b)) return true;
            if (b.size.x > b.size.z)
            {
                inst.transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
                ModelBounds(inst, out b);
            }
            float longest = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
            float k = longest > 1e-3f ? Length / longest : 1f;
            inst.transform.localScale *= k;
            ModelBounds(inst, out b);
            inst.transform.position -= b.center - _body.position;
            return true;
        }

        static bool ModelBounds(GameObject go, out Bounds b)
        {
            b = new Bounds();
            bool any = false;
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>())
            {
                if (!any) { b = r.bounds; any = true; }
                else b.Encapsulate(r.bounds);
            }
            return any;
        }

        // cone of spray: narrow at the blowhole, wide and faint at the top (unit height, scaled later)
        static Mesh SpoutMesh()
        {
            const int seg = 14, rings = 5;
            var verts = new List<Vector3>();
            var cols = new List<Color>();
            var tris = new List<int>();
            for (int r = 0; r <= rings; r++)
            {
                float v = r / (float)rings;
                float rad = Mathf.Lerp(0.15f, 0.9f, v * v);
                float a = Mathf.Lerp(0.85f, 0f, v);
                for (int s = 0; s <= seg; s++)
                {
                    float ang = 2f * Mathf.PI * s / seg;
                    verts.Add(new Vector3(Mathf.Cos(ang) * rad, v, Mathf.Sin(ang) * rad));
                    cols.Add(new Color(0.95f, 0.98f, 1f, a));
                }
            }
            int row = seg + 1;
            for (int r = 0; r < rings; r++)
                for (int s = 0; s < seg; s++)
                {
                    int i0 = r * row + s;
                    tris.Add(i0); tris.Add(i0 + row); tris.Add(i0 + 1);
                    tris.Add(i0 + 1); tris.Add(i0 + row); tris.Add(i0 + row + 1);
                }
            var m = new Mesh { name = "WhaleSpout" };
            m.SetVertices(verts);
            m.SetColors(cols);
            m.SetTriangles(tris, 0);
            m.bounds = new Bounds(new Vector3(0f, 0.5f, 0f), new Vector3(2f, 1f, 2f));
            return m;
        }

        float Now()
        {
            return EnvironmentManager.Instance != null ? EnvironmentManager.Instance.SimTime : Time.time;
        }

        // position and heading on the swim circle at time t
        void LoopAt(float t, out Vector2 p, out float headingDeg)
        {
            float dir = spec.clockwise ? -1f : 1f;
            float ang = dir * t * spec.speed / Mathf.Max(1f, spec.loopRadius);
            Vector2 r = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
            p = spec.center + r * spec.loopRadius;
            Vector2 tangent = new Vector2(-r.y, r.x) * dir;
            headingDeg = Mathf.Atan2(tangent.x, tangent.y) * Mathf.Rad2Deg;
        }

        // which surfacing we are in, and seconds into it
        void Phase(float t, out int index, out float phase)
        {
            float x = t + spec.timeOffset;
            index = Mathf.FloorToInt(x / spec.cycle);
            phase = x - index * spec.cycle;
        }

        void FixedUpdate()
        {
            float t = Now();
            // move the solid body with the physics step, so boats bump into it instead of sailing through
            Vector3 pos; Quaternion rot; float up, ph;
            Pose(t, out pos, out rot, out up, out ph);
            _rb.MovePosition(pos);
            _rb.MoveRotation(rot);

            if (Surfaced) HitBoats(Mathf.FloorToInt((t + spec.timeOffset) / spec.cycle));
        }

        // At the start of every other cycle pick where to come up: where the nearest race boat within
        // aimRange will be AimDelay s after the warning runs out (if it holds its course), when the
        // whale's back is rolling over that spot. Otherwise, or with no boat
        // in range (boats thrown in the last HitCooldown seconds do not count), a spot on the circle.
        // Only where the water is deep enough for the whole rise and dive (see DeepEnough), turning
        // the roll's heading if that helps; with nowhere deep enough it stays down until the next cycle.
        void PlanSurfacing(int index, float phase)
        {
            if (index == _plannedIndex) return;
            _plannedIndex = index;
            _plannedSkip = false;
            Vector2 loopSpot; float loopHeading;
            LoopAt(index * spec.cycle - spec.timeOffset + spec.warning, out loopSpot, out loopHeading);
            _plannedSpot = loopSpot;
            _surfaceHeadingDeg = loopHeading;
            RaceManager race = RaceManager.Instance;
            bool aimed = false;
            if (race != null && (index & 1) == 0)
            {
                float now = Now();
                float best = aimRange;
                float lead = Mathf.Max(0f, spec.warning - phase) + AimDelay;
                foreach (RaceEntrant e in race.Entrants)
                {
                    if (e.Boat == null || e.Boat.Body == null || e.Finished || race.IsHazardImmune(e.Boat)) continue;
                    if (Resting(e.Boat, now)) continue;
                    Vector3 p = e.Boat.transform.position;
                    float d = (new Vector2(p.x, p.z) - spec.center).magnitude;
                    if (d >= best) continue;
                    Vector3 v = e.Boat.Body.linearVelocity;
                    Vector2 target = new Vector2(p.x + v.x * lead, p.z + v.z * lead);
                    float heading;
                    if (!FindHeading(target, loopHeading, out heading)) continue;   // heading for the shallows
                    best = d;
                    _plannedSpot = target;
                    _surfaceHeadingDeg = heading;
                    aimed = true;
                }
            }
            if (aimed) return;
            float h;
            if (FindHeading(loopSpot, loopHeading, out h)) _surfaceHeadingDeg = h;
            else _plannedSkip = true;
        }

        // A heading near 'preferred' along which the whale can come up at 'spot', if there is one.
        bool FindHeading(Vector2 spot, float preferred, out float heading)
        {
            foreach (float d in HeadingTries)
            {
                heading = preferred + d;
                if (DeepEnough(spot, heading)) return true;
            }
            heading = preferred;
            return false;
        }

        // Is there minDepth of water under the whole surfacing at 'spot' along 'headingDeg': from where
        // the tail is as it rises to where the nose goes down, and the width of the body either side?
        bool DeepEnough(Vector2 spot, float headingDeg)
        {
            IslandManager islands = IslandManager.Instance;
            if (islands == null) return true;
            float hd = headingDeg * Mathf.Deg2Rad;
            Vector2 hv = new Vector2(Mathf.Sin(hd), Mathf.Cos(hd)), right = new Vector2(hv.y, -hv.x);
            float back = Mathf.Max(Length + 4f, OvalAlong), ahead = Mathf.Max(8f, OvalAlong);
            float side = Mathf.Max(2f, OvalAcross);
            for (float a = -back; a <= ahead + 0.01f; a += 2f)
                for (int k = -1; k <= 1; k++)
                {
                    Vector2 q = spot + hv * a + right * (k * side);
                    if (islands.GetWaterDepth(new Vector3(q.x, 0f, q.y)) < minDepth) return false;
                }
            return true;
        }

        // Throw race boats that the body hits as it breaks the surface: a boat is hit when part of the
        // body under it (along the dive path, within the whale's half width plus the boat's half beam)
        // has come up to its hull. Once per boat per surfacing, and not boats thrown in the last
        // HitCooldown seconds by any whale.
        void HitBoats(int index)
        {
            if (index != _hitIndex) { _hitIndex = index; _hitThisRise.Clear(); }
            RaceManager race = RaceManager.Instance;
            if (race == null || !_onPath) return;
            float hd = _surfaceHeadingDeg * Mathf.Deg2Rad;
            Vector2 hv = new Vector2(Mathf.Sin(hd), Mathf.Cos(hd));
            Vector2 right = new Vector2(hv.y, -hv.x);
            float now = Now();
            foreach (RaceEntrant e in race.Entrants)
            {
                Sailboat boat = e.Boat;
                if (boat == null || boat.Body == null || race.IsHazardImmune(boat)) continue;
                if (_hitThisRise.Contains(boat) || Resting(boat, now)) continue;
                Vector3 bp = boat.transform.position, bf = boat.transform.forward;
                Vector2 c = new Vector2(bp.x, bp.z), f = new Vector2(bf.x, bf.z);
                if (f.sqrMagnitude > 1e-4f) f.Normalize();
                // bow, middle and stern
                for (int k = -1; k <= 1; k++)
                {
                    Vector2 rel = c + f * (k * HullShape.HalfLength * 0.8f) - SurfaceSpot;
                    float lateral = Vector2.Dot(rel, right), reach;
                    if (!BodyUnder(Vector2.Dot(rel, hv), lateral, out reach)) continue;
                    _hitThisRise.Add(boat);
                    s_lastHit[boat] = now;
                    Vector2 away = right * (lateral >= 0f ? 1f : -1f);
                    Throw(e, new Vector3(away.x, 0f, away.y), 1f - 0.5f * Mathf.Clamp01(Mathf.Abs(lateral) / reach));
                    if (BoatThrown != null) BoatThrown(this, boat);
                    if (race.logEvents) Debug.Log("RACE " + e.Name + " thrown by a whale");
                    break;
                }
            }
        }

        // Is the body up at (along, lateral) from the surfacing spot (along the dive heading)?
        // reach: how far to the side it reaches there.
        bool BodyUnder(float along, float lateral, out float reach)
        {
            reach = 1f;
            for (float z = WhaleModel.TailEnd; z <= WhaleModel.NoseEnd; z += 0.5f)
            {
                float h, y, pitch;
                DivePath(_headArc - (WhaleModel.NoseEnd - z), out h, out y, out pitch);
                if (Mathf.Abs(along - h) > 0.6f) continue;
                float hw, hh;
                WhaleModel.BodyHalfSize(z, out hw, out hh);
                if (y + hh * Mathf.Cos(pitch) < -0.5f) continue;     // back still below the hull
                reach = hw + HullClear;
                if (Mathf.Abs(lateral) < reach) return true;
            }
            return false;
        }

        // Knocked off its line, never forwards: most of its speed gone, thrown up and sideways (away from
        // the whale), bow slewed round, a hard roll. w: 0.5 (glancing) .. 1 (right over the back).
        static void Throw(RaceEntrant e, Vector3 away, float w)
        {
            Rigidbody body = e.Boat.Body;
            Vector3 fwd = e.Boat.transform.forward;
            fwd.y = 0f;
            fwd = fwd.sqrMagnitude > 1e-4f ? fwd.normalized : Vector3.forward;
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            float side = Vector3.Dot(away, right) >= 0f ? 1f : -1f;
            Vector3 v = body.linearVelocity;
            body.linearVelocity = new Vector3(v.x * 0.3f, v.y, v.z * 0.3f);
            body.AddForce(right * (side * 4f * w) + Vector3.up * (3f * w), ForceMode.VelocityChange);
            body.AddTorque(Vector3.up * (side * 2.5f * w), ForceMode.VelocityChange);   // bow swings away
            body.AddTorque(fwd * (-side * 2f * w), ForceMode.VelocityChange);            // roll away
            BoatBoost flash = e.Boat.GetComponent<BoatBoost>();
            if (flash != null) flash.Flash("WHALE!", new Color(0.55f, 0.75f, 1f));
        }

        float SurfaceSeconds { get { return Mathf.Clamp(spec.cycle - spec.warning - 0.3f, 2f, MaxSurfaceSeconds); } }

        // Point on the dive path at arc length sc from the crest: h along the heading from the crest,
        // y above the water, pitch in rad (+ = nose up).
        static void DivePath(float sc, out float h, out float y, out float pitch)
        {
            float rise = RiseDeg * Mathf.Deg2Rad, dive = DiveDeg * Mathf.Deg2Rad;
            float a1 = rise * RiseR, a2 = dive * DiveR;
            if (sc < -a1)
            {
                float h0 = -RiseR * Mathf.Sin(rise), y0 = CrestY - RiseR * (1f - Mathf.Cos(rise));
                float d = sc + a1;
                h = h0 + d * Mathf.Cos(rise); y = y0 + d * Mathf.Sin(rise); pitch = rise;
            }
            else if (sc <= a2)
            {
                float r = sc < 0f ? RiseR : DiveR;
                float phi = sc / r;
                h = r * Mathf.Sin(phi); y = CrestY - r * (1f - Mathf.Cos(phi)); pitch = -phi;
            }
            else
            {
                float h0 = DiveR * Mathf.Sin(dive), y0 = CrestY - DiveR * (1f - Mathf.Cos(dive));
                float d = sc - a2;
                h = h0 + d * Mathf.Cos(dive); y = y0 - d * Mathf.Sin(dive); pitch = -dive;
            }
        }

        static float HeadArcAt(float u)
        {
            for (int i = 0; i + 1 < HeadU.Length; i++)
                if (u <= HeadU[i + 1])
                    return Mathf.Lerp(HeadArc[i], HeadArc[i + 1], (u - HeadU[i]) / (HeadU[i + 1] - HeadU[i]));
            return HeadArc[HeadArc.Length - 1];
        }

        // The model's spine on the dive path, in the whale's local frame (which sits at mid-body).
        void SpineLocal(float z, out float y, out float zOut, out float pitch)
        {
            float h, yy, pp;
            DivePath(_headArc - (WhaleModel.NoseEnd - z), out h, out yy, out pp);
            float dh = h - _midH, dy = yy - _midY;
            float c = Mathf.Cos(_midPitch), s = Mathf.Sin(_midPitch);
            zOut = dh * c + dy * s;
            y = -dh * s + dy * c;
            pitch = pp - _midPitch;
        }

        // Where the whale is at time t (also updates Position, HeadingDeg, Warning, Surfaced, SurfaceSpot).
        void Pose(float t, out Vector3 pos, out Quaternion rot, out float up, out float phase)
        {
            int index;
            Phase(t, out index, out phase);
            PlanSurfacing(index, phase);
            Vector2 spot = _plannedSpot;
            SurfaceSpot = spot;

            Vector2 p; float heading;
            LoopAt(t, out p, out heading);
            bool skip = _plannedSkip;
            Warning = !skip && phase < spec.warning;
            SurfaceIn = skip ? spec.cycle - phase + spec.warning : spec.warning - phase;
            up = skip ? -1f : phase - spec.warning;
            Surfaced = up >= 0f && up <= SurfaceSeconds;
            _onPath = Surfaced;
            float y = HiddenDepth;
            float pitch = 0f;
            if (Surfaced)
            {
                // one heading for the whole roll (the circle would swing the body round)
                heading = _surfaceHeadingDeg;
                Vector2 hv = new Vector2(Mathf.Sin(heading * Mathf.Deg2Rad), Mathf.Cos(heading * Mathf.Deg2Rad));
                _headArc = HeadArcAt(up / SurfaceSeconds);
                DivePath(_headArc - WhaleModel.NoseEnd, out _midH, out _midY, out _midPitch);   // mid-body (z = 0)
                p = spot + hv * _midH;
                y = _midY;
                pitch = -_midPitch * Mathf.Rad2Deg;
            }
            Position = p;
            HeadingDeg = heading;

            EnvironmentManager env = EnvironmentManager.Instance;
            float water = env != null ? env.GetWaterHeight(new Vector3(p.x, 0f, p.y)) : 0f;
            pos = new Vector3(p.x, water + y, p.y);
            rot = Quaternion.Euler(pitch, heading, 0f);
        }

        void LateUpdate()
        {
            float t = Now();
            Vector3 pos; Quaternion rot; float up, phase;
            Pose(t, out pos, out rot, out up, out phase);
            Vector2 spot = SurfaceSpot;
            float tailArc = _headArc - (WhaleModel.NoseEnd - WhaleModel.TailEnd);   // tail stock on the path
            if (_model != null && up > -0.5f && up < SurfaceSeconds + 0.5f)
            {
                // swimming beat all the time it is up; the tail hangs down as it rises, and lifts the
                // flukes clear as the tail stock goes over the crest
                float u = Mathf.Clamp01(up / SurfaceSeconds);
                float rise = 1f - Mathf.SmoothStep(0f, 1f, u / 0.25f);
                float fluke = Mathf.SmoothStep(0f, 1f, (tailArc + 2f) / 3f) * (1f - Mathf.SmoothStep(0f, 1f, (tailArc - 5f) / 3f));
                _model.Animate(t, Mathf.Lerp(0.5f, 0.2f, fluke), 1.3f * fluke - 0.5f * rise, _onPath ? _spine : null);
            }

            // spout from the blowhole while up
            float s = up - 0.6f;
            bool spouting = s >= 0f && s <= 2.4f;
            _spout.gameObject.SetActive(spouting);
            if (spouting)
            {
                float grow = Mathf.Clamp01(s / 0.5f), fade = 1f - Mathf.Clamp01((s - 1.6f) / 0.8f);
                Vector3 blowhole = _model != null && _onPath ? WhaleModel.OnSpine(_spine, 3.2f, 1.05f) : new Vector3(0f, 1.2f, 3.2f);
                _spout.position = pos + rot * blowhole;
                _spout.rotation = Quaternion.identity;
                float h = 7f * grow;
                float wdt = (1.5f + 1.5f * grow) * Mathf.Max(0.3f, fade);
                _spout.localScale = new Vector3(wdt, Mathf.Max(0.01f, h * Mathf.Max(0.4f, fade)), wdt);
            }

            DrawBubbles(t, phase, spot);
            DrawFoam(up, spot);
        }

        // Size of the warning oval: half length along the dive heading, half width across it.
        float OvalAlong { get { return spec.bounceRadius * 0.8f; } }
        float OvalAcross { get { return spec.bounceRadius * 0.4f; } }

        Vector2 OnOval(Vector2 spot, float ang, float scale)
        {
            float hd = _surfaceHeadingDeg * Mathf.Deg2Rad;
            Vector2 hv = new Vector2(Mathf.Sin(hd), Mathf.Cos(hd)), right = new Vector2(hv.y, -hv.x);
            return spot + hv * (Mathf.Cos(ang) * OvalAlong * scale) + right * (Mathf.Sin(ang) * OvalAcross * scale);
        }

        // warning: a widening oval of bubbles along where the whale will come up
        void DrawBubbles(float t, float phase, Vector2 spot)
        {
            _bubbles.Clear();
            if (!_plannedSkip && phase < spec.warning + 0.3f)
            {
                float k = Mathf.Clamp01(phase / spec.warning);
                float rad = Mathf.Lerp(0.35f, 1f, k);
                Color ring = new Color(1f, 1f, 1f, 0.35f + 0.45f * k);
                const int seg = 36;
                for (int i = 0; i < seg; i++)
                {
                    float a0 = 2f * Mathf.PI * i / seg, a1 = 2f * Mathf.PI * (i + 1) / seg;
                    Vector2 p0 = OnOval(spot, a0, rad), p1 = OnOval(spot, a1, rad);
                    Vector2 n0 = (p0 - spot).normalized * 0.35f, n1 = (p1 - spot).normalized * 0.35f;
                    _bubbles.Quad(p0 - n0, p0 + n0, p1 - n1, p1 + n1, ring, ring);
                }
                foreach (Vector3 b in _bubbleSeeds)
                {
                    float life = Mathf.Repeat(t * 1.3f + b.z, 1f);
                    Vector2 c = OnOval(spot, b.x, b.y * rad * 0.95f);
                    float sz = 0.25f + 0.35f * life;
                    Color col = new Color(1f, 1f, 1f, 0.8f * (1f - life) * (0.4f + 0.6f * k));
                    _bubbles.Quad(c + new Vector2(-sz, -sz), c + new Vector2(sz, -sz), c + new Vector2(-sz, sz), c + new Vector2(sz, sz), col, col);
                }
            }
            _bubbles.Upload();
        }

        // as it comes up: a foam patch spreading out and fading
        void DrawFoam(float up, Vector2 spot)
        {
            _foam.Clear();
            if (up >= 0f && up <= 3f)
            {
                float k = up / 3f;
                float rad = Mathf.Lerp(0.5f, 1.3f, k);
                Color inner = new Color(0.92f, 0.97f, 1f, 0.7f * (1f - k));
                Color outer = new Color(0.92f, 0.97f, 1f, 0f);
                const int seg = 32;
                int c0 = _foam.Vertex(spot, inner);
                for (int i = 0; i < seg; i++)
                {
                    float a0 = 2f * Mathf.PI * i / seg, a1 = 2f * Mathf.PI * (i + 1) / seg;
                    int v0 = _foam.Vertex(OnOval(spot, a0, rad), outer);
                    int v1 = _foam.Vertex(OnOval(spot, a1, rad), outer);
                    _foam.Tri(c0, v1, v0);
                }
            }
            _foam.Upload();
        }

        void OnDestroy()
        {
            if (_bubbles != null) _bubbles.Destroy();
            if (_foam != null) _foam.Destroy();
            if (_spoutMesh != null) Destroy(_spoutMesh);
        }
    }

    /// <summary>
    /// Shows a gust (dark, ruffled water with cat's paws running downwind) or a calm (pale, glassy
    /// water). The wind effect itself is in <see cref="EnvironmentManager.AddWindPatch"/>.
    /// </summary>
    public class WindPatchMarker : MonoBehaviour
    {
        public Vector2 center;
        public float radius;
        public float factor;

        const int Rings = 4, Segments = 32, Paws = 40;
        WaterDecal _decal;
        readonly List<Vector3> _paws = new List<Vector3>();   // x, y in -1..1 (patch frame), phase

        public bool IsGust { get { return factor > 1f; } }

        public static WindPatchMarker Create(WindPatchSpec spec, Transform parent)
        {
            var go = new GameObject(spec.factor > 1f ? "Gust patch" : "Calm patch");
            go.transform.SetParent(parent, false);
            var m = go.AddComponent<WindPatchMarker>();
            m.center = spec.center;
            m.radius = spec.radius;
            m.factor = spec.factor;
            m._decal = new WaterDecal(go.transform, go.name, spec.center, spec.radius + 2f, 0.06f);
            var rng = new System.Random(spec.center.GetHashCode() ^ 0x5f3);
            for (int i = 0; i < Paws; i++)
                m._paws.Add(new Vector3((float)rng.NextDouble() * 2f - 1f, (float)rng.NextDouble() * 2f - 1f, (float)rng.NextDouble()));
            m.LateUpdate();
            return m;
        }

        void LateUpdate()
        {
            if (_decal == null) return;
            _decal.Clear();
            Color tint = IsGust ? new Color(0.01f, 0.04f, 0.1f, 0.55f) : new Color(0.82f, 0.92f, 0.97f, 0.5f);

            // soft disc: full tint in the inner half, fading to the rim (matches the wind falloff)
            for (int r = 0; r <= Rings; r++)
            {
                float f = r / (float)Rings;                     // 0 = centre, 1 = rim
                float a = f <= 0.5f ? 1f : 1f - Mathf.SmoothStep(0f, 1f, (f - 0.5f) * 2f);
                Color c = new Color(tint.r, tint.g, tint.b, tint.a * a);
                for (int s = 0; s <= Segments; s++)
                {
                    float ang = 2f * Mathf.PI * s / Segments;
                    _decal.Vertex(center + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * (radius * Mathf.Max(0.02f, f)), c);
                }
            }
            int row = Segments + 1;
            for (int r = 0; r < Rings; r++)
                for (int s = 0; s < Segments; s++)
                {
                    int i0 = r * row + s;
                    _decal.Tri(i0, i0 + 1, i0 + row);
                    _decal.Tri(i0 + 1, i0 + row + 1, i0 + row);
                }

            if (IsGust)
            {
                // cat's paws: short dark ripple dashes across the wind, drifting downwind
                EnvironmentManager env = EnvironmentManager.Instance;
                Vector2 down = Vector2.down;
                if (env != null)
                {
                    Vector3 w = env.GetWind(new Vector3(center.x, 0f, center.y));
                    if (w.sqrMagnitude > 0.01f) down = new Vector2(w.x, w.z).normalized;
                }
                Vector2 across = new Vector2(-down.y, down.x);
                float t = Time.time;
                foreach (Vector3 paw in _paws)
                {
                    float along = Mathf.Repeat(paw.y + t * 0.12f + paw.z, 2f) - 1f;
                    Vector2 local = across * paw.x + down * along;
                    if (local.sqrMagnitude > 0.8f) continue;
                    Vector2 c = center + local * radius;
                    float fade = 1f - local.magnitude / 0.9f;
                    Color col = new Color(0f, 0.02f, 0.06f, 0.6f * fade);
                    Vector2 half = across * 1.4f, thick = down * 0.18f;
                    _decal.Quad(c - half - thick, c + half - thick, c - half + thick, c + half + thick, col, col);
                }
            }
            _decal.Upload();
        }

        void OnDestroy()
        {
            if (_decal != null) _decal.Destroy();
        }
    }
}
