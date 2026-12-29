using UnityEngine;
using UnityEngine.Rendering;

namespace SailSim
{
    /// <summary>
    /// Falling rain for <see cref="Appearance"/>: two open cylinders of streaks (SailSim/Rain) that jump to
    /// whichever camera is about to render (Camera.onPreCull), so every view (chase, onboard, captures) sees rain
    /// round itself. One mesh, no particles: cheap, deterministic (moves with sim time), works in WebGL.
    /// </summary>
    public class RainCurtain : MonoBehaviour
    {
        static RainCurtain s_instance;
        Material _mat;
        Mesh _mesh;

        static readonly int IdRain = Shader.PropertyToID("_SailSimRain");

        public static void Ensure()
        {
            if (s_instance != null) return;
            Shader sh = Shader.Find("SailSim/Rain");
            if (sh == null) return;
            var go = new GameObject("Rain") { layer = WaterEffects.WaterLayer };   // left out of water reflections
            s_instance = go.AddComponent<RainCurtain>();
            s_instance._mat = new Material(sh) { name = "SailSimRain" };
            s_instance._mesh = BuildMesh();
            go.AddComponent<MeshFilter>().sharedMesh = s_instance._mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = s_instance._mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
        }

        static Mesh BuildMesh()
        {
            // two cylinders (r 3 m and 7 m, 14 m tall), uv.x round, uv.y up; vertex colour r = which one
            const int seg = 48;
            float[] radius = { 3f, 7f };
            var verts = new Vector3[2 * (seg + 1) * 2];
            var uv = new Vector2[verts.Length];
            var col = new Color[verts.Length];
            var tris = new int[2 * seg * 6];
            int v = 0, t = 0;
            for (int c = 0; c < 2; c++)
            {
                int start = v;
                for (int i = 0; i <= seg; i++)
                {
                    float a = i * Mathf.PI * 2f / seg;
                    float x = Mathf.Cos(a) * radius[c], z = Mathf.Sin(a) * radius[c];
                    for (int k = 0; k < 2; k++)
                    {
                        verts[v] = new Vector3(x, k == 0 ? -4f : 10f, z);
                        uv[v] = new Vector2((float)i / seg, k * 3.5f * (c + 1));
                        col[v] = new Color(c, 0f, 0f, 1f);
                        v++;
                    }
                }
                for (int i = 0; i < seg; i++)
                {
                    int a = start + i * 2;
                    tris[t++] = a; tris[t++] = a + 1; tris[t++] = a + 2;
                    tris[t++] = a + 1; tris[t++] = a + 3; tris[t++] = a + 2;
                }
            }
            var m = new Mesh { name = "SailSimRain", vertices = verts, uv = uv, colors = col, triangles = tris };
            m.bounds = new Bounds(Vector3.zero, new Vector3(40f, 40f, 40f));
            return m;
        }

        void OnEnable() { Camera.onPreCull += Follow; }
        void OnDisable() { Camera.onPreCull -= Follow; }

        void Follow(Camera cam)
        {
            if (cam == null || (cam.cullingMask & (1 << gameObject.layer)) == 0) return;   // e.g. the reflection camera
            transform.position = cam.transform.position;
        }

        void LateUpdate()
        {
            AppearanceLook L = Appearance.Look;
            float rain = L != null ? L.rain : 0f;
            float time = EnvironmentManager.Instance != null ? EnvironmentManager.Instance.SimTime : Time.time;
            Shader.SetGlobalVector(IdRain, new Vector4(rain, 7f, time, 0f));
            GetComponent<MeshRenderer>().enabled = rain > 0.01f;
        }

        void OnDestroy()
        {
            if (s_instance == this) s_instance = null;
            if (_mat != null) Destroy(_mat);
            if (_mesh != null) Destroy(_mesh);
        }
    }
}
