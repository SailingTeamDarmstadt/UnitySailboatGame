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

        static void AddLamps(LandmarkSpec s, LampKit l, Transform root)
        {
            l.phase = (s.seed & 63) * 0.37f;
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
                        if (p.type == 1) { l.Frame(Local(s, p), p.heading); l.Street(new Vector3(0.3f * p.width, 6.3f, -0.06f * p.length), 1.1f); l.Street(new Vector3(-0.3f * p.width, 6.3f, -0.06f * p.length), 1.1f); };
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

        // ------------------------------------------------------------------ on land

        /// <summary>The tower floodlit from its foot (the windows of the nave light up by themselves: MeshKit.Window).</summary>
        static void ChurchLamps(LandmarkSpec s, LampKit l)
        {
            LandmarkPart t = s.parts[1];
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
