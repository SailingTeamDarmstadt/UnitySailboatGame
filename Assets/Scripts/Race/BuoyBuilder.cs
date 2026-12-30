using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace SailSim
{
    /// <summary>
    /// Builds a buoy of any <see cref="BuoyLook"/> as one procedural mesh (a sub-mesh per colour): the body turned
    /// on a lathe and painted in bands or stripes, weed at the waterline, a topmark on a short mast, a flag, digits
    /// or letters painted on (stroke glyphs, no fonts), weathered paint. No primitives, so no colliders to strip.
    /// </summary>
    public static class BuoyBuilder
    {
        static readonly Dictionary<Color, Material> Materials = new Dictionary<Color, Material>();

        /// <summary>Builds the look under root (local up = buoy up, waterline at y 0) and its collider. seed: weathering;
        /// lantern: a small lantern on top. Returns the height of the lantern (m above the waterline).</summary>
        public static float Build(GameObject root, BuoyLook look, int seed, bool lantern = false)
        {
            var w = new Weather(seed, look.shape);
            var mb = new MeshParts();
            float top = Body(mb, look, w);
            MeshParts flagMesh;
            Vector3 flagPos;
            Extras(mb, look, w, top, out flagMesh, out flagPos);
            float lampY = mb.Top;
            if (lantern) mb.Cylinder(new Vector3(0f, lampY - 0.03f, 0f), 0.07f, 0.2f, Quant(BuoyLook.Paint("white")), 8);

            var go = new GameObject("Buoy");
            go.transform.SetParent(root.transform, false);
            float s = Mathf.Clamp(look.scale, 0.5f, 2f);
            go.transform.localScale = new Vector3(s, s, s);
            go.AddComponent<MeshFilter>().sharedMesh = mb.ToMesh("Buoy_" + BuoyLook.ShapeName(look.shape));
            var mr = go.AddComponent<MeshRenderer>();
            var mats = new Material[mb.colours.Count];
            for (int i = 0; i < mats.Length; i++) mats[i] = GetMaterial(mb.colours[i]);
            mr.sharedMaterials = mats;
            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.lightProbeUsage = LightProbeUsage.Off;
            mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            if (flagMesh != null)
            {
                Transform pivot = WindFlag.Pivot(go.transform, flagPos);
                var cloth = new GameObject("Cloth");
                cloth.transform.SetParent(pivot, false);
                cloth.AddComponent<MeshFilter>().sharedMesh = flagMesh.ToMesh("BuoyFlag");
                var fr = cloth.AddComponent<MeshRenderer>();
                fr.sharedMaterial = GetMaterial(flagMesh.colours[0]);
                fr.shadowCastingMode = ShadowCastingMode.On;
                fr.lightProbeUsage = LightProbeUsage.Off;
                fr.reflectionProbeUsage = ReflectionProbeUsage.Off;
            }

            var c = root.AddComponent<CapsuleCollider>();
            c.radius = look.Radius;
            c.height = Mathf.Max(look.Height + 0.6f, 2f * look.Radius + 0.1f);
            c.center = new Vector3(0f, 0.5f * look.Height - 0.3f, 0f);
            return s * (lampY + 0.1f);
        }

        // ------------------------------------------------------------------ weathering

        sealed class Weather
        {
            public readonly float fade, dirt, weed;
            public readonly Color weedColour;

            public Weather(int seed, BuoyShape shape)
            {
                var rng = new SmallRng((uint)seed);
                float u = rng.Next01();
                fade = 0.32f * u * u;                       // most buoys fairly fresh, some sun bleached
                dirt = 0.16f * rng.Next01() * rng.Next01();
                bool racing = shape == BuoyShape.Tetrahedron || shape == BuoyShape.Cylinder || shape == BuoyShape.Inflatable;
                weed = racing ? rng.Range(0.0f, 0.06f) : rng.Range(0.04f, 0.32f);
                weedColour = Color.Lerp(new Color(0.16f, 0.2f, 0.07f), new Color(0.27f, 0.21f, 0.11f), rng.Next01());
            }

            /// <summary>A paint colour as the weather left it (quantized, so buoys share materials).</summary>
            public Color Paint(Color c, float amount = 1f)
            {
                Color bleach = new Color(0.86f, 0.85f, 0.8f);
                c = Color.Lerp(c, bleach, fade * 0.55f * amount);
                c *= 1f - dirt * amount;
                return Quant(c);
            }

            public Color Weed { get { return Quant(weedColour); } }
        }

        static Color Quant(Color c)
        {
            const float q = 40f;
            return new Color(Mathf.Round(c.r * q) / q, Mathf.Round(c.g * q) / q, Mathf.Round(c.b * q) / q, 1f);
        }

        // ------------------------------------------------------------------ bodies

        /// <summary>The body; returns the height of its top (where a topmark or flag goes).</summary>
        static float Body(MeshParts mb, BuoyLook look, Weather w)
        {
            var prof = new List<Vector2>();
            int sides = 24;
            float paintTop;      // bands are spread over y in [0, paintTop]
            float top;
            switch (look.shape)
            {
                case BuoyShape.Can:
                    P(prof, 0f, -0.5f, 0.8f, -0.5f, 0.85f, -0.38f, 0.85f, 0.25f, 0.76f, 0.35f, 0.6f, 0.35f, 0.6f, 1.8f, 0f, 1.8f);
                    paintTop = top = 1.8f;
                    break;
                case BuoyShape.Cone:
                    P(prof, 0f, -0.5f, 0.8f, -0.5f, 0.85f, -0.38f, 0.85f, 0.25f, 0.76f, 0.35f, 0.62f, 0.35f, 0.05f, 2.36f, 0f, 2.4f);
                    paintTop = top = 2.36f;
                    break;
                case BuoyShape.Sphere:
                    Arc(prof, 0.9f, 0.6f, 14);
                    paintTop = top = 1.5f;
                    break;
                case BuoyShape.Pillar:
                    P(prof, 0f, -0.6f, 0.95f, -0.6f, 1.0f, -0.42f, 1.0f, 0.3f, 0.85f, 0.45f, 0.36f, 0.5f, 0.36f, 3.12f, 0.56f, 3.14f, 0.56f, 3.3f, 0f, 3.3f);
                    paintTop = 3.3f; top = 3.3f;
                    break;
                case BuoyShape.Spar:
                    P(prof, 0f, -0.8f, 0.22f, -0.8f, 0.22f, 2.95f, 0.17f, 3.0f, 0f, 3.0f);
                    sides = 12;
                    paintTop = top = 3.0f;
                    break;
                case BuoyShape.Tetrahedron:
                    P(prof, 0f, -0.2f, 1.45f, -0.2f, 0.06f, 2.34f, 0f, 2.4f);
                    sides = 3;
                    paintTop = top = 2.4f;
                    break;
                case BuoyShape.Cylinder:
                    P(prof, 0f, -0.4f, 0.9f, -0.4f, 0.9f, 1.95f, 0.86f, 2.08f, 0.76f, 2.17f, 0.6f, 2.2f, 0f, 2.2f);
                    paintTop = top = 2.2f;
                    break;
                case BuoyShape.Inflatable:
                    P(prof, 0f, -0.4f, 0.95f, -0.4f, 0.95f, 1.6f);
                    for (int i = 1; i <= 8; i++)
                    {
                        float a = 0.5f * Mathf.PI * i / 8f;
                        prof.Add(new Vector2(0.95f * Mathf.Cos(a), 1.6f + 1.0f * Mathf.Sin(a)));
                    }
                    paintTop = top = 2.6f;
                    break;
                case BuoyShape.MooringBall:
                    Arc(prof, 0.45f, 0.25f, 10);
                    sides = 16;
                    paintTop = top = 0.7f;
                    break;
                case BuoyShape.Float:
                    P(prof, 0f, -0.2f, 0.25f, -0.2f, 0.25f, 0.28f, 0.19f, 0.35f, 0f, 0.35f);
                    sides = 12;
                    paintTop = top = 0.35f;
                    break;
                default:   // pole
                    P(prof, 0f, -1.5f, 0.09f, -1.5f, 0.075f, 3.0f, 0f, 3.02f);
                    sides = 8;
                    paintTop = top = 3.0f;
                    break;
            }

            Color[] paint = new Color[look.colors.Length];
            for (int i = 0; i < paint.Length; i++) paint[i] = w.Paint(BuoyLook.Paint(look.colors[i]));
            float weedTop = look.shape == BuoyShape.Pole ? 0.6f * w.weed : w.weed;
            System.Func<float, float, Color> colourAt = (y, ang) =>
            {
                if (y < weedTop) return w.Weed;
                int n = paint.Length;
                if (n == 1) return paint[0];
                if (look.stripes)
                {
                    int k = Mathf.FloorToInt(Mathf.Repeat(ang, 2f * Mathf.PI) / (2f * Mathf.PI) * 8f);
                    return paint[k % n];
                }
                int b = Mathf.Clamp(Mathf.FloorToInt((paintTop - y) / paintTop * n), 0, n - 1);
                return paint[b];
            };
            var cuts = new List<float> { weedTop };
            if (!look.stripes) for (int i = 1; i < paint.Length; i++) cuts.Add(paintTop * (1f - (float)i / paint.Length));
            if (look.shape == BuoyShape.Inflatable)
            {
                // the classic white band round the middle
                Color band = w.Paint(BuoyLook.Paint("white"));
                System.Func<float, float, Color> inner = colourAt;
                colourAt = (y, ang) => (y > 1.0f && y < 1.16f) ? band : inner(y, ang);
                cuts.Add(1.0f); cuts.Add(1.16f);
            }
            prof = Cut(prof, cuts);
            mb.Lathe(prof, sides, colourAt, Vector3.zero, look.stripes ? 24 : sides);

            if (look.shape == BuoyShape.Pole && look.topmark == BuoyTopmark.None && look.colors.Length == 1 && look.colors[0] == "brown")
            {
                // a withy: a broom of twigs on top
                Color twig = w.Paint(new Color(0.3f, 0.24f, 0.15f));
                var broom = new List<Vector2> { new Vector2(0.03f, 2.35f), new Vector2(0.2f, 2.95f), new Vector2(0.34f, 3.5f), new Vector2(0.0f, 3.38f) };
                mb.Lathe(broom, 7, (y, a) => twig, Vector3.zero, 7, true);
                top = 3.4f;
            }
            if (look.shape == BuoyShape.MooringBall)
            {
                Color metal = w.Paint(BuoyLook.Paint("grey"));
                var eye = new List<Vector2>();
                P(eye, 0f, 0.68f, 0.06f, 0.68f, 0.06f, 0.82f, 0f, 0.82f);
                mb.Lathe(eye, 8, (y, a) => metal, Vector3.zero, 8);
                top = 0.82f;
            }
            if (!string.IsNullOrEmpty(look.number)) Number(mb, look, prof, paint, w);
            return top;
        }

        static void P(List<Vector2> prof, params float[] xy)
        {
            for (int i = 0; i + 1 < xy.Length; i += 2) prof.Add(new Vector2(xy[i], xy[i + 1]));
        }

        static void Arc(List<Vector2> prof, float r, float cy, int steps)
        {
            for (int i = 0; i <= steps; i++)
            {
                float a = -0.5f * Mathf.PI + Mathf.PI * i / steps;
                prof.Add(new Vector2(Mathf.Max(0f, r * Mathf.Cos(a)), cy + r * Mathf.Sin(a)));
            }
        }

        /// <summary>The profile with points added where it crosses the given heights (so bands have clean edges).</summary>
        static List<Vector2> Cut(List<Vector2> prof, List<float> ys)
        {
            var o = new List<Vector2> { prof[0] };
            for (int i = 1; i < prof.Count; i++)
            {
                Vector2 a = prof[i - 1], b = prof[i];
                var ts = new List<float>();
                foreach (float y in ys)
                    if ((y - a.y) * (y - b.y) < 0f) ts.Add((y - a.y) / (b.y - a.y));
                ts.Sort();
                foreach (float t in ts) o.Add(Vector2.Lerp(a, b, t));
                o.Add(b);
            }
            return o;
        }

        static float RadiusAt(List<Vector2> prof, float y, out float slope)
        {
            // the outermost surface at height y (bodies rise monotonically except for caps)
            float best = 0f;
            slope = 0f;
            for (int i = 1; i < prof.Count; i++)
            {
                Vector2 a = prof[i - 1], b = prof[i];
                if ((y - a.y) * (y - b.y) > 0f || Mathf.Abs(b.y - a.y) < 1e-4f) continue;
                float t = (y - a.y) / (b.y - a.y);
                float r = Mathf.Lerp(a.x, b.x, t);
                if (r > best) { best = r; slope = (b.x - a.x) / (b.y - a.y); }
            }
            return best;
        }

        // ------------------------------------------------------------------ topmarks, flags

        static void Extras(MeshParts mb, BuoyLook look, Weather w, float top, out MeshParts flagMesh, out Vector3 flagPos)
        {
            flagMesh = null;
            flagPos = Vector3.zero;
            if (look.topmark != BuoyTopmark.None)
            {
                string tc = look.topmarkColor ?? (look.colors.Length > 0 ? look.colors[0] : "black");
                Color col = w.Paint(BuoyLook.Paint(tc), 0.6f);
                Color mast = w.Paint(BuoyLook.Paint(look.shape == BuoyShape.Pole ? tc : "grey"), 0.6f);
                float s = look.shape == BuoyShape.Pillar ? 0.3f : look.shape == BuoyShape.Pole || look.shape == BuoyShape.Spar ? 0.2f : 0.24f;
                float y = top;
                mb.Cylinder(new Vector3(0f, y, 0f), 0.04f, 0.3f, mast, 6);
                y += 0.3f;
                switch (look.topmark)
                {
                    case BuoyTopmark.Can:
                        mb.Cylinder(new Vector3(0f, y, 0f), s * 0.85f, s * 1.5f, col, 12);
                        break;
                    case BuoyTopmark.Cone:
                        mb.Cone(new Vector3(0f, y, 0f), s, s * 1.7f, true, col);
                        break;
                    case BuoyTopmark.ConesUp:
                        mb.Cone(new Vector3(0f, y, 0f), s, s * 1.5f, true, col);
                        mb.Cylinder(new Vector3(0f, y + s * 1.5f, 0f), 0.03f, s * 0.4f, mast, 6);
                        mb.Cone(new Vector3(0f, y + s * 1.9f, 0f), s, s * 1.5f, true, col);
                        break;
                    case BuoyTopmark.ConesDown:
                        mb.Cone(new Vector3(0f, y + s * 1.5f, 0f), s, s * 1.5f, false, col);
                        mb.Cylinder(new Vector3(0f, y + s * 1.5f, 0f), 0.03f, s * 0.4f, mast, 6);
                        mb.Cone(new Vector3(0f, y + s * 3.4f, 0f), s, s * 1.5f, false, col);
                        break;
                    case BuoyTopmark.ConesBaseToBase:
                        mb.Cone(new Vector3(0f, y + s * 1.5f, 0f), s, s * 1.5f, false, col);
                        mb.Cone(new Vector3(0f, y + s * 1.5f, 0f), s, s * 1.5f, true, col);
                        break;
                    case BuoyTopmark.ConesPointToPoint:
                        mb.Cone(new Vector3(0f, y, 0f), s, s * 1.5f, true, col);
                        mb.Cone(new Vector3(0f, y + s * 3f, 0f), s, s * 1.5f, false, col);
                        break;
                    case BuoyTopmark.TwoBalls:
                        mb.Ball(new Vector3(0f, y + s, 0f), s, col);
                        mb.Cylinder(new Vector3(0f, y + s * 1.8f, 0f), 0.03f, s * 0.6f, mast, 6);
                        mb.Ball(new Vector3(0f, y + s * 3.2f, 0f), s, col);
                        break;
                    case BuoyTopmark.Ball:
                        mb.Ball(new Vector3(0f, y + s, 0f), s, col);
                        break;
                    case BuoyTopmark.Cross:
                        mb.Box(new Vector3(0f, y + s * 1.1f, 0f), new Vector3(s * 0.28f, s * 2.4f, s * 0.28f), Quaternion.Euler(0f, 0f, 45f), col);
                        mb.Box(new Vector3(0f, y + s * 1.1f, 0f), new Vector3(s * 0.28f, s * 2.4f, s * 0.28f), Quaternion.Euler(0f, 0f, -45f), col);
                        break;
                }
            }
            if (look.flag != null)
            {
                bool small = look.shape == BuoyShape.Float || look.shape == BuoyShape.MooringBall;
                float h = small ? 1.7f : 2.2f;
                Vector2 fs = small ? new Vector2(0.38f, 0.28f) : new Vector2(0.9f, 0.6f);
                float y0 = top - 0.15f;
                Color pole = w.Paint(BuoyLook.Paint(small ? "black" : "grey"), 0.5f);
                mb.Cylinder(new Vector3(0f, y0, 0f), small ? 0.025f : 0.04f, h, pole, 6);
                // the cloth is its own object on a pivot at the top of the pole, so it flies downwind (WindFlag)
                Color f = w.Paint(BuoyLook.Paint(look.flag), 0.8f);
                var fm = new MeshParts();
                fm.Box(new Vector3(fs.x * 0.5f, -fs.y * 0.5f, 0f), new Vector3(fs.x, fs.y, 0.025f), Quaternion.identity, f);
                flagMesh = fm;
                flagPos = new Vector3(0.02f, y0 + h - 0.04f, 0f);
            }
        }

        // ------------------------------------------------------------------ painted numbers

        static void Number(MeshParts mb, BuoyLook look, List<Vector2> prof, Color[] paint, Weather w)
        {
            string text = look.number.ToUpperInvariant();
            if (text.Length > 3) text = text.Substring(0, 3);
            float y0, hMax;
            switch (look.shape)
            {
                case BuoyShape.Can: y0 = 1.05f; hMax = 0.55f; break;
                case BuoyShape.Cone: y0 = 0.85f; hMax = 0.45f; break;
                case BuoyShape.Sphere: y0 = 0.62f; hMax = 0.45f; break;
                case BuoyShape.Pillar: y0 = 1.9f; hMax = 0.42f; break;
                case BuoyShape.Spar: y0 = 1.8f; hMax = 0.3f; break;
                case BuoyShape.Tetrahedron: y0 = 0.9f; hMax = 0.5f; break;
                case BuoyShape.Cylinder: y0 = 1.25f; hMax = 0.7f; break;
                case BuoyShape.Inflatable: y0 = 0.62f; hMax = 0.6f; break;
                case BuoyShape.MooringBall: y0 = 0.27f; hMax = 0.24f; break;
                default: y0 = 0.12f; hMax = 0.14f; break;
            }
            float slope;
            float r = RadiusAt(prof, y0, out slope);
            if (r < 0.05f) return;
            if (look.shape == BuoyShape.Tetrahedron) slope *= 0.5f;   // a flat face leans half as much as its edges
            // the band behind the text decides its colour: white on dark paint, black on light
            int n = paint.Length;
            float pt = look.shape == BuoyShape.Pillar ? 3.3f : BuoyLook.ShapeHeight(look.shape);
            Color under = look.stripes || n == 1 ? paint[0] : paint[Mathf.Clamp(Mathf.FloorToInt((pt - y0) / pt * n), 0, n - 1)];
            float lum = 0.3f * under.r + 0.59f * under.g + 0.11f * under.b;
            Color ink = w.Paint(lum < 0.45f ? BuoyLook.Paint("white") : BuoyLook.Paint("black"), 0.7f);
            float h = hMax;
            float charW = h * 0.62f, gap = h * 0.18f;
            float width = text.Length * charW + (text.Length - 1) * gap;
            // fit round the body: at most a quarter of the circumference per face
            float maxW = 0.5f * Mathf.PI * r * 0.8f;
            if (width > maxW) { float k = maxW / width; h *= k; charW *= k; gap *= k; width = maxW; }
            int faces = 3;
            float tilt = Mathf.Atan(slope);     // the surface leans in by this much (cones)
            for (int f = 0; f < faces; f++)
            {
                float ang = (f + 0.5f) * 2f * Mathf.PI / faces;
                if (look.shape == BuoyShape.Tetrahedron)
                {
                    // the faces of a 3 sided lathe: middle of each flat face, at its inner radius
                    ang = (f + 0.5f) * 2f * Mathf.PI / 3f;
                }
                Vector3 outward = new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang));
                Vector3 right = new Vector3(-Mathf.Sin(ang), 0f, Mathf.Cos(ang));
                float rr = look.shape == BuoyShape.Tetrahedron ? r * 0.5f : r;
                Vector3 up = (Vector3.up + outward * slope).normalized;
                Vector3 normal = Vector3.Cross(up, right).normalized;
                if (Vector3.Dot(normal, outward) < 0f) normal = -normal;
                if (Mathf.Abs(tilt) > 1.2f) continue;
                Vector3 centre = outward * (rr + 0.015f) + Vector3.up * y0;
                float x = -0.5f * width;
                foreach (char ch in text)
                {
                    string g;
                    if (Glyphs.TryGetValue(ch, out g))
                        Glyph(mb, g, centre, right, up, normal, x, h, charW, ink, rr, look.shape == BuoyShape.Tetrahedron ? 0f : look.shape == BuoyShape.Sphere || look.shape == BuoyShape.MooringBall ? 2f : 1f);
                    x += charW + gap;
                }
            }
        }

        /// <summary>Strokes of a glyph on a 4 x 6 grid, polylines split by '|'.</summary>
        static void Glyph(MeshParts mb, string g, Vector3 centre, Vector3 right, Vector3 up, Vector3 normal, float x0, float h, float w, Color ink, float r, float wrap)
        {
            float u = h / 6f;
            float sw = 0.85f * u;
            foreach (string line in g.Split('|'))
            {
                string[] pts = line.Trim().Split(' ');
                for (int i = 1; i < pts.Length; i++)
                {
                    Vector2 a = G(pts[i - 1]), b = G(pts[i]);
                    Vector2 pa = new Vector2(x0 + a.x / 4f * w, (a.y - 3f) * u);
                    Vector2 pb = new Vector2(x0 + b.x / 4f * w, (b.y - 3f) * u);
                    Vector2 d = (pb - pa).normalized;
                    Vector2 n = new Vector2(-d.y, d.x) * (0.5f * sw);
                    pa -= d * (0.5f * sw); pb += d * (0.5f * sw);
                    // in short pieces, each bent onto the round body (a long straight stroke would sink into it)
                    int pieces = Mathf.Max(1, Mathf.CeilToInt((pb - pa).magnitude / 0.04f));
                    for (int k = 0; k < pieces; k++)
                    {
                        Vector2 qa = Vector2.Lerp(pa, pb, (float)k / pieces), qb = Vector2.Lerp(pa, pb, (float)(k + 1) / pieces);
                        mb.Quad(Place(qa + n, centre, right, up, normal, r, wrap), Place(qb + n, centre, right, up, normal, r, wrap),
                                Place(qb - n, centre, right, up, normal, r, wrap), Place(qa - n, centre, right, up, normal, r, wrap), normal, ink);
                    }
                }
            }
        }

        static Vector3 Place(Vector2 p, Vector3 centre, Vector3 right, Vector3 up, Vector3 normal, float r, float wrap)
        {
            // on a round body, bend the text back with the surface (so it does not float off the sides)
            float back = wrap > 0f && r > 0.05f ? (r - Mathf.Sqrt(Mathf.Max(0f, r * r - p.x * p.x))) : 0f;
            if (wrap > 1f && r > 0.05f) back += r - Mathf.Sqrt(Mathf.Max(0f, r * r - p.y * p.y));   // a ball: bent up and down too
            return centre + right * p.x + up * p.y - normal * back;
        }

        static Vector2 G(string s)
        {
            int c = s.IndexOf(',');
            return new Vector2(float.Parse(s.Substring(0, c), System.Globalization.CultureInfo.InvariantCulture),
                               float.Parse(s.Substring(c + 1), System.Globalization.CultureInfo.InvariantCulture));
        }

        static readonly Dictionary<char, string> Glyphs = new Dictionary<char, string>
        {
            { '0', "0,0 4,0 4,6 0,6 0,0" }, { '1', "1,5 2,6 2,0 | 1,0 3,0" }, { '2', "0,5 1,6 3,6 4,5 4,4 0,0 4,0" },
            { '3', "0,6 4,6 2,3.6 3,3.6 4,2.6 4,1 3,0 0,0" }, { '4', "3,0 3,6 0,2 4,2" }, { '5', "4,6 0,6 0,3.6 3,3.6 4,2.6 4,1 3,0 0,0" },
            { '6', "4,6 1,6 0,5 0,0 4,0 4,3 0,3" }, { '7', "0,6 4,6 1.2,0" }, { '8', "0,0 4,0 4,6 0,6 0,0 | 0,3 4,3" },
            { '9', "0,0 4,0 4,6 0,6 0,3 4,3" },
            { 'A', "0,0 0,4 2,6 4,4 4,0 | 0,3 4,3" }, { 'B', "0,0 0,6 3,6 4,5 4,4 3,3 0,3 | 3,3 4,2 4,1 3,0 0,0" },
            { 'C', "4,0 0,0 0,6 4,6" }, { 'D', "0,0 0,6 3,6 4,5 4,1 3,0 0,0" }, { 'E', "4,0 0,0 0,6 4,6 | 0,3 3,3" },
            { 'F', "0,0 0,6 4,6 | 0,3 3,3" }, { 'G', "4,5 4,6 0,6 0,0 4,0 4,3 2,3" }, { 'H', "0,0 0,6 | 4,0 4,6 | 0,3 4,3" },
            { 'I', "2,0 2,6 | 1,0 3,0 | 1,6 3,6" }, { 'J', "0,1 1,0 3,0 4,1 4,6" }, { 'K', "0,0 0,6 | 4,6 0,3 4,0" },
            { 'L', "0,6 0,0 4,0" }, { 'M', "0,0 0,6 2,3 4,6 4,0" }, { 'N', "0,0 0,6 4,0 4,6" }, { 'O', "0,0 4,0 4,6 0,6 0,0" },
            { 'P', "0,0 0,6 4,6 4,3 0,3" }, { 'Q', "0,0 4,0 4,6 0,6 0,0 | 2,2 4,0" }, { 'R', "0,0 0,6 4,6 4,3 0,3 | 1.5,3 4,0" },
            { 'S', "4,6 0,6 0,3 4,3 4,0 0,0" }, { 'T', "0,6 4,6 | 2,6 2,0" }, { 'U', "0,6 0,0 4,0 4,6" }, { 'V', "0,6 2,0 4,6" },
            { 'W', "0,6 1,0 2,3 3,0 4,6" }, { 'X', "0,0 4,6 | 0,6 4,0" }, { 'Y', "0,6 2,3 4,6 | 2,3 2,0" }, { 'Z', "0,6 4,6 0,0 4,0" },
        };

        /// <summary>True for the characters a painted number may use.</summary>
        public static bool CanPaint(char c) { return Glyphs.ContainsKey(char.ToUpperInvariant(c)); }

        // ------------------------------------------------------------------ materials

        static Material GetMaterial(Color col)
        {
            Material m;
            if (Materials.TryGetValue(col, out m) && m != null) return m;
            Shader shader = Shader.Find("Standard");
            if (shader == null) shader = Shader.Find("Legacy Shaders/Diffuse");
            m = new Material(shader);
            m.color = col;
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", 0.3f);
            Materials[col] = m;
            return m;
        }

        // ------------------------------------------------------------------ mesh assembly

        sealed class MeshParts
        {
            public readonly List<Color> colours = new List<Color>();
            readonly List<List<int>> _tris = new List<List<int>>();
            readonly List<Vector3> _v = new List<Vector3>();
            readonly List<Vector3> _n = new List<Vector3>();

            /// <summary>The height of the highest point so far.</summary>
            public float Top
            {
                get
                {
                    float y = 0f;
                    foreach (Vector3 p in _v) y = Mathf.Max(y, p.y);
                    return y;
                }
            }

            int Sub(Color c)
            {
                int i = colours.IndexOf(c);
                if (i >= 0) return i;
                colours.Add(c);
                _tris.Add(new List<int>());
                return colours.Count - 1;
            }

            /// <summary>A quad (any winding; turned to face along normal), flat shaded.</summary>
            public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 normal, Color col)
            {
                if (Vector3.Dot(Vector3.Cross(b - a, c - a), normal) < 0f) { Vector3 t = b; b = d; d = t; }
                List<int> tr = _tris[Sub(col)];
                int i = _v.Count;
                _v.Add(a); _v.Add(b); _v.Add(c); _v.Add(d);
                for (int k = 0; k < 4; k++) _n.Add(normal);
                tr.Add(i); tr.Add(i + 1); tr.Add(i + 2);
                tr.Add(i); tr.Add(i + 2); tr.Add(i + 3);
            }

            /// <summary>
            /// Turns a profile (x = radius, y = height, bottom to top) round the y axis. colourAt(y, angle) paints each
            /// facet; flatAround (or 6 sides or fewer) shades the sides flat; doubleSided for open shells.
            /// </summary>
            public void Lathe(List<Vector2> prof, int sides, System.Func<float, float, Color> colourAt, Vector3 offset, int segments, bool doubleSided = false)
            {
                int around = Mathf.Max(sides, segments);
                bool flat = sides <= 6;
                if (flat) around = sides;
                int segs = prof.Count - 1;
                var segN = new Vector2[segs];
                for (int i = 0; i < segs; i++)
                {
                    Vector2 t = prof[i + 1] - prof[i];
                    segN[i] = t.sqrMagnitude < 1e-10f ? Vector2.up : new Vector2(t.y, -t.x).normalized;
                }
                for (int i = 0; i < segs; i++)
                {
                    Vector2 p0 = prof[i], p1 = prof[i + 1];
                    if ((p1 - p0).sqrMagnitude < 1e-10f) continue;
                    Vector2 n0 = segN[i], n1 = segN[i];
                    if (i > 0 && Vector2.Angle(segN[i - 1], segN[i]) < 32f) n0 = (segN[i - 1] + segN[i]).normalized;
                    if (i < segs - 1 && Vector2.Angle(segN[i + 1], segN[i]) < 32f) n1 = (segN[i + 1] + segN[i]).normalized;
                    float midY = 0.5f * (p0.y + p1.y);
                    for (int s = 0; s < around; s++)
                    {
                        float a0 = 2f * Mathf.PI * s / around, a1 = 2f * Mathf.PI * (s + 1) / around, am = 0.5f * (a0 + a1);
                        Color col = colourAt(midY, am);
                        List<int> tr = _tris[Sub(col)];
                        Vector3 v00 = offset + new Vector3(Mathf.Cos(a0) * p0.x, p0.y, Mathf.Sin(a0) * p0.x);
                        Vector3 v01 = offset + new Vector3(Mathf.Cos(a0) * p1.x, p1.y, Mathf.Sin(a0) * p1.x);
                        Vector3 v11 = offset + new Vector3(Mathf.Cos(a1) * p1.x, p1.y, Mathf.Sin(a1) * p1.x);
                        Vector3 v10 = offset + new Vector3(Mathf.Cos(a1) * p0.x, p0.y, Mathf.Sin(a1) * p0.x);
                        Vector3 m00, m01, m11, m10;
                        if (flat)
                        {
                            Vector3 fn = new Vector3(Mathf.Cos(am) * n0.x, n0.y, Mathf.Sin(am) * n0.x).normalized;
                            Vector3 cross = Vector3.Cross(v01 - v00, v11 - v00);
                            if (cross.sqrMagnitude < 1e-12f) cross = Vector3.Cross(v11 - v00, v10 - v00);
                            if (cross.sqrMagnitude > 1e-12f) fn = cross.normalized;
                            m00 = m01 = m11 = m10 = fn;
                        }
                        else
                        {
                            m00 = new Vector3(Mathf.Cos(a0) * n0.x, n0.y, Mathf.Sin(a0) * n0.x);
                            m10 = new Vector3(Mathf.Cos(a1) * n0.x, n0.y, Mathf.Sin(a1) * n0.x);
                            m01 = new Vector3(Mathf.Cos(a0) * n1.x, n1.y, Mathf.Sin(a0) * n1.x);
                            m11 = new Vector3(Mathf.Cos(a1) * n1.x, n1.y, Mathf.Sin(a1) * n1.x);
                        }
                        int k = _v.Count;
                        _v.Add(v00); _v.Add(v01); _v.Add(v11); _v.Add(v10);
                        _n.Add(m00); _n.Add(m01); _n.Add(m11); _n.Add(m10);
                        tr.Add(k); tr.Add(k + 1); tr.Add(k + 2);
                        tr.Add(k); tr.Add(k + 2); tr.Add(k + 3);
                        if (doubleSided)
                        {
                            int b = _v.Count;
                            _v.Add(v00); _v.Add(v01); _v.Add(v11); _v.Add(v10);
                            _n.Add(-m00); _n.Add(-m01); _n.Add(-m11); _n.Add(-m10);
                            tr.Add(b); tr.Add(b + 2); tr.Add(b + 1);
                            tr.Add(b); tr.Add(b + 3); tr.Add(b + 2);
                        }
                    }
                }
            }

            public void Cylinder(Vector3 basePos, float r, float h, Color col, int sides)
            {
                var p = new List<Vector2> { new Vector2(0f, 0f), new Vector2(r, 0f), new Vector2(r, h), new Vector2(0f, h) };
                Lathe(p, Mathf.Max(7, sides), (y, a) => col, basePos, Mathf.Max(7, sides));
            }

            public void Cone(Vector3 basePos, float r, float h, bool up, Color col)
            {
                var p = up ? new List<Vector2> { new Vector2(0f, 0f), new Vector2(r, 0f), new Vector2(0f, h) }
                           : new List<Vector2> { new Vector2(0f, -h), new Vector2(r, 0f), new Vector2(0f, 0f) };
                Lathe(p, 12, (y, a) => col, basePos, 12);
            }

            public void Ball(Vector3 centre, float r, Color col)
            {
                var p = new List<Vector2>();
                Arc(p, r, 0f, 8);
                Lathe(p, 12, (y, a) => col, centre, 12);
            }

            public void Box(Vector3 c, Vector3 size, Quaternion rot, Color col)
            {
                Vector3 e = 0.5f * size;
                Vector3 X = rot * new Vector3(e.x, 0f, 0f), Y = rot * new Vector3(0f, e.y, 0f), Z = rot * new Vector3(0f, 0f, e.z);
                Quad(c + X - Y - Z, c + X + Y - Z, c + X + Y + Z, c + X - Y + Z, X.normalized, col);
                Quad(c - X - Y - Z, c - X - Y + Z, c - X + Y + Z, c - X + Y - Z, -X.normalized, col);
                Quad(c - X + Y - Z, c - X + Y + Z, c + X + Y + Z, c + X + Y - Z, Y.normalized, col);
                Quad(c - X - Y - Z, c + X - Y - Z, c + X - Y + Z, c - X - Y + Z, -Y.normalized, col);
                Quad(c - X - Y + Z, c + X - Y + Z, c + X + Y + Z, c - X + Y + Z, Z.normalized, col);
                Quad(c - X - Y - Z, c - X + Y - Z, c + X + Y - Z, c + X - Y - Z, -Z.normalized, col);
            }

            public Mesh ToMesh(string name)
            {
                var m = new Mesh { name = name };
                if (_v.Count > 65000) m.indexFormat = IndexFormat.UInt32;
                m.SetVertices(_v);
                m.SetNormals(_n);
                m.subMeshCount = colours.Count;
                for (int i = 0; i < colours.Count; i++) m.SetTriangles(_tris[i], i);
                m.RecalculateBounds();
                return m;
            }
        }
    }
}
