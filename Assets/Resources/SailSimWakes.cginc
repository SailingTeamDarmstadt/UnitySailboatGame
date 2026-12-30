// The waves of the boats, baked by BoatWake.PushNearest: one tile per boat.
#ifndef SAILSIM_WAKES
#define SAILSIM_WAKES
#define SAILSIM_WAKE_TILES 8
sampler2D _SailSimWakeTex;
float4 _SailSimWakeRect[SAILSIM_WAKE_TILES];   // corner x, z, 1 / size, m per pixel
float _SailSimWakeCount;
float4 _SailSimBowAt[SAILSIM_WAKE_TILES];      // the bow waves: stem x, z, direction x, z
float4 _SailSimBow[SAILSIM_WAKE_TILES];        // height, spread per m aft, m aft of its top, m it lasts
float4 _SailSimBowSize[SAILSIM_WAKE_TILES];    // width, half gap at the stem, how much it breaks 0-1

// the same as BoatWake.BowWave
float SailSimBowWave(float aft, float side, float4 bow, float4 size)
{
    float rise = smoothstep(0.0, 1.0, (aft + 0.35) / (bow.z + 0.35));
    float lasts = exp(-max(0.0, aft - bow.z) / bow.w);
    float d = (abs(side) - size.y - max(0.0, aft) * bow.y) / (size.x * (1.0 + 0.12 * max(0.0, aft)));
    d *= d < 0.0 ? 0.6 : 1.0;
    return bow.x * rise * lasts * exp(-0.5 * d * d);
}

// height, slope x, slope z, churned water at a world position, summed over the boats
float4 SailSimWakes(float2 p)
{
    float4 s = 0.0;
    [loop]
    for (int i = 0; i < SAILSIM_WAKE_TILES; i++)
    {
        if (i >= (int)_SailSimWakeCount) break;
        float4 r = _SailSimWakeRect[i];
        float2 uv = (p - r.xy) * r.z;
        float2 rim = min(uv, 1.0 - uv);
        if (min(rim.x, rim.y) <= 0.004) continue;
        rim = saturate(rim / 0.06);
        float2 cell = (float2((uint)i % 4u, (uint)i / 4u) + uv) * float2(0.25, 0.5);
        float4 t = tex2Dlod(_SailSimWakeTex, float4(cell, 0.0, 0.0)) * rim.x * rim.y;
        s.xyz += t.xyz;
        s.w = max(s.w, t.w);
        float4 at = _SailSimBowAt[i], bow = _SailSimBow[i], size = _SailSimBowSize[i];
        float2 d = p - at.xy, across = float2(at.w, -at.z);
        float aft = -dot(d, at.zw), side = dot(d, across);
        if (bow.x > 0.0 && aft > -0.4 && aft < 4.0 * bow.w)
        {
            float up = SailSimBowWave(aft, side, bow, size);
            s.x += up;
            float top = saturate(up / bow.x);
            s.w = max(s.w, size.z * top * (0.35 + 0.6 * top));       // foam along the crest, thinner as it runs out
            s.yz += ((SailSimBowWave(aft, side + 0.1, bow, size) - up) * across - (SailSimBowWave(aft + 0.1, side, bow, size) - up) * at.zw) * 10.0;
        }
    }
    return s;
}
#endif
