// Skybox of the appearance system: a sky gradient that follows the sun (warm horizon under a low sun),
// a procedural cloud layer (scattered to overcast), the sun's disc and glow. All parameters are globals
// set by Appearance.cs (SailSimSky.cginc); the default look keeps Unity's procedural skybox.
Shader "SailSim/Sky"
{
    Properties { }
    SubShader
    {
        Tags { "Queue"="Background" "RenderType"="Background" "PreviewType"="Skybox" }
        Cull Off
        ZWrite Off
        Pass
        {
            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"
            #include "SailSimSky.cginc"

            struct appdata { float4 vertex : POSITION; };
            struct v2f { float4 pos : SV_POSITION; float3 dir : TEXCOORD0; };

            v2f vert (appdata v)
            {
                v2f o;
                o.pos = UnityObjectToClipPos(v.vertex);
                o.dir = v.vertex.xyz;
                return o;
            }

            fixed4 frag (v2f i) : SV_Target
            {
                return fixed4(SailSimSky(normalize(i.dir), 5), 1.0);
            }
            ENDCG
        }
    }
    Fallback Off
}
