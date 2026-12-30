using System;
using System.Collections.Generic;
using UnityEngine;

namespace SailSim
{
    /// <summary>
    /// Ground levelled for a building: a rectangle (its long axis turned to heading) at height y, or in two levels, y on
    /// the uphill side and y - drop on the other, the step hidden under the building. Round it the ground runs out into the
    /// hill (cut above, filled below).
    /// </summary>
    [Serializable]
    public struct GroundPad
    {
        public float x, z, heading;
        public float halfL, halfW;      // m: along the heading and across it, what must be level
        public float y, drop;
        public int side;                // where the ground is lower: 1 -x, 2 -z, 3 +x, 4 +z of the building's own axes (z along its heading)
        public float from, to;          // m along that side's direction from the centre: where the step down begins and ends

        /// <summary>The level at local (lx across, lz along the heading).</summary>
        public float Level(float lx, float lz)
        {
            if (drop <= 0f || side == 0) return y;
            float u = side == 1 ? -lx : side == 2 ? -lz : side == 3 ? lx : lz;
            float t = Mathf.Clamp01((u - from) / Mathf.Max(0.1f, to - from));
            return y - drop * t * t * (3f - 2f * t);
        }
    }

    // Building pads: the hill cut and filled under houses, churches and lighthouses. Meshes, colliders and height queries
    // all go through Graded / GradedMesh. Ground under PadLow is never touched, so shores and depths stay as they are.
    public sealed partial class IslandManager
    {
        /// <summary>The ground to level for buildings (set before <see cref="Rebuild"/>; see LandmarkBuilder.Pads).</summary>
        public GroundPad[] pads = new GroundPad[0];

        const float PadLow = 0.8f;       // m above the water: lower ground stays as it is
        const float PadReach = 14f;      // m round a pad within which the hill can be reshaped
        const float PadCell = 16f;

        struct PadRt { public GroundPad p; public float ax, az, bx, bz, reach2; }

        PadRt[] _pads;                   // null: none
        int[][] _padGrid;                // the pads that reach into each PadCell square
        int _padW, _padH;
        float _padX0, _padZ0;

        void SetupPads()
        {
            _pads = null;
            _padGrid = null;
            if (pads == null || pads.Length == 0) return;
            var rt = new PadRt[pads.Length];
            float x0 = float.MaxValue, z0 = float.MaxValue, x1 = float.MinValue, z1 = float.MinValue;
            for (int i = 0; i < pads.Length; i++)
            {
                GroundPad p = pads[i];
                float a = p.heading * Mathf.Deg2Rad, r = Mathf.Sqrt(p.halfL * p.halfL + p.halfW * p.halfW) + PadReach;
                rt[i] = new PadRt { p = p, ax = Mathf.Sin(a), az = Mathf.Cos(a), bx = Mathf.Cos(a), bz = -Mathf.Sin(a), reach2 = r * r };
                x0 = Mathf.Min(x0, p.x - r); x1 = Mathf.Max(x1, p.x + r);
                z0 = Mathf.Min(z0, p.z - r); z1 = Mathf.Max(z1, p.z + r);
            }
            _padX0 = x0;
            _padZ0 = z0;
            _padW = Mathf.CeilToInt((x1 - x0) / PadCell) + 1;
            _padH = Mathf.CeilToInt((z1 - z0) / PadCell) + 1;
            var cells = new Dictionary<int, List<int>>();
            for (int i = 0; i < rt.Length; i++)
            {
                float r = Mathf.Sqrt(rt[i].reach2);
                int i0 = Mathf.FloorToInt((rt[i].p.x - r - x0) / PadCell), i1 = Mathf.FloorToInt((rt[i].p.x + r - x0) / PadCell);
                int j0 = Mathf.FloorToInt((rt[i].p.z - r - z0) / PadCell), j1 = Mathf.FloorToInt((rt[i].p.z + r - z0) / PadCell);
                for (int a = Mathf.Max(0, i0); a <= Mathf.Min(_padW - 1, i1); a++)
                    for (int b = Mathf.Max(0, j0); b <= Mathf.Min(_padH - 1, j1); b++)
                    {
                        List<int> l;
                        if (!cells.TryGetValue(a * _padH + b, out l)) cells[a * _padH + b] = l = new List<int>();
                        l.Add(i);
                    }
            }
            _padGrid = new int[_padW * _padH][];
            foreach (var c in cells) _padGrid[c.Key] = c.Value.ToArray();
            _pads = rt;
        }

        int[] PadsNear(float x, float z)
        {
            if (_pads == null) return null;
            int i = Mathf.FloorToInt((x - _padX0) / PadCell), j = Mathf.FloorToInt((z - _padZ0) / PadCell);
            return i < 0 || j < 0 || i >= _padW || j >= _padH ? null : _padGrid[i * _padH + j];
        }

        /// <summary>True where a pad reaches into the square of side size at (x, z), its lower corner.</summary>
        bool PadsIn(float x, float z, float size)
        {
            if (_pads == null) return false;
            foreach (PadRt r in _pads)
            {
                float m = Mathf.Sqrt(r.reach2) - PadReach + 3f;
                if (r.p.x > x - m && r.p.x < x + size + m && r.p.z > z - m && r.p.z < z + size + m) return true;
            }
            return false;
        }

        /// <summary>
        /// The ground at (x, z) with the pads worked into it; n is the natural height. Round a pad the ground may leave its
        /// level only gradually (a bank, steeper further out). Between pads each counts by its nearness: inside one, its own
        /// level alone, so neighbours at other heights meet in a slope.
        /// </summary>
        float Graded(float x, float z, float n)
        {
            if (n <= PadLow) return n;
            int[] near = PadsNear(x, z);
            if (near == null) return n;
            float sum = 0f, weight = 0f;
            foreach (int i in near)
            {
                PadRt r = _pads[i];
                float dx = x - r.p.x, dz = z - r.p.z;
                if (dx * dx + dz * dz >= r.reach2) continue;
                float lx = dx * r.bx + dz * r.bz, lz = dx * r.ax + dz * r.az;
                float cx = Mathf.Clamp(lx, -r.p.halfW, r.p.halfW), cz = Mathf.Clamp(lz, -r.p.halfL, r.p.halfL);
                float d = Mathf.Sqrt((lx - cx) * (lx - cx) + (lz - cz) * (lz - cz));
                if (d >= PadReach) continue;
                float level = r.p.Level(cx, cz), bank = 0.3f * d + 0.08f * d * d, h = n;
                if (n > level + bank) h = level + bank;
                else if (n < level - bank)
                {
                    float fill = level - bank - n;
                    h = n + fill * (1f - S(2.5f, 5f, fill) * S(0f, 2f, d));      // no fill down the face of a cliff
                }
                float k = 1f - d / PadReach, w = k * k / (d * d + 0.01f);
                sum += w * h;
                weight += w;
            }
            if (weight <= 0f) return n;
            float g = Mathf.Lerp(n, sum / weight, S(PadLow, PadLow + 0.8f, n));
            return Mathf.Max(g, Mathf.Min(n, PadLow + 0.2f));
        }

        /// <summary>The same for one of several overlapping surfaces, m its own natural height: raised by as much as the ground
        /// there, and never above it (so what lies below stays below, and nothing pokes up through a cut).</summary>
        float GradedMesh(float x, float z, float m)
        {
            if (m <= 0f || PadsNear(x, z) == null) return m;
            float n = NaturalHeight(x, z), g = Graded(x, z, n);
            return g == n ? m : Mathf.Min(g, m + Mathf.Max(0f, g - n));
        }
    }
}
