using System;
using UnityEngine;

namespace SailSim
{
    /// <summary>
    /// Houses, boathouses, beach huts, churches and the fish farm's barge. How a house looks (plaster, brick or boards,
    /// dormers, a front gable, shutters) comes from its place and the landmark's seed; which windows are lit when it is
    /// dark is drawn window by window (MeshKit.Window).
    /// </summary>
    static partial class LandmarkModels
    {
        static readonly Color BrickRed = new Color(0.5f, 0.21f, 0.16f);
        static readonly Color ClayRed = new Color(0.56f, 0.24f, 0.16f);

        /// <summary>A house in the part's frame: walls from 2.5 m below the ground (slopes), ridge along its length, the
        /// front with the door at +x. type 1: a boathouse, open to the water at +z; type 2: a beach hut.</summary>
        static void House(MeshKit k, LandmarkSpec s, LandmarkPart p, Color wall, Color roof, int type)
        {
            k.Frame(Local(s, p), p.heading);
            float L = p.length, W = p.width, H = p.height;
            var r = new SmallRng((uint)s.seed ^ (uint)Mathf.RoundToInt(p.x * 31f + p.z * 1009f) ^ 0x40E5u);
            if (type == 2) { BeachHut(k, L, W, H, wall, roof); return; }
            float rise = W * (0.35f + 0.25f * Frac(p.x * 0.37f + p.z * 0.11f));
            if (type == 1) { Boathouse(k, L, W, H, rise, wall, roof); return; }

            // plaster on light walls, brick or boards on red and brown ones
            bool dark = wall.g < 0.5f;
            bool boards = dark && r.Next01() < 0.45f;
            Surface skin = boards ? Surface.Boards : dark ? Surface.Brick : Surface.Plain;
            if (dark && !boards) wall = Color.Lerp(wall, BrickRed, 0.5f);
            Color trim = White, plinth = dark ? Stone * 0.8f : Stone;
            bool cellar = p.drop > 1.5f && (p.side == 1 || p.side == 2);
            float under = p.drop + 2.5f;
            if (cellar) k.surface = Surface.Stone;
            k.BoxB(new Vector3(0f, -under, 0f), new Vector3(W + 0.12f, under + 0.3f, L + 0.12f), plinth);
            k.surface = skin;
            k.BoxB(new Vector3(0f, 0.3f, 0f), new Vector3(W, H - 0.3f, L), wall);
            k.Roof(new Vector3(0f, H, 0f), L, W, rise, 0.45f, 0.3f, 0.16f, roof, Surface.Tiles, wall, trim);
            k.surface = Surface.Plain;

            float lit = r.Range(0.35f, 0.75f);          // how many are at home, or up
            int floors = H > 4.6f ? 2 : 1, per = Mathf.Max(1, Mathf.FloorToInt(L / 3.2f)), door = per / 2;
            bool shutters = !dark && r.Next01() < 0.4f;
            Color shutter = r.Next01() < 0.5f ? new Color(0.16f, 0.32f, 0.25f) : new Color(0.2f, 0.3f, 0.45f);
            Color doorCol = r.Next01() < 0.5f ? DarkWood : shutter;
            int rows = r.Next01() < 0.5f ? 2 : 1;
            for (int f = 0; f < floors; f++)
            {
                float y = floors == 1 ? Mathf.Max(1.55f, 0.55f * H) : (f == 0 ? 1.6f : H - 1.2f);
                for (int i = 0; i < per; i++)
                {
                    float z = -0.5f * L + L * (i + 0.5f) / per;
                    if (f == 0 && i == door) Door(k, 0.5f * W, z, doorCol, trim, roof);
                    else HouseWindow(k, 1f, 0.5f * W, y, z, trim, plinth, lit, rows, shutters, shutter);
                    HouseWindow(k, -1f, 0.5f * W, y, z, trim, plinth, lit, rows, false, shutter);
                }
                int across = W > 6.5f ? 2 : 1;
                for (int e = -1; e <= 1; e += 2)
                    for (int i = 0; i < across; i++)
                        k.Window(new Vector3(across == 1 ? 0f : (i - 0.5f) * 0.46f * W, y, e * 0.5f * L), new Vector3(0f, 0f, e), Vector3.up, 1f, 1.2f, trim, lit, 2, rows);
            }
            if (rise > 2.2f)                            // the attic
                for (int e = -1; e <= 1; e += 2)
                    k.Window(new Vector3(0f, H + 0.32f * rise, e * 0.5f * L), new Vector3(0f, 0f, e), Vector3.up, 0.8f, 0.95f, trim, 0.7f * lit, 2, 1);

            // a gable over the door, or dormers
            float style = r.Next01();
            if (rise > 2.6f && style < 0.35f)
                Dormer(k, 1f, 0.5f * W + 0.05f, H, rise, W, -0.5f * L + L * (door + 0.5f) / per, 2.5f, 0.25f, 0.6f * rise, wall, skin, roof, trim, lit);
            else if (rise > 2.3f && style < 0.8f)
            {
                int n = L > 9f ? 2 : 1;
                for (int side = -1; side <= 1; side += 2)
                    if (side > 0 || r.Next01() < 0.5f)
                        for (int i = 0; i < n; i++)
                            Dormer(k, side, 0.36f * W, H, rise, W, n == 1 ? 0f : (i - 0.5f) * 0.5f * L, 1.5f, 1.15f, 0.5f, wall, Surface.Plain, roof, trim, lit);
            }

            // chimney: through the roof beside the ridge, with a cap and pots
            float zc = (r.Next01() < 0.5f ? -1f : 1f) * r.Range(0.2f, 0.36f) * L, xc = -0.12f * W, top = H + rise + 0.75f;
            k.surface = Surface.Brick;
            k.BoxB(new Vector3(xc, H + 0.5f * rise, zc), new Vector3(0.6f, top - H - 0.5f * rise, 0.75f), BrickRed);
            k.surface = Surface.Plain;
            k.BoxB(new Vector3(xc, top, zc), new Vector3(0.74f, 0.1f, 0.89f), Concrete);
            for (int i = -1; i <= 1; i += 2) k.Frustum(new Vector3(xc, top + 0.1f, zc + 0.18f * i), 0.1f, 0.08f, 0.25f, 6, ClayRed);
            if (cellar) CellarFront(k, p.side == 1 ? Vector3.left : Vector3.back, (p.side == 1 ? 0.5f * W : 0.5f * L) + 0.06f, p.side == 1 ? L : W, p.drop, doorCol, trim, lit, ref r);
        }

