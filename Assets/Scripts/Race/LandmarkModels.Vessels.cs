using System.Collections.Generic;
using UnityEngine;

namespace SailSim
{
    /// <summary>The boats and ships among the landmarks: boats at moorings, piers and marinas, ships at anchor, and their lights.</summary>
    static partial class LandmarkModels
    {
        /// <summary>A boat on a mooring: part 0 (round, width the circle it swings in; type 0 sail, 1 motor; length the
        /// boat). It weathervanes round the mooring and rides the waves (MooredBoatMotion).</summary>
        static void MooredBoat(LandmarkSpec s, Transform t)
        {
            LandmarkPart p = s.parts[0];
            var boat = new GameObject("Boat");
            boat.transform.SetParent(t, false);
            var lamps = new LampKit();
            var kit = new MeshKit(s.seed) { lamps = lamps };
            kit.Frame(Vector3.zero, 0f);
            float beam;
            SmallBoat(kit, p.length, p.type == 0, s.seed, 2, s.main, s.accent, out beam);
            kit.Emit("Mesh", boat.transform, Vector3.zero);
            SmallBoatLamps(lamps, p.length, p.type == 0, true, s.seed % 3 == 0);
            lamps.Emit(boat.transform);
            var rb = boat.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            var bc = boat.AddComponent<BoxCollider>();
            bc.size = new Vector3(beam, 2f, p.length);
            bc.center = new Vector3(0f, 0.3f, 0f);
            var m = boat.AddComponent<MooredBoatMotion>();
            m.mooring = new Vector2(s.x, s.z);
            m.reach = 3f + 0.5f * p.length;
            m.yaw = s.heading;
        }

        static readonly Color[] HullColours =
        {
            new Color(0.95f, 0.95f, 0.94f), new Color(0.95f, 0.95f, 0.94f), new Color(0.93f, 0.92f, 0.88f),
            new Color(0.1f, 0.16f, 0.32f), new Color(0.55f, 0.1f, 0.08f), new Color(0.12f, 0.3f, 0.2f), new Color(0.15f, 0.15f, 0.16f),
        };
        static readonly Color[] CoverColours =
        {
            new Color(0.1f, 0.2f, 0.45f), new Color(0.85f, 0.8f, 0.68f), new Color(0.15f, 0.15f, 0.16f), new Color(0.6f, 0.12f, 0.1f),
        };

        static void SmallBoat(MeshKit k, float L, bool sail, int seed, int salt)
        {
            var r = new SmallRng((uint)(seed * 7 + salt * 131) ^ 0xB0A7u);
            Color hull = HullColours[(int)(r.Next01() * HullColours.Length) % HullColours.Length];
            Color cover = CoverColours[(int)(r.Next01() * CoverColours.Length) % CoverColours.Length];
            float beam;
            SmallBoat(k, L, sail, seed, salt, hull, cover, out beam);
        }

        static float SmallBoatBeam(float L, bool sail) { return L * (sail ? 0.32f : 0.36f); }

        /// <summary>The deck's outline (convex, clockwise from the bow; x to starboard, y forward).</summary>
        static Vector2[] SmallBoatDeck(float L, float B)
        {
            return new[]
            {
                new Vector2(0f, 0.5f * L), new Vector2(0.32f * B, 0.33f * L), new Vector2(0.5f * B, 0.08f * L), new Vector2(0.5f * B, -0.22f * L),
                new Vector2(0.42f * B, -0.5f * L), new Vector2(-0.42f * B, -0.5f * L), new Vector2(-0.5f * B, -0.22f * L), new Vector2(-0.5f * B, 0.08f * L),
                new Vector2(-0.32f * B, 0.33f * L),
            };
        }

        /// <summary>An upright prism over a convex outline (clockwise seen from above), for a collider.</summary>
        static Mesh Prism(Vector2[] o, float y0, float y1)
        {
            int n = o.Length;
            var v = new Vector3[2 * n];
            var t = new List<int>();
            for (int i = 0; i < n; i++)
            {
                v[i] = new Vector3(o[i].x, y1, o[i].y);
                v[n + i] = new Vector3(o[i].x, y0, o[i].y);
                int j = (i + 1) % n;
                t.AddRange(new[] { i, n + i, j, j, n + i, n + j });
                if (i > 1) t.AddRange(new[] { 0, i - 1, i, n, n + i, n + i - 1 });
            }
            var m = new Mesh { name = "BoatCollider", vertices = v, triangles = t.ToArray() };
            m.RecalculateBounds();
            return m;
        }

        static readonly Color Gelcoat = new Color(0.9f, 0.89f, 0.85f);
        static readonly Color Teak = new Color(0.5f, 0.36f, 0.23f);
        static readonly Color Alloy = new Color(0.8f, 0.81f, 0.83f);
        static readonly Color Clear = new Color(0.09f, 0.11f, 0.14f);

        /// <summary>A small boat in the current frame, bow along +z, waterline at y 0, deck f = 0.07 L + 0.35 up amidships.
        /// salt: 0 at a pier, 1 in a marina, 2 on a mooring, where more often someone is aboard with the lights on.</summary>
        static void SmallBoat(MeshKit k, float L, bool sail, int seed, int salt, Color hull, Color cover, out float beam)
        {
            float B = SmallBoatBeam(L, sail), f = 0.07f * L + 0.35f;
            beam = B;
            var r = new SmallRng((uint)(seed * 13 + salt * 977) ^ 0x5EA5u);
            float lit = r.Next01() < (salt == 2 ? 0.5f : 0.22f) ? 0.8f : 0f;
            bool light = hull.r + hull.g + hull.b > 2.2f;
            Color trim = light ? cover : White, boot = light ? new Color(0.13f, 0.18f, 0.3f) : White;
            Surface keep = k.surface;
            k.surface = Surface.Gloss;
            if (sail) SailBoat(k, L, B, f, hull, trim, boot, cover, lit, ref r);
            else MotorBoat(k, L, B, f, hull, trim, boot, cover, lit, ref r);
            // fenders hang out on a boat that lies alongside
            if (salt != 2)
                for (int side = -1; side <= 1; side += 2)
                    for (int i = 0; i < 2; i++)
                    {
                        float z = (0.05f - 0.27f * i) * L, x = side * (MeshKit.HullHalfBeam(2f * z / L, B, sail ? 2f : 2.6f, sail ? 0.76f : 0.88f) + 0.09f);
                        k.Tube(new[] { new Vector3(x, 0.18f, z), new Vector3(x, 0.24f, z), new Vector3(x, 0.62f, z), new Vector3(x, 0.68f, z) }, 0.085f, 6, light ? Clear * 1.6f : White);
                    }
            k.surface = keep;
        }

        /// <summary>The height of a small boat's deck edge at z.</summary>
        static float SmallSheer(float z, float L, float f)
        {
            float t = 2f * z / L;
            return f * (t > 0f ? 1f + 0.22f * t * t : 1f + 0.05f * t * t);
        }

        /// <summary>A stainless rail: posts from the deck up to a bar h over it, along points on the deck.</summary>
        static void Rail(MeshKit k, Vector3[] foot, float h, float r)
        {
            var top = new Vector3[foot.Length];
            for (int i = 0; i < foot.Length; i++)
            {
                top[i] = foot[i] + Vector3.up * h;
                k.Tube(foot[i], top[i], r, 3, Alloy);
            }
            k.Tube(top, r, 4, Alloy);
        }

