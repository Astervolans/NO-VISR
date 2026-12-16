Shader "Hidden/NOVISR/Composite"
{
    // Full-screen VISR composite. Runs after post-processing (or after cockpit
    // overlay when see-through cockpit is active) so night-vision colour
    // grading, exposure and bloom cannot tint it.
    //
    // Supports both Monochrome (all solid categories share one palette) and
    // FullColor (per-category outline and fill tables) via _CatOutline/_CatFill.
    //
    // Uses Blend [_SrcBlend] [_DstBlend]:
    //   Normal mode : One / OneMinusSrcAlpha
    //     - Outside cockpit (alpha = 0): pure additive (src + dst)
    //     - Inside cockpit (alpha = opacity * cone): 70% VISR + 30% cockpit
    //   Debug mode  : SrcAlpha / OneMinusSrcAlpha

    Properties
    {
        _VisrMask ("Mask", 2D) = "black" {}
        _VisrDepth ("Depth", 2D) = "black" {}
        _VisrCockpitMask ("Cockpit Mask", 2D) = "black" {}
        _SkyDepth ("Sky depth threshold", Float) = 500000
        _MaskSchema ("Mask schema version", Float) = 7

        _DebugMode ("Mask debug overlay", Float) = 0
        _DebugCullRect ("Debug cull rect (normalized)", Vector) = (0, 0, 1, 1)
        _DebugCullRectEnabled ("Debug cull rect enabled", Float) = 0
        _SrcBlend ("Source blend", Float) = 1
        _DstBlend ("Destination blend", Float) = 10

        _OutlineWidth ("Unified outline width", Float) = 1.5
        _CoastOutlineColor ("Coastline outline colour", Color) = (0.30, 0.90, 1.0, 1)

        _NoiseEnabled ("Noise enabled", Float) = 0
        _NoiseStrength ("Noise strength", Float) = 0.35
        _NoiseTime ("Noise time", Float) = 0

        _CenterLimitEnabled ("Center limit enabled", Float) = 0
        _CenterLimitHalfAngle ("Center limit half angle (radians)", Float) = 0.785398
        _CenterLimitFeather ("Center limit feather (radians)", Float) = 0.10472
        _CenterLimitTanHalfFovY ("Center limit tan half FOV Y", Float) = 1
        _CenterLimitAspect ("Center limit aspect", Float) = 1.7778

        _CockpitMaskActive ("Cockpit mask active", Float) = 0
        _CockpitOpacity ("Cockpit see-through opacity", Float) = 0
        _CockpitMaskYFlip ("Cockpit mask Y flip", Float) = 0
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
            Blend [_SrcBlend] [_DstBlend]
            ColorMask RGB

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #include "UnityCG.cginc"

            sampler2D _VisrMask;
            sampler2D_float _VisrDepth;
            sampler2D _VisrCockpitMask;
            float4 _VisrMask_TexelSize;

            float _SkyDepth;
            float _MaskSchema;
            float _DebugMode;
            float4 _DebugCullRect;
            float _DebugCullRectEnabled;

            float _OutlineWidth;
            float4 _CoastOutlineColor;

            uniform float4 _CatOutline[14];
            uniform float4 _CatFill[14];

            float _NoiseEnabled;
            float _NoiseStrength;
            float _NoiseTime;

            float _CenterLimitEnabled;
            float _CenterLimitHalfAngle;
            float _CenterLimitFeather;
            float _CenterLimitTanHalfFovY;
            float _CenterLimitAspect;

            float _CockpitMaskActive;
            float _CockpitOpacity;
            float _CockpitMaskYFlip;

            // Must match VisrCategory in C#.
            #define CAT_NONE 0
            #define CAT_TERRAIN 1
            #define CAT_STATIC 2
            #define CAT_BUILDING_F 3
            #define CAT_BUILDING_E 4
            #define CAT_BUILDING_N 5
            #define CAT_AIR_F 6
            #define CAT_AIR_E 7
            #define CAT_SEA_F 8
            #define CAT_SEA_E 9
            #define CAT_GROUND_F 10
            #define CAT_GROUND_E 11
            #define CAT_UNIT_N 12
            #define CAT_WATER 13

            #define RIDGE_SENSITIVITY 0.025
            #define RIDGE_INTENSITY 0.85
            #define NOISE_AMPLITUDE 0.10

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

            bool IsSolidCat(int c)
            {
                return c > CAT_NONE && c < CAT_WATER;
            }

            float3 OutlineColorOf(int c)
            {
                int idx = clamp(c, 0, CAT_WATER);
                return _CatOutline[idx].rgb;
            }

            float3 FillColorOf(int c)
            {
                int idx = clamp(c, 0, CAT_WATER);
                return _CatFill[idx].rgb;
            }

            bool IsCoastContact(float dA, float dB)
            {
                float limit = max(35.0, min(dA, dB) * 0.12);
                return abs(dA - dB) <= limit;
            }

            float OutlineWidthPx()
            {
                return max(_OutlineWidth, 0.5);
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
                    if (IsSolidCat(n))
                    {
                        outline = 1.0;
                        outlineCat = n;
                    }
                }
            }

            void SampleSky(float2 uv, inout float outline, inout int outlineCat)
            {
                float w = OutlineWidthPx();
                if (w > 2.2)
                    SampleSkyRing(uv, w * 0.5, outline, outlineCat);
                SampleSkyRing(uv, w, outline, outlineCat);
            }

            void SampleWaterRing(float2 uv, float radius, float depth, inout float outline, inout int outlineCat, inout float coast)
            {
                float2 stepUV = _VisrMask_TexelSize.xy * radius;
                [unroll]
                for (int k = 0; k < 8; k++)
                {
                    float2 nuv = uv + kOffsets[k] * stepUV;
                    int n = MaskAt(nuv);
                    if (n == CAT_TERRAIN || n == CAT_STATIC)
                    {
                        float nd = DepthAt(nuv);
                        if (IsCoastContact(depth, nd))
                        {
                            coast = 1.0;
                        }
                        else if (depth > nd)
                        {
                            outline = 1.0;
                            outlineCat = n;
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

                float sens = RIDGE_SENSITIVITY;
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

                    if (nA == CAT_TERRAIN && nB == CAT_TERRAIN)
                    {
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

            void SampleSolidRing(float2 uv, float radius, int center, inout float outline, inout int outlineCat)
            {
                float2 stepUV = _VisrMask_TexelSize.xy * radius;
                [unroll]
                for (int k = 0; k < 8; k++)
                {
                    float2 nuv = uv + kOffsets[k] * stepUV;
                    int n = MaskAt(nuv);
                    if (n != center)
                    {
                        outline = 1.0;
                        outlineCat = center;
                    }
                }
            }

            float Hash21(float2 p)
            {
                p = frac(p * float2(123.34, 456.21));
                p += dot(p, p + 45.32);
                return frac(p.x * p.y);
            }

            float NoiseAt(float2 uv)
            {
                float2 pixel = floor(uv * _VisrMask_TexelSize.zw);
                float n = Hash21(pixel + _NoiseTime * float2(17.13, 59.71));
                return n * n;
            }

            float ViewAngle(float2 uv)
            {
                float2 ndc = uv * 2.0 - 1.0;
                float2 view = float2(ndc.x * _CenterLimitAspect, ndc.y) * _CenterLimitTanHalfFovY;
                return atan(length(view));
            }

            float OverlayMask(float2 uv)
            {
                if (_CenterLimitEnabled < 0.5)
                    return 1.0;

                float angle = ViewAngle(uv);
                float halfAngle = max(_CenterLimitHalfAngle, 0.01);
                float feather = max(_CenterLimitFeather, 0.001);
                float inner = max(0.002, halfAngle - feather);
                return 1.0 - smoothstep(inner, halfAngle, angle);
            }

            float4 DebugColorOf(int c, bool sky)
            {
                if (c == CAT_NONE)
                    return sky
                        ? float4(0.00, 0.02, 0.08, 0.55)
                        : float4(1.00, 0.00, 1.00, 0.85);
                if (c == CAT_TERRAIN)    return float4(0.00, 0.35, 0.00, 0.75);
                if (c == CAT_STATIC)     return float4(0.55, 0.40, 0.00, 0.85);
                if (c == CAT_BUILDING_F) return float4(0.00, 0.25, 0.90, 0.85);
                if (c == CAT_BUILDING_E) return float4(0.90, 0.00, 0.00, 0.85);
                if (c == CAT_BUILDING_N) return float4(0.45, 0.45, 0.45, 0.85);
                if (c == CAT_AIR_F)      return float4(0.10, 0.85, 1.00, 0.90);
                if (c == CAT_AIR_E)      return float4(1.00, 0.18, 0.06, 0.90);
                if (c == CAT_SEA_F)      return float4(0.00, 0.90, 0.35, 0.90);
                if (c == CAT_SEA_E)      return float4(1.00, 0.28, 0.00, 0.90);
                if (c == CAT_GROUND_F)   return float4(0.18, 1.00, 0.18, 0.90);
                if (c == CAT_GROUND_E)   return float4(1.00, 0.48, 0.02, 0.90);
                if (c == CAT_UNIT_N)     return float4(0.90, 0.90, 0.70, 0.90);
                if (c == CAT_WATER)      return float4(0.00, 0.08, 0.80, 0.75);
                return float4(1.0, 1.0, 1.0, 1.0);
            }

            float4 frag(v2f i) : SV_Target
            {
                float2 uv = i.uv;

                if (_DebugMode > 0.5)
                {
                    int dbgCenter = MaskAt(uv);
                    float dbgDepth = DepthAt(uv);
                    bool dbgSky = (dbgCenter == CAT_NONE) && (dbgDepth > _SkyDepth);
                    float4 dbgColor = DebugColorOf(dbgCenter, dbgSky);

                    if (_CenterLimitEnabled > 0.5)
                    {
                        float angle = ViewAngle(uv);
                        float halfAngle = max(_CenterLimitHalfAngle, 0.01);
                        float feather = max(_CenterLimitFeather, 0.001);
                        float inner = max(0.002, halfAngle - feather);
                        float inside = 1.0 - smoothstep(inner, halfAngle, angle);

                        // Dim the area the normal overlay would not cover, so the
                        // effective view range (inner feather to outer cone) reads at a glance.
                        dbgColor.rgb *= lerp(0.30, 1.0, inside);

                        float aw = max(fwidth(angle), 0.00035);
                        float outerLine = 1.0 - smoothstep(aw * 0.6, aw * 1.8, abs(angle - halfAngle));
                        float innerLine = 1.0 - smoothstep(aw * 0.6, aw * 1.8, abs(angle - inner));
                        dbgColor.rgb = lerp(dbgColor.rgb, float3(1.0, 0.92, 0.15), outerLine);
                        dbgColor.rgb = lerp(dbgColor.rgb, float3(1.0, 0.55, 0.05), innerLine * 0.9);
                        dbgColor.a = max(dbgColor.a, max(outerLine, innerLine) * 0.95);
                    }

                    if (_DebugCullRectEnabled > 0.5)
                    {
                        // White outline of the scissor rectangle the mask/composite
                        // passes use when MaskDebug is off.
                        float2 px = uv * _VisrMask_TexelSize.zw;
                        float2 lo = _DebugCullRect.xy * _VisrMask_TexelSize.zw;
                        float2 hi = _DebugCullRect.zw * _VisrMask_TexelSize.zw;
                        float2 q = abs(px - (lo + hi) * 0.5) - (hi - lo) * 0.5;
                        float sdBox = max(q.x, q.y);
                        float border = 1.0 - smoothstep(0.6, 1.7, abs(sdBox));
                        dbgColor.rgb = lerp(dbgColor.rgb, float3(1.0, 1.0, 1.0), border);
                        dbgColor.a = max(dbgColor.a, border * 0.95);
                    }

                    return dbgColor;
                }

                float coneMask = OverlayMask(uv);
                if (coneMask <= 0.0001)
                    return float4(0.0, 0.0, 0.0, 0.0);

                int center = MaskAt(uv);
                float depth = DepthAt(uv);
                bool centerSky = (center == CAT_NONE) && (depth > _SkyDepth);

                float3 color = float3(0.0, 0.0, 0.0);
                if (centerSky)
                    color = _CatFill[CAT_NONE].rgb;
                else if (IsSolidCat(center))
                    color = FillColorOf(center);

                float outline = 0.0;
                float ridgeOutline = 0.0;
                int outlineCat = center;
                float coast = 0.0;

                if (center == CAT_WATER)
                {
                    float w = OutlineWidthPx();
                    if (w > 2.2)
                        SampleWaterRing(uv, w * 0.5, depth, outline, outlineCat, coast);
                    SampleWaterRing(uv, w, depth, outline, outlineCat, coast);
                }
                else if (center == CAT_TERRAIN)
                {
                    float w = OutlineWidthPx();
                    if (w > 2.2)
                        SampleTerrainRing(uv, w * 0.5, depth, outline, outlineCat, ridgeOutline, coast);
                    SampleTerrainRing(uv, w, depth, outline, outlineCat, ridgeOutline, coast);
                }
                else if (IsSolidCat(center))
                {
                    float w = OutlineWidthPx();
                    if (w > 2.2)
                        SampleSolidRing(uv, w * 0.5, center, outline, outlineCat);
                    SampleSolidRing(uv, w, center, outline, outlineCat);
                }
                else if (centerSky)
                {
                    SampleSky(uv, outline, outlineCat);
                }

                float finalOutline = outline;
                if (outlineCat == CAT_TERRAIN)
                    finalOutline = max(outline, ridgeOutline * RIDGE_INTENSITY);

                if (finalOutline > 0.0)
                    color += OutlineColorOf(outlineCat) * finalOutline;

                if (coast > 0.0)
                    color += _CoastOutlineColor.rgb;

                if (_NoiseEnabled > 0.5)
                    color += NoiseAt(uv) * (_NoiseStrength * NOISE_AMPLITUDE);

                if (_CockpitMaskActive > 0.5)
                {
                    float2 cockpitUv = _CockpitMaskYFlip > 0.5 ? float2(uv.x, 1.0 - uv.y) : uv;
                    float cockpit = tex2D(_VisrCockpitMask, cockpitUv).r > 0.5 ? 1.0 : 0.0;
                    if (cockpit > 0.5)
                    {
                        float alpha = saturate(_CockpitOpacity) * coneMask;
                        return float4(color * alpha, alpha);
                    }
                }

                return float4(color * coneMask, 0.0);
            }
            ENDCG
        }
    }

    Fallback Off
}
