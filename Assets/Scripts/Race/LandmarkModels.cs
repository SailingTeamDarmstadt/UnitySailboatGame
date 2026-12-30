using System.Collections.Generic;
using UnityEngine;

namespace SailSim
{
    /// <summary>
    /// The procedural models of the landmarks (LandmarkSpec): one vertex-coloured mesh per landmark, colliders on the
    /// parts boats can hit, small scripts only where something moves (moored boats swinging to the wind, turbine rotors).
    /// Part types per kind are listed with each builder; the generator (MapGenerator.Landmarks) writes them.
    /// </summary>
    static partial class LandmarkModels
    {
        static Material s_material;

        public static Material Material()
        {
            if (s_material != null) return s_material;
            Shader sh = Shader.Find("SailSim/Landmark");
            if (sh == null) sh = Shader.Find("Standard");
            s_material = new Material(sh) { name = "SailSimLandmark" };
            if (s_material.HasProperty("_Glossiness")) s_material.SetFloat("_Glossiness", 0.18f);
            return s_material;
        }

        // shared colours
        static readonly Color Concrete = new Color(0.62f, 0.61f, 0.58f);
        static readonly Color DarkWood = new Color(0.27f, 0.21f, 0.15f);
        static readonly Color Wood = new Color(0.52f, 0.41f, 0.29f);
        static readonly Color Window = new Color(0.1f, 0.12f, 0.15f);
        static readonly Color Lit = new Color(0.98f, 0.92f, 0.62f);
        static readonly Color White = new Color(0.93f, 0.93f, 0.91f);
        static readonly Color Black = new Color(0.08f, 0.08f, 0.09f);
        static readonly Color Pipe = new Color(0.07f, 0.07f, 0.08f);
        static readonly Color Galv = new Color(0.66f, 0.68f, 0.7f);
        static readonly Color Stone = new Color(0.5f, 0.48f, 0.45f);
        static readonly Color Antifouling = new Color(0.55f, 0.12f, 0.1f);

        public static void Build(LandmarkSpec s, Transform root)
        {
            var go = new GameObject(LandmarkBuilder.KindName(s.kind) + "_" + s.id);
            go.transform.SetParent(root, false);
            go.transform.position = new Vector3(s.x, 0f, s.z);
            var kit = new MeshKit(s.seed) { lamps = new LampKit() };   // the windows light up on their own
            switch (s.kind)
            {
                case LandmarkKind.Lighthouse: Lighthouse(s, kit); break;
                case LandmarkKind.Beacon: Beacon(s, kit); break;
                case LandmarkKind.Pier: Pier(s, kit); break;
                case LandmarkKind.Marina: Marina(s, kit); break;
                case LandmarkKind.Breakwater: Breakwater(s, kit); break;
                case LandmarkKind.FishFarm: FishFarm(s, kit); break;
                case LandmarkKind.MooredBoat: MooredBoat(s, go.transform); return;
                case LandmarkKind.Village:
                case LandmarkKind.House:
                case LandmarkKind.Boathouse:
                case LandmarkKind.BeachHuts: Buildings(s, kit); break;
                case LandmarkKind.Church: Church(s, kit); break;
                case LandmarkKind.Bridge: Bridge(s, kit); break;
                case LandmarkKind.WindTurbine: Turbine(s, kit, go.transform); break;
                case LandmarkKind.CargoShip: Ship(s, kit); break;
            }
            if (s.kind == LandmarkKind.Bridge) BridgeBoards(s, kit);
            kit.Emit("Mesh", go.transform, Vector3.zero);
            AddLamps(s, kit.lamps, go.transform);
            Colliders(s, go.transform);
        }

        /// <summary>Box and capsule colliders on the solid parts, the hull's own outline for boats in a marina (static: they never move).</summary>
        static void Colliders(LandmarkSpec s, Transform t)
        {
            int i = 0;
            foreach (LandmarkPart p in s.parts)
            {
                if (!p.solid) continue;
                var c = new GameObject("Solid" + (i++));
                c.transform.SetParent(t, false);
                float top = Mathf.Max(2.5f, p.y + 1f);
                c.transform.localPosition = new Vector3(p.x - s.x, 0.5f * (top - 3f), p.z - s.z);
                c.transform.localRotation = Quaternion.Euler(0f, p.heading, 0f);
                if (s.kind == LandmarkKind.Marina && p.type >= 2)
                {
                    float h = 0.5f * (top + 3f);
                    var mc = c.AddComponent<MeshCollider>();
                    mc.convex = true;
                    mc.sharedMesh = Prism(SmallBoatDeck(p.length, SmallBoatBeam(p.length, p.type == 2)), -h, h);
                }
                else if (p.round)
                {
                    var cc = c.AddComponent<CapsuleCollider>();
                    cc.radius = 0.5f * p.width;
                    cc.height = Mathf.Max(top + 3f, p.width + 0.1f);
                }
                else c.AddComponent<BoxCollider>().size = new Vector3(p.width, top + 3f, p.length);
            }
        }