        static Vector3 DeckEdge(float side, float z, float L, float B, float f, float full, float transom, float inset)
        {
            return new Vector3(side * Mathf.Max(0f, MeshKit.HullHalfBeam(2f * z / L, B, full, transom) - inset), SmallSheer(z, L, f), z);
        }

        static void SailBoat(MeshKit k, float L, float B, float f, Color hull, Color trim, Color boot, Color cover, float lit, ref SmallRng r)
        {
            const float full = 2f, stern = 0.76f;
            k.Hull(L, B, t => SmallSheer(0.5f * L * t, L, f), 0.55f, full, stern, 0.3f, 0.07f * L, hull, trim, boot, Antifouling, Gelcoat, 15, 0.03f);
            // coachroof with a raked front, a sliding hatch and a sprayhood over the companionway
            float zc = -0.03f * L, lc = 0.36f * L, wc = 0.56f * B, hc = 0.48f, foot = f - 0.02f;
            k.Cabin(new Vector3(0f, foot, zc), new Vector3(wc, hc, lc), 0.3f * wc, 0.42f * hc * 2f, 0.08f, 0.07f, 0.07f, White, Gelcoat);
            int n = L > 8f ? 4 : 3;
            for (int side = -1; side <= 1; side += 2)
                for (int i = 0; i < n; i++)
                {
                    float z = zc - 0.3f * lc + 0.52f * lc * i / (n - 1);
                    k.Window(new Vector3(side * (0.5f * wc - 0.035f), foot + 0.26f, z), new Vector3(side, 0.15f, 0f), Vector3.up, 0.12f * lc, 0.13f, White, lit, 1, 1, 0f, 0.35f);
                }
            float zb = zc - 0.5f * lc;                          // the cabin's after end
            k.BoxB(new Vector3(0f, foot + hc, zb + 0.32f * lc), new Vector3(0.3f * wc, 0.045f, 0.4f * lc), Teak);
            Hood(k, new Vector3(0f, foot + hc - 0.1f, zb + 0.02f * lc), 0.86f * wc, 0.5f, 0.2f * lc, cover);
            // cockpit: sole, benches, coaming, tiller
            float z0 = -0.46f * L, z1 = zb - 0.02f, zm = 0.5f * (z0 + z1), lk = z1 - z0, wk = 0.5f * B;
            Cockpit(k, zm, lk, wk, f, 0.24f);
            k.Tube(new Vector3(0f, f + 0.32f, -0.47f * L), new Vector3(0.06f, f + 0.42f, -0.47f * L + 0.13f * L), 0.025f, 4, Teak);
            // rig: mast, spreaders, stays
            float mz = 0.1f * L, mh = 1.3f * L, mb = f + 0.45f, top = f + 0.5f + mh;
            k.Frustum(new Vector3(0f, mb, mz), 0.075f, 0.05f, top - mb, 6, Alloy);
            float ys = mb + 0.52f * mh, xs = 0.3f * B;
            Vector3 head = new Vector3(0f, mb + 0.9f * mh, mz);
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 chain = DeckEdge(side, mz - 0.03f * L, L, B, f, full, stern, 0.06f), tip = new Vector3(side * xs, ys + 0.05f, mz - 0.06f);
                k.Tube(new Vector3(0f, ys, mz), tip, 0.025f, 3, Alloy);
                k.Tube(new[] { chain, tip, head }, 0.012f, 3, Black);
                k.Tube(DeckEdge(side, mz - 0.08f * L, L, B, f, full, stern, 0.06f), new Vector3(0f, ys - 0.05f, mz), 0.012f, 3, Black);
            }
            Vector3 stem = new Vector3(0f, SmallSheer(0.48f * L, L, f), 0.48f * L);
            k.Tube(new Vector3(0f, top, mz), new Vector3(0f, f + 0.1f, -0.49f * L), 0.012f, 3, Black);
            // forestay with the jib rolled up on it
            Vector3 up = head - stem;
            k.Tube(new[] { stem, stem + 0.05f * up, stem + 0.1f * up, stem + 0.5f * up, stem + 0.93f * up, head }, 0.02f, 3, Black);
            var furl = new Vector3[3][];
            float[] at = { 0.06f, 0.3f, 0.9f }, fr = { 0.075f, 0.085f, 0.03f };
            for (int i = 0; i < 3; i++) furl[i] = Ellipse(stem + at[i] * up, fr[i], fr[i], 6, Vector3.right, Vector3.Cross(up.normalized, Vector3.right));
            k.surface = Surface.Plain;
            k.Loft(furl, new[] { r.Next01() < 0.6f ? White : cover }, true);
            // boom and the mainsail stowed on it under its cover
            float yb = f + 1.3f, za = -0.36f * L;
            k.Tube(new Vector3(0f, yb, mz), new Vector3(0f, yb, za), 0.05f, 6, Alloy);
            float lb = mz - za;
            float[] s = { -0.03f, 0.04f, 0.3f, 0.7f, 0.93f, 0.97f }, hh = { 0.3f, 0.36f, 0.25f, 0.18f, 0.1f, 0.03f };
            var sail = new Vector3[s.Length][];
            for (int i = 0; i < s.Length; i++)
                sail[i] = Ellipse(new Vector3(0f, yb + 0.02f + 0.72f * hh[i], mz - s[i] * lb), 0.09f + 0.2f * hh[i], hh[i], 8, Vector3.right, Vector3.up);
            k.Loft(sail, new[] { cover }, true, true, true);
            k.surface = Surface.Gloss;
            // rails
            const float rr = 0.016f, hr = 0.55f;
            float zp = 0.36f * L;
            Rail(k, new[] { DeckEdge(-1, zp, L, B, f, full, stern, 0.05f), new Vector3(0f, stem.y, stem.z - 0.02f), DeckEdge(1, zp, L, B, f, full, stern, 0.05f) }, hr, rr);
            Rail(k, new[] { DeckEdge(-1, -0.36f * L, L, B, f, full, stern, 0.05f), DeckEdge(-1, -0.485f * L, L, B, f, full, stern, 0.05f), DeckEdge(1, -0.485f * L, L, B, f, full, stern, 0.05f), DeckEdge(1, -0.36f * L, L, B, f, full, stern, 0.05f) }, hr, rr);
            for (int side = -1; side <= 1; side += 2)       // guard wires on stanchions
            {
                Vector3 a = DeckEdge(side, zp, L, B, f, full, stern, 0.05f), b = DeckEdge(side, 0.08f * L, L, B, f, full, stern, 0.05f), c = DeckEdge(side, -0.16f * L, L, B, f, full, stern, 0.05f), d = DeckEdge(side, -0.36f * L, L, B, f, full, stern, 0.05f);
                Vector3 h = Vector3.up * hr;
                k.Tube(b, b + h, rr, 3, Alloy);
                k.Tube(c, c + h, rr, 3, Alloy);
                k.Tube(new[] { a + h, b + h, c + h, d + h }, 0.008f, 3, Alloy);
            }
            if (r.Next01() < 0.5f)      // a small outboard on the transom
                Outboard(k, new Vector3(0.22f * B, f, -0.5f * L - 0.1f), 0.7f);
            else                        // or a boarding ladder folded up
                for (int side = -1; side <= 1; side += 2) k.Tube(new Vector3(0.2f * B + side * 0.13f, 0.25f, -0.5f * L - 0.05f), new Vector3(0.2f * B + side * 0.13f, f + 0.15f, -0.5f * L - 0.05f), 0.015f, 3, Alloy);
            // rudder stock and blade
            k.Box(new Vector3(0f, 0.5f * f - 0.15f, -0.5f * L - 0.06f), new Vector3(0.05f, f + 0.8f, 0.16f), White);
        }

