// Flat markings drawn on top of the water (rounding arrows around course marks).
// Unlit vertex colour, alpha-blended, faded out with distance from the camera.
Shader "SailSim/Marker"
{
    Properties
    {
        _FadeStart ("Distance fade start", Float) = 250
        _FadeEnd ("Distance fade end", Float) = 700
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
            #include "UnityCG.cginc"

            float _FadeStart;
            float _FadeEnd;

            struct appdata
            {
                float4 vertex : POSITION;
                fixed4 color : COLOR;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                fixed4 color : COLOR;
                float3 worldPos : TEXCOORD0;
            };

            v2f vert (appdata v)
            {
                v2f o;
                o.worldPos = mul(unity_ObjectToWorld, v.vertex).xyz;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.color = v.color;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                fixed4 c = i.color;
                float d = distance(i.worldPos, _WorldSpaceCameraPos);
                c.a *= saturate((_FadeEnd - d) / max(1.0, _FadeEnd - _FadeStart));
                return c;
            }
            ENDCG
        }
    }
}
