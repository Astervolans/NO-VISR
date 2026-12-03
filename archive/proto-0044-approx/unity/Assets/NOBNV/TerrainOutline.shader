Shader "Hidden/NOBNV/TerrainOutline"
{
    Properties
    {
        _NOBNVColor ("Ground outline", Color) = (0.40, 1.0, 0.60, 1)
        _NOBNVGroundFill ("Ground fill", Color) = (0.18, 0.75, 0.38, 1)
        _NOBNVGroundFillStrength ("Ground fill strength", Float) = 0.12

        _NOBNVFriendlyBuildingOutline ("Friendly building outline", Color) = (0.25, 0.85, 1.0, 1)
        _NOBNVFriendlyBuildingFill ("Friendly building fill", Color) = (0.10, 0.35, 0.55, 1)
        _NOBNVEnemyBuildingOutline ("Enemy building outline", Color) = (1.0, 0.28, 0.18, 1)
        _NOBNVEnemyBuildingFill ("Enemy building fill", Color) = (0.45, 0.08, 0.05, 1)
        _NOBNVNeutralBuildingOutline ("Neutral building outline", Color) = (0.85, 0.85, 0.85, 1)
        _NOBNVNeutralBuildingFill ("Neutral building fill", Color) = (0.28, 0.28, 0.28, 1)
        _NOBNVBuildingFillStrength ("Building fill strength", Float) = 0.10

        _NOBNVFriendlyAirOutline ("Friendly air outline", Color) = (0.55, 0.85, 1.0, 1)
        _NOBNVFriendlyAirFill ("Friendly air fill", Color) = (0.12, 0.30, 0.50, 1)
        _NOBNVEnemyAirOutline ("Enemy air outline", Color) = (1.0, 0.42, 0.25, 1)
        _NOBNVEnemyAirFill ("Enemy air fill", Color) = (0.42, 0.10, 0.05, 1)
        _NOBNVFriendlySeaOutline ("Friendly sea outline", Color) = (0.25, 0.75, 1.0, 1)
        _NOBNVFriendlySeaFill ("Friendly sea fill", Color) = (0.06, 0.25, 0.50, 1)
        _NOBNVEnemySeaOutline ("Enemy sea outline", Color) = (1.0, 0.45, 0.20, 1)
        _NOBNVEnemySeaFill ("Enemy sea fill", Color) = (0.45, 0.12, 0.04, 1)
        _NOBNVFriendlyGroundUnitOutline ("Friendly ground unit outline", Color) = (0.55, 1.0, 0.55, 1)
        _NOBNVFriendlyGroundUnitFill ("Friendly ground unit fill", Color) = (0.12, 0.40, 0.12, 1)
        _NOBNVEnemyGroundUnitOutline ("Enemy ground unit outline", Color) = (1.0, 0.55, 0.20, 1)
        _NOBNVEnemyGroundUnitFill ("Enemy ground unit fill", Color) = (0.45, 0.18, 0.04, 1)
        _NOBNVNeutralUnitOutline ("Neutral unit outline", Color) = (0.85, 0.85, 0.85, 1)
        _NOBNVNeutralUnitFill ("Neutral unit fill", Color) = (0.30, 0.30, 0.30, 1)
        _NOBNVUnitFillStrength ("Unit fill strength", Float) = 0.12

        _NOBNVCoastOutline ("Coastline", Color) = (0.35, 0.85, 1.0, 1)
        _NOBNVSkyFill ("Sky fill", Color) = (0.08, 0.22, 0.50, 1)
        _NOBNVSkyFillStrength ("Sky fill strength", Float) = 0.12
        _NOBNVOutlineIntensity ("Outline intensity", Float) = 1.0
        _NOBNVWidth ("Width (pixels)", Float) = 1.2
        _NOBNVDepthScale ("Depth step (fraction of distance)", Float) = 0.02
        _NOBNVMinStep ("Minimum depth step (m)", Float) = 2.0
    }
    SubShader
    {
        Tags { "Queue" = "Overlay" "RenderType" = "Overlay" }
        Pass
        {
            Name "NOBNV Terrain Outline"
            ZTest Always
            ZWrite Off
            Cull Off
            Blend One One

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _NOBNVMaskGround;
            sampler2D _NOBNVMaskAirSea;
            sampler2D _NOBNVMaskGroundUnit;
            sampler2D_float _NOBNVDepthTex;

            float4 _NOBNVColor;
            float4 _NOBNVGroundFill;
            float _NOBNVGroundFillStrength;
            float4 _NOBNVFriendlyBuildingOutline;
            float4 _NOBNVFriendlyBuildingFill;
            float4 _NOBNVEnemyBuildingOutline;
            float4 _NOBNVEnemyBuildingFill;
            float4 _NOBNVNeutralBuildingOutline;
            float4 _NOBNVNeutralBuildingFill;
            float _NOBNVBuildingFillStrength;
            float4 _NOBNVFriendlyAirOutline;
            float4 _NOBNVFriendlyAirFill;
            float4 _NOBNVEnemyAirOutline;
            float4 _NOBNVEnemyAirFill;
            float4 _NOBNVFriendlySeaOutline;
            float4 _NOBNVFriendlySeaFill;
            float4 _NOBNVEnemySeaOutline;
            float4 _NOBNVEnemySeaFill;
            float4 _NOBNVFriendlyGroundUnitOutline;
            float4 _NOBNVFriendlyGroundUnitFill;
            float4 _NOBNVEnemyGroundUnitOutline;
            float4 _NOBNVEnemyGroundUnitFill;
            float4 _NOBNVNeutralUnitOutline;
            float4 _NOBNVNeutralUnitFill;
            float _NOBNVUnitFillStrength;
            float4 _NOBNVCoastOutline;
            float4 _NOBNVSkyFill;
            float _NOBNVSkyFillStrength;
            float _NOBNVOutlineIntensity;
            float _NOBNVWidth;
            float _NOBNVDepthScale;
            float _NOBNVMinStep;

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
                o.pos = UnityObjectToClipPos(v.vertex);
                o.uv = v.uv;
                return o;
            }

            float DepthAt(float2 uv)
            {
                return tex2D(_NOBNVDepthTex, uv).r;
            }

            float DepthEdge(float2 uv, float depth)
            {
                float2 texel = _NOBNVWidth / _ScreenParams.xy;
                float2 o0 = float2(texel.x, 0);
                float2 o1 = float2(-texel.x, 0);
                float2 o2 = float2(0, texel.y);
                float2 o3 = float2(0, -texel.y);
                float2 o4 = float2(texel.x, texel.y);
                float2 o5 = float2(-texel.x, texel.y);
                float2 o6 = float2(texel.x, -texel.y);
                float2 o7 = float2(-texel.x, -texel.y);
                float2 offsets[8] = { o0, o1, o2, o3, o4, o5, o6, o7 };

                float edge = 0.0;
                [unroll]
                for (int ring = 1; ring <= 2; ring++)
                {
                    [unroll]
                    for (int k = 0; k < 8; k++)
                    {
                        float nd = DepthAt(uv + offsets[k] * ring);
                        float diff = nd - depth;
                        float threshold = max(_NOBNVMinStep, depth * _NOBNVDepthScale);
                        if (diff > threshold)
                            edge = max(edge, saturate((diff - threshold) / max(threshold * 1.5, 0.5)));
                    }
                }
                return edge;
            }

            float CoastEdge(float2 uv)
            {
                float2 texel = _NOBNVWidth / _ScreenParams.xy;
                float2 offsets[8] =
                {
                    float2(texel.x, 0), float2(-texel.x, 0), float2(0, texel.y), float2(0, -texel.y),
                    float2(texel.x, texel.y), float2(-texel.x, texel.y), float2(texel.x, -texel.y), float2(-texel.x, -texel.y)
                };
                float edge = 0.0;
                [unroll]
                for (int k = 0; k < 8; k++)
                {
                    float water = tex2D(_NOBNVMaskGroundUnit, uv + offsets[k]).a;
                    edge = max(edge, water > 0.35 ? 1.0 : 0.0);
                }
                return edge;
            }

            half4 frag(v2f i) : SV_Target
            {
                float2 uv = i.uv;
                float4 g = tex2D(_NOBNVMaskGround, uv);
                float4 a = tex2D(_NOBNVMaskAirSea, uv);
                float4 gu = tex2D(_NOBNVMaskGroundUnit, uv);

                float depth = DepthAt(uv);
                float farDepth = _ProjectionParams.z;

                float3 fill = 0;
                fill += _NOBNVGroundFill.rgb * _NOBNVGroundFillStrength * g.r;
                fill += _NOBNVFriendlyBuildingFill.rgb * _NOBNVBuildingFillStrength * g.g;
                fill += _NOBNVEnemyBuildingFill.rgb * _NOBNVBuildingFillStrength * g.b;
                fill += _NOBNVNeutralBuildingFill.rgb * _NOBNVBuildingFillStrength * g.a;
                fill += _NOBNVFriendlyAirFill.rgb * _NOBNVUnitFillStrength * a.r;
                fill += _NOBNVEnemyAirFill.rgb * _NOBNVUnitFillStrength * a.g;
                fill += _NOBNVFriendlySeaFill.rgb * _NOBNVUnitFillStrength * a.b;
                fill += _NOBNVEnemySeaFill.rgb * _NOBNVUnitFillStrength * a.a;
                fill += _NOBNVFriendlyGroundUnitFill.rgb * _NOBNVUnitFillStrength * gu.r;
                fill += _NOBNVEnemyGroundUnitFill.rgb * _NOBNVUnitFillStrength * gu.g;
                fill += _NOBNVNeutralUnitFill.rgb * _NOBNVUnitFillStrength * gu.b;

                float center = max(max(max(g.r, g.g), max(g.b, g.a)),
                                   max(max(a.r, a.g), max(a.b, a.a)));
                center = max(center, max(max(gu.r, gu.g), max(gu.b, gu.a)));

                if (center < 0.35)
                {
                    if (depth > farDepth * 0.985)
                        fill += _NOBNVSkyFill.rgb * _NOBNVSkyFillStrength;
                    return half4(fill, 1.0);
                }

                float edge = DepthEdge(uv, depth);
                float coast = (g.r > 0.35) ? CoastEdge(uv) : 0.0;

                float3 outline = _NOBNVColor.rgb;
                if (g.g > 0.35) outline = _NOBNVFriendlyBuildingOutline.rgb;
                else if (g.b > 0.35) outline = _NOBNVEnemyBuildingOutline.rgb;
                else if (g.a > 0.35) outline = _NOBNVNeutralBuildingOutline.rgb;
                if (a.r > 0.35) outline = _NOBNVFriendlyAirOutline.rgb;
                else if (a.g > 0.35) outline = _NOBNVEnemyAirOutline.rgb;
                else if (a.b > 0.35) outline = _NOBNVFriendlySeaOutline.rgb;
                else if (a.a > 0.35) outline = _NOBNVEnemySeaOutline.rgb;
                if (gu.r > 0.35) outline = _NOBNVFriendlyGroundUnitOutline.rgb;
                else if (gu.g > 0.35) outline = _NOBNVEnemyGroundUnitOutline.rgb;
                else if (gu.b > 0.35) outline = _NOBNVNeutralUnitOutline.rgb;

                float3 color = fill + outline * (edge * _NOBNVOutlineIntensity);
                color = max(color, _NOBNVCoastOutline.rgb * (coast * _NOBNVOutlineIntensity));
                return half4(color, 1.0);
            }
            ENDCG
        }
    }
    Fallback Off
}