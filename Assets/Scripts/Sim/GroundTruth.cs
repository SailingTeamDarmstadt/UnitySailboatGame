using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SailSim
{
    /// <summary>
    /// Says what an object is for the ground truth (<see cref="GroundTruth"/>), where its components do not:
    /// landmarks and rocks get one when they are built.
    /// </summary>
    public class GroundTruthTag : MonoBehaviour
    {
        public GroundTruth.Class cls = GroundTruth.Class.Other;
        public string id;
        public string kind;
        public string description;

        public static void Add(GameObject go, GroundTruth.Class cls, string id, string kind, string description)
        {
            if (go == null) return;
            GroundTruthTag t = go.GetComponent<GroundTruthTag>();
            if (t == null) t = go.AddComponent<GroundTruthTag>();
            t.cls = cls;
            t.id = id;
            t.kind = kind;
            t.description = description;
        }
    }

    /// <summary>
    /// Per-frame ground truth for a camera, rendered by Unity right after (and with the pose of) the camera image:
    /// a class per pixel, an instance per pixel (every buoy, landmark, boat and hazard its own number), the distance per
    /// pixel (metres from the camera along the view ray, 0 for the sky), and from those the 2D boxes of what is in
    /// view. Fog, rain, foam and the glow of lamps do not exist for it; the water is drawn with the same Gerstner waves, whirlpool
    /// funnels and boat waves as SailSim/Water, so the horizon line and the troughs match the image. Trees, bushes and reeds are land.
    ///
    /// Everything is drawn with one flat shader (Resources/SailSimGT.shader, the water with SailSimGTWater.shader) into a
    /// float render target, read back once. Rows of the arrays run bottom to top (Unity's order); the encoders flip them
    /// to images (top row first), and boxes are in image pixels (x right, y down, origin top left).
    /// </summary>
    public static class GroundTruth
    {
        public enum Class
        {
            Sky = 0,
            Water = 1,
            Land = 2,        // terrain, trees, bushes, reeds
            OwnBoat = 3,     // the boat the camera is on (or follows)
            OtherBoat = 4,   // other sailboats, motorboats
            Mark = 5,        // buoys, poles, the committee boat: loaded.buoys / course marks
            Landmark = 6,    // loaded.landmarks
            Hazard = 7,      // rocks, barrels, whales, boost pickups, whirlpools
            Other = 8,       // anything not known
            Overlay = 9,     // game aids drawn in the world (the rounding arrows; gust patches are left out: the water under them)
        }

        public static readonly string[] ClassNames =
            { "sky", "water", "land", "own_boat", "other_boat", "mark", "landmark", "hazard", "other", "overlay" };

        /// <summary>One identified thing of the world: its instance number and what the protocol calls it.</summary>
        public sealed class Item
        {
            public int instance;
            public Class cls;
            public string id;
            public string kind;
            public string description;
            public Vector3 anchor;        // world point for the projected position (a buoy's waterline, ...)
            public bool always;           // listed even when not in the image (marks, landmarks, boats)
            public Sailboat boat;
            public FloatingMark mark;
            // filled per frame
            public int pixels, x0, y0, x1, y1;
            public float minDist;
            public Bounds bounds;         // world bounds of its renderers this frame
            public bool hasBounds;
        }

        /// <summary>A frame's ground truth: per pixel arrays (bottom row first) and the items with their boxes.</summary>
        public sealed class Frame
        {
            public int width, height;
            public byte[] cls;
            public ushort[] instance;
            public float[] distance;
            public List<Item> items;
            public Camera camera;
            public Sailboat ownBoat;
            public Matrix4x4 view, proj;   // the camera's, with the image's aspect
            public float renderMs;
        }

        /// <summary>What one strip of a frame shows of an instance.</summary>
        sealed class Seen
        {
            public int pixels, x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
            public float minDist = float.MaxValue;
        }

        sealed class Entry
        {
            public Renderer r;
            public Class cls;
            public int instance;
            public bool water;
            public Sailboat boat;      // own boat or not is decided per frame
            public int subMeshes;
            public bool foliage;       // leaf cards: cut out and swayed like SailSim/Foliage
            public LODGroup lod;       // drawn while the group's size on the screen is in [lodMin, lodMax)
            public float lodMin, lodMax;
        }

        static Material s_mat, s_waterMat;
        static RenderTexture s_rt;
        static Texture2D s_read;
        static Vector4[] s_pixels;
        static CommandBuffer s_cmd;
        static Mesh s_plane;
        static readonly Dictionary<int, Entry> s_entries = new Dictionary<int, Entry>();
        static readonly List<Entry> s_active = new List<Entry>();
        static readonly List<Item> s_items = new List<Item>();
        static readonly Dictionary<int, Item> s_byInstance = new Dictionary<int, Item>();
        static readonly Dictionary<UnityEngine.Object, Item> s_byOwner = new Dictionary<UnityEngine.Object, Item>();
        static int s_world = -1, s_rendererCount = -1;
        static readonly Vector4[] s_planes = new Vector4[6];

        static readonly int IdClass = Shader.PropertyToID("_GTClass");
        static readonly int IdInstance = Shader.PropertyToID("_GTInstance");
        static readonly int IdCamPos = Shader.PropertyToID("_GTCamPos");

        public static bool Available { get { return SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null && Shaders(); } }

        static bool Shaders()
        {
            if (s_mat != null && s_waterMat != null) return true;
            Shader sh = Resources.Load<Shader>("SailSimGT");
            Shader shw = Resources.Load<Shader>("SailSimGTWater");
            if (sh == null || shw == null || !sh.isSupported || !shw.isSupported) return false;
            s_mat = new Material(sh) { hideFlags = HideFlags.HideAndDontSave };
            s_waterMat = new Material(shw) { hideFlags = HideFlags.HideAndDontSave };
            return true;
        }

        /// <summary>
        /// Renders the ground truth of cam (its pose, projection and culling mask, as it is now). ownBoat: the boat the
        /// camera belongs to (class own_boat); boatId names the boats (protocol ids), null = their GameObject names.
        /// </summary>
        public static Frame Render(Camera cam, int width, int height, Sailboat ownBoat, Func<Sailboat, string> boatId)
        {
            if (cam == null || !Available) return null;
            var watch = System.Diagnostics.Stopwatch.StartNew();
            Refresh(boatId);

            if (s_rt == null || s_rt.width != width || s_rt.height != height)
            {
                if (s_rt != null) s_rt.Release();
                s_rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear)
                {
                    antiAliasing = 1, filterMode = FilterMode.Point, name = "SailSim GT",
                };
                s_rt.Create();
                s_read = new Texture2D(width, height, TextureFormat.RGBAFloat, false, true);
            }
            if (s_cmd == null) s_cmd = new CommandBuffer { name = "SailSim GT" };
            CommandBuffer cmd = s_cmd;
            cmd.Clear();
            cmd.SetRenderTarget(s_rt);
            cmd.ClearRenderTarget(true, true, new Color(0f, 0f, 0f, 0f));
            // the projection for this image's aspect (cam.projectionMatrix follows the screen once the camera image is done)
            Matrix4x4 view = cam.worldToCameraMatrix, proj = Projection(cam, width, height);
            cmd.SetViewProjectionMatrices(view, proj);
            Vector3 cp = cam.transform.position;
            BoatWake.PushNearest(cp);       // the water is drawn with the waves of the boats
            cmd.SetGlobalVector(IdCamPos, new Vector4(cp.x, cp.y, cp.z, 0f));

            // the water beyond the water mesh: a wide plane just under the lowest trough
            float far = Mathf.Max(100f, cam.farClipPlane);
            cmd.SetGlobalFloat(IdClass, (float)Class.Water);
            cmd.SetGlobalFloat(IdInstance, 0f);
            cmd.DrawMesh(Plane(), Matrix4x4.TRS(new Vector3(cp.x, -LowestTrough(), cp.z), Quaternion.identity, new Vector3(far, 1f, far)), s_mat, 0, 0);

            FrustumPlanes(proj * view, s_planes);
            int mask = cam.cullingMask;
            foreach (Item it in s_items) it.hasBounds = false;
            foreach (Entry e in s_active)
            {
                Renderer r = e.r;
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                if ((mask & (1 << r.gameObject.layer)) == 0) continue;
                Item owner;
                if (e.instance != 0 && s_byInstance.TryGetValue(e.instance, out owner))
                {
                    if (owner.hasBounds) owner.bounds.Encapsulate(r.bounds); else { owner.bounds = r.bounds; owner.hasBounds = true; }
                }
                if (!e.water && !InFrustum(s_planes, r.bounds)) continue;
                if (e.lod != null && !LodShown(e, cam)) continue;
                Class c = e.cls;
                if (e.boat != null) c = e.boat == ownBoat ? Class.OwnBoat : Class.OtherBoat;
                cmd.SetGlobalFloat(IdClass, (float)c);
                cmd.SetGlobalFloat(IdInstance, e.instance);
                Material m = e.water ? s_waterMat : s_mat;
                for (int s = 0; s < e.subMeshes; s++) cmd.DrawRenderer(r, m, s, e.foliage ? 1 : 0);
            }
            RenderTexture prev = RenderTexture.active;
            Graphics.ExecuteCommandBuffer(cmd);
            RenderTexture.active = s_rt;
            s_read.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);     // no Apply: only read here, never drawn
            RenderTexture.active = prev;

            var f = new Frame
            {
                width = width, height = height, camera = cam, ownBoat = ownBoat, view = view, proj = proj,
                cls = new byte[width * height], instance = new ushort[width * height], distance = new float[width * height],
                items = s_items,
            };
            foreach (Item it in s_items) { it.pixels = 0; it.x0 = int.MaxValue; it.y0 = int.MaxValue; it.x1 = -1; it.y1 = -1; it.minDist = float.MaxValue; }
            // every pixel, the rows shared out over the processor's cores; each strip counts its own, added up after
            int count = width * height, strips = Mathf.Clamp(System.Environment.ProcessorCount, 1, 16);
            if (s_pixels == null || s_pixels.Length != count) s_pixels = new Vector4[count];
            s_read.GetRawTextureData<Vector4>().CopyTo(s_pixels);
            Vector4[] px = s_pixels;
            var found = new Dictionary<int, Seen>[strips];
            System.Threading.Tasks.Parallel.For(0, strips, k =>
            {
                var mine = found[k] = new Dictionary<int, Seen>();
                Seen cur = null;
                int curInst = 0;
                for (int row = (int)((long)height * k / strips), end = (int)((long)height * (k + 1) / strips); row < end; row++)
                {
                    int y = height - 1 - row;      // image pixels, top row 0
                    for (int x = 0, i = row * width; x < width; x++, i++)
                    {
                        Vector4 p = px[i];
                        int c = Mathf.Clamp(Mathf.RoundToInt(p.x), 0, 255);
                        f.cls[i] = (byte)c;
                        f.distance[i] = c == (int)Class.Sky ? 0f : p.z;
                        if (p.y == 0f) continue;   // no instance (the array is zero already)
                        int inst = Mathf.Clamp(Mathf.RoundToInt(p.y), 0, 65535);
                        f.instance[i] = (ushort)inst;
                        if (inst == 0) continue;
                        if (inst != curInst)
                        {
                            curInst = inst;
                            if (!mine.TryGetValue(inst, out cur)) mine[inst] = cur = new Seen();
                        }
                        cur.pixels++;
                        if (x < cur.x0) cur.x0 = x;
                        if (x > cur.x1) cur.x1 = x;
                        if (y < cur.y0) cur.y0 = y;
                        if (y > cur.y1) cur.y1 = y;
                        if (p.z < cur.minDist) cur.minDist = p.z;
                    }
                }
            });
            foreach (Dictionary<int, Seen> strip in found)
                foreach (KeyValuePair<int, Seen> kv in strip)
                {
                    Item it;
                    if (!s_byInstance.TryGetValue(kv.Key, out it)) continue;
                    Seen b = kv.Value;
                    it.pixels += b.pixels;
                    it.x0 = Mathf.Min(it.x0, b.x0); it.x1 = Mathf.Max(it.x1, b.x1);
                    it.y0 = Mathf.Min(it.y0, b.y0); it.y1 = Mathf.Max(it.y1, b.y1);
                    it.minDist = Mathf.Min(it.minDist, b.minDist);
                }
            f.renderMs = (float)watch.Elapsed.TotalMilliseconds;
            return f;
        }

        // ------------------------------------------------------------------ encodings

        /// <summary>The classes as an 8-bit grayscale PNG (value = class id).</summary>
        public static byte[] ClassPng(Frame f)
        {
            var v = new ushort[f.cls.Length];
            for (int i = 0; i < v.Length; i++) v[i] = f.cls[i];
            return GrayPng.Encode(f.width, f.height, v, 8);
        }

        /// <summary>The instances as a 16-bit grayscale PNG (value = instance, 0 = none).</summary>
        public static byte[] InstancePng(Frame f) { return GrayPng.Encode(f.width, f.height, f.instance, 16); }

        /// <summary>The distance as a 16-bit grayscale PNG in units of unit metres (0 = sky, 65535 = that far or more).</summary>
        public static byte[] DistancePng(Frame f, float unit)
        {
            var v = new ushort[f.distance.Length];
            for (int i = 0; i < v.Length; i++)
            {
                float d = f.distance[i];
                v[i] = d <= 0f ? (ushort)0 : (ushort)Mathf.Clamp(Mathf.RoundToInt(d / unit), 1, 65535);
            }
            return GrayPng.Encode(f.width, f.height, v, 16);
        }

        /// <summary>
        /// The things of the frame: every mark, landmark and boat (in the image or not) and every hazard that is visible,
        /// each with its instance, class, id, kind, description, visible pixel count, box (x0, y0, x1, y1 inclusive, image
        /// pixels), whether the box touches the image edge, its distance (nearest visible pixel, else from the camera to its
        /// anchor), and the anchor projected into the image (pixels, null behind the camera) with in_view (inside the image).
        /// </summary>
        public static List<Dictionary<string, object>> Objects(Frame f)
        {
            var list = new List<Dictionary<string, object>>();
            float fogStart = 120f, fogEnd = 900f;
            WaterSurface ws = UnityEngine.Object.FindFirstObjectByType<WaterSurface>();
            if (ws != null) { fogStart = ws.fogStart; fogEnd = Mathf.Max(ws.fogStart + 1f, ws.fogEnd); }
            Camera cam = f.camera;
            Vector3 cp = cam.transform.position;
            foreach (Item it in f.items)
            {
                bool visible = it.pixels > 0;
                if (!visible && !it.always) continue;
                Vector3 a = it.mark != null ? it.mark.transform.position : it.boat != null ? it.boat.transform.position : it.anchor;
                Vector3 va = f.view.MultiplyPoint3x4(a);           // camera looks down -z
                Vector4 clip = f.proj * new Vector4(va.x, va.y, va.z, 1f);
                bool ahead = va.z < 0f && clip.w > 0f;
                float u = ahead ? (clip.x / clip.w * 0.5f + 0.5f) * f.width : 0f;
                float v = ahead ? (0.5f - clip.y / clip.w * 0.5f) * f.height : 0f;
                bool inView = ahead && u >= 0f && u < f.width && v >= 0f && v < f.height;
                // its height in the image were nothing in front: under a pixel or two it can vanish without being hidden
                float sizePx = 0f;
                if (ahead && it.hasBounds)
                {
                    float depth = -f.view.MultiplyPoint3x4(it.bounds.center).z;
                    float h = 2f * it.bounds.extents.y;
                    sizePx = f.camera.orthographic ? h / (2f * f.camera.orthographicSize) * f.height
                                                   : h * f.proj.m11 * 0.5f * f.height / Mathf.Max(0.01f, depth);
                }
                var o = new Dictionary<string, object>
                {
                    { "instance", it.instance },
                    { "class", ClassNames[(int)(it.boat != null && it.boat == f.ownBoat ? Class.OwnBoat : it.cls)] },
                    { "id", it.id },
                    { "kind", it.kind },
                    { "description", it.description },
                    { "visible", visible },
                    { "pixels", it.pixels },
                    { "bbox", visible ? new List<object> { it.x0, it.y0, it.x1, it.y1 } : null },
                    { "truncated", visible && (it.x0 == 0 || it.y0 == 0 || it.x1 == f.width - 1 || it.y1 == f.height - 1) },
                    { "distance", Math.Round(visible ? it.minDist : Vector3.Distance(cp, a), 2) },
                    { "anchor", ahead ? new List<object> { Math.Round(u, 1), Math.Round(v, 1) } : null },
                    { "in_view", inView },
                    { "size_px", Math.Round(sizePx, 1) },
                    // how much of it the fog lets through, as the shaders fog it: 1 clear, 0 lost in the fog
                    { "clarity", Math.Round(1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(fogStart, fogEnd,
                        visible ? it.minDist : Vector3.Distance(cp, a))), 3) },
                };
                list.Add(o);
            }
            return list;
        }

        /// <summary>The class ids by name, for a legend.</summary>
        public static List<object> ClassLegend()
        {
            var l = new List<object>();
            for (int i = 0; i < ClassNames.Length; i++) l.Add(ClassNames[i]);
            return l;
        }

        // ------------------------------------------------------------------ what is what

        /// <summary>Rebuilds the item list and the renderer table when the world changed (a new race, new renderers).</summary>
        static void Refresh(Func<Sailboat, string> boatId)
        {
            RaceManager race = RaceManager.Instance;
            int world = race != null ? race.GetInstanceID() * 31 + System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(race.Map) : 0;
            Renderer[] all = UnityEngine.Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
            if (world == s_world && all.Length == s_rendererCount && s_active.Count > 0)
            {
                foreach (Item it in s_items) if (it.boat != null && boatId != null) it.id = boatId(it.boat) ?? it.id;
                return;
            }
            BuildItems(race, boatId);   // a new world, or objects came or went
            s_world = world;
            s_rendererCount = all.Length;
            s_active.Clear();
            foreach (Renderer r in all)
            {
                if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
                Entry e;
                if (!s_entries.TryGetValue(r.GetInstanceID(), out e) || e.r != r)
                {
                    e = Classify(r, boatId);
                    s_entries[r.GetInstanceID()] = e;
                }
                if (e != null) s_active.Add(e);
            }
        }

        static void BuildItems(RaceManager race, Func<Sailboat, string> boatId)
        {
            s_items.Clear();
            s_byInstance.Clear();
            s_byOwner.Clear();
            s_entries.Clear();
            int next = 1;
            RaceMapDefinition map = race != null ? race.Map : null;
            if (race != null)
            {
                foreach (FloatingMark m in race.Marks)
                {
                    if (m == null) continue;
                    MarkSpec spec = null;
                    if (map != null) foreach (MarkSpec s in map.marks) if (s.id == m.id) { spec = s; break; }
                    var it = NewItem(ref next, Class.Mark, m.id, spec != null ? Protocol.Scenarios.KindName(spec.kind) : "buoy",
                                     MarkWords(spec), m.transform.position, true);
                    it.mark = m;
                    s_byOwner[m] = it;
                }
            }
            // landmarks, rocks: their tags (made when they were built)
            var tags = new List<GroundTruthTag>(UnityEngine.Object.FindObjectsByType<GroundTruthTag>(FindObjectsInactive.Exclude, FindObjectsSortMode.None));
            tags.Sort((a, b) => a.cls != b.cls ? a.cls.CompareTo(b.cls) : string.CompareOrdinal(a.id, b.id));
            foreach (GroundTruthTag t in tags)
            {
                var it = NewItem(ref next, t.cls, t.id, t.kind, t.description, t.transform.position, t.cls == Class.Landmark);
                s_byOwner[t] = it;
            }
            GameBootstrap boot = GameBootstrap.Instance;
            if (boot != null)
                foreach (Racer r in boot.Racers)
                {
                    if (r == null || r.Boat == null) continue;
                    var it = NewItem(ref next, Class.OtherBoat, (boatId != null ? boatId(r.Boat) : null) ?? r.Name, "sailboat", "sailboat", r.Boat.transform.position, true);
                    it.boat = r.Boat;
                    s_byOwner[r.Boat] = it;
                }
            { int k = 0; foreach (NpcBoat b in ByPosition(UnityEngine.Object.FindObjectsByType<NpcBoat>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)))
                s_byOwner[b] = NewItem(ref next, Class.OtherBoat, "npc-" + (k++), "motorboat", "motorboat", b.transform.position, false); }
            { int k = 0; foreach (FloatingBarrel b in ByPosition(UnityEngine.Object.FindObjectsByType<FloatingBarrel>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)))
                s_byOwner[b] = NewItem(ref next, Class.Hazard, "barrel-" + (k++), "barrel", "floating barrel", b.transform.position, false); }
            { int k = 0; foreach (Whale w in ByPosition(UnityEngine.Object.FindObjectsByType<Whale>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)))
                s_byOwner[w] = NewItem(ref next, Class.Hazard, "whale-" + (k++), "whale", "whale", w.transform.position, false); }
            { int k = 0; foreach (BoostPickup b in ByPosition(UnityEngine.Object.FindObjectsByType<BoostPickup>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)))
                s_byOwner[b] = NewItem(ref next, Class.Hazard, "pickup-" + (k++), "boost_pickup", "boost pickup", b.transform.position, false); }
            { int k = 0; foreach (Whirlpool w in ByPosition(UnityEngine.Object.FindObjectsByType<Whirlpool>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)))
                s_byOwner[w] = NewItem(ref next, Class.Hazard, "whirlpool-" + (k++), "whirlpool", "whirlpool", w.transform.position, false); }
        }

        // a fixed order whatever order Unity finds them in: by where they are
        static List<T> ByPosition<T>(T[] found) where T : Component
        {
            var l = new List<T>(found);
            l.Sort((a, b) =>
            {
                Vector3 p = a.transform.position, q = b.transform.position;
                return p.x != q.x ? p.x.CompareTo(q.x) : p.z.CompareTo(q.z);
            });
            return l;
        }

        static string MarkWords(MarkSpec spec)
        {
            if (spec == null) return "buoy";
            if (spec.kind == MarkKind.CommitteeBoat) return "committee boat";
            BuoyLook l = BuoyLook.Of(spec);
            return l != null ? l.Words() : "buoy";
        }

        static Item NewItem(ref int next, Class cls, string id, string kind, string desc, Vector3 anchor, bool always)
        {
            var it = new Item { instance = next++, cls = cls, id = id, kind = kind, description = desc, anchor = anchor, always = always };
            s_items.Add(it);
            s_byInstance[it.instance] = it;
            return it;
        }

        /// <summary>What a renderer shows; null = not drawn (the wake, rain, the sky).</summary>
        static Entry Classify(Renderer r, Func<Sailboat, string> boatId)
        {
            Transform t = r.transform;
            // the wake (its trails hang under the boat's root), the rain curtain and the glow of lamps: not things, left out
            Material m0 = r.sharedMaterial;
            string shader = m0 != null && m0.shader != null ? m0.shader.name : "";
            if (shader == RainShader || shader == Lamps.ShaderName || r.GetComponent<RainCurtain>() != null) return null;
            if (r.gameObject.name == "Protocol camera") return null;
            int subs = Mathf.Max(1, r.sharedMaterials.Length);
            MeshFilter mf = r.GetComponent<MeshFilter>();
            if (mf != null && mf.sharedMesh != null) subs = Mathf.Min(subs, Mathf.Max(1, mf.sharedMesh.subMeshCount));
            var e = new Entry { r = r, subMeshes = subs, cls = Class.Other, foliage = shader == FoliageShader };
            FindLod(e);
            if (r.GetComponentInParent<WaterSurface>() != null) { e.cls = Class.Water; e.water = true; return e; }
            // gust and lull patches: a faint tint on the water, so the water under them; rounding arrows: an overlay
            if (r.GetComponentInParent<WindPatchMarker>() != null) return null;
            if (r.GetComponentInParent<RoundingMarker>() != null) { e.cls = Class.Overlay; return e; }

            // the nearest owner up the hierarchy decides
            for (Transform p = t; p != null; p = p.parent)
            {
                Item it;
                GroundTruthTag tag = p.GetComponent<GroundTruthTag>();
                if (tag != null) { e.cls = tag.cls; if (s_byOwner.TryGetValue(tag, out it)) e.instance = it.instance; return e; }
                FloatingMark fm = p.GetComponent<FloatingMark>();
                if (fm != null) { e.cls = Class.Mark; if (s_byOwner.TryGetValue(fm, out it)) e.instance = it.instance; return e; }
                Sailboat sb = p.GetComponent<Sailboat>();
                if (sb != null) { e.cls = Class.OtherBoat; e.boat = sb; if (s_byOwner.TryGetValue(sb, out it)) e.instance = it.instance; return e; }
                NpcBoat nb = p.GetComponent<NpcBoat>();
                if (nb != null) { e.cls = Class.OtherBoat; if (s_byOwner.TryGetValue(nb, out it)) e.instance = it.instance; return e; }
                MonoBehaviour hz = (MonoBehaviour)p.GetComponent<FloatingBarrel>() ?? (MonoBehaviour)p.GetComponent<Whale>()
                                 ?? (MonoBehaviour)p.GetComponent<BoostPickup>() ?? p.GetComponent<Whirlpool>();
                if (hz != null) { e.cls = Class.Hazard; if (s_byOwner.TryGetValue(hz, out it)) e.instance = it.instance; return e; }
                if (p.GetComponent<IslandManager>() != null) { e.cls = Class.Land; return e; }
            }
            return e;
        }

        static Matrix4x4 Projection(Camera cam, int width, int height)
        {
            float aspect = (float)width / height;
            if (cam.orthographic)
            {
                float s = cam.orthographicSize;
                return Matrix4x4.Ortho(-s * aspect, s * aspect, -s, s, cam.nearClipPlane, cam.farClipPlane);
            }
            return Matrix4x4.Perspective(cam.fieldOfView, aspect, cam.nearClipPlane, cam.farClipPlane);
        }

        // the six planes (n.x, n.y, n.z, d: n.p + d >= 0 inside) of a view-projection matrix (Gribb and Hartmann)
        static void FrustumPlanes(Matrix4x4 m, Vector4[] pl)
        {
            Vector4 r0 = m.GetRow(0), r1 = m.GetRow(1), r2 = m.GetRow(2), r3 = m.GetRow(3);
            pl[0] = r3 + r0; pl[1] = r3 - r0; pl[2] = r3 + r1; pl[3] = r3 - r1; pl[4] = r3 + r2; pl[5] = r3 - r2;
        }

        static bool InFrustum(Vector4[] pl, Bounds b)
        {
            Vector3 c = b.center, e = b.extents;
            for (int i = 0; i < 6; i++)
            {
                Vector4 p = pl[i];
                float r = e.x * Mathf.Abs(p.x) + e.y * Mathf.Abs(p.y) + e.z * Mathf.Abs(p.z);
                if (p.x * c.x + p.y * c.y + p.z * c.z + p.w + r < 0f) return false;
            }
            return true;
        }

        const string RainShader = "SailSim/Rain", FoliageShader = "SailSim/Foliage";

        static void FindLod(Entry e)
        {
            LODGroup g = e.r.GetComponentInParent<LODGroup>();
            if (g == null) return;
            float above = float.MaxValue;
            foreach (LOD l in g.GetLODs())
            {
                if (Array.IndexOf(l.renderers, e.r) >= 0) { e.lod = g; e.lodMin = l.screenRelativeTransitionHeight; e.lodMax = above; return; }
                above = l.screenRelativeTransitionHeight;
            }
        }

        /// <summary>Whether this camera's image shows the renderer's detail level (Unity's own rule: the group's size on the screen).</summary>
        static bool LodShown(Entry e, Camera cam)
        {
            Transform t = e.lod.transform;
            Vector3 sc = t.lossyScale;
            float size = e.lod.size * Mathf.Max(Mathf.Abs(sc.x), Mathf.Max(Mathf.Abs(sc.y), Mathf.Abs(sc.z)));
            float half = cam.orthographic ? cam.orthographicSize
                : Vector3.Distance(cam.transform.position, t.TransformPoint(e.lod.localReferencePoint)) * Mathf.Tan(0.5f * Mathf.Deg2Rad * cam.fieldOfView);
            float h = 0.5f * size * QualitySettings.lodBias / Mathf.Max(1e-4f, half);
            return h >= e.lodMin && h < e.lodMax;
        }

        static float LowestTrough()
        {
            EnvironmentManager env = EnvironmentManager.Instance;
            float h = env != null && env.waves != null ? env.waves.height : 0.5f;
            return 1.0f * h + 0.3f;
        }

        static Mesh Plane()
        {
            if (s_plane != null) return s_plane;
            s_plane = new Mesh { name = "SailSim GT water plane", hideFlags = HideFlags.HideAndDontSave };
            s_plane.vertices = new[] { new Vector3(-1f, 0f, -1f), new Vector3(-1f, 0f, 1f), new Vector3(1f, 0f, 1f), new Vector3(1f, 0f, -1f) };
            s_plane.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            s_plane.bounds = new Bounds(Vector3.zero, new Vector3(2f, 1f, 2f));
            return s_plane;
        }
    }
}

