using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SailSim
{
    /// <summary>
    /// The waves a boat makes, by linear deep-water theory. A moving hull presses on the water all along its track; every
    /// short stretch of the track sends out a ring of waves in which each wavelength travels at its own speed, and the sum of
    /// all rings is the wake. So the feathered diverging waves, the transverse waves across the track, the 19.5 degree wedge,
    /// wavelengths that grow with the speed, bent wakes in turns and waves that run on after the boat has stopped all come out
    /// of the one formula (<see cref="Evaluate"/>), and wakes of several boats cross and add up.
    ///
    /// The track is recorded on the simulation clock (FixedUpdate), so the waves are deterministic. They lift buoys, moored
    /// boats, NPC boats and other sailboats through <see cref="Rise"/> (a boat does not feel its own: its wave drag has that).
    /// For the picture the same sum is baked per boat into a tile of a texture (SailSimWakeBake.shader: height, slope, foam)
    /// that SailSim/Water displaces and shades its surface with. <see cref="Evaluate"/> must match that shader.
    /// </summary>
    [DefaultExecutionOrder(-90)]    // after the clock (EnvironmentManager), before anything that floats
    public class BoatWake : MonoBehaviour
    {
        /// <summary>Whether wakes lift floating things and other boats. The picture shows them either way.</summary>
        public static bool affectsFloating = true;

        /// <summary>Velocity used when there is no Sailboat on this object (e.g. kinematic NPC boats).</summary>
        public Vector3 externalVelocity;

        [Tooltip("Waterline length and beam of the hull (m).")]
        public float length = 6f, beam = 2f;
        [Tooltip("Water the hull displaces (m3): how strongly it presses on the water.")]
        public float displacement = 1f;
        [Tooltip("Height of the waves relative to the theory (1 = as computed).")]
        public float waveGain = 1.5f;
        [Tooltip("Foam in the churned water behind the hull, 0..1.")]
        public float foam = 0.9f;

        /// <summary>Points of the track summed up; must match SailSimWakeBake.shader.</summary>
        public const int Nodes = 72;
        /// <summary>s: how long a stretch of the track goes on making waves.</summary>
        public const float Lifetime = 26f;
        const float AgeScale = 8f;          // the points lie closer together on the young part of the track
        const float SampleGap = 0.1f;       // s between recorded positions
        const float G = 9.81f;

        struct Sample { public float t; public Vector2 p, v; }

        readonly List<Sample> _track = new List<Sample>();
        int _first;                         // expired samples before this one (trimmed now and then)
        Sample _head;
        bool _haveHead;
        Sailboat _boat;

        // the track at the fixed ages: (x, z, age, strength) and (vx, vz, dt, foam)
        sealed class NodeSet
        {
            public readonly Vector4[] a = new Vector4[Nodes], b = new Vector4[Nodes];
            public Rect box;                // everything the waves reach
            public bool any;
        }
        readonly NodeSet _sim = new NodeSet(), _pic = new NodeSet();

        static readonly float[] s_age = new float[Nodes], s_dt = new float[Nodes];
        static readonly List<BoatWake> s_all = new List<BoatWake>();

        static BoatWake()
        {
            float c = AgeScale * Mathf.Log(1f + Lifetime / AgeScale) / Nodes;
            for (int i = 0; i < Nodes; i++)
            {
                float a0 = AgeScale * (Mathf.Exp(c * i / AgeScale) - 1f), a1 = AgeScale * (Mathf.Exp(c * (i + 1) / AgeScale) - 1f);
                s_age[i] = 0.5f * (a0 + a1);
                s_dt[i] = a1 - a0;
            }
        }

        void Awake() { _boat = GetComponent<Sailboat>(); }

        void OnEnable()
        {
            if (!s_all.Contains(this)) s_all.Add(this);
            Clear();
        }

        void OnDisable() { s_all.Remove(this); }

        public void Clear()
        {
            _track.Clear();
            _first = 0;
            _haveHead = false;
            _sim.any = _pic.any = false;
        }

        // ------------------------------------------------------------------ the track

        void FixedUpdate()
        {
            EnvironmentManager env = EnvironmentManager.Instance;
            float t = env != null ? env.SimTime : Time.fixedTime;
            Rigidbody rb = _boat != null ? _boat.Body : null;
            Vector3 p3 = rb != null ? rb.position : transform.position;
            Vector3 v3 = rb != null ? rb.linearVelocity : externalVelocity;
            Vector2 p = new Vector2(p3.x, p3.z), v = new Vector2(v3.x, v3.z);
            // a new episode or a boat put somewhere else: the old waves are gone
            if (_haveHead && (t < _head.t || (p - _head.p).sqrMagnitude > 25f)) Clear();
            if (_boat != null && _boat.IsCapsized) v = Vector2.zero;
            _head = new Sample { t = t, p = p, v = v };
            _haveHead = true;
            if (_track.Count == 0 || t - _track[_track.Count - 1].t >= SampleGap - 1e-4f) _track.Add(_head);
            while (_first < _track.Count && t - _track[_first].t > Lifetime + 1f) _first++;
            if (_first > 256) { _track.RemoveRange(0, _first); _first = 0; }
            Fill(_sim, t);
        }

        /// <summary>The track at the fixed ages before time t.</summary>
        void Fill(NodeSet s, float t)
        {
            s.any = false;
            float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
            int i = _track.Count - 1;
            Sample newer = _head;
            for (int j = 0; j < Nodes; j++)
            {
                float want = t - s_age[j];
                while (i >= _first && _track[i].t > want) { newer = _track[i]; i--; }
                if (!_haveHead || (i < _first && want < newer.t))
                {
                    s.a[j] = new Vector4(_head.p.x, _head.p.y, s_age[j], 0f);
                    s.b[j] = new Vector4(0f, 0f, s_dt[j], 0f);
                    continue;
                }
                Sample o = i >= _first ? _track[i] : newer;
                float span = newer.t - o.t, k = span > 1e-5f ? (want - o.t) / span : 1f;
                Vector2 p, v;
                if (k > 1f) { v = newer.v; p = newer.p + v * (want - newer.t); }      // between the last step and the picture
                else { v = Vector2.Lerp(o.v, newer.v, k); p = Vector2.Lerp(o.p, newer.p, k); }
                float speed = v.magnitude;
                float end = 1f - Mathf.SmoothStep(0f, 1f, (s_age[j] - 0.6f * Lifetime) / (0.4f * Lifetime));
                float on = Mathf.SmoothStep(0f, 1f, (speed - 0.3f) / 0.7f);
                float strength = waveGain * displacement * 0.705f * s_dt[j] * on * end;
                // the churned strip: starts at the transom, gone after about 14 s
                float fa = foam * Mathf.SmoothStep(0f, 1f, (speed - 0.4f) / 3f) * Mathf.Exp(-s_age[j] / 5f);
                s.a[j] = new Vector4(p.x, p.y, s_age[j], strength);
                s.b[j] = new Vector4(v.x, v.y, s_dt[j], fa);
                if (strength <= 0f) continue;
                s.any = true;
                float r = 0.36f * speed * s_age[j] + length;
                x0 = Mathf.Min(x0, p.x - r); x1 = Mathf.Max(x1, p.x + r);
                z0 = Mathf.Min(z0, p.y - r); z1 = Mathf.Max(z1, p.y + r);
            }
            if (s.any) s.box = Rect.MinMaxRect(x0, z0, x1, z1);
        }

        // ------------------------------------------------------------------ the waves

        /// <summary>
        /// Height and slope of this boat's waves at a point. For each stretch of the track (age a, distance r) the ring's
        /// local wave number is k = g a^2 / 4 r^2 and its phase g a^2 / 4 r (Cauchy and Poisson's solution for a push on deep
        /// water); the hull, a smooth patch of pressure, makes no waves much shorter than itself; and where the phase turns so
        /// fast from one stretch to the next that they would cancel, they are left out.
        /// </summary>
        float Evaluate(NodeSet s, float x, float z, out float gx, out float gz)
        {
            gx = gz = 0f;
            if (!s.any || x < s.box.xMin || x > s.box.xMax || z < s.box.yMin || z > s.box.yMax) return 0f;
            float h = 0f, sl = 0.24f * length, sb = 0.2f * beam;
            float cut = 0.6f * Mathf.Max(0.1f, s.box.width / TilePixels);
            for (int j = 0; j < Nodes; j++)
            {
                Vector4 a = s.a[j];
                if (a.w <= 0f) continue;
                Vector4 b = s.b[j];
                float dx = x - a.x, dz = z - a.y;
                float r = Mathf.Sqrt(dx * dx + dz * dz + 0.01f);
                dx /= r; dz /= r;
                float k = G * a.z * a.z / (4f * r * r), om = G * a.z / (2f * r);
                float along = dx * b.x + dz * b.y, sp2 = b.x * b.x + b.y * b.y, c2 = along * along / Mathf.Max(sp2, 1e-4f);
                float q = (om - k * along) * b.z;
                float e = 0.35f * q * q + 0.5f * k * k * (sl * sl * c2 + sb * sb * (1f - c2) + cut * cut);
                if (e > 12f) continue;
                float amp = a.w * k * Mathf.Sqrt(k) / r * Mathf.Exp(-e), ph = k * r;
                h -= amp * Mathf.Sin(ph);
                float d = amp * k * Mathf.Cos(ph);
                gx += d * dx; gz += d * dz;
            }
            // the picture's tile fades out at its rim, and so do the waves
            float f = Rim(x - s.box.xMin, s.box.width) * Rim(s.box.xMax - x, s.box.width) * Rim(z - s.box.yMin, s.box.height) * Rim(s.box.yMax - z, s.box.height);
            gx *= f; gz *= f;
            return h * f;
        }

        static float Rim(float d, float size) { return Mathf.Clamp01(d / (0.06f * size)); }

        /// <summary>
        /// How far the wakes of all boats but one (null: of all) lift the water at a point (m), with the slope. On the
        /// simulation clock, for things that float.
        /// </summary>
        public static float Rise(float x, float z, BoatWake except, out float gx, out float gz)
        {
            float h = 0f;
            gx = gz = 0f;
            if (!affectsFloating) return 0f;
            for (int i = 0; i < s_all.Count; i++)
            {
                BoatWake w = s_all[i];
                if (w == null || w == except) continue;
                float ax, az;
                h += w.Evaluate(w._sim, x, z, out ax, out az);
                gx += ax; gz += az;
            }
            return h;
        }

        /// <summary>Adds the wakes to the water height and normal something floats on.</summary>
        public static void Float(Vector3 at, BoatWake except, ref float height, ref Vector3 normal)
        {
            float gx, gz;
            height += Rise(at.x, at.z, except, out gx, out gz);
            if (gx != 0f || gz != 0f) normal = (normal + new Vector3(-gx, 0f, -gz)).normalized;
        }

        // ------------------------------------------------------------------ the picture

        /// <summary>Boats whose waves are drawn at once: tiles of the texture. Must match SailSimWakes.cginc.</summary>
        public const int TilesX = 4, TilesY = 2, Tiles = TilesX * TilesY;
        const int TilePixels = 256;

        static readonly int IdTex = Shader.PropertyToID("_SailSimWakeTex");
        static readonly int IdRect = Shader.PropertyToID("_SailSimWakeRect");
        static readonly int IdCount = Shader.PropertyToID("_SailSimWakeCount");
        static readonly int IdA = Shader.PropertyToID("_NodeA"), IdB = Shader.PropertyToID("_NodeB");
        static readonly int IdTile = Shader.PropertyToID("_Tile"), IdBox = Shader.PropertyToID("_Box"), IdHull = Shader.PropertyToID("_Hull");
        static readonly int IdClock = Shader.PropertyToID("_SailSimTime");

        static RenderTexture s_rt;
        static Material s_mat;
        static Mesh s_quad;
        static CommandBuffer s_cmd;
        static MaterialPropertyBlock[] s_blocks;
        static bool s_failed;
        static readonly Vector4[] s_rects = new Vector4[Tiles];
        static readonly List<BoatWake> s_near = new List<BoatWake>(), s_baked = new List<BoatWake>();
        static float s_bakedAt = float.NaN;
        static int s_bakedFrame = -1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            s_all.Clear(); s_near.Clear(); s_baked.Clear();
            s_bakedAt = float.NaN; s_bakedFrame = -1; s_failed = false;
            affectsFloating = true;
        }

        static bool Prepare()
        {
            if (s_failed) return false;
            if (s_mat == null)
            {
                Shader sh = Shader.Find("Hidden/SailSim/WakeBake");
                if (sh == null || !sh.isSupported || SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null
                    || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf))
                {
                    s_failed = true;
                    return false;
                }
                s_mat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
                s_quad = new Mesh { name = "SailSimWakeTile", hideFlags = HideFlags.HideAndDontSave };
                s_quad.vertices = new[] { new Vector3(0f, 0f), new Vector3(0f, 1f), new Vector3(1f, 0f), new Vector3(1f, 1f) };
                s_quad.triangles = new[] { 0, 1, 2, 2, 1, 3 };
                s_cmd = new CommandBuffer { name = "SailSim wakes" };
                s_blocks = new MaterialPropertyBlock[Tiles];
                for (int i = 0; i < Tiles; i++) s_blocks[i] = new MaterialPropertyBlock();
            }
            if (s_rt == null)
                s_rt = new RenderTexture(TilePixels * TilesX, TilePixels * TilesY, 0, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
                    { name = "SailSimWakes", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            if (!s_rt.IsCreated()) { s_rt.Create(); s_bakedAt = float.NaN; }
            return true;
        }

        /// <summary>
        /// The waves of the boats nearest a camera into the texture the water shaders read, at the time they draw. Called
        /// before a camera draws the water; does nothing if they are there already.
        /// </summary>
        public static void PushNearest(Vector3 cam)
        {
            if (!WaterQuality.allWakes || !Prepare()) { Shader.SetGlobalFloat(IdCount, 0f); return; }
            Vector2 c = new Vector2(cam.x, cam.z);
            s_near.Clear();
            foreach (BoatWake w in s_all)
                if (w != null && w._sim.any && Away(w, c) < 700f) s_near.Add(w);
            if (s_near.Count > Tiles)
            {
                s_near.Sort((a, b) => Away(a, c).CompareTo(Away(b, c)));
                s_near.RemoveRange(Tiles, s_near.Count - Tiles);
            }
            float t = Shader.GetGlobalFloat(IdClock);
            bool same = t == s_bakedAt && Time.frameCount == s_bakedFrame && s_near.Count == s_baked.Count;
            for (int i = 0; same && i < s_near.Count; i++) same = s_baked.Contains(s_near[i]);
            if (same) return;
            s_bakedAt = t; s_bakedFrame = Time.frameCount;
            s_baked.Clear(); s_baked.AddRange(s_near);

            s_cmd.Clear();
            s_cmd.SetRenderTarget(s_rt);
            s_cmd.ClearRenderTarget(false, true, Color.clear);
            int n = 0;
            foreach (BoatWake w in s_near)
            {
                w.Fill(w._pic, Mathf.Clamp(t, w._head.t, w._head.t + 0.1f));
                if (!w._pic.any) continue;
                // a square round the waves in steps of size, on whole pixels, so that the picture of them does not swim
                Rect b = w._pic.box;
                float size = 16f;
                while (size < Mathf.Max(b.width, b.height)) size *= 1.25f;
                float px = size / TilePixels;
                Vector2 lo = b.center - 0.5f * size * Vector2.one;
                lo = new Vector2(Mathf.Round(lo.x / px) * px, Mathf.Round(lo.y / px) * px);
                s_rects[n] = new Vector4(lo.x, lo.y, 1f / size, px);
                MaterialPropertyBlock mb = s_blocks[n];
                mb.SetVectorArray(IdA, w._pic.a);
                mb.SetVectorArray(IdB, w._pic.b);
                mb.SetVector(IdTile, new Vector4(n % TilesX, n / TilesX, 1f / TilesX, 1f / TilesY));
                mb.SetVector(IdBox, new Vector4(lo.x, lo.y, size, px));
                mb.SetVector(IdHull, new Vector4(0.24f * w.length, 0.2f * w.beam, 0.5f * w.length, 0.3f * w.beam));
                s_cmd.DrawMesh(s_quad, Matrix4x4.identity, s_mat, 0, 0, mb);
                n++;
            }
            RenderTexture was = RenderTexture.active;
            Graphics.ExecuteCommandBuffer(s_cmd);
            RenderTexture.active = was;
            for (int i = n; i < Tiles; i++) s_rects[i] = Vector4.zero;
            Shader.SetGlobalTexture(IdTex, s_rt);
            Shader.SetGlobalVectorArray(IdRect, s_rects);
            Shader.SetGlobalFloat(IdCount, n);
        }

        static float Away(BoatWake w, Vector2 c) { return (w._head.p - c).magnitude; }
    }
}
