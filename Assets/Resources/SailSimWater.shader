// Gerstner water. Wave maths must match EnvironmentManager.cs exactly:
//   theta = k * (d.x * x0 + d.z * z0) - omega * t + phi
//   P = (x0 + sum Q*A*d.x*cos, sum A*sin, z0 + sum Q*A*d.z*cos)
//   N = normalize(-sum d.x*k*A*cos, 1 - sum Q*k*A*sin, -sum d.z*k*A*cos)
// _SailSimWaveA[i] = (d.x, d.z, k, A); _SailSimWaveB[i] = (omega, phi, Q, 0)
// The waves of the boats come baked in a texture (SailSimWakes.cginc, BoatWake.PushNearest).
// Whirlpool funnels must match EnvironmentManager.DipHeight (physics sees them):
// _SailSimDipA[i] = (cx, cz, radius, depth), _SailSimDipB[i] = (spin dir, spin rate, turns, arms),
// _SailSimDipCount = number in use. The foam spiral matches Whirlpool.CurrentAt's stream lines.
Shader "SailSim/Water"
{
    Properties
    {
        _DeepColor ("Deep colour", Color) = (0.02, 0.13, 0.24, 1)
        _ShallowColor ("Shallow colour", Color) = (0.08, 0.40, 0.50, 1)
        _CrestColor ("Crest colour", Color) = (0.60, 0.80, 0.85, 1)
        _SkyColor ("Sky reflection colour", Color) = (0.50, 0.70, 0.90, 1)
        _HorizonColor ("Horizon / fog colour", Color) = (0.66, 0.77, 0.87, 1)
        _SunDir ("Direction towards sun", Vector) = (0.4, 0.6, 0.3, 0)
        _SunColor ("Sun colour", Color) = (1, 0.96, 0.88, 1)
        _FogStart ("Fog start", Float) = 120
        _FogEnd ("Fog end", Float) = 900
        _WaveHeight ("Wave height (for crests)", Float) = 0.4
        _Shininess ("Sun shininess", Float) = 300
        _ReferenceStrength ("World-fixed foam flecks (0 = off)", Range(0, 1)) = 1
        _GridStrength ("World-fixed 10 m / 50 m grid lines (0 = off)", Range(0, 1)) = 0
        _DetailStrength ("Small ripples (0 = off)", Range(0, 2)) = 1
        _WaterLight ("Light on foam, sand, flecks (appearance)", Color) = (1, 1, 1, 1)
        _ShallowTint ("Shallow water over sand", Color) = (0.10, 0.55, 0.55, 1)
        _SandColor ("Sand seen through the water", Color) = (0.80, 0.74, 0.56, 1)
        _SssColor ("Light through the crests", Color) = (0.05, 0.42, 0.36, 1)
        _RippleTex ("Small wind waves (WaterTextures)", 2D) = "black" {}
        _FoamTex ("Foam (WaterTextures)", 2D) = "gray" {}
        _ShallowDepth ("Depth the bottom shows through (m)", Float) = 4
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" "Queue"="Geometry" }
        Pass
        {
            Tags { "LightMode"="ForwardBase" }   // so the skybox reflection (unity_SpecCube0) is set
            Cull Back
            ZWrite On

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            // the lower graphics levels (GraphicsOptions): fewer layers of detail, the same waves and colours
            #pragma multi_compile _ SAILSIM_WATER_SIMPLE
            #include "UnityCG.cginc"
            #include "SailSimSky.cginc"
            #include "SailSimWakes.cginc"

            float4 _SailSimWaveA[8];
            float4 _SailSimWaveB[8];
            float _SailSimTime;
            float4 _SailSimDipA[4];
            float4 _SailSimDipB[4];
            float _SailSimDipCount;
            // planar reflection of the camera that is drawing (WaterEffects): rgb, a = something was drawn there
            sampler2D _SailSimReflTex;
            float _SailSimReflOn;
            // foam round objects in the water: segments (x1, z1, x2, z2) and (radius, strength, 0, 0)
            float4 _SailSimFoamSeg[32];
            float4 _SailSimFoamInfo[32];
            float _SailSimFoamCount;
            // the wind field (EnvironmentManager.PushWindGlobals, same speed as GetWind)
            float4 _SailSimWindA;        // towards x, towards z, mean speed, gust strength
            float4 _SailSimWindB;        // gust period, front travel speed, gust phase 0, phase 1
            float4 _SailSimWindC;        // gust phase 2
            float4 _SailSimWindPatch[8]; // x, z, radius, factor
            float _SailSimWindPatchCount;

            fixed4 _DeepColor;
            fixed4 _ShallowColor;
            fixed4 _CrestColor;
            fixed4 _SkyColor;
            fixed4 _HorizonColor;
            float4 _SunDir;
            fixed4 _SunColor;
            fixed4 _WaterLight;
            fixed4 _ShallowTint;
            fixed4 _SandColor;
            fixed4 _SssColor;
            float _ShallowDepth;
            float _FogStart;
            float _FogEnd;
            float _WaveHeight;
            float _Shininess;
            float _ReferenceStrength;
            float _GridStrength;
            float _DetailStrength;
            sampler2D _SailSimSeabedTex;
            sampler2D _RippleTex;        // WaterTextures: slopes of small wind waves, and their squares
            sampler2D _FoamTex;          // lace, froth
            float4 _SailSimSeabedRect;

            struct appdata
            {
                float4 vertex : POSITION;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldPos : TEXCOORD0;
                float3 nrm : TEXCOORD1;
                float2 restXZ : TEXCOORD2;   // undisplaced world position: fixed to the world, not to the waves
                float jac : TEXCOORD3;       // 1 - sum Q k A sin: falls towards 0 where crests pinch (whitecaps)
                float4 scr : TEXCOORD4;      // screen position, for the planar reflection
            };

            float hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float valueNoise(float2 p)
            {
                float2 i = floor(p);
                float2 f = frac(p);
                f = f * f * (3.0 - 2.0 * f);
                float a = hash21(i);
                float b = hash21(i + float2(1.0, 0.0));
                float c = hash21(i + float2(0.0, 1.0));
                float d = hash21(i + float2(1.0, 1.0));
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
            }

            // Anti-aliased grid lines every `spacing` metres, `width` metres wide.
            float gridLines(float2 p, float2 fw, float spacing, float width)
            {
                float2 d = abs(frac(p / spacing - 0.5) - 0.5) * spacing;
                float2 l = 1.0 - smoothstep(float2(width, width), float2(width, width) + fw, d);
                return max(l.x, l.y);
            }

            // Foam flecks anchored to world coordinates, so motion over the ground is visible.
            float flecksPattern(float2 p, float footprint)
            {
                // thin scraps of old foam in loose patches, not a pattern of blobs
                float n = valueNoise(p / 7.0) * 0.6 + valueNoise(p / 23.0) * 0.4;
                float m = valueNoise(p * 1.3 + 4.0) * 0.6 + valueNoise(p * 3.7) * 0.4;
                float l = tex2D(_FoamTex, p / 3.1 + 0.07 * m).g;
                return smoothstep(0.5, 0.75, n) * smoothstep(0.5, 0.75, m) * smoothstep(0.45, 0.85, l) * saturate(1.0 - footprint / 0.6);
            }

            // Optional faint 10 m grid with bolder 50 m lines (world-fixed reference).
            float gridPattern(float2 p)
            {
                float2 fw = fwidth(p);
                float footprint = max(fw.x, fw.y);
                float minor = gridLines(p, fw, 10.0, 0.06) * saturate(1.0 - footprint / 1.5);
                float major = gridLines(p, fw, 50.0, 0.18) * saturate(1.0 - footprint / 6.0);
                return saturate(minor * 0.55 + major * 0.9);
            }

            // One layer of small wind waves: a tile of `size` metres drifting downwind at the speed its waves run, read
            // twice at angles to either side, so that the pattern keeps changing and its repeats do not show.
            // xy = slope in world x, z; z = variance of the slopes too small for the pixel.
            float3 rippleLayer(float2 q, float size, float speed, float t, float2 tw)
            {
                const float2 r1 = float2(0.9397, 0.3420), r2 = float2(0.8829, -0.4695);
                q.y -= speed * t;
                float2 q1 = float2(q.x * r1.x - q.y * r1.y, q.x * r1.y + q.y * r1.x) / size;
                float2 q2 = float2(q.x * r2.x - (q.y + 0.35 * speed * t) * r2.y, q.x * r2.y + (q.y + 0.35 * speed * t) * r2.x) / (size * 0.77) + 0.37;
                float3 a = tex2D(_RippleTex, q1).xyz;
                #ifdef SAILSIM_WATER_SIMPLE
                float2 sa = float2(a.x * r1.x + a.y * r1.y, -a.x * r1.y + a.y * r1.x);
                return float3(sa.x * float2(tw.y, -tw.x) + sa.y * tw, max(0.0, a.z - dot(a.xy, a.xy)));
                #endif
                float3 b = tex2D(_RippleTex, q2).xyz;
                float var_ = max(0.0, a.z - dot(a.xy, a.xy)) + max(0.0, b.z - dot(b.xy, b.xy));
                float2 s = float2(a.x * r1.x + a.y * r1.y, -a.x * r1.y + a.y * r1.x)
                         + float2(b.x * r2.x + b.y * r2.y, -b.x * r2.y + b.y * r2.x);
                // from across and along the wind to world x, z
                return float3((s.x * float2(tw.y, -tw.x) + s.y * tw) * 0.7071, var_ * 0.5);
            }

            // Cheap caustics: bright, thin, slowly moving web where two noise fields cross.
            float caustics(float2 p, float t)
            {
                float a = valueNoise(p * 0.9 + float2(t * 0.35, t * 0.2));
                float b = valueNoise(p * 1.1 + float2(-t * 0.25, t * 0.3) + 17.0);
                float c = 1.0 - abs(a - b) * 2.0;
                return pow(saturate(c), 10.0);
            }

            // Ground height under the water (m), or a deep value away from the islands.
            float seabedHeight(float2 p)
            {
                if (_SailSimSeabedRect.z <= 0.0) return -1000.0;
                float2 uv = (p - _SailSimSeabedRect.xy) * _SailSimSeabedRect.zw;
                if (any(uv < 0.0) || any(uv > 1.0)) return -1000.0;
                return tex2Dlod(_SailSimSeabedTex, float4(uv, 0.0, 0.0)).r;
            }

            // wind speed at p (m/s): EnvironmentManager.GetWind's speed (patches, gust fronts travelling downwind)
            float windSpeedAt(float2 p, float t)
            {
                float patchK = 1.0;
                [loop]
                for (int i = 0; i < 8; i++)
                {
                    if (i >= (int)_SailSimWindPatchCount) break;
                    float4 P = _SailSimWindPatch[i];
                    float d = length(p - P.xy) / max(P.z, 1.0);
                    if (d >= 1.0) continue;
                    float w = smoothstep(0.0, 1.0, saturate((1.0 - d) * 2.0));
                    patchK *= lerp(1.0, P.w, w);
                }
                float speed = _SailSimWindA.z * patchK;
                if (_SailSimWindA.w > 0.0)
                {
                    float2 tw = _SailSimWindA.xy;
                    float along = p.x * tw.x + p.y * tw.y;
                    float across = p.x * tw.y - p.y * tw.x;
                    float tt = t - along / _SailSimWindB.y + across * 0.02;
                    float per = _SailSimWindB.x;
                    float n = 0.55 * sin(6.2831853 * tt / per + _SailSimWindB.z)
                            + 0.30 * sin(6.2831853 * tt / (per * 0.43) + _SailSimWindB.w)
                            + 0.15 * sin(6.2831853 * tt / (per * 0.19) + _SailSimWindC.x);
                    speed = max(0.0, speed * (1.0 + _SailSimWindA.w * n));
                }
                return speed;
            }

            // foam and wash round the objects standing in the water (marks, rocks, piles, pens)
            float objectFoam(float2 p, float t, float waveH, float footprint)
            {
                float f = 0.0;
                [loop]
                for (int k = 0; k < 32; k++)
                {
                    if (k >= (int)_SailSimFoamCount) break;
                    float4 sg = _SailSimFoamSeg[k];
                    float4 inf = _SailSimFoamInfo[k];
                    float2 ab = sg.zw - sg.xy;
                    float tt = saturate(dot(p - sg.xy, ab) / max(dot(ab, ab), 1e-4));
                    float d = length(p - (sg.xy + ab * tt)) - inf.x;
                    float band = ((0.35 + 1.1 * waveH) * inf.y + 0.15 * min(inf.x, 3.0));
                    if (d > band * 3.0 || d < -0.4) continue;
                    float n = valueNoise(p * 2.3 + float2(t * 0.7, -t * 0.5)) * 0.6 + valueNoise(p * 5.7 - float2(t * 0.9, t * 0.4)) * 0.4;
                    float dd = max(d, 0.0);
                    float ring = 1.0 - smoothstep(0.0, band, dd);
                    float pulse = 0.5 + 0.5 * sin(dd * 7.0 - t * 2.3 + n * 4.0);
                    float on = smoothstep(0.32, 0.68, n * 0.7 + pulse * 0.45) * saturate(0.4 + waveH * 1.2);
                    float wash = (1.0 - smoothstep(band, band * 3.0, dd)) * smoothstep(0.5, 0.78, n) * saturate(waveH * 1.6) * 0.45;
                    float contact = (1.0 - smoothstep(0.0, 0.1 + 0.3 * waveH, dd)) * (0.55 + 0.35 * n) * saturate(0.5 + waveH);
                    f = max(f, max(max(ring * on, wash), contact));
                }
                return f * saturate(1.3 - footprint / 0.8);
            }

            // Funnel depth of one dip at p (<= 0), with its gradient.
            float dipOne(float2 p, float4 A, out float2 grad)
            {
                grad = float2(0.0, 0.0);
                float2 rel = p - A.xy;
                float d2 = dot(rel, rel);
                float R = A.z;
                if (d2 >= R * R || R <= 0.0) return 0.0;
                float d = sqrt(d2);
                float a = 1.0 - d / R;
                float core = 0.15 * R;
                float e = exp(-d2 / (core * core));
                float shape = 0.55 + 0.45 * e;
                float dh = -A.w * (-2.0 * a / R * shape - a * a * 0.9 * e * d / (core * core));
                grad = rel / max(d, 1e-4) * dh;
                return -A.w * a * a * shape;
            }

            // Foam, dark-water and stream-band weights of the whirlpool spirals at p.
            void whirlpoolShade(float2 p, float footprint, out float dark, out float band, out float foam)
            {
                dark = 0.0; band = 0.0; foam = 0.0;
                float t = _SailSimTime;
                [loop]
                for (int i = 0; i < 4; i++)
                {
                    if (i >= (int)_SailSimDipCount) break;
                    float4 A = _SailSimDipA[i];
                    float4 B = _SailSimDipB[i];
                    float2 rel = p - A.xy;
                    float d = length(rel);
                    float R = A.z;
                    if (d >= R) continue;
                    float2 g;
                    float depthK = saturate(-dipOne(p, A, g) / max(A.w, 1e-3));
                    dark = max(dark, pow(depthK, 0.8));

                    // the stream lines (same spiral and phase as Whirlpool.CurrentAt)
                    float dir = B.x, turns = B.z, arms = B.w;
                    float outerR = R * 0.97;
                    float armLen = outerR - 0.6;
                    float sArm = saturate((outerR - d) / armLen);
                    float x = 6.2831853 * turns * sArm + t * B.y;
                    float phi = atan2(rel.y, rel.x);
                    float q = (phi - dir * x) / (6.2831853 / arms);
                    float f = abs(frac(q + 0.5) - 0.5);
                    float spacing = armLen / (turns * arms);
                    float ld = f * spacing;                                  // m to the nearest line
                    float fadeArm = saturate(sArm * 8.0) * saturate((1.0 - sArm) * 6.0);

                    float b = exp(-(ld / 1.6) * (ld / 1.6)) * fadeArm;
                    band = max(band, b);

                    // bright foam line with pulses running inwards
                    float w = lerp(0.4, 0.12, sArm);
                    float pulse = frac(sArm * 8.0 - t * 1.4);
                    float pulseK = 0.4 + 0.6 * smoothstep(0.0, 1.0, 1.0 - abs(pulse - 0.5) * 2.0);
                    float foamLine = exp(-(ld / w) * (ld / w)) * pulseK;

                    // finer broken streaks between the lines, drawn along the flow
                    float sub = 5.0;
                    float q2 = q * sub;
                    float f2 = abs(frac(q2 + 0.5) - 0.5);
                    float lane = frac(floor(q2) / (sub * arms));               // same lane id across the atan2 seam
                    float n = valueNoise(float2(sArm * 22.0 - t * 1.6, lane * 37.0));
                    float streak = (1.0 - smoothstep(0.04, 0.16, f2)) * smoothstep(0.5, 0.78, n);
                    streak *= saturate(1.0 - footprint / 0.6);

                    // churning white water round the rim, and a frothy ring close to the core
                    float u = d / R;
                    float churn = (0.5 + 0.5 * sin(phi * 13.0 + dir * t * 2.1 + d * 0.7))
                                * (0.5 + 0.5 * sin(phi * 7.0 - dir * t * 1.3 - d * 1.1));
                    float rim = exp(-((u - 0.9) / 0.06) * ((u - 0.9) / 0.06)) * smoothstep(0.25, 0.7, churn);
                    float coreRing = exp(-((d - 1.6) / 0.7) * ((d - 1.6) / 0.7)) * (0.6 + 0.4 * churn);

                    foam = max(foam, max(foamLine, streak * 0.55) * fadeArm);
                    foam = max(foam, rim * 0.55);
                    foam = max(foam, coreRing * 0.7);
                }
            }

            v2f vert (appdata v)
            {
                v2f o;
                float3 p0 = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1.0)).xyz;
                float t = _SailSimTime;

                float3 disp = float3(0.0, 0.0, 0.0);
                float nx = 0.0;
                float ny = 1.0;
                float nz = 0.0;

                [unroll]
                for (int i = 0; i < 8; i++)
                {
                    float4 A = _SailSimWaveA[i];
                    float4 B = _SailSimWaveB[i];
                    float th = A.z * (A.x * p0.x + A.y * p0.z) - B.x * t + B.y;
                    float s;
                    float c;
                    sincos(th, s, c);
                    float qa = B.z * A.w * c;
                    disp.x += A.x * qa;
                    disp.z += A.y * qa;
                    disp.y += A.w * s;
                    float wa = A.z * A.w;
                    nx -= A.x * wa * c;
                    nz -= A.y * wa * c;
                    ny -= B.z * wa * s;
                }

                float3 wp = p0 + disp;
                o.jac = ny;

                // the waves of the boats (their slope comes in per pixel); far out the grid is too coarse for them
                float far_ = distance(p0.xz, _WorldSpaceCameraPos.xz);
                if (_SailSimWakeCount > 0.5) wp.y += SailSimWakes(wp.xz).x * (1.0 - smoothstep(120.0, 260.0, far_));

                // Whirlpool funnels.
                [loop]
                for (int k = 0; k < 4; k++)
                {
                    if (k >= (int)_SailSimDipCount) break;
                    float2 g;
                    wp.y += dipOne(wp.xz, _SailSimDipA[k], g);
                    nx -= g.x * ny;
                    nz -= g.y * ny;
                }

                o.worldPos = wp;
                o.restXZ = p0.xz;
                o.nrm = normalize(float3(nx, ny, nz));
                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1.0));
                o.scr = ComputeNonStereoScreenPos(o.pos);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float t = _SailSimTime;
                float3 toCam = _WorldSpaceCameraPos - i.worldPos;
                float dist = length(toCam);
                float3 V = toCam / max(dist, 1e-4);
                float2 fwp = fwidth(i.worldPos.xz);
                float footprint = max(fwp.x, fwp.y);
                float3 sunDir = normalize(_SunDir.xyz);

                // normal: the big waves plus small ripples; flattened far away to avoid aliasing sparkle
                float flatten = smoothstep(150.0, 600.0, dist);
                // the wind on the water: ripples follow the local wind (gust fronts, gust and calm patches), in cat's
                // paws drifting downwind; under ~2 m/s the water goes glassy
                float windS = windSpeedAt(i.worldPos.xz, t);
                float2 drift = _SailSimWindA.xy * (t * 0.6 * max(2.0, _SailSimWindA.z));
                float paw = valueNoise((i.worldPos.xz - drift) / 48.0) * 0.6;
                #ifdef SAILSIM_WATER_SIMPLE
                paw += 0.2;
                #else
                paw += valueNoise((i.worldPos.xz - drift * 1.3) / 17.0) * 0.4;
                #endif
                float rough = pow(saturate(windS / 6.5), 0.8) * lerp(0.5, 1.4, paw);
                // the boats' waves; the water a hull has churned lies smooth and foamy behind it
                float4 wake = _SailSimWakeCount > 0.5 ? SailSimWakes(i.worldPos.xz) : 0.0;
                rough *= 1.0 - 0.6 * smoothstep(0.05, 0.5, wake.w);

                // small waves in three sizes; what a pixel cannot show of them any more counts as roughness
                float2 tw0 = _SailSimWindA.xy;
                tw0 = dot(tw0, tw0) > 1e-4 ? tw0 : float2(0.0, 1.0);
                float2 q0 = float2(i.worldPos.x * tw0.y - i.worldPos.z * tw0.x, dot(i.worldPos.xz, tw0));
                float3 r0 = rippleLayer(q0, 41.0, 2.6, t, tw0);
                float3 r1 = rippleLayer(q0 + 13.7, 11.3, 1.5, t, tw0);
                float3 r2 = rippleLayer(q0 + 5.1, 2.9, 0.75, t, tw0);
                float3 amp = float3(0.075, 0.095, 0.085) * (_DetailStrength * rough);
                float2 slope = r0.xy * amp.x + r1.xy * amp.y + r2.xy * amp.z;
                float sigma2 = 0.0012 + dot(float3(r0.z, r1.z, r2.z), amp * amp);
                float3 bigN = normalize(i.nrm);
                bigN = normalize(bigN + float3(-wake.y, 0.0, -wake.z) * (1.0 - smoothstep(0.8, 3.0, footprint)));
                float2 big = bigN.xz / max(bigN.y, 0.2);
                sigma2 += flatten * dot(big, big) * 0.5;
                float3 N = normalize(float3(big.x * (1.0 - 0.85 * flatten) - slope.x, 1.0, big.y * (1.0 - 0.85 * flatten) - slope.y));
                // seen at a flat angle the faces turned away are hidden behind those turned towards the eye
                float below = dot(N, V);
                N = normalize(N + V * max(0.0, 0.02 - below) * 1.5);

                float NdotV = saturate(dot(N, V));
                float sigma = sqrt(sigma2);
                // Schlick, water F0 = 0.02, averaged over the slopes in the pixel (after Bruneton et al. 2010)
                float fres = 0.02 + 0.98 * pow(1.0 - NdotV, 5.0 * exp(-2.69 * sigma)) / (1.0 + 22.7 * pow(sigma, 1.5));
                float ndl = saturate(dot(N, sunDir));

                // reflected sky: the skybox if there is one, else a horizon-to-zenith gradient
                float3 R = reflect(-V, N);
                R.y = abs(R.y) + 0.7 * sigma;                        // never the ground, and a rough surface a higher part of the sky
                R = normalize(R);
                float3 skyGrad = lerp(_HorizonColor.rgb, _SkyColor.rgb, saturate(R.y * 2.5));
                float3 sky = DecodeHDR(UNITY_SAMPLE_TEXCUBE_LOD(unity_SpecCube0, R, 1.0), unity_SpecCube0_HDR);
                float skyLum = dot(sky, float3(0.3, 0.59, 0.11));
                sky = skyLum > 0.02 ? lerp(skyGrad, sky, 0.8) : skyGrad;
                #ifdef SAILSIM_WATER_SIMPLE
                if (_SailSimSkyOn > 0.5) sky = SailSimSky(R, 2);
                #else
                if (_SailSimSkyOn > 0.5) sky = SailSimSky(R, 3);
                #endif
                // rough patches look darker (they reflect more of the higher sky), glassy ones brighter
                sky *= lerp(1.03, 0.9, saturate((rough - 0.35) * 1.1) * (1.0 - flatten));

                // the shore, islands, boats and buoys mirrored: strongest on calm water, broken up by the waves
                if (_SailSimReflOn > 0.5)
                {
                    float2 suv = i.scr.xy / i.scr.w;
                    float wob = (0.035 + 0.05 * saturate(rough)) * (0.4 + saturate(_WaveHeight / 0.6));
                    suv += float2(N.x, N.z) * wob / (1.0 + dist * 0.008);
                    float4 rf = tex2D(_SailSimReflTex, suv);
                    float keep = rf.a * lerp(0.95, 0.3, saturate(_WaveHeight / 1.2)) * lerp(1.0, 0.75, saturate(rough - 0.6));
                    sky = lerp(sky, rf.rgb, keep);
                }

                // water body: deep blue, a little lighter where the sun reaches into it
                float3 body = _DeepColor.rgb * (0.75 + 0.35 * ndl);
                body = lerp(body, _ShallowColor.rgb, 0.25 * (1.0 - NdotV) * ndl);
                // light that has gone in and comes out again: more on the slopes that face the eye, and near the crests
                float lift = saturate(0.5 + 0.5 * i.worldPos.y / max(_WaveHeight, 0.05));
                body = lerp(body, _ShallowColor.rgb, (0.07 + 0.2 * lift * lift) * saturate(0.35 + 1.6 * dot(N.xz, normalize(V.xz + 1e-4))));
                body = lerp(body, _ShallowColor.rgb * 1.15, 0.5 * smoothstep(0.02, 0.6, wake.w));   // air stirred in by the hull

                // shallows: turquoise over sand, with caustics, fading out with depth
                float depth = max(0.0, i.worldPos.y - seabedHeight(i.worldPos.xz));
                float shallow = exp(-depth / _ShallowDepth);
                if (shallow > 0.002)
                {
                    float3 sand = _SandColor.rgb * _WaterLight.rgb * (0.7 + 0.3 * ndl);
                    float3 seen = lerp(_ShallowTint.rgb, sand, exp(-depth / (1.3 * _ShallowDepth / 4.0)));
                    seen += caustics(i.worldPos.xz, t) * exp(-depth / 2.0) * 0.35 * saturate(1.0 - footprint / 0.5) * _WaterLight.rgb;
                    body = lerp(body, seen, shallow);
                }

                // light through the wave crests when looking towards the sun
                float crestK = saturate(i.worldPos.y / max(_WaveHeight, 0.05) * 0.6 + 0.3);
                float sss = pow(saturate(dot(V, -normalize(sunDir + N * 0.5))), 4.0) * crestK;
                body += _SssColor.rgb * sss * 0.55 * _SunColor.rgb;
                body = lerp(body, _CrestColor.rgb, saturate((i.worldPos.y / max(_WaveHeight, 0.05) - 0.3) * 2.0) * 0.12);

                #ifndef SAILSIM_WATER_SIMPLE
                if (_ReferenceStrength > 0.001)
                    body = lerp(body, float3(0.78, 0.90, 0.92) * _WaterLight.rgb, flecksPattern(i.restXZ, footprint) * _ReferenceStrength * 0.22);
                #endif
                if (_GridStrength > 0.001)
                    body = lerp(body, float3(0.78, 0.90, 0.92) * _WaterLight.rgb, gridPattern(i.restXZ) * _GridStrength * 0.5);

                float foam = 0.0;
                if (_SailSimDipCount > 0.5)
                {
                    float dark, band, wfoam;
                    whirlpoolShade(i.worldPos.xz, footprint, dark, band, wfoam);
                    body = lerp(body, float3(0.01, 0.045, 0.09), 0.8 * dark);
                    body = lerp(body, float3(0.30, 0.62, 0.70) * _WaterLight.rgb, 0.22 * band);
                    foam = max(foam, wfoam * 0.9);
                }

                // whitecaps where the crests pinch, and foam lapping on the shore
                float fn = valueNoise(i.restXZ * 0.7 + float2(t * 0.12, -t * 0.08)) * 0.6
                         + valueNoise(i.restXZ * 2.1 - float2(t * 0.2, t * 0.1)) * 0.4;
                float cap = saturate((0.88 - i.jac) / 0.4);
                foam = max(foam, smoothstep(1.0 - cap, 1.15 - cap, fn) * cap);
                // wind whitecaps: from about 6.5 m/s, more and bigger with the wind, on the crests, coming and going;
                // streaks of foam along the wind in a gale
                float wcap = smoothstep(6.5, 14.0, windS) * saturate(1.3 - footprint / 2.5);
                if (wcap > 0.001)
                {
                    float2 q = i.restXZ;
                    float cn = valueNoise(q * 0.42 + 3.1) * 0.6 + valueNoise(q * 1.3 + 7.3) * 0.28 + valueNoise(q * 3.9 + float2(t * 0.3, 0.0)) * 0.12;
                    float life = 0.5 + 0.5 * sin(t * 0.7 + valueNoise(q * 0.09 + 11.0) * 25.0);
                    float sumA = 0.0;
                    for (int wi = 0; wi < 8; wi++) sumA += _SailSimWaveA[wi].w;
                    float crest = smoothstep(-0.1, 0.45, i.worldPos.y / max(sumA, 0.03));
                    float th = 0.68 - 0.2 * wcap;
                    float c = smoothstep(th, th + 0.05, cn) * smoothstep(0.25, 0.6, life) * crest;
                    c *= 0.7 + 0.3 * smoothstep(0.3, 0.7, valueNoise(q * 6.5 - float2(t * 0.5, t * 0.2)));
                    float2 tw = _SailSimWindA.xy;
                    float al = dot(q, tw), ac = q.x * tw.y - q.y * tw.x;
                    float st = valueNoise(float2(al * 0.045, ac * 0.8)) * 0.7 + valueNoise(float2(al * 0.13, ac * 2.3)) * 0.3;
                    float streak = smoothstep(11.0, 17.0, windS) * smoothstep(0.62, 0.8, st) * 0.55;
                    foam = max(foam, max(c, streak) * saturate(wcap * 1.6));
                }
                // shore: the lapping band widens with the waves, and broken surf lines run in further out
                float shoreW = 0.9 + min(2.0, 1.8 * _WaveHeight);
                float shore = 1.0 - smoothstep(0.0, shoreW, depth);
                float lap = 0.5 + 0.5 * sin(depth * 5.0 / shoreW * 1.4 - t * 1.7 + fn * 4.0);
                foam = max(foam, shore * smoothstep(0.45, 0.75, lap * 0.7 + fn * 0.5 + shore * 0.3));
                float surfK = saturate((_WaveHeight - 0.25) * 1.5) * (1.0 - smoothstep(shoreW * 1.5, shoreW * 3.5, depth)) * step(shoreW * 0.7, depth);
                if (surfK > 0.001)
                {
                    float lines = 0.5 + 0.5 * sin(depth * 2.4 / shoreW - t * 1.25 + fn * 3.0);
                    foam = max(foam, surfK * smoothstep(0.8, 0.96, lines * 0.75 + fn * 0.4) * 0.8);
                }
                // round the objects in the water
                if (_SailSimFoamCount > 0.5) foam = max(foam, objectFoam(i.worldPos.xz, t, _WaveHeight, footprint));

                // behind the boats: the churned strip, and white where their waves are steep enough to break
                foam = max(foam, wake.w * 0.95);
                float steep = length(wake.yz);
                foam = max(foam, smoothstep(0.27, 0.62, steep) * 0.75);

                // foam is a lace that closes up with its density; far off only the density is left
                float2 fq = i.restXZ;
                #ifdef SAILSIM_WATER_SIMPLE
                float2 swirl = float2(fn - 0.5, 0.5 - fn);
                float torn = fn;
                #else
                float2 swirl = float2(valueNoise(fq * 0.9 + 0.1 * t), valueNoise(fq * 0.9 + 31.0 - 0.1 * t)) - 0.5;
                float torn = valueNoise(fq * 1.9 + swirl * 2.0 + 9.0) * 0.6 + valueNoise(fq * 5.3 - swirl) * 0.4;
                #endif
                foam = saturate(foam * lerp(1.0, 0.45 + 1.1 * torn, smoothstep(1.0, 0.6, foam)));
                fq += swirl * 0.45;                                    // more would pull the lace into streaks
                float lace = tex2D(_FoamTex, fq / 4.7).r * 0.45 + tex2D(_FoamTex, fq.yx / 1.9 + 0.4).g * 0.55;
                float laced = smoothstep(1.0 - foam, 1.45 - foam, lace) * saturate(foam * 3.0);
                foam = lerp(laced, foam * foam, smoothstep(0.15, 0.8, footprint));

                float3 col = lerp(body, sky, fres * (1.0 - foam));

                // the sun on the many small faces: narrow on smooth water, a broad glittering path on rough
                float3 H = normalize(sunDir + V);
                float ch = max(dot(N, H), 1e-3), c2 = ch * ch;
                float glint2 = max(sigma2, 0.0012 + 2.0 / max(_Shininess, 10.0) * 0.1);
                float D = exp(-(1.0 - c2) / (c2 * 2.0 * glint2)) / (2.0 * glint2 * c2 * c2);
                float Fh = 0.02 + 0.98 * pow(1.0 - saturate(dot(V, H)), 5.0);
                float spec = min(D * Fh / (4.0 * max(NdotV, 0.12)), 14.0) * smoothstep(-0.02, 0.08, sunDir.y);
                col += _SunColor.rgb * spec * (1.0 - foam);

                float3 foamCol = float3(0.92, 0.96, 0.98) * _WaterLight.rgb * (0.62 + 0.3 * ndl + 0.12 * lace);
                col = lerp(col, foamCol, foam);

                float fog = smoothstep(_FogStart, _FogEnd, dist);
                col = lerp(col, SailSimFogColor(-V, _HorizonColor.rgb), fog);
                return fixed4(col, 1.0);
            }
            ENDCG
        }
    }
    Fallback Off
}