        static Vector3 Local(LandmarkSpec s, LandmarkPart p) { return new Vector3(p.x - s.x, p.y, p.z - s.z); }

        // ------------------------------------------------------------------ towers

        /// <summary>Part 0: the tower (y ground, height tower height, width base diameter); part 1: the keeper's house.
        /// Variants: 0 white with accent bands, 1 accent and white stripes, 2 black and white stripes, 3 white with an accent
        /// top, 4 stone tower, 5 small accent iron tower.</summary>
        static void Lighthouse(LandmarkSpec s, MeshKit k)
        {
            LandmarkPart p = s.parts[0];
            k.Frame(Local(s, p), 0f);
            float H = p.height, rb = 0.5f * p.width, rt = rb * (s.variant == 5 ? 0.85f : 0.62f);
            int sides = s.variant == 4 ? 8 : 16;
            Color white = s.variant == 4 ? s.main : White;
            k.Frustum(new Vector3(0f, -3f, 0f), rb * 1.35f, rb * 1.3f, 3.6f, sides, s.variant == 4 ? Stone * 0.9f : Concrete);
            int bands = s.variant == 1 || s.variant == 2 ? 5 + (s.seed & 1) * 2 : s.variant == 0 ? 7 : 1;
            float y0 = 0.6f, y1 = H;
            if (s.variant == 4) k.surface = Surface.Stone;
            for (int b = 0; b < bands; b++)
            {
                float a0 = b / (float)bands, a1 = (b + 1) / (float)bands;
                Color c = white;
                if (s.variant == 0) c = b % 2 == 1 ? s.accent : White;
                else if (s.variant == 1) c = b % 2 == 0 ? s.accent : White;
                else if (s.variant == 2) c = b % 2 == 0 ? Black : White;
                else if (s.variant == 5) c = s.accent;
                k.Frustum(new Vector3(0f, Mathf.Lerp(y0, y1, a0), 0f), Mathf.Lerp(rb, rt, a0), Mathf.Lerp(rb, rt, a1), (y1 - y0) / bands, sides, c, false);
            }
            if (s.variant == 3)   // the top quarter in the accent colour
                k.Frustum(new Vector3(0f, H * 0.8f, 0f), Mathf.Lerp(rb, rt, 0.8f) + 0.02f, rt + 0.02f, H * 0.2f, sides, s.accent, false);
            // windows up the stair, turning round the tower, each lit or not; the door at its foot
            for (int w = 1; w < 7; w++)
            {
                float y = 1f + (H - 2f) * w / 7f;
                Vector3 d = Quaternion.Euler(0f, 137f * w, 0f) * Vector3.forward;
                k.Window(d * (Mathf.Lerp(rb, rt, (y - 0.6f) / (H - 0.6f)) * (sides == 8 ? 0.94f : 0.99f)) + Vector3.up * y, d, Vector3.up, 0.6f, 1f, White, 0.55f, 1, 2);
            }
            k.surface = Surface.Boards;
            k.Box(new Vector3(0f, 1.55f, rb * 0.97f), new Vector3(1f, 2.1f, 0.25f), DarkWood);
            k.surface = Surface.Plain;
            k.Box(new Vector3(0f, 2.72f, rb * 0.97f + 0.15f), new Vector3(1.4f, 0.14f, 0.7f), Concrete);
            Color top = s.variant == 2 || s.variant == 4 ? Black : s.variant == 5 ? White : s.accent;
            if (s.variant == 0) top = s.accent;
            k.Frustum(new Vector3(0f, H, 0f), rt * 1.5f, rt * 1.5f, 0.35f, sides, Black, true, true);   // gallery
            k.Frustum(new Vector3(0f, H - 0.7f, 0f), rt * 1.02f, rt * 1.45f, 0.7f, sides, white * 0.92f, false);     // corbel under it
            for (int i = 0; i < 16; i++)
            {
                Vector3 d = Quaternion.Euler(0f, 22.5f * i, 0f) * Vector3.forward * rt * 1.43f;
                k.Tube(d + Vector3.up * (H + 0.35f), d + Vector3.up * (H + 1.4f), 0.03f, 4, Black);
            }
            k.Torus(new Vector3(0f, H + 0.85f, 0f), rt * 1.43f, 0.025f, 24, 3, Black);
            k.Torus(new Vector3(0f, H + 1.4f, 0f), rt * 1.43f, 0.04f, 24, 4, Black);
            k.Frustum(new Vector3(0f, H + 0.35f, 0f), rt * 0.8f, rt * 0.8f, 0.5f, 16, top, false);
            // the lantern: glass between bars, a domed roof with its vent and lightning rod
            k.surface = Surface.Glass;
            k.Frustum(new Vector3(0f, H + 0.85f, 0f), rt * 0.76f, rt * 0.76f, 1.8f, 16, new Color(0.62f, 0.68f, 0.64f), false);
            k.surface = Surface.Plain;
            for (int i = 0; i < 8; i++)
            {
                Vector3 d = Quaternion.Euler(0f, 45f * i, 0f) * Vector3.forward * rt * 0.77f, e = Quaternion.Euler(0f, 45f * i + 45f, 0f) * Vector3.forward * rt * 0.77f;
                k.Tube(d + Vector3.up * (H + 0.85f), e + Vector3.up * (H + 2.65f), 0.03f, 4, top);
                k.Tube(e + Vector3.up * (H + 0.85f), d + Vector3.up * (H + 2.65f), 0.03f, 4, top);
            }
            k.surface = Surface.Gloss;
            k.Frustum(new Vector3(0f, H + 2.6f, 0f), rt * 0.95f, rt * 0.95f, 0.12f, 16, top, false, true);
            float dome = 0.62f * rt + 0.4f;
            for (int i = 0; i < 5; i++)
            {
                float a0 = 0.5f * Mathf.PI * i / 5f, a1 = 0.5f * Mathf.PI * (i + 1) / 5f;
                k.Frustum(new Vector3(0f, H + 2.72f + dome * Mathf.Sin(a0), 0f), rt * 0.93f * Mathf.Cos(a0), Mathf.Max(0.02f, rt * 0.93f * Mathf.Cos(a1)), dome * (Mathf.Sin(a1) - Mathf.Sin(a0)), 16, top, false);
            }
            k.Ball(new Vector3(0f, H + 2.85f + dome, 0f), 0.22f, top);
            k.Tube(new Vector3(0f, H + 2.85f + dome, 0f), new Vector3(0f, H + 4.5f + 0.2f * dome, 0f), 0.025f, 4, Black);
            k.surface = Surface.Plain;
            if (s.parts.Length > 1) House(k, s, s.parts[1], s.variant == 4 ? s.main : White, new Color(0.62f, 0.2f, 0.15f), 0);
        }

