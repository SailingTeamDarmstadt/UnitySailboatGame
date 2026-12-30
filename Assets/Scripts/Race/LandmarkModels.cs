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
            Shader sh = Shader.Find("SailSim/VertexLit");
            if (sh == null) sh = Shader.Find("Standard");
            s_material = new Material(sh) { name = "SailSimLandmark" };
            if (s_material.HasProperty("_Glossiness")) s_material.SetFloat("_Glossiness", 0.18f);
            if (s_material.HasProperty("_Metallic")) s_material.SetFloat("_Metallic", 0f);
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
            var kit = new MeshKit(s.seed);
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
            AddLamps(s, go.transform);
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
            // window slits up the tower
            for (int w = 1; w < 4; w++)
            {
                float y = H * w / 4.2f;
                float r = Mathf.Lerp(rb, rt, y / H);
                k.Box(new Vector3(0f, y, r - 0.02f), new Vector3(0.45f, 0.9f, 0.12f), Window);
            }
            Color top = s.variant == 2 || s.variant == 4 ? Black : s.variant == 5 ? White : s.accent;
            if (s.variant == 0) top = s.accent;
            k.Frustum(new Vector3(0f, H, 0f), rt * 1.5f, rt * 1.5f, 0.35f, sides, Black, true, true);   // gallery
            k.Torus(new Vector3(0f, H + 1.1f, 0f), rt * 1.45f, 0.05f, 16, 3, Black);                     // railing
            k.Frustum(new Vector3(0f, H + 0.35f, 0f), rt * 0.8f, rt * 0.8f, 0.5f, sides, top, false);
            k.Frustum(new Vector3(0f, H + 0.85f, 0f), rt * 0.78f, rt * 0.78f, 1.8f, 12, Lit, false);    // lantern
            k.Frustum(new Vector3(0f, H + 2.65f, 0f), rt * 0.95f, 0.12f, 1.5f, 12, top);                // roof
            k.Ball(new Vector3(0f, H + 4.25f, 0f), 0.28f, top);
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
                k.BoxB(new Vector3(0f, y - 0.3f, 0f), new Vector3(W, 0.3f, L), deck);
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
                k.BoxB(new Vector3(0f, -0.25f, 0f), new Vector3(p.width, 0.6f, p.length), top);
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
                        k.BoxB(new Vector3(0f, -1.5f, 0f), new Vector3(W, 2.8f, L), s.main);
                        k.BoxB(new Vector3(0f, 1.3f, 0f), new Vector3(W, 0.12f, L), Concrete);
                        k.BoxB(new Vector3(0f, 1.3f, -0.25f * L), new Vector3(W * 0.8f, 5.2f, L * 0.36f), White);
                        k.Box(new Vector3(0f, 5.2f, -0.25f * L), new Vector3(W * 0.82f, 0.9f, L * 0.37f), Window);
                        for (int i = 0; i < 4; i++)
                            k.Frustum(new Vector3((i % 2 - 0.5f) * W * 0.45f, 1.3f, 0.1f * L + (i / 2) * 0.22f * L), 1.6f, 1.6f, 4.5f, 10, s.accent);
                        k.Frustum(new Vector3(0f, 6.5f, -0.25f * L), 0.08f, 0.05f, 5f, 4, Galv);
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

        /// <summary>A boat on a mooring: part 0 (round, width the circle it swings in; type 0 sail, 1 motor; length the
        /// boat). It weathervanes round the mooring and rides the waves (MooredBoatMotion).</summary>
        static void MooredBoat(LandmarkSpec s, Transform t)
        {
            LandmarkPart p = s.parts[0];
            var boat = new GameObject("Boat");
            boat.transform.SetParent(t, false);
            var kit = new MeshKit(s.seed);
            kit.Frame(Vector3.zero, 0f);
            float beam;
            SmallBoat(kit, p.length, p.type == 0, s.seed, 2, s.main, s.accent, out beam);
            kit.Emit("Mesh", boat.transform, Vector3.zero);
            var lamps = new LampKit();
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

        /// <summary>A small boat in the current frame, bow along +z, waterline at y 0: hull, deck, cabin; a mast, boom and
        /// sail cover, or a motor boat's cabin and windscreen.</summary>
        static void SmallBoat(MeshKit k, float L, bool sail, int seed, int salt, Color hull, Color cover, out float beam)
        {
            float B = SmallBoatBeam(L, sail), f = 0.07f * L + 0.35f;
            beam = B;
            Vector2[] deck = SmallBoatDeck(L, B);
            var bottom = new Vector2[deck.Length];
            for (int i = 0; i < deck.Length; i++) bottom[i] = new Vector2(deck[i].x * 0.5f, deck[i].y * 0.9f);
            Color deckCol = new Color(0.86f, 0.84f, 0.78f);
            k.Extrude(deck, f, bottom, -0.5f, hull, deckCol, true);
            var band = new Vector2[deck.Length];   // a darker boot top round the waterline
            for (int i = 0; i < deck.Length; i++) band[i] = Vector2.Lerp(bottom[i], deck[i], 0.6f) * 1.01f;
            k.Extrude(band, 0.12f, bottom, -0.5f, Antifouling, new Color(0f, 0f, 0f, 0f), false);
            if (sail)
            {
                k.BoxB(new Vector3(0f, f, -0.08f * L), new Vector3(0.55f * B, 0.5f, 0.32f * L), deckCol);
                k.Box(new Vector3(0f, f + 0.28f, -0.08f * L), new Vector3(0.55f * B + 0.03f, 0.14f, 0.22f * L), Window);
                float mz = 0.1f * L, mh = 1.3f * L;
                k.Frustum(new Vector3(0f, f + 0.5f, mz), 0.07f, 0.05f, mh, 6, new Color(0.82f, 0.83f, 0.85f));
                k.Beam(new Vector3(0f, f + 1.35f, mz), new Vector3(0f, f + 1.35f, -0.36f * L), 0.09f, 0.09f, new Color(0.8f, 0.8f, 0.82f));
                k.Beam(new Vector3(0f, f + 1.55f, mz - 0.1f), new Vector3(0f, f + 1.5f, -0.33f * L), 0.3f, 0.34f, cover);
                k.Beam(new Vector3(0f, f + 0.5f + mh, mz), new Vector3(0f, f + 0.2f, 0.49f * L), 0.03f, 0.03f, Black);   // forestay
            }
            else
            {
                k.BoxB(new Vector3(0f, f, -0.12f * L), new Vector3(0.72f * B, 1.05f, 0.38f * L), White);
                k.Box(new Vector3(0f, f + 0.7f, -0.12f * L), new Vector3(0.72f * B + 0.04f, 0.38f, 0.33f * L), Window);
                k.Box(new Vector3(0f, f + 0.7f, 0.07f * L + 0.02f), new Vector3(0.62f * B, 0.4f, 0.06f), Window);
                k.BoxB(new Vector3(0f, f + 1.05f, -0.15f * L), new Vector3(0.5f * B, 0.1f, 0.25f * L), cover);
                k.Frustum(new Vector3(0f, f + 1.15f, -0.2f * L), 0.03f, 0.02f, 1.4f, 4, White);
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

        /// <summary>A house in the part's frame: walls from 2.5 m below the ground (slopes), a gable roof along its
        /// length, windows, a door and a chimney. type 1: a boathouse, open to the water at +z; type 2: a beach hut.</summary>
        static void House(MeshKit k, LandmarkSpec s, LandmarkPart p, Color wall, Color roof, int type)
        {
            k.Frame(Local(s, p), p.heading);
            float L = p.length, W = p.width, H = p.height;
            float sink = type == 1 ? 1.5f : 2.5f;
            k.BoxB(new Vector3(0f, -sink, 0f), new Vector3(W, H + sink, L), wall);
            float rise = type == 2 ? 0.45f * W : W * (0.35f + 0.25f * Frac(p.x * 0.37f + p.z * 0.11f));
            k.Gable(new Vector3(0f, H, 0f), L + 0.5f, W + 0.6f, rise, roof, wall);
            if (type == 2)
            {
                k.Box(new Vector3(0f, 0.95f, 0.5f * L + 0.02f), new Vector3(0.8f, 1.7f, 0.06f), White);
                k.BoxB(new Vector3(0f, -0.6f, 0.5f * L + 0.5f), new Vector3(W, 0.6f, 1f), Wood);   // a little deck
                return;
            }
            if (type == 1)
            {
                k.Box(new Vector3(0f, 1.1f, 0.5f * L + 0.02f), new Vector3(0.75f * W, 2.6f, 0.06f), Window * 0.6f);
                k.BoxB(new Vector3(0f, H * 0.95f, 0.5f * L + 0.02f), new Vector3(0.9f * W, 0.25f, 0.06f), White);
                return;
            }
            int floors = H > 4.6f ? 2 : 1;
            int per = Mathf.Max(1, Mathf.FloorToInt(L / 3.2f));
            for (int f = 0; f < floors; f++)
            {
                float y = floors == 1 ? 0.55f * H : (f == 0 ? 1.5f : H - 1.3f);
                for (int i = 0; i < per; i++)
                {
                    float z = -0.5f * L + L * (i + 0.5f) / per;
                    if (f == 0 && i == per / 2) { k.Box(new Vector3(0.5f * W + 0.02f, 1.05f, z), new Vector3(0.06f, 2.1f, 1f), DarkWood); continue; }
                    k.Box(new Vector3(0.5f * W + 0.02f, y, z), new Vector3(0.06f, 1.1f, 0.9f), Window);
                    k.Box(new Vector3(-0.5f * W - 0.02f, y, z), new Vector3(0.06f, 1.1f, 0.9f), Window);
                }
                k.Box(new Vector3(0f, y, 0.5f * L + 0.02f), new Vector3(0.9f, 1.1f, 0.06f), Window);
                k.Box(new Vector3(0f, y, -0.5f * L - 0.02f), new Vector3(0.9f, 1.1f, 0.06f), Window);
            }
            if (L > 6f) k.BoxB(new Vector3(0.18f * W, H + 0.3f * rise, 0.25f * L), new Vector3(0.6f, 0.9f * rise, 0.6f), new Color(0.45f, 0.25f, 0.2f));
        }

        static float Frac(float v) { return v - Mathf.Floor(v); }

        /// <summary>Part 0 the nave (y ground, length, width, wall height), part 1 the tower (height to the spire's foot,
        /// width its side).</summary>
        static void Church(LandmarkSpec s, MeshKit k)
        {
            LandmarkPart n = s.parts[0], t = s.parts[1];
            k.Frame(Local(s, n), n.heading);
            k.BoxB(new Vector3(0f, -2.5f, 0f), new Vector3(n.width, n.height + 2.5f, n.length), s.main);
            k.Gable(new Vector3(0f, n.height, 0f), n.length + 0.4f, n.width + 0.6f, 0.62f * n.width, s.accent, s.main);
            int w = Mathf.Max(2, Mathf.RoundToInt(n.length / 4f));
            for (int i = 0; i < w; i++)
            {
                float z = -0.5f * n.length + n.length * (i + 0.5f) / w;
                k.Box(new Vector3(0.5f * n.width + 0.02f, 0.5f * n.height, z), new Vector3(0.06f, 0.55f * n.height, 1f), Window);
                k.Box(new Vector3(-0.5f * n.width - 0.02f, 0.5f * n.height, z), new Vector3(0.06f, 0.55f * n.height, 1f), Window);
            }
            k.Frame(Local(s, t), t.heading);
            float T = t.width;
            k.BoxB(new Vector3(0f, -2.5f, 0f), new Vector3(T, t.height + 2.5f, T), s.main);
            k.Box(new Vector3(0f, t.height - 2f, 0.5f * T + 0.02f), new Vector3(1f, 1.8f, 0.06f), Window);
            k.Box(new Vector3(0f, t.height - 2f, -0.5f * T - 0.02f), new Vector3(1f, 1.8f, 0.06f), Window);
            k.Box(new Vector3(0.5f * T + 0.02f, t.height - 2f, 0f), new Vector3(0.06f, 1.8f, 1f), Window);
            k.Box(new Vector3(-0.5f * T - 0.02f, t.height - 2f, 0f), new Vector3(0.06f, 1.8f, 1f), Window);
            Color spire = s.variant == 1 ? new Color(0.36f, 0.56f, 0.48f) : s.accent;
            k.Pyramid(new Vector3(0f, t.height, 0f), T + 0.4f, T + 0.4f, 1.1f * t.height * (s.variant == 2 ? 0.5f : 0.75f), spire);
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
            k.BoxB(new Vector3(0f, hub - 2.2f, -2.5f), new Vector3(4.2f, 4.2f, 12f), White);
            var rotor = new GameObject("Rotor");
            rotor.transform.SetParent(t, false);
            rotor.transform.localPosition = new Vector3(0f, hub, 0f) + Quaternion.Euler(0f, p.heading, 0f) * new Vector3(0f, 0f, 4.2f);
            rotor.transform.localRotation = Quaternion.Euler(0f, p.heading, 0f);
            var rk = new MeshKit(s.seed + 1);
            rk.M = Matrix4x4.Rotate(Quaternion.Euler(90f, 0f, 0f));            // the spinner: a cone built up +y, turned to +z
            rk.Frustum(new Vector3(0f, -1f, 0f), 1.9f, 0.2f, 3.2f, 12, White);
            for (int b = 0; b < 3; b++)
            {
                rk.M = Matrix4x4.Rotate(Quaternion.Euler(0f, 0f, b * 120f));
                // a tapered blade from the hub out along +y: a beam from the root to mid span, a thinner one to the tip
                rk.Beam(new Vector3(0f, 1.2f, 0.2f), new Vector3(0f, 0.35f * R, 0.2f), 2.8f, 0.6f, White);
                rk.Beam(new Vector3(0f, 0.35f * R, 0.2f), new Vector3(0f, R, 0.2f), 1.4f, 0.3f, White);
            }
            rk.M = Matrix4x4.identity;
            rk.Ball(Vector3.zero, 1.6f, White);
            rk.Emit("Blades", rotor.transform, Vector3.zero);
            var spin = rotor.AddComponent<TurbineRotor>();
            spin.rpm = 9f + (s.seed & 7) * 0.6f;
            spin.phase = (s.seed % 120);
        }

        /// <summary>Part 0: the hull (length, width, height freeboard, heading the bow). Variants: 0 container ship, 1 bulk
        /// carrier with cranes, 2 tanker.</summary>
        static void Ship(LandmarkSpec s, MeshKit k)
        {
            LandmarkPart p = s.parts[0];
            float L = p.length, B = p.width, F = p.height;
            k.Frame(Vector3.zero, p.heading);
            var deck = new[]
            {
                new Vector2(0f, 0.5f * L), new Vector2(0.3f * B, 0.44f * L), new Vector2(0.5f * B, 0.3f * L), new Vector2(0.5f * B, -0.42f * L),
                new Vector2(0.42f * B, -0.5f * L), new Vector2(-0.42f * B, -0.5f * L), new Vector2(-0.5f * B, -0.42f * L), new Vector2(-0.5f * B, 0.3f * L),
                new Vector2(-0.3f * B, 0.44f * L),
            };
            var low = new Vector2[deck.Length];
            for (int i = 0; i < deck.Length; i++) low[i] = new Vector2(deck[i].x * 0.97f, deck[i].y * 0.97f);
            k.Extrude(deck, F, low, 1.5f, s.main, new Color(0.45f, 0.18f, 0.14f), false);
            k.Extrude(low, 1.5f, low, -4f, Antifouling, new Color(0f, 0f, 0f, 0f), false);
            // superstructure aft, a funnel behind it
            float zs = -0.5f * L + 0.12f * L, hs = s.variant == 2 ? 14f : 16f;
            k.BoxB(new Vector3(0f, F, zs), new Vector3(0.82f * B, hs, 0.08f * L), White);
            for (int d = 1; d <= 5; d++)
                k.Box(new Vector3(0f, F + hs * d / 5.6f, zs + 0.04f * L + 0.02f), new Vector3(0.7f * B, 0.9f, 0.06f), Window);
            k.BoxB(new Vector3(0f, F + hs, zs), new Vector3(B, 2.6f, 0.06f * L), White);
            k.Box(new Vector3(0f, F + hs + 1.4f, zs + 0.03f * L + 0.02f), new Vector3(0.95f * B, 1f, 0.06f), Window);
            // the funnel stands on the deck, against the back of the superstructure, and tops it by 8 m
            k.BoxB(new Vector3(0f, F, zs - 0.065f * L), new Vector3(0.2f * B, hs + 8f, 0.05f * L), s.accent);
            k.BoxB(new Vector3(0f, F + hs + 5.5f, zs - 0.065f * L), new Vector3(0.205f * B, 1.4f, 0.052f * L), Black);
            float z0 = zs + 0.07f * L, z1 = 0.5f * L - 0.12f * L;
            if (s.variant == 0)
            {
                Color[] boxes =
                {
                    new Color(0.7f, 0.15f, 0.1f), new Color(0.15f, 0.3f, 0.6f), new Color(0.2f, 0.45f, 0.3f), new Color(0.85f, 0.6f, 0.15f),
                    new Color(0.6f, 0.6f, 0.62f), new Color(0.9f, 0.9f, 0.88f), new Color(0.35f, 0.2f, 0.15f), new Color(0.15f, 0.55f, 0.6f),
                };
                int rows = Mathf.Max(4, Mathf.FloorToInt((B - 2f) / 2.5f));
                for (float z = z0; z + 12.2f < z1; z += 13f)
                    for (int r = 0; r < rows; r++)
                    {
                        int tiers = 1 + (int)(k.Rand(0f, 4.99f));
                        float x = -0.5f * rows * 2.5f + 2.5f * (r + 0.5f);
                        k.BoxB(new Vector3(x, F, z + 6.1f), new Vector3(2.42f, 2.6f * tiers, 12.1f), boxes[(int)(k.Rand(0f, 7.99f))]);
                    }
            }
            else if (s.variant == 1)
            {
                int h = 0;
                for (float z = z0 + 2f; z + 14f < z1; z += 18f, h++)
                {
                    k.BoxB(new Vector3(0f, F, z + 7f), new Vector3(0.75f * B, 1.6f, 13f), s.accent * 0.9f);
                    if (h % 2 == 1)
                    {
                        k.Frustum(new Vector3(0.3f * B, F, z - 2f), 0.9f, 0.8f, 10f, 8, new Color(0.9f, 0.75f, 0.15f));
                        k.Beam(new Vector3(0.3f * B, F + 9f, z - 2f), new Vector3(-0.1f * B, F + 14f, z + 14f), 0.6f, 0.6f, new Color(0.9f, 0.75f, 0.15f));
                    }
                }
            }
            else
            {
                k.BoxB(new Vector3(0f, F, 0.5f * (z0 + z1)), new Vector3(1.4f, 1.6f, z1 - z0), Galv);
                k.BoxB(new Vector3(0f, F, 0.5f * (z0 + z1)), new Vector3(0.7f * B, 1.2f, 6f), Galv);
            }
            k.Frustum(new Vector3(0f, F, 0.43f * L), 0.25f, 0.2f, 12f, 6, White);
            k.Frustum(new Vector3(0f, F, -0.49f * L), 0.12f, 0.08f, SternStaff, 5, White);   // carries the after anchor light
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
