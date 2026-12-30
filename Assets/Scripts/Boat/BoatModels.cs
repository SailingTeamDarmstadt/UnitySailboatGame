using System;
using UnityEngine;

namespace SailSim
{
    /// <summary>
    /// The looks of the vessels under way or on duty: the sailboat's deck, rig and fins (BoatFactory), the motor craft on
    /// fixed routes (CourseHazards) and the committee boat (FloatingMark). One vertex-coloured mesh per rigid part, no
    /// colliders, no physics.
    /// </summary>
    static class BoatModels
    {
        static readonly Color White = new Color(0.93f, 0.93f, 0.91f);
        static readonly Color DeckGrey = new Color(0.78f, 0.77f, 0.72f);
        static readonly Color Teak = new Color(0.58f, 0.42f, 0.26f);
        static readonly Color Steel = new Color(0.76f, 0.78f, 0.8f);
        static readonly Color Dark = new Color(0.11f, 0.11f, 0.13f);
        static readonly Color Rubber = new Color(0.07f, 0.07f, 0.08f);
        static readonly Color Bottom = new Color(0.36f, 0.1f, 0.09f);
        static readonly Color Orange = new Color(1f, 0.38f, 0.05f);
        static readonly Color Cushion = new Color(0.2f, 0.25f, 0.34f);

        static Vector3 V(float x, float y, float z) { return new Vector3(x, y, z); }

        /// <summary>The four-sided face a b c d turned to face along towards.</summary>
        static void Face(MeshKit k, Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 towards, Color col)
        {
            if (Vector3.Dot(Vector3.Cross(c - a, d - b), towards) >= 0f) k.Quad(a, b, c, d, col); else k.Quad(d, c, b, a, col);
        }

        // ------------------------------------------------------------------ the sailboat

        const float WellAft = -3f, WellFore = -0.5f, WellHalf = 0.42f, SoleY = 0.36f;      // the cockpit
        const float RoofAft = -0.5f, RoofFore = 2.15f;                                      // the coachroof

        static float Sheer(float z) { return HullShape.SheerY(HullShape.T(z)); }
        static float Beam(float z) { return HullShape.HalfBeam(HullShape.T(z)); }
        static float DeckY(float x, float z) { float hb = Mathf.Max(0.01f, Beam(z)); return Sheer(z) + 0.05f * hb * (1f - Mathf.Abs(x) / hb); }

        /// <summary>Everything that does not move against the hull: deck, cockpit, coachroof, fins, mast and rigging.</summary>
        public static void SailboatFittings(Transform visuals, BoatLivery livery)
        {
            var k = new MeshKit(1) { jitter = 0.01f };
            k.surface = Surface.Plain;
            Deck(k);
            Cockpit(k);
            Coachroof(k, livery.hull, livery.stripe);

            // ---- fin and bulb
            k.surface = Surface.Gloss;
            float zk = BoatGeometry.KeelZ;
            Foil(k, new[] { BoatGeometry.KeelTopY, BoatGeometry.KeelTipY }, new[] { BoatGeometry.KeelChord, 0.6f }, new[] { zk, zk - 0.05f }, 0.14f, Dark);
            var bulb = new Vector3[9][];
            for (int i = 0; i < bulb.Length; i++)
            {
                float a = Mathf.PI * i / (bulb.Length - 1f), r = 0.15f * Mathf.Pow(Mathf.Sin(a), 0.7f) + 0.002f;
                bulb[i] = Ring(V(0f, BoatGeometry.KeelTipY, zk - 0.1f + 0.65f * Mathf.Cos(a)), r, 0.8f * r, 10);
            }
            k.Loft(bulb, new[] { Dark }, true);

            Rig(k);
            Guardrails(k);
            k.Emit("Fittings", visuals, Vector3.zero);
        }

        static Vector3[] Ring(Vector3 c, float rx, float ry, int n)
        {
            var p = new Vector3[n];
            for (int i = 0; i < n; i++) p[i] = c + V(rx * Mathf.Cos(2f * Mathf.PI * i / n), ry * Mathf.Sin(2f * Mathf.PI * i / n), 0f);
            return p;
        }

        /// <summary>A fin: rounded nose to +z, sharp trailing edge; heights, chords and mid-chord z from top to tip.</summary>
        static void Foil(MeshKit k, float[] ys, float[] chords, float[] zs, float thickness, Color col)
        {
            const int N = 7;
            var rings = new Vector3[ys.Length][];
            for (int i = 0; i < ys.Length; i++)
            {
                rings[i] = new Vector3[2 * N];
                for (int j = 0; j < 2 * N; j++)
                {
                    float x = 0.5f * (1f - Mathf.Cos(Mathf.PI * j / N));                                 // 0 nose .. 1 tail and back
                    float t = 2.97f * Mathf.Sqrt(x) - 1.26f * x - 3.516f * x * x + 2.843f * x * x * x - 1.036f * x * x * x * x;
                    float side = j < N ? 1f : -1f;
                    rings[i][j] = V(side * 0.5f * thickness * Mathf.Max(0f, t), ys[i], zs[i] + chords[i] * (0.5f - x));
                }
            }
            k.Loft(rings, new[] { col }, true);
            k.Fan(rings[ys.Length - 1], Vector3.down, col);
            k.Fan(rings[0], Vector3.up, col);
        }

        static void Deck(MeshKit k)
        {
            const int N = 30;
            var zs = new float[N + 3];
            for (int i = 0; i <= N; i++) zs[i] = Mathf.Lerp(-HullShape.HalfLength, HullShape.HalfLength, i / (float)N);
            zs[N + 1] = WellAft; zs[N + 2] = WellFore;
            Array.Sort(zs);
            for (int i = 0; i < zs.Length - 1; i++)
            {
                float a = zs[i], b = zs[i + 1], m = 0.5f * (a + b);
                if (b - a < 1e-4f) continue;
                float inner = m > WellAft && m < WellFore ? WellHalf : 0f;
                for (int s = -1; s <= 1; s += 2)
                {
                    Vector3 oa = V(s * Beam(a), Sheer(a), a), ob = V(s * Beam(b), Sheer(b), b);
                    Vector3 ia = V(s * Mathf.Min(inner, Beam(a)), DeckY(inner, a), a), ib = V(s * Mathf.Min(inner, Beam(b)), DeckY(inner, b), b);
                    Face(k, oa, ob, ib, ia, Vector3.up, DeckGrey);
                    if (inner > 0f)
                        Face(k, ia, ib, V(s * inner, SoleY, b), V(s * inner, SoleY, a), V(-s, 0f, 0f), White);
                }
            }
        }

        static void Cockpit(MeshKit k)
        {
            float mid = 0.5f * (WellAft + WellFore), len = 0.5f * (WellFore - WellAft);
            k.surface = Surface.Planks;
            k.FaceTo(V(0f, SoleY, mid), V(WellHalf, 0f, 0f), V(0f, 0f, len), Vector3.up, Teak);
            for (int s = -1; s <= 1; s += 2)         // teak on the benches
                Face(k, V(s * 0.45f, DeckY(0.45f, WellFore) + 0.012f, WellFore - 0.03f), V(s * 0.74f, DeckY(0.74f, WellFore) + 0.012f, WellFore - 0.03f),
                     V(s * 0.66f, DeckY(0.66f, WellAft) + 0.012f, WellAft + 0.1f), V(s * 0.45f, DeckY(0.45f, WellAft) + 0.012f, WellAft + 0.1f), Vector3.up, Teak * 1.1f);
            k.surface = Surface.Plain;
            for (int e = 0; e < 2; e++)
            {
                float z = e == 0 ? WellAft : WellFore, top = Sheer(z) + 0.05f;
                k.FaceTo(V(0f, 0.5f * (top + SoleY), z), V(WellHalf, 0f, 0f), V(0f, 0.5f * (top - SoleY), 0f), V(0f, 0f, e == 0 ? 1f : -1f), White);
            }
            k.surface = Surface.Gloss;
            for (int s = -1; s <= 1; s += 2)
            {
                // coamings: a raised, rounded edge behind the benches, running into the coachroof
                var ring = new Vector3[7][];
                for (int i = 0; i < ring.Length; i++)
                {
                    float z = Mathf.Lerp(-2.85f, RoofAft + 0.06f, i / (ring.Length - 1f));
                    float x = Mathf.Min(0.84f, Beam(z) - 0.16f), y = DeckY(x, z) - 0.01f, h = 0.2f * Mathf.SmoothStep(0.15f, 1f, i / 2f);
                    ring[i] = new[] { V(s * (x + 0.09f), y, z), V(s * (x + 0.035f), y + h, z), V(s * (x - 0.03f), y + h, z), V(s * (x - 0.05f), y, z) };
                }
                k.Loft(ring, new[] { White }, false, true);
                foreach (float z in new[] { -1.15f, -1.95f })       // winches
                {
                    float x = Mathf.Min(0.84f, Beam(z) - 0.16f), y = DeckY(x, z) + 0.18f, r = z > -1.5f ? 0.075f : 0.06f;
                    k.Frustum(V(s * x, y, z), r, 0.75f * r, 0.06f, 10, Dark, false);
                    k.Frustum(V(s * x, y + 0.06f, z), 0.75f * r, r, 0.07f, 10, Steel);
                }
            }
            // the traveller across the well, under the mainsheet
            k.Box(V(0f, Sheer(SheetZ) + 0.07f, SheetZ), V(2f * WellHalf + 0.16f, 0.05f, 0.08f), Dark);
        }

