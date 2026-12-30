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
    /// What an island looks like (its landform and colours; see IslandManager). Classic is the look every island had
    /// before the others came: a green hill with a beach rim. The others are what the map
    /// generator draws from; a hand-made map can ask for one too.
    /// </summary>
    public enum IslandKind
    {
        Classic = 0,   // the old green hill with a beach rim (exactly as before)
        Green = 1,     // forested hills, narrow beaches, low banks of rock here and there
        Sandy = 2,     // low and flat, wide pale beaches, a dune ridge, sparse scrub, no trees
        Rocky = 3,     // cliffs at the waterline, bare grey or brown rock, patchy vegetation on top
        Stack = 4,     // a sea stack or skerry: a small steep jagged rock out of the water, no beach, no trees
        Mixed = 5      // rocky headlands and cliffs with beaches in the bays, green on top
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
        public float roughness = 0.7f;     // 0 = smooth ellipse, 1 = as ragged as the random islands, up to 3 = deep bays and headlands
        public float shelfScale = 1f;      // width of the shallows relative to the default
        public float warp = 0f;            // 0 = coast as the harmonics give it; up to 1 = bent by noise (hooks, inlets, irregular bays)
        public int seed = 1;               // coastline / hill variation
        public bool trees = true;
        public IslandKind kind = IslandKind.Classic;   // landform and colours; Classic = as before
        public int lookSeed = 0;           // colours of a non-classic island (0: from seed); pieces of one island share it
        public float scarp = 0f;           // > 0 (not Classic, not Stack): a tilted island, m: a crest this high with cliffs to the right of axisDeg, falling gently to a beach on the left
        public float submerge = 0f;        // > 0: the whole island lies this much lower, a shoal with its top under water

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
