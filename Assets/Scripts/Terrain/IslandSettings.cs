using System;

namespace SailSim
{
    /// <summary>Parameters for procedurally generated islands. Layout is fully determined by these values.</summary>
    [Serializable]
    public class IslandSettings
    {
        public bool enabled = true;
        public int seed = 1;
        public int count = 7;
        public float areaRadius = 700f;    // island centres lie within this distance of the origin
        public float minRadius = 40f;      // island footprint radius range at the waterline
        public float maxRadius = 140f;
        public float maxHeight = 35f;      // tallest peak above water
        public float clearRadius = 130f;   // no land (above y = -3) within this distance of the origin
        public float seabedDepth = 25f;    // open-sea depth, positive number
    }

    /// <summary>
    /// One hand-placed island (see <see cref="IslandManager.authored"/>). The waterline is roughly an
    /// ellipse: <c>radius</c> across, <c>radius * stretch</c> along the compass bearing <c>axisDeg</c>.
    /// </summary>
    [Serializable]
    public class IslandSpec
    {
        public string name = "Island";
        public float x;                    // centre, world metres (x = east, z = north)
        public float z;
        public float radius = 80f;         // waterline half-width
        public float height = 20f;         // peak scale, m
        public float stretch = 1f;         // >= 1; length / width of the island
        public float axisDeg = 0f;         // compass bearing of the long axis
        public float roughness = 0.7f;     // 0 = smooth ellipse, 1 = as ragged as the random islands
        public float shelfScale = 1f;      // width of the shallows relative to the default
        public int seed = 1;               // coastline / hill variation
        public bool trees = true;

        public IslandSpec() { }

        public IslandSpec(string name, float x, float z, float radius, float height,
            float stretch = 1f, float axisDeg = 0f, int seed = 1)
        {
            this.name = name;
            this.x = x;
            this.z = z;
            this.radius = radius;
            this.height = height;
            this.stretch = stretch;
            this.axisDeg = axisDeg;
            this.seed = seed;
        }
    }
}
