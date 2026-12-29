using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SailSim
{
    /// <summary>
    /// Visual wake: a turbulent foam trail behind the transom plus two diverging bow-wave arms
    /// (Kelvin wake). Each is a world-space ribbon of points dropped as the boat moves; the ribbon
    /// is draped over the water surface every frame, widens and breaks up with age.
    /// The bow-wave arms also raise real ridges in the water mesh: their points are pushed to the
    /// SailSim/Water shader as globals, and <see cref="WakeHeight"/> evaluates the same function on
    /// the CPU so the foam sits on the crests.
    /// Purely cosmetic: the physics (EnvironmentManager.GetWaterHeight) does not see the ridges.
    /// </summary>
    public class BoatWake : MonoBehaviour
    {
        /// <summary>
        /// Kept for older callers; no longer limits anything. Every boat's bow-wave ridges can show in the water: per
        /// camera the nearest boat gets 32 points an arm (_SailSimWake), the next three 12 (_SailSimWake2), see
        /// <see cref="PushNearest"/>.
        /// </summary>
        public bool writeWaterRidge = true;
        /// <summary>Velocity used when there is no Sailboat on this object (e.g. kinematic NPC boats).</summary>
        public Vector3 externalVelocity;

        [Header("General")]
        [Tooltip("Speed (m/s) below which no wake is produced.")]
        public float minSpeed = 0.25f;
        [Tooltip("Speed (m/s) at which the wake reaches full intensity.")]
        public float fullSpeed = 2.8f;
        [Tooltip("Height of the ribbons above the water surface (m).")]
        public float surfaceOffset = 0.03f;
        [Tooltip("Distance between trail points (m).")]
        public float pointSpacing = 0.6f;

        [Header("Stern wake")]
        public Vector3 sternEmitLocal = new Vector3(0f, 0f, -3.0f);
        public float sternLifetime = 11f;
        public float sternStartHalfWidth = 0.65f;
        [Tooltip("Half-width growth, m per sqrt(s).")]
        public float sternSpread = 0.55f;
        public float sternIntensity = 0.9f;

        [Header("Bow waves")]
        public Vector3 bowEmitLocal = new Vector3(0.5f, 0f, 2.1f);
        public float bowLifetime = 7f;
        public float bowStartHalfWidth = 0.14f;
        public float bowSpread = 0.18f;
        public float bowIntensity = 0.8f;
        [Tooltip("Outward drift as a fraction of boat speed. tan(19.5 deg) = 0.35 gives the Kelvin wake angle.")]
        public float kelvinRatio = 0.35f;

        [Header("Bow-wave ridges in the water mesh")]
        [Tooltip("Crest height at full speed (m).")]
        public float ridgeHeight = 0.16f;
        [Tooltip("Crest half-width when fresh (m).")]
        public float ridgeHalfWidth = 0.8f;
        [Tooltip("Crest half-width growth, m per sqrt(s).")]
        public float ridgeSpread = 0.35f;

        struct Pt
        {
            public Vector2 pos;     // world xz
            public Vector2 drift;   // world xz velocity
            public float birth;
            public float strength;
            public float along;     // accumulated length (m), for uv.y
        }

        class Trail
        {
            public string name;
            public Vector3 emitLocal;
            public float lifetime, startHalfWidth, spread, intensity, edgePower;
            public float side;      // -1 port, +1 starboard, 0 centre (drift direction)
            public readonly List<Pt> pts = new List<Pt>();
            public Mesh mesh;
            public GameObject go;
            public MaterialPropertyBlock mpb;
            public Vector2? head;   // live emitter position this frame, null when not emitting
        }

        const int Columns = 5;

        Sailboat boat;
        Material mat;
        readonly List<Trail> trails = new List<Trail>();
        Vector3 lastBoatPos;
        bool haveLast;

        readonly List<Vector3> verts = new List<Vector3>();
        readonly List<Vector2> uvs = new List<Vector2>();
        readonly List<Color> cols = new List<Color>();
        readonly List<int> tris = new List<int>();

        static readonly int IdColor = Shader.PropertyToID("_Color");
        static readonly int IdEdgePower = Shader.PropertyToID("_EdgePower");
        static readonly int IdWake = Shader.PropertyToID("_SailSimWake");
        static readonly int IdWakeInfo = Shader.PropertyToID("_SailSimWakeInfo");
        static readonly int IdWakeBounds = Shader.PropertyToID("_SailSimWakeBounds");

        // Must match SailSim/Water: 2 arms x 32 points of (x, z, amplitude, halfWidth).
        const int RidgeArms = 2;
        const int RidgePointsPerArm = 32;
        readonly Vector4[] ridge = new Vector4[RidgeArms * RidgePointsPerArm];
        readonly int[] ridgeCount = new int[RidgeArms];
        Vector4 ridgeBounds;

        static readonly List<BoatWake> s_all = new List<BoatWake>();
        static readonly List<BoatWake> s_near = new List<BoatWake>();
        public const int ExtraSlots = 3;
        public const int ExtraPointsPerArm = 12;
        static readonly Vector4[] s_extra = new Vector4[ExtraSlots * RidgeArms * ExtraPointsPerArm];
        static readonly Vector4[] s_extraInfo = new Vector4[ExtraSlots];
        static readonly Vector4[] s_extraBounds = new Vector4[ExtraSlots];
        static readonly int[] s_cnt = new int[RidgeArms];
        static readonly int IdWake2 = Shader.PropertyToID("_SailSimWake2");
        static readonly int IdWakeInfo2 = Shader.PropertyToID("_SailSimWakeInfo2");
        static readonly int IdWakeBounds2 = Shader.PropertyToID("_SailSimWakeBounds2");

        void Awake()
        {
            boat = GetComponent<Sailboat>();
            Shader sh = Shader.Find("SailSim/Wake");
            if (sh == null)
            {
                Debug.LogWarning("BoatWake: shader SailSim/Wake not found, wake disabled.");
                enabled = false;
                return;
            }
            mat = new Material(sh) { name = "SailSimWake" };

            trails.Add(MakeTrail("WakeStern", sternEmitLocal, sternLifetime, sternStartHalfWidth, sternSpread,
                sternIntensity, 1.6f, 0f));
            Vector3 bowStbd = bowEmitLocal;
            Vector3 bowPort = new Vector3(-bowEmitLocal.x, bowEmitLocal.y, bowEmitLocal.z);
            trails.Add(MakeTrail("WakeBowStbd", bowStbd, bowLifetime, bowStartHalfWidth, bowSpread,
                bowIntensity, 2.5f, 1f));
            trails.Add(MakeTrail("WakeBowPort", bowPort, bowLifetime, bowStartHalfWidth, bowSpread,
                bowIntensity, 2.5f, -1f));
        }

        Trail MakeTrail(string name, Vector3 emit, float life, float w0, float spread, float intensity,
                        float edgePower, float side)
        {
            var t = new Trail
            {
                name = name, emitLocal = emit, lifetime = life, startHalfWidth = w0, spread = spread,
                intensity = intensity, edgePower = edgePower, side = side,
                mesh = new Mesh { name = name },
                go = new GameObject(name) { layer = WaterEffects.WaterLayer },
                mpb = new MaterialPropertyBlock(),
            };
            t.mesh.MarkDynamic();
            t.go.AddComponent<MeshFilter>().sharedMesh = t.mesh;
            var mr = t.go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return t;
        }

        void OnDestroy()
        {
            DisableRidges();
            foreach (var t in trails)
            {
                if (t.go != null) Destroy(t.go);
                if (t.mesh != null) Destroy(t.mesh);
            }
            if (mat != null) Destroy(mat);
        }

        void OnDisable()
        {
            s_all.Remove(this);
            DisableRidges();
            foreach (var t in trails) if (t.go != null) t.go.SetActive(false);
        }

        void OnEnable()
        {
            if (!s_all.Contains(this)) s_all.Add(this);
            foreach (var t in trails) if (t.go != null) t.go.SetActive(true);
            haveLast = false;
        }

        public void Clear()
        {
            foreach (var t in trails) t.pts.Clear();
            ridgeCount[0] = ridgeCount[1] = 0;
        }

        void DisableRidges()
        {
            ridgeCount[0] = ridgeCount[1] = 0;
            ridgeBounds = Vector4.zero;
        }

        bool HasRidge { get { return ridgeCount[0] >= 2 || ridgeCount[1] >= 2; } }

        /// <summary>
        /// The ridges of the boats nearest a camera into the water shader's globals: the nearest with all its points,
        /// the next three downsampled to 12 points an arm. Called per camera before it draws the water.
        /// </summary>
        public static void PushNearest(Vector3 cam)
        {
            s_near.Clear();
            foreach (BoatWake w in s_all) if (w != null && w.isActiveAndEnabled && w.HasRidge) s_near.Add(w);
            Vector2 c = new Vector2(cam.x, cam.z);
            if (s_near.Count > 1)
                s_near.Sort((a, b) => (new Vector2(a.ridgeBounds.x, a.ridgeBounds.y) - c).sqrMagnitude
                    .CompareTo((new Vector2(b.ridgeBounds.x, b.ridgeBounds.y) - c).sqrMagnitude));
            if (s_near.Count == 0) Shader.SetGlobalVector(IdWakeInfo, Vector4.zero);
            else
            {
                BoatWake w = s_near[0];
                Shader.SetGlobalVectorArray(IdWake, w.ridge);
                Shader.SetGlobalVector(IdWakeInfo, new Vector4(w.ridgeCount[0], w.ridgeCount[1], 1f, 0f));
                Shader.SetGlobalVector(IdWakeBounds, w.ridgeBounds);
            }
            for (int s = 0; s < ExtraSlots; s++)
            {
                BoatWake w = s + 1 < s_near.Count ? s_near[s + 1] : null;
                if (w == null) { s_extraInfo[s] = Vector4.zero; s_extraBounds[s] = Vector4.zero; continue; }
                for (int arm = 0; arm < RidgeArms; arm++)
                {
                    int n = w.ridgeCount[arm];
                    int m = n < 2 ? 0 : Mathf.Min(n, ExtraPointsPerArm);
                    s_cnt[arm] = m;
                    for (int j = 0; j < m; j++)
                    {
                        int i = Mathf.RoundToInt(j * (n - 1) / (float)(m - 1));
                        s_extra[(s * RidgeArms + arm) * ExtraPointsPerArm + j] = w.ridge[arm * RidgePointsPerArm + i];
                    }
                }
                s_extraInfo[s] = new Vector4(s_cnt[0], s_cnt[1], 1f, 0f);
                s_extraBounds[s] = w.ridgeBounds;
            }
            Shader.SetGlobalVectorArray(IdWake2, s_extra);
            Shader.SetGlobalVectorArray(IdWakeInfo2, s_extraInfo);
            Shader.SetGlobalVectorArray(IdWakeBounds2, s_extraBounds);
        }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            float now = Time.time;
            Vector3 boatPos = transform.position;

            // Teleport (reset): drop the old trails instead of stretching them across the map.
            if (haveLast && (boatPos - lastBoatPos).sqrMagnitude > 100f) Clear();
            lastBoatPos = boatPos;
            haveLast = true;

            Vector3 v = boat != null && boat.Body != null ? boat.Body.linearVelocity : externalVelocity;
            Vector2 vel = new Vector2(v.x, v.z);
            float speed = vel.magnitude;
            float strength = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(minSpeed, fullSpeed, speed));

            Vector3 right3 = transform.right;
            Vector2 right = new Vector2(right3.x, right3.z);
            if (right.sqrMagnitude > 1e-6f) right.Normalize();

            EnvironmentManager env = EnvironmentManager.Instance;
            Color foam = FoamColour();

            foreach (var t in trails)
            {
                // age, drift and expire
                for (int i = 0; i < t.pts.Count; i++)
                {
                    Pt p = t.pts[i];
                    p.pos += p.drift * dt;
                    t.pts[i] = p;
                }
                while (t.pts.Count > 0 && now - t.pts[0].birth > t.lifetime) t.pts.RemoveAt(0);

                Vector3 e3 = transform.TransformPoint(t.emitLocal);
                Vector2 emit = new Vector2(e3.x, e3.z);
                bool emitting = speed > minSpeed && !(boat != null && boat.IsCapsized);

                if (emitting)
                {
                    float gap = t.pts.Count > 0 ? (emit - t.pts[t.pts.Count - 1].pos).magnitude : float.MaxValue;
                    if (gap >= pointSpacing)
                    {
                        float along = t.pts.Count > 0 ? t.pts[t.pts.Count - 1].along + Mathf.Min(gap, 5f) : 0f;
                        t.pts.Add(new Pt
                        {
                            pos = emit,
                            drift = right * (t.side * kelvinRatio * speed),
                            birth = now,
                            strength = strength,
                            along = along,
                        });
                    }
                }

                t.head = emitting ? emit : (Vector2?)null;
            }

            PushRidges(now, strength);

            foreach (var t in trails)
            {
                t.mpb.SetColor(IdColor, foam);
                t.mpb.SetFloat(IdEdgePower, t.edgePower);
                t.go.GetComponent<MeshRenderer>().SetPropertyBlock(t.mpb);
                BuildMesh(t, env, now, t.head, strength);
            }
        }

        // ------------------------------------------------------------------ ridges

        /// <summary>Downsamples the two bow arms into the shader's fixed-size arrays.</summary>
        void PushRidges(float now, float headStrength)
        {
            float cx = 0f, cz = 0f;
            int total = 0;
            for (int arm = 0; arm < RidgeArms; arm++)
            {
                Trail t = trails[1 + arm];
                int n = t.pts.Count + (t.head.HasValue ? 1 : 0);
                int m = Mathf.Min(n, RidgePointsPerArm);
                ridgeCount[arm] = m < 2 ? 0 : m;
                for (int j = 0; j < m; j++)
                {
                    // spread the samples over the whole trail, always keeping both ends
                    int i = m < 2 ? 0 : Mathf.RoundToInt(j * (n - 1) / (float)(m - 1));
                    Vector2 pos;
                    float age, s;
                    if (i < t.pts.Count)
                    {
                        Pt p = t.pts[i];
                        pos = p.pos; age = now - p.birth; s = p.strength;
                    }
                    else
                    {
                        pos = t.head.Value; age = 0f; s = headStrength;
                    }
                    float a01 = Mathf.Clamp01(age / t.lifetime);
                    float amp = j == 0 ? 0f : ridgeHeight * s * (1f - a01);
                    float w = ridgeHalfWidth + ridgeSpread * Mathf.Sqrt(age);
                    ridge[arm * RidgePointsPerArm + j] = new Vector4(pos.x, pos.y, amp, w);
                    cx += pos.x; cz += pos.y; total++;
                }
            }

            if (total == 0)
            {
                ridgeBounds = Vector4.zero;
                return;
            }

            cx /= total; cz /= total;
            float r2 = 0f;
            for (int arm = 0; arm < RidgeArms; arm++)
                for (int j = 0; j < ridgeCount[arm]; j++)
                {
                    Vector4 v = ridge[arm * RidgePointsPerArm + j];
                    float dx = v.x - cx, dz = v.y - cz;
                    r2 = Mathf.Max(r2, dx * dx + dz * dz);
                }
            float maxW = ridgeHalfWidth + ridgeSpread * Mathf.Sqrt(bowLifetime);
            ridgeBounds = new Vector4(cx, cz, Mathf.Sqrt(r2) + 3f * maxW, 0f);
            // the water grids pick the nearest boats per camera (PushNearest, WaterEffects)
        }

        /// <summary>Height of the bow-wave ridges at a world position (same function as the water shader).</summary>
        public float WakeHeight(float x, float z)
        {
            float dx = x - ridgeBounds.x, dz = z - ridgeBounds.y;
            if (dx * dx + dz * dz >= ridgeBounds.z * ridgeBounds.z) return 0f;
            float h = 0f;
            for (int arm = 0; arm < RidgeArms; arm++)
            {
                int count = ridgeCount[arm];
                if (count < 2) continue;
                int b = arm * RidgePointsPerArm;
                float best = float.MaxValue, amp = 0f, w = 1f;
                for (int i = 0; i + 1 < count; i++)
                {
                    Vector4 a = ridge[b + i], c = ridge[b + i + 1];
                    float abx = c.x - a.x, abz = c.y - a.y;
                    float t = Mathf.Clamp01(((x - a.x) * abx + (z - a.y) * abz) / Mathf.Max(abx * abx + abz * abz, 1e-4f));
                    float qx = x - (a.x + abx * t), qz = z - (a.y + abz * t);
                    float d2 = qx * qx + qz * qz;
                    if (d2 < best)
                    {
                        best = d2;
                        amp = Mathf.Lerp(a.z, c.z, t);
                        w = Mathf.Lerp(a.w, c.w, t);
                    }
                }
                float x2 = best / Mathf.Max(w * w, 1e-4f);
                h += amp * Mathf.Exp(-x2) * (1f - 0.8f * x2);
            }
            return h;
        }

        void BuildMesh(Trail t, EnvironmentManager env, float now, Vector2? head, float headStrength)
        {
            verts.Clear(); uvs.Clear(); cols.Clear(); tris.Clear();

            int n = t.pts.Count + (head.HasValue ? 1 : 0);
            if (n < 2)
            {
                t.mesh.Clear();
                return;
            }

            for (int i = 0; i < n; i++)
            {
                Vector2 pos;
                float age, s, along;
                if (i < t.pts.Count)
                {
                    Pt p = t.pts[i];
                    pos = p.pos; age = now - p.birth; s = p.strength; along = p.along;
                }
                else
                {
                    Pt last = t.pts[t.pts.Count - 1];
                    pos = head.Value; age = 0f; s = headStrength;
                    along = last.along + (head.Value - last.pos).magnitude;
                }

                // Tangent from neighbours (points run oldest -> newest).
                Vector2 prev = i > 0 ? PosAt(t, i - 1, head) : pos;
                Vector2 next = i < n - 1 ? PosAt(t, i + 1, head) : pos;
                Vector2 tan = next - prev;
                if (tan.sqrMagnitude < 1e-8f) tan = Vector2.up;
                tan.Normalize();
                Vector2 lat = new Vector2(tan.y, -tan.x);

                float a01 = Mathf.Clamp01(age / t.lifetime);
                float halfWidth = t.startHalfWidth + t.spread * Mathf.Sqrt(age);
                float fadeOut = (1f - a01) * (1f - a01);
                float fadeIn = Mathf.Clamp01(age / 0.15f + 0.35f);   // soften the very tip at the emitter
                float alpha = t.intensity * s * fadeOut * fadeIn;
                // The oldest point fades to zero so the trail ends softly.
                if (i == 0) alpha = 0f;

                for (int c = 0; c < Columns; c++)
                {
                    float u = Mathf.Lerp(-1f, 1f, c / (float)(Columns - 1));
                    Vector2 q = pos + lat * (u * halfWidth);
                    float y = (env != null ? env.GetWaterHeight(new Vector3(q.x, 0f, q.y)) : 0f)
                              + WakeHeight(q.x, q.y) + surfaceOffset;
                    verts.Add(new Vector3(q.x, y, q.y));
                    uvs.Add(new Vector2(u, along));
                    cols.Add(new Color(1f, a01, 1f, alpha));
                }
            }

            for (int i = 0; i < n - 1; i++)
            {
                int r0 = i * Columns, r1 = (i + 1) * Columns;
                for (int c = 0; c < Columns - 1; c++)
                {
                    tris.Add(r0 + c); tris.Add(r1 + c); tris.Add(r0 + c + 1);
                    tris.Add(r0 + c + 1); tris.Add(r1 + c); tris.Add(r1 + c + 1);
                }
            }

            t.mesh.Clear();
            t.mesh.SetVertices(verts);
            t.mesh.SetUVs(0, uvs);
            t.mesh.SetColors(cols);
            t.mesh.SetTriangles(tris, 0, true);
        }

        static Vector2 PosAt(Trail t, int i, Vector2? head)
        {
            return i < t.pts.Count ? t.pts[i].pos : head.Value;
        }

        static Color FoamColour()
        {
            Color baseCol = new Color(0.93f, 0.97f, 0.98f, 1f);
            Light sun = RenderSettings.sun;
            if (sun == null) return baseCol;
            float elevation = Mathf.Clamp01(-sun.transform.forward.y * 1.5f);
            float k = Mathf.Clamp(sun.intensity * (0.45f + 0.55f * elevation), 0.35f, 1.05f);
            Color c = baseCol * Color.Lerp(Color.white, sun.color, 0.5f) * k;
            c.a = 1f;
            return c;
        }
    }
}
