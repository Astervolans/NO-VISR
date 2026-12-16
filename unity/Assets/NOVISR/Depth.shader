Shader "Hidden/NOVISR/Depth"
{
    // Linear eye depth prepass, combined with the category mask via MRT.
    // Target 0 (RFloat) = eye depth. Target 1 (R8) = VisrCategory / 255.
    // Writing both from the same fragment guarantees that every submitted solid
    // surface produces a mask value; there is no second depth-tested pass that
    // can disagree with this depth buffer.
    Properties
    {
        _MaskValue ("Mask Value", Float) = 0
        _Cull ("Cull", Float) = 2
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }

        Pass
        {
            Name "NOVISR Depth"
            Tags { "LightMode" = "NOVISRDepth" }
            ZTest LEqual
            ZWrite On
            Cull [_Cull]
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
                float depth : TEXCOORD0;
            };

            struct fragOut
            {
                float4 depth : SV_Target0;
                float4 mask : SV_Target1;
            };

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.depth = -UnityObjectToViewPos(v.vertex).z;
                return o;
            }

            fragOut frag(v2f i)
            {
                fragOut o;
                o.depth = float4(i.depth, 0.0, 0.0, 1.0);
                o.mask = float4(_MaskValue, 0.0, 0.0, 1.0);
                return o;
            }
            ENDCG
        }
    }

    Fallback Off
}
