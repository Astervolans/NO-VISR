Shader "Hidden/NOVISR/Mask"
{
    // Water-only mask fill. Drawn after solids with ZTest LEqual and ZWrite Off
    // so it covers the seabed without occluding the subsequent water-depth pass.
    Properties
    {
        _MaskValue ("Mask Value", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Overlay" }

        Pass
        {
            Name "NOVISR Mask"
            ZTest LEqual
            ZWrite Off
            Cull Off
            Blend Off
            ColorMask R

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

            float _MaskValue;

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

            float frag(v2f i) : SV_Target
            {
                return _MaskValue;
            }
            ENDCG
        }
    }

    Fallback Off
}