        /// <summary>The storey in the hill, open on its downhill side: a garage gate with its drive, a door, windows if there
        /// is room. d m from the middle to its wall, facing out, w wide, its floor drop m down.</summary>
        static void CellarFront(MeshKit k, Vector3 outward, float d, float w, float drop, Color door, Color trim, float lit, ref SmallRng r)
        {
            Matrix4x4 keep = k.M;
            k.M = keep * Matrix4x4.TRS(outward * d, Quaternion.LookRotation(outward), Vector3.one);
            float end = r.Next01() < 0.5f ? -1f : 1f, y = -drop, gx = end * (0.5f * w - 1.65f);
            Color gate = r.Next01() < 0.5f ? new Color(0.8f, 0.8f, 0.77f) : door;
            k.Box(new Vector3(gx, y + 1.08f, 0.02f), new Vector3(2.7f, 2.3f, 0.1f), trim);
            k.surface = Surface.Boards;
            k.Box(new Vector3(gx, y + 1.02f, 0.05f), new Vector3(2.4f, 2.1f, 0.1f), gate);
            k.surface = Surface.Plain;
            for (int i = 1; i < 4; i++) k.Box(new Vector3(gx, y + 0.52f * i, 0.105f), new Vector3(2.4f, 0.04f, 0.02f), gate * 0.6f);
            for (int i = -1; i <= 1; i++) k.Window(new Vector3(gx + 0.72f * i, y + 1.8f, 0.1f), Vector3.forward, Vector3.up, 0.5f, 0.28f, trim, 0.25f, 1, 1, 0.04f, 0.3f);
            k.Beam(new Vector3(gx, y - 1.18f, -0.1f), new Vector3(gx, y - 1.4f, 3f), 2.8f, 2.5f, Concrete * 0.9f);      // the drive

            float x = gx - end * 2.1f;
            k.Box(new Vector3(x, y + 1.05f, 0.02f), new Vector3(1.15f, 2.2f, 0.1f), trim);
            k.surface = Surface.Boards;
            k.Box(new Vector3(x, y + 1.02f, 0.05f), new Vector3(0.92f, 2.04f, 0.1f), door);
            k.surface = Surface.Plain;
            k.BoxB(new Vector3(x, y - 1.2f, 0.5f), new Vector3(1.3f, 1.27f, 1f), Stone);
            for (x -= end * 1.65f; x * -end < 0.5f * w - 0.7f; x -= end * 1.9f)
            {
                k.Window(new Vector3(x, y + 1.5f, 0f), Vector3.forward, Vector3.up, 1f, 0.8f, trim, 0.7f * lit, 2, 1);
                k.Box(new Vector3(x, y + 1.05f, 0.07f), new Vector3(1.2f, 0.07f, 0.16f), Stone * 1.2f);
            }
            if (k.lamps != null && k.LampDraw() < 0.5f)
            {
                k.lamps.Frame(k.M);
                k.lamps.Street(new Vector3(gx - end * 1.5f, y + 2.25f, 0.18f), 0.6f);
            }
            k.M = keep;
        }

