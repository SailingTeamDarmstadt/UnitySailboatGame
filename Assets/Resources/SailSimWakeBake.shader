// One boat's waves into its tile of the wake texture (BoatWake.PushNearest): rg b = height, slope x, slope z; a = churned water.
// The same sum as BoatWake.Evaluate; see there for the theory.
Shader "Hidden/SailSim/WakeBake"
{
    SubShader
    {
        Pass
        {
            Cull Off ZWrite Off ZTest Always

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            #define NODES 72
            float4 _NodeA[NODES];   // x, z, age, strength
            float4 _NodeB[NODES];   // velocity x, z, length in s, foam
            float4 _Tile;           // column, row, 1 / columns, 1 / rows
            float4 _Box;            // x, z of the corner, size, m per pixel
            float4 _Hull;           // pressure patch along and across, half the length, half width of the churned strip

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2f vert (float4 vertex : POSITION)
            {
                v2f o;
                o.uv = vertex.xy;
                float2 a = (_Tile.xy + vertex.xy) * _Tile.zw * 2.0 - 1.0;
                #if UNITY_UV_STARTS_AT_TOP
                a.y = -a.y;
                #endif
                o.pos = float4(a, 0.5, 1.0);
                return o;
            }

            float4 frag (v2f i) : SV_Target
            {
                float2 p = _Box.xy + i.uv * _Box.z;
                float3 w = 0.0;
                float foam = 0.0;
                float cut2 = 0.36 * _Box.w * _Box.w;
                [loop]
                for (int j = 0; j < NODES; j++)
                {
                    float4 a = _NodeA[j], b = _NodeB[j];
                    if (a.w <= 0.0) continue;
                    float2 d = p - a.xy;
                    float r = sqrt(dot(d, d) + 0.01);
                    float2 n = d / r;
                    float k = 9.81 * a.z * a.z / (4.0 * r * r), om = 9.81 * a.z / (2.0 * r);
                    float along = dot(n, b.xy), sp2 = max(dot(b.xy, b.xy), 1e-4), c2 = along * along / sp2;
                    float q = (om - k * along) * b.z;
                    float e = 0.35 * q * q + 0.5 * k * k * (_Hull.x * _Hull.x * c2 + _Hull.y * _Hull.y * (1.0 - c2) + cut2);
                    if (e < 12.0)
                    {
                        float amp = a.w * k * sqrt(k) / r * exp(-e), s, c;
                        sincos(k * r, s, c);
                        w.x -= amp * s;
                        w.yz += amp * k * c * n;
                    }

                    // the strip the hull has churned: the stretch of track this point stands for, from the transom back
                    float sp = sqrt(sp2);
                    float2 u = b.xy / sp;
                    float2 e0 = d + u * _Hull.z;
                    float l = dot(e0, u), half_ = 0.55 * sp * b.z;
                    float2 off = e0 - u * clamp(l, -half_, half_);
                    float wd = _Hull.w + 0.32 * sqrt(a.z);
                    foam = max(foam, b.w * exp(-dot(off, off) / (wd * wd)));
                }
                // under the hull itself the water stays by the hull: without this the trough it makes would bare its bottom
                float2 h0 = _NodeB[0].xy / max(length(_NodeB[0].xy), 1e-3), d0 = p - _NodeA[0].xy;
                float in_ = length(float2(dot(d0, h0) / (1.25 * _Hull.z), dot(d0, float2(h0.y, -h0.x)) / (3.3 * _Hull.w)));
                w *= lerp(0.2, 1.0, smoothstep(0.55, 1.25, in_));
                return float4(w, foam);
            }
            ENDCG
        }
    }
}