        static float RoofHalf(float z) { return Mathf.Lerp(0.74f, 0.3f, Mathf.Pow(Mathf.InverseLerp(RoofAft, RoofFore, z), 1.6f)); }
        static float RoofRise(float z) { return Mathf.Lerp(0.36f, 0.27f, Mathf.InverseLerp(RoofAft, 1.5f, z)) * Mathf.SmoothStep(0.02f, 1f, Mathf.InverseLerp(RoofFore, 1.3f, z)); }

        /// <summary>A point on the coachroof's side, u 0 at the deck to 1 at the edge of its top.</summary>
        static Vector3 RoofSide(float side, float z, float u)
        {
            float w = RoofHalf(z);
            return V(side * (w - 0.09f * u), DeckY(w, z) - 0.02f + RoofRise(z) * 0.8f * u, z);
        }

        static void Coachroof(MeshKit k, Color hull, Color stripe)
        {
            k.surface = Surface.Gloss;
            const int N = 15;
            var ring = new Vector3[N][];
            for (int i = 0; i < N; i++)
            {
                float z = Mathf.Lerp(RoofAft, RoofFore, i / (N - 1f)), y = DeckY(RoofHalf(z), z) - 0.02f, h = RoofRise(z);
                Vector3 a = RoofSide(1f, z, 0f), b = RoofSide(1f, z, 1f);
                float w = b.x;
                ring[i] = new[]
                {
                    a, b, V(w - 0.035f, y + 0.91f * h, z), V(w - 0.1f, y + 0.96f * h, z), V(0.5f * w, y + h, z), V(0f, y + 1.04f * h, z),
                    V(-0.5f * w, y + h, z), V(-w + 0.1f, y + 0.96f * h, z), V(-w + 0.035f, y + 0.91f * h, z), V(-b.x, b.y, z), V(-a.x, a.y, z),
                };
            }
            k.Loft(ring, new[] { hull }, false, true);
            // side windows: dark, a racing crew keeps its night sight
            for (int s = -1; s <= 1; s += 2)
                foreach (float z in new[] { -0.12f, 0.42f, 0.93f })
                {
                    Vector3 c = RoofSide(s, z, 0.52f), up = RoofSide(s, z, 1f) - RoofSide(s, z, 0f), fore = RoofSide(s, z + 0.1f, 0.52f) - RoofSide(s, z - 0.1f, 0.52f);
                    Vector3 o = Vector3.Cross(up, fore);
                    if (o.x * s < 0f) o = -o;
                    k.Window(c - 0.022f * o.normalized, o, up, z > 0.9f ? 0.3f : 0.42f, z > 0.9f ? 0.09f : 0.12f, Steel, 0f, 1, 1, 0.018f);
                }
            // companionway: washboards, sliding hatch and its garage
            float yb = Sheer(RoofAft) + 0.02f, yt = yb + RoofRise(RoofAft);
            k.surface = Surface.Boards;
            k.Box(V(0f, 0.5f * (yb + yt) - 0.05f, RoofAft - 0.012f), V(0.52f, yt - yb + 0.06f, 0.03f), Teak * 0.8f);
            k.surface = Surface.Gloss;
            k.Box(V(0f, yt + 0.045f, RoofAft + 0.3f), V(0.58f, 0.035f, 0.62f), Dark);
            k.Cabin(V(0f, yt - 0.01f, RoofAft + 0.78f), V(0.7f, 0.075f, 0.42f), 0.06f, 0.1f, 0f, 0.03f, 0.02f, hull, hull);
            // fore hatch and the handrails
            float zh = 1.62f, yh = DeckY(0f, zh) + RoofRise(zh);
            k.Box(V(0f, yh, zh), V(0.44f, 0.05f, 0.4f), Steel, Quaternion.Euler(11f, 0f, 0f));
            k.surface = Surface.Glass;
            k.Box(V(0f, yh + 0.012f, zh), V(0.36f, 0.05f, 0.32f), Dark, Quaternion.Euler(11f, 0f, 0f));
            k.surface = Surface.Plain;
            for (int s = -1; s <= 1; s += 2)
            {
                var bar = new Vector3[5];
                for (int i = 0; i < bar.Length; i++)
                {
                    float z = Mathf.Lerp(-0.35f, 0.75f, i / (bar.Length - 1f)), x = RoofHalf(z) - 0.24f;
                    float y = DeckY(RoofHalf(z), z) - 0.02f + 0.97f * RoofRise(z);
                    bar[i] = V(s * x, y + 0.055f, z);
                    k.Tube(V(s * x, y - 0.01f, z), bar[i], 0.013f, 4, Teak);
                }
                k.Tube(bar, 0.014f, 4, Teak);
            }
        }

        static void Rig(MeshKit k)
        {
            k.surface = Surface.Gloss;
            float mz = BoatGeometry.MastZ, y0 = DeckY(0f, mz) + RoofRise(mz) - 0.03f, y1 = BoatGeometry.MastTopY;
            var mast = new Vector3[5][];
            for (int i = 0; i < 5; i++)
            {
                float u = i / 4f, r = Mathf.Lerp(0.062f, 0.036f, Mathf.Clamp01((u - 0.5f) * 2f));
                mast[i] = new Vector3[10];
                for (int j = 0; j < 10; j++)
                {
                    float a = 2f * Mathf.PI * j / 10f;
                    mast[i][j] = V(0.8f * r * Mathf.Sin(a), Mathf.Lerp(y0, y1, u), mz + 1.2f * r * Mathf.Cos(a));
                }
            }
            k.Loft(mast, new[] { Steel }, true, false, true);
            k.Frustum(V(0f, y0 - 0.01f, mz), 0.12f, 0.1f, 0.03f, 10, Steel);

            Vector3 top = V(0f, y1 - 0.05f, mz), hounds = V(0f, y1 - 1.6f, mz);
            Vector3 stem = V(0f, HullShape.SheerY(0.98f), 0.98f * HullShape.HalfLength), stern = V(0f, HullShape.SheerY(-1f), -HullShape.HalfLength + 0.05f);
            k.Tube(stem, hounds, 0.011f, 4, Dark);
            k.Tube(stern, top - V(0f, 0f, 0.04f), 0.009f, 4, Dark);
            float zc = mz - 0.12f, chain = Beam(zc) - 0.06f, yc = Sheer(zc), ys = 4.7f;
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 foot = V(s * chain, yc, zc), tip = V(s * 0.52f, ys + 0.05f, zc - 0.06f), root = V(s * 0.03f, ys, mz);
                k.Beam(root, tip, 0.06f, 0.02f, Steel);                                 // spreader
                k.Tube(new[] { foot, tip, hounds }, 0.01f, 4, Dark);                    // cap shroud
                k.Tube(V(s * (chain - 0.05f), yc, zc - 0.05f), root - V(0f, 0.08f, 0f), 0.009f, 4, Dark);
                k.Tube(foot, Vector3.Lerp(foot, tip, 0.045f), 0.02f, 5, Steel);         // turnbuckle
            }
            // halyards down the mast to a winch, boom vang's lower block sits at the foot
            k.Tube(V(0.06f, y0 + 0.1f, mz - 0.02f), V(0.04f, y1 - 0.2f, mz - 0.02f), 0.006f, 3, White);
            k.Frustum(V(0.1f, y0 + 0.02f, mz - 0.12f), 0.04f, 0.045f, 0.09f, 8, Steel);
        }