        /// <summary>The paved terrace under a church on its levelled ground: retaining walls down into the hill, a parapet where
        /// it stands high, steps down at the tower's door.</summary>
        static void ChurchTerrace(MeshKit k, LandmarkSpec s)
        {
            LandmarkPart n = s.parts[0];
            if (!n.graded) return;
            Vector2 c;
            float L, W;
            LandmarkBuilder.ChurchPlan(s, out c, out L, out W);
            GroundPad pad = LandmarkBuilder.Pad(s, n);
            k.Frame(new Vector3(c.x - s.x, n.y, c.y - s.z), n.heading);
            float hx = 0.5f * W + LandmarkBuilder.Terrace, hz = 0.5f * L + LandmarkBuilder.Terrace, deep = n.drop + 2.5f;
            // the ground's level round the terrace, relative to its top (the pad's middle lies further out, towards the steps)
            float mid = Vector2.Dot(new Vector2(pad.x, pad.z) - c, MapGenerator.Dir(n.heading));
            Func<float, float, float> ground = (x, z) => pad.Level(x, z - mid) - n.y;
            k.surface = Surface.Stone;
            k.BoxB(new Vector3(0f, -deep, 0f), new Vector3(2f * hx, deep - 0.12f, 2f * hz), Stone * 0.95f);
            k.surface = Surface.Plain;
            k.BoxB(new Vector3(0f, -0.12f, 0f), new Vector3(2f * hx + 0.14f, 0.12f, 2f * hz + 0.14f), Stone * 1.25f);

            const float way = 1.35f;            // half the width of the steps
            for (int e = 0; e < 4; e++)
            {
                bool ends = e >= 2;             // the short sides
                float sgn = (e & 1) == 0 ? -1f : 1f, len = ends ? hx : hz;
                int m = Mathf.Max(2, Mathf.RoundToInt(2f * len / 1.2f));
                for (int i = 0; i < m; i++)
                {
                    float u = -len + 2f * len * (i + 0.5f) / m, half = len / m;
                    float x = ends ? u : sgn * (hx - 0.16f), z = ends ? sgn * (hz - 0.16f) : u;
                    if (ground(x, z) > -0.65f || (e == 2 && Mathf.Abs(u) < way + half)) continue;
                    k.surface = Surface.Stone;
                    k.BoxB(new Vector3(x, 0f, z), ends ? new Vector3(2f * half, 0.8f, 0.32f) : new Vector3(0.32f, 0.8f, 2f * half), Stone);
                    k.surface = Surface.Plain;
                    k.BoxB(new Vector3(x, 0.8f, z), ends ? new Vector3(2f * half, 0.1f, 0.42f) : new Vector3(0.42f, 0.1f, 2f * half), Stone * 1.25f);
                }
            }
            float foot = ground(0f, -hz);
            int steps = Mathf.RoundToInt(LandmarkBuilder.StepRun(-foot) / LandmarkBuilder.StepTread);
            for (int i = 1; i < steps; i++)
            {
                float top = foot * i / steps;
                k.BoxB(new Vector3(0f, foot - 3f, -hz - LandmarkBuilder.StepTread * (i - 0.5f)), new Vector3(2f * way, top - foot + 3f, LandmarkBuilder.StepTread), Stone * (i % 2 == 0 ? 1.2f : 1.1f));
            }
            if (steps < 5) return;
            float run = LandmarkBuilder.StepTread * (steps - 1);
            for (int i = -1; i <= 1; i += 2)    // handrails
            {
                float x = i * (way - 0.08f);
                k.Tube(new Vector3(x, 0.95f, -hz), new Vector3(x, foot + 1.1f, -hz - run), 0.03f, 4, Black);
                k.Tube(new Vector3(x, -0.1f, -hz), new Vector3(x, 0.95f, -hz), 0.03f, 4, Black);
                k.Tube(new Vector3(x, foot, -hz - run), new Vector3(x, foot + 1.1f, -hz - run), 0.03f, 4, Black);
            }
        }

        static void HouseWindow(MeshKit k, float side, float x, float y, float z, Color trim, Color sill, float lit, int rows, bool shutters, Color shutter)
        {
            k.Window(new Vector3(side * x, y, z), new Vector3(side, 0f, 0f), Vector3.up, 1.05f, 1.25f, trim, lit, 2, rows);
            k.Box(new Vector3(side * (x + 0.08f), y - 0.7f, z), new Vector3(0.18f, 0.07f, 1.3f), sill);
            if (!shutters) return;
            k.surface = Surface.Boards;
            for (int i = -1; i <= 1; i += 2) k.Box(new Vector3(side * (x + 0.03f), y, z + i * 0.86f), new Vector3(0.05f, 1.3f, 0.5f), shutter);
            k.surface = Surface.Plain;
        }

