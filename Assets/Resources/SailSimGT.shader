// Ground truth (GroundTruth.cs): writes (class, instance, distance from the camera in metres, 1) into a float target.
// No lighting, no fog. _GTClass / _GTInstance / _GTCamPos are globals set per draw by the command buffer.
Shader "Hidden/SailSim/GT"
{
    SubShader
    {
        Tags { "RenderType"="Opaque" }
        Pass
        {
            Cull Off
            ZWrite On
            ZTest LEqual

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            float _GTClass;
            float _GTInstance;
            float4 _GTCamPos;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 wp : TEXCOORD0;
            };

            v2f vert (float4 vertex : POSITION)
            {
                v2f o;
                float4 wp = mul(unity_ObjectToWorld, float4(vertex.xyz, 1.0));
                o.wp = wp.xyz;
                o.pos = mul(UNITY_MATRIX_VP, wp);
                return o;
            }

            float4 frag (v2f i) : SV_Target
            {
                return float4(_GTClass, _GTInstance, distance(i.wp, _GTCamPos.xyz), 1.0);
            }
            ENDCG
        }

        // trees, bushes, reeds: the cards of SailSim/Foliage, cut out and swayed as they are drawn
        Pass
        {
            Cull Off
            ZWrite On
            ZTest LEqual

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            #include "SailSimFoliage.cginc"

            float _GTClass;
            float _GTInstance;
            float4 _GTCamPos;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 wp : TEXCOORD0;
                float2 uv : TEXCOORD1;
            };

            v2f vert (FoliageIn v)
            {
                v2f o;
                float3 n;
                o.wp = foliagePoint(v, _GTCamPos.xyz, n);
                o.pos = mul(UNITY_MATRIX_VP, float4(o.wp, 1.0));
                o.uv = v.uv.xy;
                return o;
            }

            float4 frag (v2f i) : SV_Target
            {
                clip(tex2D(_SailSimFoliageTex, i.uv).a - 0.5);
                return float4(_GTClass, _GTInstance, distance(i.wp, _GTCamPos.xyz), 1.0);
            }
            ENDCG
        }
    }
}