        static void Guardrails(MeshKit k)
        {
            const float H = 0.5f;
            k.surface = Surface.Gloss;
            Func<float, float, float, Vector3> at = (s, z, h) => V(s * Mathf.Max(0f, Beam(z) - 0.05f), Sheer(z) + h, z);
            float[] posts = { -1.9f, -0.8f, 0.3f, 1.35f };
            const float pulpit = 2.35f, pushpit = -2.75f;
            for (int s = -1; s <= 1; s += 2)
            {
                foreach (float z in posts) k.Tube(at(s, z, -0.01f), at(s, z, H), 0.012f, 5, Steel);
                foreach (float h in new[] { 0.27f, H - 0.01f })             // lifelines
                {
                    var wire = new Vector3[posts.Length + 2];
                    wire[0] = at(s, pushpit, h);
                    for (int i = 0; i < posts.Length; i++) wire[i + 1] = at(s, posts[i], h);
                    wire[wire.Length - 1] = at(s, pulpit, h);
                    k.Tube(wire, 0.005f, 3, Steel);
                }
                // pushpit: a rail round each quarter, open in the middle
                k.Tube(new[] { at(s, pushpit, -0.01f), at(s, pushpit, H), at(s, -3.12f, H), V(s * 0.45f, Sheer(-3.2f) + H, -3.18f), V(s * 0.42f, Sheer(-3.2f) - 0.01f, -3.18f) }, 0.014f, 5, Steel);
                k.Tube(at(s, -3.12f, -0.01f), at(s, -3.12f, H), 0.012f, 5, Steel);
                k.Tube(at(s, pulpit, -0.01f), at(s, pulpit, H), 0.014f, 5, Steel);
                k.Tube(at(s, 2.85f, -0.01f), at(s, 2.85f, H), 0.014f, 5, Steel);
                // toe rail
                var toe = new Vector3[14];
                for (int i = 0; i < toe.Length; i++) toe[i] = at(s, Mathf.Lerp(-3.2f, 3.1f, i / 13f), 0.015f) + V(s * 0.03f, 0f, 0f);
                k.Tube(toe, 0.018f, 4, Teak);
            }
            // pulpit: one rail round the bow, behind the bow camera
            k.Tube(new[] { at(1f, pulpit, H), at(1f, 2.6f, H), at(1f, 2.85f, H), V(0.13f, Sheer(3.05f) + H, 3.05f), V(-0.13f, Sheer(3.05f) + H, 3.05f),
                           at(-1f, 2.85f, H), at(-1f, 2.6f, H), at(-1f, pulpit, H) }, 0.014f, 5, Steel);
            k.Box(V(0f, Sheer(3.05f) + 0.03f, 3.08f), V(0.12f, 0.04f, 0.2f), Steel);    // stem fitting
        }

        /// <summary>The rudder blade and tiller, in the rudder pivot's space.</summary>
        public static void Rudder(Transform pivot)
        {
            var k = new MeshKit(2) { jitter = 0f, surface = Surface.Gloss };
            float tip = BoatGeometry.RudderBottomY - BoatGeometry.RudderPivot.y, c = BoatGeometry.RudderChord;
            Foil(k, new[] { 0.02f, 0.45f * tip, tip }, new[] { c, c, 0.72f * c }, new[] { -0.1f, -0.1f, -0.08f }, 0.055f, Dark);
            k.Box(V(0f, 0.03f, -0.06f), V(0.09f, 0.09f, 0.26f), Steel);
            k.Tube(new[] { V(0f, 0.05f, 0.02f), V(0f, 0.09f, 0.35f), V(0f, 0.12f, 1.2f) }, 0.024f, 6, Teak);
            k.Tube(V(0f, 0.12f, 1.12f), V(0f, 0.13f, 1.24f), 0.031f, 6, Dark);
            k.Emit("Rudder", pivot, Vector3.zero);
        }

        const float SheetZ = -1.6f;                 // the traveller
        const float SheetOnBoom = -2.7f;            // where the mainsheet holds the boom, in the boom pivot's space

        /// <summary>The boom, its vang and the mainsheet, in the boom pivot's space.</summary>
        public static void Boom(Transform pivot, Transform visuals)
        {
            var k = new MeshKit(3) { jitter = 0f, surface = Surface.Gloss };
            float foot = BoatGeometry.FootLength;
            k.Tube(V(0f, 0f, -0.05f), V(0f, 0f, -foot), 0.042f, 8, Steel);
            k.Box(V(0f, 0f, -foot - 0.01f), V(0.075f, 0.09f, 0.04f), Dark);
            k.Tube(V(0f, -0.4f, -0.09f), V(0f, -0.03f, -0.85f), 0.012f, 4, White);
            k.Tube(V(0f, -0.36f, -0.17f), V(0f, -0.1f, -0.7f), 0.02f, 5, Dark);
            k.Box(V(0f, -0.065f, SheetOnBoom), V(0.03f, 0.08f, 0.07f), Dark);
            k.Emit("Boom", pivot, Vector3.zero);

            var l = new MeshKit(4) { jitter = 0f };
            for (int i = -1; i <= 1; i++) l.Tube(V(0.018f * i, 0f, 0f), V(0.03f * i, 0f, 1f), 0.007f, 3, White);
            var line = l.Emit("Mainsheet", visuals, V(0f, Sheer(SheetZ) + 0.1f, SheetZ)).AddComponent<TautLine>();
            line.end = pivot;
            line.endLocal = V(0f, -0.1f, SheetOnBoom);
        }

        /// <summary>The wind vane at the masthead: points into the apparent wind.</summary>
        public static void MastheadVane(Transform visuals, Sailboat boat)
        {
            // on a rod behind the masthead camera
            Vector3 p = V(0f, BoatGeometry.MastTopY + 0.3f, BoatGeometry.MastZ - 0.14f);
            var k = new MeshKit(5) { jitter = 0f };
            k.Tube(V(0f, 0f, -0.2f), V(0f, 0f, 0.2f), 0.006f, 4, Dark);
            k.Frustum(V(0f, -0.3f, 0f), 0.006f, 0.006f, 0.3f, 4, Dark);
            for (int s = -1; s <= 1; s += 2)
                Face(k, V(0.004f * s, 0f, -0.1f), V(0.004f * s, 0.06f, -0.2f), V(0.004f * s, -0.06f, -0.2f), V(0.004f * s, 0f, -0.1f), V(s, 0f, 0f), Orange);
            k.Emit("Windex", visuals, p).AddComponent<MastheadVane>().boat = boat;
        }

        // ------------------------------------------------------------------ motor craft

        /// <summary>The lines of a hull: what its deck, bulwarks and rails follow.</summary>
        sealed class Lines
        {
            public float L, B, full, transom;
            public Func<float, float> sheer;
            /// <summary>A point h above the deck's edge, inset m inboard, at t = -1 (stern) .. 1 (stem).</summary>
            public Vector3 At(float side, float t, float h, float inset = 0f)
            {
                return new Vector3(side * Mathf.Max(0f, MeshKit.HullHalfBeam(t, B, full, transom) - inset), sheer(t) + h, 0.5f * L * t);
            }
        }

        static float Station(float t0, float t1, int i, int n) { return Mathf.Lerp(t0, t1, i / (n - 1f)); }