        /// <summary>The front door in its frame, two steps and a little roof on brackets; a lamp beside most doors.</summary>
        static void Door(MeshKit k, float x, float z, Color door, Color trim, Color roof)
        {
            k.Box(new Vector3(x + 0.03f, 1.35f, z), new Vector3(0.1f, 2.3f, 1.25f), trim);
            k.surface = Surface.Boards;
            k.Box(new Vector3(x + 0.06f, 1.3f, z), new Vector3(0.1f, 2.1f, 1f), door);
            k.surface = Surface.Plain;
            k.Window(new Vector3(x + 0.11f, 1.85f, z), Vector3.right, Vector3.up, 0.45f, 0.5f, door * 1.15f, 0.6f, 1, 1, 0.05f, 0f);
            k.BoxB(new Vector3(x + 0.35f, -1f, z), new Vector3(0.7f, 1.25f, 1.6f), Stone);
            k.BoxB(new Vector3(x + 0.8f, -1f, z), new Vector3(0.35f, 1.08f, 1.6f), Stone);
            k.surface = Surface.Tiles;
            k.Box(new Vector3(x + 0.42f, 2.75f, z), new Vector3(1f, 0.08f, 1.8f), roof, Quaternion.Euler(0f, 0f, -20f));
            k.surface = Surface.Plain;
            for (int i = -1; i <= 1; i += 2) k.Tube(new Vector3(x, 2.25f, z + 0.8f * i), new Vector3(x + 0.75f, 2.6f, z + 0.8f * i), 0.035f, 4, trim);
            if (k.lamps != null && k.LampDraw() < 0.6f)
            {
                k.lamps.Frame(k.M);
                k.lamps.Street(new Vector3(x + 0.2f, 2.1f, z + 0.78f), 0.6f);
            }
        }

        /// <summary>A window with a gable of its own on the slope of a roof (walls' top H, rise, width W) at z: its front at x,
        /// facing side.</summary>
        static void Dormer(MeshKit k, float side, float x, float H, float rise, float W, float z, float w, float wallH, float gable,
                           Color wall, Surface skin, Color roof, Color trim, float lit)
        {
            Matrix4x4 keep = k.M;
            float hw = 0.5f * W, y0 = H + Mathf.Max(0f, rise * (1f - x / hw)), y1 = y0 + wallH;
            float back = Mathf.Max(0f, hw * (1f - (Mathf.Min(y1 + gable, H + 0.97f * rise) - H) / rise)), depth = x - back;     // where its ridge meets the roof
            k.M = keep * Matrix4x4.TRS(new Vector3(side * (x - 0.5f * depth), 0f, z), Quaternion.Euler(0f, 90f * side, 0f), Vector3.one);
            k.surface = skin;
            k.BoxB(new Vector3(0f, y0 - 0.4f, 0f), new Vector3(w, y1 - y0 + 0.4f, depth), wall);
            k.Roof(new Vector3(0f, y1, 0f), depth, w, gable, 0.15f, 0.15f, 0.1f, roof, Surface.Tiles, wall, trim);
            k.surface = Surface.Plain;
            float h = wallH > 0.8f ? 0.9f : 1.05f, y = wallH > 0.8f ? y0 + 0.62f : y1 + 0.32f * gable;
            k.Window(new Vector3(0f, y, 0.5f * depth), Vector3.forward, Vector3.up, Mathf.Min(1.1f, w - 0.4f), h, trim, lit, 2, 1);
            k.M = keep;
        }

        static void BeachHut(MeshKit k, float L, float W, float H, Color wall, Color roof)
        {
            k.surface = Surface.Boards;
            k.BoxB(new Vector3(0f, -2.5f, 0f), new Vector3(W, H + 2.5f, L), wall);
            k.Roof(new Vector3(0f, H, 0f), L, W, 0.45f * W, 0.2f, 0.25f, 0.08f, roof, Surface.Boards, wall, White);
            k.Box(new Vector3(0f, 0.95f, 0.5f * L + 0.02f), new Vector3(0.9f, 1.8f, 0.08f), White);
            k.BoxB(new Vector3(0f, -0.6f, 0.5f * L + 0.5f), new Vector3(W, 0.6f, 1f), Wood);   // a little deck
            k.surface = Surface.Plain;
            k.BoxB(new Vector3(0f, -0.3f, 0.5f * L + 1.15f), new Vector3(1f, 0.15f, 0.35f), Wood);
            for (int i = -1; i <= 1; i += 2)
            {
                k.Box(new Vector3(i * 0.5f * W, 0.5f * H, 0.5f * L), new Vector3(0.1f, H, 0.1f), White);
                k.BoxB(new Vector3(i * (0.5f * W - 0.05f), 0f, 0.5f * L + 0.95f), new Vector3(0.07f, 0.9f, 0.07f), White);
                k.Box(new Vector3(i * (0.5f * W - 0.05f), 0.88f, 0.5f * L + 0.5f), new Vector3(0.06f, 0.06f, 1f), White);
            }
        }

