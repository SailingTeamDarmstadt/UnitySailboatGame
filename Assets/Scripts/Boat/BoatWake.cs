using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SailSim
{
    /// <summary>
    /// The waves a boat makes, by linear deep-water theory. A moving hull pushes water aside at its bow and lets it close in
    /// again at its stern, so each end sends out rings of waves all along the track, the stern's the other way up. In a ring
    /// each wavelength travels at its own speed, and the sum of all rings is the wake: a bow wave and a stern wave, which
    /// strengthen or weaken each other with the speed. So the crest at the stem, the feathered diverging waves, the transverse waves across the track, the 19.5 degree wedge,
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
        public float waveGain = 2.2f;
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

        // the track at the fixed ages: (x, z, age, strength) and (vx, vz, dt, foam);
        // the hollow right at the stern: (x, z, along x, z) and (height, 1 / length^2, 1 / width^2, 0); and the bow wave:
        // (stem x, z, along x, z), (height, spread per m aft, m aft of its top, m it lasts) and (width, half gap at the stem, how much it breaks 0-1, 0)
        sealed class NodeSet
        {
            public readonly Vector4[] a = new Vector4[Nodes], b = new Vector4[Nodes];
            public Vector4 hollowAt, hollow, bowAt, bow, bowSize;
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
            s.hollowAt = s.hollow = s.bowAt = s.bow = Vector4.zero;
            s.bowSize = Vector4.one;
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
                // water set aside per second = speed x largest cross section (displacement / 0.62 length)
                float strength = waveGain * 0.2251f * speed * Section * s_dt[j] * on * end;
                if (j == 0) SetEnds(s, p + v * s_age[0], v, speed, on);
                // the churned strip: starts at the transom, gone after about 14 s
                float fa = foam * Mathf.SmoothStep(0f, 1f, (speed - 0.4f) / 3f) * Mathf.Exp(-s_age[j] / 5f);
                s.a[j] = new Vector4(p.x, p.y, s_age[j], strength);
                s.b[j] = new Vector4(v.x, v.y, s_dt[j], fa);
                if (strength <= 0f) continue;
                s.any = true;
                float r = 0.36f * speed * s_age[j] + 1.4f * length;
                x0 = Mathf.Min(x0, p.x - r); x1 = Mathf.Max(x1, p.x + r);
                z0 = Mathf.Min(z0, p.y - r); z1 = Mathf.Max(z1, p.y + r);
            }
            if (s.any) s.box = Rect.MinMaxRect(x0, z0, x1, z1);
        }

        // the shape of the hull as the waves know it: each end a smooth patch this far from the middle, so long, wide and deep
        float Section { get { return displacement / (0.62f * length); } }
        float EndAt { get { return 0.42f * length; } }
        float EndLong { get { return 0.09f * length; } }
        float EndWide { get { return 0.2f * beam; } }
        float EndDeep { get { return 0.06f * beam; } }

        /// <summary>
        /// What the rings leave out close to the hull. At the stern the water that has just closed in is not a wave yet: a
        /// hollow. At the bow it piles up along both sides, much steeper than linear waves, and breaks: height and place of
        /// that crest after the measurements summed up by Noblesse et al. (2008, "Simple analytical relations for ship bow
        /// waves"), height = 2.2 / (1 + F) tan a / cos a U^2 / g and distance from the stem = 1.1 / (1 + F) U^2 / g, with
        /// F = U / sqrt(g draft) and a the half angle of the bow. A fast boat rises on it: the crest is capped and starts further aft.
        /// </summary>
        void SetEnds(NodeSet s, Vector2 p, Vector2 v, float speed, float on)
        {
            if (on <= 0f) return;
            Vector2 u = v / speed;
            float tau = 0.6f * Mathf.Sqrt((EndLong + EndWide + EndDeep) / G), back = speed * tau;
            float l = Mathf.Sqrt(EndLong * EndLong + 0.16f * back * back) + EndDeep, w = EndWide + EndDeep;
            Vector2 stern = p - (EndAt + 0.5f * back) * u;
            s.hollowAt = new Vector4(stern.x, stern.y, u.x, u.y);
            s.hollow = new Vector4(-waveGain * speed * Section * on * tau / (2f * Mathf.PI * l * w), 1f / (l * l), 1f / (w * w), 0f);

            const float bluntness = 0.387f;         // tan a / cos a at 20 degrees
            float f = 1f / (1f + speed / Mathf.Sqrt(G * 0.17f * beam)), uu = speed * speed / G;
            float froude = speed / Mathf.Sqrt(G * length), plane = Mathf.SmoothStep(0f, 1f, (froude - 0.6f) / 0.8f);
            float up = Mathf.Min(2.2f * f * bluntness * uu, 0.2f * beam);
            Vector2 stem = p + (0.46f - 0.4f * plane) * length * u;
            s.bowAt = new Vector4(stem.x, stem.y, u.x, u.y);
            s.bow = new Vector4(up * on, 0.5f / Mathf.Max(1f, 1.2f * froude), 0.4f + Mathf.Min(1.1f * f * uu, 0.2f * length), 1.2f * length);
            s.bowSize = new Vector4(0.18f * beam, beam * (0.12f + 0.35f * plane), Mathf.SmoothStep(0f, 1f, (up - 0.08f) / 0.3f) * on, 0f);
        }

        // height of the bow wave at a point so far aft of the stem and out to the side; the same in SailSimWakes.cginc
        static float BowWave(float aft, float side, Vector4 bow, Vector4 size)
        {
            float rise = Mathf.SmoothStep(0f, 1f, (aft + 0.35f) / (bow.z + 0.35f));
            float lasts = Mathf.Exp(-Mathf.Max(0f, aft - bow.z) / bow.w);
            float d = (Mathf.Abs(side) - size.y - Mathf.Max(0f, aft) * bow.y) / (size.x * (1f + 0.12f * Mathf.Max(0f, aft)));
            if (d < 0f) d *= 0.6f;                  // steep in front, long behind
            return bow.x * rise * lasts * Mathf.Exp(-0.5f * d * d);
        }

        // ------------------------------------------------------------------ the waves

        /// <summary>
        /// Height and slope of this boat's waves at a point. For each stretch of the track (age a, distance r from where the
        /// bow or the stern was) the ring's local wave number is k = g a^2 / 4 r^2 and its phase g a^2 / 4 r (Cauchy and
        /// Poisson's solution for water let go on the deep sea); an end of the hull, a smooth patch, makes no waves much
        /// shorter than itself; and where the phase turns so fast from one stretch to the next that they would cancel, they
        /// are left out. Checked against the exact sum over all wavelengths: 0.95 to 0.97 correlated from 4 to 12 kn.
        /// </summary>
        float Evaluate(NodeSet s, float x, float z, out float gx, out float gz)
        {
            gx = gz = 0f;
            if (!s.any || x < s.box.xMin || x > s.box.xMax || z < s.box.yMin || z > s.box.yMax) return 0f;
            float h = 0f, sl = EndLong, sb = EndWide, deep = EndDeep, at = EndAt;
            float cut = 0.6f * Mathf.Max(0.1f, s.box.width / TilePixels);
            for (int j = 0; j < Nodes; j++)
            {
                Vector4 a = s.a[j];
                if (a.w <= 0f) continue;
                Vector4 b = s.b[j];
                float sp2 = Mathf.Max(b.x * b.x + b.y * b.y, 1e-4f), sp = Mathf.Sqrt(sp2);
                for (int end = 1; end >= -1; end -= 2)
                {
                    float dx = x - a.x - end * at * b.x / sp, dz = z - a.y - end * at * b.y / sp;
                    float r = Mathf.Sqrt(dx * dx + dz * dz + 0.01f);
                    dx /= r; dz /= r;
                    float k = G * a.z * a.z / (4f * r * r), om = G * a.z / (2f * r);
                    float along = dx * b.x + dz * b.y, c2 = along * along / sp2;
                    float q = (om - k * along) * b.z;
                    float e = 0.35f * q * q + 0.5f * k * k * (sl * sl * c2 + sb * sb * (1f - c2) + cut * cut) + k * deep;
                    if (e > 12f) continue;
                    float ph = k * r, amp = end * a.w * k / r * Mathf.Exp(-e) * (1f - Mathf.Exp(-ph * ph / 1.2f));
                    h += amp * Mathf.Cos(ph);
                    float d = amp * k * Mathf.Sin(ph);
                    gx += d * dx; gz += d * dz;
                }
            }
            {
                float dx = x - s.hollowAt.x, dz = z - s.hollowAt.y;
                float l = dx * s.hollowAt.z + dz * s.hollowAt.w, w = dx * s.hollowAt.w - dz * s.hollowAt.z;
                float e = 0.5f * (l * l * s.hollow.y + w * w * s.hollow.z);
                float up = s.hollow.x * Mathf.Exp(-e), hl = -up * l * s.hollow.y, hw = -up * w * s.hollow.z;
                h += up;
                gx += hl * s.hollowAt.z + hw * s.hollowAt.w; gz += hl * s.hollowAt.w - hw * s.hollowAt.z;
            }
            if (s.bow.x > 0f)
            {
                float dx = x - s.bowAt.x, dz = z - s.bowAt.y;
                float aft = -(dx * s.bowAt.z + dz * s.bowAt.w), side = dx * s.bowAt.w - dz * s.bowAt.z;
                if (aft > -0.4f && aft < 4f * s.bow.w)
                {
                    float up = BowWave(aft, side, s.bow, s.bowSize);
                    float ha = (BowWave(aft + 0.1f, side, s.bow, s.bowSize) - up) * 10f, hs = (BowWave(aft, side + 0.1f, s.bow, s.bowSize) - up) * 10f;
                    h += up;
                    gx += -ha * s.bowAt.z + hs * s.bowAt.w; gz += -ha * s.bowAt.w - hs * s.bowAt.z;
                }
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
        static readonly int IdEnds = Shader.PropertyToID("_Ends"), IdHollowAt = Shader.PropertyToID("_HollowAt"), IdHollow = Shader.PropertyToID("_Hollow");
        static readonly int IdBowAt = Shader.PropertyToID("_SailSimBowAt"), IdBow = Shader.PropertyToID("_SailSimBow"), IdBowSize = Shader.PropertyToID("_SailSimBowSize");
        static readonly int IdClock = Shader.PropertyToID("_SailSimTime");

        static RenderTexture s_rt;
        static Material s_mat;
        static Mesh s_quad;
        static CommandBuffer s_cmd;
        static MaterialPropertyBlock[] s_blocks;
        static bool s_failed;
        static readonly Vector4[] s_rects = new Vector4[Tiles], s_bowAt = new Vector4[Tiles], s_bow = new Vector4[Tiles], s_bowSize = new Vector4[Tiles];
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
                mb.SetVector(IdHull, new Vector4(w.EndLong, w.EndWide, 0.5f * w.length, 0.3f * w.beam));
                mb.SetVector(IdEnds, new Vector4(w.EndAt, w.EndDeep, 0f, 0f));
                mb.SetVector(IdHollowAt, w._pic.hollowAt);
                mb.SetVector(IdHollow, w._pic.hollow);
                s_bowAt[n] = w._pic.bowAt; s_bow[n] = w._pic.bow; s_bowSize[n] = w._pic.bowSize;
                s_cmd.DrawMesh(s_quad, Matrix4x4.identity, s_mat, 0, 0, mb);
                n++;
            }
            RenderTexture was = RenderTexture.active;
            Graphics.ExecuteCommandBuffer(s_cmd);
            RenderTexture.active = was;
            for (int i = n; i < Tiles; i++) s_rects[i] = Vector4.zero;
            Shader.SetGlobalTexture(IdTex, s_rt);
            Shader.SetGlobalVectorArray(IdRect, s_rects);
            Shader.SetGlobalVectorArray(IdBowAt, s_bowAt);          // the bow waves are too fine for the tiles
            Shader.SetGlobalVectorArray(IdBow, s_bow);
            Shader.SetGlobalVectorArray(IdBowSize, s_bowSize);
            Shader.SetGlobalFloat(IdCount, n);
        }

        static float Away(BoatWake w, Vector2 c) { return (w._head.p - c).magnitude; }
    }
}