        /// <summary>Bulwarks h high round the deck from the stern to the stem, with a covering board; from t = fore a foredeck closes them.</summary>
        static void Bulwark(MeshKit k, Lines q, float h, float fore, Color outside, Color inside, Color cap, Color foredeck)
        {
            const int N = 15;
            const float th = 0.07f;
            for (int s = -1; s <= 1; s += 2)
            {
                var ring = new Vector3[N][];
                var skin = new Vector3[N][];
                var top = new Vector3[N];
                for (int i = 0; i < N; i++)
                {
                    float t = Mathf.Sin(0.5f * Mathf.PI * Station(-1f, 1f, i, N));
                    Vector3 a = q.At(s, t, -0.01f), b = q.At(s, t, h), c = q.At(s, t, h, th), d = q.At(s, t, 0f, th);
                    ring[i] = new[] { a, b, c, d };
                    top[i] = 0.5f * (b + c);
                }
                for (int i = 0; i < N - 1; i++)
                {
                    Vector3 o = V(s, 0f, 0.2f);
                    Face(k, ring[i][2], ring[i][3], ring[i + 1][3], ring[i + 1][2], -o, inside);
                    if (0.5f * (ring[i][0].z + ring[i + 1][0].z) > 0.5f * q.L * fore - 0.05f)
                        Face(k, ring[i][1], ring[i + 1][1], V(0f, ring[i + 1][1].y + 0.03f, ring[i + 1][1].z), V(0f, ring[i][1].y + 0.03f, ring[i][1].z), Vector3.up, foredeck);
                }
                for (int i = 0; i < N; i++) skin[i] = new[] { V(0f, ring[i][0].y, ring[i][0].z), ring[i][0], ring[i][1] };
                k.Loft(skin, new[] { inside, outside }, false);
                k.Tube(top, 0.055f, 5, cap);
            }
            Vector3 p = q.At(1f, -1f, 0f), up = V(0f, 0.5f * h, 0f);
            k.FaceTo(V(0f, p.y, p.z) + up, V(p.x, 0f, 0f), up, Vector3.back, outside);
            k.FaceTo(V(0f, p.y, p.z + th) + up, V(p.x, 0f, 0f), up, Vector3.forward, inside);
            k.Tube(V(-p.x, p.y + h, p.z + 0.5f * th), V(p.x, p.y + h, p.z + 0.5f * th), 0.055f, 5, cap);
            if (fore < 0.98f)                         // the bulkhead under the foredeck's edge
            {
                // at the first station the foredeck covers
                float t = fore;
                for (int i = 0; i < N - 1; i++)
                {
                    float a = Mathf.Sin(0.5f * Mathf.PI * Station(-1f, 1f, i, N)), b = Mathf.Sin(0.5f * Mathf.PI * Station(-1f, 1f, i + 1, N));
                    if (0.25f * q.L * (a + b) > 0.5f * q.L * fore - 0.05f) { t = a; break; }
                }
                Vector3 e = q.At(1f, t, 0f, th);
                k.FaceTo(V(0f, e.y + 0.5f * h, e.z), V(e.x, 0f, 0f), V(0f, 0.5f * h + 0.02f, 0f), Vector3.back, inside);
            }
        }

        /// <summary>Posts and a rail (and a wire half way) along both sides from t0 to t1, joined round the bow when t1 is near it.</summary>
        static void Rails(MeshKit k, Lines q, float t0, float t1, int posts, float foot, float h, float r)
        {
            var all = new Vector3[2 * posts];
            var low = new Vector3[2 * posts];
            for (int i = 0; i < posts; i++)
                for (int s = 0; s < 2; s++)
                {
                    float t = Station(t0, t1, i, posts), side = s == 0 ? 1f : -1f;
                    int n = s == 0 ? i : 2 * posts - 1 - i;
                    all[n] = q.At(side, t, foot + h, 0.06f);
                    low[n] = q.At(side, t, foot + 0.5f * h, 0.06f);
                    k.Tube(q.At(side, t, foot - 0.02f, 0.06f), all[n], 0.8f * r, 4, Steel);
                }
            if (t1 > 0.75f) { k.Tube(all, r, 5, Steel); k.Tube(low, 0.5f * r, 3, Steel); return; }
            for (int s = 0; s < 2; s++)
            {
                var a = new Vector3[posts];
                var b = new Vector3[posts];
                Array.Copy(all, s * posts, a, 0, posts);
                Array.Copy(low, s * posts, b, 0, posts);
                k.Tube(a, r, 5, Steel);
                k.Tube(b, 0.5f * r, 3, Steel);
            }
        }

        /// <summary>A deckhouse with windows let into its leaning walls.</summary>
        sealed class House
        {
            public Vector3 at, size;
            public float front, back, tumble;
            readonly MeshKit _k;
            public House(MeshKit k, Vector3 at, Vector3 size, float corner, float front, float back, float tumble, Color wall, Color roof)
            {
                _k = k; this.at = at; this.size = size; this.front = front; this.back = back; this.tumble = tumble;
                k.Cabin(at, size, corner, front, back, tumble, 0.05f, wall, roof);
            }
            /// <summary>side -1 or 1; z from the middle, y above the foot (m) of the window's centre.</summary>
            public void Side(float side, float z, float y, float w, float h, float lit)
            {
                float u = y / size.y;
                _k.Window(at + V(side * (0.5f * size.x - tumble * u), y, z), V(side * size.y, tumble, 0f), V(-side * tumble, size.y, 0f), w, h, Dark, lit, 1, 1, 0.035f, 0.5f);
            }
            public void Front(float x, float y, float w, float h, float lit)
            {
                _k.Window(at + V(x, y, 0.5f * size.z - front * y / size.y), V(0f, front, size.y), V(0f, size.y, -front), w, h, Dark, lit, 1, 1, 0.035f, 0.5f);
            }
            public void Back(float x, float y, float w, float h, float lit)
            {
                _k.Window(at + V(x, y, -0.5f * size.z + back * y / size.y), V(0f, back, -size.y), V(0f, size.y, back), w, h, Dark, lit, 1, 1, 0.035f, 0.5f);
            }
            /// <summary>An overhanging roof with rounded corners; returns the height of its top.</summary>
            public float Roof(float fore, float aft, float out_, Color c)
            {
                float zf = 0.5f * size.z - front + fore, zb = -0.5f * size.z + back - aft;
                _k.Cabin(at + V(0f, size.y - 0.03f, 0.5f * (zf + zb)), V(size.x - 2f * tumble + 2f * out_, 0.1f, zf - zb), 0.16f, 0.03f, 0.03f, 0.03f, 0.04f, c, c);
                return at.y + size.y + 0.07f;
            }
        }

        static void Radar(MeshKit k, Vector3 p, float w)
        {
            k.Frustum(p, 0.05f, 0.05f, 0.1f, 6, White);
            k.Box(p + V(0f, 0.14f, 0f), V(w, 0.08f, 0.1f), White, Quaternion.Euler(0f, 25f, 0f));
        }

        static void LifeRing(MeshKit k, Vector3 c, Vector3 outward)
        {
            outward.Normalize();
            Vector3 x = Vector3.Cross(Mathf.Abs(outward.y) > 0.9f ? Vector3.forward : Vector3.up, outward).normalized, y = Vector3.Cross(outward, x);
            var p = new Vector3[13];
            for (int i = 0; i < p.Length; i++) { float a = 2f * Mathf.PI * i / 12f; p[i] = c + 0.05f * outward + 0.27f * (Mathf.Cos(a) * x + Mathf.Sin(a) * y); }
            k.Tube(p, 0.055f, 6, Orange);
        }

        static void Outboard(MeshKit k, Vector3 p, float s, Color cowl)
        {
            k.Cabin(p, V(0.42f, 0.55f, 0.62f) * s, 0.13f * s, 0.12f * s, 0.05f * s, 0.04f * s, 0.1f * s, cowl, cowl);
            k.BoxB(p + V(0f, -0.95f, -0.04f) * s, V(0.14f, 0.97f, 0.24f) * s, Dark);
        }

        static void Seat(MeshKit k, Vector3 p, float w, float d, Color c)
        {
            k.Cabin(p, V(w, 0.42f, d), 0.08f, 0f, 0f, 0f, 0.05f, White, c);
            k.Cabin(p + V(0f, 0.4f, -0.5f * d + 0.08f), V(w, 0.42f, 0.14f), 0.06f, 0.03f, -0.05f, 0.03f, 0.04f, c, c);
        }

        static void Fenders(MeshKit k, Lines q, float foot, params float[] ts)
        {
            foreach (float t in ts)
                for (int s = -1; s <= 1; s += 2)
                {
                    Vector3 p = q.At(s, t, foot) + V(s * 0.1f, 0f, 0f);
                    k.Tube(new[] { p - V(0f, 0.62f, 0f), p - V(0f, 0.57f, 0f), p - V(0f, 0.2f, 0f), p - V(0f, 0.15f, 0f) }, 0.09f, 10, White);
                    k.Tube(p - V(0f, 0.16f, 0f), p + V(-s * 0.1f, 0.02f, 0f), 0.01f, 3, Dark);
                }
        }

