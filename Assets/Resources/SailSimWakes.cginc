// The waves of the boats, baked by BoatWake.PushNearest: one tile per boat.
#ifndef SAILSIM_WAKES
#define SAILSIM_WAKES
#define SAILSIM_WAKE_TILES 8
sampler2D _SailSimWakeTex;
float4 _SailSimWakeRect[SAILSIM_WAKE_TILES];   // corner x, z, 1 / size, m per pixel
float _SailSimWakeCount;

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
        float2 at = (float2((uint)i % 4u, (uint)i / 4u) + uv) * float2(0.25, 0.5);
        float4 t = tex2Dlod(_SailSimWakeTex, float4(at, 0.0, 0.0)) * rim.x * rim.y;
        s.xyz += t.xyz;
        s.w = max(s.w, t.w);
    }
    return s;
}
#endif
