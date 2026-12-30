using System.Collections.Generic;
using UnityEngine;

namespace SailSim
{
    /// <summary>
    /// The lights of the landmarks, placed on the models of LandmarkModels.cs (same frames and sizes): lighthouses,
    /// harbour lights, ships at anchor, turbines, bridges, and the lamps and windows of what people live in.
    /// Navigation lights follow the KVR and SeeSchStrO. Everything random is drawn from the landmark's own seed.
    /// </summary>
    static partial class LandmarkModels
    {
        static readonly Vector3 X = Vector3.right, Y = Vector3.up, Z = Vector3.forward;

        static void AddLamps(LandmarkSpec s, Transform root)
        {
            var l = new LampKit { phase = (s.seed & 63) * 0.37f };
            var r = new SmallRng((uint)s.seed ^ 0x11A7u);
            switch (s.kind)
            {
                case LandmarkKind.Lighthouse: LighthouseLamps(s, l, ref r); break;
                case LandmarkKind.Beacon: BeaconLamp(s, l); break;
                case LandmarkKind.Breakwater:
                    // fixed, red or green for the side of the entrance it stands on (its paint)
                    foreach (LandmarkPart p in s.parts)
                    {
                        if (p.type != 1) continue;
                        l.Frame(Local(s, p), p.heading);
                        l.Lamp(new Vector3(0f, 0.95f + p.height, 0f), s.accent.g > s.accent.r ? Lamps.Green : Lamps.Red, 1.4f, LightRhythm.Fixed, 0.5f);
                    }
                    break;
                case LandmarkKind.Pier:
                    foreach (LandmarkPart p in s.parts)
                    {
                        l.Frame(Local(s, p), p.heading);
                        if (p.type == 1) l.Street(new Vector3(0.4f * p.width, 3.3f, 0f), 1f);
                        else if (p.type >= 2) SmallBoatLamps(l, p.length, p.type == 2, false, r.Next01() < 0.25f);
                    }
                    break;
                case LandmarkKind.Marina: MarinaLamps(s, l, ref r); break;
                case LandmarkKind.FishFarm:
                    // the farm itself is marked by the lit yellow buoys at its corners; the barge has its work lights
                    foreach (LandmarkPart p in s.parts)
                        if (p.type == 1) BargeLamps(s, p, l);
                    break;
                case LandmarkKind.Village:
                case LandmarkKind.House:
                case LandmarkKind.Boathouse:
                    foreach (LandmarkPart p in s.parts) HouseLamps(s, p, l, ref r);
                    break;
                case LandmarkKind.Church: ChurchLamps(s, l); break;
                case LandmarkKind.Bridge: BridgeLamps(s, l); break;
                case LandmarkKind.WindTurbine: TurbineLamps(s, l); break;
                case LandmarkKind.CargoShip: ShipLamps(s, l, ref r); break;
            }
            l.Emit(root);
        }

        // ------------------------------------------------------------------ sea marks

        static void LighthouseLamps(LandmarkSpec s, LampKit l, ref SmallRng r)
        {
            LandmarkPart p = s.parts[0];
            l.Frame(Local(s, p), 0f);
            LightRhythm[] c =
            {
                LightRhythm.Flash(1, 5f), LightRhythm.Flash(2, 10f), LightRhythm.Flash(3, 15f), LightRhythm.Iso(4f), LightRhythm.Occulting(2, 9f),
            };
            float lantern = 0.5f * p.width * (s.variant == 5 ? 0.85f : 0.62f) * 0.78f;
            l.Lamp(new Vector3(0f, p.height + 1.75f, 0f), Lamps.White, 5f, c[(int)(r.Next01() * c.Length) % c.Length], lantern + 0.4f);
            if (s.parts.Length > 1) HouseLamps(s, s.parts[1], l, ref r);
        }

