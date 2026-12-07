Shader "Hidden/NOVISR/Probe"
{
    // Diagnostic-only category writer. Always draws on top of the mask and never
    // touches depth, so it answers "does this geometry reach the target at all"
    // independently of occlusion.
    Properties
    {
        _MaskValue ("Mask Value", Float) = 0
        _Cull ("Cull", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Overlay" "Queue" = "Overlay" }

        Pass
        {
            Name "NOVISR Probe"
            ZTest Always
            ZWrite Off
            Cull [_Cull]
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
