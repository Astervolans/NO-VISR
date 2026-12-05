Shader "Hidden/NOVISR/Composite"
{
    // Additive full-screen VISR composite. Runs at AfterRenderingPostProcessing
    // so night-vision colour grading, exposure and bloom cannot tint it.
    //
    // The minimal build draws exactly one outline style (terrain edges,
    // coastlines and unit/building silhouettes) and exactly two fills:
    // object fill and sky fill.
    //
    // Inputs:
    //   _VisrMask  : R8 category mask (VisrCategory / 255), point sampled.
    //   _VisrDepth : RFloat linear eye depth from the VISR prepass.
    //
    // Optional extras:
    //   _Noise*       : animated night-vision style grain.
    //   _CenterLimit* : soft cone around the view centre. The whole overlay
    //                   (fills, outlines, coastline and grain) fades to zero
    //                   outside the configured half-angle.

    Properties
    {
        _VisrMask ("Mask", 2D) = "black" {}
        _VisrDepth ("Depth", 2D) = "black" {}
        _SkyDepth ("Sky depth threshold", Float) = 500000
        _MaskSchema ("Mask schema version", Float) = 4

        _DebugMode ("Mask debug overlay", Float) = 0
        _SrcBlend ("Source blend", Float) = 1
        _DstBlend ("Destination blend", Float) = 1

        _OutlineColor ("Unified outline colour", Color) = (0.30, 0.90, 1.0, 1)
        _OutlineWidth ("Unified outline width", Float) = 1.5
        _OutlineIntensity ("Unified outline intensity", Float) = 1.1

        _ObjectFill ("Object fill colour", Color) = (0.06, 0.28, 0.45, 1)
        _ObjectFillStrength ("Object fill strength", Float) = 0.18
        _SkyFill ("Sky fill colour", Color) = (0.05, 0.16, 0.52, 1)
        _SkyFillStrength ("Sky fill strength", Float) = 0.16

        _NoiseEnabled ("Noise enabled", Float) = 0
        _NoiseStrength ("Noise strength", Float) = 0.35
        _NoiseTime ("Noise time", Float) = 0

        _CenterLimitEnabled ("Center limit enabled", Float) = 0
        _CenterLimitHalfAngle ("Center limit half angle (radians)", Float) = 0.785398
        _CenterLimitFeather ("Center limit feather (radians)", Float) = 0.10472
        _CenterLimitTanHalfFovY ("Center limit tan half FOV Y", Float) = 1
        _CenterLimitAspect ("Center limit aspect", Float) = 1.7778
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
            float4 _VisrMask_TexelSize;

            float _SkyDepth;
            float _MaskSchema;
            float _DebugMode;

            float4 _OutlineColor;
            float _OutlineWidth;
            float _OutlineIntensity;

            float4 _ObjectFill;
            float _ObjectFillStrength;
            float4 _SkyFill;
            float _SkyFillStrength;

            float _NoiseEnabled;
            float _NoiseStrength;
            float _NoiseTime;

            float _CenterLimitEnabled;
            float _CenterLimitHalfAngle;
            float _CenterLimitFeather;
            float _CenterLimitTanHalfFovY;
            float _CenterLimitAspect;

            // Must match VisrCategory in C#.
            #define CAT_NONE 0
            #define CAT_TERRAIN 1
            #define CAT_STATIC 2
            #define CAT_BUILDING_F 3
            #define CAT_BUILDING_E 4
            #define CAT_BUILDING_N 5
            #define CAT_UNIT_F 6
            #define CAT_UNIT_E 7
            #define CAT_UNIT_N 8
            #define CAT_WATER 9

            // Fixed internal tuning (was user-facing in the full build).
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
                return c != CAT_NONE && c != CAT_WATER;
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
                    if (IsSolidCat(n) && OutlineWidthPx() >= radius - 0.15)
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

            void SampleSolidRing(float2 uv, float radius, int center, inout float outline, inout int outlineCat)
            {
                float2 stepUV = _VisrMask_TexelSize.xy * radius;
                [unroll]
                for (int k = 0; k < 8; k++)
                {
                    float2 nuv = uv + kOffsets[k] * stepUV;
                    int n = MaskAt(nuv);

                    // A solid outline is a pure mask-category boundary. Do not
                    // fall back to a depth threshold: that made whole silhouettes
                    // disappear whenever two neighbouring objects happened to be
                    // close in depth.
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
                // One grain sample per mask pixel, reseeded at the configured
                // 30 Hz rate by _NoiseTime. Squaring keeps most of the grain dark
                // with occasional bright speckles, like sensor noise.
                float2 pixel = floor(uv * _VisrMask_TexelSize.zw);
                float n = Hash21(pixel + _NoiseTime * float2(17.13, 59.71));
                return n * n;
            }

            float OverlayMask(float2 uv)
            {
                if (_CenterLimitEnabled < 0.5)
                    return 1.0;

                // Reconstruct the view-space direction of this pixel from the
                // camera's vertical half-FOV and aspect, then measure its angle
                // from the forward axis. UV may be V-flipped; the cone is
                // rotationally symmetric, so that does not matter.
                float2 ndc = uv * 2.0 - 1.0;
                float2 view = float2(ndc.x * _CenterLimitAspect, ndc.y) * _CenterLimitTanHalfFovY;
                float angle = atan(length(view));

                float halfAngle = max(_CenterLimitHalfAngle, 0.01);
                float feather = max(_CenterLimitFeather, 0.001);
                float inner = max(0.002, halfAngle - feather);
                return 1.0 - smoothstep(inner, halfAngle, angle);
            }

            // Debug view: one flat colour per mask value, alpha blended over the
            // scene. Colours are linear; they are deliberately bright and
            // distinct rather than matched to the normal VISR palette.
            float4 DebugColorOf(int c, bool sky)
            {
                if (c == CAT_NONE)
                    return sky
                        ? float4(0.00, 0.02, 0.08, 0.55)   // no geometry / sky
                        : float4(1.00, 0.00, 1.00, 0.85);  // depth without a mask entry
                if (c == CAT_TERRAIN)    return float4(0.00, 0.35, 0.00, 0.75);
                if (c == CAT_STATIC)     return float4(0.55, 0.40, 0.00, 0.85);
                if (c == CAT_BUILDING_F) return float4(0.00, 0.25, 0.90, 0.85);
                if (c == CAT_BUILDING_E) return float4(0.90, 0.00, 0.00, 0.85);
                if (c == CAT_BUILDING_N) return float4(0.45, 0.45, 0.45, 0.85);
                if (c == CAT_UNIT_F)     return float4(0.00, 0.90, 0.35, 0.90);
                if (c == CAT_UNIT_E)     return float4(1.00, 0.25, 0.00, 0.90);
                if (c == CAT_UNIT_N)     return float4(0.90, 0.90, 0.70, 0.90);
                if (c == CAT_WATER)      return float4(0.00, 0.08, 0.80, 0.75);
                return float4(1.0, 1.0, 1.0, 1.0);
            }

            float4 frag(v2f i) : SV_Target
            {
                float2 uv = i.uv;

                int center = MaskAt(uv);
                float depth = DepthAt(uv);
                bool centerSky = (center == CAT_NONE) && (depth > _SkyDepth);

                // Debug replaces the normal overlay: no fill, outline, noise or
                // centre-limit mask. The material switches to alpha blending.
                if (_DebugMode > 0.5)
                    return DebugColorOf(center, centerSky);

                float3 color = float3(0.0, 0.0, 0.0);
                if (centerSky)
                    color = _SkyFill.rgb * _SkyFillStrength;
                else if (IsSolidCat(center))
                    color = _ObjectFill.rgb * _ObjectFillStrength;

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
                    color += _OutlineColor.rgb * _OutlineIntensity * finalOutline;

                if (coast > 0.0)
                    color += _OutlineColor.rgb * _OutlineIntensity;

                // Night-vision style grain, and the view-centre cone, both apply
                // to the finished additive overlay.
                color += NoiseAt(uv) * (_NoiseEnabled * _NoiseStrength * NOISE_AMPLITUDE);
                color *= OverlayMask(uv);

                return float4(color, 1.0);
            }
            ENDCG
        }
    }

    Fallback Off
}
