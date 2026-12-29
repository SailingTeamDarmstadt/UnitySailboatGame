using System.Collections.Generic;
using UnityEngine;

namespace SailSim
{
    /// <summary>
    /// A procedural whale, 12 m long along +Z (nose forward), as one smooth vertex-coloured mesh
    /// (SailSim/VertexLit): a lofted body with a dorsal hump and throat pleats, long pectoral flippers
    /// and swept, notched flukes. <see cref="Animate"/> bends the tail stock up and down in a travelling
    /// wave that drives the flukes, can curl the tail up for a dive, flaps the flippers a little, and
    /// can lay the whole body along a curved spine (the arched back of a humpback rolling into a dive).
    /// The deformation is done on the CPU each frame from the rest pose (about 1500 vertices).
    /// </summary>
    public class WhaleModel : MonoBehaviour
    {
        const float ZTail = -4.9f;      // where the tail stock meets the flukes
        const float ZNose = 6f;
        const float ZBend = -0.3f;      // the body bends behind this
        const int Rings = 36;
        const int Segs = 24;            // vertices round the body
        const float FlukeSpan = 2.1f;   // m each side
        const int FlukeX = 24, FlukeC = 8;
        const int FinSpan = 11, FinSegs = 10;

        enum Part { Body, Fluke, FinRight, FinLeft }

        Mesh _mesh;
        Vector3[] _rest, _restN, _verts, _normals;
        Part[] _part;
        Vector3 _finRootR, _finRootL;

        static readonly Color Back = new Color(0.14f, 0.17f, 0.21f);
        static readonly Color Belly = new Color(0.80f, 0.82f, 0.84f);
        static readonly Color FinWhite = new Color(0.86f, 0.88f, 0.89f);

        static Material s_material;

        public static WhaleModel Create(Transform parent)
        {
            var go = new GameObject("Whale model");
            go.transform.SetParent(parent, false);
            var m = go.AddComponent<WhaleModel>();
            m.Build();
            return m;
        }

        static Material SharedMaterial()
        {
            if (s_material != null) return s_material;
            Shader sh = Shader.Find("SailSim/VertexLit");
            if (sh == null) sh = Shader.Find("Standard");
            s_material = new Material(sh) { name = "SailSimWhale" };
            if (s_material.HasProperty("_Glossiness")) s_material.SetFloat("_Glossiness", 0.62f);
            return s_material;
        }

        // ---- shape ----

        static readonly float[] KeyT = { 0f, 0.12f, 0.3f, 0.5f, 0.7f, 0.88f, 1f };
        static readonly float[] KeyW = { 0.16f, 0.32f, 0.85f, 1.3f, 1.35f, 1.2f, 1.1f };
        static readonly float[] KeyH = { 0.26f, 0.5f, 0.9f, 1.15f, 1.1f, 0.95f, 0.85f };

        static float Key(float[] v, float t)
        {
            for (int i = 0; i + 1 < KeyT.Length; i++)
                if (t <= KeyT[i + 1])
                    return Mathf.Lerp(v[i], v[i + 1], Mathf.SmoothStep(0f, 1f, (t - KeyT[i]) / (KeyT[i + 1] - KeyT[i])));
            return v[v.Length - 1];
        }

        /// <summary>Surface point of the body at length fraction t (0 tail stock, 1 nose), angle a (0 = right, pi/2 = top).</summary>
        static Vector3 Section(float t, float a)
        {
            float nose = Mathf.Sqrt(Mathf.Clamp01((1f - t) / 0.14f));      // rounds the head off
            float rw = Key(KeyW, t) * nose;
            float rh = Key(KeyH, t) * nose;
            float cy = -0.15f * Mathf.SmoothStep(0f, 1f, (t - 0.5f) / 0.5f);   // head sits a little low
            float s = Mathf.Sin(a), c = Mathf.Cos(a);
            float y = rh * s;
            if (s > 0f)
            {
                y *= Mathf.Lerp(1f, 0.78f, Mathf.SmoothStep(0.78f, 1f, t));     // flat-topped head
                y += 0.38f * Mathf.Exp(-Mathf.Pow((t - 0.33f) / 0.035f, 2f)) * Mathf.Pow(s, 10f);   // dorsal hump
            }
            return new Vector3(rw * c, cy + y, Mathf.Lerp(ZTail, ZNose, t));
        }