namespace SailSim
{
    /// <summary>Lossless grayscale PNG (8 or 16 bit) from rows stored bottom to top (Unity's order), written top row first.</summary>
    public static class GrayPng
    {
        public static byte[] Encode(int width, int height, ushort[] v, int bits)
        {
            int bpp = bits == 16 ? 2 : 1;
            int stride = 1 + width * bpp;
            var rawRows = new byte[stride * height];
            for (int y = 0; y < height; y++)
            {
                int src = (height - 1 - y) * width, dst = y * stride;
                rawRows[dst++] = 0;   // filter: none
                for (int x = 0; x < width; x++)
                {
                    ushort q = v[src + x];
                    if (bpp == 2) { rawRows[dst++] = (byte)(q >> 8); rawRows[dst++] = (byte)q; }
                    else rawRows[dst++] = (byte)Mathf.Min(255, q);
                }
            }
            byte[] deflated;
            using (var ms = new System.IO.MemoryStream())
            {
                using (var ds = new System.IO.Compression.DeflateStream(ms, System.IO.Compression.CompressionLevel.Fastest, true))
                    ds.Write(rawRows, 0, rawRows.Length);
                deflated = ms.ToArray();
            }
            uint adler = Adler32(rawRows);
            var z = new byte[deflated.Length + 6];
            z[0] = 0x78; z[1] = 0x01;
            Buffer.BlockCopy(deflated, 0, z, 2, deflated.Length);
            z[z.Length - 4] = (byte)(adler >> 24); z[z.Length - 3] = (byte)(adler >> 16); z[z.Length - 2] = (byte)(adler >> 8); z[z.Length - 1] = (byte)adler;

            using (var png = new System.IO.MemoryStream())
            {
                png.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);
                var ihdr = new byte[13];
                Be32(ihdr, 0, (uint)width); Be32(ihdr, 4, (uint)height);
                ihdr[8] = (byte)bits; ihdr[9] = 0; ihdr[10] = 0; ihdr[11] = 0; ihdr[12] = 0;
                Chunk(png, "IHDR", ihdr);
                Chunk(png, "IDAT", z);
                Chunk(png, "IEND", new byte[0]);
                return png.ToArray();
            }
        }