        /// <summary>
        /// The motor craft of a route, by its name; built in metres over the footprint of the root's collider (5.5 x 2.05 m
        /// at scale 1), which rides 0.3 scaled m under the water. Its lights are those of a power-driven vessel under way
        /// (KVR rule 23): masthead light over 225 deg, side lights over 112.5 deg each, stern light over 135 deg; a pilot
        /// vessel shows white over red all round instead of the masthead light (rule 29).
        /// </summary>
        public static void MotorCraft(NpcRouteSpec spec, Transform root)
        {
            float scale = Mathf.Max(0.2f, spec.scale);
            uint seed = 2166136261u;
            foreach (char ch in spec.name) seed = unchecked((seed ^ ch) * 16777619u);
            var lamps = new LampKit();
            var k = new MeshKit((int)(seed & 0x7FFFFFFF)) { jitter = 0.015f, surface = Surface.Gloss, lamps = lamps };
            k.M = Matrix4x4.TRS(V(0f, 0.3f, 0f), Quaternion.identity, Vector3.one / scale);
            float L = 5.5f * scale, B = 2.05f * scale;
            string name = spec.name.ToLowerInvariant();
            Vector3 mast, side, stern;          // the lights: masthead, starboard side, stern
            if (name.Contains("jet")) JetSki(k, L, B, spec, out mast, out side, out stern);
            else if (name.Contains("ferry")) Ferry(k, L, B, spec, out mast, out side, out stern);
            else if (name.Contains("fishing")) Cutter(k, L, B, spec, out mast, out side, out stern);
            else if (name.Contains("pilot") || name.Contains("patrol")) Patrol(k, L, B, spec, name.Contains("patrol"), out mast, out side, out stern);
            else if (name.Contains("launch")) Launch(k, L, B, spec, out mast, out side, out stern);
            else Runabout(k, L, B, spec, out mast, out side, out stern);
            k.Emit("Hull", root, Vector3.zero);

            lamps.Frame(k.M);
            float g = Mathf.Clamp(scale, 0.6f, 1f);     // smaller lanterns on a small craft
            if (spec.pilot)
            {
                lamps.Lamp(mast, Lamps.White, 0.6f * g, LightRhythm.Fixed);
                lamps.Lamp(mast - V(0f, 0.5f, 0f), Lamps.Red, 0.6f * g, LightRhythm.Fixed);
            }
            else lamps.Sector(mast, Lamps.White, 0.6f * g, 0f, 225f);
            lamps.Sector(side, Lamps.Green, 0.5f * g, 56.25f, 112.5f);
            lamps.Sector(V(-side.x, side.y, side.z), Lamps.Red, 0.5f * g, -56.25f, 112.5f);
            lamps.Sector(stern, Lamps.White, 0.5f * g, 180f, 135f);
            lamps.Emit(root);
        }

        static Lines Shell(MeshKit k, float L, float B, float full, float transom, float flare, float rake, float draft, Func<float, float> sheer, NpcRouteSpec s, Color deck, float rail = 0f)
        {
            var q = new Lines { L = L, B = B, full = full, transom = transom, sheer = sheer };
            k.Hull(L, B, sheer, draft, full, transom, flare, rake, s.hull, s.stripe, s.stripe, Bottom, deck, 20, rail);
            return q;
        }

        /// <summary>An open sports boat: foredeck, windscreen, helm seats, stern bench, outboard, light arch.</summary>
        static void Runabout(MeshKit k, float L, float B, NpcRouteSpec s, out Vector3 mast, out Vector3 side, out Vector3 stern)
        {
            Lines q = Shell(k, L, B, 2.3f, 0.86f, 0.42f, 0.55f, 0.4f, t => 0.4f + 0.16f * Mathf.Max(0f, t) * Mathf.Max(0f, t), s, DeckGrey);
            const float h = 0.36f;
            Bulwark(k, q, h, 0.2f, s.hull, White, Steel, White);
            float zs = 0.1f * L, y = q.sheer(0.2f) + h + 0.02f, w = q.At(1f, 0.2f, 0f).x - 0.12f;
            // windscreen: a raked front in three panes, sides running aft
            Vector3 a = V(w, y, zs - 0.35f), b = V(0.6f * w, y, zs + 0.12f), up = V(0f, 0.42f, -0.3f);
            Glass(k, a, b, b + up, a + up * 0.95f);
            Glass(k, b, V(-b.x, b.y, b.z), V(-b.x, b.y, b.z) + up, b + up);
            Glass(k, V(-b.x, b.y, b.z), V(-a.x, a.y, a.z), V(-a.x, a.y, a.z) + up * 0.95f, V(-b.x, b.y, b.z) + up);
            k.Tube(new[] { a + up * 0.95f, b + up, V(-b.x, b.y, b.z) + up, V(-a.x, a.y, a.z) + up * 0.95f }, 0.02f, 5, Steel);
            float sole = q.sheer(0f);
            k.Cabin(V(0.38f, sole, zs - 0.5f), V(0.6f, 0.55f, 0.35f), 0.06f, 0f, 0.1f, 0f, 0.04f, White, Dark);
            k.Tube(new[] { V(0.23f, sole + 0.6f, zs - 0.71f), V(0.38f, sole + 0.72f, zs - 0.76f), V(0.53f, sole + 0.6f, zs - 0.71f), V(0.38f, sole + 0.48f, zs - 0.66f), V(0.23f, sole + 0.6f, zs - 0.71f) }, 0.017f, 4, Dark);
            Seat(k, V(0.42f, sole, zs - 1.3f), 0.48f, 0.45f, s.stripe);
            Seat(k, V(-0.42f, sole, zs - 1.3f), 0.48f, 0.45f, s.stripe);
            Seat(k, V(0f, sole, -0.5f * L + 0.62f), 1.35f, 0.5f, s.stripe);
            // light arch
            float za = -0.24f * L, wa = q.At(1f, -0.48f, 0f).x - 0.04f, ya = q.sheer(-0.5f) + h;
            k.Tube(new[] { V(wa, ya, za), V(wa - 0.06f, ya + 0.75f, za - 0.2f), V(wa - 0.25f, ya + 0.95f, za - 0.25f), V(0f, ya + 1f, za - 0.26f),
                           V(-wa + 0.25f, ya + 0.95f, za - 0.25f), V(-wa + 0.06f, ya + 0.75f, za - 0.2f), V(-wa, ya, za) }, 0.028f, 6, Steel);
            Outboard(k, V(0f, 0.55f, -0.5f * L - 0.14f), 1f, Dark);
            Rails(k, q, 0.42f, 0.93f, 4, h, 0.2f, 0.014f);
            Vector3 p = q.At(1f, 0.55f, h + 0.05f);
            mast = V(0f, ya + 1.12f, za - 0.26f);
            k.Tube(mast - V(0f, 0.12f, 0f), mast, 0.025f, 5, Dark);
            side = p;
            stern = V(0f, ya + 0.98f, za - 0.33f);
        }

        static void Glass(MeshKit k, Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            Surface keep = k.surface;
            k.surface = Surface.Glass;
            var tint = new Color(0.2f, 0.26f, 0.3f);
            k.Quad(a, b, c, d, tint);
            k.Quad(d, c, b, a, tint);
            k.surface = keep;
        }

        /// <summary>A small fishing cutter: high bow, wheelhouse forward, net drum and gallows aft, fish boxes.</summary>
        static void Cutter(MeshKit k, float L, float B, NpcRouteSpec s, out Vector3 mast, out Vector3 side, out Vector3 stern)
        {
            Lines q = Shell(k, L, B, 2.6f, 0.8f, 0.4f, 0.45f, 0.6f, t => 0.5f + (t > 0f ? 0.32f : 0.08f) * t * t, s, Teak * 0.8f);
            const float h = 0.38f;
            Bulwark(k, q, h, 0.55f, s.hull, White, s.stripe, DeckGrey);
            float y = q.sheer(0.1f);
            var w = new House(k, V(0f, y, 0.1f * L), V(1.24f, 1.55f, 1.35f), 0.16f, 0.12f, 0f, 0.04f, White, White);
            for (int i = -1; i <= 1; i++) w.Front(0.33f * i, 1.12f, 0.25f, 0.42f, 0f);
            for (int e = -1; e <= 1; e += 2) { w.Side(e, 0.22f, 1.12f, 0.42f, 0.42f, 0f); w.Side(e, -0.32f, 1.12f, 0.36f, 0.42f, 0.5f); }
            w.Back(-0.28f, 1.12f, 0.34f, 0.4f, 0.5f);
            k.Box(w.at + V(0.25f, 0.72f, -0.685f), V(0.5f, 1.4f, 0.03f), Teak);                      // door
            float top = w.Roof(0.16f, 0.12f, 0.07f, s.hull);
            Radar(k, V(-0.3f, top, 0.12f * L), 0.6f);
            LifeRing(k, w.at + V(0.6f, 0.5f, -0.3f), Vector3.right);
            // mast with a derrick over the working deck
            float zm = 0.1f * L - 0.5f;
            k.Tube(V(0f, top - 0.05f, zm), V(0f, top + 1.25f, zm), 0.035f, 6, White);
            k.Tube(V(0f, top + 0.1f, zm - 0.03f), V(0f, top + 0.75f, -0.4f * L), 0.03f, 6, White);
            k.Tube(V(0f, top + 1.15f, zm), V(0f, top + 0.75f, -0.4f * L), 0.007f, 3, Dark);
            for (int e = -1; e <= 1; e += 2) k.Tube(V(0f, top + 1.15f, zm), q.At(e, -0.1f, h), 0.007f, 3, Dark);
            // gallows at the stern, the drum under it
            float zg = -0.42f * L, wg = q.At(1f, -0.84f, 0f).x - 0.16f, yg = q.sheer(-0.84f);
            k.Tube(new[] { V(wg, yg, zg), V(wg - 0.05f, yg + 1.25f, zg), V(-wg + 0.05f, yg + 1.25f, zg), V(-wg, yg, zg) }, 0.045f, 6, s.stripe * 0.9f);
            k.Tube(V(-0.5f, yg + 0.42f, zg + 0.42f), V(0.5f, yg + 0.42f, zg + 0.42f), 0.24f, 10, new Color(0.1f, 0.34f, 0.26f));
            for (int e = -1; e <= 1; e += 2)
            {
                var disc = new Vector3[12];
                for (int i = 0; i < 12; i++) disc[i] = V(e * 0.5f, yg + 0.42f + 0.34f * Mathf.Cos(i * Mathf.PI / 6f), zg + 0.42f + 0.34f * Mathf.Sin(i * Mathf.PI / 6f));
                k.Fan(disc, V(e, 0f, 0f), Steel * 0.8f);
                k.Fan(disc, V(-e, 0f, 0f), Steel * 0.8f);
            }
            for (int i = 0; i < 4; i++)
                k.Cabin(V(-0.45f + 0.5f * (i % 2), y - 0.02f + 0.25f * (i / 2), -0.13f * L), V(0.44f, 0.24f, 0.62f), 0.04f, 0f, 0f, 0f, 0.02f, i == 1 ? new Color(0.2f, 0.4f, 0.7f) : new Color(0.85f, 0.45f, 0.12f), DeckGrey);
            Fenders(k, q, h, -0.35f, 0.3f);
            mast = V(0f, top + 1.3f, zm);
            side = V(0.7f, top - 0.2f, 0.1f * L + 0.35f);
            stern = V(0f, yg + 1.32f, zg - 0.06f);
        }

