using UnityEngine;
using NOVISR.Core;

namespace NOVISR.Rendering
{
    /// <summary>
    /// Resolved per-frame colours. Simple mode is applied here so the shader only
    /// ever sees one final colour per channel.
    /// </summary>
    internal sealed class Palette
    {
        private static readonly int CategoryCount = (int)VisrCategory.Count;

        internal readonly Color[] Outline = new Color[CategoryCount];
        internal readonly Color[] Fill = new Color[CategoryCount];
        internal readonly float[] FillStrength = new float[CategoryCount];

        internal Color SkyFill;
        internal float SkyFillStrength;
        internal Color Coast;
        internal float CoastStrength;

        internal void Refresh(VisrConfig config)
        {
            Color friendlyOutline = ColorUtil.ToLinear(config.SimpleFriendlyOutline.Value);
            Color friendlyFill = ColorUtil.ToLinear(config.SimpleFriendlyFill.Value);
            Color enemyOutline = ColorUtil.ToLinear(config.SimpleEnemyOutline.Value);
            Color enemyFill = ColorUtil.ToLinear(config.SimpleEnemyFill.Value);

            bool simple = config.SimpleMode.Value;
            float buildingStrength = config.BuildingFillStrength.Value;
            float unitStrength = config.UnitFillStrength.Value;

            Set(VisrCategory.Terrain,
                config.TerrainOutline.Value, config.TerrainFill.Value,
                config.TerrainFillStrength.Value);

            Set(VisrCategory.Static,
                config.StaticOutline.Value, config.StaticFill.Value,
                config.StaticFillStrength.Value);

            Set(VisrCategory.BuildingFriendly,
                simple ? friendlyOutline : config.BuildingFriendlyOutline.Value,
                simple ? friendlyFill : config.BuildingFriendlyFill.Value,
                buildingStrength);
            Set(VisrCategory.BuildingEnemy,
                simple ? enemyOutline : config.BuildingEnemyOutline.Value,
                simple ? enemyFill : config.BuildingEnemyFill.Value,
                buildingStrength);
            Set(VisrCategory.BuildingNeutral,
                config.BuildingNeutralOutline.Value, config.BuildingNeutralFill.Value,
                buildingStrength);

            Set(VisrCategory.AirFriendly,
                simple ? friendlyOutline : config.AirFriendlyOutline.Value,
                simple ? friendlyFill : config.AirFriendlyFill.Value,
                unitStrength);
            Set(VisrCategory.AirEnemy,
                simple ? enemyOutline : config.AirEnemyOutline.Value,
                simple ? enemyFill : config.AirEnemyFill.Value,
                unitStrength);

            Set(VisrCategory.SeaFriendly,
                simple ? friendlyOutline : config.SeaFriendlyOutline.Value,
                simple ? friendlyFill : config.SeaFriendlyFill.Value,
                unitStrength);
            Set(VisrCategory.SeaEnemy,
                simple ? enemyOutline : config.SeaEnemyOutline.Value,
                simple ? enemyFill : config.SeaEnemyFill.Value,
                unitStrength);

            Set(VisrCategory.GroundFriendly,
                simple ? friendlyOutline : config.GroundFriendlyOutline.Value,
                simple ? friendlyFill : config.GroundFriendlyFill.Value,
                unitStrength);
            Set(VisrCategory.GroundEnemy,
                simple ? enemyOutline : config.GroundEnemyOutline.Value,
                simple ? enemyFill : config.GroundEnemyFill.Value,
                unitStrength);

            Set(VisrCategory.UnitNeutral,
                config.NeutralUnitOutline.Value, config.NeutralUnitFill.Value,
                unitStrength);

            // Water is deliberately inert: it only feeds the coastline detector.
            Outline[(int)VisrCategory.Water] = Color.black;
            Fill[(int)VisrCategory.Water] = Color.black;
            FillStrength[(int)VisrCategory.Water] = 0f;

            SkyFill = ColorUtil.ToLinear(config.SkyFill.Value);
            SkyFillStrength = config.SkyFillStrength.Value;
            Coast = ColorUtil.ToLinear(config.CoastOutline.Value);
            CoastStrength = config.CoastStrength.Value;
        }

        private void Set(VisrCategory category, Color outline, Color fill, float strength)
        {
            int index = (int)category;
            Outline[index] = ColorUtil.ToLinear(outline);
            Fill[index] = ColorUtil.ToLinear(fill);
            FillStrength[index] = Mathf.Clamp01(strength);
        }
    }
}
