// Lamps and lit windows (Lamps.cs): one mesh per object holding camera-facing glows (lanterns, street lamps) and
// panes (windows, floodlit walls). Unlit, premultiplied alpha. Appearance switches them on in poor light through
// _SailSimLamps. Flash characters run on sim time and light sectors are evaluated here, so nothing runs per frame on the CPU.
Shader "SailSim/Lamp"
{
    Properties { }
    SubShader
    {
        // sectors need the object's own axes: no batching into world space
        Tags { "Queue"="Transparent+5" "RenderType"="Transparent" "IgnoreProjector"="True" "DisableBatching"="True" }
        Pass
        {
            ZWrite Off
            Cull Off
            Blend One OneMinusSrcAlpha

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            float4 _SailSimLamps;      // x navigation lights on, y street lamps and windows on, z fog start, w fog end (m)
            float _SailSimLampGlow;    // 0 clear air - 1 fog: wider halos
            float _SailSimLampMirror;  // 1 while the water's reflection is rendered (WaterEffects): long streaks
            float _SailSimTime;

            struct appdata
            {
                float4 vertex : POSITION;
                float4 color : COLOR;
                float4 uv : TEXCOORD0;       // xy corner (-1..1), z glow radius (m), w 0 navigation light, 1 street lamp, 2 pane
                float4 rhythm : TEXCOORD1;   // cycle (s, 0 fixed), flashes, flash period (s), flash length (s, negative: eclipses)
                float4 sector : TEXCOORD2;   // centre (rad, object space, 0 = +z), half width (rad, 0 = all round), long flash (s), phase (s)
                float4 extra : TEXCOORD3;    // x: m pulled towards the camera, out of the lantern round it; y 1: the shine of a window, for far off
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float4 color : COLOR;
                float3 uv : TEXCOORD0;       // xy corner, z radius of the bright core (0-1), negative: a pane
            };

            float lit(float4 r, float longFlash, float phase)
            {
                if (r.x <= 0.0) return 1.0;
                float t = frac((_SailSimTime + phase) / r.x) * r.x;
                float k = floor(t / r.z);
                float p = (k < r.y - 0.5 && t - k * r.z < abs(r.w)) ? 1.0 : 0.0;
                if (longFlash > 0.0 && t >= r.y * r.z && t < r.y * r.z + longFlash) p = 1.0;
                return r.w < 0.0 ? 1.0 - p : p;
            }

            v2f vert (appdata v)
            {
                v2f o;
                float pane = step(1.5, v.uv.w);
                float core = -1.0;
                float3 vp = UnityObjectToViewPos(v.vertex.xyz);
                float d = max(length(vp), 1e-3);
                float on = v.uv.w < 0.5 ? _SailSimLamps.x : _SailSimLamps.y;
                on *= lit(v.rhythm, v.sector.z, v.sector.w);
                if (v.sector.y > 0.0)
                {
                    float3 c = mul(unity_WorldToObject, float4(_WorldSpaceCameraPos, 1.0)).xyz - v.vertex.xyz;
                    float a = atan2(c.x, c.z) - v.sector.x;
                    a = abs(a - 6.2831853 * round(a / 6.2831853));
                    on *= 1.0 - smoothstep(v.sector.y - 0.02, v.sector.y + 0.02, a);
                }
                // a lamp carries through fog further than the things round it; a window fades with its wall
                float reach = lerp(1.7, 1.0, pane);
                on *= 1.0 - smoothstep(_SailSimLamps.z * reach, max(_SailSimLamps.w, 1.0) * reach, d);
                on *= lerp(smoothstep(0.5, 2.5, d), 1.0, pane);     // no glare in a camera mounted at the lamp

                on *= lerp(1.0, smoothstep(25.0, 90.0, d), v.extra.y);   // near, the lit pane itself is seen

                if (pane > 0.5)
                {
                    vp *= 0.9995;                                   // in front of its wall at any distance
                }
                else
                {
                    vp *= 1.0 - min(v.extra.x, 0.5 * d) / d;
                    // never thinner than a pixel or two, however far off
                    float pix = 2.0 / (abs(UNITY_MATRIX_P._m11) * _ScreenParams.y);
                    float least = length(vp) * max(0.007, 2.5 * pix);
                    float r = max(v.uv.z * (1.0 + 1.5 * _SailSimLampGlow), least);
                    core = lerp(0.2 * max(v.uv.z, least) / r, 0.001, v.extra.y);             // fog widens the halo, not the lamp
                    // on the waves a light is drawn out into a streak towards the viewer
                    vp.xy += v.uv.xy * r * lerp(float2(1.0, 1.0), float2(1.3, 5.0), _SailSimLampMirror);
                }
                o.pos = on > 0.004 ? mul(UNITY_MATRIX_P, float4(vp, 1.0)) : float4(2.0, 2.0, 2.0, 1.0);
                o.color = float4(v.color.rgb * on, v.color.a * on);
                o.uv = float3(v.uv.xy, core);
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                if (i.uv.z < 0.0) return fixed4(i.color.rgb, i.color.a);
                float r = length(i.uv.xy);
                float core = 1.0 - smoothstep(0.6 * i.uv.z, 1.3 * i.uv.z, r);
                float h = saturate(1.0 - r);
                float halo = lerp(0.5 * h * h * h, h * h, _SailSimLampMirror);
                float k = saturate(core + halo);
                float3 c = lerp(i.color.rgb, i.color.aaa, 0.3 * core);
                return fixed4(c * k, i.color.a * saturate(core + lerp(0.7, 1.0, _SailSimLampMirror) * halo));
            }
            ENDCG
        }
    }
    Fallback Off
}