        /// <summary>A fast duty boat, for pilots or the water police: deep flared hull with a fender all round, wheelhouse, mast with radar.</summary>
        static void Patrol(MeshKit k, float L, float B, NpcRouteSpec s, bool police, out Vector3 mast, out Vector3 side, out Vector3 stern)
        {
            Lines q = Shell(k, L, B, 2.9f, 0.9f, 0.45f, 0.5f, 0.45f, t => 0.68f + (t > 0f ? 0.24f : 0f) * t * t, s, DeckGrey);
            for (int e = -1; e <= 1; e += 2)
            {
                var f = new Vector3[16];
                for (int i = 0; i < 16; i++) f[i] = q.At(e, Mathf.Sin(0.5f * Mathf.PI * Station(-1f, 1f, i, 16)), -0.04f) + V(0.02f * e, 0f, 0f);
                k.Tube(f, 0.085f, 7, Rubber);
            }
            Vector3 tr = q.At(1f, -1f, -0.04f);
            k.Tube(V(-tr.x, tr.y, tr.z), tr, 0.085f, 7, Rubber);
            float y = q.sheer(0f), z = -0.02f * L, len = 0.36f * L;
            Color house = police ? White : s.hull;
            var w = new House(k, V(0f, y, z), V(0.68f * B, 1.42f, len), 0.18f, 0.42f, 0.05f, 0.1f, house, White);
            // a low trunk ahead of the wheelhouse
            k.Cabin(V(0f, q.sheer(0.35f) - 0.06f, z + 0.5f * len + 0.32f), V(0.5f * B, 0.34f, 0.9f), 0.2f, 0.4f, 0f, 0.08f, 0.05f, house, White);
            float fw = 0.68f * B - 0.42f;
            for (int i = -1; i <= 1; i++) w.Front(i * fw / 3f, 1.04f, fw / 3f - 0.05f, 0.46f, 0f);
            for (int e = -1; e <= 1; e += 2)
            {
                w.Side(e, 0.13f * len, 1.04f, 0.27f * len, 0.42f, 0f);
                w.Side(e, -0.25f * len, 1.04f, 0.26f * len, 0.42f, 0.5f);
                LifeRing(k, w.at + V(e * (0.34f * B - 0.02f), 0.42f, -0.3f * len), V(e, 0f, 0f));
            }
            w.Back(-0.3f, 1.04f, 0.36f, 0.4f, 0.5f);
            k.Box(w.at + V(0.25f, 0.68f, -0.5f * len + 0.005f), V(0.5f, 1.32f, 0.04f), Dark);
            float top = w.Roof(0.08f, 0.1f, 0.05f, White);
            float zm = z - 0.22f * len;
            for (int e = -1; e <= 1; e += 2) k.Tube(V(0.2f * e, top - 0.03f, zm - 0.12f), V(0f, top + 0.95f, zm), 0.025f, 5, White);
            k.Tube(V(0f, top - 0.03f, zm + 0.25f), V(0f, top + 1.3f, zm), 0.025f, 5, White);
            Radar(k, V(0f, top, zm + 0.62f), 0.7f);
            k.Tube(V(-0.45f, top - 0.02f, zm), V(-0.5f, top + 1.5f, zm - 0.15f), 0.008f, 3, White);     // whip aerial
            if (police) k.Frustum(V(0.35f, top, zm + 0.55f), 0.07f, 0.05f, 0.14f, 8, new Color(0.08f, 0.2f, 0.85f));
            Rails(k, q, -0.05f, 0.92f, 6, 0f, 0.5f, 0.018f);
            Rails(k, q, -0.95f, -0.45f, 3, 0f, 0.5f, 0.018f);
            Seat(k, V(0f, q.sheer(-0.8f), -0.39f * L), 0.9f, 0.4f, Dark);
            Outboard(k, V(0.36f, 0.6f, -0.5f * L - 0.16f), 0.95f, Dark);
            Outboard(k, V(-0.36f, 0.6f, -0.5f * L - 0.16f), 0.95f, Dark);
            mast = V(0f, top + 1.38f, zm);
            side = V(0.34f * B - 0.02f, y + 1.35f, z + 0.12f * len);
            stern = V(0f, top + 0.12f, z - 0.5f * len - 0.06f);
        }

        /// <summary>A harbour launch: a long low saloon with a row of windows, a steering position ahead of it, an open stern.</summary>
        static void Launch(MeshKit k, float L, float B, NpcRouteSpec s, out Vector3 mast, out Vector3 side, out Vector3 stern)
        {
            Lines q = Shell(k, L, B, 2.6f, 0.78f, 0.3f, 0.35f, 0.5f, t => 0.42f + (t > 0f ? 0.2f : 0.05f) * t * t, s, Teak);
            const float h = 0.3f;
            Bulwark(k, q, h, 0.45f, s.hull, White, Teak, Teak);
            float y = q.sheer(0f), len = 0.42f * L;
            var w = new House(k, V(0f, y, -0.02f * L), V(0.7f * B, 1.25f, len), 0.14f, 0.18f, 0.04f, 0.05f, White, White);
            int n = Mathf.Max(3, Mathf.RoundToInt(len / 0.58f));
            for (int e = -1; e <= 1; e += 2)
                for (int i = 0; i < n; i++)
                {
                    float z = -0.44f * len + 0.84f * len * (i + 0.5f) / n;
                    w.Side(e, z, 0.86f, 0.84f * len / n - 0.1f, 0.4f, i == n - 1 ? 0f : 0.6f);
                }
            for (int i = -1; i <= 1; i += 2) w.Front(0.3f * i, 0.86f, 0.48f, 0.42f, 0f);
            w.Back(-0.33f, 0.86f, 0.4f, 0.4f, 0.6f);
            k.Box(w.at + V(0.25f, 0.6f, -0.5f * len + 0.005f), V(0.5f, 1.15f, 0.03f), Teak * 0.8f);
            float top = w.Roof(0.12f, 0.75f, 0.06f, s.stripe * 0.95f);
            for (int e = -1; e <= 1; e += 2)           // the roof carried aft over the stern seats
                k.Tube(V(e * 0.58f, y, w.at.z - 0.5f * len - 0.62f), V(e * 0.58f, top - 0.06f, w.at.z - 0.5f * len - 0.62f), 0.02f, 5, Steel);
            Seat(k, V(0f, q.sheer(-0.8f), -0.42f * L), 1.1f, 0.4f, Cushion);
            LifeRing(k, V(0f, top - 0.01f, -0.12f * L), Vector3.up);
            float zm = w.at.z + 0.22f * len;
            mast = V(0f, top + 0.85f, zm);
            k.Tube(V(0f, top - 0.03f, zm), mast - V(0f, 0.03f, 0f), 0.025f, 5, White);
            Rails(k, q, 0.5f, 0.93f, 3, h, 0.24f, 0.016f);
            Fenders(k, q, h, -0.5f, -0.05f, 0.35f);
            side = V(0.35f * B + 0.03f, top - 0.12f, w.at.z + 0.3f * len);
            stern = V(0f, top - 0.02f, w.at.z - 0.5f * len - 0.76f);
        }