        /// <summary>Part 0: the beacon (y base, height its top, width base diameter): a concrete foot and a painted mast.</summary>
        static void Beacon(LandmarkSpec s, MeshKit k)
        {
            LandmarkPart p = s.parts[0];
            k.Frame(Local(s, p), 0f);
            float rb = 0.5f * p.width, foot = Mathf.Min(3f, p.height * 0.35f);
            k.Frustum(new Vector3(0f, -4f, 0f), rb * 1.15f, rb * 0.85f, 4f + foot, 10, Concrete);
            float h = p.height - foot;
            int bands = 3;
            for (int b = 0; b < bands; b++)
                k.Frustum(new Vector3(0f, foot + h * b / bands, 0f), rb * 0.45f, rb * 0.42f, h / bands, 10, b % 2 == 0 ? s.main : s.accent, false);
            k.Frustum(new Vector3(0f, p.height, 0f), rb * 0.7f, rb * 0.7f, 0.15f, 10, Black, true, true);
            k.Frustum(new Vector3(0f, p.height + 0.15f, 0f), 0.3f, 0.3f, 0.6f, 8, Lit);
            k.Frustum(new Vector3(0f, p.height + 0.75f, 0f), 0.4f, 0.05f, 0.5f, 8, s.main);
        }

        // ------------------------------------------------------------------ on the water

        /// <summary>Part types: 0 deck (y deck top, length along heading, width), 1 T head (same), 2 small sail boat, 3 small
        /// motor boat (length, heading). Variant 0 timber, 1 concrete; railings on half.</summary>
        static void Pier(LandmarkSpec s, MeshKit k)
        {
            Color deck = s.variant == 1 ? Concrete : Wood;
            Color pile = s.variant == 1 ? Concrete * 0.85f : DarkWood;
            bool rail = (s.seed & 2) != 0;
            foreach (LandmarkPart p in s.parts)
            {
                if (p.type >= 2) { k.Frame(Local(s, p), p.heading); SmallBoat(k, p.length, p.type == 2, s.seed + (int)(p.x * 7f), 0); continue; }
                k.Frame(Local(s, p), p.heading);
                float L = p.length, W = p.width, y = 0f;
                if (s.variant != 1) k.surface = Surface.Boards;     // laid across the pier
                k.BoxB(new Vector3(0f, y - 0.3f, 0f), new Vector3(W, 0.3f, L), deck);
                k.surface = Surface.Plain;
                k.BoxB(new Vector3(-0.4f * W, y - 0.75f, 0f), new Vector3(0.25f, 0.45f, L), pile);
                k.BoxB(new Vector3(0.4f * W, y - 0.75f, 0f), new Vector3(0.25f, 0.45f, L), pile);
                float step = s.variant == 1 ? 7f : 4.5f;
                int n = Mathf.Max(2, Mathf.RoundToInt(L / step) + 1);
                for (int i = 0; i < n; i++)
                {
                    float z = -0.5f * L + 0.4f + (L - 0.8f) * i / (n - 1);
                    float r = s.variant == 1 ? 0.35f : 0.17f;
                    k.Frustum(new Vector3(-0.42f * W, -4f - p.y, z), r, r, 4f + p.y - 0.3f, 6, pile, false);
                    k.Frustum(new Vector3(0.42f * W, -4f - p.y, z), r, r, 4f + p.y - 0.3f, 6, pile, false);
                    if (rail && i % 2 == 0)
                    {
                        k.BoxB(new Vector3(-0.47f * W, y, z), new Vector3(0.1f, 1f, 0.1f), pile);
                        k.BoxB(new Vector3(0.47f * W, y, z), new Vector3(0.1f, 1f, 0.1f), pile);
                    }
                }
                if (rail)
                {
                    k.Box(new Vector3(-0.47f * W, y + 1f, 0f), new Vector3(0.08f, 0.1f, L), deck);
                    k.Box(new Vector3(0.47f * W, y + 1f, 0f), new Vector3(0.08f, 0.1f, L), deck);
                }
                if (p.type == 1)   // lamp posts on the head
                {
                    k.Frustum(new Vector3(0.4f * W, y, 0f), 0.06f, 0.05f, 3.2f, 5, Black);
                    k.Ball(new Vector3(0.4f * W, y + 3.3f, 0f), 0.2f, Lit);
                }
            }
        }