        static void Boathouse(MeshKit k, float L, float W, float H, float rise, Color wall, Color roof)
        {
            k.BoxB(new Vector3(0f, -1.5f, 0f), new Vector3(W + 0.1f, 1.7f, L + 0.1f), Stone);
            k.surface = Surface.Boards;
            k.BoxB(new Vector3(0f, 0.2f, 0f), new Vector3(W, H - 0.2f, L), wall);
            k.Roof(new Vector3(0f, H, 0f), L, W, rise, 0.35f, 0.4f, 0.14f, roof, Surface.Tiles, wall, White);
            k.surface = Surface.Planks;
            float h = Mathf.Min(2.7f, 0.85f * H), z = 0.5f * L;
            for (int i = -1; i <= 1; i += 2)            // a pair of gates, braced
            {
                float x = i * 0.19f * W;
                k.BoxB(new Vector3(x, -0.2f, z + 0.03f), new Vector3(0.37f * W, h + 0.2f, 0.1f), wall * 0.55f);
                k.surface = Surface.Plain;
                k.Beam(new Vector3(x - 0.17f * W * i, 0.1f, z + 0.1f), new Vector3(x + 0.17f * W * i, h - 0.2f, z + 0.1f), 0.12f, 0.05f, White);
                k.Box(new Vector3(x, 0.1f, z + 0.1f), new Vector3(0.36f * W, 0.12f, 0.05f), White);
                k.Box(new Vector3(x, h - 0.15f, z + 0.1f), new Vector3(0.36f * W, 0.12f, 0.05f), White);
                k.Box(new Vector3(i * 0.5f * W, 0.5f * H, z), new Vector3(0.16f, H, 0.16f), White);
                k.surface = Surface.Planks;
            }
            k.surface = Surface.Plain;
            k.Box(new Vector3(0f, h + 0.08f, z + 0.06f), new Vector3(0.8f * W, 0.16f, 0.14f), White);
            k.Window(new Vector3(0f, H + 0.3f * rise, z), Vector3.forward, Vector3.up, 0.8f, 0.7f, White, 0.4f, 2, 2);
            for (int side = -1; side <= 1; side += 2)
                for (int i = 0; i < 2; i++)
                    k.Window(new Vector3(side * 0.5f * W, 0.6f * H, (i - 0.5f) * 0.45f * L), new Vector3(side, 0f, 0f), Vector3.up, 0.9f, 0.8f, White, 0.4f, 2, 2);
            // the slip into the water, and the lamp over the gates
            k.surface = Surface.Boards;
            k.Beam(new Vector3(0f, -0.15f, z), new Vector3(0f, -1.6f, z + 5f), 0.6f * W, 0.15f, Wood * 0.8f);
            k.surface = Surface.Plain;
            k.Tube(new Vector3(0f, h + 0.45f, z), new Vector3(0f, h + 0.55f, z + 0.35f), 0.03f, 4, Black);
            if (k.lamps == null) return;
            k.lamps.Frame(k.M);
            k.lamps.Street(new Vector3(0f, h + 0.45f, z + 0.38f), 0.9f);
        }

