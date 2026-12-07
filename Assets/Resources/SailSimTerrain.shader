// Vertex-colour terrain for SailSim. Diffuse lighting from the main directional light + SH ambient,
// distance fog identical to SailSim/Water (smoothstep(_FogStart, _FogEnd, distance) to _HorizonColor).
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
            #pragma target 3.0
            #include "UnityCG.cginc"
            #include "UnityLightingCommon.cginc"

            fixed4 _HorizonColor;
            float _FogStart;
            float _FogEnd;

            struct appdata
            {
                float4 vertex : POSITION;
                float3 normal : NORMAL;
                float4 color : COLOR;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldPos : TEXCOORD0;
                float3 nrm : TEXCOORD1;
                float4 col : COLOR0;
            };

            v2f vert (appdata v)
            {
                v2f o;
                float4 wp = mul(unity_ObjectToWorld, float4(v.vertex.xyz, 1.0));
                o.worldPos = wp.xyz;
                o.nrm = UnityObjectToWorldNormal(v.normal);
                o.pos = mul(UNITY_MATRIX_VP, wp);
                o.col = v.color;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                float3 N = normalize(i.nrm);
                float3 L = normalize(_WorldSpaceLightPos0.xyz);
                float ndl = saturate(dot(N, L));
                float3 ambient = ShadeSH9(float4(N, 1.0));
                float3 light = ambient + _LightColor0.rgb * ndl;
                light = max(light, float3(0.2, 0.2, 0.2));

                float3 col = i.col.rgb * light;

                float dist = length(_WorldSpaceCameraPos - i.worldPos);
                float fog = smoothstep(_FogStart, _FogEnd, dist);
                col = lerp(col, _HorizonColor.rgb, fog);

                return fixed4(col, 1.0);
            }
            ENDCG
        }
    }
    Fallback Off
}
