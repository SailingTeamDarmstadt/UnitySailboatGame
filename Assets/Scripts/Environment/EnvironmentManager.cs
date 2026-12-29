using System.Collections.Generic;
using UnityEngine;

namespace SailSim
{
    /// <summary>Something that moves the surface water, e.g. a whirlpool (see EnvironmentManager.AddCurrent).</summary>
    public interface ISurfaceCurrent
    {
        /// <summary>Current (x, z) in m/s at a world position (x, z), at the current SimTime.</summary>
        Vector2 CurrentAt(Vector2 worldXZ);
    }
}

namespace SailSim
{
    /// <summary>
    /// Wind + Gerstner waves. Wave maths (must stay identical to SailSimWater.shader):
    ///   for component i: d = unit travel direction (x,z), k = 2*pi/L, omega = sqrt(g*k),
    ///   A = amplitude, Q = horizontal factor, phi = phase
    ///   theta = k * (d.x * x0 + d.z * z0) - omega * t + phi      (x0,z0 = rest position)
    ///   P.x = x0 + sum Q*A*d.x*cos(theta)
    ///   P.z = z0 + sum Q*A*d.z*cos(theta)
    ///   P.y =      sum A*sin(theta)
    ///   normal ~ normalize( -sum d.x*k*A*cos, 1 - sum Q*k*A*sin, -sum d.z*k*A*cos )
    /// </summary>
    [DefaultExecutionOrder(-100)]
    public class EnvironmentManager : MonoBehaviour
    {
        public const int MaxWaves = 8;
        const float Gravity = 9.81f;
        const int InvertIterations = 4;

        public static EnvironmentManager Instance { get; private set; }

        public WindSettings wind = new WindSettings();
        public WaveSettings waves = new WaveSettings();

        /// <summary>Simulation time in seconds, advanced by fixedDeltaTime in FixedUpdate.</summary>
        public float SimTime { get; private set; }

        // ---- shader global ids ----
        static readonly int IdWaveA = Shader.PropertyToID("_SailSimWaveA");
        static readonly int IdWaveB = Shader.PropertyToID("_SailSimWaveB");
        static readonly int IdTime = Shader.PropertyToID("_SailSimTime");
        static readonly int IdDipA = Shader.PropertyToID("_SailSimDipA");
        static readonly int IdDipB = Shader.PropertyToID("_SailSimDipB");
        static readonly int IdDipCount = Shader.PropertyToID("_SailSimDipCount");
        static readonly int IdWindA = Shader.PropertyToID("_SailSimWindA");
        static readonly int IdWindB = Shader.PropertyToID("_SailSimWindB");
        static readonly int IdWindPatch = Shader.PropertyToID("_SailSimWindPatch");
        static readonly int IdWindPatchCount = Shader.PropertyToID("_SailSimWindPatchCount");
        /// <summary>Wind patches the water shader draws (gust and calm circles); the nearest to the origin first.</summary>
        public const int MaxShaderWindPatches = 8;
        readonly Vector4[] _gWindPatch = new Vector4[MaxShaderWindPatches];

        // ---- wave components ----
        int _count;
        readonly float[] _dx = new float[MaxWaves];
        readonly float[] _dz = new float[MaxWaves];
        readonly float[] _k = new float[MaxWaves];
        readonly float[] _amp = new float[MaxWaves];
        readonly float[] _omega = new float[MaxWaves];
        readonly float[] _phase = new float[MaxWaves];
        float _q;
        readonly Vector4[] _gA = new Vector4[MaxWaves];
        readonly Vector4[] _gB = new Vector4[MaxWaves];

        // ---- wind noise phases ----
        readonly float[] _gustPhase = new float[3];
        readonly float[] _dirPhase = new float[3];
        static readonly float[] GustMul = { 1f, 0.43f, 0.19f };
        static readonly float[] DirMul = { 2.3f, 1.1f, 0.5f };
        static readonly float[] NoiseW = { 0.55f, 0.30f, 0.15f };