        /// <summary>Part 0 the nave (y ground, length, width, wall height), part 1 the tower (height to the spire's foot,
        /// width its side).</summary>
        static void Church(LandmarkSpec s, MeshKit k)
        {
            LandmarkPart n = s.parts[0], t = s.parts[1];
            Surface skin = s.main.g < 0.5f ? Surface.Brick : s.main.g < 0.8f ? Surface.Stone : Surface.Plain;
            float L = n.length, W = n.width, H = n.height, rise = 0.62f * W;
            ChurchTerrace(k, s);
            k.Frame(Local(s, n), n.heading);
            k.BoxB(new Vector3(0f, -2.5f, 0f), new Vector3(W + 0.3f, 3.1f, L + 0.3f), Stone);
            k.surface = skin;
            k.BoxB(new Vector3(0f, 0.6f, 0f), new Vector3(W, H - 0.6f, L), s.main);
            k.Roof(new Vector3(0f, H, 0f), L, W, rise, 0.4f, 0.2f, 0.18f, s.accent, Surface.Tiles, s.main, s.main * 0.92f);
            int w = Mathf.Max(2, Mathf.RoundToInt(L / 4f));
            for (int i = 0; i <= w; i++)                // buttresses between the windows
                for (int side = -1; side <= 1; side += 2)
                {
                    float z = -0.5f * L + L * i / w;
                    z = Mathf.Clamp(z, -0.5f * L + 0.35f, 0.5f * L - 0.35f);
                    k.BoxB(new Vector3(side * (0.5f * W + 0.25f), -1f, z), new Vector3(0.6f, 0.72f * H + 1f, 0.6f), s.main * 0.96f);
                    k.Box(new Vector3(side * (0.5f * W + 0.27f), 0.72f * H + 0.12f, z), new Vector3(0.75f, 0.12f, 0.7f), Stone, Quaternion.Euler(0f, 0f, -side * 35f));
                }
            k.surface = Surface.Plain;
            for (int i = 0; i < w; i++)
                for (int side = -1; side <= 1; side += 2)
                    ArchWindow(k, new Vector3(side * 0.5f * W, 0.52f * H, -0.5f * L + L * (i + 0.5f) / w), new Vector3(side, 0f, 0f), 1.05f, 0.55f * H, Stone * 1.2f, 0.75f);

            k.Frame(Local(s, t), t.heading);
            float T = t.width, h = t.height;
            k.BoxB(new Vector3(0f, -2.5f, 0f), new Vector3(T + 0.3f, 3.2f, T + 0.3f), Stone);
            k.surface = skin;
            k.BoxB(new Vector3(0f, 0.7f, 0f), new Vector3(T, h - 0.7f, T), s.main);
            k.surface = Surface.Plain;
            k.BoxB(new Vector3(0f, 0.62f * h, 0f), new Vector3(T + 0.2f, 0.2f, T + 0.2f), Stone * 1.2f);     // string course, cornice
            k.BoxB(new Vector3(0f, h - 0.25f, 0f), new Vector3(T + 0.5f, 0.35f, T + 0.5f), Stone * 1.2f);
            for (int q = 0; q < 4; q++)
            {
                Vector3 d = Quaternion.Euler(0f, 90f * q, 0f) * Vector3.forward, x = Vector3.Cross(Vector3.up, d);
                Vector3 wall = d * 0.5f * T;
                // the belfry: louvres, a pair to a side
                for (int i = -1; i <= 1; i += 2)
                {
                    Vector3 c = wall + x * (0.2f * T * i) + Vector3.up * (h - 1.9f);
                    k.surface = Surface.Boards;
                    k.FaceTo(c + 0.03f * d, x * 0.13f * T, Vector3.up * 0.85f, d, new Color(0.24f, 0.2f, 0.17f));
                    k.surface = Surface.Plain;
                }
                // the clock, lit from behind in the dark, at ten past ten
                float R = 0.24f * T, yc = Mathf.Max(0.62f * h + 0.35f + R, h - 3.1f - R);
                Vector3 m = wall + Vector3.up * yc;
                var rim = new Vector3[20];
                var face = new Vector3[20];
                for (int i = 0; i < 20; i++)
                {
                    Vector3 o = Mathf.Sin(i * Mathf.PI / 10f) * x + Mathf.Cos(i * Mathf.PI / 10f) * Vector3.up;
                    rim[i] = m + 0.04f * d + R * o;
                    face[i] = m + 0.06f * d + 0.88f * R * o;
                }
                k.Fan(rim, d, new Color(0.62f, 0.5f, 0.2f));
                k.Fan(face, d, White);
                foreach (float a in new[] { -55f, 62f })
                {
                    Vector3 o = Mathf.Sin(a * Mathf.Deg2Rad) * x + Mathf.Cos(a * Mathf.Deg2Rad) * Vector3.up;
                    float len = (a > 0f ? 0.8f : 0.55f) * R;
                    k.FaceTo(m + 0.08f * d + 0.5f * len * o, 0.5f * len * o, 0.05f * R * Vector3.Cross(o, d), d, Black);
                }
                if (k.lamps != null) { k.lamps.Frame(k.M); k.lamps.Shine(m + 0.2f * d, Lamps.Warm, 1.6f * R); }
                ArchWindow(k, wall + Vector3.up * 0.42f * h, d, 0.7f, 1.8f, Stone * 1.2f, 0.5f);
            }
            // the porch door on the side away from the nave
            Vector3 away = Quaternion.Inverse(Quaternion.Euler(0f, t.heading, 0f)) * (Local(s, t) - Local(s, n));
            away = Mathf.Abs(away.x) > Mathf.Abs(away.z) ? new Vector3(Mathf.Sign(away.x), 0f, 0f) : new Vector3(0f, 0f, Mathf.Sign(away.z));
            Vector3 px = Vector3.Cross(Vector3.up, away);
            k.surface = Surface.Boards;
            k.FaceTo(away * (0.5f * T + 0.17f) + Vector3.up * 1.35f, px * 0.75f, Vector3.up * 1.3f, away, DarkWood);
            k.surface = Surface.Plain;
            Color spire = s.variant == 1 ? new Color(0.36f, 0.56f, 0.48f) : s.accent;
            float tall = 1.1f * h * (s.variant == 2 ? 0.5f : 0.75f);
            // the spire: square at the eaves, eight-sided above, a ball and cross on top
            k.surface = s.variant == 1 ? Surface.Gloss : Surface.Tiles;
            k.Frustum(new Vector3(0f, h + 0.1f, 0f), 0.62f * T, 0.44f * T, 0.12f * tall, 8, spire, false, true);
            k.Frustum(new Vector3(0f, h + 0.1f + 0.12f * tall, 0f), 0.44f * T, 0.02f, 0.88f * tall - 0.1f, 8, spire, false);
            k.surface = Surface.Gloss;
            Color gold = new Color(0.75f, 0.6f, 0.2f);
            k.Ball(new Vector3(0f, h + tall, 0f), 0.2f, gold);
            k.Box(new Vector3(0f, h + tall + 0.75f, 0f), new Vector3(0.07f, 1.4f, 0.07f), gold);
            k.Box(new Vector3(0f, h + tall + 1f, 0f), new Vector3(0.7f, 0.07f, 0.07f), gold);
            k.surface = Surface.Plain;
        }

