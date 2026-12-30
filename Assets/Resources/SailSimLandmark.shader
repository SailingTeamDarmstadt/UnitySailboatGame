// Lit (Standard) surface coloured by vertex colours, with procedural detail by the kind of surface (MeshKit.surface):
// roof tiles, bricks, planks, corrugated steel, glass. The detail fades out before it gets smaller than a pixel.
Shader "SailSim/Landmark"
{
    Properties
    {
        _Glossiness ("Smoothness", Range(0, 1)) = 0.18
    }
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        LOD 200

        CGPROGRAM
        #pragma surface surf Standard fullforwardshadows vertex:vert
        #pragma target 3.0

        struct Input
        {
            float4 color : COLOR;
            float3 face;            // xy metres along the face (y up its slope), z Surface
        };

        half _Glossiness;

        void vert (inout appdata_full v, out Input o)
        {
            UNITY_INITIALIZE_OUTPUT(Input, o);
            o.face = v.texcoord.xyz;
        }

        float hash(float2 p)
        {
            p = frac(p * float2(0.1031, 0.1030) + 0.137);
            p += dot(p, p.yx + 33.33);
            return frac((p.x + p.y) * p.x);
        }

        float noise(float2 p)
        {
            float2 i = floor(p), f = frac(p);
            f = f * f * (3.0 - 2.0 * f);
            return lerp(lerp(hash(i), hash(i + float2(1, 0)), f.x), lerp(hash(i + float2(0, 1)), hash(i + float2(1, 1)), f.x), f.y);
        }

        // 1 while a pattern of this size (m) is several pixels wide, 0 when it would flicker
        float seen(float2 width, float size) { return 1.0 - smoothstep(0.2, 0.55, max(width.x, width.y) / size); }

        // 1 in the joint: the line of width w (share of the cell) at the start of each cell
        float joint(float x, float w) { float f = frac(x); return 1.0 - smoothstep(w * 0.6, w, min(f, 1.0 - f) * 2.0); }

        void surf (Input IN, inout SurfaceOutputStandard o)
        {
            float2 p = IN.face.xy, w = fwidth(p);
            int kind = (int)(IN.face.z + 0.5);
            float k = 1.0;
            float gloss = _Glossiness;
            // weather: large, faint blotches on everything
            float dirt = 0.93 + 0.14 * lerp(0.5, noise(p * 0.7) * 0.6 + noise(p * 2.3) * 0.4, seen(w, 0.8));

            if (kind == 1)          // roof tiles: courses 0.33 m up the slope, half a tile offset
            {
                float s = seen(w, 0.3);
                float2 c = float2(p.x / 0.3, p.y / 0.33);
                c.x += 0.5 * fmod(abs(floor(c.y)), 2.0);
                float round = sin(frac(c.x) * 3.14159);
                float t = (0.78 + 0.3 * round) * lerp(0.72, 1.06, smoothstep(0.0, 0.3, frac(c.y))) * (0.88 + 0.24 * hash(floor(c)));
                k = lerp(0.93, t, s);
            }
            else if (kind == 2)     // horizontal boards 0.18 m high
            {
                float s = seen(w, 0.18);
                float r = p.y / 0.18;
                k = lerp(0.97, lerp(0.68, 1.02, smoothstep(0.0, 0.22, frac(r))) * (0.94 + 0.12 * hash(float2(floor(r), 3.0))), s);
            }
            else if (kind == 3)     // bricks 0.25 x 0.083 m
            {
                float s = seen(w, 0.083);
                float2 c = float2(p.x / 0.25, p.y / 0.083);
                c.x += 0.5 * fmod(abs(floor(c.y)), 2.0);
                float j = max(joint(c.x, 0.1), joint(c.y, 0.26));
                k = lerp(1.0, lerp(0.84 + 0.3 * hash(floor(c)), 1.35, j), s);
            }
            else if (kind == 4)     // glass
            {
                gloss = 0.94;
                dirt = 1.0;
            }
            else if (kind == 5)     // gloss paint, gelcoat
            {
                gloss = 0.68;
                dirt = lerp(1.0, dirt, 0.35);
            }
            else if (kind == 6)     // corrugated steel: ribs 0.28 m apart
            {
                k = lerp(0.92, 0.82 + 0.2 * smoothstep(-0.5, 0.5, sin(p.x * 22.44)), seen(w, 0.28));
                gloss = 0.35;
            }
            else if (kind == 7)     // planks along the face, 0.14 m wide
            {
                float s = seen(w, 0.14);
                float r = p.x / 0.14;
                k = lerp(0.95, (1.0 - 0.45 * joint(r, 0.12)) * (0.86 + 0.24 * hash(float2(floor(r), 7.0))), s);
            }
            else if (kind == 8)     // dressed stone 0.7 x 0.35 m
            {
                float s = seen(w, 0.35);
                float2 c = float2(p.x / 0.7, p.y / 0.35);
                c.x += 0.5 * fmod(abs(floor(c.y)), 2.0);
                float j = max(joint(c.x, 0.05), joint(c.y, 0.1));
                k = lerp(0.96, (0.84 + 0.28 * hash(floor(c))) * (1.0 - 0.3 * j), s);
            }
            o.Albedo = saturate(IN.color.rgb * k * dirt);
            o.Metallic = 0;
            o.Smoothness = gloss;
            o.Alpha = 1;
        }
        ENDCG
    }
    FallBack "Diffuse"
}