        static void MotorBoat(MeshKit k, float L, float B, float f, Color hull, Color trim, Color boot, Color cover, float lit, ref SmallRng r)
        {
            const float full = 2.6f, stern = 0.88f;
            k.Hull(L, B, t => SmallSheer(0.5f * L * t, L, f), 0.45f, full, stern, 0.42f, 0.09f * L, hull, trim, boot, Antifouling, Gelcoat, 15, 0.035f);
            // low trunk cabin on the foredeck with a hatch
            float zt = 0.17f * L, foot = f - 0.02f;
            k.Cabin(new Vector3(0f, foot, zt), new Vector3(0.54f * B, 0.34f, 0.3f * L), 0.2f * B, 0.12f * L, 0f, 0.1f, 0.06f, White, Gelcoat);
            k.Box(new Vector3(0f, foot + 0.35f, zt - 0.03f * L), new Vector3(0.5f, 0.04f, 0.5f), Clear);
            for (int side = -1; side <= 1; side += 2)
                k.Window(new Vector3(side * (0.27f * B - 0.05f), foot + 0.18f, zt - 0.045f * L), new Vector3(side, 0.28f, 0f), Vector3.up, 0.11f * L, 0.12f, White, lit, 1, 1, 0f, 0.3f);
            // wheelhouse: raked screen, side windows, an overhanging hardtop
            float zc = -0.12f * L, lc = 0.34f * L, wc = 0.7f * B, hc = 1.12f, rake = 0.42f, tum = 0.09f, hx = 0.5f * wc, zf = zc + 0.5f * lc, zb = zc - 0.5f * lc;
            k.Cabin(new Vector3(0f, foot, zc), new Vector3(wc, hc, lc), 0.16f * wc, rake, 0.06f, tum, 0.04f, White, White);
            float yw = 0.72f;
            Vector3 fn = new Vector3(0f, rake, hc);             // the screen's face leans back
            for (int i = -1; i <= 1; i += 2)
                k.Window(new Vector3(i * 0.18f * wc, foot + yw, zf - rake * yw / hc), fn, Vector3.up, 0.32f * wc, 0.42f, White, lit, 1, 1, 0f, 0.35f);
            for (int side = -1; side <= 1; side += 2)
                for (int i = 0; i < 2; i++)
                    k.Window(new Vector3(side * (hx - tum * yw / hc), foot + yw, zc - 0.21f * lc + i * 0.36f * lc), new Vector3(side, tum / hc, 0f), Vector3.up, 0.31f * lc, 0.36f, White, lit, 1, 1, 0f, 0.4f);
            k.Window(new Vector3(0.17f * wc, foot + 0.55f, zb + 0.03f), Vector3.back, Vector3.up, 0.3f * wc, 0.85f, White, lit, 1, 1, 0f, 0.4f);
            k.Cabin(new Vector3(0f, foot + hc, zc - 0.06f * L), new Vector3(wc + 0.02f, 0.09f, lc * 1.02f), 0.2f * wc, 0.1f, 0f, 0f, 0.03f, White, r.Next01() < 0.5f ? cover : White);
            for (int side = -1; side <= 1; side += 2)
                k.Tube(new Vector3(side * (hx - 0.1f), f, zb - 0.055f * L), new Vector3(side * (hx - 0.1f), foot + hc, zb - 0.055f * L), 0.02f, 4, Alloy);
            // radar mast; the anchor light stands on it
            k.Frustum(new Vector3(0f, foot + hc + 0.07f, -0.2f * L), 0.035f, 0.02f, f + 2.55f - (foot + hc + 0.07f), 5, White);
            k.Frustum(new Vector3(0f, f + 1.72f, -0.2f * L), 0.2f, 0.17f, 0.13f, 8, White, true, true);
            // cockpit aft, swim platform, outboard on the smaller ones
            float z0 = -0.475f * L, z1 = zb - 0.02f;
            Cockpit(k, 0.5f * (z0 + z1), z1 - z0, 0.68f * B, f, 0.3f);
            if (L < 8f) Outboard(k, new Vector3(0f, f, -0.5f * L - 0.14f), 1.15f);
            else
            {
                k.BoxB(new Vector3(0f, 0.2f, -0.5f * L - 0.3f), new Vector3(0.76f * B, 0.08f, 0.62f), Teak);
                for (int side = -1; side <= 1; side += 2) k.Tube(new Vector3(side * 0.12f + 0.25f * B, 0.28f, -0.5f * L - 0.5f), new Vector3(side * 0.12f + 0.25f * B, 0.95f, -0.5f * L - 0.45f), 0.018f, 3, Alloy);
            }
            // bow rail
            float ze = 0.02f * L;
            Rail(k, new[]
            {
                DeckEdge(-1, ze, L, B, f, full, stern, 0.07f), DeckEdge(-1, 0.25f * L, L, B, f, full, stern, 0.07f), DeckEdge(-1, 0.41f * L, L, B, f, full, stern, 0.07f),
                new Vector3(0f, SmallSheer(0.48f * L, L, f), 0.485f * L),
                DeckEdge(1, 0.41f * L, L, B, f, full, stern, 0.07f), DeckEdge(1, 0.25f * L, L, B, f, full, stern, 0.07f), DeckEdge(1, ze, L, B, f, full, stern, 0.07f),
            }, 0.5f, 0.018f);
        }

        /// <summary>What shows of a cockpit from outside: a sunk, shaded sole between benches inside a coaming.</summary>
        static void Cockpit(MeshKit k, float z, float len, float w, float f, float h)
        {
            float y = f + 0.05f;
            k.surface = Surface.Planks;
            k.FaceTo(new Vector3(0f, y, z), new Vector3(0.22f * w, 0f, 0f), new Vector3(0f, 0f, 0.47f * len), Vector3.up, Teak * 0.55f);
            k.surface = Surface.Gloss;
            for (int side = -1; side <= 1; side += 2)
            {
                k.BoxB(new Vector3(side * 0.34f * w, y - 0.03f, z), new Vector3(0.24f * w, 0.4f * h, 0.94f * len), Teak * 1.1f);
                k.Tube(new[] { new Vector3(side * 0.42f * w, f, z + 0.5f * len), new Vector3(side * 0.5f * w, f + 0.5f * h, z + 0.44f * len), new Vector3(side * 0.5f * w, f + 0.45f * h, z - 0.4f * len), new Vector3(side * 0.42f * w, f + 0.1f * h, z - 0.5f * len) }, 0.4f * h, 6, Gelcoat);
            }
        }

        static void Outboard(MeshKit k, Vector3 p, float s)
        {
            k.Cabin(p + new Vector3(0f, 0.1f * s, -0.05f), new Vector3(0.36f, 0.42f, 0.5f) * s, 0.12f * s, 0.05f * s, 0.12f * s, 0.03f * s, 0.06f * s, Black * 1.5f, Black * 1.5f);
            k.Box(p + new Vector3(0f, -0.35f * s, -0.02f), new Vector3(0.13f, 0.95f, 0.2f) * s, Black * 1.5f);
        }

