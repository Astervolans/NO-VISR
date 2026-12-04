Shader "Hidden/NOVISR/Mask"
{
    // Category mask. The category index is supplied per material as
    // _MaskValue = index / 255 and is stored in an R8 target.
    //
    // ZTest LEqual against the VISR depth prepass preserves normal occlusion by
    // solid models and terrain. ZWrite On makes the nearest category win when
    // target parts overlap (units on buildings, water over submerged terrain).
    Properties
    {
        _MaskValue ("Mask Value", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Overlay" }

        CGINCLUDE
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

            float4 frag(v2f i) : SV_Target
            {
                return float4(_MaskValue, _MaskValue, 0.0, 0.0);
            }
        ENDCG

        Pass
        {
            Name "NOVISR Mask"
            ZTest LEqual
            ZWrite On
            Cull Off
            Blend Off
            ColorMask R

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            ENDCG
        }

        Pass
        {
            Name "NOVISR_PACKED_MASK"
            ZTest LEqual
            ZWrite On
            Cull Off
            Blend Off
            ColorMask G

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            ENDCG
        }
    }

    Fallback Off
}