        /// <summary>A tall window with a pointed arch in a stone surround, dimly lit from inside.</summary>
        static void ArchWindow(MeshKit k, Vector3 c, Vector3 outward, float w, float h, Color stone, float lit)
        {
            float arch = 0.8f * w, body = h - arch;
            Vector3 x = Vector3.Cross(outward, Vector3.up).normalized, foot = c - Vector3.up * 0.5f * h;
            var o = new Vector3[8];
            for (int pass = 0; pass < 2; pass++)
            {
                float g = pass == 0 ? 0.14f : 0f, hw = 0.5f * w + g;
                float[] ax = { -1f, -1f, -0.82f, -0.45f, 0f, 0.45f, 0.82f, 1f }, ay = { 0f, 0f, 0.42f, 0.78f, 1f, 0.78f, 0.42f, 0f };
                for (int i = 0; i < 8; i++)
                    o[i] = foot + x * ax[i] * hw + Vector3.up * (i == 0 ? -g : body + ay[i] * (arch + g)) + outward * (0.03f + 0.02f * pass);
                k.surface = pass == 0 ? Surface.Plain : Surface.Glass;
                var ring = new Vector3[9];
                o.CopyTo(ring, 0);
                ring[8] = foot + x * hw - Vector3.up * g + outward * (0.03f + 0.02f * pass);
                k.Fan(ring, outward, pass == 0 ? stone : new Color(0.12f, 0.13f, 0.17f));
            }
            k.surface = Surface.Plain;
            // tracery
            k.FaceTo(foot + Vector3.up * 0.5f * (body + 0.7f * arch) + outward * 0.07f, x * 0.035f, Vector3.up * 0.5f * (body + 0.7f * arch), outward, stone * 0.8f);
            for (int i = 1; i <= 3; i++) k.FaceTo(foot + Vector3.up * body * i / 3f + outward * 0.07f, x * 0.5f * w, Vector3.up * 0.025f, outward, stone * 0.8f);
            if (k.lamps == null || k.LampDraw() >= lit) return;
            k.lamps.Frame(k.M);
            Color glow = new Color(0.72f, 0.46f, 0.2f) * (0.7f + 0.5f * k.LampDraw());
            k.lamps.Pane(foot + Vector3.up * 0.5f * body + outward * 0.06f, x * 0.5f * w, Vector3.up * 0.5f * body, glow);
            float[] lx = { 1f, 0.82f, 0.45f, 0f }, ly = { 0f, 0.42f, 0.78f, 1f };
            for (int i = 0; i < 3; i++)
                k.lamps.Pane(foot + Vector3.up * (body + arch * ly[i]) + outward * 0.06f, x * 0.5f * w * lx[i],
                             foot + Vector3.up * (body + arch * ly[i + 1]) + outward * 0.06f, x * 0.5f * w * lx[i + 1], glow);
            k.lamps.Shine(c + 0.15f * outward, glow, 0.9f);
        }

