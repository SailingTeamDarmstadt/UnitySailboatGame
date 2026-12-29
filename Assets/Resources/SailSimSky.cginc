// Shared sky of the appearance system (Appearance.cs): SailSim/Sky draws it, SailSim/Water reflects it and
// SailSim/Water and SailSim/Terrain fade into its horizon. Everything comes from globals that Appearance sets;
// _SailSimSkyOn = 0 (the default look) leaves the water and terrain shaders exactly as they were.
#ifndef SAILSIM_SKY_INCLUDED
#define SAILSIM_SKY_INCLUDED

float _SailSimSkyOn;                 // 1 when an appearance is applied
float4 _SailSimSkyZenith;            // rgb
float4 _SailSimSkyHorizon;           // rgb: the horizon away from the sun (= the fog colour)
float4 _SailSimSkyGlow;              // rgb: the horizon under a low sun; a: how strong
float4 _SailSimSunDirG;              // xyz towards the sun
float4 _SailSimSunColorG;            // rgb, a: disc strength (0 under thick cloud)
float4 _SailSimCloud;                // x cover 0-1, y overcast 0-1, z brightness, w drift (m)
float4 _SailSimCloudDark;            // rgb: cloud base colour
float4 _SailSimCloudLit;             // rgb: sunlit cloud colour
float4 _SailSimHaze;                 // x haze 0-1 (clouds fade into the horizon), y below-horizon darkening,
                                     // z gradient exponent (0.5 clear, up to 2 in fog), w fog 0-1 (hides the clouds)

float ssHash(float2 p)
{
    p = frac(p * float2(123.34, 456.21));
    p += dot(p, p + 45.32);
    return frac(p.x * p.y);
}

float ssNoise(float2 x)
{
    float2 i = floor(x);
    float2 f = frac(x);
    f = f * f * (3.0 - 2.0 * f);
    float a = ssHash(i), b = ssHash(i + float2(1, 0)), c = ssHash(i + float2(0, 1)), d = ssHash(i + float2(1, 1));
    return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
}

float ssFbm(float2 p, int octaves)
{
    float s = 0.0, a = 0.5;
    [unroll]
    for (int k = 0; k < 5; k++)
    {
        if (k >= octaves) break;
        s += a * ssNoise(p);
        p = float2(p.x * 1.6 - p.y * 1.2, p.x * 1.2 + p.y * 1.6) + 7.3;
        a *= 0.5;
    }
    return s / (1.0 - pow(0.5, octaves));
}

// how much a direction towards the horizon lies on the sun's side (0-1), for the warm glow of a low sun
float ssSunSide(float3 dir)
{
    float2 d = dir.xz;
    float2 s = _SailSimSunDirG.xz;
    float ld = length(d), ls = length(s);
    if (ld < 1e-4 || ls < 1e-4) return 0.0;
    float c = saturate(dot(d / ld, s / ls));
    return c * c * c;
}

// the fog colour seen in a direction (the horizon, warmer towards a low sun)
float3 SailSimFogColor(float3 dir, float3 fallback)
{
    if (_SailSimSkyOn < 0.5) return fallback;
    float3 h = _SailSimSkyHorizon.rgb;
    return lerp(h, _SailSimSkyGlow.rgb, _SailSimSkyGlow.a * ssSunSide(dir));
}

// the sky in a direction (unit vector, world space); octaves: cloud detail (fewer for reflections)
float3 SailSimSky(float3 dir, int octaves)
{
    float up = dir.y;
    float t = saturate(up);
    float3 horizon = SailSimFogColor(dir, _SailSimSkyHorizon.rgb);
    float3 col = lerp(horizon, _SailSimSkyZenith.rgb, pow(t, max(0.3, _SailSimHaze.z)));

    float3 sun = normalize(_SailSimSunDirG.xyz);
    float cs = saturate(dot(dir, sun));
    // glow round the sun, wider and warmer when it is low
    col += _SailSimSkyGlow.rgb * _SailSimSkyGlow.a * pow(cs, 6.0) * 0.35;
    col += _SailSimSunColorG.rgb * pow(cs, 60.0) * 0.25 * _SailSimSunColorG.a;

    // clouds: a layer seen through its projection on a plane above
    float cover = _SailSimCloud.x;
    float overcast = _SailSimCloud.y;
    float dens = 0.0;
    if (up > 0.0 && (cover > 0.01 || overcast > 0.01))
    {
        float2 p = dir.xz / (up + 0.06) * 1.7 + float2(_SailSimCloud.w * 0.002, _SailSimCloud.w * 0.0007);
        float n = ssFbm(p, octaves);
        float lo = 1.0 - cover;
        dens = smoothstep(lo - 0.06, lo + 0.22, n);
        // an even grey deck under overcast skies, with soft lumps
        dens = lerp(dens, 0.82 + 0.18 * n, overcast);
        // thinner towards the sun's side of each cloud = lit edge
        float2 sp = sun.xz * 0.12;
        float n2 = ssFbm(p + sp, octaves > 3 ? 3 : octaves);
        float lit = saturate(0.55 + (n - n2) * 3.0);
        float3 ccol = lerp(_SailSimCloudDark.rgb, _SailSimCloudLit.rgb, lit * (1.0 - 0.6 * overcast));
        ccol += _SailSimSunColorG.rgb * pow(cs, 12.0) * 0.5 * (1.0 - dens) * (1.0 - overcast);   // silver lining
        ccol *= _SailSimCloud.z;
        // far clouds melt into the haze over the horizon
        float fade = 1.0 - exp(-up * lerp(14.0, 4.0, _SailSimHaze.x));
        fade *= 1.0 - 0.9 * _SailSimHaze.w;
        col = lerp(col, ccol, dens * fade);
        dens *= fade;
    }

    // the sun's disc where the clouds let it through
    float disc = smoothstep(0.99985, 0.99995, cs);
    col = lerp(col, _SailSimSunColorG.rgb * 1.4, disc * _SailSimSunColorG.a * (1.0 - dens) * step(-0.01, up));

    // below the horizon (beyond the water grid): the horizon, a little darker
    if (up < 0.0) col = horizon * (1.0 - _SailSimHaze.y * saturate(-up * 4.0));
    return col;
}

#endif
