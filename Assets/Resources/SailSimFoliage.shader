// Trees, bushes and reeds (TreeModels.cs): leaf cards cut out of a generated atlas, soft light on normals that point out
// of the crown, light shining through the leaves, darker inside, a sway with the wind. Fog as in SailSim/Terrain.
Shader "SailSim/Foliage"
{
    Properties
    {
        _HorizonColor ("Horizon / fog colour", Color) = (0.66, 0.77, 0.87, 1)
        _FogStart ("Fog start", Float) = 120
        _FogEnd ("Fog end", Float) = 900
    }
    SubShader
    {
        Tags { "RenderType"="TransparentCutout" "Queue"="AlphaTest" }
        Pass
        {
            Tags { "LightMode"="ForwardBase" }
            Cull Off
            ZWrite On
            AlphaToMask On

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile _ SHADOWS_SCREEN
            #include "UnityCG.cginc"
            #include "UnityLightingCommon.cginc"
            #include "AutoLight.cginc"
            #include "SailSimSky.cginc"
            #include "SailSimFoliage.cginc"

            fixed4 _HorizonColor;
            float _FogStart;
            float _FogEnd;
            float _SailSimLightFloor;

            struct v2f
            {
                float4 pos : SV_POSITION;
                float3 worldPos : TEXCOORD0;
                float3 nrm : TEXCOORD1;
                float2 uv : TEXCOORD2;
                fixed4 col : COLOR0;
                SHADOW_COORDS(3)
            };

            v2f vert (FoliageIn v)
            {
                v2f o;
                float3 n;
                o.worldPos = foliagePoint(v, _WorldSpaceCameraPos, n);
                o.nrm = n;
                o.pos = mul(UNITY_MATRIX_VP, float4(o.worldPos, 1.0));
                o.uv = v.uv.xy;
                o.col = v.color;
                TRANSFER_SHADOW(o);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                fixed4 t = tex2D(_SailSimFoliageTex, i.uv);
                float edge = saturate((t.a - 0.5) / max(fwidth(t.a), 0.05) + 0.5);
                clip(edge - 0.3);

                float3 N = normalize(i.nrm), L = normalize(_WorldSpaceLightPos0.xyz);
                float3 toCam = _WorldSpaceCameraPos - i.worldPos;
                float dist = length(toCam);
                float3 V = toCam / max(dist, 1e-4);
                float open = i.col.a;
                float3 bark = lerp(float3(0.80, 0.79, 0.75), float3(0.62, 0.40, 0.26), t.b) * t.r;
                float3 leaf = i.col.rgb * (t.r * 2.2);
                leaf = lerp(leaf, leaf * float3(1.05, 1.06, 0.8), saturate(t.r * 2.0 - 1.0));     // sunlit tips are yellower
                float3 base = lerp(bark, leaf, t.g);

                float shadow = lerp(1.0, SHADOW_ATTENUATION(i), 0.75);
                float ndl = dot(N, L);
                float lit = saturate((ndl + 0.3) / 1.3);
                float through = t.g * (0.25 * saturate(0.4 - ndl) + 0.5 * pow(saturate(dot(V, -L)), 4.0)) * open;
                float3 ambient = ShadeSH9(float4(N, 1.0)) * (0.45 + 0.55 * open);
                float3 sun = _LightColor0.rgb * shadow * (lit * (0.35 + 0.65 * open) * 0.95 + through * float3(1.1, 1.15, 0.5));
                float3 light = max(ambient + sun, float3(0.2, 0.2, 0.2) * (_SailSimLightFloor > 0.0 ? _SailSimLightFloor : 1.0) * (0.5 + 0.5 * open));
                float3 col = base * light;

                float fog = smoothstep(_FogStart, _FogEnd, dist);
                col = lerp(col, SailSimFogColor(-V, _HorizonColor.rgb), fog);
                return fixed4(col, edge);
            }
            ENDCG
        }
        Pass
        {
            Tags { "LightMode"="ShadowCaster" }
            Cull Off
            ZWrite On

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_shadowcaster
            #include "UnityCG.cginc"
            #include "SailSimFoliage.cginc"

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2f vert (FoliageIn v)
            {
                v2f o;
                float3 n;
                float3 wp = foliagePoint(v, _WorldSpaceCameraPos, n);
                o.pos = UnityApplyLinearShadowBias(mul(UNITY_MATRIX_VP, float4(wp, 1.0)));
                o.uv = v.uv.xy;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                clip(tex2D(_SailSimFoliageTex, i.uv).a - 0.5);
                return 0;
            }
            ENDCG
        }
    }
    Fallback Off
}