        /// <summary>Part types: 0 main pontoon, 1 finger, 2 sail boat in a berth, 3 motor boat (y 0: afloat). Piles at the
        /// main pontoon's corners.</summary>
        static void Marina(LandmarkSpec s, MeshKit k)
        {
            Color top = s.variant == 1 ? Wood : Concrete * 1.08f;
            int b = 0;
            foreach (LandmarkPart p in s.parts)
            {
                if (p.type == 9) continue;   // footprint only
                k.Frame(Local(s, p), p.heading);
                if (p.type >= 2) { SmallBoat(k, p.length, p.type == 2, s.seed + 31 * (b++), 1); continue; }
                if (s.variant == 1) k.surface = Surface.Boards;
                k.BoxB(new Vector3(0f, -0.25f, 0f), new Vector3(p.width, 0.6f, p.length), top);
                k.surface = Surface.Plain;
                if (p.type == 0)
                {
                    int n = Mathf.Max(2, Mathf.RoundToInt(p.length / 20f) + 1);
                    for (int i = 0; i < n; i++)
                    {
                        float z = -0.5f * p.length + p.length * i / (n - 1);
                        k.Frustum(new Vector3(0.5f * p.width + 0.3f, -3f, z), 0.25f, 0.25f, 6.5f, 6, Galv);
                    }
                }
            }
        }

        /// <summary>Part types: 0 rubble segment (y crest height, length, width base), 1 light at the end (y crest, height).</summary>
        static void Breakwater(LandmarkSpec s, MeshKit k)
        {
            Color rock = s.main;
            foreach (LandmarkPart p in s.parts)
            {
                if (p.type == 9) continue;   // footprint only
                k.Frame(Local(s, p) - new Vector3(0f, p.y, 0f), p.heading);
                if (p.type == 1)
                {
                    k.Frustum(new Vector3(0f, p.y, 0f), 1.3f, 1.3f, 0.6f, 10, Concrete);
                    float h = p.height;
                    k.Frustum(new Vector3(0f, p.y + 0.6f, 0f), 0.9f, 0.7f, h * 0.5f, 10, s.accent, false);
                    k.Frustum(new Vector3(0f, p.y + 0.6f + h * 0.5f, 0f), 0.7f, 0.6f, h * 0.2f, 10, White, false);
                    k.Frustum(new Vector3(0f, p.y + 0.6f + h * 0.7f, 0f), 0.6f, 0.55f, h * 0.3f, 10, s.accent, true);
                    k.Frustum(new Vector3(0f, p.y + 0.6f + h, 0f), 0.35f, 0.35f, 0.7f, 8, Lit);
                    k.Frustum(new Vector3(0f, p.y + 1.3f + h, 0f), 0.45f, 0.05f, 0.5f, 8, s.accent);
                    continue;
                }
                float L = p.length, Wb = p.width, crest = p.y, Wt = Mathf.Max(3f, 0.32f * Wb);
                float nose = 0.5f * (Wb - Wt);
                var top = new[] { new Vector2(-0.5f * Wt, 0.5f * L), new Vector2(0.5f * Wt, 0.5f * L), new Vector2(0.5f * Wt, -0.5f * L), new Vector2(-0.5f * Wt, -0.5f * L) };
                var bot = new[] { new Vector2(-0.5f * Wb, 0.5f * L + nose), new Vector2(0.5f * Wb, 0.5f * L + nose), new Vector2(0.5f * Wb, -0.5f * L - nose), new Vector2(-0.5f * Wb, -0.5f * L - nose) };
                k.Extrude(top, crest, bot, -4f, rock, rock * 1.05f, false);
                if ((s.seed & 1) == 0) k.BoxB(new Vector3(0f, crest - 0.2f, 0f), new Vector3(Wt * 0.7f, 0.5f, L), Concrete);
                // armour stones on the slopes round the waterline
                int n = Mathf.RoundToInt(L * 0.9f);
                for (int i = 0; i < n; i++)
                {
                    float z = k.Rand(-0.5f, 0.5f) * (L + nose);
                    float side = k.Rand(0f, 1f) < 0.5f ? -1f : 1f;
                    float t = k.Rand(0.15f, 0.9f);                     // up the slope
                    float y = Mathf.Lerp(-1.2f, crest, t);
                    float x = side * Mathf.Lerp(0.5f * Wb - 0.6f, 0.5f * Wt, (y + 4f) / (crest + 4f));
                    float sz = k.Rand(1.1f, 2.3f);
                    k.Rock(new Vector3(x, y, z), new Vector3(sz, sz * 0.8f, sz * 1.1f), rock * k.Rand(0.8f, 1.12f), k.Rand(0f, 360f));
                }
            }
        }

