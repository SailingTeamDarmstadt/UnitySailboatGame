using System;
using System.Collections.Generic;
using UnityEngine;

namespace SailSim
{
    /// <summary>What a face is made of: the detail SailSim/Landmark draws on it (the numbers are the shader's).</summary>
    enum Surface { Plain = 0, Tiles = 1, Boards = 2, Brick = 3, Glass = 4, Gloss = 5, Corrugated = 6, Planks = 7, Stone = 8 }

    /// <summary>The larger building blocks: lofted hulls, rounded cabins, tubes, roofs with eaves and windows that light up.</summary>
    sealed partial class MeshKit
    {
        /// <summary>The surface of the faces that follow.</summary>
        public Surface surface;
        /// <summary>Where <see cref="Window"/> puts the light of lit windows, in the same frame; null: no lights.</summary>
        public LampKit lamps;
        SmallRng _light;        // which windows are lit: a stream of its own, so lights never change shapes or paint

        /// <summary>
        /// A skin over rings of points (each ring the same number), smooth except across edges sharper than 40 deg.
        /// colours: one per strip between point j and j + 1, or one for all. closed: the last point joins the first.
        /// Faces turn away from the middle of their rings. caps close the first and last ring with a fan.
        /// </summary>
        public void Loft(Vector3[][] rings, Color[] colours, bool closed, bool capFirst = false, bool capLast = false)
        {
            int R = rings.Length, P = rings[0].Length, J = closed ? P : P - 1;
            var fn = new Vector3[(R - 1) * J];
            var flip = new bool[fn.Length];
            var mid = new Vector3[R];
            for (int i = 0; i < R; i++)
            {
                foreach (Vector3 q in rings[i]) mid[i] += q;
                mid[i] /= P;
            }
            for (int i = 0; i < R - 1; i++)
                for (int j = 0; j < J; j++)
                {
                    Vector3 a = rings[i][j], b = rings[i + 1][j], c = rings[i + 1][(j + 1) % P], d = rings[i][(j + 1) % P];
                    Vector3 n = Vector3.Cross(c - a, d - b);
                    int f = i * J + j;
                    flip[f] = Vector3.Dot(n, 0.25f * (a + b + c + d) - 0.5f * (mid[i] + mid[i + 1])) < 0f;
                    fn[f] = (flip[f] ? -n : n).normalized;
                }
            var cols = new Color[colours.Length];
            for (int i = 0; i < cols.Length; i++) cols[i] = Vary(colours[i]);
            for (int i = 0; i < R - 1; i++)
                for (int j = 0; j < J; j++)
                {
                    int f = i * J + j, jn = (j + 1) % P;
                    if (fn[f].sqrMagnitude < 0.5f) continue;
                    Vector3 a = rings[i][j], b = rings[i + 1][j], c = rings[i + 1][jn], d = rings[i][jn];
                    Color col = cols[Mathf.Min(j, cols.Length - 1)];
                    int k = _v.Count;
                    Smooth(a, fn, f, i, j, 0, 0, R, J, closed, col); Smooth(b, fn, f, i, j, 1, 0, R, J, closed, col);
                    Smooth(c, fn, f, i, j, 1, 1, R, J, closed, col); Smooth(d, fn, f, i, j, 0, 1, R, J, closed, col);
                    if (flip[f]) { _t.Add(k); _t.Add(k + 2); _t.Add(k + 1); _t.Add(k); _t.Add(k + 3); _t.Add(k + 2); }
                    else { _t.Add(k); _t.Add(k + 1); _t.Add(k + 2); _t.Add(k); _t.Add(k + 2); _t.Add(k + 3); }
                }
            if (capFirst) Fan(rings[0], mid[0] - mid[1], colours[colours.Length - 1]);
            if (capLast) Fan(rings[R - 1], mid[R - 1] - mid[R - 2], colours[colours.Length - 1]);
        }

        void Smooth(Vector3 p, Vector3[] fn, int f, int i, int j, int di, int dj, int R, int J, bool closed, Color col)
        {
            Vector3 n = Vector3.zero;
            for (int a = i + di - 1; a <= i + di; a++)
                for (int b = j + dj - 1; b <= j + dj; b++)
                {
                    if (a < 0 || a >= R - 1) continue;
                    int bb = b;
                    if (bb < 0 || bb >= J) { if (!closed) continue; bb = (bb + J) % J; }
                    Vector3 q = fn[a * J + bb];
                    if (Vector3.Dot(q, fn[f]) > 0.766f) n += q;
                }
            Vertex(p, n.sqrMagnitude > 1e-6f ? n.normalized : fn[f], FaceUv(p, fn[f]), col);
        }