        /// <summary>The light its paint stands for: laterals red and green, black and yellow an east or west cardinal, black and red a danger.</summary>
        static void BeaconLamp(LandmarkSpec s, LampKit l)
        {
            LandmarkPart p = s.parts[0];
            Color m = s.main, a = s.accent, c = Lamps.White;
            LightRhythm r;
            bool black = m.r < 0.2f && m.g < 0.2f, yellow = m.r > 0.7f && m.g > 0.6f && m.b < 0.4f;
            if (yellow) r = LightRhythm.Quick(9, 15f, false);
            else if (black) r = a.g > 0.5f ? LightRhythm.Quick(3, 10f, false) : LightRhythm.Flash(2, 9f);
            else { c = m.g > m.r ? Lamps.Green : Lamps.Red; r = LightRhythm.Flash(1, 4f); }
            l.Frame(Local(s, p), 0f);
            l.Lamp(new Vector3(0f, p.height + 0.45f, 0f), c, 1.4f, r, 0.5f);
        }

        // ------------------------------------------------------------------ on the water

        /// <summary>A small boat lying still: a white all-round light at the masthead when moored off (KVR rule 30; not
        /// asked of boats under 7 m), and light in the cabin of some.</summary>
        static void SmallBoatLamps(LampKit l, float L, bool sail, bool anchored, bool cabin)
        {
            float B = SmallBoatBeam(L, sail), f = 0.07f * L + 0.35f;
            if (anchored && L >= 7f)
                l.Lamp(sail ? new Vector3(0f, f + 0.6f + 1.3f * L, 0.1f * L) : new Vector3(0f, f + 2.62f, -0.2f * L), Lamps.White, 0.6f, LightRhythm.Fixed);
            if (!cabin) return;
            float x = sail ? 0.275f * B + 0.03f : 0.36f * B + 0.035f, y = f + (sail ? 0.28f : 0.7f), z = (sail ? -0.08f : -0.12f) * L;
            Vector3 w = Z * (sail ? 0.1f : 0.15f) * L, h = Y * (sail ? 0.06f : 0.17f);
            l.Pane(new Vector3(x, y, z), w, h, Lamps.Warm * 0.8f);
            l.Pane(new Vector3(-x, y, z), w, h, Lamps.Warm * 0.8f);
        }

        static void MarinaLamps(LandmarkSpec s, LampKit l, ref SmallRng r)
        {
            foreach (LandmarkPart p in s.parts)
            {
                if (p.type == 9 || p.type == 1) continue;
                l.Frame(Local(s, p), p.heading);
                if (p.type >= 2) { SmallBoatLamps(l, p.length, p.type == 2, false, r.Next01() < 0.3f); continue; }
                int n = Mathf.Max(2, Mathf.RoundToInt(p.length / 20f) + 1);      // on the piles
                for (int i = 0; i < n; i++)
                    l.Street(new Vector3(0.5f * p.width + 0.3f, 3.65f, -0.5f * p.length + p.length * i / (n - 1)), 0.8f);
            }
        }

        static void BargeLamps(LandmarkSpec s, LandmarkPart p, LampKit l)
        {
            float L = p.length, W = p.width, z = -0.25f * L;
            l.Frame(Local(s, p), p.heading);
            Color c = Lamps.Warm * 0.85f;
            l.Pane(new Vector3(0.41f * W + 0.03f, 5.2f, z), Z * 0.15f * L, Y * 0.35f, c);
            l.Pane(new Vector3(-0.41f * W - 0.03f, 5.2f, z), Z * 0.15f * L, Y * 0.35f, c);
            l.Pane(new Vector3(0f, 5.2f, z + 0.185f * L + 0.03f), X * 0.34f * W, Y * 0.35f, c);
            l.Street(new Vector3(0.3f * W, 6.3f, z + 0.18f * L + 0.2f), 1.1f);     // over the working deck
            l.Street(new Vector3(-0.3f * W, 6.3f, z + 0.18f * L + 0.2f), 1.1f);
        }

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
            // cabins: some of each deck's windows, the bridge kept dark for the watch
            for (int d = 1; d <= 5; d++)
                for (int i = 0; i < 8; i++)
                    if (r.Next01() < 0.45f)
                        l.Pane(new Vector3((i - 3.5f) / 8f * 0.7f * B, F + hs * d / 5.6f, zs + 0.04f * L + 0.06f), X * 0.03f * B, Y * 0.4f, Lamps.Warm * 0.85f);
        }

