namespace NOVISR.Core
{
    /// <summary>
    /// Mask channel values. These integers are packed into the single-channel
    /// R8 mask (value / 255) and MUST stay in sync with the constants in
    /// <c>unity/Assets/NOVISR/Composite.shader</c>.
    /// </summary>
    internal enum VisrCategory : byte
    {
        None = 0,
        Terrain = 1,
        Static = 2,

        BuildingFriendly = 3,
        BuildingEnemy = 4,
        BuildingNeutral = 5,

        AirFriendly = 6,
        AirEnemy = 7,

        SeaFriendly = 8,
        SeaEnemy = 9,

        GroundFriendly = 10,
        GroundEnemy = 11,

        /// <summary>Neutral air / sea / ground units share one channel.</summary>
        UnitNeutral = 12,

        /// <summary>Visible water surface. Used for the coastline only; never filled or outlined.</summary>
        Water = 13,

        Count = 14,
    }

    internal static class VisrCategoryExtensions
    {
        internal static bool IsBuilding(this VisrCategory category)
        {
            return category >= VisrCategory.BuildingFriendly && category <= VisrCategory.BuildingNeutral;
        }

        internal static bool IsAir(this VisrCategory category)
        {
            return category == VisrCategory.AirFriendly || category == VisrCategory.AirEnemy;
        }

        internal static bool IsSea(this VisrCategory category)
        {
            return category == VisrCategory.SeaFriendly || category == VisrCategory.SeaEnemy;
        }

        internal static bool IsGroundUnit(this VisrCategory category)
        {
            return category == VisrCategory.GroundFriendly || category == VisrCategory.GroundEnemy;
        }

        internal static bool IsUnit(this VisrCategory category)
        {
            return category.IsAir() || category.IsSea() || category.IsGroundUnit() ||
                   category == VisrCategory.UnitNeutral;
        }

        internal static bool IsLand(this VisrCategory category)
        {
            return category == VisrCategory.Terrain || category == VisrCategory.Static;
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