        /// <summary>A small passenger ferry: saloon with big windows, sun deck with benches and rails, wheelhouse on top.</summary>
        static void Ferry(MeshKit k, float L, float B, NpcRouteSpec s, out Vector3 mast, out Vector3 side, out Vector3 stern)
        {
            Lines q = Shell(k, L, B, 3f, 0.86f, 0.32f, 0.6f, 0.8f, t => 0.85f + (t > 0f ? 0.35f : 0f) * t * t, s, new Color(0.3f, 0.42f, 0.36f));
            const float h = 0.35f;
            Bulwark(k, q, h, 2f, s.hull, White, s.stripe, DeckGrey);
            float y = q.sheer(0f), len = 0.6f * L, zs = -0.04f * L;
            var w = new House(k, V(0f, y, zs), V(0.8f * B, 2.05f, len), 0.35f, 0.35f, 0.05f, 0.04f, White, White);
            k.Box(V(0f, y + 0.52f, zs - 0.1f), V(0.8f * B + 0.02f, 0.14f, len - 0.9f), s.stripe);
            int n = Mathf.Max(4, Mathf.RoundToInt(len / 1.05f));
            for (int e = -1; e <= 1; e += 2)
                for (int i = 0; i < n; i++)
                    w.Side(e, -0.45f * len + 0.86f * len * (i + 0.5f) / n, 1.3f, 0.86f * len / n - 0.16f, 0.78f, 0.7f);
            for (int i = -1; i <= 1; i++) w.Front(0.88f * i, 1.3f, 0.74f, 0.74f, 0.4f);
            for (int e = -1; e <= 1; e += 2) w.Back(1.1f * e, 1.3f, 0.6f, 0.74f, 0.7f);
            k.Box(w.at + V(0f, 0.95f, -0.5f * len + 0.01f), V(0.85f, 1.85f, 0.04f), s.stripe);
            float top = w.Roof(0.15f, 0.9f, 0.12f, White);
            for (int e = -1; e <= 1; e += 2) k.Tube(V(1.5f * e, y, zs - 0.5f * len - 0.75f), V(1.5f * e, top - 0.08f, zs - 0.5f * len - 0.75f), 0.04f, 6, White);
            // wheelhouse
            float zw = zs + 0.27f * len;
            var c = new House(k, V(0f, top - 0.02f, zw), V(0.48f * B, 1.75f, 1.5f), 0.2f, -0.12f, 0.05f, 0.06f, White, White);
            for (int i = -1; i <= 1; i++) c.Front(0.54f * i, 1.2f, 0.46f, 0.6f, 0f);
            for (int e = -1; e <= 1; e += 2) { c.Side(e, 0.32f, 1.2f, 0.6f, 0.6f, 0f); c.Side(e, -0.38f, 1.2f, 0.5f, 0.6f, 0f); }
            float t2 = c.Roof(0.15f, 0.15f, 0.1f, s.stripe);
            Radar(k, V(0f, t2, zw + 0.3f), 1f);
            k.Tube(V(0f, t2 - 0.04f, zw - 0.35f), V(0f, t2 + 1.5f, zw - 0.35f), 0.045f, 6, White);
            k.Tube(V(-0.5f, t2 + 0.9f, zw - 0.35f), V(0.5f, t2 + 0.9f, zw - 0.35f), 0.025f, 4, White);
            // sun deck: rails, benches, funnel
            float zb = zs - 0.5f * len - 0.75f, zf = zw - 0.85f, wr = 0.4f * B;
            for (int hgt = 1; hgt <= 2; hgt++)
                k.Tube(new[] { V(wr, top + 0.48f * hgt, zf), V(wr, top + 0.48f * hgt, zb), V(-wr, top + 0.48f * hgt, zb), V(-wr, top + 0.48f * hgt, zf) }, hgt == 2 ? 0.028f : 0.016f, 5, White);
            for (int e = -1; e <= 1; e += 2)
                for (int i = 0; i < 6; i++) { float z = Mathf.Lerp(zb, zf, i / 5f); k.Tube(V(e * wr, top - 0.03f, z), V(e * wr, top + 0.96f, z), 0.022f, 4, White); }
            for (int i = 0; i < 3; i++)
                for (int e = -1; e <= 1; e += 2) 
                {
                    Vector3 p = V(0.75f * e, top, Mathf.Lerp(zb + 0.6f, zf - 1.3f, i / 2f));
                    k.Box(p + V(0f, 0.42f, 0f), V(1.1f, 0.05f, 0.42f), Teak);
                    k.Box(p + V(0f, 0.68f, -0.24f), V(1.1f, 0.4f, 0.05f), Teak, Quaternion.Euler(-10f, 0f, 0f));
                    for (int j = -1; j <= 1; j += 2) k.BoxB(p + V(0.45f * j, -0.03f, 0f), V(0.05f, 0.44f, 0.36f), White);
                }
            k.Cabin(V(0f, top - 0.02f, zf - 0.35f), V(0.55f, 1.25f, 0.7f), 0.2f, 0.1f, -0.1f, 0.04f, 0.05f, s.stripe, Dark);
            for (int e = -1; e <= 1; e += 2) { LifeRing(k, V(e * wr, top + 0.5f, zb + 1.2f), V(e, 0f, 0f)); LifeRing(k, c.at + V(e * 0.24f * B, 0.55f, -0.4f), V(e, 0f, 0f)); }
            Rails(k, q, 0.62f, 0.95f, 4, h, 0.55f, 0.025f);
            Fenders(k, q, h, -0.7f, -0.2f, 0.3f);
            mast = V(0f, t2 + 1.58f, zw - 0.35f);
            side = V(0.24f * B + 0.12f, top + 1.75f, zw + 0.2f);
            stern = V(0f, top + 0.05f, zb - 0.2f);
        }

        /// <summary>
        /// A jet ski and its rider. Built without a mast, so it carries what rule 23 d allows a small boat: a white light on a
        /// staff at the stern, seen from ahead as the masthead light and from astern as the stern light, and side lights.
        /// </summary>
        static void JetSki(MeshKit k, float L, float B, NpcRouteSpec s, out Vector3 mast, out Vector3 side, out Vector3 stern)
        {
            Lines q = Shell(k, L, B, 2f, 0.8f, 0.35f, 0.3f, 0.22f, t => 0.3f + (t > 0f ? 0.16f : 0f) * t * t, s, s.stripe, 0.035f);
            float y = q.sheer(0f);
            // bonnet, saddle, handlebar
            k.Cabin(V(0f, y, 0.13f * L), V(0.52f * B, 0.42f, 0.42f * L), 0.2f, 0.62f, 0.05f, 0.14f, 0.09f, s.hull, s.hull);
            k.Cabin(V(0f, y, -0.14f * L), V(0.36f * B, 0.4f, 0.5f * L), 0.12f, 0.02f, 0.1f, 0.05f, 0.08f, s.hull, Dark);
            float zb = 0.1f * L, yb = y + 0.62f;
            k.Tube(V(0f, y + 0.38f, zb + 0.1f), V(0f, yb, zb), 0.04f, 6, Dark);
            k.Tube(new[] { V(-0.36f, yb, zb - 0.08f), V(-0.1f, yb + 0.02f, zb), V(0.1f, yb + 0.02f, zb), V(0.36f, yb, zb - 0.08f) }, 0.02f, 5, Dark);
            // the rider: wetsuit and life vest
            Color suit = new Color(0.08f, 0.1f, 0.15f), vest = new Color(0.85f, 0.12f, 0.1f), skin = new Color(0.78f, 0.57f, 0.44f);
            float ys = y + 0.42f, zr = -0.16f * L;
            Body(k, V(0f, ys, zr), V(0f, ys + 0.52f, zr + 0.14f), 0.15f, 0.19f, vest);
            k.Tube(V(0f, ys + 0.47f, zr + 0.13f), V(0f, ys + 0.6f, zr + 0.17f), 0.052f, 10, skin);
            Ball(k, V(0f, ys + 0.68f, zr + 0.2f), V(0.08f, 0.12f, 0.1f), skin);
            Ball(k, V(0f, ys + 0.72f, zr + 0.18f), V(0.088f, 0.1f, 0.1f), new Color(0.2f, 0.13f, 0.08f));
            for (int e = -1; e <= 1; e += 2)
            {
                k.Tube(new[] { V(0.19f * e, ys + 0.47f, zr + 0.13f), V(0.29f * e, ys + 0.25f, zr + 0.3f), V(0.32f * e, yb + 0.02f, zb - 0.08f) }, 0.045f, 10, suit);
                k.Tube(new[] { V(0.09f * e, ys + 0.03f, zr + 0.02f), V(0.25f * e, ys + 0.02f, zr + 0.42f), V(0.28f * e, y + 0.04f, zr + 0.3f) }, 0.065f, 10, suit);
                k.Tube(V(0.28f * e, y + 0.04f, zr + 0.26f), V(0.28f * e, y + 0.04f, zr + 0.48f), 0.05f, 6, Dark);
            }
            Vector3 staff = V(0f, y + 0.95f, -0.47f * L);
            k.Tube(V(0f, y - 0.02f, -0.44f * L), staff, 0.012f, 4, Steel);
            mast = stern = staff + V(0f, 0.04f, 0f);
            side = V(0.3f * B, y + 0.36f, 0.2f * L);
        }

