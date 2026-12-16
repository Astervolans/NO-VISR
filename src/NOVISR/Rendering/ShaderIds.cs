using UnityEngine;

namespace NOVISR.Rendering
{
    /// <summary>Shader property IDs, resolved once.</summary>
    internal static class ShaderIds
    {
        // Mask pass.
        internal static readonly int MaskValue = Shader.PropertyToID("_MaskValue");
        internal static readonly int Cull = Shader.PropertyToID("_Cull");
        internal static readonly int BatchBaseOffset = Shader.PropertyToID("_BatchBaseOffset");

        // Hi-Z compute & indirect culling.
        internal static readonly int SourceDepth = Shader.PropertyToID("_SourceDepth");
        internal static readonly int SrcMipTex = Shader.PropertyToID("_SrcMipTex");
        internal static readonly int DstMip = Shader.PropertyToID("_DstMip");
        internal static readonly int SrcWidth = Shader.PropertyToID("_SrcWidth");
        internal static readonly int SrcHeight = Shader.PropertyToID("_SrcHeight");
        internal static readonly int DstWidth = Shader.PropertyToID("_DstWidth");
        internal static readonly int DstHeight = Shader.PropertyToID("_DstHeight");
        internal static readonly int SrcMipLevel = Shader.PropertyToID("_SrcMipLevel");

        internal static readonly int VisrInstances = Shader.PropertyToID("_VisrInstances");
        internal static readonly int BatchBounds = Shader.PropertyToID("_BatchBounds");
        internal static readonly int BatchBaseOffsets = Shader.PropertyToID("_BatchBaseOffsets");
        internal static readonly int HiZTex = Shader.PropertyToID("_HiZTex");
        internal static readonly int VisibleIndices = Shader.PropertyToID("_VisibleIndices");
        internal static readonly int ArgsBuffer = Shader.PropertyToID("_ArgsBuffer");
        internal static readonly int CullDebugCounts = Shader.PropertyToID("_CullDebugCounts");

        internal static readonly int InstanceCount = Shader.PropertyToID("_InstanceCount");
        internal static readonly int BatchCount = Shader.PropertyToID("_BatchCount");
        internal static readonly int HiZWidth = Shader.PropertyToID("_HiZWidth");
        internal static readonly int HiZHeight = Shader.PropertyToID("_HiZHeight");
        internal static readonly int HiZMipCount = Shader.PropertyToID("_HiZMipCount");
        internal static readonly int FlipUvY = Shader.PropertyToID("_FlipUvY");
        internal static readonly int EnableDebugCount = Shader.PropertyToID("_EnableDebugCount");
        internal static readonly int NearClip = Shader.PropertyToID("_NearClip");
        internal static readonly int DepthBias = Shader.PropertyToID("_DepthBias");
        internal static readonly int ViewMatrix = Shader.PropertyToID("_ViewMatrix");
        internal static readonly int GpuProjMatrix = Shader.PropertyToID("_GpuProjMatrix");

        // Composite pass.
        internal static readonly int VisrMask = Shader.PropertyToID("_VisrMask");
        internal static readonly int VisrDepth = Shader.PropertyToID("_VisrDepth");
        internal static readonly int VisrCockpitMask = Shader.PropertyToID("_VisrCockpitMask");
        internal static readonly int SkyDepth = Shader.PropertyToID("_SkyDepth");
        internal static readonly int MaskSchema = Shader.PropertyToID("_MaskSchema");
        internal static readonly int SrcBlend = Shader.PropertyToID("_SrcBlend");
        internal static readonly int DstBlend = Shader.PropertyToID("_DstBlend");
        internal static readonly int DebugMode = Shader.PropertyToID("_DebugMode");
        internal static readonly int DebugCullRect = Shader.PropertyToID("_DebugCullRect");
        internal static readonly int DebugCullRectEnabled = Shader.PropertyToID("_DebugCullRectEnabled");

        internal static readonly int CatOutline = Shader.PropertyToID("_CatOutline");
        internal static readonly int CatFill = Shader.PropertyToID("_CatFill");
        internal static readonly int CoastOutlineColor = Shader.PropertyToID("_CoastOutlineColor");
        internal static readonly int OutlineWidth = Shader.PropertyToID("_OutlineWidth");

        internal static readonly int NoiseEnabled = Shader.PropertyToID("_NoiseEnabled");
        internal static readonly int NoiseStrength = Shader.PropertyToID("_NoiseStrength");
        internal static readonly int NoiseTime = Shader.PropertyToID("_NoiseTime");

        internal static readonly int CenterLimitEnabled = Shader.PropertyToID("_CenterLimitEnabled");
        internal static readonly int CenterLimitHalfAngle = Shader.PropertyToID("_CenterLimitHalfAngle");
        internal static readonly int CenterLimitFeather = Shader.PropertyToID("_CenterLimitFeather");
        internal static readonly int CenterLimitTanHalfFovY = Shader.PropertyToID("_CenterLimitTanHalfFovY");
        internal static readonly int CenterLimitAspect = Shader.PropertyToID("_CenterLimitAspect");

        internal static readonly int CockpitMaskActive = Shader.PropertyToID("_CockpitMaskActive");
        internal static readonly int CockpitOpacity = Shader.PropertyToID("_CockpitOpacity");
        internal static readonly int CockpitMaskYFlip = Shader.PropertyToID("_CockpitMaskYFlip");
    }
}
