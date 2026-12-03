Shader "Hidden/NOVISR/Composite"
{
    // Additive full-screen VISR composite. Runs at AfterRenderingPostProcessing
    // so night-vision colour grading, exposure and bloom cannot tint it.
    //
    // Inputs:
    //   _VisrMask  : R8 category mask (VisrCategory / 255), point sampled.
    //   _VisrDepth : RFloat linear eye depth from the VISR prepass.
    //
    // The mask boundary produces complete silhouettes in every direction
    // (left/right/top/bottom of buildings and units) because it is a binary
    // coverage test, not a depth-gradient test.

    Properties
    {
        _VisrMask ("Mask", 2D) = "black" {}
        _VisrDepth ("Depth", 2D) = "black" {}
        _SkyDepth ("Sky depth threshold", Float) = 500000
        _Width ("Outline radius (pixels)", Float) = 1.2
        _Intensity ("Outline intensity", Float) = 1

        _TerrainOutline ("Terrain outline", Color) = (0.35, 1.0, 0.65, 1)
        _TerrainFill ("Terrain fill", Color) = (0.10, 0.45, 0.25, 1)
        _TerrainFillStrength ("Terrain fill strength", Float) = 0.10

        _StaticOutline ("Static outline", Color) = (0.35, 0.85, 1.0, 1)
        _StaticFill ("Static fill", Color) = (0.08, 0.25, 0.40, 1)
        _StaticFillStrength ("Static fill strength", Float) = 0.08

        _BuildingFriendlyOutline ("Building friendly outline", Color) = (0.30, 0.90, 1.0, 1)
        _BuildingFriendlyFill ("Building friendly fill", Color) = (0.06, 0.28, 0.45, 1)
        _BuildingEnemyOutline ("Building enemy outline", Color) = (1.0, 0.35, 0.18, 1)
        _BuildingEnemyFill ("Building enemy fill", Color) = (0.42, 0.08, 0.03, 1)
        _BuildingNeutralOutline ("Building neutral outline", Color) = (0.80, 0.85, 0.90, 1)
        _BuildingNeutralFill ("Building neutral fill", Color) = (0.22, 0.25, 0.28, 1)
        _BuildingFillStrength ("Building fill strength", Float) = 0.12

        _AirFriendlyOutline ("Air friendly outline", Color) = (0.45, 0.95, 1.0, 1)
        _AirFriendlyFill ("Air friendly fill", Color) = (0.06, 0.30, 0.48, 1)
        _AirEnemyOutline ("Air enemy outline", Color) = (1.0, 0.45, 0.20, 1)
        _AirEnemyFill ("Air enemy fill", Color) = (0.48, 0.12, 0.04, 1)

        _SeaFriendlyOutline ("Sea friendly outline", Color) = (0.20, 0.80, 1.0, 1)
        _SeaFriendlyFill ("Sea friendly fill", Color) = (0.04, 0.24, 0.47, 1)
        _SeaEnemyOutline ("Sea enemy outline", Color) = (1.0, 0.50, 0.20, 1)
        _SeaEnemyFill ("Sea enemy fill", Color) = (0.50, 0.14, 0.03, 1)

        _GroundFriendlyOutline ("Ground friendly outline", Color) = (0.50, 1.0, 0.45, 1)
        _GroundFriendlyFill ("Ground friendly fill", Color) = (0.08, 0.36, 0.10, 1)
        _GroundEnemyOutline ("Ground enemy outline", Color) = (1.0, 0.55, 0.18, 1)
        _GroundEnemyFill ("Ground enemy fill", Color) = (0.50, 0.20, 0.02, 1)

        _UnitNeutralOutline ("Neutral unit outline", Color) = (0.80, 0.85, 0.90, 1)
        _UnitNeutralFill ("Neutral unit fill", Color) = (0.22, 0.25, 0.28, 1)
        _UnitFillStrength ("Unit fill strength", Float) = 0.14

        _SkyFill ("Sky fill", Color) = (0.05, 0.16, 0.52, 1)
        _SkyFillStrength ("Sky fill strength", Float) = 0.12

        _CoastColor ("Coastline", Color) = (0.30, 0.95, 1.0, 1)
        _CoastStrength ("Coastline strength", Float) = 1
    }

    SubShader
    {
        Tags { "RenderType" = "Overlay" "Queue" = "Overlay" }

        Pass
        {
            Name "NOVISR Composite"
            ZTest Always
            ZWrite Off
            Cull Off
            Blend One One
            ColorMask RGB

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _VisrMask;
            sampler2D_float _VisrDepth;
            float4 _VisrMask_TexelSize;

            float _SkyDepth;
            float _Width;
            float _Intensity;

            float4 _TerrainOutline;
            float4 _TerrainFill;
            float _TerrainFillStrength;

            float4 _StaticOutline;
            float4 _StaticFill;
            float _StaticFillStrength;

            float4 _BuildingFriendlyOutline;
            float4 _BuildingFriendlyFill;
            float4 _BuildingEnemyOutline;
            float4 _BuildingEnemyFill;
            float4 _BuildingNeutralOutline;
            float4 _BuildingNeutralFill;
            float _BuildingFillStrength;

            float4 _AirFriendlyOutline;
            float4 _AirFriendlyFill;
            float4 _AirEnemyOutline;
            float4 _AirEnemyFill;

            float4 _SeaFriendlyOutline;
            float4 _SeaFriendlyFill;
            float4 _SeaEnemyOutline;
            float4 _SeaEnemyFill;

            float4 _GroundFriendlyOutline;
            float4 _GroundFriendlyFill;
            float4 _GroundEnemyOutline;
            float4 _GroundEnemyFill;

            float4 _UnitNeutralOutline;
            float4 _UnitNeutralFill;
            float _UnitFillStrength;

            float4 _SkyFill;
            float _SkyFillStrength;

            float4 _CoastColor;
            float _CoastStrength;

            // Must match VisrCategory in C#.
            #define CAT_NONE 0
            #define CAT_TERRAIN 1
            #define CAT_STATIC 2
            #define CAT_BUILDING_FRIENDLY 3
            #define CAT_BUILDING_ENEMY 4
            #define CAT_BUILDING_NEUTRAL 5
            #define CAT_AIR_FRIENDLY 6
            #define CAT_AIR_ENEMY 7
            #define CAT_SEA_FRIENDLY 8
            #define CAT_SEA_ENEMY 9
            #define CAT_GROUND_FRIENDLY 10
            #define CAT_GROUND_ENEMY 11
            #define CAT_UNIT_NEUTRAL 12
            #define CAT_WATER 13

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
                o.pos = float4(v.vertex.xy, 0.0, 1.0);
                o.uv = v.uv;
                return o;
            }

            int MaskAt(float2 uv)
            {
                return (int)round(tex2D(_VisrMask, uv).r * 255.0);
            }

            float DepthAt(float2 uv)
            {
                return tex2D(_VisrDepth, uv).r;
            }

            bool IsLandCat(int c)
            {
                return c == CAT_TERRAIN || c == CAT_STATIC;
            }

            bool IsSolidCat(int c)
            {
                return c != CAT_NONE && c != CAT_WATER;
            }

            float3 OutlineColorOf(int c)
            {
                if (c == CAT_TERRAIN) return _TerrainOutline.rgb;
                if (c == CAT_STATIC) return _StaticOutline.rgb;
                if (c == CAT_BUILDING_FRIENDLY) return _BuildingFriendlyOutline.rgb;
                if (c == CAT_BUILDING_ENEMY) return _BuildingEnemyOutline.rgb;
                if (c == CAT_BUILDING_NEUTRAL) return _BuildingNeutralOutline.rgb;
                if (c == CAT_AIR_FRIENDLY) return _AirFriendlyOutline.rgb;
                if (c == CAT_AIR_ENEMY) return _AirEnemyOutline.rgb;
                if (c == CAT_SEA_FRIENDLY) return _SeaFriendlyOutline.rgb;
                if (c == CAT_SEA_ENEMY) return _SeaEnemyOutline.rgb;
                if (c == CAT_GROUND_FRIENDLY) return _GroundFriendlyOutline.rgb;
                if (c == CAT_GROUND_ENEMY) return _GroundEnemyOutline.rgb;
                if (c == CAT_UNIT_NEUTRAL) return _UnitNeutralOutline.rgb;
                return float3(0.0, 0.0, 0.0);
            }

            float3 FillColorOf(int c)
            {
                if (c == CAT_TERRAIN) return _TerrainFill.rgb;
                if (c == CAT_STATIC) return _StaticFill.rgb;
                if (c == CAT_BUILDING_FRIENDLY) return _BuildingFriendlyFill.rgb;
                if (c == CAT_BUILDING_ENEMY) return _BuildingEnemyFill.rgb;
                if (c == CAT_BUILDING_NEUTRAL) return _BuildingNeutralFill.rgb;
                if (c == CAT_AIR_FRIENDLY) return _AirFriendlyFill.rgb;
                if (c == CAT_AIR_ENEMY) return _AirEnemyFill.rgb;
                if (c == CAT_SEA_FRIENDLY) return _SeaFriendlyFill.rgb;
                if (c == CAT_SEA_ENEMY) return _SeaEnemyFill.rgb;
                if (c == CAT_GROUND_FRIENDLY) return _GroundFriendlyFill.rgb;
                if (c == CAT_GROUND_ENEMY) return _GroundEnemyFill.rgb;
                if (c == CAT_UNIT_NEUTRAL) return _UnitNeutralFill.rgb;
                return float3(0.0, 0.0, 0.0);
            }

            float FillStrengthOf(int c)
            {
                if (c == CAT_TERRAIN) return _TerrainFillStrength;
                if (c == CAT_STATIC) return _StaticFillStrength;
                if (c >= CAT_BUILDING_FRIENDLY && c <= CAT_BUILDING_NEUTRAL) return _BuildingFillStrength;
                return _UnitFillStrength;
            }

            float4 frag(v2f i) : SV_Target
            {
                float2 uv = i.uv;
                float2 stepUV = _VisrMask_TexelSize.xy * max(_Width, 0.5);

                int center = MaskAt(uv);
                float depth = DepthAt(uv);
                bool centerSky = (center == CAT_NONE) && (depth > _SkyDepth);

                float3 color = float3(0.0, 0.0, 0.0);
                if (centerSky)
                    color = _SkyFill.rgb * _SkyFillStrength;
                else if (IsSolidCat(center))
                    color = FillColorOf(center) * FillStrengthOf(center);

                float outline = 0.0;
                int outlineCat = center;
                float coast = 0.0;

                static const float2 offsets[8] =
                {
                    float2(1.0, 0.0), float2(-1.0, 0.0),
                    float2(0.0, 1.0), float2(0.0, -1.0),
                    float2(0.7071, 0.7071), float2(-0.7071, 0.7071),
                    float2(0.7071, -0.7071), float2(-0.7071, -0.7071)
                };

                [unroll]
                for (int k = 0; k < 8; k++)
                {
                    float2 nuv = uv + offsets[k] * stepUV;
                    int n = MaskAt(nuv);
                    float nd = DepthAt(nuv);
                    bool nSky = (n == CAT_NONE) && (nd > _SkyDepth);

                    if (center == CAT_WATER)
                    {
                        if (IsLandCat(n))
                            coast = 1.0;
                    }
                    else if (center == CAT_TERRAIN)
                    {
                        if (nSky)
                        {
                            outline = 1.0;
                            outlineCat = center;
                        }
                        else if (n == CAT_WATER)
                        {
                            coast = 1.0;
                        }
                    }
                    else if (center == CAT_STATIC)
                    {
                        // Static facilities get a complete outline like buildings:
                        // the bottom edge against terrain must be visible too.
                        if (nSky)
                        {
                            outline = 1.0;
                            outlineCat = center;
                        }
                        else if (n == CAT_WATER)
                        {
                            coast = 1.0;
                        }
                        else if (n != center)
                        {
                            outline = 1.0;
                            outlineCat = center;
                        }
                    }
                    else if (center != CAT_NONE)
                    {
                        if (n != center)
                        {
                            outline = 1.0;
                            outlineCat = center;
                        }
                    }
                    else if (centerSky)
                    {
                        // Widen the silhouette onto the sky side by one radius.
                        if (IsSolidCat(n))
                        {
                            outline = 1.0;
                            outlineCat = n;
                        }
                    }
                }

                if (outline > 0.0)
                    color += OutlineColorOf(outlineCat) * _Intensity;

                if (coast > 0.0)
                    color += _CoastColor.rgb * _CoastStrength * _Intensity;

                return float4(color, 1.0);
            }
            ENDCG
        }
    }

    Fallback Off
}