        /// <summary>A smooth ball with half axes r.</summary>
        static void Ball(MeshKit k, Vector3 c, Vector3 r, Color col)
        {
            var ring = new Vector3[8][];
            for (int i = 0; i < 8; i++)
            {
                float a = Mathf.PI * Mathf.Lerp(0.02f, 0.98f, i / 7f);
                ring[i] = new Vector3[12];
                for (int j = 0; j < 12; j++)
                    ring[i][j] = c + Vector3.Scale(r, V(Mathf.Sin(a) * Mathf.Sin(j * Mathf.PI / 6f), -Mathf.Cos(a), Mathf.Sin(a) * Mathf.Cos(j * Mathf.PI / 6f)));
            }
            k.Loft(ring, new[] { col }, true);
        }

        static void Body(MeshKit k, Vector3 a, Vector3 b, float r0, float r1, Color c)
        {
            float[] u = { 0f, 0.12f, 0.8f, 1f }, r = { 0.6f * r0, r0, r1, 0.45f * r1 };
            var ring = new Vector3[4][];
            for (int i = 0; i < 4; i++)
            {
                ring[i] = new Vector3[12];
                for (int j = 0; j < 12; j++) ring[i][j] = Vector3.Lerp(a, b, u[i]) + V(r[i] * Mathf.Sin(j * Mathf.PI / 6f), 0f, 0.75f * r[i] * Mathf.Cos(j * Mathf.PI / 6f));
            }
            k.Loft(ring, new[] { c }, true, true, true);
        }

        // ------------------------------------------------------------------ the committee boat

        /// <summary>A 10 m motor launch at anchor, bow along +z, waterline at y 0: wheelhouse, open working deck aft, signal mast to 7.1 m.</summary>
        public static void CommitteeBoat(Transform t, int seed, Color stripe)
        {
            var lamps = new LampKit();
            var k = new MeshKit(seed) { jitter = 0.015f, surface = Surface.Gloss, lamps = lamps };
            const float L = 9.9f, B = 3.1f, h = 0.42f;
            var q = new Lines { L = L, B = B, full = 2.7f, transom = 0.86f, sheer = u => 0.72f + (u > 0f ? 0.42f : 0.04f) * u * u };
            k.Hull(L, B, q.sheer, 0.65f, q.full, q.transom, 0.4f, 0.8f, White, stripe, stripe, Bottom, Teak, 22, 0f);
            Bulwark(k, q, h, 0.42f, White, White, Teak, DeckGrey);

            float y = q.sheer(0f);
            var w = new House(k, V(0f, y, 0.75f), V(2.25f, 2.1f, 2.9f), 0.25f, 0.4f, 0.05f, 0.07f, White, White);
            k.Cabin(V(0f, q.sheer(0.5f) + h - 0.04f, 2.65f), V(1.6f, 0.36f, 1.5f), 0.35f, 0.45f, 0f, 0.1f, 0.06f, White, White);    // fore cabin
            for (int i = -1; i <= 1; i++) w.Front(0.6f * i, 1.5f, 0.52f, 0.66f, 0f);
            for (int e = -1; e <= 1; e += 2)
            {
                w.Side(e, 0.62f, 1.5f, 0.7f, 0.62f, 0f);
                w.Side(e, -0.2f, 1.5f, 0.68f, 0.62f, 0.6f);
                w.Side(e, -0.98f, 1.5f, 0.62f, 0.62f, 0.6f);
                LifeRing(k, w.at + V(e * 1.11f, 0.85f, -0.8f), V(e, 0f, 0f));
            }
            w.Back(-0.55f, 1.5f, 0.6f, 0.6f, 0.6f);
            k.Box(w.at + V(0.45f, 0.95f, -1.44f), V(0.7f, 1.85f, 0.04f), Teak * 0.8f);
            float top = w.Roof(0.2f, 0.9f, 0.1f, White);
            for (int e = -1; e <= 1; e += 2) k.Tube(V(0.95f * e, y, -1.45f), V(0.95f * e, top - 0.08f, -1.45f), 0.03f, 6, Steel);
            Radar(k, V(-0.55f, top, 1.1f), 0.9f);

            // signal mast with its yard, stayed to the roof
            k.Tube(V(0f, top - 0.05f, 0.4f), V(0f, 7.1f, 0.4f), 0.045f, 7, Steel);
            k.Tube(V(-1.3f, 6f, 0.4f), V(1.3f, 6f, 0.4f), 0.022f, 5, Steel);
            for (int e = -1; e <= 1; e += 2)
            {
                k.Tube(V(0f, 6.9f, 0.4f), V(1.05f * e, top - 0.03f, -0.4f), 0.007f, 3, Dark);
                k.Tube(V(1.2f * e, 6f, 0.4f), V(1.05f * e, top - 0.03f, 0.2f), 0.005f, 3, White);
            }

            // working deck: engine box, bench, table; a windlass and anchor cable forward
            float ya = q.sheer(-0.6f);
            k.Cabin(V(0f, ya, -2.7f), V(1.2f, 0.5f, 1.1f), 0.1f, 0f, 0f, 0f, 0.05f, White, Teak);
            Seat(k, V(0f, q.sheer(-0.9f), -4.35f), 2f, 0.5f, Cushion);
            Rails(k, q, 0.3f, 0.95f, 6, h, 0.5f, 0.02f);
            Rails(k, q, -0.96f, -0.35f, 4, h, 0.4f, 0.02f);
            float yb = q.sheer(0.86f) + h;
            k.Frustum(V(0f, yb, 4.15f), 0.13f, 0.1f, 0.24f, 8, Dark);
            k.Tube(new[] { V(0f, yb + 0.14f, 4.2f), V(0f, yb + 0.12f, 4.98f), V(0f, -0.6f, 6.1f) }, 0.018f, 4, Steel * 0.7f);
            Fenders(k, q, h, -0.55f, 0f, 0.4f);
            k.Emit("Hull", t, Vector3.zero);
            lamps.Emit(t);
        }
    }

    /// <summary>A line pulled tight from its own origin to a point on something that moves (the mainsheet).</summary>
    [DefaultExecutionOrder(100)]
    public class TautLine : MonoBehaviour
    {
        public Transform end;
        public Vector3 endLocal;

        void LateUpdate()
        {
            if (end == null) return;
            Transform p = transform.parent;
            Vector3 d = p.InverseTransformPoint(end.TransformPoint(endLocal)) - transform.localPosition;
            if (d.sqrMagnitude < 1e-6f) return;
            transform.localRotation = Quaternion.LookRotation(d, Mathf.Abs(d.normalized.y) > 0.99f ? Vector3.forward : Vector3.up);
            transform.localScale = new Vector3(1f, 1f, d.magnitude);
        }
    }

    /// <summary>Turns a masthead vane into the boat's apparent wind.</summary>
    [DefaultExecutionOrder(100)]
    public class MastheadVane : MonoBehaviour
    {
        public Sailboat boat;

        void LateUpdate()
        {
            if (boat != null) transform.localRotation = Quaternion.Euler(0f, boat.ApparentWindAngleDeg, 0f);
        }
    }
}
