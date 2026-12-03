Shader "Hidden/NOVISR/Depth"
{
    // Linear eye depth prepass. This is the ONLY depth source used by VISR:
    // the mask pass depth-tests against this attachment, and the composite
    // samples the RFloat colour for sky detection.
    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }

        Pass
        {
            Name "NOVISR Depth"
            ZTest LEqual
            ZWrite On
            Cull Off
            ColorMask R

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #pragma multi_compile_instancing
            #include "UnityCG.cginc"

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

            v2f vert(appdata v)
            {
                v2f o;
                UNITY_SETUP_INSTANCE_ID(v);
                o.pos = UnityObjectToClipPos(v.vertex);
                o.depth = -UnityObjectToViewPos(v.vertex).z;
                return o;
            }

            float frag(v2f i) : SV_Target
            {
                return i.depth;
            }
            ENDCG
        }
    }

    Fallback Off
}
