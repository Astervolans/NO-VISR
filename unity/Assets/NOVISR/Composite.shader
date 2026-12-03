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

        _TerrainOutline ("Terrain outline", Color) = (0.35, 1.0, 0.65, 1)
        _TerrainFill ("Terrain fill", Color) = (0.10, 0.45, 0.25, 1)
        _TerrainFillStrength ("Terrain fill strength", Float) = 0.12
        _TerrainWidth ("Terrain outline width", Float) = 1.2
        _TerrainIntensity ("Terrain outline intensity", Float) = 1.0
        _TerrainRidgeEnabled ("Terrain internal ridges", Float) = 1.0
        _TerrainRidgeSensitivity ("Terrain ridge sensitivity", Float) = 0.025
        _TerrainRidgeIntensity ("Terrain ridge intensity", Float) = 0.85

        _FriendlyOutline ("Friendly outline", Color) = (0.30, 0.90, 1.0, 1)
        _FriendlyFill ("Friendly fill", Color) = (0.06, 0.28, 0.45, 1)
        _FriendlyFillStrength ("Friendly fill strength", Float) = 0.20
        _FriendlyWidth ("Friendly outline width", Float) = 1.5
        _FriendlyIntensity ("Friendly outline intensity", Float) = 1.2

        _EnemyOutline ("Enemy outline", Color) = (1.0, 0.35, 0.18, 1)
        _EnemyFill ("Enemy fill", Color) = (0.42, 0.08, 0.03, 1)
        _EnemyFillStrength ("Enemy fill strength", Float) = 0.20
        _EnemyWidth ("Enemy outline width", Float) = 1.5
        _EnemyIntensity ("Enemy outline intensity", Float) = 1.2

        _NeutralOutline ("Neutral outline", Color) = (0.80, 0.85, 0.90, 1)
        _NeutralFill ("Neutral fill", Color) = (0.22, 0.25, 0.28, 1)
        _NeutralFillStrength ("Neutral fill strength", Float) = 0.15
        _NeutralWidth ("Neutral outline width", Float) = 1.2
        _NeutralIntensity ("Neutral outline intensity", Float) = 1.0

        _SkyFill ("Sky fill", Color) = (0.05, 0.16, 0.52, 1)
        _SkyFillStrength ("Sky fill strength", Float) = 0.16

        _CoastColor ("Coastline", Color) = (0.30, 0.95, 1.0, 1)
        _CoastWidth ("Coastline width", Float) = 1.2
        _CoastStrength ("Coastline intensity", Float) = 1.0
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

            float4 _TerrainOutline;
            float4 _TerrainFill;
            float _TerrainFillStrength;
            float _TerrainWidth;
            float _TerrainIntensity;
            float _TerrainRidgeEnabled;
            float _TerrainRidgeSensitivity;
            float _TerrainRidgeIntensity;

            float4 _FriendlyOutline;
            float4 _FriendlyFill;
            float _FriendlyFillStrength;
            float _FriendlyWidth;
            float _FriendlyIntensity;

            float4 _EnemyOutline;
            float4 _EnemyFill;
            float _EnemyFillStrength;
            float _EnemyWidth;
            float _EnemyIntensity;

            float4 _NeutralOutline;
            float4 _NeutralFill;
            float _NeutralFillStrength;
            float _NeutralWidth;
            float _NeutralIntensity;

            float4 _SkyFill;
            float _SkyFillStrength;

            float4 _CoastColor;
            float _CoastWidth;
            float _CoastStrength;

            // Must match VisrCategory in C#.
            #define CAT_NONE 0
            #define CAT_TERRAIN 1
            #define CAT_FRIENDLY 2
            #define CAT_ENEMY 3
            #define CAT_NEUTRAL 4
            #define CAT_WATER 5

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
                return c == CAT_TERRAIN;
            }

            bool IsSolidCat(int c)
            {
                return c != CAT_NONE && c != CAT_WATER;
            }

            bool IsCoastContact(float dA, float dB)
            {
                float limit = max(35.0, min(dA, dB) * 0.12);
                return abs(dA - dB) <= limit;
            }

            float3 OutlineColorOf(int c)
            {
                if (c == CAT_TERRAIN) return _TerrainOutline.rgb;
                if (c == CAT_FRIENDLY) return _FriendlyOutline.rgb;
                if (c == CAT_ENEMY) return _EnemyOutline.rgb;
                if (c == CAT_NEUTRAL) return _NeutralOutline.rgb;
                return float3(0.0, 0.0, 0.0);
            }

            float OutlineWidthOf(int c)
            {
                if (c == CAT_TERRAIN) return max(_TerrainWidth, 0.5);
                if (c == CAT_FRIENDLY) return max(_FriendlyWidth, 0.5);
                if (c == CAT_ENEMY) return max(_EnemyWidth, 0.5);
                if (c == CAT_NEUTRAL) return max(_NeutralWidth, 0.5);
                if (c == CAT_WATER) return max(_CoastWidth, 0.5);
                return 0.5;
            }

            float OutlineIntensityOf(int c)
            {
                if (c == CAT_TERRAIN) return _TerrainIntensity;
                if (c == CAT_FRIENDLY) return _FriendlyIntensity;
                if (c == CAT_ENEMY) return _EnemyIntensity;
                if (c == CAT_NEUTRAL) return _NeutralIntensity;
                return 0.0;
            }

            float3 FillColorOf(int c)
            {
                if (c == CAT_TERRAIN) return _TerrainFill.rgb;
                if (c == CAT_FRIENDLY) return _FriendlyFill.rgb;
                if (c == CAT_ENEMY) return _EnemyFill.rgb;
                if (c == CAT_NEUTRAL) return _NeutralFill.rgb;
                return float3(0.0, 0.0, 0.0);
            }

            float FillStrengthOf(int c)
            {
                if (c == CAT_TERRAIN) return _TerrainFillStrength;
                if (c == CAT_FRIENDLY) return _FriendlyFillStrength;
                if (c == CAT_ENEMY) return _EnemyFillStrength;
                if (c == CAT_NEUTRAL) return _NeutralFillStrength;
                return 0.0;
            }

            static const float2 kOffsets[8] =
            {
                float2(1.0, 0.0), float2(-1.0, 0.0),
                float2(0.0, 1.0), float2(0.0, -1.0),
                float2(0.7071, 0.7071), float2(-0.7071, 0.7071),
                float2(0.7071, -0.7071), float2(-0.7071, -0.7071)
            };

            void SampleSkyRing(float2 uv, float radius, inout float outline, inout int outlineCat)
            {
                float2 stepUV = _VisrMask_TexelSize.xy * radius;
                [unroll]
                for (int k = 0; k < 8; k++)
                {
                    int n = MaskAt(uv + kOffsets[k] * stepUV);
                    if (IsSolidCat(n) && OutlineWidthOf(n) >= radius - 0.15)
                    {
                        outline = 1.0;
                        outlineCat = n;
                    }
                }
            }

            void SampleSky(float2 uv, inout float outline, inout int outlineCat)
            {
                float wT = max(_TerrainWidth, 0.5);
                float wF = max(_FriendlyWidth, 0.5);
                float wE = max(_EnemyWidth, 0.5);
                float wN = max(_NeutralWidth, 0.5);

                float maxW = max(max(wT, wN), max(wF, wE));
                float minW = min(min(wT, wN), min(wF, wE));

                if (maxW > 2.2)
                    SampleSkyRing(uv, maxW * 0.5, outline, outlineCat);
                else if (maxW - minW > 0.4)
                    SampleSkyRing(uv, minW, outline, outlineCat);

                SampleSkyRing(uv, maxW, outline, outlineCat);
            }

            void SampleWaterRing(float2 uv, float radius, float depth, inout float outline, inout int outlineCat, inout float coast)
            {
                float2 stepUV = _VisrMask_TexelSize.xy * radius;
                [unroll]
                for (int k = 0; k < 8; k++)
                {
                    float2 nuv = uv + kOffsets[k] * stepUV;
                    int n = MaskAt(nuv);
                    if (n == CAT_TERRAIN)
                    {
                        float nd = DepthAt(nuv);
                        if (IsCoastContact(depth, nd))
                        {
                            coast = 1.0;
                        }
                        else if (depth > nd)
                        {
                            outline = 1.0;
                            outlineCat = CAT_TERRAIN;
                        }
                    }
                }
            }

            void SampleTerrainRing(float2 uv, float radius, float depth, inout float outline, inout int outlineCat, inout float ridgeOutline, inout float coast)
            {
                float2 stepUV = _VisrMask_TexelSize.xy * radius;
                static const float2 kAxes[4] =
                {
                    float2(1.0, 0.0),
                    float2(0.0, 1.0),
                    float2(0.7071, 0.7071),
                    float2(0.7071, -0.7071)
                };

                float sens = max(_TerrainRidgeSensitivity, 0.002);
                float ridgeThresh = max(2.0, sqrt(max(depth, 1.0)) * (sens * 12.0) + depth * (sens * 0.25));
                float ridgeScale = max(ridgeThresh * 0.4, 1.5);

                [unroll]
                for (int a = 0; a < 4; a++)
                {
                    float2 delta = kAxes[a] * stepUV;
                    float2 uvA = uv + delta;
                    float2 uvB = uv - delta;

                    int nA = MaskAt(uvA);
                    float dA = DepthAt(uvA);
                    int nB = MaskAt(uvB);
                    float dB = DepthAt(uvB);

                    bool skyA = (nA == CAT_NONE) && (dA > _SkyDepth);
                    bool skyB = (nB == CAT_NONE) && (dB > _SkyDepth);

                    if (skyA || skyB)
                    {
                        outline = 1.0;
                        outlineCat = CAT_TERRAIN;
                    }

                    if (nA == CAT_WATER)
                    {
                        if (IsCoastContact(depth, dA))
                            coast = 1.0;
                        else if (dA > depth)
                        {
                            outline = 1.0;
                            outlineCat = CAT_TERRAIN;
                        }
                    }

                    if (nB == CAT_WATER)
                    {
                        if (IsCoastContact(depth, dB))
                            coast = 1.0;
                        else if (dB > depth)
                        {
                            outline = 1.0;
                            outlineCat = CAT_TERRAIN;
                        }
                    }

                    if (_TerrainRidgeEnabled > 0.5 && nA == CAT_TERRAIN && nB == CAT_TERRAIN)
                    {
                        // Second-difference convex ridge test: zero on tilted flat planes/runways,
                        // peaks strictly along mountain crests, cliffs and static structures over ground.
                        float maxJump = max(dA - depth, dB - depth);
                        float convex = (dA + dB) - 2.0 * depth;
                        float ridge = min(maxJump, max(0.0, convex));
                        if (ridge > ridgeThresh)
                        {
                            float factor = saturate((ridge - ridgeThresh) / ridgeScale);
                            ridgeOutline = max(ridgeOutline, factor);
                        }
                    }
                }
            }

            void SampleSolidRing(float2 uv, float radius, int center, float depth, inout float outline, inout int outlineCat)
            {
                float2 stepUV = _VisrMask_TexelSize.xy * radius;
                [unroll]
                for (int k = 0; k < 8; k++)
                {
                    float2 nuv = uv + kOffsets[k] * stepUV;
                    int n = MaskAt(nuv);
                    float nd = DepthAt(nuv);

                    if (n != center || (nd - depth) > max(4.0, depth * 0.05))
                    {
                        outline = 1.0;
                        outlineCat = center;
                    }
                }
            }

            float4 frag(v2f i) : SV_Target
            {
                float2 uv = i.uv;

                int center = MaskAt(uv);
                float depth = DepthAt(uv);
                bool centerSky = (center == CAT_NONE) && (depth > _SkyDepth);

                float3 color = float3(0.0, 0.0, 0.0);
                if (centerSky)
                    color = _SkyFill.rgb * _SkyFillStrength;
                else if (IsSolidCat(center))
                    color = FillColorOf(center) * FillStrengthOf(center);

                float outline = 0.0;
                float ridgeOutline = 0.0;
                int outlineCat = center;
                float coast = 0.0;

                if (center == CAT_WATER)
                {
                    float wMax = max(max(_CoastWidth, _TerrainWidth), 0.5);
                    if (wMax > 2.2)
                        SampleWaterRing(uv, wMax * 0.5, depth, outline, outlineCat, coast);
                    SampleWaterRing(uv, wMax, depth, outline, outlineCat, coast);
                }
                else if (center == CAT_TERRAIN)
                {
                    float w = max(_TerrainWidth, 0.5);
                    if (w > 2.2)
                        SampleTerrainRing(uv, w * 0.5, depth, outline, outlineCat, ridgeOutline, coast);
                    SampleTerrainRing(uv, w, depth, outline, outlineCat, ridgeOutline, coast);
                }
                else if (center != CAT_NONE)
                {
                    float w = OutlineWidthOf(center);
                    if (w > 2.2)
                        SampleSolidRing(uv, w * 0.5, center, depth, outline, outlineCat);
                    SampleSolidRing(uv, w, center, depth, outline, outlineCat);
                }
                else if (centerSky)
                {
                    SampleSky(uv, outline, outlineCat);
                }

                float finalOutline = outline;
                if (outlineCat == CAT_TERRAIN)
                    finalOutline = max(outline, ridgeOutline * _TerrainRidgeIntensity);

                if (finalOutline > 0.0)
                    color += OutlineColorOf(outlineCat) * OutlineIntensityOf(outlineCat) * finalOutline;

                if (coast > 0.0)
                    color += _CoastColor.rgb * _CoastStrength;

                return float4(color, 1.0);
            }
            ENDCG
        }
    }

    Fallback Off
}
