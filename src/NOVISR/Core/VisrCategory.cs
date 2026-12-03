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
        Friendly = 2,
        Enemy = 3,
        Neutral = 4,

        /// <summary>Visible water surface. Used for the coastline only; never filled or outlined.</summary>
        Water = 5,

        Count = 6,
    }

    internal static class VisrCategoryExtensions
    {
        internal static bool IsLand(this VisrCategory category)
        {
            return category == VisrCategory.Terrain;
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
