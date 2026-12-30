using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SailSim
{
    /// <summary>
    /// Collects low-poly, vertex-coloured geometry (boxes, frusta, roofs, rings, extruded outlines) into one mesh, in a
    /// movable frame. Faces are flat shaded, each with a slightly varied colour (weathering), drawn with
    /// SailSim/Landmark: one draw call per landmark.
    /// </summary>
    sealed partial class MeshKit
    {
        readonly List<Vector3> _v = new List<Vector3>(1024);
        readonly List<Vector3> _n = new List<Vector3>(1024);
        readonly List<Vector3> _uv = new List<Vector3>(1024);
        readonly List<Color> _c = new List<Color>(1024);
        readonly List<int> _t = new List<int>(2048);
        public Matrix4x4 M = Matrix4x4.identity;
        SmallRng _rng;
        public float jitter = 0.05f;

        public MeshKit(int seed)
        {
            _rng = new SmallRng((uint)seed ^ 0x5A17u);
            _light = new SmallRng((uint)seed ^ 0x11A7u);
        }

        /// <summary>Adds a vertex given in the frame.</summary>
        void Vertex(Vector3 p, Vector3 n, Vector2 uv, Color c)
        {
            _v.Add(M.MultiplyPoint3x4(p));
            _n.Add(M.MultiplyVector(n).normalized);
            _uv.Add(new Vector3(uv.x, uv.y, (float)surface));
            _c.Add(c);
        }

        /// <summary>m along a face: x level, y up its slope.</summary>
        static Vector2 FaceUv(Vector3 p, Vector3 n)
        {
            Vector3 x = Vector3.Cross(Vector3.up, n);
            x = x.sqrMagnitude < 1e-3f ? Vector3.right : x.normalized;
            return new Vector2(Vector3.Dot(p, x), Vector3.Dot(p, Vector3.Cross(n, x)));
        }

        public int VertexCount { get { return _v.Count; } }

        /// <summary>Sets the frame: origin and compass heading (local +z points along it).</summary>
        public void Frame(Vector3 origin, float headingDeg)
        {
            M = Matrix4x4.TRS(origin, Quaternion.Euler(0f, headingDeg, 0f), Vector3.one);
        }

        Color Vary(Color c)
        {
            float f = 1f + jitter * (_rng.Next01() - 0.5f) * 2f;
            return new Color(Mathf.Clamp01(c.r * f), Mathf.Clamp01(c.g * f), Mathf.Clamp01(c.b * f), 1f);
        }

        public void Tri(Vector3 a, Vector3 b, Vector3 c, Color col)
        {
            Vector3 n = Vector3.Cross(b - a, c - a);
            if (n.sqrMagnitude < 1e-12f) return;
            n.Normalize();
            col = Vary(col);
            int i = _v.Count;
            Vertex(a, n, FaceUv(a, n), col); Vertex(b, n, FaceUv(b, n), col); Vertex(c, n, FaceUv(c, n), col);
            _t.Add(i); _t.Add(i + 1); _t.Add(i + 2);
        }

        /// <summary>A quad a b c d (clockwise seen from the front, Unity's winding).</summary>
        public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color col)
        {
            Vector3 n = Vector3.Cross(b - a, c - a) + Vector3.Cross(c - a, d - a);
            if (n.sqrMagnitude < 1e-12f) return;
            n.Normalize();
            col = Vary(col);
            int i = _v.Count;
            Vertex(a, n, FaceUv(a, n), col); Vertex(b, n, FaceUv(b, n), col); Vertex(c, n, FaceUv(c, n), col); Vertex(d, n, FaceUv(d, n), col);
            _t.Add(i); _t.Add(i + 1); _t.Add(i + 2);
            _t.Add(i); _t.Add(i + 2); _t.Add(i + 3);
        }

        /// <summary>A box turned by rot about its centre.</summary>
        public void Box(Vector3 centre, Vector3 size, Color col, Quaternion rot)
        {
            Vector3 h = 0.5f * size;
            Vector3 X = rot * new Vector3(h.x, 0f, 0f), Y = rot * new Vector3(0f, h.y, 0f), Z = rot * new Vector3(0f, 0f, h.z);
            Vector3 c = centre;
            Vector3 p000 = c - X - Y - Z, p100 = c + X - Y - Z, p010 = c - X + Y - Z, p110 = c + X + Y - Z;
            Vector3 p001 = c - X - Y + Z, p101 = c + X - Y + Z, p011 = c - X + Y + Z, p111 = c + X + Y + Z;
            Quad(p010, p011, p111, p110, col);   // top
            Quad(p000, p100, p101, p001, col);   // bottom
            Quad(p000, p010, p110, p100, col);   // -z
            Quad(p101, p111, p011, p001, col);   // +z
            Quad(p001, p011, p010, p000, col);   // -x
            Quad(p100, p110, p111, p101, col);   // +x
        }

        public void Box(Vector3 centre, Vector3 size, Color col) { Box(centre, size, col, Quaternion.identity); }

        /// <summary>A box standing on bottomCentre.</summary>
        public void BoxB(Vector3 bottomCentre, Vector3 size, Color col)
        {
            Box(bottomCentre + new Vector3(0f, 0.5f * size.y, 0f), size, col, Quaternion.identity);
        }

        /// <summary>A beam w wide and h high from a to b (centres of its end faces).</summary>
        public void Beam(Vector3 a, Vector3 b, float w, float h, Color col)
        {
            Vector3 d = b - a;
            if (d.sqrMagnitude < 1e-6f) return;
            Vector3 up = Mathf.Abs(Vector3.Dot(d.normalized, Vector3.up)) > 0.95f ? Vector3.forward : Vector3.up;
            Box(0.5f * (a + b), new Vector3(w, h, d.magnitude), col, Quaternion.LookRotation(d, up));
        }

        /// <summary>A frustum (cone with rt = 0) on bottomCentre, n sides, smooth sides.</summary>
        public void Frustum(Vector3 bc, float rb, float rt, float h, int n, Color col, bool capTop = true, bool capBottom = false)
        {
            col = Vary(col);
            float j = jitter;
            jitter = 0f;
            Vector3 top = bc + new Vector3(0f, h, 0f);
            float slope = (rb - rt) / Mathf.Max(0.001f, h);
            for (int i = 0; i < n; i++)
            {
                float a0 = i * 2f * Mathf.PI / n, a1 = (i + 1) * 2f * Mathf.PI / n;
                Vector3 d0 = new Vector3(Mathf.Sin(a0), 0f, Mathf.Cos(a0)), d1 = new Vector3(Mathf.Sin(a1), 0f, Mathf.Cos(a1));
                Vector3 b0 = bc + d0 * rb, b1 = bc + d1 * rb, t0 = top + d0 * rt, t1 = top + d1 * rt;
                Vector3 n0 = (d0 + new Vector3(0f, slope, 0f)).normalized, n1 = (d1 + new Vector3(0f, slope, 0f)).normalized;
                int k = _v.Count;
                float u0 = a0 * rb, u1 = a1 * rb;
                Vertex(b0, n0, new Vector2(u0, bc.y), col); Vertex(t0, n0, new Vector2(u0, top.y), col);
                Vertex(t1, n1, new Vector2(u1, top.y), col); Vertex(b1, n1, new Vector2(u1, bc.y), col);
                _t.Add(k); _t.Add(k + 2); _t.Add(k + 1);
                _t.Add(k); _t.Add(k + 3); _t.Add(k + 2);
                if (capTop && rt > 0f) Tri(top, t0, t1, col);
                if (capBottom) Tri(bc, b1, b0, col);
            }
            jitter = j;
        }

        /// <summary>A gable roof on bottomCentre: ridge along local z, len long, wid wide, rise high.</summary>
        public void Gable(Vector3 bc, float len, float wid, float rise, Color col, Color ends)
        {
            float hl = 0.5f * len, hw = 0.5f * wid;
            Vector3 lb = bc + new Vector3(-hw, 0f, -hl), rb = bc + new Vector3(hw, 0f, -hl);
            Vector3 lf = bc + new Vector3(-hw, 0f, hl), rf = bc + new Vector3(hw, 0f, hl);
            Vector3 tb = bc + new Vector3(0f, rise, -hl), tf = bc + new Vector3(0f, rise, hl);
            Quad(lf, tf, tb, lb, col);
            Quad(rb, tb, tf, rf, col);
            Quad(lb, rb, rf, lf, col * 0.8f);    // underside of the eaves
            Tri(lb, tb, rb, ends);
            Tri(rf, tf, lf, ends);
        }

        /// <summary>A four-sided pyramid (a spire) on bottomCentre.</summary>
        public void Pyramid(Vector3 bc, float wx, float wz, float h, Color col)
        {
            float x = 0.5f * wx, z = 0.5f * wz;
            Vector3 a = bc + new Vector3(-x, 0f, -z), b = bc + new Vector3(x, 0f, -z), c = bc + new Vector3(x, 0f, z), d = bc + new Vector3(-x, 0f, z);
            Vector3 t = bc + new Vector3(0f, h, 0f);
            Tri(a, t, b, col); Tri(b, t, c, col); Tri(c, t, d, col); Tri(d, t, a, col);
        }

        /// <summary>A ring (torus) round centre: radius R, tube radius r.</summary>
        public void Torus(Vector3 centre, float R, float r, int seg, int sides, Color col)
        {
            for (int i = 0; i < seg; i++)
            {
                float a0 = i * 2f * Mathf.PI / seg, a1 = (i + 1) * 2f * Mathf.PI / seg;
                for (int k = 0; k < sides; k++)
                {
                    float b0 = k * 2f * Mathf.PI / sides, b1 = (k + 1) * 2f * Mathf.PI / sides;
                    Quad(TorusPt(centre, R, r, a1, b0), TorusPt(centre, R, r, a1, b1), TorusPt(centre, R, r, a0, b1), TorusPt(centre, R, r, a0, b0), col);
                }
            }
        }

        static Vector3 TorusPt(Vector3 c, float R, float r, float a, float b)
        {
            Vector3 d = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
            return c + d * (R + r * Mathf.Cos(b)) + new Vector3(0f, r * Mathf.Sin(b), 0f);
        }

        /// <summary>A low-poly ball.</summary>
        public void Ball(Vector3 c, float r, Color col)
        {
            const int lat = 4, lon = 8;
            for (int i = 0; i < lat; i++)
            {
                float t0 = Mathf.PI * i / lat - 0.5f * Mathf.PI, t1 = Mathf.PI * (i + 1) / lat - 0.5f * Mathf.PI;
                for (int k = 0; k < lon; k++)
                {
                    float p0 = 2f * Mathf.PI * k / lon, p1 = 2f * Mathf.PI * (k + 1) / lon;
                    Vector3 a = c + r * S(t0, p0), b = c + r * S(t1, p0), d = c + r * S(t1, p1), e = c + r * S(t0, p1);
                    if (i == 0) Tri(a, d, b, col);
                    else if (i == lat - 1) Tri(a, e, b, col);
                    else Quad(e, d, b, a, col);
                }
            }
        }

        static Vector3 S(float t, float p) { return new Vector3(Mathf.Cos(t) * Mathf.Sin(p), Mathf.Sin(t), Mathf.Cos(t) * Mathf.Cos(p)); }

        /// <summary>A solid between two outlines (x, z) with the same number of points, clockwise seen from above:
        /// sides, a top fan and (optionally) a bottom fan.</summary>
        public void Extrude(Vector2[] top, float yTop, Vector2[] bottom, float yBottom, Color side, Color topCol, bool capBottom)
        {
            int n = top.Length;
            Vector2 ct = Vector2.zero, cb = Vector2.zero;
            for (int i = 0; i < n; i++) { ct += top[i]; cb += bottom[i]; }
            ct /= n; cb /= n;
            for (int i = 0; i < n; i++)
            {
                int j = (i + 1) % n;
                Vector3 t0 = new Vector3(top[i].x, yTop, top[i].y), t1 = new Vector3(top[j].x, yTop, top[j].y);
                Vector3 b0 = new Vector3(bottom[i].x, yBottom, bottom[i].y), b1 = new Vector3(bottom[j].x, yBottom, bottom[j].y);
                Quad(b1, t1, t0, b0, side);
                if (topCol.a > 0f) Tri(new Vector3(ct.x, yTop, ct.y), t0, t1, topCol);
                if (capBottom) Tri(new Vector3(cb.x, yBottom, cb.y), b1, b0, side);
            }
        }

        /// <summary>A rough rock: a jittered box.</summary>
        public void Rock(Vector3 c, Vector3 size, Color col, float yaw)
        {
            Quaternion q = Quaternion.Euler(_rng.Range(-15f, 15f), yaw, _rng.Range(-15f, 15f));
            Vector3 h = 0.5f * size;
            var p = new Vector3[8];
            for (int i = 0; i < 8; i++)
            {
                Vector3 o = new Vector3((i & 1) != 0 ? h.x : -h.x, (i & 2) != 0 ? h.y : -h.y, (i & 4) != 0 ? h.z : -h.z);
                o = Vector3.Scale(o, new Vector3(_rng.Range(0.7f, 1.15f), _rng.Range(0.7f, 1.15f), _rng.Range(0.7f, 1.15f)));
                p[i] = c + q * o;
            }
            Quad(p[2], p[6], p[7], p[3], col);
            Quad(p[0], p[1], p[5], p[4], col);
            Quad(p[0], p[2], p[3], p[1], col);
            Quad(p[5], p[7], p[6], p[4], col);
            Quad(p[4], p[6], p[2], p[0], col);
            Quad(p[1], p[3], p[7], p[5], col);
        }

        public float Rand(float a, float b) { return _rng.Range(a, b); }

        public Mesh ToMesh(string name)
        {
            var m = new Mesh { name = name };
            if (_v.Count > 65000) m.indexFormat = IndexFormat.UInt32;
            m.SetVertices(_v);
            m.SetNormals(_n);
            m.SetColors(_c);
            m.SetUVs(0, _uv);
            m.SetTriangles(_t, 0);
            m.RecalculateBounds();
            return m;
        }

        /// <summary>A GameObject drawing the collected geometry (none if nothing was added).</summary>
        public GameObject Emit(string name, Transform parent, Vector3 localPos)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            if (_v.Count == 0) return go;
            go.AddComponent<MeshFilter>().sharedMesh = ToMesh(name);
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = LandmarkModels.Material();
            mr.shadowCastingMode = ShadowCastingMode.On;
            return go;
        }
    }
}