        // ------------------------------------------------------------------ on land

        /// <summary>Somebody is at home: about half the windows (at least the first), some with a lamp by the door.</summary>
        static void HouseLamps(LandmarkSpec s, LandmarkPart p, LampKit l, ref SmallRng r)
        {
            if (p.type == 2) return;                    // beach huts stand empty at night
            l.Frame(Local(s, p), p.heading);
            float L = p.length, W = p.width, H = p.height;
            if (p.type == 1) { l.Street(new Vector3(0f, H * 0.95f + 0.4f, 0.5f * L + 0.25f), 0.9f); return; }
            int floors = H > 4.6f ? 2 : 1, per = Mathf.Max(1, Mathf.FloorToInt(L / 3.2f)), n = 0;
            float share = r.Range(0.3f, 0.7f);
            for (int f = 0; f < floors; f++)
            {
                float y = floors == 1 ? 0.55f * H : (f == 0 ? 1.5f : H - 1.3f);
                for (int i = 0; i < 2 * per + 2; i++)
                {
                    bool on = r.Next01() < share || n++ == 0;
                    Color c = Color.Lerp(Lamps.Warm, Lamps.White, 0.5f * r.Next01()) * r.Range(0.6f, 0.95f);
                    float side = i % 2 == 0 ? 1f : -1f;
                    if (i >= 2 * per)                   // the gable ends
                    {
                        if (on) l.Pane(new Vector3(0f, y, side * (0.5f * L + 0.06f)), X * 0.4f, Y * 0.5f, c);
                        continue;
                    }
                    float z = -0.5f * L + L * (i / 2 + 0.5f) / per;
                    if (f == 0 && i / 2 == per / 2)     // the door's bay: no windows here
                    {
                        if (on && side > 0f) l.Street(new Vector3(0.5f * W + 0.2f, 2.35f, z), 0.6f);
                        continue;
                    }
                    if (on) l.Pane(new Vector3(side * (0.5f * W + 0.06f), y, z), Z * 0.4f, Y * 0.5f, c);
                }
            }
        }

        /// <summary>The tower floodlit from its foot, a dim light behind the windows of the nave.</summary>
        static void ChurchLamps(LandmarkSpec s, LampKit l)
        {
            LandmarkPart n = s.parts[0], t = s.parts[1];
            l.Frame(Local(s, n), n.heading);
            int w = Mathf.Max(2, Mathf.RoundToInt(n.length / 4f));
            for (int i = 0; i < w; i++)
                for (int side = -1; side <= 1; side += 2)
                    l.Pane(new Vector3(side * (0.5f * n.width + 0.06f), 0.5f * n.height, -0.5f * n.length + n.length * (i + 0.5f) / w),
                           Z * 0.42f, Y * 0.25f * n.height, new Color(0.62f, 0.4f, 0.18f));
            l.Frame(Local(s, t), t.heading);
            float e = 0.5f * t.width + 0.06f, h = 0.5f * t.height;
            Color c = new Color(1f, 0.8f, 0.52f);
            for (int side = -1; side <= 1; side += 2)
            {
                l.Flood(new Vector3(side * e, h, 0f), Z * 0.5f * t.width, Y * h, c, 0.5f, 0.12f);
                l.Flood(new Vector3(0f, h, side * e), X * 0.5f * t.width, Y * h, c, 0.5f, 0.12f);
            }
        }