        // ---- change detection ----
        readonly float[] _snap = new float[16];
        readonly float[] _tmp = new float[16];
        bool _haveSnap;

        sealed class Rng
        {
            uint _s;
            public Rng(int seed)
            {
                _s = unchecked((uint)seed * 747796405u + 2891336453u);
                if (_s == 0) _s = 1;
                for (int i = 0; i < 4; i++) Next01();
            }
            public float Next01()
            {
                _s ^= _s << 13;
                _s ^= _s >> 17;
                _s ^= _s << 5;
                return (_s & 0xFFFFFFu) / 16777216f;
            }
        }

        void Awake()
        {
            Instance = this;
            if (wind == null) wind = new WindSettings();
            if (waves == null) waves = new WaveSettings();
            Regenerate();
            PushGlobals();
        }

        void OnEnable()
        {
            if (Instance == null) Instance = this;
        }

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        void FixedUpdate()
        {
            CheckDirty();
            SimTime += Time.fixedDeltaTime;
        }

        void Update()
        {
            CheckDirty();
            PushGlobals();
        }

        public void ResetSim()
        {
            SimTime = 0f;
            Regenerate();
            PushGlobals();
        }

        public void MarkDirty()
        {
            Regenerate();
            PushGlobals();
        }

        void CheckDirty()
        {
            if (wind == null) wind = new WindSettings();
            if (waves == null) waves = new WaveSettings();
            FillSnapshot(_tmp);
            bool changed = !_haveSnap;
            if (!changed)
            {
                for (int i = 0; i < _tmp.Length; i++)
                {
                    if (_tmp[i] != _snap[i]) { changed = true; break; }
                }
            }
            if (changed) Regenerate();
        }

        void FillSnapshot(float[] a)
        {
            a[0] = wind.directionDeg;
            a[1] = wind.speed;
            a[2] = wind.gustStrength;
            a[3] = wind.gustPeriod;
            a[4] = wind.directionVariationDeg;
            a[5] = wind.seed;
            a[6] = waves.height;
            a[7] = waves.wavelength;
            a[8] = waves.alignWithWind ? 1f : 0f;
            a[9] = waves.directionDeg;
            a[10] = waves.spreadDeg;
            a[11] = waves.steepness;
            a[12] = waves.waveCount;
            a[13] = waves.seed;
        }

        // ------------------------------------------------------------------
        // Generation
        // ------------------------------------------------------------------

