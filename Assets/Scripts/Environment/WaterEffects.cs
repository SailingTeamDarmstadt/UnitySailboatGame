using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SailSim
{
    /// <summary>
    /// Settings of the water's extra effects. Command line: -sailsim-reflections off|low|medium|high
    /// (default medium; low in the browser build).
    /// </summary>
    public static class WaterQuality
    {
        /// <summary>Planar reflections of the shore, islands, boats and buoys on the water.</summary>
        public static bool reflections = true;
        /// <summary>Reflection texture size as a share of the camera's (0.25 low, 0.5 medium, 1 high).</summary>
        public static float reflectionScale = 0.5f;
        /// <summary>m: above this wave height the reflection is not rendered (the waves break it up anyway).</summary>
        public static float reflectionMaxWaves = 1.2f;
        /// <summary>Foam rings at the waterline of marks, rocks and the solid parts of landmarks.</summary>
        public static bool objectFoam = true;
        /// <summary>The waves of the boats in the picture, for the eight nearest the camera (BoatWake).</summary>
        public static bool allWakes = true;

        /// <summary>How many objects get foam round them, the nearest first (at most WaterEffects.MaxFoamObjects).</summary>
        public static int foamObjects = WaterEffects.MaxFoamObjects;

        public const string Arg = "-sailsim-reflections";
        static bool s_read, s_given;

        /// <summary>What a graphics level asks for; reflections given on the command line stay as they are.</summary>
        public static void SetLevel(bool reflect, float scale, int foam)
        {
            foamObjects = foam;
            if (s_given) return;
            reflections = reflect;
            reflectionScale = scale;
        }

        /// <summary>Reads the command line once (and picks low reflections for WebGL).</summary>
        public static void ReadArgs()
        {
            if (s_read) return;
            s_read = true;
            if (Application.platform == RuntimePlatform.WebGLPlayer) reflectionScale = 0.25f;
            string[] a = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++)
            {
                if (a[i] != Arg) continue;
                s_given = true;
                switch (a[i + 1].ToLowerInvariant())
                {
                    case "off": reflections = false; break;
                    case "low": reflections = true; reflectionScale = 0.25f; break;
                    case "medium": reflections = true; reflectionScale = 0.5f; break;
                    case "high": reflections = true; reflectionScale = 1f; break;
                    default: Debug.LogWarning("SailSim: " + Arg + " " + a[i + 1] + ": use off, low, medium or high"); break;
                }
            }
        }
    }

    /// <summary>
    /// Per camera, before it draws a water grid (WaterSurface.OnWillRenderObject): the planar reflection, the foam
    /// objects near the camera and the wakes of the boats nearest it, all as shader globals. Purely visual.
    /// </summary>
    public static class WaterEffects
    {
        public const int WaterLayer = 4;            // Unity's built-in "Water" layer: water grids, rain
        public const int MaxFoamObjects = 32;

        static readonly int IdReflTex = Shader.PropertyToID("_SailSimReflTex");
        static readonly int IdReflOn = Shader.PropertyToID("_SailSimReflOn");
        static readonly int IdLampMirror = Shader.PropertyToID("_SailSimLampMirror");
        static readonly int IdFoamSeg = Shader.PropertyToID("_SailSimFoamSeg");
        static readonly int IdFoamInfo = Shader.PropertyToID("_SailSimFoamInfo");
        static readonly int IdFoamCount = Shader.PropertyToID("_SailSimFoamCount");

        static Camera s_reflCam;
        static bool s_inReflection;
        static readonly Dictionary<Camera, RenderTexture> s_rts = new Dictionary<Camera, RenderTexture>();
        static int s_lastCleanFrame;

        /// <summary>True while the reflection camera renders (other per-camera hooks should leave it alone).</summary>
        public static bool InReflection { get { return s_inReflection; } }
        /// <summary>The camera that renders reflections (null until the first one).</summary>
        public static Camera ReflectionCamera { get { return s_reflCam; } }

        /// <summary>Called by a water grid that is about to be drawn by cam.</summary>
        public static void BeforeWaterDraw(Camera cam, WaterSurface water)
        {
            if (cam == null || s_inReflection || cam == s_reflCam) return;
            WaterQuality.ReadArgs();
            EnvironmentManager env = EnvironmentManager.Instance;
            Vector3 cp = cam.transform.position;
            BoatWake.PushNearest(cp);
            PushFoamObjects(cp);
            float waves = env != null && env.waves != null ? env.waves.height : 0.4f;
            bool refl = WaterQuality.reflections && waves <= WaterQuality.reflectionMaxWaves && SystemInfo.supportsRenderTextures
                        && cp.y > 0.05f;
            if (refl) refl = RenderReflection(cam, water);
            Shader.SetGlobalFloat(IdReflOn, refl ? 1f : 0f);
        }

        // ------------------------------------------------------------------ planar reflection

        static bool RenderReflection(Camera cam, WaterSurface water)
        {
            int w = Mathf.Max(16, Mathf.RoundToInt(cam.pixelWidth * WaterQuality.reflectionScale));
            int h = Mathf.Max(16, Mathf.RoundToInt(cam.pixelHeight * WaterQuality.reflectionScale));
            RenderTexture rt;
            if (!s_rts.TryGetValue(cam, out rt) || rt == null || rt.width != w || rt.height != h)
            {
                if (rt != null) { rt.Release(); Object.Destroy(rt); }
                rt = new RenderTexture(w, h, 16, RenderTextureFormat.ARGB32) { name = "SailSimReflection", useMipMap = false };
                rt.filterMode = FilterMode.Bilinear;
                rt.wrapMode = TextureWrapMode.Clamp;
                if (!rt.Create()) { Object.Destroy(rt); return false; }
                s_rts[cam] = rt;
            }
            CleanUp();

            if (s_reflCam == null)
            {
                var go = new GameObject("SailSimReflectionCamera");
                go.hideFlags = HideFlags.HideAndDontSave;
                s_reflCam = go.AddComponent<Camera>();
                s_reflCam.enabled = false;
            }
            Camera rc = s_reflCam;
            rc.CopyFrom(cam);
            rc.enabled = false;
            rc.targetTexture = rt;
            rc.clearFlags = CameraClearFlags.SolidColor;
            rc.backgroundColor = new Color(0f, 0f, 0f, 0f);
            rc.allowHDR = false;
            rc.allowMSAA = false;
            rc.depthTextureMode = DepthTextureMode.None;
            rc.useOcclusionCulling = false;
            rc.rect = new Rect(0f, 0f, 1f, 1f);
            rc.cullingMask = cam.cullingMask & ~((1 << WaterLayer) | (1 << 29) | (1 << 30));
            float fogEnd = water != null ? water.fogEnd : cam.farClipPlane;
            rc.farClipPlane = Mathf.Min(cam.farClipPlane, fogEnd * 1.05f + 50f);

            // mirror in the plane y = 0, clip everything below it (an oblique near plane)
            const float clipOffset = 0.05f;
            Vector4 plane = new Vector4(0f, 1f, 0f, 0f);
            Matrix4x4 refl = ReflectionMatrix(plane);
            rc.worldToCameraMatrix = cam.worldToCameraMatrix * refl;
            Vector3 cp = cam.transform.position;
            rc.transform.position = new Vector3(cp.x, -cp.y, cp.z);
            Vector4 clip = CameraSpacePlane(rc.worldToCameraMatrix, new Vector3(0f, clipOffset, 0f), Vector3.up);
            rc.projectionMatrix = cam.projectionMatrix;
            rc.projectionMatrix = rc.CalculateObliqueMatrix(clip);
            rc.cullingMatrix = cam.projectionMatrix * rc.worldToCameraMatrix;

            float shadowDist = QualitySettings.shadowDistance;
            int pixelLights = QualitySettings.pixelLightCount;
            bool fog = RenderSettings.fog;
            s_inReflection = true;
            QualitySettings.shadowDistance = 0f;
            QualitySettings.pixelLightCount = 0;
            GL.invertCulling = true;
            Shader.SetGlobalFloat(IdLampMirror, 1f);
            try { rc.Render(); }
            finally
            {
                GL.invertCulling = false;
                Shader.SetGlobalFloat(IdLampMirror, 0f);
                QualitySettings.shadowDistance = shadowDist;
                QualitySettings.pixelLightCount = pixelLights;
                RenderSettings.fog = fog;
                s_inReflection = false;
            }
            Shader.SetGlobalTexture(IdReflTex, rt);
            return true;
        }

        static void CleanUp()
        {
            if (Time.frameCount - s_lastCleanFrame < 300) return;
            s_lastCleanFrame = Time.frameCount;
            List<Camera> gone = null;
            foreach (var kv in s_rts)
                if (kv.Key == null) (gone ?? (gone = new List<Camera>())).Add(kv.Key);
            if (gone == null) return;
            foreach (Camera c in gone)
            {
                RenderTexture rt = s_rts[c];
                if (rt != null) { rt.Release(); Object.Destroy(rt); }
                s_rts.Remove(c);
            }
        }

        static Matrix4x4 ReflectionMatrix(Vector4 p)
        {
            Matrix4x4 m = Matrix4x4.identity;
            m.m00 = 1f - 2f * p.x * p.x; m.m01 = -2f * p.x * p.y; m.m02 = -2f * p.x * p.z; m.m03 = -2f * p.w * p.x;
            m.m10 = -2f * p.y * p.x; m.m11 = 1f - 2f * p.y * p.y; m.m12 = -2f * p.y * p.z; m.m13 = -2f * p.w * p.y;
            m.m20 = -2f * p.z * p.x; m.m21 = -2f * p.z * p.y; m.m22 = 1f - 2f * p.z * p.z; m.m23 = -2f * p.w * p.z;
            m.m30 = 0f; m.m31 = 0f; m.m32 = 0f; m.m33 = 1f;
            return m;
        }

        static Vector4 CameraSpacePlane(Matrix4x4 worldToCamera, Vector3 pos, Vector3 normal)
        {
            Vector3 cpos = worldToCamera.MultiplyPoint(pos);
            Vector3 cn = worldToCamera.MultiplyVector(normal).normalized;
            return new Vector4(cn.x, cn.y, cn.z, -Vector3.Dot(cpos, cn));
        }

        // ------------------------------------------------------------------ foam round objects in the water

        struct FoamObj { public Vector2 a, b; public float r, k; }

        static readonly List<FoamObj> s_objs = new List<FoamObj>();
        static readonly List<FoamObj> s_pick = new List<FoamObj>();
        static readonly Dictionary<FloatingMark, float> s_markRadius = new Dictionary<FloatingMark, float>();
        static RaceMapDefinition s_objMap;
        static int s_objMarks = -1, s_objRocks = -1, s_objFrame = -1;
        static readonly Vector4[] s_seg = new Vector4[MaxFoamObjects];
        static readonly Vector4[] s_info = new Vector4[MaxFoamObjects];

        static void CollectObjects()
        {
            RaceManager race = RaceManager.Instance;
            RaceMapDefinition map = race != null ? race.Map : null;
            int marks = race != null ? race.Marks.Count : 0, rocks = race != null ? race.Rocks.Count : 0;
            if (map == s_objMap && marks == s_objMarks && rocks == s_objRocks && s_objFrame >= 0) return;
            s_objMap = map; s_objMarks = marks; s_objRocks = rocks; s_objFrame = Time.frameCount;
            s_objs.Clear();
            s_markRadius.Clear();
            if (race == null) return;
            if (map != null && map.marks != null)
                foreach (MarkSpec m in map.marks)
                {
                    if (m == null || m.kind == MarkKind.CommitteeBoat) continue;   // a moored launch: no circle
                    float r = Mathf.Clamp(BuoyLook.MarkRadius(m), 0.08f, 4f);
                    Vector2 p = new Vector2(m.x, m.z);
                    s_objs.Add(new FoamObj { a = p, b = p, r = r * 0.95f, k = 1f });
                }
            foreach (Vector3 rk in race.Rocks)
                s_objs.Add(new FoamObj { a = new Vector2(rk.x, rk.y), b = new Vector2(rk.x, rk.y), r = 1.05f * rk.z, k = 1.2f });
            if (map != null && map.landmarks != null)
                foreach (LandmarkSpec l in map.landmarks)
                {
                    if (l == null || l.parts == null || l.kind == LandmarkKind.MooredBoat) continue;   // moored boats swing
                    foreach (LandmarkPart p in l.parts)
                    {
                        if (p == null || !p.solid) continue;
                        if (l.kind == LandmarkKind.Marina && p.type >= 2) continue;   // many boats: they would use up the rings
                        if (p.y > 3f) continue;                         // a deck high above the water: its piles show no ring
                        if (p.round)
                        {
                            s_objs.Add(new FoamObj { a = new Vector2(p.x, p.z), b = new Vector2(p.x, p.z), r = 0.5f * p.width, k = 0.8f });
                            continue;
                        }
                        float hr = p.heading * Mathf.Deg2Rad;
                        Vector2 u = new Vector2(Mathf.Sin(hr), Mathf.Cos(hr));
                        float half = Mathf.Max(0f, 0.5f * (p.length - p.width));
                        Vector2 c = new Vector2(p.x, p.z);
                        s_objs.Add(new FoamObj { a = c - u * half, b = c + u * half, r = 0.5f * p.width, k = 0.8f });
                    }
                }
        }

        static void PushFoamObjects(Vector3 cam)
        {
            int n = 0;
            if (WaterQuality.objectFoam)
            {
                CollectObjects();
                s_pick.Clear();
                Vector2 c = new Vector2(cam.x, cam.z);
                float reach = 350f;
                foreach (FoamObj o in s_objs)
                    if (SegDist(c, o.a, o.b) - o.r < reach) s_pick.Add(o);
                int most = Mathf.Clamp(WaterQuality.foamObjects, 0, MaxFoamObjects);
                if (s_pick.Count > most)
                    s_pick.Sort((x, y) => SegDist(c, x.a, x.b).CompareTo(SegDist(c, y.a, y.b)));
                n = Mathf.Min(most, s_pick.Count);
                for (int i = 0; i < n; i++)
                {
                    FoamObj o = s_pick[i];
                    s_seg[i] = new Vector4(o.a.x, o.a.y, o.b.x, o.b.y);
                    s_info[i] = new Vector4(o.r, o.k, 0f, 0f);
                }
            }
            for (int i = n; i < MaxFoamObjects; i++) { s_seg[i] = Vector4.zero; s_info[i] = Vector4.zero; }
            Shader.SetGlobalVectorArray(IdFoamSeg, s_seg);
            Shader.SetGlobalVectorArray(IdFoamInfo, s_info);
            Shader.SetGlobalFloat(IdFoamCount, n);
        }

        static float SegDist(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-4f));
            return (p - (a + ab * t)).magnitude;
        }
    }
}