        /// <summary>Street lamps on the deck, and the boards of the opening to pass through lit.</summary>
        static void BridgeLamps(LandmarkSpec s, LampKit l)
        {
            foreach (LandmarkPart p in s.parts)
            {
                if (p.type != 0) continue;
                l.Frame(new Vector3(p.x - s.x, 0f, p.z - s.z), p.heading);
                for (float z = -0.5f * p.length + 10f; z < 0.5f * p.length; z += 22f)
                    l.Street(new Vector3(0.5f * p.width - 1.3f, p.y + 4.85f, z), 1.4f);
                float zb = BridgeOpening(s, p), d = 0.5f * BoardSize;
                for (int side = -1; side <= 1; side += 2)
                    l.Pane(new Vector3(side * (0.5f * p.width + 0.56f), p.y - 0.8f, zb), (Z + Y) * 0.5f * d * 1.35f, (Y - Z) * 0.5f * d * 1.35f, Lamps.Yellow);
            }
        }

        const float BoardSize = 1.8f;      // m, corner to corner
        const float SternStaff = 6f;       // m above the deck: well below the forward anchor light

        /// <summary>
        /// The boards for "passage recommended, both directions" (SeeSchStrO B.2a, BinSchStrO D.1a), one yellow diamond on
        /// either side of the deck over the opening nearest the middle.
        /// </summary>
        static void BridgeBoards(LandmarkSpec s, MeshKit k)
        {
            foreach (LandmarkPart p in s.parts)
            {
                if (p.type != 0) continue;
                k.Frame(new Vector3(p.x - s.x, 0f, p.z - s.z), p.heading);
                float z = BridgeOpening(s, p), side = BoardSize / Mathf.Sqrt(2f);
                for (int i = -1; i <= 1; i += 2)
                    k.Box(new Vector3(i * (0.5f * p.width + 0.5f), p.y - 0.8f, z), new Vector3(0.08f, side, side), new Color(0.98f, 0.8f, 0.06f), Quaternion.Euler(45f, 0f, 0f));
            }
        }

        /// <summary>m along the deck from its middle to the middle of the opening nearest to it.</summary>
        static float BridgeOpening(LandmarkSpec s, LandmarkPart deck)
        {
            Vector2 a = MapGenerator.Dir(deck.heading);
            var at = new List<float> { -0.5f * deck.length, 0.5f * deck.length };
            foreach (LandmarkPart p in s.parts) if (p.type == 1) at.Add(Vector2.Dot(p.Position - deck.Position, a));
            at.Sort();
            float best = float.MaxValue;
            for (int i = 1; i < at.Count; i++)
            {
                float mid = 0.5f * (at[i - 1] + at[i]);
                if (Mathf.Abs(mid) < Mathf.Abs(best)) best = mid;
            }
            return best;
        }

        /// <summary>
        /// For aviation "Feuer W, rot" on the nacelle, all turbines in step (AVV Kennzeichnung), and over 150 m a ring of
        /// fixed red lights on the tower; for shipping yellow lights at the platform, in step too.
        /// </summary>
        static void TurbineLamps(LandmarkSpec s, LampKit l)
        {
            LandmarkPart p = s.parts[0];
            float hub = p.height;
            l.phase = 0f;
            l.Frame(Vector3.zero, p.heading);
            for (int side = -1; side <= 1; side += 2)
                l.Lamp(new Vector3(side * 1.6f, hub + 2.6f, -6.5f), Lamps.Red, 3f, LightRhythm.AviationW);
            for (int i = 0; i < 4; i++)
            {
                Vector3 d = Quaternion.Euler(0f, 45f + 90f * i, 0f) * Z;
                if (hub + 0.5f * p.length > 150f) l.Lamp(d * 2.7f + Y * 0.5f * hub, Lamps.Red, 1.2f, LightRhythm.Fixed);
                l.Lamp(d * 5.8f + Y * 17.6f, Lamps.Yellow, 1.8f, LightRhythm.Occulting(3, 16f));
            }
        }
    }
}
