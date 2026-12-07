// Foam ribbons drawn on top of the water by BoatWake.
// Vertex colour: g = normalised age (0 new .. 1 dying), a = intensity.
// uv.x = -1..1 across the ribbon, uv.y = distance along it (m).
Shader "SailSim/Wake"
{
    Properties
    {
        _Color ("Foam colour", Color) = (0.93, 0.97, 0.98, 1)
        _WaterTint ("Aerated water tint", Color) = (0.45, 0.78, 0.80, 1)
        _EdgePower ("Edge falloff exponent", Float) = 2
        _NoiseScale ("Foam noise scale (1/m)", Float) = 1.3
        _FadeStart ("Distance fade start", Float) = 120
        _FadeEnd ("Distance fade end", Float) = 350
    }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            ZWrite Off
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha
            Offset -1, -1

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            fixed4 _Color;
            fixed4 _WaterTint;
            float _EdgePower;
            float _NoiseScale;
            float _FadeStart;
            float _FadeEnd;
            float _SailSimTime;

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                fixed4 color : COLOR;
                float3 worldPos : TEXCOORD1;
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

            v2f vert (appdata v)
            {
                v2f o;
                float3 wp = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1.0)).xyz;
                o.worldPos = wp;
                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1.0));
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float age = saturate(i.color.g);
                float across = saturate(abs(i.uv.x));
                float edge = 1.0 - pow(across, _EdgePower);

                // Foam pattern fixed to the world (slowly churning), breaking up into patches as it ages.
                float2 p = i.worldPos.xz * _NoiseScale;
                float t = _SailSimTime;
                float n = valueNoise(p + float2(0.0, t * 0.35)) * 0.55
                        + valueNoise(p * 2.7 - float2(t * 0.5, 0.0)) * 0.30
                        + valueNoise(p * 7.3) * 0.15;
                float threshold = lerp(0.20, 0.62, age);
                float foam = smoothstep(threshold, threshold + 0.22, n);

                // Fresh wake: dense white; older: scattered patches over a faint turquoise of aerated water.
                float body = lerp(0.55, 0.12, age) * edge;
                float a = saturate(foam * edge + body * (1.0 - foam)) * i.color.a;

                float3 col = lerp(_WaterTint.rgb, _Color.rgb, saturate(foam + (1.0 - age) * 0.4));

                float dist = distance(_WorldSpaceCameraPos, i.worldPos);
                a *= 1.0 - smoothstep(_FadeStart, _FadeEnd, dist);

                return fixed4(col, a);
            }
            ENDCG
        }
    }
    Fallback Off
}