        void Regenerate()
        {
            if (wind == null) wind = new WindSettings();
            if (waves == null) waves = new WaveSettings();

            // wind phases
            Rng wr = new Rng(wind.seed * 31 + 7);
            for (int i = 0; i < 3; i++)
            {
                _gustPhase[i] = wr.Next01() * 6.2831853f;
                _dirPhase[i] = wr.Next01() * 6.2831853f;
            }

            // waves
            WaveSettings w = waves;
            int n = Mathf.Clamp(w.waveCount, 1, MaxWaves);
            float hs = Mathf.Max(0f, w.height);
            for (int i = 0; i < MaxWaves; i++)
            {
                _dx[i] = 0f; _dz[i] = 0f; _k[i] = 0f; _amp[i] = 0f; _omega[i] = 0f; _phase[i] = 0f;
            }
            _q = 0f;
            _count = 0;

            if (hs > 1e-4f)
            {
                _count = n;
                Rng r = new Rng(w.seed * 13 + 101);
                float baseDir = w.alignWithWind ? wind.directionDeg : w.directionDeg;
                float baseL = Mathf.Max(0.5f, w.wavelength);
                float spread = Mathf.Max(0f, w.spreadDeg);
                float sumW2 = 0f;
                float[] wt = new float[MaxWaves];
                for (int i = 0; i < n; i++)
                {
                    float lf = (i == 0) ? 1f : (0.45f + r.Next01() * 1.15f);
                    float off = (i == 0) ? 0f : (r.Next01() * 2f - 1f) * spread;
                    float L = Mathf.Max(0.5f, baseL * lf);
                    float fromRad = (baseDir + off) * Mathf.Deg2Rad;
                    _dx[i] = -Mathf.Sin(fromRad);
                    _dz[i] = -Mathf.Cos(fromRad);
                    _k[i] = 6.2831853f / L;
                    _omega[i] = Mathf.Sqrt(Gravity * _k[i]);
                    _phase[i] = r.Next01() * 6.2831853f;
                    wt[i] = Mathf.Sqrt(L);
                    sumW2 += wt[i] * wt[i];
                }
                // Hs = 4*sigma, sigma^2 = sum(A^2)/2  =>  sum(A^2) = Hs^2/8
                float norm = hs / Mathf.Sqrt(8f * sumW2);
                float sumKA = 0f;
                for (int i = 0; i < n; i++)
                {
                    _amp[i] = wt[i] * norm;
                    sumKA += _k[i] * _amp[i];
                }
                float q = Mathf.Clamp01(w.steepness);
                if (sumKA > 1e-6f && q * sumKA > 0.95f) q = 0.95f / sumKA;
                _q = q;
            }

            for (int i = 0; i < MaxWaves; i++)
            {
                _gA[i] = new Vector4(_dx[i], _dz[i], _k[i], _amp[i]);
                _gB[i] = new Vector4(_omega[i], _phase[i], _amp[i] > 0f ? _q : 0f, 0f);
            }

            FillSnapshot(_snap);
            _haveSnap = true;
        }

        void PushGlobals()
        {
            float t = SimTime;
            if (Application.isPlaying)
            {
                float frac = Time.time - Time.fixedTime;
                if (frac > 0f) t += Mathf.Min(frac, Time.fixedDeltaTime);
            }
            Shader.SetGlobalVectorArray(IdWaveA, _gA);
            Shader.SetGlobalVectorArray(IdWaveB, _gB);
            Shader.SetGlobalFloat(IdTime, t);

            int n = Mathf.Min(_dips.Count, MaxDips);
            for (int i = 0; i < MaxDips; i++)
            {
                if (i < n)
                {
                    SurfaceDip d = _dips[i];
                    _gDipA[i] = new Vector4(d.center.x, d.center.y, d.radius, d.depth);
                    _gDipB[i] = new Vector4(d.spinDir, d.spinRate, d.turns, d.arms);
                }
                else
                {
                    _gDipA[i] = Vector4.zero;
                    _gDipB[i] = Vector4.zero;
                }
            }
            Shader.SetGlobalVectorArray(IdDipA, _gDipA);
            Shader.SetGlobalVectorArray(IdDipB, _gDipB);
            Shader.SetGlobalFloat(IdDipCount, n);
            PushWindGlobals();
        }

        /// <summary>
        /// The wind field for the water shader (gust and calm patches on the water, whitecaps): the same function as
        /// <see cref="GetWind"/>'s speed. _SailSimWindA = (towards x, towards z, mean speed, gust strength),
        /// _SailSimWindB = (gust period, front travel speed, gust phase 0..2 packed in _SailSimWindC), the patches as
        /// (x, z, radius, factor).
        /// </summary>
        void PushWindGlobals()
        {
            if (wind == null) return;
            float fromRad = wind.directionDeg * Mathf.Deg2Rad;
            float tx = -Mathf.Sin(fromRad), tz = -Mathf.Cos(fromRad);
            Shader.SetGlobalVector(IdWindA, new Vector4(tx, tz, wind.speed, Mathf.Max(0f, wind.gustStrength)));
            Shader.SetGlobalVector(IdWindB, new Vector4(Mathf.Max(0.5f, wind.gustPeriod), Mathf.Max(2f, wind.speed), _gustPhase[0], _gustPhase[1]));
            Shader.SetGlobalVector(IdWindC, new Vector4(_gustPhase[2], 0f, 0f, 0f));
            int m = Mathf.Min(_windPatches.Count, MaxShaderWindPatches);
            for (int i = 0; i < MaxShaderWindPatches; i++) _gWindPatch[i] = i < m ? _windPatches[i] : Vector4.zero;
            Shader.SetGlobalVectorArray(IdWindPatch, _gWindPatch);
            Shader.SetGlobalFloat(IdWindPatchCount, m);
        }
        static readonly int IdWindC = Shader.PropertyToID("_SailSimWindC");

