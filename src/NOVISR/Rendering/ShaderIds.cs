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

        internal static readonly int TerrainOutline = Shader.PropertyToID("_TerrainOutline");
        internal static readonly int TerrainFill = Shader.PropertyToID("_TerrainFill");
        internal static readonly int TerrainFillStrength = Shader.PropertyToID("_TerrainFillStrength");
        internal static readonly int TerrainWidth = Shader.PropertyToID("_TerrainWidth");
        internal static readonly int TerrainIntensity = Shader.PropertyToID("_TerrainIntensity");
        internal static readonly int TerrainRidgeEnabled = Shader.PropertyToID("_TerrainRidgeEnabled");
        internal static readonly int TerrainRidgeSensitivity = Shader.PropertyToID("_TerrainRidgeSensitivity");
        internal static readonly int TerrainRidgeIntensity = Shader.PropertyToID("_TerrainRidgeIntensity");

        internal static readonly int FriendlyOutline = Shader.PropertyToID("_FriendlyOutline");
        internal static readonly int FriendlyFill = Shader.PropertyToID("_FriendlyFill");
        internal static readonly int FriendlyFillStrength = Shader.PropertyToID("_FriendlyFillStrength");
        internal static readonly int FriendlyWidth = Shader.PropertyToID("_FriendlyWidth");
        internal static readonly int FriendlyIntensity = Shader.PropertyToID("_FriendlyIntensity");

        internal static readonly int EnemyOutline = Shader.PropertyToID("_EnemyOutline");
        internal static readonly int EnemyFill = Shader.PropertyToID("_EnemyFill");
        internal static readonly int EnemyFillStrength = Shader.PropertyToID("_EnemyFillStrength");
        internal static readonly int EnemyWidth = Shader.PropertyToID("_EnemyWidth");
        internal static readonly int EnemyIntensity = Shader.PropertyToID("_EnemyIntensity");

        internal static readonly int NeutralOutline = Shader.PropertyToID("_NeutralOutline");
        internal static readonly int NeutralFill = Shader.PropertyToID("_NeutralFill");
        internal static readonly int NeutralFillStrength = Shader.PropertyToID("_NeutralFillStrength");
        internal static readonly int NeutralWidth = Shader.PropertyToID("_NeutralWidth");
        internal static readonly int NeutralIntensity = Shader.PropertyToID("_NeutralIntensity");

        internal static readonly int SkyFill = Shader.PropertyToID("_SkyFill");
        internal static readonly int SkyFillStrength = Shader.PropertyToID("_SkyFillStrength");

        internal static readonly int CoastColor = Shader.PropertyToID("_CoastColor");
        internal static readonly int CoastWidth = Shader.PropertyToID("_CoastWidth");
        internal static readonly int CoastStrength = Shader.PropertyToID("_CoastStrength");
    }
}
