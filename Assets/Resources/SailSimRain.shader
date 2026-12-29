// Falling rain round the camera (Appearance.cs, RainCurtain): streaks on two cylinders that follow whichever
// camera renders. Unlit, alpha-blended; strength and colour from globals set by Appearance.
Shader "SailSim/Rain"
{
    Properties { }
    SubShader
    {
        Tags { "Queue"="Transparent+10" "RenderType"="Transparent" "IgnoreProjector"="True" }
        Pass
        {
            ZWrite Off
            Cull Off
            Blend SrcAlpha OneMinusSrcAlpha

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            float4 _SailSimRain;        // x strength 0-1, y fall speed (m/s), z time
            float4 _SailSimRainColor;   // rgb

            struct appdata { float4 vertex : POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; };
            struct v2f { float4 pos : SV_POSITION; float2 uv : TEXCOORD0; float layer : TEXCOORD1; float3 wp : TEXCOORD2; };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                o.layer = v.color.r;
                o.wp = mul(unity_ObjectToWorld, v.vertex).xyz;
                return o;
            }

            float hash1(float n) { return frac(sin(n * 12.9898) * 43758.5453); }

            fixed4 frag (v2f i) : SV_Target
            {
                float cols = lerp(260.0, 520.0, i.layer);
                float u = i.uv.x * cols;
                float c = floor(u);
                float fu = frac(u);
                float r1 = hash1(c + i.layer * 100.0);
                float r2 = hash1(c * 1.7 + 3.1 + i.layer * 50.0);
                float speed = _SailSimRain.y * (0.8 + 0.4 * r2);
                float v = i.uv.y * lerp(2.0, 4.0, i.layer) + _SailSimRain.z * speed * 0.12 + r1 * 10.0;
                float seg = frac(v);
                float len = 0.12 + 0.1 * r2;
                float streak = smoothstep(0.0, 0.03, seg) * (1.0 - smoothstep(len - 0.03, len, seg));
                float width = 1.0 - smoothstep(0.0, 0.18, abs(fu - 0.5));
                float keep = step(1.0 - (0.3 + 0.7 * _SailSimRain.x), r2);   // fewer drops in light rain
                float a = streak * width * keep * lerp(0.35, 0.22, i.layer) * saturate(_SailSimRain.x * 2.0);
                // no rain inside the boat's hull below the water, nor high overhead
                a *= smoothstep(-0.5, 0.3, i.wp.y);
                return fixed4(_SailSimRainColor.rgb, a);
            }
            ENDCG
        }
    }
    Fallback Off
}