        /// <summary>Half width and half height (m) of the body at rest-pose station z (0 outside it).</summary>
        public static void BodyHalfSize(float z, out float halfWidth, out float halfHeight)
        {
            if (z < ZTail || z > ZNose) { halfWidth = 0f; halfHeight = 0f; return; }
            float t = (z - ZTail) / (ZNose - ZTail);
            float nose = Mathf.Sqrt(Mathf.Clamp01((1f - t) / 0.14f));
            halfWidth = Key(KeyW, t) * nose;
            halfHeight = Key(KeyH, t) * nose;
        }

        static float Hash(int a, int b)
        {
            int h = a * 374761393 + b * 668265263;
            h = (h ^ (h >> 13)) * 1274126177;
            return ((h ^ (h >> 16)) & 0xffff) / 65535f;
        }

        // ---- build ----

        readonly List<Vector3> _bv = new List<Vector3>();
        readonly List<Color> _bc = new List<Color>();
        readonly List<Part> _bp = new List<Part>();
        readonly List<int> _bt = new List<int>();

        int V(Vector3 p, Color c, Part part)
        {
            _bv.Add(p); _bc.Add(c); _bp.Add(part);
            return _bv.Count - 1;
        }

        // triangle facing away from 'inside'
        void T(int a, int b, int c, Vector3 inside)
        {
            Vector3 n = Vector3.Cross(_bv[b] - _bv[a], _bv[c] - _bv[a]);
            Vector3 mid = (_bv[a] + _bv[b] + _bv[c]) / 3f;
            if (Vector3.Dot(n, mid - inside) < 0f) { int x = b; b = c; c = x; }
            _bt.Add(a); _bt.Add(b); _bt.Add(c);
        }

        void TDir(int a, int b, int c, Vector3 outward)
        {
            Vector3 n = Vector3.Cross(_bv[b] - _bv[a], _bv[c] - _bv[a]);
            if (Vector3.Dot(n, outward) < 0f) { int x = b; b = c; c = x; }
            _bt.Add(a); _bt.Add(b); _bt.Add(c);
        }

        void Build()
        {
            BuildBody();
            BuildFlukes();
            _finRootR = BuildFin(1f, Part.FinRight);
            _finRootL = BuildFin(-1f, Part.FinLeft);

            _rest = _bv.ToArray();
            _part = _bp.ToArray();
            _verts = (Vector3[])_rest.Clone();
            _mesh = new Mesh { name = "Whale" };
            _mesh.MarkDynamic();
            _mesh.SetVertices(_bv);
            _mesh.SetColors(_bc);
            _mesh.SetTriangles(_bt, 0);
            _mesh.RecalculateNormals();
            _restN = _mesh.normals;
            _normals = (Vector3[])_restN.Clone();
            _mesh.bounds = new Bounds(new Vector3(0f, 0f, -0.5f), new Vector3(9f, 8f, 15f));
            gameObject.AddComponent<MeshFilter>().sharedMesh = _mesh;
            gameObject.AddComponent<MeshRenderer>().sharedMaterial = SharedMaterial();

            // eyes, low on the side of the head behind the mouth line
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 p = Section(0.845f, side > 0 ? -0.1f : Mathf.PI + 0.1f);
                // not CreatePrimitive: its SphereCollider is stripped from player builds and logs an error
                var eye = new GameObject("Eye");
                eye.AddComponent<MeshFilter>().sharedMesh = MarkBuilder.SphereMesh();
                eye.AddComponent<MeshRenderer>();
                eye.transform.SetParent(transform, false);
                eye.transform.localPosition = p * 0.985f + new Vector3(0f, 0f, p.z * 0.015f);
                eye.transform.localScale = new Vector3(0.16f, 0.13f, 0.18f);
                eye.GetComponent<MeshRenderer>().sharedMaterial = HazardMaterials.Solid(new Color(0.04f, 0.04f, 0.05f));
            }
        }