        // ---- surface dips (whirlpool funnels): the water surface pulled down round a centre.
        // Shape (must stay identical to DipHeight in SailSimWater.shader), u = d / radius, a = 1 - u:
        //   h(d) = -depth * a^2 * (0.55 + 0.45 * exp(-(d / (0.15 * radius))^2))   for d < radius, else 0

        public const int MaxDips = 4;

        /// <summary>
        /// A funnel in the water surface. Physics sees it (GetWaterHeight / GetWaterNormal) and
        /// SailSim/Water draws it, with spiral foam streaks given by spinDir (+1 counter-clockwise from
        /// above), spinRate (rad/s), turns and arms (the same spiral as the whirlpool's current).
        /// </summary>
        public class SurfaceDip
        {
            public Vector2 center;
            public float radius = 15f;
            public float depth = 1.5f;
            public float spinDir = -1f;
            public float spinRate = 0.3f;
            public float turns = 2.5f;
            public float arms = 2f;
        }

        readonly List<SurfaceDip> _dips = new List<SurfaceDip>();
        readonly Vector4[] _gDipA = new Vector4[MaxDips];
        readonly Vector4[] _gDipB = new Vector4[MaxDips];

        public void AddSurfaceDip(SurfaceDip dip)
        {
            if (dip == null || _dips.Contains(dip)) return;
            if (_dips.Count >= MaxDips) Debug.LogWarning("EnvironmentManager: more than " + MaxDips + " surface dips, extra ones are not drawn.");
            _dips.Add(dip);
            PushGlobals();
        }

        public void RemoveSurfaceDip(SurfaceDip dip)
        {
            if (_dips.Remove(dip)) PushGlobals();
        }

        // height of all dips at (x, z), and its gradient
        float DipHeight(float x, float z, out float gx, out float gz)
        {
            gx = 0f; gz = 0f;
            float h = 0f;
            for (int i = 0; i < _dips.Count; i++)
            {
                SurfaceDip dip = _dips[i];
                float rx = x - dip.center.x, rz = z - dip.center.y;
                float d2 = rx * rx + rz * rz;
                float R = dip.radius;
                if (d2 >= R * R || R <= 0f) continue;
                float d = Mathf.Sqrt(d2);
                float a = 1f - d / R;
                float core = 0.15f * R;
                float e = Mathf.Exp(-d2 / (core * core));
                float shape = 0.55f + 0.45f * e;
                h -= dip.depth * a * a * shape;
                if (d > 1e-4f)
                {
                    // dh/dd = -depth * (-2a/R * shape + a^2 * 0.45 * e * (-2d / core^2))
                    float dh = -dip.depth * (-2f * a / R * shape - a * a * 0.9f * e * d / (core * core));
                    gx += dh * rx / d;
                    gz += dh * rz / d;
                }
            }
            return h;
        }

        // ------------------------------------------------------------------
        // Wind
        // ------------------------------------------------------------------

        float Noise(float t, float[] phase, float[] mul, float period)
        {
            float s = 0f;
            for (int i = 0; i < 3; i++)
                s += NoiseW[i] * Mathf.Sin(6.2831853f * t / (period * mul[i]) + phase[i]);
            return s;
        }

