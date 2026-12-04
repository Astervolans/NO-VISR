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
            #include "CompositePass.cginc"
            ENDCG
        }

        Pass
        {
            Name "NOVISR_PACKED_COMPOSITE"
            ZTest Always
            ZWrite Off
            Cull Off
            Blend One One
            ColorMask RGB

            CGPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0
            #define VISR_PACKED 1
            #include "CompositePass.cginc"
            ENDCG
        }
    }

    Fallback Off
}