        /// <summary>The feed barge of a fish farm: a pontoon with railings, a deckhouse with a bridge on top, feed silos.</summary>
        static void Barge(MeshKit k, LandmarkSpec s, float L, float W)
        {
            k.surface = Surface.Gloss;
            k.Cabin(new Vector3(0f, -1.5f, 0f), new Vector3(W, 2.8f, L), 0.6f, 0f, 0f, 0f, 0.15f, s.main, Concrete);
            float z = -0.25f * L, w = 0.8f * W, d = 0.36f * L;
            k.surface = Surface.Boards;
            k.Cabin(new Vector3(0f, 1.3f, z), new Vector3(w, 2.8f, d), 0.35f, 0f, 0f, 0f, 0.08f, White, Concrete);
            k.surface = Surface.Gloss;
            k.Cabin(new Vector3(0f, 4.1f, z), new Vector3(0.92f * w, 2.3f, 0.86f * d), 0.4f, 0.25f, 0f, 0.08f, 0.15f, White, Galv);
            k.surface = Surface.Plain;
            k.BoxB(new Vector3(0f, 6.35f, z), new Vector3(w, 0.12f, 0.95f * d), Galv);
            int along = Mathf.Max(2, Mathf.FloorToInt(d / 1.9f)), across = Mathf.Max(2, Mathf.FloorToInt(w / 1.9f));
            for (int f = 0; f < 2; f++)
            {
                float y = f == 0 ? 2.8f : 5.35f, hx = f == 0 ? 0.5f * w : 0.46f * w - 0.045f, hz = f == 0 ? 0.5f * d : 0.43f * d;
                for (int side = -1; side <= 1; side += 2)
                {
                    for (int i = 0; i < along; i++)
                        k.Window(new Vector3(side * hx, y, z + ((i + 0.5f) / along - 0.5f) * 1.7f * hz), new Vector3(side, 0f, 0f), Vector3.up, 1.05f, f == 0 ? 0.8f : 1f, Black, 0.6f, 1, 1);
                    for (int i = 0; i < across; i++)
                    {
                        float x = ((i + 0.5f) / across - 0.5f) * 1.7f * hx;
                        if (f == 0 && side > 0 && i == 0)
                        {
                            k.FaceTo(new Vector3(x, 2.35f, z + hz + 0.03f), Vector3.right * 0.45f, Vector3.up * 1f, Vector3.forward, s.accent * 0.7f);
                            continue;
                        }
                        float lean = f == 1 && side > 0 ? 0.135f : 0f;
                        k.Window(new Vector3(x, y, z + side * (hz - lean)), new Vector3(0f, 0f, side), Vector3.up, 1.05f, f == 0 ? 0.8f : 1f, Black, 0.6f, 1, 1);
                    }
                }
            }
            for (int i = 0; i < 4; i++)                 // silos: a cone below, a domed lid, a ladder of hoops
            {
                Vector3 c = new Vector3((i % 2 - 0.5f) * W * 0.45f, 1.3f, 0.1f * L + (i / 2) * 0.22f * L);
                k.surface = Surface.Gloss;
                k.Frustum(c, 0.9f, 1.6f, 0.9f, 16, s.accent, false);
                k.Frustum(c + Vector3.up * 0.9f, 1.6f, 1.6f, 3f, 16, s.accent, false);
                k.Frustum(c + Vector3.up * 3.9f, 1.6f, 0.9f, 0.5f, 16, s.accent, false);
                k.Frustum(c + Vector3.up * 4.4f, 0.9f, 0.25f, 0.15f, 16, s.accent);
                k.surface = Surface.Plain;
                for (int h = 1; h < 4; h++) k.Torus(c + Vector3.up * (0.9f * h + 0.2f), 1.61f, 0.04f, 16, 3, Galv);
                k.Tube(c + Vector3.up * 4.5f, new Vector3(c.x * 0.4f, 5.9f, z + 0.5f * d), 0.1f, 6, Galv);          // feed pipe
            }
            // railing round the deck, tyres as fenders, mast and aerials
            for (int side = -1; side <= 1; side += 2)
            {
                float x = side * (0.5f * W - 0.15f);
                int n = Mathf.Max(3, Mathf.RoundToInt(L / 2.2f));
                for (int i = 0; i <= n; i++) k.Tube(new Vector3(x, 1.3f, (i / (float)n - 0.5f) * (L - 0.5f)), new Vector3(x, 2.35f, (i / (float)n - 0.5f) * (L - 0.5f)), 0.03f, 4, Galv);
                for (int h = 0; h < 2; h++) k.Tube(new Vector3(x, 1.85f + 0.5f * h, -0.5f * L + 0.25f), new Vector3(x, 1.85f + 0.5f * h, 0.5f * L - 0.25f), 0.03f, 4, Galv);
                for (int i = 0; i < 4; i++)
                {
                    Matrix4x4 keep = k.M;
                    k.M = keep * Matrix4x4.TRS(new Vector3(side * (0.5f * W + 0.12f), 0.45f, (i - 1.5f) * 0.24f * L), Quaternion.Euler(0f, 0f, 90f), Vector3.one);
                    k.Torus(Vector3.zero, 0.38f, 0.14f, 12, 6, Black);
                    k.M = keep;
                }
            }
            k.Frustum(new Vector3(0f, 6.45f, z), 0.08f, 0.05f, 5f, 6, Galv);
            k.Box(new Vector3(0f, 9.4f, z), new Vector3(1.6f, 0.06f, 0.06f), Galv);
            k.Box(new Vector3(0f, 8.2f, z + 0.25f), new Vector3(1.5f, 0.16f, 0.14f), White);        // radar
        }

        static float Frac(float v) { return v - Mathf.Floor(v); }
    }
}
