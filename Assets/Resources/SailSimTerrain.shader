// Vertex-colour terrain for SailSim. Diffuse lighting from the main directional light + SH ambient,
// distance fog identical to SailSim/Water (smoothstep(_FogStart, _FogEnd, distance) to _HorizonColor).
//
// Vertex alpha 1 (classic islands, trees): exactly the shading it always had.
// Vertex alpha below 0.975 (the newer island looks, IslandManager.LookAlpha): alpha = 0.95 - 0.9 x rock, and
//   - rock gets strata (world height), weathering streaks, grain and a rough normal, independent of the mesh's
//     vertex spacing (cliff faces are only a vertex or two tall); sand and ground get a fine grain;
//   - the waterline: a dark wet and weed band (0.5-2 m on rock, less on sand) and a broken band of wash and foam,
//     both from the height above the actual wave surface (the same Gerstner waves as SailSim/Water, _SailSimTime);
//   - wrapped light and some sky fill, so faces turned from the sun stay grey rather than black.
Shader "SailSim/Terrain"
{
    Properties
    {
        _HorizonColor ("Horizon / fog colour", Color) = (0.66, 0.77, 0.87, 1)
        _FogStart ("Fog start", Float) = 120
        _FogEnd ("Fog end", Float) = 900
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            Cull Back
            ZWrite On

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.5
            #pragma multi_compile _ SHADOWS_SCREEN
            #include "UnityCG.cginc"
            #include "UnityLightingCommon.cginc"
            #include "AutoLight.cginc"
            #include "SailSimSky.cginc"

            fixed4 _HorizonColor;
            float _FogStart;
            float _FogEnd;
            float4 _SailSimWaveA[8];
            float4 _SailSimWaveB[8];
            float _SailSimTime;
            float _SailSimLightFloor;    // appearance: scales the minimum light and the wash foam (0 = unset = 1)

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 color : COLOR;
                float4 rockc : TEXCOORD1;    // look meshes: the rock colour under the vertex
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldPos : TEXCOORD0;
                float3 nrm : TEXCOORD1;
                float4 col : COLOR0;
                float4 rockc : TEXCOORD2;
                SHADOW_COORDS(3)
            };

            // integer hash of a lattice point: no period over any world the sim builds
            float hash3(float3 p)
            {
                int3 q = (int3)floor(p);
                uint h = (uint)q.x * 73856093u ^ (uint)q.y * 19349663u ^ (uint)q.z * 83492791u;
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFFu) * (1.0 / 16777215.0);
            }

            float vnoise(float3 x)
            {
                float3 i = floor(x);
                float3 f = frac(x);
                f = f * f * (3.0 - 2.0 * f);
                return lerp(lerp(lerp(hash3(i + float3(0, 0, 0)), hash3(i + float3(1, 0, 0)), f.x),
                                 lerp(hash3(i + float3(0, 1, 0)), hash3(i + float3(1, 1, 0)), f.x), f.y),
                            lerp(lerp(hash3(i + float3(0, 0, 1)), hash3(i + float3(1, 0, 1)), f.x),
                                 lerp(hash3(i + float3(0, 1, 1)), hash3(i + float3(1, 1, 1)), f.x), f.y), f.z);
            }

            v2f vert (appdata v)
            {
                v2f o;
                float4 wp = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1.0));
                o.worldPos = wp.xyz;
                o.nrm = UnityObjectToWorldNormal(v.normal);
                o.pos = mul(UNITY_MATRIX_VP, wp);
                o.col = v.color;
                o.rockc = v.rockc;
                TRANSFER_SHADOW(o);
                return o;
            }

            // the newer island looks (see the header)
            float3 lookShade(v2f i, float3 N, float3 L, float shadow)
            {
                float3 wp = i.worldPos;
                float rock = saturate((0.95 - i.col.a) / 0.9);
                float steep = 1.0 - abs(N.y);
                float3 base = i.col.rgb;
                // steep faces are rock whatever the vertices above and below them are (a cliff is a vertex or two tall)
                float face = smoothstep(0.45, 0.7, steep) * step(0.5, i.rockc.a);
                base = lerp(base, i.rockc.rgb, face);
                rock = max(rock, face);

                if (rock > 0.01)
                {
                    float s1 = vnoise(float3(wp.x * 0.05, wp.y * 0.8, wp.z * 0.05));        // beds, by height
                    float s2 = vnoise(float3(wp.x * 0.4, wp.y * 2.6, wp.z * 0.4));           // thin layers
                    float streak = vnoise(float3(wp.x * 1.1, wp.y * 0.1, wp.z * 1.1));       // runs down the face
                    float grain = vnoise(wp * 3.3);
                    float k = rock * (0.45 + 0.55 * steep);
                    base *= 1.0 + k * ((0.6 * s1 + 0.25 * s2 + 0.15 * grain - 0.5) * 0.9 + (streak - 0.5) * 0.4 * steep);
                    // joints: two sets of near-vertical planes and the bedding, thin straight dark lines, broken into
                    // pieces (a line shows where its own noise allows)
                    float2 j1d = float2(0.83, 0.56), j2d = float2(-0.37, 0.93);
                    float jw = vnoise(wp * 0.6 + 4.4);
                    float l1 = abs(frac(dot(wp.xz, j1d) / 2.3 + 0.12 * jw) - 0.5);
                    float l2 = abs(frac(dot(wp.xz, j2d) / 3.1 + 0.12 * jw + 0.4) - 0.5);
                    float l3 = abs(frac(wp.y / 1.7 + 0.25 * vnoise(wp * 0.3 + 1.9)) - 0.5);
                    float on1 = step(0.45, vnoise(float3(wp.x * 0.4, wp.y * 0.25, wp.z * 0.4) + 3.0));
                    float on2 = step(0.5, vnoise(float3(wp.x * 0.4, wp.y * 0.25, wp.z * 0.4) + 9.0));
                    float on3 = step(0.4, vnoise(wp * 0.35 + 5.0));
                    float crack = saturate(on1 * (1.0 - smoothstep(0.0, 0.02, l1)) + on2 * (1.0 - smoothstep(0.0, 0.016, l2))
                                         + on3 * 0.7 * (1.0 - smoothstep(0.0, 0.02, l3)));
                    base *= 1.0 - rock * 0.2 * crack;
                    // crevices: darker where the surface bends sharply (per metre, from screen derivatives)
                    float curv = length(fwidth(i.nrm)) / max(length(fwidth(wp)), 1e-3);
                    base *= 1.0 - rock * 0.35 * saturate(curv * 0.5 - 0.1);
                    float3 pn = float3(vnoise(wp * 0.45 + 1.3), vnoise(wp * 0.45 + 7.1), vnoise(wp * 0.45 + 13.7)) - 0.5;
                    float3 pn2 = float3(vnoise(wp * 1.7 + 3.3), vnoise(wp * 1.7 + 9.1), vnoise(wp * 1.7 + 5.7)) - 0.5;
                    float3 pn3 = float3(vnoise(wp * 4.1 + 2.2), vnoise(wp * 4.1 + 6.6), vnoise(wp * 4.1 + 11.1)) - 0.5;
                    N = normalize(N + rock * (1.3 * pn + 0.7 * pn2 + 0.35 * pn3));
                }
                else
                {
                    float g = 0.6 * vnoise(wp * 2.3) + 0.4 * vnoise(wp * 7.1);
                    // vegetated ground (green over red and blue): meadow, scrub and dry patches at field scale, tussocks
                    // close by, so a green shore is not one flat tone
                    float veg = saturate((base.g - max(base.r, base.b)) * 9.0);
                    if (veg > 0.01)
                    {
                        float dist = length(_WorldSpaceCameraPos - wp);
                        float m1 = vnoise(float3(wp.x * 0.011, 1.3, wp.z * 0.011));     // fields, ~90 m
                        float m2 = vnoise(float3(wp.x * 0.043, 7.7, wp.z * 0.043));     // patches, ~25 m
                        float m3 = vnoise(float3(wp.x * 0.17, 4.1, wp.z * 0.17));       // clumps, ~6 m
                        float lum = dot(base, float3(0.33, 0.34, 0.33));
                        float3 dryC = float3(1.55, 1.25, 0.55) * lum;                   // straw, yellowed grass
                        float3 scrubC = base * float3(0.5, 0.64, 0.54);                // darker, bluer scrub and heath
                        float3 lushC = base * float3(0.85, 1.12, 0.72);
                        float dryK = smoothstep(0.42, 0.68, 0.65 * m1 + 0.35 * m2) * 0.8;
                        float scrubK = smoothstep(0.5, 0.7, 0.55 * m3 + 0.45 * m2) * 0.85 * (1.0 - 0.6 * dryK);
                        float lushK = smoothstep(0.45, 0.7, 1.0 - (0.6 * m1 + 0.4 * m3)) * 0.7;
                        float3 v3 = lerp(base, lushC, lushK * veg);
                        v3 = lerp(v3, dryC, dryK * veg);
                        v3 = lerp(v3, scrubC, scrubK * veg);
                        base = v3 * (1.0 + veg * (m2 - 0.5) * 0.5);            // light and dark patches
                        // tussocks and grain near the camera only (they would shimmer far off)
                        float near = saturate(1.0 - dist / 140.0);
                        float tus = 0.55 * vnoise(wp * 1.4 + 2.7) + 0.45 * vnoise(wp * 4.3 + 8.1);
                        base *= 1.0 + veg * near * (tus - 0.5) * 0.32;
                        float3 gn = float3(vnoise(wp * 1.9 + 1.1), 0.5, vnoise(wp * 1.9 + 5.3)) - 0.5;
                        N = normalize(N + veg * near * 0.45 * gn);
                    }
                    base *= 1.0 + (g - 0.5) * 0.14 * (1.0 - 0.5 * veg);
                }

                float foam = 0.0;
                if (wp.y < 5.0)
                {
                    float t = _SailSimTime;
                    float wy = 0.0, amp = 0.0;
                    [unroll]
                    for (int w = 0; w < 8; w++)
                    {
                        float4 A = _SailSimWaveA[w];
                        float4 B = _SailSimWaveB[w];
                        wy += A.w * sin(A.z * (A.x * wp.x + A.y * wp.z) - B.x * t + B.y);
                        amp += A.w;
                    }
                    float hw = wp.y - wy;                                      // m above the water here, now
                    float bn = vnoise(float3(wp.x * 0.12, 3.7, wp.z * 0.12));
                    // wet rock (spray and swash reach higher on rock, and in a swell), a dark weed band at the bottom
                    float wetTop = lerp(0.25 + 0.25 * bn, 0.5 + 1.5 * bn, rock) + 0.6 * amp;
                    float wet = 1.0 - smoothstep(0.55 * wetTop, wetTop, hw);
                    base = lerp(base, base * float3(0.58, 0.57, 0.54), wet * 0.85);
                    float weed = (1.0 - smoothstep(0.05, 0.35 + 0.35 * bn + 0.3 * amp, hw)) * rock;
                    base = lerp(base, float3(0.23, 0.22, 0.17), weed * 0.7);
                    // wash: a broken, moving band of foam where the waves meet the land
                    float fn = vnoise(float3(wp.x * 0.6 + t * 0.25, t * 0.45, wp.z * 0.6));
                    float fn2 = vnoise(float3(wp.x * 2.2, t * 1.2, wp.z * 2.2));
                    float band = (1.0 - smoothstep(0.0, 0.15 + 0.35 * fn + 0.3 * amp, hw)) * smoothstep(-0.5, -0.05, hw);
                    foam = saturate(band * (0.75 * fn + 0.65 * fn2 - 0.15) * 1.8);
                }

                float ndl = dot(N, L);
                float wrap = saturate((ndl + 0.35) / 1.35);
                float3 ambient = ShadeSH9(float4(N, 1.0));
                float3 sky = ShadeSH9(float4(0.0, 1.0, 0.0, 1.0));
                float3 light = 1.1 * ambient + _LightColor0.rgb * (wrap * 0.9 * shadow) + sky * 0.3 * (1.0 - saturate(ndl));
                float lf = _SailSimLightFloor > 0.0 ? _SailSimLightFloor : 1.0;
                light = max(light, float3(0.42, 0.44, 0.48) * (lf * lerp(0.75, 1.0, shadow)));
                float3 col = base * light;
                return lerp(col, float3(0.9, 0.93, 0.95) * max(light, 0.75 * lf), foam);
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float3 N = normalize(i.nrm);
                float3 L = normalize(_WorldSpaceLightPos0.xyz);
                // shadows of trees, buildings and masts lying on the ground
                float shadow = lerp(1.0, SHADOW_ATTENUATION(i), 0.85);
                float3 col;
                if (i.col.a > 0.975)
                {
                    float ndl = saturate(dot(N, L));
                    float3 ambient = ShadeSH9(float4(N, 1.0));
                    float3 light = ambient + _LightColor0.rgb * (ndl * shadow);
                    light = max(light, float3(0.2, 0.2, 0.2) * (_SailSimLightFloor > 0.0 ? _SailSimLightFloor : 1.0));

                    col = i.col.rgb * light;
                }
                else col = lookShade(i, N, L, shadow);

                float dist = length(_WorldSpaceCameraPos - i.worldPos);
                float fog = smoothstep(_FogStart, _FogEnd, dist);
                col = lerp(col, SailSimFogColor((i.worldPos - _WorldSpaceCameraPos) / max(dist, 1e-4), _HorizonColor.rgb), fog);

                return fixed4(col, 1.0);
            }
            ENDCG
        }

        // puts the ground into the camera's depth, which screen space shadows are worked out from
        Pass
        {
            Tags { "LightMode"="ShadowCaster" }
            Cull Back
            ZWrite On

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_shadowcaster
            #include "UnityCG.cginc"

            struct v2f
            {
                V2F_SHADOW_CASTER;
            };

            v2f vert (appdata_base v)
            {
                v2f o;
                TRANSFER_SHADOW_CASTER_NORMALOFFSET(o)
                return o;
            }

            float4 frag (v2f i) : SV_Target
            {
                SHADOW_CASTER_FRAGMENT(i)
            }
            ENDCG
        }
    }
    Fallback Off
}