        /// <summary>Part types: 0 ring pen (round, width diameter), 1 feed barge (length, width), 2 square pen, 3 walkway.</summary>
        static void FishFarm(LandmarkSpec s, MeshKit k)
        {
            foreach (LandmarkPart p in s.parts)
            {
                k.Frame(Local(s, p), p.heading);
                switch (p.type)
                {
                    case 0:
                    {
                        float R = 0.5f * p.width;
                        k.Torus(new Vector3(0f, 0.2f, 0f), R, 0.32f, 28, 5, Pipe);
                        k.Torus(new Vector3(0f, 0.2f, 0f), R + 0.75f, 0.32f, 28, 5, Pipe);
                        k.Torus(new Vector3(0f, 1.1f, 0f), R + 0.1f, 0.06f, 28, 3, Pipe);
                        for (int i = 0; i < 14; i++)
                        {
                            Vector3 d = new Vector3(Mathf.Sin(i * Mathf.PI / 7f), 0f, Mathf.Cos(i * Mathf.PI / 7f));
                            k.BoxB(d * (R + 0.1f) + new Vector3(0f, 0.2f, 0f), new Vector3(0.12f, 0.95f, 0.12f), Pipe);
                        }
                        // the net's top edge and its bird net pole
                        k.Frustum(new Vector3(0f, 0.05f, 0f), R - 0.2f, R - 0.2f, 1.25f, 28, new Color(0.1f, 0.11f, 0.1f), false);
                        k.Frustum(new Vector3(0f, -0.5f, 0f), 0.15f, 0.1f, 0.5f * R + 3f, 6, Galv);
                        break;
                    }
                    case 1:
                    {
                        float L = p.length, W = p.width;
                        Barge(k, s, L, W);
                        break;
                    }
                    case 2:
                    case 3:
                    {
                        float L = p.length, W = p.width;
                        if (p.type == 3) { k.BoxB(new Vector3(0f, -0.3f, 0f), new Vector3(W, 0.7f, L), Galv); break; }
                        float b = 1.2f;
                        k.BoxB(new Vector3(-0.5f * (W - b), -0.3f, 0f), new Vector3(b, 0.7f, L), Galv);
                        k.BoxB(new Vector3(0.5f * (W - b), -0.3f, 0f), new Vector3(b, 0.7f, L), Galv);
                        k.BoxB(new Vector3(0f, -0.3f, -0.5f * (L - b)), new Vector3(W, 0.7f, b), Galv);
                        k.BoxB(new Vector3(0f, -0.3f, 0.5f * (L - b)), new Vector3(W, 0.7f, b), Galv);
                        k.Box(new Vector3(-0.5f * W + 0.1f, 1.4f, 0f), new Vector3(0.06f, 0.06f, L), Galv);
                        k.Box(new Vector3(0.5f * W - 0.1f, 1.4f, 0f), new Vector3(0.06f, 0.06f, L), Galv);
                        k.Box(new Vector3(0f, 1.4f, -0.5f * L + 0.1f), new Vector3(W, 0.06f, 0.06f), Galv);
                        k.Box(new Vector3(0f, 1.4f, 0.5f * L - 0.1f), new Vector3(W, 0.06f, 0.06f), Galv);
                        for (int i = 0; i < 4; i++)
                            k.BoxB(new Vector3((i % 2 - 0.5f) * (W - 0.2f), 0.4f, ((i / 2) - 0.5f) * (L - 0.2f)), new Vector3(0.08f, 1f, 0.08f), Galv);
                        // the net hung inside the frame, its top edge above the water
                        Color net = new Color(0.1f, 0.11f, 0.1f);
                        k.BoxB(new Vector3(-0.5f * W + b + 0.05f, 0f, 0f), new Vector3(0.05f, 1.1f, L - 2f * b), net);
                        k.BoxB(new Vector3(0.5f * W - b - 0.05f, 0f, 0f), new Vector3(0.05f, 1.1f, L - 2f * b), net);
                        k.BoxB(new Vector3(0f, 0f, -0.5f * L + b + 0.05f), new Vector3(W - 2f * b, 1.1f, 0.05f), net);
                        k.BoxB(new Vector3(0f, 0f, 0.5f * L - b - 0.05f), new Vector3(W - 2f * b, 1.1f, 0.05f), net);
                        break;
                    }
                }
            }
        }

