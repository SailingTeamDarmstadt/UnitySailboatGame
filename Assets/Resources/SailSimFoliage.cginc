// Shared by SailSim/Foliage and the cutout pass of Hidden/SailSim/GT, so the ground truth has the same outlines:
// where a leaf card is now (sway, and the turn of a distant tree's card towards the camera) and what of it is leaf.
#ifndef SAILSIM_FOLIAGE_INCLUDED
#define SAILSIM_FOLIAGE_INCLUDED

sampler2D _SailSimFoliageTex;        // the atlas (FoliageAtlas.cs): r brightness, g leaf 1 / bark 0, b warmth of the bark, a cutout
float4 _SailSimFoliageTex_TexelSize;
float4 _SailSimWindA;                // towards x, towards z, mean speed, gust strength
float _SailSimTime;

struct FoliageIn
{
    float4 vertex : POSITION;
    float3 normal : NORMAL;
    float4 color : COLOR;            // rgb leaf tint, a how open the place is (0 deep in the crown)
    float4 uv : TEXCOORD0;           // xy atlas, z how far it bends in a full wind (m), w leaf flutter 0-1
    float2 corner : TEXCOORD1;       // distant trees: the corner from the card's middle (m), else 0
};

// the world position and normal of a vertex, seen from camPos
float3 foliagePoint(FoliageIn v, float3 camPos, out float3 n)
{
    float3 wp = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1.0)).xyz;
    n = mul((float3x3)unity_ObjectToWorld, v.normal);
    if (abs(v.corner.x) + abs(v.corner.y) > 0.0)
    {
        float3 d = normalize(camPos - wp);
        float3 right = normalize(cross(float3(0, 1, 0), d + float3(1e-4, 0, 0)));
        // upright, but tipped back when looked down on, so a wood seen from above is not a set of lines
        float3 up = normalize(lerp(float3(0, 1, 0), cross(d, right), 0.8 * smoothstep(0.35, 0.8, abs(d.y))));
        wp += right * v.corner.x + up * v.corner.y;
        n = normalize(0.75 * right * sign(v.corner.x) + 0.35 * d + float3(0, 0.35 + 0.35 * sign(v.corner.y), 0));
    }
    float s = saturate(_SailSimWindA.z / 14.0), t = _SailSimTime;
    float along = dot(wp.xz, _SailSimWindA.xy), ph = dot(wp.xz, float2(0.13, 0.17));
    float gust = 0.55 + 0.45 * sin(t * 0.8 - along * 0.07);
    wp.xz += _SailSimWindA.xy * (v.uv.z * s * (0.7 * gust + 0.25 * sin(t * 2.1 + ph)));
    wp += v.uv.w * s * 0.05 * float3(sin(t * 4.7 + wp.y * 2.1 + ph * 9.0), sin(t * 5.9 + wp.x * 2.7), sin(t * 5.3 + wp.z * 2.3));
    return wp;
}

#endif