        void BuildBody()
        {
            int first = _bv.Count;
            for (int r = 0; r < Rings; r++)
            {
                float v = r / (float)Rings;
                float t = 1f - Mathf.Pow(1f - v, 1.5f);           // rings closer together towards the nose
                for (int j = 0; j < Segs; j++)
                {
                    float a = 2f * Mathf.PI * j / Segs;
                    Vector3 p = Section(t, a);
                    float s = Mathf.Sin(a);
                    float belly = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(-0.1f, -0.55f, s));
                    Color c = Color.Lerp(Back, Belly, belly);
                    // throat pleats: grooves along the belly of the head and chest
                    bool pleat = s < -0.3f && t > 0.6f && (j & 1) == 1;
                    if (pleat)
                    {
                        c *= 0.72f;
                        p.x *= 0.975f;
                        p.y = Mathf.Lerp(p.y, -0.15f, 0.025f);
                    }
                    // mouth line along the side of the head
                    float mouth = Mathf.Abs(Mathf.DeltaAngle(a * Mathf.Rad2Deg, s >= -0.5f && Mathf.Cos(a) > 0f ? -15f : 195f));
                    if (t > 0.86f && mouth < 3f) c *= 0.45f;
                    float mottle = 0.92f + 0.16f * Hash(r, j);
                    c = new Color(c.r * mottle, c.g * mottle, c.b * mottle, 1f);
                    V(p, c, Part.Body);
                }
            }
            int tailCap = V(new Vector3(0f, 0f, ZTail - 0.05f), Back, Part.Body);
            int noseCap = V(Section(1f, 0f), Color.Lerp(Back, Belly, 0.2f), Part.Body);
            for (int r = 0; r + 1 < Rings; r++)
                for (int j = 0; j < Segs; j++)
                {
                    int jn = (j + 1) % Segs;
                    int a = first + r * Segs + j, b = first + r * Segs + jn;
                    int c = first + (r + 1) * Segs + j, d = first + (r + 1) * Segs + jn;
                    Vector3 inside = new Vector3(0f, -0.05f, (_bv[a].z + _bv[c].z) * 0.5f);
                    T(a, b, c, inside);
                    T(b, d, c, inside);
                }
            for (int j = 0; j < Segs; j++)
            {
                int jn = (j + 1) % Segs;
                T(tailCap, first + j, first + jn, new Vector3(0f, 0f, ZTail + 0.3f));
                int lr = first + (Rings - 1) * Segs;
                T(noseCap, lr + j, lr + jn, new Vector3(0f, -0.1f, ZNose - 0.6f));
            }
        }

        // Flukes, flat in the x-z plane behind (0, 0, ZTail): top and bottom surfaces meeting at sharp edges.
        void BuildFlukes()
        {
            for (int side = 0; side < 2; side++)
            {
                float up = side == 0 ? 1f : -1f;
                int first = _bv.Count;
                for (int i = 0; i <= FlukeX; i++)
                {
                    float x = FlukeSpan * (2f * i / FlukeX - 1f);
                    float ax = Mathf.Abs(x) / FlukeSpan;
                    float le = -0.05f - 0.78f * Mathf.Pow(ax, 1.7f);
                    float chord = 1.05f * Mathf.Sqrt(Mathf.Max(0f, 1f - ax * ax)) * (1f - 0.3f * ax) + 0.03f;
                    chord -= 0.3f * Mathf.Exp(-(x / 0.22f) * (x / 0.22f));    // the notch
                    for (int k = 0; k <= FlukeC; k++)
                    {
                        float cf = k / (float)FlukeC;
                        float th = (0.11f * (1f - 0.8f * ax) + 0.06f * Mathf.Exp(-ax * ax * 30f))
                                   * Mathf.Pow(Mathf.Sin(Mathf.PI * cf), 0.7f);
                        var p = new Vector3(x, up * th, ZTail + le - chord * cf);
                        Color c = up > 0f ? Back : Color.Lerp(Belly, Back, 0.25f + 0.6f * Hash(i * 7, k));
                        if (k == FlukeC || ax > 0.92f) c = Back * 0.8f;          // dark trailing edge and tips
                        c.a = 1f;
                        V(p, c, Part.Fluke);
                    }
                }
                int row = FlukeC + 1;
                for (int i = 0; i < FlukeX; i++)
                    for (int k = 0; k < FlukeC; k++)
                    {
                        int a = first + i * row + k;
                        TDir(a, a + row, a + 1, Vector3.up * up);
                        TDir(a + 1, a + row, a + row + 1, Vector3.up * up);
                    }
            }
        }

        // A long, white, swept-back pectoral flipper; side +1 right, -1 left. Returns its root (pivot).
        Vector3 BuildFin(float side, Part part)
        {
            Vector3 root = Section(0.7f, side > 0f ? -0.6f : Mathf.PI + 0.6f);
            root.x *= 0.9f;
            Quaternion orient = Quaternion.Euler(0f, side * 42f, side * -28f);
            int first = _bv.Count;
            for (int i = 0; i <= FinSpan; i++)
            {
                float v = i / (float)FinSpan;
                float span = 3.6f * v;
                float halfChord = 0.42f * (1f - 0.65f * v) * Mathf.Sqrt(Mathf.Max(0f, 1f - Mathf.Pow(v, 4f))) + 0.03f;
                float halfThick = 0.13f * (1f - 0.7f * v) + 0.015f;
                float bump = v > 0.15f ? 0.035f * Mathf.Sin(v * 38f) : 0f;   // knobbly leading edge
                for (int j = 0; j < FinSegs; j++)
                {
                    float a = 2f * Mathf.PI * j / FinSegs;
                    float cz = Mathf.Cos(a), sy = Mathf.Sin(a);
                    float zc = cz * halfChord + (cz > 0f ? bump * cz : 0f);
                    var local = new Vector3(span * side, sy * halfThick, zc);
                    Vector3 p = root + orient * local;
                    Color c = sy > 0.2f ? Color.Lerp(Back, FinWhite, 0.25f + 0.5f * v) : FinWhite;
                    float mottle = 0.9f + 0.15f * Hash(i * 13 + (side > 0 ? 0 : 99), j);
                    c = new Color(c.r * mottle, c.g * mottle, c.b * mottle, 1f);
                    V(p, c, part);
                }
            }
            int tip = V(root + orient * new Vector3(3.75f * side, 0f, 0f), FinWhite, part);
            for (int i = 0; i < FinSpan; i++)
            {
                Vector3 inside = root + orient * new Vector3(3.6f * side * (i + 0.5f) / FinSpan, 0f, 0f);
                for (int j = 0; j < FinSegs; j++)
                {
                    int jn = (j + 1) % FinSegs;
                    int a = first + i * FinSegs + j, b = first + i * FinSegs + jn;
                    int c = a + FinSegs, d = b + FinSegs;
                    T(a, b, c, inside);
                    T(b, d, c, inside);
                }
            }
            int last = first + FinSpan * FinSegs;
            for (int j = 0; j < FinSegs; j++)
                T(tip, last + j, last + (j + 1) % FinSegs, root + orient * new Vector3(3.5f * side, 0f, 0f));
            // root ring is buried in the body; no cap needed
            return root;
        }

        // ---- animation ----

        /// <summary>
        /// Where the spine runs: for a body station z (rest pose, local), the spine point (y, z) in the
        /// model's local frame and its pitch (rad, + = nose up). Straight: (0, z, 0).
        /// </summary>
        public delegate void Spine(float z, out float y, out float zOut, out float pitch);

        public const float TailEnd = ZTail;
        public const float NoseEnd = ZNose;

        /// <summary>
        /// Pose the model. stroke: tail-tip amplitude (m) of the swimming beat; curl: extra lift of the
        /// tail tip (m, + up) for a dive; time drives the beat; spine (optional) bends the whole body
        /// along a curve, e.g. arched over the surface as it rolls into a dive.
        /// </summary>
        public void Animate(float time, float stroke, float curl, Spine spine = null)
        {
            if (_mesh == null) return;
            const float omega = 2.4f;     // rad/s, one beat every ~2.6 s
            const float k = 2.2f;         // rad of phase lag from the bend start to the tail tip
            float tailLen = ZBend - ZTail;

            // tail tip pose (for the flukes)
            float tipY, tipAngle;
            Bend(1f, time, omega, k, stroke, curl, tailLen, out tipY, out tipAngle);
            // the flukes pitch further than the stock: they push water on every stroke
            float flukeAngle = tipAngle * 1.6f;
            float finFlap = 0.12f * Mathf.Sin(time * omega * 0.5f + 0.7f);

            float tailSy, tailSz, tailSp;
            SpineAt(spine, ZTail, out tailSy, out tailSz, out tailSp);
            float finSy, finSz, finSp;
            SpineAt(spine, _finRootR.z, out finSy, out finSz, out finSp);

            for (int i = 0; i < _rest.Length; i++)
            {
                Vector3 r = _rest[i], n = _restN[i];
                switch (_part[i])
                {
                    case Part.Body:
                    {
                        float yc = 0f, ang = 0f;
                        if (r.z < ZBend)
                        {
                            float s = Mathf.Clamp01((ZBend - r.z) / tailLen);
                            Bend(s, time, omega, k, stroke, curl, tailLen, out yc, out ang);
                        }
                        float sy, sz, sp;
                        SpineAt(spine, r.z, out sy, out sz, out sp);
                        // the beat bends the tail off the spine (along the spine's normal)
                        float cs = Mathf.Cos(sp), ss = Mathf.Sin(sp);
                        Place(i, r.x, sy + yc * cs, sz - yc * ss, r.y, 0f, sp + ang, n);
                        break;
                    }
                    case Part.Fluke:
                    {
                        float cs = Mathf.Cos(tailSp), ss = Mathf.Sin(tailSp);
                        Place(i, r.x, tailSy + tipY * cs, tailSz - tipY * ss, r.y, r.z - ZTail, tailSp + flukeAngle, n);
                        break;
                    }
                    default:
                    {
                        // rigid on the spine at the flipper root, flapping about the body axis
                        Vector3 root = _part[i] == Part.FinRight ? _finRootR : _finRootL;
                        float flap = _part[i] == Part.FinRight ? finFlap : -finFlap;
                        Quaternion q = Quaternion.AngleAxis(flap * Mathf.Rad2Deg, Vector3.forward);
                        Vector3 f = root + q * (r - root);
                        Vector3 fn = q * n;
                        Place(i, f.x, finSy, finSz, f.y, f.z - root.z, finSp, fn);
                        break;
                    }
                }
            }
            _mesh.vertices = _verts;
            _mesh.normals = _normals;
        }

        // vertex at (x, along the frame pitched by 'pitch' from spine point (y0, z0): 'up' metres up, 'fwd' metres forward)
        void Place(int i, float x, float y0, float z0, float up, float fwd, float pitch, Vector3 n)
        {
            // frame: forward = (0, sin, cos), up = (0, cos, -sin)  (pitch + = nose up)
            float c = Mathf.Cos(pitch), s = Mathf.Sin(pitch);
            _verts[i] = new Vector3(x, y0 + up * c + fwd * s, z0 - up * s + fwd * c);
            _normals[i] = new Vector3(n.x, n.y * c + n.z * s, -n.y * s + n.z * c);
        }

        static void SpineAt(Spine spine, float z, out float y, out float zOut, out float pitch)
        {
            if (spine == null) { y = 0f; zOut = z; pitch = 0f; return; }
            spine(z, out y, out zOut, out pitch);
        }

        /// <summary>A point on the body (rest-pose station z, height above the axis) after the last Animate's spine.</summary>
        public static Vector3 OnSpine(Spine spine, float z, float up)
        {
            float y, zz, p;
            SpineAt(spine, z, out y, out zz, out p);
            return new Vector3(0f, y + up * Mathf.Cos(p), zz - up * Mathf.Sin(p));
        }

        // Centre-line height and pitch (rad, + = tail tip rising, i.e. tangent (0, sin, cos)) at s along
        // the tail (0 = bend start, 1 = tip).
        static void Bend(float s, float time, float omega, float k, float stroke, float curl, float tailLen,
                         out float y, out float angle)
        {
            float ph = omega * time - k * s;
            float sinp = Mathf.Sin(ph), cosp = Mathf.Cos(ph);
            y = stroke * s * s * sinp + curl * s * s;
            float dyds = stroke * (2f * s * sinp - s * s * k * cosp) + 2f * curl * s;
            float slope = -dyds / tailLen;           // dy/dz: z falls as s grows
            angle = Mathf.Atan(slope);
        }

        void OnDestroy()
        {
            if (_mesh != null) Destroy(_mesh);
        }
    }
}