        // ------------------------------------------------------------------ on land

        static readonly Color[] RoofColours =
        {
            new Color(0.58f, 0.22f, 0.16f), new Color(0.48f, 0.2f, 0.15f), new Color(0.24f, 0.25f, 0.27f), new Color(0.14f, 0.14f, 0.15f),
            new Color(0.4f, 0.3f, 0.22f),
        };

        /// <summary>Village, house, boathouse, beach huts: every part a building (type 0 house, 1 boathouse, 2 beach hut);
        /// y ground, length along the ridge, width, height of the walls. Wall colours: part 0 from main, others from the seed.</summary>
        static void Buildings(LandmarkSpec s, MeshKit k)
        {
            var r = new SmallRng((uint)s.seed ^ 0x405Eu);
            for (int i = 0; i < s.parts.Length; i++)
            {
                LandmarkPart p = s.parts[i];
                Color wall = i == 0 ? s.main : WallColour(ref r, s.kind == LandmarkKind.BeachHuts);
                Color roof = i == 0 ? s.accent : RoofColours[(int)(r.Next01() * RoofColours.Length) % RoofColours.Length];
                if (s.kind == LandmarkKind.BeachHuts) roof = i % 3 == 0 ? White : wall * 0.8f;
                House(k, s, p, wall, roof, p.type);
            }
        }

        static readonly Color[] Walls =
        {
            new Color(0.93f, 0.92f, 0.88f), new Color(0.92f, 0.86f, 0.7f), new Color(0.55f, 0.16f, 0.12f), new Color(0.85f, 0.7f, 0.35f),
            new Color(0.62f, 0.7f, 0.75f), new Color(0.72f, 0.7f, 0.66f), new Color(0.93f, 0.92f, 0.88f), new Color(0.6f, 0.45f, 0.32f),
        };
        static readonly Color[] HutWalls =
        {
            new Color(0.9f, 0.2f, 0.18f), new Color(0.2f, 0.45f, 0.8f), new Color(0.95f, 0.8f, 0.2f), new Color(0.3f, 0.7f, 0.45f),
            new Color(0.95f, 0.95f, 0.93f), new Color(0.95f, 0.55f, 0.65f), new Color(0.4f, 0.75f, 0.85f),
        };

        static Color WallColour(ref SmallRng r, bool hut)
        {
            Color[] a = hut ? HutWalls : Walls;
            return a[(int)(r.Next01() * a.Length) % a.Length];
        }

        // ------------------------------------------------------------------ the river

