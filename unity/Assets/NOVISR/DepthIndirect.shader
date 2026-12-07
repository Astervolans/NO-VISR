Shader "Hidden/NOVISR/DepthIndirect"
{
    // Indirect MRT depth + per-instance category mask shader for Hi-Z culled draws.
    // Merges all solid VisrCategory values into one batch per (Mesh, Submesh, Cull).
    Properties
    {
        _Cull ("Cull", Float) = 2
        _BatchBaseOffset ("Batch Base Offset", Float) = 0
    }

    SubShader
    {
        Tags { "RenderType" = "Opaque" "Queue" = "Geometry" }

        Pass
        {
            Name "NOVISR Depth Indirect"
            ZTest LEqual
            ZWrite On
            Cull [_Cull]
            ColorMask R

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5
            #include "UnityCG.cginc"

            struct VisrGpuInstance
            {
                float4 row0;
                float4 row1;
                float4 row2;
                uint4 meta; // x = batchIndex, y = VisrCategory (0..13), z = unitOwned, w = reserved
            };

            StructuredBuffer<VisrGpuInstance> _VisrInstances;
            StructuredBuffer<uint> _VisibleIndices;
            float _BatchBaseOffset;

            struct appdata
            {
                float4 vertex : POSITION;
            };

            struct v2f
            {
                float4 pos : SV_POSITION;
                float depth : TEXCOORD0;
                nointerpolation float maskValue : TEXCOORD1;
            };

            struct fragOut
            {
                float4 depth : SV_Target0;
                float4 mask : SV_Target1;
            };

            v2f vert(appdata v, uint instanceID : SV_InstanceID)
            {
                v2f o;
                uint baseOffset = (uint)_BatchBaseOffset;
                uint globalIdx = _VisibleIndices[baseOffset + instanceID];
                VisrGpuInstance inst = _VisrInstances[globalIdx];

                float3 worldPos = float3(
                    dot(inst.row0.xyz, v.vertex.xyz) + inst.row0.w,
                    dot(inst.row1.xyz, v.vertex.xyz) + inst.row1.w,
                    dot(inst.row2.xyz, v.vertex.xyz) + inst.row2.w
                );

                o.pos = mul(UNITY_MATRIX_VP, float4(worldPos, 1.0));
                o.depth = -mul(UNITY_MATRIX_V, float4(worldPos, 1.0)).z;
                o.maskValue = (float)inst.meta.y * (1.0 / 255.0);
                return o;
            }

            fragOut frag(v2f i)
            {
                fragOut o;
                o.depth = float4(i.depth, 0.0, 0.0, 1.0);
                o.mask = float4(i.maskValue, 0.0, 0.0, 1.0);
                return o;
            }
            ENDCG
        }
    }

    Fallback Off
}
