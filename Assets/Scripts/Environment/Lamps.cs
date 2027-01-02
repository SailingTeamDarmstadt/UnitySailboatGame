using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SailSim
{
    /// <summary>
    /// The character of a light: fixed, flashing, isophase, occulting, quick. Those of the marks are the ones
    /// SeeSchStrO, Anlage I allows for each kind (German waters, IALA region A).
    /// </summary>
    public struct LightRhythm
    {
        public float cycle;         // s; 0 = fixed
        public float count;         // flashes (or eclipses) per cycle
        public float period;        // s from one flash of the group to the next
        public float on;            // s of light per flash; negative: s of darkness (occulting)
        public float longFlash;     // s: a long flash after the group (south cardinal)

        static LightRhythm R(float cycle, int count, float period, float on, float longFlash = 0f)
        {
            return new LightRhythm { cycle = cycle, count = count, period = period, on = on, longFlash = longFlash };
        }

        public static LightRhythm Fixed { get { return new LightRhythm(); } }                                              // F.
        public static LightRhythm Flash(int n, float cycle) { return R(cycle, n, 2f, 0.5f); }                              // Blz.(n)
        public static LightRhythm Iso(float cycle) { return R(cycle, 1, cycle, 0.5f * cycle); }                            // Glt.
        public static LightRhythm Occulting(int n, float cycle) { return R(cycle, n, 2f, -1f); }                           // Ubr.(n)
        /// <summary>Fkl. (60 a minute) or, very quick, SFkl. (120 a minute); n = 0: without a pause.</summary>
        public static LightRhythm Quick(int n, float cycle, bool very, float longFlash = 0f)
        {
            float p = very ? 0.5f : 1f;
            return n == 0 ? R(p, 1, p, 0.4f * p) : R(cycle, n, p, 0.4f * p, longFlash);
        }
        /// <summary>"Feuer W, rot" of the AVV for obstacles to aviation: 1 s on, 0.5 off, 1 on, 1.5 off.</summary>
        public static LightRhythm AviationW { get { return R(4f, 2, 1.5f, 1f); } }
    }

    /// <summary>
    /// Lights on things: lanterns of buoys and boats, street lamps, lit windows. They come on in poor light
    /// (<see cref="AppearanceLook.navLights"/>, <see cref="AppearanceLook.houseLights"/>) and are purely visual: glows
    /// drawn by SailSim/Lamp, no Light components, left out of the ground truth.
    /// </summary>
    public static class Lamps
    {
        public const string ShaderName = "SailSim/Lamp";

        public static readonly Color White = new Color(1f, 0.96f, 0.86f);
        public static readonly Color Red = new Color(1f, 0.07f, 0.04f);
        public static readonly Color Green = new Color(0.03f, 1f, 0.32f);
        public static readonly Color Yellow = new Color(1f, 0.74f, 0.04f);
        public static readonly Color Warm = new Color(1f, 0.74f, 0.4f);

        static readonly int IdLamps = Shader.PropertyToID("_SailSimLamps");
        static readonly int IdGlow = Shader.PropertyToID("_SailSimLampGlow");
        static readonly List<Renderer> s_all = new List<Renderer>();
        static Material s_material;
        static bool s_on;

        /// <summary>Called by <see cref="Appearance.Apply"/>: switches every lamp for this look (null, the default look: day).</summary>
        public static void Apply(AppearanceLook L)
        {
            bool nav = L != null && L.navLights, house = L != null && L.houseLights;
            s_on = nav || house;
            Shader.SetGlobalVector(IdLamps, new Vector4(nav ? 1f : 0f, house ? 1f : 0f, L != null ? L.fogStart : 0f, L != null ? L.fogEnd : 1f));
            Shader.SetGlobalFloat(IdGlow, L != null ? L.fogginess : 0f);
            s_all.RemoveAll(r => r == null);
            foreach (Renderer r in s_all) r.enabled = s_on;
        }

        internal static void Add(Mesh mesh, Transform parent)
        {
            if (s_material == null)
            {
                Shader sh = Shader.Find(ShaderName);
                if (sh == null) sh = Resources.Load<Shader>("SailSimLamp");
                if (sh == null) return;
                s_material = new Material(sh) { name = "SailSimLamp" };
            }
            var go = new GameObject("Lamps") { layer = parent.gameObject.layer };
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = s_material;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            mr.enabled = s_on;
            s_all.Add(mr);
        }

        // ------------------------------------------------------------------ marks

        /// <summary>
        /// The light a mark carries; false for the unlit ones: spar buoys, poles, withies, mooring buoys and fishing
        /// floats, and a scenario's own buoys (<see cref="MarkSpec.unlit"/>). Course marks have a yellow light, as
        /// special marks do.
        /// </summary>
        public static bool OfMark(MarkSpec m, uint hash, out Color colour, out LightRhythm rhythm)
        {
            colour = White;
            rhythm = LightRhythm.Fixed;
            if (m.unlit) return false;
            BuoyLook look = BuoyLook.Of(m);
            if (look == null) return m.kind == MarkKind.CommitteeBoat;          // at anchor: a white all-round light
            switch (look.shape)
            {
                case BuoyShape.Spar: case BuoyShape.Pole: case BuoyShape.MooringBall: case BuoyShape.Float: return false;
            }
            bool very = (hash & 1u) == 0u;
            switch (m.kind)
            {
                case MarkKind.PortHand:
                case MarkKind.StarboardHand:
                    string paint = look.colors.Length > 0 ? look.colors[0] : "";
                    if (paint != "red" && paint != "green") return false;       // a plain coloured can of a scenario
                    colour = paint == "red" ? Red : Green;
                    switch (hash % 5u)
                    {
                        case 0: rhythm = LightRhythm.Flash(1, 4f); break;
                        case 1: rhythm = LightRhythm.Flash(2, 9f); break;
                        case 2: rhythm = LightRhythm.Occulting(2, 9f); break;
                        case 3: rhythm = LightRhythm.Iso(4f); break;
                        default: rhythm = LightRhythm.Quick(0, 0f, false); break;
                    }
                    return true;
                case MarkKind.IsolatedDanger: rhythm = LightRhythm.Flash(2, 9f); return true;
                case MarkKind.CardinalNorth: rhythm = LightRhythm.Quick(0, 0f, very); return true;
                case MarkKind.CardinalEast: rhythm = LightRhythm.Quick(3, very ? 5f : 10f, very); return true;
                case MarkKind.CardinalSouth: rhythm = LightRhythm.Quick(6, very ? 10f : 15f, very, 2f); return true;
                case MarkKind.CardinalWest: rhythm = LightRhythm.Quick(9, very ? 10f : 15f, very); return true;
                case MarkKind.SafeWater: rhythm = LightRhythm.Iso(8f); return true;
                case MarkKind.Mooring: case MarkKind.FishingFloat: case MarkKind.ChannelPole: return false;
            }
            colour = Yellow;                                                    // special marks, course marks
            rhythm = LightRhythm.Flash(1, 4f);
            return true;
        }
    }

    /// <summary>Collects the lamps and lit panes of one object into one mesh, in a movable frame like <see cref="MeshKit"/>.</summary>
    sealed class LampKit
    {
        readonly List<Vector3> _v = new List<Vector3>();
        readonly List<Color> _c = new List<Color>();
        readonly List<Vector4> _uv = new List<Vector4>(), _rhythm = new List<Vector4>(), _sector = new List<Vector4>(), _extra = new List<Vector4>();
        readonly List<int> _t = new List<int>();
        Matrix4x4 _m = Matrix4x4.identity;

        /// <summary>s added to the clock of the lights that follow, so neighbours do not flash together.</summary>
        public float phase;

        public void Frame(Vector3 origin, float headingDeg)
        {
            _m = Matrix4x4.TRS(origin, Quaternion.Euler(0f, headingDeg, 0f), Vector3.one);
        }

        public void Frame(Matrix4x4 m) { _m = m; }

        /// <summary>The faint shine round a lit window: what is left of it from far off, on when it is dark.</summary>
        public void Shine(Vector3 p, Color colour, float radius)
        {
            Glow(p, colour * 0.9f, radius, LightRhythm.Fixed, Vector4.zero, 0.1f, 1f, 1f);
        }

        /// <summary>A light seen from all round. radius: of its glow, m; pull: m from its centre to outside the lantern.</summary>
        public void Lamp(Vector3 p, Color colour, float radius, LightRhythm rhythm, float pull = 0.15f)
        {
            Glow(p, colour, radius, rhythm, Vector4.zero, pull, 0f);
        }

        /// <summary>A navigation light seen over an arc: its middle, deg clockwise from the bow, and its width, deg.</summary>
        public void Sector(Vector3 p, Color colour, float radius, float middleDeg, float widthDeg)
        {
            Vector3 d = _m.MultiplyVector(Quaternion.Euler(0f, middleDeg, 0f) * Vector3.forward);
            Glow(p, colour, radius, LightRhythm.Fixed, new Vector4(Mathf.Atan2(d.x, d.z), 0.5f * widthDeg * Mathf.Deg2Rad, 0f, 0f), 0.15f, 0f);
        }

        /// <summary>A street, pier or deck lamp: on when it is dark, not for fog by day.</summary>
        public void Street(Vector3 p, float radius, float pull = 0.25f)
        {
            Glow(p, Lamps.Warm, radius, LightRhythm.Fixed, Vector4.zero, pull, 1f);
        }

        void Glow(Vector3 p, Color c, float radius, LightRhythm r, Vector4 sector, float pull, float group, float far = 0f)
        {
            p = _m.MultiplyPoint3x4(p);
            sector.z = r.longFlash;
            sector.w = phase;
            for (int i = 0; i < 4; i++)
                Vertex(p, c, new Vector4(i == 0 || i == 3 ? -1f : 1f, i < 2 ? -1f : 1f, radius, group), new Vector4(r.cycle, r.count, r.period, r.on), sector, pull, far);
            Quad();
        }

        /// <summary>A lit window pane: centre, half its width and half its height as vectors.</summary>
        public void Pane(Vector3 centre, Vector3 halfWidth, Vector3 halfHeight, Color c)
        {
            c.a = 0.92f;
            Panel(centre, halfWidth, halfHeight, c, c);
        }

        /// <summary>A lit pane between two level edges of different width (a slice of an arch).</summary>
        public void Pane(Vector3 bottom, Vector3 halfBottom, Vector3 top, Vector3 halfTop, Color c)
        {
            c.a = 0.92f;
            Vector3[] p = { bottom - halfBottom, bottom + halfBottom, top + halfTop, top - halfTop };
            foreach (Vector3 q in p) Vertex(_m.MultiplyPoint3x4(q), c, new Vector4(0f, 0f, 0f, 2f), Vector4.zero, Vector4.zero, 0f);
            Quad();
        }

        /// <summary>A wall lit from below: light added to it, fading upwards.</summary>
        public void Flood(Vector3 centre, Vector3 halfWidth, Vector3 halfHeight, Color c, float bottom, float top)
        {
            Color b = c * bottom, t = c * top;
            b.a = t.a = 0f;
            Panel(centre, halfWidth, halfHeight, b, t);
        }

        void Panel(Vector3 centre, Vector3 w, Vector3 h, Color bottom, Color top)
        {
            for (int i = 0; i < 4; i++)
            {
                Vector3 p = centre + (i == 0 || i == 3 ? -w : w) + (i < 2 ? -h : h);
                Vertex(_m.MultiplyPoint3x4(p), i < 2 ? bottom : top, new Vector4(0f, 0f, 0f, 2f), Vector4.zero, Vector4.zero, 0f);
            }
            Quad();
        }

        void Vertex(Vector3 p, Color c, Vector4 uv, Vector4 rhythm, Vector4 sector, float pull, float far = 0f)
        {
            _v.Add(p); _c.Add(c); _uv.Add(uv); _rhythm.Add(rhythm); _sector.Add(sector); _extra.Add(new Vector4(pull, far, 0f, 0f));
        }

        void Quad()
        {
            int i = _v.Count - 4;
            _t.Add(i); _t.Add(i + 1); _t.Add(i + 2);
            _t.Add(i); _t.Add(i + 2); _t.Add(i + 3);
        }

        /// <summary>Hangs the lamps under parent (nothing if there are none).</summary>
        public void Emit(Transform parent)
        {
            if (_v.Count == 0) return;
            var m = new Mesh { name = "Lamps" };
            if (_v.Count > 65000) m.indexFormat = IndexFormat.UInt32;
            m.SetVertices(_v);
            m.SetColors(_c);
            m.SetUVs(0, _uv);
            m.SetUVs(1, _rhythm);
            m.SetUVs(2, _sector);
            m.SetUVs(3, _extra);
            m.SetTriangles(_t, 0);
            m.RecalculateBounds();
            Bounds b = m.bounds;
            b.Expand(12f);              // the glows are spread out in the shader
            m.bounds = b;
            Lamps.Add(m, parent);
        }
    }
}