        /// <summary>Part types: 0 deck span (y deck top, length across the river, width), 1 pier in the water (round, solid),
        /// 2 approach ramp (y at the deck end, height at the far end, length), 3 abutment on land. Variant 1: steel trusses.</summary>
        static void Bridge(LandmarkSpec s, MeshKit k)
        {
            Color c = s.main;
            foreach (LandmarkPart p in s.parts)
            {
                k.Frame(new Vector3(p.x - s.x, 0f, p.z - s.z), p.heading);
                switch (p.type)
                {
                    case 0:
                    {
                        float y = p.y, L = p.length, W = p.width;
                        k.BoxB(new Vector3(0f, y - 1.6f, 0f), new Vector3(W, 1.6f, L), c);
                        k.BoxB(new Vector3(-0.5f * W + 0.2f, y, 0f), new Vector3(0.4f, 1.1f, L), c * 1.05f);
                        k.BoxB(new Vector3(0.5f * W - 0.2f, y, 0f), new Vector3(0.4f, 1.1f, L), c * 1.05f);
                        if (s.variant == 1)
                        {
                            int n = Mathf.Max(2, Mathf.RoundToInt(L / 9f));
                            float th = 6f;
                            for (int side = -1; side <= 1; side += 2)
                            {
                                float x = side * (0.5f * W + 0.2f);
                                k.Box(new Vector3(x, y + th, 0f), new Vector3(0.4f, 0.5f, L), s.accent);
                                for (int i = 0; i <= n; i++)
                                {
                                    float z0 = -0.5f * L + L * i / n;
                                    k.Beam(new Vector3(x, y, z0), new Vector3(x, y + th, z0), 0.35f, 0.35f, s.accent);
                                    if (i < n)
                                    {
                                        float z1 = -0.5f * L + L * (i + 1) / n;
                                        if (i % 2 == 0) k.Beam(new Vector3(x, y, z0), new Vector3(x, y + th, z1), 0.3f, 0.3f, s.accent);
                                        else k.Beam(new Vector3(x, y + th, z0), new Vector3(x, y, z1), 0.3f, 0.3f, s.accent);
                                    }
                                }
                            }
                        }
                        // lamp posts
                        for (float z = -0.5f * L + 10f; z < 0.5f * L; z += 22f)
                        {
                            k.Frustum(new Vector3(0.5f * W - 0.5f, y, z), 0.07f, 0.05f, 5f, 5, Black);
                            k.Box(new Vector3(0.5f * W - 1f, y + 5f, z), new Vector3(1f, 0.15f, 0.25f), Black);
                        }
                        break;
                    }
                    case 1:
                        k.Frustum(new Vector3(0f, -5f, 0f), 0.5f * p.width, 0.45f * p.width, p.y + 5f - 1.6f, 10, c * 0.9f, false);
                        k.BoxB(new Vector3(0f, p.y - 2.4f, 0f), new Vector3(p.width * 1.2f, 0.8f, p.width * 0.9f), c * 0.9f);
                        break;
                    case 2:
                    {
                        Vector3 a = new Vector3(0f, p.y - 0.8f, 0.5f * p.length), b = new Vector3(0f, p.height - 0.8f, -0.5f * p.length);
                        k.Beam(a, b, p.width, 1.6f, c);
                        k.Beam(a + new Vector3(-0.5f * p.width + 0.2f, 1.35f, 0f), b + new Vector3(-0.5f * p.width + 0.2f, 1.35f, 0f), 0.4f, 1.1f, c * 1.05f);
                        k.Beam(a + new Vector3(0.5f * p.width - 0.2f, 1.35f, 0f), b + new Vector3(0.5f * p.width - 0.2f, 1.35f, 0f), 0.4f, 1.1f, c * 1.05f);
                        // supports down to the ground
                        for (int i = 1; i < 4; i++)
                        {
                            Vector3 q = Vector3.Lerp(a, b, i / 4f);
                            k.BoxB(new Vector3(0f, -6f, q.z), new Vector3(p.width * 0.7f, q.y - 0.8f + 6f, 1.2f), c * 0.9f);
                        }
                        // the landward end on walled fill, down into the ground whichever way it slopes
                        k.surface = Surface.Stone;
                        for (int i = 0; i < 8; i++)
                        {
                            Vector3 q = Vector3.Lerp(b, a, (i + 0.5f) * 0.045f);
                            k.BoxB(new Vector3(0f, -6f, q.z - (i == 0 ? 0.4f : 0f)), new Vector3(p.width + 0.5f, q.y + 6f, 0.046f * p.length + (i == 0 ? 0.8f : 0f)), c * 0.8f);
                        }
                        k.surface = Surface.Plain;
                        break;
                    }
                    case 3:
                        k.BoxB(new Vector3(0f, -4f, 0f), new Vector3(p.width, p.y + 4f - 1.6f, p.length), c * 0.88f);
                        break;
                }
            }
        }

        // ------------------------------------------------------------------ far out

