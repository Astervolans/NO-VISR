using UnityEngine;

namespace NOVISR.Rendering
{
    /// <summary>Shader property IDs, resolved once.</summary>
    internal static class ShaderIds
    {
        // Mask pass.
        internal static readonly int MaskValue = Shader.PropertyToID("_MaskValue");

        // Composite pass.
        internal static readonly int VisrMask = Shader.PropertyToID("_VisrMask");
        internal static readonly int VisrDepth = Shader.PropertyToID("_VisrDepth");
        internal static readonly int SkyDepth = Shader.PropertyToID("_SkyDepth");
        internal static readonly int MaskSchema = Shader.PropertyToID("_MaskSchema");
        internal static readonly int SrcBlend = Shader.PropertyToID("_SrcBlend");
        internal static readonly int DstBlend = Shader.PropertyToID("_DstBlend");
        internal static readonly int DebugMode = Shader.PropertyToID("_DebugMode");

        internal static readonly int OutlineColor = Shader.PropertyToID("_OutlineColor");
        internal static readonly int OutlineWidth = Shader.PropertyToID("_OutlineWidth");
        internal static readonly int OutlineIntensity = Shader.PropertyToID("_OutlineIntensity");

        internal static readonly int ObjectFill = Shader.PropertyToID("_ObjectFill");
        internal static readonly int ObjectFillStrength = Shader.PropertyToID("_ObjectFillStrength");
        internal static readonly int SkyFill = Shader.PropertyToID("_SkyFill");
        internal static readonly int SkyFillStrength = Shader.PropertyToID("_SkyFillStrength");

        internal static readonly int NoiseEnabled = Shader.PropertyToID("_NoiseEnabled");
        internal static readonly int NoiseStrength = Shader.PropertyToID("_NoiseStrength");
        internal static readonly int NoiseTime = Shader.PropertyToID("_NoiseTime");

        internal static readonly int CenterLimitEnabled = Shader.PropertyToID("_CenterLimitEnabled");
        internal static readonly int CenterLimitHalfAngle = Shader.PropertyToID("_CenterLimitHalfAngle");
        internal static readonly int CenterLimitFeather = Shader.PropertyToID("_CenterLimitFeather");
        internal static readonly int CenterLimitTanHalfFovY = Shader.PropertyToID("_CenterLimitTanHalfFovY");
        internal static readonly int CenterLimitAspect = Shader.PropertyToID("_CenterLimitAspect");
    }
}
