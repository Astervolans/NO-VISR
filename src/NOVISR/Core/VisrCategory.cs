namespace NOVISR.Core
{
    /// <summary>
    /// Mask channel values. These integers are packed into the single-channel
    /// R8 mask (value / 255) and MUST stay in sync with the constants in
    /// <c>unity/Assets/NOVISR/Composite.shader</c>.
    ///
    /// The minimal build draws every solid category with the same style, but it
    /// still needs distinct mask values: an outline is a mask boundary, so two
    /// objects can only be separated without a depth test when their categories
    /// differ.
    /// </summary>
    internal enum VisrCategory : byte
    {
        None = 0,
        Terrain = 1,
        Static = 2,

        BuildingFriendly = 3,
        BuildingEnemy = 4,
        BuildingNeutral = 5,

        /// <summary>
        /// Mobile units. Air / sea / ground share one channel per faction; the
        /// minimal build uses one outline style, so splitting by medium would
        /// only add batches without changing the look.
        /// </summary>
        UnitFriendly = 6,
        UnitEnemy = 7,
        UnitNeutral = 8,

        /// <summary>Visible water surface. Used for the coastline only; never filled or outlined.</summary>
        Water = 9,

        Count = 10,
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
            return category >= VisrCategory.UnitFriendly && category <= VisrCategory.UnitNeutral;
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