        /// <summary>Part 0: the tower (round, width its foot's diameter; height hub height, length rotor diameter, heading
        /// the way the rotor faces).</summary>
        static void Turbine(LandmarkSpec s, MeshKit k, Transform t)
        {
            LandmarkPart p = s.parts[0];
            float hub = p.height, R = 0.5f * p.length;
            k.Frame(Vector3.zero, p.heading);
            k.Frustum(new Vector3(0f, -4f, 0f), 3.3f, 3.2f, 20f, 16, new Color(0.95f, 0.78f, 0.1f), false);
            k.Frustum(new Vector3(0f, 16f, 0f), 6f, 6f, 0.5f, 16, Galv, true, true);
            k.Frustum(new Vector3(0f, 16.5f, 0f), 2.7f, 1.7f, hub - 18.5f, 16, White);
            k.surface = Surface.Gloss;
            k.Cabin(new Vector3(0f, hub - 2.2f, -2.5f), new Vector3(4.2f, 4.2f, 12f), 1.2f, 0.5f, 1.2f, 0.25f, 0.6f, White, White);
            k.Box(new Vector3(0f, hub + 2.25f, -6.2f), new Vector3(3.6f, 0.5f, 1.4f), Galv);     // cooler, and what the lights stand on
            k.surface = Surface.Plain;
            for (int i = 0; i < 12; i++)        // the platform's railing, the boat landing below it
            {
                Vector3 d = Quaternion.Euler(0f, 30f * i, 0f) * Vector3.forward * 5.85f;
                k.Tube(d + Vector3.up * 16.5f, d + Vector3.up * 17.6f, 0.05f, 4, Galv);
            }
            k.Torus(new Vector3(0f, 17.6f, 0f), 5.85f, 0.06f, 24, 4, Galv);
            for (int i = -1; i <= 1; i += 2) k.Tube(new Vector3(i * 0.9f, -2f, 3.9f), new Vector3(i * 0.9f, 16f, 3.9f), 0.18f, 6, new Color(0.95f, 0.78f, 0.1f));
            var rotor = new GameObject("Rotor");
            rotor.transform.SetParent(t, false);
            rotor.transform.localPosition = new Vector3(0f, hub, 0f) + Quaternion.Euler(0f, p.heading, 0f) * new Vector3(0f, 0f, 4.2f);
            rotor.transform.localRotation = Quaternion.Euler(0f, p.heading, 0f);
            var rk = new MeshKit(s.seed + 1) { surface = Surface.Gloss, jitter = 0f };
            rk.M = Matrix4x4.Rotate(Quaternion.Euler(90f, 0f, 0f));            // the spinner: a cone built up +y, turned to +z
            rk.Frustum(new Vector3(0f, -1f, 0f), 1.9f, 0.2f, 3.2f, 12, White);
            for (int b = 0; b < 3; b++)
            {
                rk.M = Matrix4x4.Rotate(Quaternion.Euler(0f, 0f, b * 120f));
                // a blade: round at the root, widest at a fifth of its length, then a thin, twisted aerofoil to the tip
                float[] at = { 0.02f, 0.06f, 0.12f, 0.2f, 0.35f, 0.55f, 0.75f, 0.92f, 1f };
                float[] chord = { 0.036f, 0.038f, 0.055f, 0.066f, 0.054f, 0.038f, 0.026f, 0.017f, 0.004f };
                float[] thick = { 1f, 0.95f, 0.5f, 0.3f, 0.24f, 0.2f, 0.18f, 0.16f, 0.16f };
                float[] twist = { 0f, 6f, 13f, 13f, 9f, 5f, 2f, 0f, -1f };
                var rings = new Vector3[at.Length][];
                for (int i = 0; i < at.Length; i++)
                {
                    rings[i] = new Vector3[10];
                    Quaternion q = Quaternion.Euler(0f, twist[i], 0f);
                    for (int j = 0; j < 10; j++)
                    {
                        float a = 2f * Mathf.PI * j / 10f, c = chord[i] * R;
                        float taper = Mathf.Lerp(1f, 0.55f + 0.45f * Mathf.Cos(a), 1f - thick[i]);      // sharp behind
                        rings[i][j] = q * new Vector3((0.5f * Mathf.Cos(a) - 0.2f * (1f - thick[i])) * c, 0f, 0.5f * Mathf.Sin(a) * c * thick[i] * taper) + new Vector3(0f, at[i] * R, 0.2f);
                    }
                }
                rk.Loft(rings, new[] { White }, true, false, true);
            }
            rk.M = Matrix4x4.identity;
            rk.Ball(Vector3.zero, 1.6f, White);
            rk.Emit("Blades", rotor.transform, Vector3.zero);
            var spin = rotor.AddComponent<TurbineRotor>();
            spin.rpm = 9f + (s.seed & 7) * 0.6f;
            spin.phase = (s.seed % 120);
        }
    }

    /// <summary>A boat on a mooring: lies downwind of the buoy, turns slowly with the wind and rides the waves.</summary>
    public class MooredBoatMotion : MonoBehaviour
    {
        public Vector2 mooring;
        public float reach = 6f;      // m from the buoy to the boat's centre
        public float yaw;             // deg, the bow's bearing
        Rigidbody _rb;

        void Awake() { _rb = GetComponent<Rigidbody>(); }
        void Start() { Settle(true); }
        void FixedUpdate() { Settle(false); }

        void Settle(bool snap)
        {
            EnvironmentManager env = EnvironmentManager.Instance;
            Vector3 n = Vector3.up;
            if (env != null)
            {
                Vector3 w = env.GetWind(new Vector3(mooring.x, 0f, mooring.y));
                if (w.sqrMagnitude > 0.25f)
                {
                    float from = Mathf.Atan2(-w.x, -w.z) * Mathf.Rad2Deg;
                    yaw = snap ? from : Mathf.LerpAngle(yaw, from, 0.004f);
                }
            }
            Vector2 f = MapGenerator.Dir(yaw);
            Vector3 p = new Vector3(mooring.x - f.x * reach, 0f, mooring.y - f.y * reach);
            if (env != null)
            {
                p.y = env.GetWaterHeight(p);
                n = env.GetWaterNormal(p);
                BoatWake.Float(p, null, ref p.y, ref n);
            }
            Quaternion rot = Quaternion.Slerp(Quaternion.identity, Quaternion.FromToRotation(Vector3.up, n), 0.6f) * Quaternion.Euler(0f, yaw, 0f);
            if (snap || _rb == null) { transform.SetPositionAndRotation(p, rot); if (_rb != null) { _rb.position = p; _rb.rotation = rot; } }
            else { _rb.MovePosition(p); _rb.MoveRotation(rot); }
        }
    }

    /// <summary>Turns a wind turbine's rotor at a steady rate on the simulation clock.</summary>
    public class TurbineRotor : MonoBehaviour
    {
        public float rpm = 10f;
        public float phase;
        Quaternion _base;

        void Start() { _base = transform.localRotation; }

        void Update()
        {
            float t = EnvironmentManager.Instance != null ? EnvironmentManager.Instance.SimTime : Time.time;
            transform.localRotation = _base * Quaternion.Euler(0f, 0f, phase + t * rpm * 6f);
        }
    }
}
