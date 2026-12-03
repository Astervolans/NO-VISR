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
        internal static readonly int Width = Shader.PropertyToID("_Width");
        internal static readonly int Intensity = Shader.PropertyToID("_Intensity");

        internal static readonly int TerrainOutline = Shader.PropertyToID("_TerrainOutline");
        internal static readonly int TerrainFill = Shader.PropertyToID("_TerrainFill");
        internal static readonly int TerrainFillStrength = Shader.PropertyToID("_TerrainFillStrength");

        internal static readonly int StaticOutline = Shader.PropertyToID("_StaticOutline");
        internal static readonly int StaticFill = Shader.PropertyToID("_StaticFill");
        internal static readonly int StaticFillStrength = Shader.PropertyToID("_StaticFillStrength");

        internal static readonly int BuildingFriendlyOutline = Shader.PropertyToID("_BuildingFriendlyOutline");
        internal static readonly int BuildingFriendlyFill = Shader.PropertyToID("_BuildingFriendlyFill");
        internal static readonly int BuildingEnemyOutline = Shader.PropertyToID("_BuildingEnemyOutline");
        internal static readonly int BuildingEnemyFill = Shader.PropertyToID("_BuildingEnemyFill");
        internal static readonly int BuildingNeutralOutline = Shader.PropertyToID("_BuildingNeutralOutline");
        internal static readonly int BuildingNeutralFill = Shader.PropertyToID("_BuildingNeutralFill");
        internal static readonly int BuildingFillStrength = Shader.PropertyToID("_BuildingFillStrength");

        internal static readonly int AirFriendlyOutline = Shader.PropertyToID("_AirFriendlyOutline");
        internal static readonly int AirFriendlyFill = Shader.PropertyToID("_AirFriendlyFill");
        internal static readonly int AirEnemyOutline = Shader.PropertyToID("_AirEnemyOutline");
        internal static readonly int AirEnemyFill = Shader.PropertyToID("_AirEnemyFill");

        internal static readonly int SeaFriendlyOutline = Shader.PropertyToID("_SeaFriendlyOutline");
        internal static readonly int SeaFriendlyFill = Shader.PropertyToID("_SeaFriendlyFill");
        internal static readonly int SeaEnemyOutline = Shader.PropertyToID("_SeaEnemyOutline");
        internal static readonly int SeaEnemyFill = Shader.PropertyToID("_SeaEnemyFill");

        internal static readonly int GroundFriendlyOutline = Shader.PropertyToID("_GroundFriendlyOutline");
        internal static readonly int GroundFriendlyFill = Shader.PropertyToID("_GroundFriendlyFill");
        internal static readonly int GroundEnemyOutline = Shader.PropertyToID("_GroundEnemyOutline");
        internal static readonly int GroundEnemyFill = Shader.PropertyToID("_GroundEnemyFill");

        internal static readonly int UnitNeutralOutline = Shader.PropertyToID("_UnitNeutralOutline");
        internal static readonly int UnitNeutralFill = Shader.PropertyToID("_UnitNeutralFill");
        internal static readonly int UnitFillStrength = Shader.PropertyToID("_UnitFillStrength");

        internal static readonly int SkyFill = Shader.PropertyToID("_SkyFill");
        internal static readonly int SkyFillStrength = Shader.PropertyToID("_SkyFillStrength");

        internal static readonly int CoastColor = Shader.PropertyToID("_CoastColor");
        internal static readonly int CoastStrength = Shader.PropertyToID("_CoastStrength");
    }
}