        static void Chunk(System.IO.MemoryStream s, string type, byte[] data)
        {
            var len = new byte[4];
            Be32(len, 0, (uint)data.Length);
            s.Write(len, 0, 4);
            var td = new byte[4 + data.Length];
            for (int i = 0; i < 4; i++) td[i] = (byte)type[i];
            Buffer.BlockCopy(data, 0, td, 4, data.Length);
            s.Write(td, 0, td.Length);
            var crc = new byte[4];
            Be32(crc, 0, Crc32(td));
            s.Write(crc, 0, 4);
        }

        static void Be32(byte[] b, int o, uint v) { b[o] = (byte)(v >> 24); b[o + 1] = (byte)(v >> 16); b[o + 2] = (byte)(v >> 8); b[o + 3] = (byte)v; }

        static uint[] s_crc;
        static uint Crc32(byte[] d)
        {
            if (s_crc == null)
            {
                s_crc = new uint[256];
                for (uint n = 0; n < 256; n++)
                {
                    uint c = n;
                    for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
                    s_crc[n] = c;
                }
            }
            uint r = 0xFFFFFFFFu;
            foreach (byte b in d) r = s_crc[(r ^ b) & 0xFF] ^ (r >> 8);
            return r ^ 0xFFFFFFFFu;
        }

        static uint Adler32(byte[] d)
        {
            uint a = 1, b = 0;
            int i = 0, n = d.Length;
            while (i < n)
            {
                int end = Math.Min(n, i + 5552);   // the longest run before the sums can overflow
                for (; i < end; i++) { a += d[i]; b += a; }
                a %= 65521; b %= 65521;
            }
            return (b << 16) | a;
        }
    }
}