        // ---- surface currents (e.g. a whirlpool): moving water that carries boats

        readonly List<ISurfaceCurrent> _currents = new List<ISurfaceCurrent>();

        public void AddCurrent(ISurfaceCurrent current)
        {
            if (current != null && !_currents.Contains(current)) _currents.Add(current);
        }

        public void RemoveCurrent(ISurfaceCurrent current)
        {
            _currents.Remove(current);
        }

        /// <summary>Horizontal surface current at a position (world m/s, y = 0), summed over all sources.</summary>
        public Vector3 GetSurfaceCurrent(Vector3 worldPos)
        {
            if (_currents.Count == 0) return Vector3.zero;
            Vector2 sum = Vector2.zero;
            Vector2 p = new Vector2(worldPos.x, worldPos.z);
            for (int i = 0; i < _currents.Count; i++) sum += _currents[i].CurrentAt(p);
            return new Vector3(sum.x, 0f, sum.y);
        }

        // Local wind-speed patches (gusts / calms): x, z, radius, factor.
        readonly List<Vector4> _windPatches = new List<Vector4>();

        /// <summary>
        /// Scale the wind speed by 'factor' inside a circle (full effect in the inner half, smooth
        /// fade to 1 at the rim). Used for gust and calm patches on race maps.
        /// </summary>
        public void AddWindPatch(Vector2 center, float radius, float factor)
        {
            _windPatches.Add(new Vector4(center.x, center.y, Mathf.Max(1f, radius), factor));
        }

        public void ClearWindPatches()
        {
            _windPatches.Clear();
        }

        /// <summary>Product of the patch factors at a position (1 outside all patches).</summary>
        public float WindPatchFactor(Vector3 worldPos)
        {
            float f = 1f;
            for (int i = 0; i < _windPatches.Count; i++)
            {
                Vector4 p = _windPatches[i];
                float dx = worldPos.x - p.x, dz = worldPos.z - p.y;
                float d = Mathf.Sqrt(dx * dx + dz * dz) / p.z;
                if (d >= 1f) continue;
                float w = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((1f - d) * 2f));
                f *= Mathf.Lerp(1f, p.w, w);
            }
            return f;
        }

        public Vector3 GetWind(Vector3 worldPos)
        {
            float patch = WindPatchFactor(worldPos);
            float speed = wind.speed * patch;
            float dirDeg = wind.directionDeg;
            bool gusty = wind.gustStrength > 0f;
            bool shifty = wind.directionVariationDeg != 0f;

            if (gusty || shifty)
            {
                float period = Mathf.Max(0.5f, wind.gustPeriod);
                float fromRad0 = wind.directionDeg * Mathf.Deg2Rad;
                float tx = -Mathf.Sin(fromRad0);
                float tz = -Mathf.Cos(fromRad0);
                float along = worldPos.x * tx + worldPos.z * tz;
                float across = worldPos.x * tz - worldPos.z * tx;
                float travel = Mathf.Max(2f, wind.speed);
                float tt = SimTime - along / travel + across * 0.02f;
                if (gusty)
                    speed = Mathf.Max(0f, wind.speed * patch * (1f + wind.gustStrength * Noise(tt, _gustPhase, GustMul, period)));
                if (shifty)
                    dirDeg += wind.directionVariationDeg * Noise(tt, _dirPhase, DirMul, period);
            }

            float fromRad = dirDeg * Mathf.Deg2Rad;
            return new Vector3(-Mathf.Sin(fromRad) * speed, 0f, -Mathf.Cos(fromRad) * speed);
        }

        // ------------------------------------------------------------------
        // Water queries (CPU mirror of the shader)
        // ------------------------------------------------------------------

