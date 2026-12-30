using System.Collections.Generic;
using UnityEngine;

namespace SailSim
{
    /// <summary>
    /// A floating barrel: rides the waves, wanders slowly on a small circle round its anchor and is
    /// a solid kinematic obstacle. A boat that hits it knocks it away a few metres. Each one floats
    /// its own way (<see cref="pose"/>: lying on its side, tipped over or upright, centre 'draft' m
    /// below the surface), turns slowly, rolls and bobs with its own phase.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class FloatingBarrel : MonoBehaviour
    {
        public Vector2 anchor;
        public float driftRadius = 1f;
        public float driftPeriod = 30f;
        public float phase;
        public float draft = 0.1f;        // m, barrel centre below the surface
        public Quaternion pose = Quaternion.identity;   // barrel axis (local +Y) relative to upright
        public float yawRate = 8f;        // deg/s it turns
        public float rollAmp = 10f;       // deg it rocks about its own axis

        Rigidbody _rb;
        Vector2 _knock;
        Vector2 _knockVel;

        public Vector2 Position { get; private set; }

        void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _rb.isKinematic = true;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
        }

        void Start() { Move(true); }

        void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;
            _knock += _knockVel * dt;
            _knockVel *= Mathf.Exp(-0.8f * dt);
            Move(false);
        }

        /// <summary>Back to its anchor (race restart).</summary>
        public void ResetDrift()
        {
            _knock = Vector2.zero;
            _knockVel = Vector2.zero;
        }

        /// <summary>A new episode after SimTime went back to 0: back to its anchor, placed where it is now.</summary>
        public void ResetEpisode()
        {
            ResetDrift();
            Move(true);
        }

        void Move(bool snap)
        {
            EnvironmentManager env = EnvironmentManager.Instance;
            float t = env != null ? env.SimTime : 0f;
            float a = phase + 2f * Mathf.PI * t / Mathf.Max(1f, driftPeriod);
            Vector2 p = anchor + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * driftRadius + _knock;
            Position = p;
            Vector3 w = new Vector3(p.x, 0f, p.y);
            Vector3 n = Vector3.up;
            float bob = 0.04f * Mathf.Sin(t * 1.9f + phase * 3f);
            if (env != null)
            {
                w.y = env.GetWaterHeight(w) - draft + bob;
                n = env.GetWaterNormal(w);
            }
            float roll = rollAmp * Mathf.Sin(t * 1.3f + phase * 5f);
            Quaternion rot = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(Vector3.up, n), 0.8f)
                * Quaternion.Euler(0f, phase * Mathf.Rad2Deg + t * yawRate, 0f)
                * pose
                * Quaternion.Euler(0f, roll, 0f);
            if (snap)
            {
                transform.SetPositionAndRotation(w, rot);
                _rb.position = w;
                _rb.rotation = rot;
            }
            else
            {
                _rb.MovePosition(w);
                _rb.MoveRotation(rot);
            }
        }

        void OnCollisionEnter(Collision c)
        {
            if (c.rigidbody == null) return;
            Vector3 d = transform.position - c.rigidbody.position;
            Vector2 dir = new Vector2(d.x, d.z);
            if (dir.sqrMagnitude < 1e-4f) return;
            _knockVel += dir.normalized * Mathf.Min(4f, c.relativeVelocity.magnitude * 0.7f);
        }
    }

    /// <summary>
    /// A floating power-up: a spinning cyan gem over a glowing ring on the water. The first race boat
    /// to come within 'radius' gets one <see cref="BoatBoost.Kick"/>; then it is gone (for every
    /// player) until <see cref="Respawn"/> on the race restart.
    /// </summary>
    public class BoostPickup : MonoBehaviour
    {
        public Vector2 position;
        public float kick = 3.5f;
        public float radius = 4f;

        const int RingSegments = 28;
        const float RingInner = 2.5f, RingOuter = 3.1f;
        static readonly Color RingColor = new Color(0.35f, 0.95f, 1f, 0.8f);

        GameObject _visual;
        Transform _gem;
        Mesh _ring;
        Vector2[] _ringXZ;
        Vector3[] _ringVerts;
        Color[] _ringColors;

        public bool Available { get; private set; }

        public static BoostPickup Create(BoostPickupSpec spec, Transform parent)
        {
            var root = new GameObject("Boost pickup");
            root.transform.SetParent(parent, false);
            root.transform.position = new Vector3(spec.position.x, 0f, spec.position.y);
            var p = root.AddComponent<BoostPickup>();
            p.position = spec.position;
            p.kick = spec.kick;
            p.radius = spec.radius;
            p.Build();
            return p;
        }

        void Build()
        {
            Available = true;
            _visual = new GameObject("Visual");
            _visual.transform.SetParent(transform, false);

            // gem: a cube stood on a corner
            var gem = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var c = gem.GetComponent<Collider>();
            if (c != null) Object.DestroyImmediate(c);
            gem.name = "Gem";
            gem.transform.SetParent(_visual.transform, false);
            gem.transform.localScale = new Vector3(1.1f, 1.1f, 1.1f);
            gem.GetComponent<MeshRenderer>().sharedMaterial = HazardMaterials.Solid(new Color(0.3f, 0.92f, 1f));
            _gem = gem.transform;

            // ring on the water (world-space mesh)
            var ringGo = new GameObject("Ring");
            ringGo.transform.SetParent(_visual.transform, false);
            ringGo.transform.position = Vector3.zero;
            int n = (RingSegments + 1) * 2;
            _ringXZ = new Vector2[n];
            _ringVerts = new Vector3[n];
            _ringColors = new Color[n];
            var tris = new int[RingSegments * 6];
            for (int i = 0; i <= RingSegments; i++)
            {
                float ang = 2f * Mathf.PI * i / RingSegments;
                Vector2 d = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
                _ringXZ[2 * i] = position + d * RingInner;
                _ringXZ[2 * i + 1] = position + d * RingOuter;
                if (i == RingSegments) break;
                int t = i * 6, v = 2 * i;
                tris[t] = v; tris[t + 1] = v + 1; tris[t + 2] = v + 2;
                tris[t + 3] = v + 1; tris[t + 4] = v + 3; tris[t + 5] = v + 2;
            }
            UpdateRing(0f);
            _ring = new Mesh { name = "PickupRing" };
            _ring.vertices = _ringVerts;
            _ring.colors = _ringColors;
            _ring.triangles = tris;
            _ring.bounds = new Bounds(new Vector3(position.x, 0f, position.y), new Vector3(8f, 10f, 8f));
            ringGo.AddComponent<MeshFilter>().sharedMesh = _ring;
            var mr = ringGo.AddComponent<MeshRenderer>();
            mr.sharedMaterial = HazardMaterials.Marker();
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            LateUpdate();
        }

        void UpdateRing(float time)
        {
            EnvironmentManager env = EnvironmentManager.Instance;
            float pulse = 0.55f + 0.45f * Mathf.Sin(time * 4f);
            Color col = new Color(RingColor.r, RingColor.g, RingColor.b, RingColor.a * pulse);
            for (int i = 0; i < _ringXZ.Length; i++)
            {
                Vector2 p = _ringXZ[i];
                float y = env != null ? env.GetWaterHeight(new Vector3(p.x, 0f, p.y)) : 0f;
                _ringVerts[i] = new Vector3(p.x, y + 0.1f, p.y);
                _ringColors[i] = col;
            }
        }

        void LateUpdate()
        {
            if (!Available || _ring == null) return;
            float t = Time.time;
            UpdateRing(t);
            _ring.vertices = _ringVerts;
            _ring.colors = _ringColors;
            EnvironmentManager env = EnvironmentManager.Instance;
            float h = env != null ? env.GetWaterHeight(transform.position) : 0f;
            _gem.position = new Vector3(position.x, h + 1.4f + 0.25f * Mathf.Sin(t * 2.2f), position.y);
            _gem.rotation = Quaternion.Euler(0f, t * 120f, 0f) * Quaternion.Euler(45f, 0f, 35.26f);
        }

        void FixedUpdate()
        {
            if (!Available) return;
            RaceManager race = RaceManager.Instance;
            if (race == null) return;
            foreach (RaceEntrant e in race.Entrants)
            {
                if (e.Boat == null) continue;
                Vector3 b = e.Boat.transform.position;
                if ((new Vector2(b.x, b.z) - position).sqrMagnitude > radius * radius) continue;
                BoatBoost boost = e.Boat.GetComponent<BoatBoost>();
                if (boost == null) boost = e.Boat.gameObject.AddComponent<BoatBoost>();
                boost.Kick(kick);
                Available = false;
                _visual.SetActive(false);
                if (race.logEvents) Debug.Log("RACE " + e.Name + " picked up a boost");
                return;
            }
        }

        /// <summary>Back on the water (race restart).</summary>
        public void Respawn()
        {
            Available = true;
            if (_visual != null) _visual.SetActive(true);
        }

        void OnDestroy()
        {
            if (_ring != null) Destroy(_ring);
        }
    }

    /// <summary>
    /// A motorboat on a fixed stadium-shaped loop (<see cref="NpcRouteSpec"/>). Kinematic: it does not
    /// react to anything and its position follows SimTime. A sailboat it hits gets one shove sideways
    /// out of its path, then the two pass through each other until they are apart again, so the
    /// motorboat never pins a boat to its bow.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class NpcBoat : MonoBehaviour
    {
        public NpcRouteSpec route;
        public float bowUpDeg = 3f;
        public float bumpSideSpeed = 3f;      // m/s sideways given to a boat it hits
        public float bumpCarry = 0.3f;        // fraction of the motorboat's speed passed on along its path
        public float ghostSeconds = 1.2f;     // minimum time the pair passes through each other

        readonly Dictionary<Sailboat, float> _ghostUntil = new Dictionary<Sailboat, float>();
        readonly List<Sailboat> _ghostDone = new List<Sailboat>();
        Vector3 _travel = Vector3.forward;

        Rigidbody _rb;
        BoatWake _wake;
        Vector2 _dir, _n;
        float _straight, _total;

        public Vector2 Position { get; private set; }
        public float HeadingDeg { get; private set; }

        public void Init(NpcRouteSpec spec)
        {
            route = spec;
            Vector2 ab = spec.b - spec.a;
            _straight = ab.magnitude;
            _dir = _straight > 1e-3f ? ab / _straight : Vector2.up;
            _n = RaceManager.RightOf(_dir);
            _total = 2f * _straight + 2f * Mathf.PI * spec.turnRadius;
        }

        void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _rb.isKinematic = true;
            _rb.interpolation = RigidbodyInterpolation.Interpolate;
        }

        void Start()
        {
            _wake = GetComponent<BoatWake>();
            Move(true);
        }

        void FixedUpdate()
        {
            Move(false);
            UpdateGhosts();
        }

        /// <summary>A new episode after SimTime went back to 0: solid for every boat again, placed where it is now.</summary>
        public void ResetEpisode()
        {
            foreach (var kv in _ghostUntil)
                if (kv.Key != null) SetIgnore(kv.Key, false);
            _ghostUntil.Clear();
            Move(true);
        }

        void OnCollisionEnter(Collision c) { Bump(c); }
        void OnCollisionStay(Collision c) { Bump(c); }

        // Shove the boat sideways, away from our path, and stop colliding with it for a while.
        void Bump(Collision c)
        {
            if (c.rigidbody == null) return;
            Sailboat boat = c.rigidbody.GetComponent<Sailboat>();
            if (boat == null || _ghostUntil.ContainsKey(boat)) return;
            Vector3 fwd = _travel;
            Vector3 right = Vector3.Cross(Vector3.up, fwd);
            Vector3 rel = boat.transform.position - transform.position;
            float side = Vector3.Dot(rel, right) >= 0f ? 1f : -1f;
            Vector3 v = boat.Body.linearVelocity;
            // cancel any velocity into our path, then push out to the side
            float into = Vector3.Dot(v, right) * side;
            Vector3 dv = right * side * (bumpSideSpeed - Mathf.Min(0f, into)) + fwd * (route.speed * bumpCarry);
            dv.y = 0f;
            boat.Body.AddForce(dv, ForceMode.VelocityChange);
            SetIgnore(boat, true);
            _ghostUntil[boat] = SimTime() + ghostSeconds;
        }

        // Solid again once the minimum time is over and the hulls are clear of each other.
        void UpdateGhosts()
        {
            if (_ghostUntil.Count == 0) return;
            _ghostDone.Clear();
            float now = SimTime();
            float clear = 6f * transform.localScale.x + 2f;
            foreach (var kv in _ghostUntil)
            {
                if (kv.Key == null) { _ghostDone.Add(kv.Key); continue; }
                if (now < kv.Value) continue;
                Vector3 d = kv.Key.transform.position - transform.position;
                d.y = 0f;
                if (d.magnitude > clear) _ghostDone.Add(kv.Key);
            }
            foreach (Sailboat b in _ghostDone)
            {
                if (b != null) SetIgnore(b, false);
                _ghostUntil.Remove(b);
            }
        }

        void SetIgnore(Sailboat boat, bool ignore)
        {
            Collider[] mine = GetComponentsInChildren<Collider>();
            foreach (Collider bc in boat.GetComponentsInChildren<Collider>())
                foreach (Collider mc in mine)
                    Physics.IgnoreCollision(bc, mc, ignore);
        }

        static float SimTime()
        {
            return EnvironmentManager.Instance != null ? EnvironmentManager.Instance.SimTime : Time.time;
        }

        /// <summary>Where it will be dt seconds from now (its loop is fixed, so this is exact).</summary>
        public Vector2 PredictPosition(float dt)
        {
            if (route == null) return Position;
            Vector2 p, t;
            Sample(route.startOffset + (SimTime() + dt) * route.speed, out p, out t);
            return p;
        }

        // Position and unit direction of travel at distance s along the loop.
        void Sample(float s, out Vector2 p, out Vector2 t)
        {
            float r = route.turnRadius;
            s = Mathf.Repeat(s, _total);
            if (s < _straight) { p = route.a + _n * r + _dir * s; t = _dir; return; }
            s -= _straight;
            float halfTurn = Mathf.PI * r;
            if (s < halfTurn) { Arc(route.b, _n, s / r, r, out p, out t); return; }
            s -= halfTurn;
            if (s < _straight) { p = route.b - _n * r - _dir * s; t = -_dir; return; }
            s -= _straight;
            Arc(route.a, -_n, s / r, r, out p, out t);
        }

        // counter-clockwise (seen from above) from radial start through angle 'turned' (rad)
        static void Arc(Vector2 centre, Vector2 start, float turned, float r, out Vector2 p, out Vector2 t)
        {
            float th = Mathf.Atan2(start.y, start.x) + turned;
            p = centre + new Vector2(Mathf.Cos(th), Mathf.Sin(th)) * r;
            t = new Vector2(-Mathf.Sin(th), Mathf.Cos(th));
        }

        void Move(bool snap)
        {
            if (route == null) return;
            EnvironmentManager env = EnvironmentManager.Instance;
            float time = env != null ? env.SimTime : 0f;
            Vector2 p, t;
            Sample(route.startOffset + time * route.speed, out p, out t);
            Position = p;
            HeadingDeg = Mathf.Repeat(Mathf.Atan2(t.x, t.y) * Mathf.Rad2Deg, 360f);
            Vector3 w = new Vector3(p.x, 0f, p.y);
            Vector3 n = Vector3.up;
            if (env != null)
            {
                w.y = env.GetWaterHeight(w) - 0.3f * transform.localScale.y;
                n = env.GetWaterNormal(w);
            }
            Quaternion rot = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(Vector3.up, n), 0.5f)
                * Quaternion.Euler(0f, HeadingDeg, 0f) * Quaternion.Euler(-bowUpDeg, 0f, 0f);
            if (snap)
            {
                transform.SetPositionAndRotation(w, rot);
                _rb.position = w;
                _rb.rotation = rot;
            }
            else
            {
                _rb.MovePosition(w);
                _rb.MoveRotation(rot);
            }
            _travel = new Vector3(t.x, 0f, t.y);
            if (_wake != null) _wake.externalVelocity = _travel * route.speed;
        }
    }

    static class HazardMaterials
    {
        static readonly Dictionary<Color, Material> Lit = new Dictionary<Color, Material>();
        static Material s_marker;

        public static Material Solid(Color c)
        {
            Material m;
            if (Lit.TryGetValue(c, out m) && m != null) return m;
            Shader sh = Shader.Find("Standard");
            if (sh == null) sh = Shader.Find("Legacy Shaders/Diffuse");
            m = new Material(sh) { color = c };
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.45f);
            Lit[c] = m;
            return m;
        }

        public static Material Marker()
        {
            if (s_marker != null) return s_marker;
            Shader sh = Shader.Find("SailSim/Marker");
            if (sh == null) sh = Shader.Find("Sprites/Default");
            s_marker = new Material(sh) { name = "SailSimHazardMarker" };
            return s_marker;
        }
    }

    /// <summary>Builds barrels, boost zones and motorboats for a race map.</summary>
    public static class HazardBuilder
    {
        static readonly Color BarrelRed = new Color(0.78f, 0.12f, 0.07f);
        static readonly Color BarrelBlue = new Color(0.1f, 0.25f, 0.65f);
        static readonly Color Dark = new Color(0.1f, 0.1f, 0.12f);
        static readonly Color Bottom = new Color(0.15f, 0.15f, 0.18f);
        static readonly Color Deck = new Color(0.86f, 0.84f, 0.78f);
        static readonly Color Glass = new Color(0.2f, 0.3f, 0.38f);

        static readonly Color Rock = new Color(0.36f, 0.34f, 0.33f);

        public static void Build(RaceMapDefinition map, Transform parent, List<FloatingBarrel> barrels,
            List<BoostPickup> pickups, List<NpcBoat> npcs, List<Vector3> rocks)
        {
            if (map.barrelFields != null)
                foreach (BarrelFieldSpec f in map.barrelFields) BuildField(f, parent, barrels);
            if (map.boostPickups != null)
                foreach (BoostPickupSpec p in map.boostPickups) pickups.Add(BoostPickup.Create(p, parent));
            if (map.npcRoutes != null)
                foreach (NpcRouteSpec r in map.npcRoutes) npcs.Add(CreateNpc(r, parent));
            if (map.rockClusters != null)
                foreach (RockClusterSpec c in map.rockClusters) BuildRocks(c, parent, rocks);
        }

        // Rocks awash: a weathered boulder per rock, wide under water, a low rounded top 1-4 m above the water, solid
        // (convex collider). rocks gets (x, z, waterline radius) per rock, for the minimap. The positions and waterline
        // rings are drawn as they always were (the same stream, in the same order); the shape above has its own.
        static void BuildRocks(RockClusterSpec spec, Transform parent, List<Vector3> rocks)
        {
            var rng = new System.Random(spec.seed);
            var placed = new List<Vector2>();
            for (int i = 0; i < spec.count; i++)
            {
                Vector2 p = spec.center;
                for (int attempt = 0; attempt < 20; attempt++)
                {
                    float ang = (float)rng.NextDouble() * Mathf.PI * 2f;
                    float d = Mathf.Sqrt((float)rng.NextDouble()) * spec.radius;
                    p = spec.center + new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * d;
                    bool clear = true;
                    foreach (Vector2 q in placed) if ((q - p).sqrMagnitude < 4f * 4f) { clear = false; break; }
                    if (clear) break;
                }
                placed.Add(p);
                float h = Mathf.Lerp(spec.minHeight, spec.maxHeight, (float)rng.NextDouble());
                float r = (0.7f + 0.12f * h) * (0.8f + 0.4f * (float)rng.NextDouble());
                int sides = 5 + rng.Next(3);
                Vector2 lean = new Vector2((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f) * (0.6f * r);
                float twist = (float)rng.NextDouble() * 360f;
                // the old spire took three rings of jitter from the stream: the waterline ring keeps its own, the others
                // are drawn and dropped, so the next rock lands where it always did
                var water = new float[sides];
                for (int k = 0; k < 3; k++)
                    for (int j = 0; j < sides; j++)
                    {
                        float v = 0.75f + 0.5f * (float)rng.NextDouble();
                        if (k == 1) water[j] = v;
                    }
                // the spec's height (4-13 m, the spires' scale) sets how tall the boulder is for its width
                float top = Mathf.Clamp(r * (0.45f + 0.07f * h), 0.8f, 4.5f);
                var shape = new System.Random(spec.seed * 7919 + i * 104729 + 17);
                GameObject go = Boulder(p, top, r, sides, water, lean * 0.3f, twist, shape, parent);
                go.name = "Rock " + i;
                GroundTruthTag.Add(go, GroundTruth.Class.Hazard, "rock-" + rocks.Count, "rock", "rock");
                rocks.Add(new Vector3(p.x, p.y, r));
            }
        }

        static GameObject Boulder(Vector2 p, float top, float r, int sides, float[] water, Vector2 lean, float twistDeg,
                                  System.Random rng, Transform parent)
        {
            // more facets round than the waterline ring has: the waterline ring is the old one, the rings above it are
            // drawn round it, narrowing to a broad, uneven top (a weathered rock, not a cone)
            int n = sides * 2;
            float[] ys = { -8f, 0f, 0.45f * top, 0.8f * top, top };
            float[] rs = { 1.5f, 1f, 0.92f, 0.68f, 0.32f };
            var rings = new Vector3[ys.Length][];
            float[] bump = new float[n];
            for (int j = 0; j < n; j++) bump[j] = 0.85f + 0.3f * (float)rng.NextDouble();
            for (int k = 0; k < ys.Length; k++)
            {
                rings[k] = new Vector3[n];
                float leanF = Mathf.Max(0f, ys[k]) / Mathf.Max(0.5f, top);
                float y0 = ys[k];
                for (int j = 0; j < n; j++)
                {
                    float ang = (twistDeg + 360f * j / n) * Mathf.Deg2Rad;
                    // the waterline: the old ring's jitter, between its corners
                    float wj = 0.5f * (water[(j / 2) % sides] + water[((j + 1) / 2) % sides]);
                    float jit = k <= 1 ? wj : bump[j] * (0.9f + 0.2f * (float)rng.NextDouble());
                    float rr = r * rs[k] * jit;
                    float y = k >= 2 ? y0 * (0.85f + 0.3f * (float)rng.NextDouble()) : y0;
                    rings[k][j] = new Vector3(Mathf.Cos(ang) * rr + lean.x * leanF, y, Mathf.Sin(ang) * rr + lean.y * leanF);
                }
            }
            Vector3 cap = new Vector3(lean.x, top * 1.06f, lean.y);

            var verts = new List<Vector3>();
            var tris = new List<int>();
            System.Action<Vector3, Vector3, Vector3> tri = (a, b, c) =>
            {
                int i0 = verts.Count;
                verts.Add(a); verts.Add(b); verts.Add(c);   // own vertices per face: faceted look
                tris.Add(i0); tris.Add(i0 + 1); tris.Add(i0 + 2);
            };
            for (int k = 0; k + 1 < ys.Length; k++)
                for (int j = 0; j < n; j++)
                {
                    int jn = (j + 1) % n;
                    tri(rings[k][j], rings[k + 1][j], rings[k][jn]);
                    tri(rings[k][jn], rings[k + 1][j], rings[k + 1][jn]);
                }
            int last = ys.Length - 1;
            for (int j = 0; j < n; j++) tri(rings[last][j], cap, rings[last][(j + 1) % n]);

            var mesh = new Mesh { name = "Rock" };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            var go = new GameObject("Rock");
            go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(p.x, 0f, p.y);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = HazardMaterials.Solid(Rock);
            var col = go.AddComponent<MeshCollider>();
            col.sharedMesh = mesh;
            col.convex = true;
            return go;
        }

        static void BuildField(BarrelFieldSpec f, Transform parent, List<FloatingBarrel> barrels)
        {
            var rng = new System.Random(f.seed);
            float a = f.axisDeg * Mathf.Deg2Rad;
            Vector2 along = new Vector2(Mathf.Sin(a), Mathf.Cos(a));
            Vector2 across = RaceManager.RightOf(along);
            int rows = Mathf.Max(1, Mathf.RoundToInt(f.depth / f.spacing) + 1);
            int cols = Mathf.Max(1, Mathf.RoundToInt(f.across / f.spacing) + 1);
            for (int r = 0; r < rows; r++)
            {
                float y = -f.depth * 0.5f + (rows > 1 ? f.depth * r / (rows - 1) : 0f);
                float stagger = (r % 2 == 1) ? f.spacing * 0.5f : 0f;   // staggered rows: no straight lanes
                for (int c = 0; c < cols; c++)
                {
                    float x = -f.across * 0.5f + c * f.spacing + stagger;
                    double keep = rng.NextDouble();
                    float jx = ((float)rng.NextDouble() * 2f - 1f) * f.jitter * f.spacing;
                    float jy = ((float)rng.NextDouble() * 2f - 1f) * f.jitter * f.spacing;
                    float ph = (float)rng.NextDouble() * Mathf.PI * 2f;
                    bool blue = rng.NextDouble() < 0.3;
                    if (keep > f.fill || x > f.across * 0.5f + 0.1f) continue;
                    Vector2 p = f.center + across * (x + jx) + along * (y + jy);
                    barrels.Add(CreateBarrel(p, ph, f.driftRadius, blue ? BarrelBlue : BarrelRed, parent));
                }
            }
        }

        // How each barrel floats: most lie on their side (half under), some are tipped over, a few
        // float upright. Drawn from the barrel's own phase, so the field layout does not change.
        static FloatingBarrel CreateBarrel(Vector2 p, float phase, float driftRadius, Color color, Transform parent)
        {
            var rng = new System.Random(Mathf.RoundToInt(phase * 100000f) ^ (Mathf.RoundToInt(p.x * 13f) * 7919) ^ Mathf.RoundToInt(p.y * 17f));
            float kind = (float)rng.NextDouble();
            Quaternion pose;
            float draft, rollAmp;
            if (kind < 0.6f)
            {
                pose = Quaternion.Euler(90f + ((float)rng.NextDouble() - 0.5f) * 16f, 0f, 0f);   // lying, a little bow-down / up
                draft = 0.08f + 0.06f * (float)rng.NextDouble();
                rollAmp = 8f + 10f * (float)rng.NextDouble();
            }
            else if (kind < 0.85f)
            {
                pose = Quaternion.Euler(30f + 30f * (float)rng.NextDouble(), 0f, 0f);             // tipped over, one end up
                draft = 0.2f + 0.1f * (float)rng.NextDouble();
                rollAmp = 4f + 6f * (float)rng.NextDouble();
            }
            else
            {
                pose = Quaternion.Euler(((float)rng.NextDouble() - 0.5f) * 14f, 0f, 0f);          // upright, a third out
                draft = 0.18f + 0.08f * (float)rng.NextDouble();
                rollAmp = 3f;
            }

            var root = new GameObject("Barrel");
            root.transform.SetParent(parent, false);
            root.transform.position = new Vector3(p.x, 0f, p.y);
            root.AddComponent<Rigidbody>().isKinematic = true;
            var col = root.AddComponent<CapsuleCollider>();
            col.direction = 1;                    // along the barrel's axis (local Y)
            col.center = Vector3.zero;
            col.radius = BarrelMesh.Radius + 0.03f;
            col.height = 2f * BarrelMesh.HalfHeight;

            var body = new GameObject("Drum");
            body.transform.SetParent(root.transform, false);
            body.AddComponent<MeshFilter>().sharedMesh = BarrelMesh.Get(color, rng.Next(BarrelMesh.Variants), color == BarrelRed);
            body.AddComponent<MeshRenderer>().sharedMaterial = BarrelMesh.SharedMaterial();

            var b = root.AddComponent<FloatingBarrel>();
            b.anchor = p;
            b.phase = phase;
            b.driftRadius = driftRadius;
            b.driftPeriod = 25f + 15f * Mathf.Repeat(phase * 1.7f, 1f);
            b.pose = pose;
            b.draft = draft;
            b.rollAmp = rollAmp;
            b.yawRate = (rng.NextDouble() < 0.5 ? -1f : 1f) * (3f + 9f * (float)rng.NextDouble());
            return b;
        }

        static NpcBoat CreateNpc(NpcRouteSpec spec, Transform parent)
        {
            var root = new GameObject("NPC " + spec.name);
            root.transform.SetParent(parent, false);
            root.transform.localScale = Vector3.one * Mathf.Max(0.2f, spec.scale);
            root.AddComponent<Rigidbody>().isKinematic = true;
            var box = root.AddComponent<BoxCollider>();
            box.center = new Vector3(0f, 0.3f, 0f);
            box.size = new Vector3(2f, 1.3f, 5.6f);

            var visuals = new GameObject("Visuals").transform;
            visuals.SetParent(root.transform, false);
            visuals.localScale = new Vector3(0.85f, 0.85f, 0.85f);
            Material hull = HazardMaterials.Solid(spec.hull);
            var hullGo = new GameObject("Hull");
            hullGo.transform.SetParent(visuals, false);
            hullGo.AddComponent<MeshFilter>().sharedMesh = HullMeshBuilder.BuildHull();
            hullGo.AddComponent<MeshRenderer>().sharedMaterials = new[]
                { HazardMaterials.Solid(Bottom), HazardMaterials.Solid(spec.stripe), hull, hull };
            var deckGo = new GameObject("Deck");
            deckGo.transform.SetParent(visuals, false);
            deckGo.AddComponent<MeshFilter>().sharedMesh = HullMeshBuilder.BuildDeck();
            deckGo.AddComponent<MeshRenderer>().sharedMaterial = HazardMaterials.Solid(Deck);

            float deckY = HullShape.SheerY(HullShape.T(0f));
            Prim(PrimitiveType.Cube, visuals, new Vector3(0f, deckY + 0.35f, 0.2f), new Vector3(1.4f, 0.7f, 1.3f), spec.hull);
            Prim(PrimitiveType.Cube, visuals, new Vector3(0f, deckY + 0.85f, 0.75f), new Vector3(1.35f, 0.45f, 0.06f), Glass,
                Quaternion.Euler(-30f, 0f, 0f));
            Prim(PrimitiveType.Cube, visuals, new Vector3(0f, deckY + 0.25f, -3.2f), new Vector3(0.45f, 1f, 0.55f), Dark);

            // under way (KVR rule 23): a masthead light over 225 deg ahead, side lights over 112.5 deg each, a stern light
            // over 135 deg; a pilot vessel shows white over red all round instead of the masthead light (rule 29)
            Prim(PrimitiveType.Cube, visuals, new Vector3(0f, deckY + 1.3f, -0.2f), new Vector3(0.07f, 1.2f, 0.07f), Deck);
            var lamps = new LampKit();
            if (spec.pilot)
            {
                lamps.Lamp(new Vector3(0f, deckY + 2f, -0.2f), Lamps.White, 0.6f, LightRhythm.Fixed);
                lamps.Lamp(new Vector3(0f, deckY + 1.5f, -0.2f), Lamps.Red, 0.6f, LightRhythm.Fixed);
            }
            else lamps.Sector(new Vector3(0f, deckY + 2f, -0.2f), Lamps.White, 0.6f, 0f, 225f);
            lamps.Sector(new Vector3(0.76f, deckY + 0.6f, 0.5f), Lamps.Green, 0.5f, 56.25f, 112.5f);
            lamps.Sector(new Vector3(-0.76f, deckY + 0.6f, 0.5f), Lamps.Red, 0.5f, -56.25f, 112.5f);
            lamps.Sector(new Vector3(0f, deckY + 0.85f, -3.2f), Lamps.White, 0.5f, 180f, 135f);
            lamps.Emit(visuals);

            var wake = root.AddComponent<BoatWake>();
            wake.writeWaterRidge = false;

            var npc = root.AddComponent<NpcBoat>();
            npc.Init(spec);
            return npc;
        }

        static void Prim(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Color color)
        {
            Prim(type, parent, pos, scale, color, Quaternion.identity);
        }

        static void Prim(PrimitiveType type, Transform parent, Vector3 pos, Vector3 scale, Color color, Quaternion rot)
        {
            var go = GameObject.CreatePrimitive(type);
            var c = go.GetComponent<Collider>();
            if (c != null) Object.DestroyImmediate(c);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.transform.localScale = scale;
            go.GetComponent<MeshRenderer>().sharedMaterial = HazardMaterials.Solid(color);
        }
    }
}