        /// <summary>A folding canvas hood, open aft: half an ellipse of cloth from side to side, sloping to the front.</summary>
        static void Hood(MeshKit k, Vector3 p, float w, float h, float len, Color c)
        {
            k.surface = Surface.Plain;
            var rings = new Vector3[3][];
            float[] z = { 0f, 0.55f, 1f }, y = { 1f, 0.9f, 0.05f };
            for (int i = 0; i < 3; i++)
            {
                rings[i] = new Vector3[8];
                for (int j = 0; j < 8; j++)
                {
                    float a = Mathf.PI * j / 7f;
                    rings[i][j] = p + new Vector3(0.5f * w * Mathf.Cos(a), h * y[i] * Mathf.Pow(Mathf.Max(0f, Mathf.Sin(a)), 0.6f), z[i] * len);
                }
            }
            k.Loft(rings, new[] { c }, false);
            k.Fan(rings[0], Vector3.back, c * 0.35f);         // the dark inside
            k.surface = Surface.Gloss;
        }

        static Vector3[] Ellipse(Vector3 c, float rx, float ry, int n, Vector3 x, Vector3 y)
        {
            var o = new Vector3[n];
            for (int i = 0; i < n; i++)
            {
                float a = 2f * Mathf.PI * i / n;
                o[i] = c + rx * Mathf.Cos(a) * x + ry * Mathf.Sin(a) * y;
            }
            return o;
        }

        /// <summary>A small boat lying still: a white all-round light at the masthead when moored off (KVR rule 30; not
        /// asked of boats under 7 m). The cabin windows light up on their own (MeshKit.Window).</summary>
        static void SmallBoatLamps(LampKit l, float L, bool sail, bool anchored, bool cabin)
        {
            float f = 0.07f * L + 0.35f;
            if (anchored && L >= 7f)
                l.Lamp(sail ? new Vector3(0f, f + 0.6f + 1.3f * L, 0.1f * L) : new Vector3(0f, f + 2.62f, -0.2f * L), Lamps.White, 0.6f, LightRhythm.Fixed);
        }

        static readonly Color[] BoxColours =
        {
            new Color(0.55f, 0.17f, 0.12f), new Color(0.12f, 0.26f, 0.48f), new Color(0.44f, 0.2f, 0.13f), new Color(0.72f, 0.72f, 0.7f),
            new Color(0.78f, 0.36f, 0.1f), new Color(0.15f, 0.38f, 0.28f), new Color(0.3f, 0.47f, 0.6f), new Color(0.4f, 0.41f, 0.42f),
            new Color(0.55f, 0.17f, 0.12f), new Color(0.12f, 0.26f, 0.48f), new Color(0.72f, 0.58f, 0.16f), new Color(0.1f, 0.45f, 0.45f),
        };
        static readonly Color DeckRed = new Color(0.4f, 0.17f, 0.13f);
        static readonly Color CraneYellow = new Color(0.82f, 0.64f, 0.14f);
        static readonly Color Orange = new Color(0.95f, 0.38f, 0.06f);

        /// <summary>Half the ship's width at the deck, m, at z.</summary>
        static float ShipHalfBeam(float z, float L, float B)
        {
            float t = 2f * z / L;
            if (t > 0.5f) return 0.5f * B * Mathf.Max(0.02f, 1f - Mathf.Pow((t - 0.5f) / 0.5f, 2.3f));
            if (t < -0.7f) return 0.5f * B * (1f - 0.16f * Mathf.Pow((-0.7f - t) / 0.3f, 1.6f));
            return 0.5f * B;
        }

