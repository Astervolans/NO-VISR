namespace NOVISR.Core
{
    /// <summary>
    /// Mask channel values packed into the single-channel R8 mask (value / 255).
    /// MUST stay in sync with <c>unity/Assets/NOVISR/Composite.shader</c>.
    /// </summary>
    internal enum VisrCategory : byte
    {
        None = 0,
        Terrain = 1,
        Static = 2,

        BuildingFriendly = 3,
        BuildingEnemy = 4,
        BuildingNeutral = 5,

        UnitAirFriendly = 6,
        UnitAirEnemy = 7,
        UnitSeaFriendly = 8,
        UnitSeaEnemy = 9,
        UnitGroundFriendly = 10,
        UnitGroundEnemy = 11,
        UnitNeutral = 12,

        /// <summary>Visible water surface. Used for the coastline only; never filled or outlined.</summary>
        Water = 13,

        Count = 14,
    }

    internal static class VisrCategoryExtensions
    {
        internal static bool IsLand(this VisrCategory category)
        {
            return category == VisrCategory.Terrain || category == VisrCategory.Static;
        }

        internal static bool IsBuilding(this VisrCategory category)
        {
            return category >= VisrCategory.BuildingFriendly && category <= VisrCategory.BuildingNeutral;
        }

        internal static bool IsUnit(this VisrCategory category)
        {
            return category >= VisrCategory.UnitAirFriendly && category <= VisrCategory.UnitNeutral;
        }

        internal static bool IsSolid(this VisrCategory category)
        {
            return category != VisrCategory.None && category != VisrCategory.Water;
        }

        internal static float MaskValue(this VisrCategory category)
        {
            return (byte)category / 255f;
        }
    }
}
