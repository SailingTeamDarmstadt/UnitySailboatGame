using System;
using UnityEngine;

namespace SailSim
{
    /// <summary>
    /// Land all round, with the water carved out of it: lake basins, river channels and the sea beyond a coastline (any mix,
    /// the water is their union). Islands (<see cref="IslandSpec"/>) stand in that water as always; the terrain is the
    /// highest of the land and the islands, so an island touching the shore joins it (a headland, a groyne, a spit).
    /// One height function (IslandManager) gives the meshes, the colliders, <c>GetWaterDepth</c>, the land mask and the
    /// map check. Away from the water the land rises to hills (and, if asked, mountains further off).
    /// </summary>
    [Serializable]
    public class LandSpec
    {
        public int seed = 1;                 // shore noise, hills
        public IslandKind kind = IslandKind.Green;   // look of the land (Classic is drawn as Green)
        public int lookSeed = 0;             // colours (0: from seed)
        /// <summary>Meshes are built over the square centre +- extent (beyond it the land is still in the height function).</summary>
        public Vector2 centre;
        public float extent = 2200f;
        /// <summary>m from the waterline out to full depth (the map's seabedDepth), varied 0.5-1.5x along the shore.</summary>
        public float shelf = 30f;
        /// <summary>A bank or beach: rises to bankHeight within bankWidth m of the waterline.</summary>
        public float bankHeight = 2f;
        public float bankWidth = 12f;
        /// <summary>0 = banks and beaches everywhere, 1 = cliffs everywhere; in between, stretches of each along the shore.</summary>
        public float cliff = 0f;
        public float cliffHeight = 8f;
        public float cliffWidth = 4f;
        /// <summary>Rolling hills inland (full height from about hillScale m off the water).</summary>
        public float hillHeight = 20f;
        public float hillScale = 220f;
        /// <summary>Ridges further off: full height from mountainDistance m (at most 1400) off the water (0 = none).</summary>
        public float mountainHeight = 0f;
        public float mountainDistance = 900f;
        /// <summary>m the waterline wanders in and out (coves, points), and the size of those features.</summary>
        public float shoreNoise = 15f;
        public float shoreScale = 180f;
        public bool trees = true;
        public float treeDensity = 1f;       // 0..2, times the look's own density

        public LandBasin[] basins = new LandBasin[0];
        public LandChannel[] channels = new LandChannel[0];
        public LandSea[] seas = new LandSea[0];
    }

    /// <summary>A lake (or a bay, or a lake's arm): water inside an island-like outline (ellipse, harmonics, warp).</summary>
    [Serializable]
    public class LandBasin
    {
        public float x, z;                   // centre
        public float radius = 200f;          // waterline half-width
        public float stretch = 1f;           // >= 1, length / width along axisDeg
        public float axisDeg = 0f;
        public float roughness = 0.5f;       // 0 smooth .. 1 as ragged as an island .. 3 deep lobes
        public float warp = 0f;              // 0..1: bent by noise
        public int seed = 1;
    }

    /// <summary>A river (or a channel, a canal, a finger lake): water within halfWidths[i] of the polyline through points.</summary>
    [Serializable]
    public class LandChannel
    {
        public Vector2[] points = new Vector2[0];
        public float[] halfWidths = new float[0];
        /// <summary>
        /// The river's current: m/s at the surface in mid-stream where the channel has its mean width; &gt; 0 flows from
        /// the first point towards the last, &lt; 0 the other way, 0 = still water. Narrower stretches flow faster (the
        /// same water through less width); it slackens towards the banks, in the shallows and in the lee of islands and
        /// groynes, and side arms and bays off the channel are still.
        /// </summary>
        public float flow;
    }

    /// <summary>
    /// The sea beyond a coastline. landDeg is the compass bearing towards the land. Along the coast (to the right of
    /// that bearing), offsets[k] is where the waterline is, in m towards the land from origin, at k * spacing from the
    /// first entry (the middle entry is at origin); beyond the ends the end values hold. Water where a point is short of
    /// the waterline.
    /// </summary>
    [Serializable]
    public class LandSea
    {
        public Vector2 origin;
        public float landDeg = 0f;
        public float spacing = 50f;
        public float[] offsets = new float[0];
    }
}