        /// <summary>The height of the deck edge: level, with a raised forecastle.</summary>
        static float ShipDeck(float z, float L, float F)
        {
            return F + 2.3f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.39f, 0.405f, z / L)) + 0.8f * Mathf.InverseLerp(0.405f, 0.5f, z / L);
        }

        static void ShipHull(MeshKit k, float L, float B, float F, Color paint, Color deckCol)
        {
            const float draft = 4f, load = 1.5f;
            float[] at =
            {
                -0.5f, -0.485f, -0.45f, -0.4f, -0.35f, -0.25f, -0.1f, 0.05f, 0.2f, 0.27f, 0.32f, 0.36f, 0.389f, 0.4f, 0.406f, 0.42f, 0.44f, 0.455f, 0.47f, 0.482f, 0.492f, 0.5f,
            };
            const int H = 8;
            var rings = new Vector3[at.Length][];
            var es = new Vector3[at.Length];
            var ep = new Vector3[at.Length];
            for (int i = 0; i < at.Length; i++)
            {
                float z = at[i] * L, top = ShipDeck(z, L, F), hb = ShipHalfBeam(z, L, B);
                float[] ys = { top, top - 0.5f, 0.55f * top + 0.45f * load, load + 0.35f, load, -0.2f * draft, -0.7f * draft, -draft };
                float fore = Mathf.InverseLerp(0.24f, 0.5f, at[i]), aft = Mathf.InverseLerp(-0.36f, -0.5f, at[i]);
                rings[i] = new Vector3[2 * H];
                for (int h = 0; h < H; h++)
                {
                    float down = Mathf.Clamp01((top - ys[h]) / (top - load));       // 0 at the deck, 1 at the load line and below
                    float w = hb * (1f - 0.62f * Mathf.Pow(fore, 1.3f) * Mathf.Pow(down, 0.8f)) * (1f - 0.16f * aft * down);
                    if (h == 6) w *= 0.94f; else if (h == 7) w *= 0.72f;
                    float y = ys[h];
                    if (h >= 5) y = Mathf.Lerp(y, h == 5 ? load - 0.2f : load - 0.1f - 0.3f * (7 - h), aft * aft * 0.9f);   // the counter
                    float zz = z - 0.055f * L * Mathf.Pow(down, 1.2f) * fore * fore + (h > 3 ? 0.01f * L * aft : 0f);
                    rings[i][h] = new Vector3(w, y, zz);
                    rings[i][2 * H - 1 - h] = new Vector3(-w, y, zz);
                }
                es[i] = rings[i][0];
                ep[i] = rings[i][2 * H - 1];
            }
            // the skin, waterline by waterline from the port quarter round the stem and the transom, a loft per colour
            int[] from = { 0, 1, 3, 4 }, to = { 1, 3, 4, 7 };
            Color[] coat = { paint * 1.12f, paint, White * 0.95f, Antifouling };
            for (int c = 0; c < 4; c++)
            {
                var lines = new Vector3[to[c] - from[c] + 1][];
                for (int h = from[c]; h <= to[c]; h++)
                {
                    var o = lines[h - from[c]] = new Vector3[2 * at.Length];
                    for (int i = 0; i < at.Length; i++) { o[i] = rings[i][2 * H - 1 - h]; o[2 * at.Length - 1 - i] = rings[i][h]; }
                }
                k.Loft(lines, new[] { coat[c] }, true);
            }
            float keep = k.jitter;
            k.jitter = 0f;
            for (int i = 0; i < at.Length - 1; i++) k.Quad(ep[i], ep[i + 1], es[i + 1], es[i], deckCol);
            k.jitter = keep;
            // a bulwark round the forecastle, seen from both sides
            for (int i = 13; i < at.Length - 1; i++)
                for (int s = 0; s < 2; s++)
                {
                    Vector3 a = s == 0 ? es[i] : ep[i], b = s == 0 ? es[i + 1] : ep[i + 1], u = Vector3.up * 1.1f;
                    Vector3 lean = new Vector3(s == 0 ? 0.12f : -0.12f, 0f, 0.1f);
                    k.Quad(a, a + u + lean, b + u + lean, b, paint * 1.12f);
                    k.Quad(b, b + u + lean, a + u + lean, a, White * 0.8f);
                }
            // the bulb breaks the surface
            var bulb = new Vector3[6][];
            float[] bz = { 0.4f, 0.425f, 0.445f, 0.46f, 0.468f, 0.472f }, br = { 0.6f, 1f, 1f, 0.82f, 0.5f, 0.08f };
            for (int i = 0; i < 6; i++) bulb[i] = Ellipse(new Vector3(0f, -0.9f, bz[i] * L), br[i] * 0.075f * B, br[i] * 1.5f, 10, Vector3.right, Vector3.up);
            k.Loft(bulb, new[] { Antifouling }, true);
            // rails, posts every 4 m or so, two bars
            for (int s = 0; s < 2; s++)
            {
                Vector3[] e = s == 0 ? es : ep;
                var r0 = new Vector3[14];
                var r1 = new Vector3[14];
                for (int i = 0; i < 14; i++)
                {
                    Vector3 q = new Vector3(e[i].x * 0.985f, e[i].y, e[i].z);
                    r0[i] = q + Vector3.up * 1.1f;
                    r1[i] = q + Vector3.up * 0.6f;
                }
                k.Tube(r0, 0.045f, 3, White);
                k.Tube(r1, 0.03f, 3, White);
                for (float z = -0.495f * L; z < 0.385f * L; z += 4f)
                    k.Tube(new Vector3((s == 0 ? 0.985f : -0.985f) * ShipHalfBeam(z, L, B), F, z), new Vector3((s == 0 ? 0.985f : -0.985f) * ShipHalfBeam(z, L, B), F + 1.1f, z), 0.04f, 3, White);
            }
            // anchors in their pockets, draught marks at bow, middle and stern
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 p = HullSide(rings, 17, s, 2, H);
                k.Ball(p, 0.75f, Black);
                k.Box(p + new Vector3(s * 0.55f, -0.9f, 0f), new Vector3(0.3f, 2f, 0.35f), Black);
                k.Box(p + new Vector3(s * 0.5f, -1.8f, 0f), new Vector3(0.35f, 0.4f, 1.7f), Black);
                foreach (float z in new[] { 0f, -0.3f * L })
                    for (float y = load + 0.7f; y < load + 3.2f; y += 0.6f) k.Box(new Vector3(s * (0.5f * B - 0.01f), y, z), new Vector3(0.08f, 0.22f, 0.35f), White);
            }
        }

        static Vector3 HullSide(Vector3[][] rings, int i, int s, int h, int H) { return rings[i][s > 0 ? h : 2 * H - 1 - h]; }

        /// <summary>Part 0: the hull (length, width, height freeboard, heading the bow). Variants: 0 container ship, 1 bulk
        /// carrier with cranes, 2 tanker.</summary>
        static void Ship(LandmarkSpec s, MeshKit k)
        {
            LandmarkPart p = s.parts[0];
            float L = p.length, B = p.width, F = p.height;
            k.Frame(Vector3.zero, p.heading);
            ShipHull(k, L, B, F, s.main, s.variant == 0 ? DeckRed * 0.9f : DeckRed);
            float zs = -0.38f * L, hs = s.variant == 2 ? 14f : 16f;
            Accommodation(k, L, B, F, zs, hs, s.accent);
            float z0 = zs + 0.07f * L, z1 = 0.375f * L;
            if (s.variant == 0) Containers(k, L, B, F, z0, z1);
            else if (s.variant == 1) BulkHolds(k, B, F, z0, z1, s.accent);
            else TankerDeck(k, B, F, z0, z1);
            // foremast (the anchor light on top), winches on the forecastle
            float yf = ShipDeck(0.43f * L, L, F);
            k.Frustum(new Vector3(0f, yf, 0.43f * L), 0.3f, 0.16f, F + 12f - yf, 8, White);
            k.Box(new Vector3(0f, F + 9.5f, 0.43f * L), new Vector3(2.6f, 0.12f, 0.12f), White);
            k.Tube(new Vector3(0f, F + 9f, 0.43f * L), new Vector3(0f, yf, 0.43f * L - 5f), 0.1f, 4, White);
            for (int i = -1; i <= 1; i += 2) Winch(k, new Vector3(i * 0.17f * B, yf, 0.415f * L));
            for (int i = -1; i <= 1; i += 2) Winch(k, new Vector3(i * 0.25f * B, F, -0.475f * L));
            k.Frustum(new Vector3(0f, F, -0.49f * L), 0.12f, 0.08f, SternStaff, 5, White);   // carries the after anchor light
        }

        static void Winch(MeshKit k, Vector3 p)
        {
            k.BoxB(p, new Vector3(2.2f, 0.4f, 1.6f), Galv * 0.7f);
            k.Tube(p + new Vector3(-0.9f, 0.9f, 0f), p + new Vector3(0.9f, 0.9f, 0f), 0.55f, 8, new Color(0.3f, 0.42f, 0.34f));
        }

        /// <summary>A white railing round a rectangle: hx, hz half its size.</summary>
        static void DeckRail(MeshKit k, Vector3 c, float hx, float hz)
        {
            var o = new[] { new Vector3(-hx, 0f, hz), new Vector3(hx, 0f, hz), new Vector3(hx, 0f, -hz), new Vector3(-hx, 0f, -hz) };
            for (int i = 0; i < 4; i++)
            {
                Vector3 a = c + o[i], b = c + o[(i + 1) % 4];
                k.Tube(a + Vector3.up * 1.05f, b + Vector3.up * 1.05f, 0.04f, 3, White);
                k.Tube(a + Vector3.up * 0.55f, b + Vector3.up * 0.55f, 0.03f, 3, White);
                int n = Mathf.Max(1, Mathf.RoundToInt((b - a).magnitude / 3f));
                for (int j = 0; j < n; j++) k.Tube(Vector3.Lerp(a, b, j / (float)n), Vector3.Lerp(a, b, j / (float)n) + Vector3.up * 1.05f, 0.035f, 3, White);
            }
        }

        /// <summary>The house aft: five decks with windows all round, the bridge with open wings, mast, funnel and boats.</summary>
        static void Accommodation(MeshKit k, float L, float B, float F, float zs, float hs, Color accent)
        {
            const int decks = 5;
            float D = 0.08f * L, W = 0.78f * B, dh = hs / decks;
            Color wall = White;
            k.surface = Surface.Gloss;
            for (int d = 0; d < decks; d++)
            {
                float y = F + d * dh, w = d == 0 ? 0.86f * B : W, dep = d == 0 ? D : D - 0.6f;
                k.BoxB(new Vector3(0f, y, zs), new Vector3(w, dh, dep), wall);
                if (d > 0)          // the deck stands out as a walkway behind and at the sides
                {
                    k.Box(new Vector3(0f, y, zs - 0.4f), new Vector3(0.86f * B, 0.18f, D + 0.8f), wall * 0.92f);
                    DeckRail(k, new Vector3(0f, y + 0.09f, zs - 0.4f), 0.43f * B - 0.08f, 0.5f * D + 0.32f);
                }
                float yw = y + 0.56f * dh;
                int n = Mathf.Max(4, Mathf.FloorToInt(w / 2.3f)), m = Mathf.Max(2, Mathf.FloorToInt(dep / 2.6f));
                for (int i = 0; i < n; i++)
                {
                    float x = w * ((i + 0.5f) / n - 0.5f);
                    k.Window(new Vector3(x, yw, zs + 0.5f * dep), Vector3.forward, Vector3.up, 0.95f, 0.95f, wall * 0.8f, 0.45f, 1, 1, 0.08f, 1f);
                    if (d < 4 && Mathf.Abs(x) < 0.13f * B) continue;                                    // the funnel casing
                    if (i == n - 1) k.Box(new Vector3(x, y + 1.1f, zs - 0.5f * dep - 0.02f), new Vector3(0.9f, 2f, 0.08f), wall * 0.72f);
                    else k.Window(new Vector3(x, yw, zs - 0.5f * dep), Vector3.back, Vector3.up, 0.8f, 0.8f, wall * 0.8f, 0.4f, 1, 1, 0.08f, 1f);
                }
                for (int side = -1; side <= 1; side += 2)
                    for (int i = 0; i < m; i++)
                        k.Window(new Vector3(side * 0.5f * w, yw, zs + dep * ((i + 0.5f) / m - 0.5f)), new Vector3(side, 0f, 0f), Vector3.up, 0.85f, 0.85f, wall * 0.8f, 0.45f, 1, 1, 0.08f, 1f);
            }
            // bridge: a slab from side to side, the wheelhouse with leaning windows, solid fronts on the wings
            float yb = F + hs, wb = 0.64f * B, db = 0.062f * L, hb = 2.7f;
            k.Box(new Vector3(0f, yb + 0.1f, zs), new Vector3(B, 0.24f, 0.066f * L), wall);
            k.Cabin(new Vector3(0f, yb + 0.2f, zs), new Vector3(wb, hb, db), 0.5f, -0.35f, 0f, 0f, 0.1f, wall, wall * 0.85f);
            for (int side = -1; side <= 1; side += 2)
            {
                float x0 = 0.5f * wb, x1 = 0.5f * B, xm = side * 0.5f * (x0 + x1);
                k.Box(new Vector3(xm, yb + 0.75f, zs + 0.032f * L), new Vector3(x1 - x0, 1.1f, 0.1f), wall);
                k.Box(new Vector3(side * x1, yb + 0.75f, zs), new Vector3(0.1f, 1.1f, 0.064f * L), wall);
                k.Tube(new Vector3(side * x0, yb + 1.3f, zs - 0.032f * L), new Vector3(side * x1, yb + 1.3f, zs - 0.032f * L), 0.04f, 3, wall);
                k.Tube(new Vector3(side * (x1 - 0.3f), yb, zs), new Vector3(side * 0.43f * B, yb - 2.2f, zs), 0.12f, 5, wall);     // strut under the wing
                int m = Mathf.Max(2, Mathf.FloorToInt(db / 1.9f));
                for (int i = 0; i < m; i++)
                    k.Window(new Vector3(side * x0, yb + 1.85f, zs + db * 0.92f * ((i + 0.5f) / m - 0.5f)), new Vector3(side, 0f, 0f), Vector3.up, 0.92f * db / m - 0.2f, 1.05f, wall, 0f, 1, 1, 0f, 0f);
            }
            int nb = Mathf.Max(5, Mathf.RoundToInt(wb / 1.6f));
            for (int i = 0; i < nb; i++)
            {
                float x = 0.94f * wb * ((i + 0.5f) / nb - 0.5f), wi = 0.94f * wb / nb - 0.16f;
                k.Window(new Vector3(x, yb + 1.85f, zs + 0.5f * db + 0.35f * 1.65f / hb), new Vector3(0f, -0.35f, hb), Vector3.up, wi, 1.05f, wall, 0f, 1, 1, 0f, 0f);
                if (Mathf.Abs(x) > 0.13f * B) k.Window(new Vector3(x, yb + 1.85f, zs - 0.5f * db), Vector3.back, Vector3.up, wi, 0.9f, wall, 0f, 1, 1, 0f, 0f);
            }
            // radar mast on the wheelhouse
            float yt = yb + 0.2f + hb;
            DeckRail(k, new Vector3(0f, yt, zs), 0.5f * wb - 0.2f, 0.5f * db - 0.2f);
            k.Frustum(new Vector3(0f, yt, zs), 0.4f, 0.18f, 5.2f, 8, wall);
            k.Box(new Vector3(0f, yt + 2.6f, zs + 0.5f), new Vector3(1.6f, 0.12f, 1.6f), wall);
            k.Box(new Vector3(0f, yt + 3f, zs + 0.7f), new Vector3(3f, 0.22f, 0.3f), wall, Quaternion.Euler(0f, 35f, 0f));
            k.Box(new Vector3(0f, yt + 4.3f, zs), new Vector3(4f, 0.12f, 0.12f), wall);
            k.Box(new Vector3(0f, yt + 4.75f, zs + 0.2f), new Vector3(2f, 0.18f, 0.25f), wall, Quaternion.Euler(0f, -50f, 0f));
            k.Frustum(new Vector3(0.3f * wb, yt, zs - 0.2f * db), 0.3f, 0.3f, 0.6f, 8, wall);
            k.Ball(new Vector3(0.3f * wb, yt + 1.2f, zs - 0.2f * db), 0.85f, wall);
            for (int side = -1; side <= 1; side += 2) k.Tube(new Vector3(side * 0.42f * wb, yt, zs), new Vector3(side * 0.42f * wb, yt + 5f, zs), 0.03f, 3, wall);

            // engine casing and a rounded funnel in the owner's colour behind it, topping the house by 6 m
            float zf = zs - 0.067f * L, rx = 0.1f * B, rz = 0.024f * L, y0 = F + 0.42f * hs, y1 = yb + 6f;
            k.BoxB(new Vector3(0f, F, zf - 0.003f * L), new Vector3(0.36f * B, y0 - F, 0.056f * L), wall);
            DeckRail(k, new Vector3(0f, y0, zf - 0.003f * L), 0.18f * B - 0.1f, 0.028f * L - 0.1f);
            float[] fy = { y0, Mathf.Lerp(y0, y1, 0.62f), Mathf.Lerp(y0, y1, 0.82f), y1 - 1.3f, y1 };
            var fun = new Vector3[5][];
            for (int i = 0; i < 5; i++)
            {
                float a = i / 4f;
                fun[i] = Ellipse(new Vector3(0f, fy[i], zf - 0.004f * L * a), rx * (1f - 0.12f * a), rz * (1f - 0.12f * a), 16, Vector3.right, Vector3.forward);
            }
            for (int i = 0; i < 4; i++) k.Loft(new[] { fun[i], fun[i + 1] }, new[] { i == 1 ? White : i == 3 ? Black : accent }, true);
            k.Fan(fun[4], Vector3.up, Black);
            for (int i = -1; i <= 1; i++) k.Frustum(new Vector3(i * 0.4f * rx, y1 - 0.3f, zf - 0.004f * L), 0.28f, 0.28f, 1.5f, 8, Black * 1.6f);

            // a covered lifeboat in davits on either side
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * (0.43f * B + 1.35f), y = F + dh + 1.7f, len = Mathf.Min(7f, 0.8f * D);
                float[] bz = { -0.5f, -0.44f, -0.25f, 0.2f, 0.42f, 0.5f }, bw = { 0.4f, 0.8f, 1f, 1f, 0.7f, 0.12f };
                var boat = new Vector3[6][];
                for (int i = 0; i < 6; i++) boat[i] = Ellipse(new Vector3(x, y + (i == 5 ? 0.3f : 0f), zs + bz[i] * len), 1.15f * bw[i], 1.25f * bw[i], 10, Vector3.right, Vector3.up);
                k.Loft(boat, new[] { Orange }, true, true, true);
                k.Box(new Vector3(x, y + 0.02f, zs), new Vector3(2.4f, 0.14f, 0.8f * len), White);
                k.Box(new Vector3(x, y + 1.25f, zs - 0.22f * len), new Vector3(1.1f, 0.6f, 1.2f), Orange);
                for (int e = -1; e <= 1; e += 2)
                    k.Tube(new[] { new Vector3(side * 0.42f * B, F + dh, zs + e * 0.36f * len), new Vector3(side * 0.44f * B, y + 1.8f, zs + e * 0.36f * len), new Vector3(x, y + 2.1f, zs + e * 0.36f * len), new Vector3(x, y + 1.1f, zs + e * 0.36f * len) }, 0.13f, 4, White);
            }
            k.surface = Surface.Plain;
        }

        /// <summary>Hatches with 40 ft bays on them, stacks of like height, some as two 20 ft boxes, lashing bridges between.</summary>
        static void Containers(MeshKit k, float L, float B, float F, float z0, float z1)
        {
            const float w = 2.5f, h = 2.6f, bay = 14f, box = 12.1f;
            int bays = Mathf.Max(1, Mathf.FloorToInt((z1 - z0) / bay)), rows = Mathf.Max(4, Mathf.FloorToInt((B - 1.6f) / w));
            float start = z0 + 0.5f * (z1 - z0 - bays * bay), y0 = F + 1.5f;
            for (int b = 0; b < bays; b++)
            {
                float zc = start + bay * (b + 0.5f), fit = Mathf.Min(ShipHalfBeam(zc + 0.5f * box, L, B), 0.5f * B) - 0.3f;
                int use = rows;
                while (use > 2 && 0.5f * use * w > fit) use -= 1;
                k.surface = Surface.Plain;
                k.BoxB(new Vector3(0f, F, zc), new Vector3(Mathf.Min(0.84f * B, use * w), 1.25f, box + 0.3f), Galv * 0.55f);          // coaming
                k.BoxB(new Vector3(0f, F + 1.25f, zc), new Vector3(use * w, 0.22f, box + 0.5f), DeckRed * 1.15f);
                float fore = Mathf.Clamp01((b + 0.5f) / bays);
                float mean = k.Rand(2.9f, 4.6f) - (fore > 0.75f ? 1f : 0f);          // the bridge must see over the bow
                Color main = BoxColours[(int)k.Rand(0f, BoxColours.Length - 0.01f)];
                int last = Mathf.RoundToInt(mean);
                for (int r = 0; r < use; r++)
                {
                    int want = Mathf.RoundToInt(mean + k.Rand(-0.8f, 0.8f));
                    int tiers = last = Mathf.Clamp(want, Mathf.Max(1, last - 1), Mathf.Min(5, last + 1));
                    float x = w * (r - 0.5f * (use - 1));
                    k.surface = Surface.Corrugated;
                    for (int t = 0; t < tiers; t++)
                    {
                        float y = y0 + t * h;
                        Color c = k.Rand(0f, 1f) < 0.35f ? main : BoxColours[(int)k.Rand(0f, BoxColours.Length - 0.01f)];
                        if (k.Rand(0f, 1f) < 0.25f)
                        {
                            k.BoxB(new Vector3(x, y, zc - 0.25f * box - 0.02f), new Vector3(2.44f, h - 0.06f, 0.5f * box - 0.06f), c);
                            k.BoxB(new Vector3(x, y, zc + 0.25f * box + 0.02f), new Vector3(2.44f, h - 0.06f, 0.5f * box - 0.06f), BoxColours[(int)k.Rand(0f, BoxColours.Length - 0.01f)]);
                        }
                        else k.BoxB(new Vector3(x, y, zc), new Vector3(2.44f, h - 0.06f, box), c);
                    }
                }
                // the lashing bridge aft of the bay
                k.surface = Surface.Plain;
                float zl = zc - 0.5f * bay, hl = 1.5f + 2f * h, hx = 0.5f * use * w;
                for (int r = 0; r <= use; r++) k.Box(new Vector3(-hx + r * w, F + 0.5f * hl, zl), new Vector3(0.16f, hl, 0.5f), Galv * 0.8f);
                for (int i = 1; i <= 2; i++) k.Box(new Vector3(0f, F + 1.5f + i * h, zl), new Vector3(2f * hx, 0.16f, 0.8f), Galv * 0.8f);
                k.Tube(new Vector3(-hx, F + hl + 1f, zl), new Vector3(hx, F + hl + 1f, zl), 0.04f, 3, Galv);
            }
        }

        /// <summary>Hatches with folding covers, and deck cranes between every second pair, jibs laid down forward.</summary>
        static void BulkHolds(MeshKit k, float B, float F, float z0, float z1, Color accent)
        {
            int n = Mathf.Max(3, Mathf.RoundToInt((z1 - z0) / 21f));
            float step = (z1 - z0) / n, len = step - 5.5f, w = 0.62f * B;
            for (int i = 0; i < n; i++)
            {
                float z = z0 + step * (i + 0.5f) + 1f;
                k.surface = Surface.Plain;
                k.BoxB(new Vector3(0f, F, z), new Vector3(w, 1.5f, len), accent * 0.85f);
                for (int e = -1; e <= 1; e += 2)        // the coaming's stays
                    for (int j = 0; j < 6; j++) k.BoxB(new Vector3(e * (0.5f * w + 0.12f), F, z + len * (j / 5f - 0.5f) * 0.94f), new Vector3(0.3f, 1.35f, 0.12f), accent * 0.75f);
                k.surface = Surface.Corrugated;
                const int leaves = 4;
                for (int j = 0; j < leaves; j++)
                    k.BoxB(new Vector3(0f, F + 1.5f + 0.06f * (j % 2), z + len * ((j + 0.5f) / leaves - 0.5f)), new Vector3(w + 0.5f, 0.75f, len / leaves - 0.12f), accent);
                k.surface = Surface.Plain;
                if (i < n - 1 && (n < 5 || i % 2 == 0))
                    DeckCrane(k, new Vector3(0f, F, z0 + step * (i + 1f) + 1f), Mathf.Min(24f, step * 1.15f));
                // vents and a mast house between the holds
                if (i < n - 1)
                    for (int e = -1; e <= 1; e += 2)
                    {
                        k.Frustum(new Vector3(e * 0.38f * B, F, z + 0.5f * step), 0.3f, 0.3f, 1.6f, 6, White);
                        k.Ball(new Vector3(e * 0.38f * B, F + 1.8f, z + 0.5f * step), 0.55f, White);
                    }
            }
        }

        static void DeckCrane(MeshKit k, Vector3 p, float reach)
        {
            k.surface = Surface.Gloss;
            Color c = CraneYellow;
            k.Frustum(p, 1.35f, 1.15f, 8.5f, 12, White);
            k.Frustum(p + Vector3.up * 8.5f, 1.6f, 1.6f, 0.35f, 12, Galv, true, true);
            Vector3 b = p + Vector3.up * 8.85f;
            k.Cabin(b, new Vector3(2.9f, 4.6f, 3.2f), 0.4f, 0.9f, 0f, 0.2f, 0.2f, c, c * 0.9f);
            k.Cabin(b + new Vector3(1.9f, 0.6f, 0.9f), new Vector3(1.1f, 1.9f, 1.5f), 0.15f, 0.2f, 0f, 0f, 0.08f, White, White);
            k.Window(b + new Vector3(1.9f, 1.7f, 1.55f), Vector3.forward, Vector3.up, 0.85f, 0.9f, White, 0f, 1, 1, 0f, 0f);
            // a lattice jib, resting nearly level on the hatch side
            Vector3 heel = b + new Vector3(0f, 0.7f, 1.6f), tip = p + new Vector3(0f, 7.2f, reach);
            Vector3 u = (tip - heel).normalized, up = Vector3.Cross(u, Vector3.right).normalized;
            for (int s = -1; s <= 1; s += 2)
                for (int v = 0; v < 2; v++)
                    k.Tube(heel + s * 0.8f * Vector3.right + up * (0.9f * v), tip + s * 0.3f * Vector3.right + up * (0.35f * v), 0.13f, 4, c);
            int n = 7;
            for (int i = 0; i < n; i++)
            {
                float a0 = i / (float)n, a1 = (i + 1f) / n, sg = i % 2 == 0 ? 1f : -1f;
                Vector3 q0 = Vector3.Lerp(heel, tip, a0), q1 = Vector3.Lerp(heel, tip, a1);
                float x0 = Mathf.Lerp(0.8f, 0.3f, a0), x1 = Mathf.Lerp(0.8f, 0.3f, a1), h0 = Mathf.Lerp(0.9f, 0.35f, a0), h1 = Mathf.Lerp(0.9f, 0.35f, a1);
                k.Tube(q0 + sg * x0 * Vector3.right, q1 - sg * x1 * Vector3.right, 0.06f, 3, c);
                for (int s = -1; s <= 1; s += 2) k.Tube(q0 + s * x0 * Vector3.right + (sg > 0 ? up * h0 : Vector3.zero), q1 + s * x1 * Vector3.right + (sg > 0 ? Vector3.zero : up * h1), 0.06f, 3, c);
            }
            for (int s = -1; s <= 1; s += 2) k.Tube(b + new Vector3(s * 0.6f, 4.5f, 0.2f), tip + new Vector3(s * 0.2f, 0.35f, 0f), 0.035f, 3, Black);
            k.Tube(tip, tip + Vector3.down * 3.2f, 0.03f, 3, Black);
            k.Box(tip + Vector3.down * 3.4f, new Vector3(0.5f, 0.8f, 0.5f), Black);
            k.surface = Surface.Plain;
        }

        /// <summary>Pipes along the middle under a catwalk, the manifold amidships with its hose cranes, tank hatches and vents.</summary>
        static void TankerDeck(MeshKit k, float B, float F, float z0, float z1)
        {
            float zm = 0.5f * (z0 + z1), len = z1 - z0;
            Color[] pipe = { Galv, new Color(0.62f, 0.24f, 0.16f), Galv, new Color(0.3f, 0.45f, 0.35f), Galv };
            for (int i = 0; i < 5; i++)
                k.Tube(new Vector3((i - 2) * 0.8f, F + 1f, z0), new Vector3((i - 2) * 0.8f, F + 1f, z1), i % 2 == 0 ? 0.28f : 0.2f, 6, pipe[i]);
            for (float z = z0 + 2f; z < z1; z += 9f)
            {
                k.BoxB(new Vector3(0f, F, z), new Vector3(4.8f, 0.7f, 0.3f), Galv * 0.7f);
                for (int e = -1; e <= 1; e += 2) k.Tube(new Vector3(e * 0.6f + 3f, F, z), new Vector3(e * 0.6f + 3f, F + 3.4f, z), 0.07f, 4, Galv);
            }
            k.Box(new Vector3(3f, F + 2.4f, zm), new Vector3(1.3f, 0.1f, len), Galv * 0.85f);                  // catwalk
            for (int e = -1; e <= 1; e += 2) k.Tube(new Vector3(e * 0.6f + 3f, F + 3.4f, z0), new Vector3(e * 0.6f + 3f, F + 3.4f, z1), 0.04f, 3, White);
            // manifold: cross pipes with flanges at both rails over drip trays
            for (int i = 0; i < 5; i++)
            {
                float z = zm + (i - 2) * 2f;
                k.Tube(new Vector3(-0.4f * B, F + 1.7f, z), new Vector3(0.4f * B, F + 1.7f, z), 0.25f, 6, pipe[i]);
                for (int e = -1; e <= 1; e += 2)
                {
                    k.Tube(new Vector3(e * 0.4f * B, F + 1.7f, z), new Vector3(e * 0.408f * B, F + 1.7f, z), 0.42f, 8, Orange * 0.8f);
                    k.Tube(new Vector3(e * 0.33f * B, F + 1.7f, z), new Vector3(e * 0.33f * B, F, z), 0.12f, 4, Galv);
                }
            }
            for (int e = -1; e <= 1; e += 2)
            {
                k.BoxB(new Vector3(e * 0.4f * B, F, zm), new Vector3(2f, 0.6f, 11f), Galv * 0.6f);
                Vector3 c = new Vector3(e * 0.24f * B, F, zm - 7f);         // hose cranes
                k.Frustum(c, 0.55f, 0.45f, 8f, 8, White);
                k.BoxB(c + new Vector3(0f, 8f, 0f), new Vector3(1.3f, 1.2f, 1.6f), White);
                k.Beam(c + new Vector3(0f, 8.8f, 0f), c + new Vector3(0f, 7.8f, 13f), 0.45f, 0.6f, White);
                k.Tube(c + new Vector3(0f, 10.4f, 0f), c + new Vector3(0f, 8.1f, 12.6f), 0.03f, 3, Black);
                k.Beam(c + new Vector3(0f, 9f, -0.4f), c + new Vector3(0f, 10.4f, 0f), 0.3f, 0.3f, White);
                for (float z = z0 + 7f; z < z1 - 4f; z += 17f)
                {
                    if (Mathf.Abs(z - zm) < 9f) continue;
                    k.Frustum(new Vector3(e * 0.27f * B, F, z), 1f, 1f, 1.1f, 10, DeckRed * 1.25f);
                    k.Frustum(new Vector3(e * 0.27f * B, F + 1.1f, z), 1.15f, 1.15f, 0.18f, 10, Galv);
                    k.Frustum(new Vector3(e * 0.2f * B, F, z + 5f), 0.14f, 0.14f, 3f, 6, White);
                    k.Ball(new Vector3(e * 0.2f * B, F + 3.1f, z + 5f), 0.3f, Orange * 0.9f);
                }
            }
        }

        const float SternStaff = 6f;       // m above the deck: well below the forward anchor light

        /// <summary>At anchor (KVR rule 30, 50 m and more): a white all-round light forward and a lower one aft; from
        /// 100 m the decks are lit as well.</summary>
        static void ShipLamps(LandmarkSpec s, LampKit l, ref SmallRng r)
        {
            LandmarkPart p = s.parts[0];
            float L = p.length, B = p.width, F = p.height, zs = -0.38f * L, hs = s.variant == 2 ? 14f : 16f;
            l.Frame(Vector3.zero, p.heading);
            l.Lamp(new Vector3(0f, F + 12.2f, 0.43f * L), Lamps.White, 2.2f, LightRhythm.Fixed, 0.4f);
            l.Lamp(new Vector3(0f, F + SternStaff + 0.15f, -0.49f * L), Lamps.White, 2.2f, LightRhythm.Fixed, 0.3f);
            if (L >= 100f)
                for (float z = -0.4f * L; z <= 0.3f * L; z += 14f)
                    for (int side = -1; side <= 1; side += 2) l.Street(new Vector3(side * 0.5f * B, F + 1.2f, z), 1.2f, 0.4f);
            for (int side = -1; side <= 1; side += 2) l.Street(new Vector3(side * 0.36f * B, F + hs - 0.5f, zs + 0.04f * L + 0.4f), 1.6f);
        }
    }
}
