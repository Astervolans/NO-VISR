Shader "Hidden/NOBNV/TerrainMask"
{
    Properties
    {
        _NOBNVMaskColor ("Mask colour", Color) = (1, 0, 0, 0)
        _NOBNVClipSea ("Clip below sea", Float) = 1
    }
    SubShader
    {
        Tags { "Queue" = "Geometry" "RenderType" = "Opaque" }
        Pass
        {
            Name "NOBNV Mask"
            ZTest LEqual
            ZWrite Off
            Cull Off
            Blend One Zero
            ColorMask RGBA

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            float4 _NOBNVMaskColor;

            struct appdata
            {
                float4 vertex : POSITION;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                o.pos = UnityObjectToClipPos(v.vertex);
                return o;
            }

            fixed4 frag(v2f i) : SV_Target
            {
                return _NOBNVMaskColor;
            }
            ENDCG
        }
    }
    Fallback Off
}