        /// <summary>A flat, convex face through the points, turned to face along towards.</summary>
        public void Fan(Vector3[] ring, Vector3 towards, Color col)
        {
            Vector3 m = Vector3.zero;
            foreach (Vector3 q in ring) m += q;
            m /= ring.Length;
            col = Vary(col);
            float keep = jitter;
            jitter = 0f;
            for (int i = 0; i < ring.Length; i++)
            {
                Vector3 a = ring[i], b = ring[(i + 1) % ring.Length];
                if (Vector3.Dot(Vector3.Cross(a - m, b - m), towards) >= 0f) Tri(m, a, b, col); else Tri(m, b, a, col);
            }
            jitter = keep;
        }

        /// <summary>
        /// A boat's hull in the current frame: bow along +z, waterline at y 0, with a crowned deck and a rail along its edge.
        /// sheer: deck edge height at t = -1 (stern) .. 1 (stem); full: how far forward the beam carries (1.5 fine, 4
        /// bluff); transom: the stern's width as a share of the beam; flare: how much narrower the waterline is at the bow
        /// (0..0.6); rake: m the stem leans forward from waterline to deck. Colours: topsides, a stripe under the rail, the
        /// boot top at the waterline, the bottom and the deck.
        /// </summary>
        public void Hull(float length, float beam, Func<float, float> sheer, float draft, float full, float transom, float flare, float rake,
                         Color topsides, Color stripe, Color boot, Color bottom, Color deck, int stations = 22, float rail = 0.05f)
        {
            const int H = 7;                    // heights from the sheer down to the keel
            var rings = new Vector3[stations][];
            var edgeS = new Vector3[stations];
            var edgeP = new Vector3[stations];
            for (int i = 0; i < stations; i++)
            {
                // closer stations towards the stem, where the lines turn
                float t = Mathf.Sin(Mathf.Lerp(-0.5f, 0.5f, i / (stations - 1f)) * Mathf.PI);
                float top = sheer(t), hb = HullHalfBeam(t, beam, full, transom);
                float[] ys = { top, top * 0.84f, top * 0.42f, Mathf.Min(0.12f * top, 0.35f), -0.02f * draft, -0.6f * draft, -draft };
                rings[i] = new Vector3[2 * H - 1];
                for (int h = 0; h < H; h++)
                {
                    float up = Mathf.Clamp01(ys[h] / top), fore = Mathf.Max(0f, t);
                    float narrow = 1f - (0.05f + flare * fore * fore) * (1f - up);              // flare
                    if (h == 4) narrow *= 0.97f; else if (h == 5) narrow *= 0.72f; else if (h == 6) narrow = 0.02f;
                    float lift = h >= 5 ? Mathf.Max(0f, Mathf.Abs(t) - 0.55f) * 1.3f * draft : 0f;      // the bottom rises to both ends
                    float z = 0.5f * length * t - rake * (1f - up) * fore * fore * fore;
                    rings[i][h] = new Vector3(hb * narrow, ys[h] + lift, z);
                    rings[i][2 * H - 2 - h] = new Vector3(-hb * narrow, ys[h] + lift, z);
                }
                edgeS[i] = rings[i][0];
                edgeP[i] = rings[i][2 * H - 2];
            }
            Color[] side = { stripe, topsides, topsides, boot, bottom, bottom };
            var cols = new Color[2 * H - 2];
            for (int h = 0; h < H - 1; h++) cols[h] = cols[2 * H - 3 - h] = side[h];
            Loft(rings, cols, false);
            Fan(rings[0], Vector3.back, topsides);          // transom
            for (int i = 0; i < stations - 1; i++)          // deck, a little crowned
            {
                Vector3 c0 = 0.5f * (edgeS[i] + edgeP[i]) + Vector3.up * 0.03f * edgeS[i].x, c1 = 0.5f * (edgeS[i + 1] + edgeP[i + 1]) + Vector3.up * 0.03f * edgeS[i + 1].x;
                float keep = jitter;
                jitter = 0f;
                Quad(edgeP[i], edgeP[i + 1], c1, c0, deck);
                Quad(c0, c1, edgeS[i + 1], edgeS[i], deck);
                jitter = keep;
            }
            if (rail > 0f) { Tube(edgeS, rail, 5, stripe); Tube(edgeP, rail, 5, stripe); }
        }

