using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SailSim
{
    /// <summary>
    /// Runtime water grid. Rest-position vertices at y = 0; SailSim/Water displaces them
    /// with the Gerstner components pushed as globals by EnvironmentManager.
    /// </summary>
    public class WaterSurface : MonoBehaviour
    {
        public Transform follow;

        public float cellSize = 0.5f;               // finest grid spacing (m); fine enough to resolve the boat's bow waves
        public Color deepColor = new Color(0.02f, 0.13f, 0.24f, 1f);
        public Color shallowColor = new Color(0.08f, 0.40f, 0.50f, 1f);
        public Color crestColor = new Color(0.60f, 0.80f, 0.85f, 1f);
        public Color skyColor = new Color(0.50f, 0.70f, 0.90f, 1f);
        public Color horizonColor = new Color(0.66f, 0.77f, 0.87f, 1f);
        public float fogStart = 120f;
        public float fogEnd = 900f;                 // keep <= camera far clip
        public Light sun;                           // optional; falls back to RenderSettings.sun
        [Range(0f, 1f)]
        public float referencePattern = 1f;         // world-fixed foam flecks; 0 = none
        [Range(0f, 1f)]
        public float gridLines = 0f;                // world-fixed 10 m / 50 m grid lines; 0 = off
        [Range(0f, 2f)]
        public float ripples = 1f;                  // small wind ripples on the waves; 0 = off

        Mesh _mesh;
        Material _mat;
        float _snap = 16f;

        static readonly int IdDeep = Shader.PropertyToID("_DeepColor");
        static readonly int IdShallow = Shader.PropertyToID("_ShallowColor");
        static readonly int IdCrest = Shader.PropertyToID("_CrestColor");
        static readonly int IdSky = Shader.PropertyToID("_SkyColor");
        static readonly int IdHorizon = Shader.PropertyToID("_HorizonColor");
        static readonly int IdSunDir = Shader.PropertyToID("_SunDir");
        static readonly int IdSunColor = Shader.PropertyToID("_SunColor");
        static readonly int IdFogStart = Shader.PropertyToID("_FogStart");
        static readonly int IdFogEnd = Shader.PropertyToID("_FogEnd");
        static readonly int IdWaveHeight = Shader.PropertyToID("_WaveHeight");
        static readonly int IdReference = Shader.PropertyToID("_ReferenceStrength");
        static readonly int IdGrid = Shader.PropertyToID("_GridStrength");
        static readonly int IdDetail = Shader.PropertyToID("_DetailStrength");
        static readonly int IdWaterLight = Shader.PropertyToID("_WaterLight");
        static readonly int IdShallowTint = Shader.PropertyToID("_ShallowTint");
        static readonly int IdSand = Shader.PropertyToID("_SandColor");
        static readonly int IdSss = Shader.PropertyToID("_SssColor");
        static readonly int IdShallowDepth = Shader.PropertyToID("_ShallowDepth");

        void Awake()
        {
            transform.rotation = Quaternion.identity;
            transform.localScale = Vector3.one;
            // the built-in Water layer: the planar reflection leaves it out (split screen puts the grids on 29 / 30)
            if (gameObject.layer == 0) gameObject.layer = WaterEffects.WaterLayer;
            BuildMesh();
            BuildMaterial();
            UpdatePosition();
            UpdateMaterial();
        }

        void LateUpdate()
        {
            UpdatePosition();
            UpdateMaterial();
        }

        /// <summary>Per camera, just before it draws this grid: reflection, foam objects, wakes (WaterEffects).</summary>
        void OnWillRenderObject()
        {
            WaterEffects.BeforeWaterDraw(Camera.current, this);
        }

        void OnDestroy()
        {
            if (_mesh != null) Destroy(_mesh);
            if (_mat != null) Destroy(_mat);
        }

        void UpdatePosition()
        {
            if (follow == null) return;
            Vector3 p = follow.position;
            float x = Mathf.Round(p.x / _snap) * _snap;
            float z = Mathf.Round(p.z / _snap) * _snap;
            transform.position = new Vector3(x, 0f, z);
        }

        static void AddAxis(List<float> pos, float step, int count, ref float cur)
        {
            for (int i = 0; i < count; i++)
            {
                cur += step;
                pos.Add(cur);
            }
        }

        void BuildMesh()
        {
            float c = Mathf.Max(0.1f, cellSize);

            // positive half-axis offsets: nested rings of doubling spacing, then a skirt
            // (with c = 0.5 the rings reach ~670 m, the inner 0.5 m ring 48 m)
            List<float> pos = new List<float>();
            float cur = 0f;
            int[] steps = { 96, 20, 20, 20, 20, 20 };
            // snap to the coarsest ring spacing so no ring swims when the grid follows the boat
            _snap = c * (1 << (steps.Length - 1));
            for (int lvl = 0; lvl < steps.Length; lvl++)
                AddAxis(pos, c * (1 << lvl), steps[lvl], ref cur);
            pos.Add(1500f);
            pos.Add(4000f);
            pos.Add(10000f);

            int half = pos.Count;
            int n = half * 2 + 1;
            float[] axis = new float[n];
            axis[half] = 0f;
            for (int i = 0; i < half; i++)
            {
                axis[half + 1 + i] = pos[i];
                axis[half - 1 - i] = -pos[i];
            }

            Vector3[] verts = new Vector3[n * n];
            for (int i = 0; i < n; i++)
                for (int j = 0; j < n; j++)
                    verts[i * n + j] = new Vector3(axis[i], 0f, axis[j]);

            int[] tris = new int[(n - 1) * (n - 1) * 6];
            int ti = 0;
            for (int i = 0; i < n - 1; i++)
            {
                for (int j = 0; j < n - 1; j++)
                {
                    int a = i * n + j;            // (i, j)
                    int b = i * n + j + 1;        // (i, j+1)   +z
                    int cc = (i + 1) * n + j;     // (i+1, j)   +x
                    int d = (i + 1) * n + j + 1;  // (i+1, j+1)
                    // clockwise seen from above (+Y)
                    tris[ti++] = a; tris[ti++] = b; tris[ti++] = cc;
                    tris[ti++] = b; tris[ti++] = d; tris[ti++] = cc;
                }
            }

            _mesh = new Mesh();
            _mesh.name = "SailSimWaterGrid";
            _mesh.indexFormat = IndexFormat.UInt32;
            _mesh.vertices = verts;
            _mesh.triangles = tris;
            _mesh.bounds = new Bounds(Vector3.zero, new Vector3(21000f, 400f, 21000f));

            MeshFilter mf = GetComponent<MeshFilter>();
            if (mf == null) mf = gameObject.AddComponent<MeshFilter>();
            mf.sharedMesh = _mesh;
        }

        void BuildMaterial()
        {
            Shader sh = Shader.Find("SailSim/Water");
            if (sh == null) sh = Shader.Find("Standard");
            if (sh == null) sh = Shader.Find("Legacy Shaders/Diffuse");
            _mat = new Material(sh);
            _mat.name = "SailSimWater";
            _mat.SetTexture("_RippleTex", WaterTextures.Ripples());
            _mat.SetTexture("_FoamTex", WaterTextures.Foam());

            MeshRenderer mr = GetComponent<MeshRenderer>();
            if (mr == null) mr = gameObject.AddComponent<MeshRenderer>();
            mr.sharedMaterial = _mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }

        void UpdateMaterial()
        {
            if (_mat == null) return;
            if (_mat.shader == null || _mat.shader.name != "SailSim/Water")
            {
                _mat.color = deepColor;
                return;
            }

            // an appearance (Appearance.cs) sets the colours and the fog; the default look keeps the fields
            AppearanceLook look = Appearance.Look;
            if (look != null)
            {
                deepColor = look.deep;
                shallowColor = look.shallow;
                crestColor = look.crest;
                skyColor = look.waterSky;
                horizonColor = look.horizon;
                fogStart = look.fogStart;
                fogEnd = look.fogEnd;
                _mat.SetColor(IdWaterLight, look.waterLight);
                _mat.SetColor(IdShallowTint, look.shallowTint);
                _mat.SetColor(IdSand, look.sand);
                _mat.SetColor(IdSss, look.sss);
                _mat.SetFloat(IdShallowDepth, look.shallowDepth);
            }

            _mat.SetColor(IdDeep, deepColor);
            _mat.SetColor(IdShallow, shallowColor);
            _mat.SetColor(IdCrest, crestColor);
            _mat.SetColor(IdSky, skyColor);
            _mat.SetColor(IdHorizon, horizonColor);
            _mat.SetFloat(IdFogStart, fogStart);
            _mat.SetFloat(IdReference, referencePattern);
            _mat.SetFloat(IdGrid, gridLines);
            _mat.SetFloat(IdDetail, ripples);
            _mat.SetFloat(IdFogEnd, Mathf.Max(fogStart + 1f, fogEnd));

            Light l = sun != null ? sun : RenderSettings.sun;
            Vector3 toSun = new Vector3(0.4f, 0.6f, 0.3f);
            Color sc = new Color(1f, 0.96f, 0.88f, 1f);
            if (l != null)
            {
                toSun = -l.transform.forward;
                sc = l.color * l.intensity;
            }
            // under cloud the sun is a glow, not a glint
            if (look != null) sc *= 0.05f + 0.95f * look.sunDisc * look.sunDisc;
            _mat.SetVector(IdSunDir, new Vector4(toSun.x, toSun.y, toSun.z, 0f));
            _mat.SetColor(IdSunColor, sc);

            EnvironmentManager env = EnvironmentManager.Instance;
            float h = (env != null && env.waves != null) ? env.waves.height : 0.4f;
            _mat.SetFloat(IdWaveHeight, Mathf.Max(0.05f, h));
        }
    }
}
