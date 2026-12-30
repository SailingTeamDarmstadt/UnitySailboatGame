// Ground truth of the water (GroundTruth.cs): the water mesh displaced as SailSim/Water displaces it (the same
// Gerstner waves, whirlpool funnels and waves of the boats), writing (water, 0, distance, 1).
Shader "Hidden/SailSim/GTWater"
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
            #include "SailSimWakes.cginc"

            float _GTClass;
            float4 _GTCamPos;
            float4 _SailSimWaveA[8];
            float4 _SailSimWaveB[8];
            float _SailSimTime;
            float4 _SailSimDipA[4];
            float _SailSimDipCount;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 wp : TEXCOORD0;
            };

            // as SailSim/Water's dipOne (height only)
            float dipOne(float2 p, float4 A)
            {
                float2 rel = p - A.xy;
                float d2 = dot(rel, rel);
                float R = A.z;
                if (d2 >= R * R || R <= 0.0) return 0.0;
                float d = sqrt(d2);
                float a = 1.0 - d / R;
                float core = 0.15 * R;
                float e = exp(-d2 / (core * core));
                float shape = 0.55 + 0.45 * e;
                return -A.w * a * a * shape;
            }

            v2f vert (float4 vertex : POSITION)
            {
                v2f o;
                float3 p0 = mul(unity_ObjectToWorld, float4(vertex.xyz, 1.0)).xyz;
                float t = _SailSimTime;
                float3 disp = float3(0.0, 0.0, 0.0);
                [unroll]
                for (int i = 0; i < 8; i++)
                {
                    float4 A = _SailSimWaveA[i];
                    float4 B = _SailSimWaveB[i];
                    float th = A.z * (A.x * p0.x + A.y * p0.z) - B.x * t + B.y;
                    float s, c;
                    sincos(th, s, c);
                    float qa = B.z * A.w * c;
                    disp.x += A.x * qa;
                    disp.z += A.y * qa;
                    disp.y += A.w * s;
                }
                float3 wp = p0 + disp;
                float far_ = distance(p0.xz, _GTCamPos.xz);
                if (_SailSimWakeCount > 0.5) wp.y += SailSimWakes(wp.xz).x * (1.0 - smoothstep(120.0, 260.0, far_));
                [loop]
                for (int k = 0; k < 4; k++)
                {
                    if (k >= (int)_SailSimDipCount) break;
                    wp.y += dipOne(wp.xz, _SailSimDipA[k]);
                }
                o.wp = wp;
                o.pos = mul(UNITY_MATRIX_VP, float4(wp, 1.0));
                return o;
            }

            float4 frag (v2f i) : SV_Target
            {
                return float4(1.0, 0.0, distance(i.wp, _GTCamPos.xyz), 1.0);
            }
            ENDCG
        }
    }
}