        /// <summary>Half the width at the deck of a <see cref="Hull"/> at t = -1 (stern) .. 1 (stem).</summary>
        public static float HullHalfBeam(float t, float beam, float full, float transom)
        {
            return 0.5f * beam * (t >= 0f ? Mathf.Max(0.004f, 1f - Mathf.Pow(t, full)) : 1f - (1f - transom) * t * t);
        }

        /// <summary>
        /// A rounded cabin, wheelhouse or deckhouse on bottomCentre: corner radius seen from above, front (+z) and back
        /// leaning in by m at the top, sides leaning in by tumble m each, a bevelled roof edge.
        /// </summary>
        public void Cabin(Vector3 bc, Vector3 size, float corner, float rakeFront, float rakeBack, float tumble, float bevel, Color wall, Color roof)
        {
            float[] up = { 0f, 1f - bevel / size.y, 1f }, inset = { 0f, 0f, bevel };
            const int N = 4;                    // points per corner
            var rings = new Vector3[3][];
            for (int i = 0; i < 3; i++)
            {
                rings[i] = new Vector3[4 * N];
                float hx = 0.5f * size.x - tumble * up[i] - inset[i];
                float zf = 0.5f * size.z - rakeFront * up[i] - inset[i], zb = -0.5f * size.z + rakeBack * up[i] + inset[i];
                float r = Mathf.Min(corner, 0.45f * Mathf.Min(2f * hx, zf - zb));
                for (int q = 0; q < 4; q++)
                    for (int s = 0; s < N; s++)
                    {
                        float a = 0.5f * Mathf.PI * (q + s / (N - 1f));
                        float sx = q < 2 ? 1f : -1f, z = q == 0 || q == 3 ? zf - r : zb + r;
                        rings[i][q * N + s] = bc + new Vector3(sx * (hx - r) + r * Mathf.Sin(a), up[i] * size.y, z + r * Mathf.Cos(a));
                    }
            }
            Loft(rings, new[] { wall }, true);
            Fan(rings[2], Vector3.up, roof);
        }

        /// <summary>A round bar along the points.</summary>
        public void Tube(Vector3[] pts, float r, int sides, Color col)
        {
            var rings = new Vector3[pts.Length][];
            for (int i = 0; i < pts.Length; i++)
            {
                Vector3 d = (pts[Mathf.Min(i + 1, pts.Length - 1)] - pts[Mathf.Max(i - 1, 0)]).normalized;
                Vector3 x = Vector3.Cross(Mathf.Abs(d.y) > 0.95f ? Vector3.forward : Vector3.up, d).normalized, y = Vector3.Cross(d, x);
                rings[i] = new Vector3[sides];
                for (int s = 0; s < sides; s++)
                {
                    float a = 2f * Mathf.PI * s / sides;
                    rings[i][s] = pts[i] + r * (Mathf.Cos(a) * x + Mathf.Sin(a) * y);
                }
            }
            Loft(rings, new[] { col }, true);
        }

        public void Tube(Vector3 a, Vector3 b, float r, int sides, Color col) { Tube(new[] { a, b }, r, sides, col); }

        /// <summary>
        /// A window on a wall: glass w x h in a frame that stands out from it, with cols x rows panes. centre: on the wall;
        /// outward: away from it; up: up the wall. When it is dark it is lit with the chance lit, by its own draw, some
        /// with drawn curtains, some bright; glow: m, the shine seen from far off (0 none).
        /// </summary>
        public void Window(Vector3 centre, Vector3 outward, Vector3 up, float w, float h, Color frame, float lit = 0.55f, int cols = 2, int rows = 1, float bar = 0.07f, float glow = 0.7f)
        {
            Surface keep = surface;
            outward.Normalize();
            Vector3 right = Vector3.Cross(outward, up).normalized;
            up = Vector3.Cross(right, outward);
            Vector3 X = 0.5f * w * right, Y = 0.5f * h * up, g = centre + 0.03f * outward;
            surface = Surface.Glass;
            FaceTo(g, X, Y, outward, new Color(0.09f, 0.11f, 0.14f));
            surface = Surface.Plain;
            if (bar > 0f)
            {
                Vector3 f = centre + 0.04f * outward;
                Bar(f - Y, X + 0.5f * bar * right, up, outward, bar, 0.09f, frame);
                Bar(f + Y, X + 0.5f * bar * right, up, outward, bar, 0.09f, frame);
                Bar(f - X, Y, right, outward, bar, 0.09f, frame);
                Bar(f + X, Y, right, outward, bar, 0.09f, frame);
                for (int i = 1; i < cols; i++) Bar(f + X * (2f * i / cols - 1f), Y, right, outward, 0.55f * bar, 0.05f, frame);
                for (int i = 1; i < rows; i++) Bar(f + Y * (2f * i / rows - 1f), X, up, outward, 0.55f * bar, 0.05f, frame);
            }
            surface = keep;
            float on = _light.Next01(), tint = _light.Next01(), bright = _light.Range(0.5f, 1f);
            if (lamps == null || on >= lit) return;
            lamps.Frame(M);
            Color c = Color.Lerp(Lamps.Warm, Lamps.White, 0.55f * tint * tint) * bright;
            lamps.Pane(centre + 0.045f * outward, X, Y, c);
            if (glow > 0f) lamps.Shine(centre + 0.1f * outward, c, glow);
        }

