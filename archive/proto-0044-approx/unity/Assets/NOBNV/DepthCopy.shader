Shader "Hidden/NOBNV/DepthCopy"
{
    SubShader
    {
        Tags { "Queue" = "Overlay" "RenderType" = "Overlay" }
        Pass
        {
            Name "NOBNV Depth Copy"
            ZTest Always
            ZWrite On
            Cull Off
            ColorMask 0

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            UNITY_DECLARE_DEPTH_TEXTURE(_CameraDepthTexture);

            struct appdata
            {
                float4 vertex : POSITION;
                float2 uv : TEXCOORD0;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
            };

            v2f vert(appdata v)
            {
                v2f o;
                o.pos = v.vertex;
                o.uv = v.uv;
                return o;
            }

            void frag(v2f i, out float depth : SV_Depth)
            {
                depth = SAMPLE_DEPTH_TEXTURE(_CameraDepthTexture, i.uv);
            }
            ENDCG
        }
    }
    Fallback Off
}