        // Finds the rest position (x0,z0) whose displaced position is (x,z).
        void SolveRest(float x, float z, float t, out float px, out float pz)
        {
            px = x; pz = z;
            for (int it = 0; it < InvertIterations; it++)
            {
                float ox = 0f, oz = 0f;
                for (int i = 0; i < _count; i++)
                {
                    float th = _k[i] * (_dx[i] * px + _dz[i] * pz) - _omega[i] * t + _phase[i];
                    float qa = _q * _amp[i] * Mathf.Cos(th);
                    ox += _dx[i] * qa;
                    oz += _dz[i] * qa;
                }
                px = x - ox;
                pz = z - oz;
            }
        }

        public float GetWaterHeight(Vector3 worldPos)
        {
            float gx, gz;
            float dip = _dips.Count > 0 ? DipHeight(worldPos.x, worldPos.z, out gx, out gz) : 0f;
            if (_count == 0) return dip;
            float t = SimTime;
            float px, pz;
            SolveRest(worldPos.x, worldPos.z, t, out px, out pz);
            float y = 0f;
            for (int i = 0; i < _count; i++)
            {
                float th = _k[i] * (_dx[i] * px + _dz[i] * pz) - _omega[i] * t + _phase[i];
                y += _amp[i] * Mathf.Sin(th);
            }
            return y + dip;
        }

        public Vector3 GetWaterNormal(Vector3 worldPos)
        {
            float gx = 0f, gz = 0f;
            if (_dips.Count > 0) DipHeight(worldPos.x, worldPos.z, out gx, out gz);
            if (_count == 0) return new Vector3(-gx, 1f, -gz).normalized;
            float t = SimTime;
            float px, pz;
            SolveRest(worldPos.x, worldPos.z, t, out px, out pz);
            float nx = 0f, ny = 1f, nz = 0f;
            for (int i = 0; i < _count; i++)
            {
                float th = _k[i] * (_dx[i] * px + _dz[i] * pz) - _omega[i] * t + _phase[i];
                float s = Mathf.Sin(th);
                float c = Mathf.Cos(th);
                float wa = _k[i] * _amp[i];
                nx -= _dx[i] * wa * c;
                nz -= _dz[i] * wa * c;
                ny -= _q * wa * s;
            }
            nx -= gx * ny;
            nz -= gz * ny;
            float len = Mathf.Sqrt(nx * nx + ny * ny + nz * nz);
            if (len < 1e-6f) return Vector3.up;
            float inv = 1f / len;
            return new Vector3(nx * inv, ny * inv, nz * inv);
        }

        public Vector3 GetWaterVelocity(Vector3 worldPos)
        {
            if (_count == 0) return Vector3.zero;
            float t = SimTime;
            float px, pz;
            SolveRest(worldPos.x, worldPos.z, t, out px, out pz);
            float vx = 0f, vy = 0f, vz = 0f;
            for (int i = 0; i < _count; i++)
            {
                float th = _k[i] * (_dx[i] * px + _dz[i] * pz) - _omega[i] * t + _phase[i];
                float aw = _amp[i] * _omega[i];
                float hv = _q * aw * Mathf.Sin(th);
                vx += _dx[i] * hv;
                vz += _dz[i] * hv;
                vy -= aw * Mathf.Cos(th);
            }
            return new Vector3(vx, vy, vz);
        }

        // ------------------------------------------------------------------
        // JSON
        // ------------------------------------------------------------------

        public string ToJson()
        {
            EnvironmentSettingsDto dto = new EnvironmentSettingsDto();
            dto.wind = wind;
            dto.waves = waves;
            return JsonUtility.ToJson(dto, true);
        }

        public void ApplyJson(string json)
        {
            if (string.IsNullOrEmpty(json)) return;
            EnvironmentSettingsDto dto = new EnvironmentSettingsDto();
            dto.wind = wind;
            dto.waves = waves;
            JsonUtility.FromJsonOverwrite(json, dto);
            if (dto.wind != null) wind = dto.wind;
            if (dto.waves != null) waves = dto.waves;
            MarkDirty();
        }
    }
}