        /// <summary>0-1 from the stream that decides what is lit.</summary>
        public float LampDraw() { return _light.Next01(); }

        /// <summary>A flat bar: half its length as a vector, across it (b wide) and out of the wall (d deep).</summary>
        void Bar(Vector3 c, Vector3 half, Vector3 across, Vector3 outward, float b, float d, Color col)
        {
            Vector3 A = 0.5f * b * across, D = 0.5f * d * outward;
            FaceTo(c + D, half, A, outward, col);
            FaceTo(c + A, half, D, across, col);
            FaceTo(c - A, half, D, -across, col);
        }

        /// <summary>A rectangle: centre, its half extents as vectors, and the side it faces.</summary>
        public void FaceTo(Vector3 c, Vector3 x, Vector3 y, Vector3 towards, Color col)
        {
            if (Vector3.Dot(Vector3.Cross(2f * y, 2f * x + 2f * y), towards) >= 0f) Quad(c - x - y, c - x + y, c + x + y, c + x - y, col);
            else Quad(c - x - y, c + x - y, c + x + y, c - x + y, col);
        }

        /// <summary>
        /// A gable roof with thickness: slabs th thick overhanging the walls by eaves (sides) and verge (ends), the wall
        /// triangles under it, white barge boards and a ridge. bc: middle of the walls' top; len x wid the walls.
        /// </summary>
        public void Roof(Vector3 bc, float len, float wid, float rise, float eaves, float verge, float th, Color roof, Surface cover, Color wall, Color trim)
        {
            Surface keep = surface;
            float hw = 0.5f * wid, hl = 0.5f * len, k = rise / hw, L = hl + verge;
            for (int e = -1; e <= 1; e += 2)        // the gable ends, in the walls' own surface
                Fan(new[] { bc + new Vector3(-hw, 0f, e * hl), bc + new Vector3(0f, rise, e * hl), bc + new Vector3(hw, 0f, e * hl) }, new Vector3(0f, 0f, e), wall);
            Vector3 up = Vector3.up * th;
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 ridge = bc + new Vector3(0f, rise, 0f), eave = bc + new Vector3(s * (hw + eaves), -k * eaves, 0f), z = new Vector3(0f, 0f, L);
                Vector3 m = 0.5f * (ridge + eave), half = 0.5f * (ridge - eave), n = Vector3.Cross(half, z) * -s;
                if (n.y < 0f) n = -n;
                surface = cover;
                FaceTo(m + up, z, half, n, roof);
                surface = Surface.Plain;
                FaceTo(m, z, half, -n, trim * 0.75f);
                FaceTo(eave + 0.5f * up, z, 0.5f * up, new Vector3(s, 0f, 0f), trim * 0.85f);
                for (int e = -1; e <= 1; e += 2) FaceTo(m + e * z + 0.5f * up, half, 0.5f * up, new Vector3(0f, 0f, e), trim);
                // gutter
                Tube(eave - z + new Vector3(s * 0.05f, 0.5f * th, 0f), eave + z + new Vector3(s * 0.05f, 0.5f * th, 0f), 0.06f, 5, new Color(0.45f, 0.46f, 0.47f));
            }
            Tube(bc + new Vector3(0f, rise + th, -L), bc + new Vector3(0f, rise + th, L), 0.11f, 6, roof * 0.85f);
            surface = keep;
        }
    }
}
