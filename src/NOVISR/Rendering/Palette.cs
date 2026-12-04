using UnityEngine;
using NOVISR.Core;

namespace NOVISR.Rendering
{
    /// <summary>
    /// Colours, widths and intensities for each VISR channel in the active colour space.
    /// </summary>
    internal sealed class Palette
    {
        private static readonly int CategoryCount = (int)VisrCategory.Count;

        internal readonly Color[] Outline = new Color[CategoryCount];
        internal readonly Color[] Fill = new Color[CategoryCount];
        internal readonly float[] FillStrength = new float[CategoryCount];
        internal readonly float[] Width = new float[CategoryCount];
        internal readonly float[] Intensity = new float[CategoryCount];

        internal Color SkyFill;
        internal float SkyFillStrength;
        internal Color Coast;
        internal float CoastWidth;
        internal float CoastStrength;

        internal void Refresh(VisrConfig config)
        {
            Set(VisrCategory.Terrain,
                config.TerrainOutline.Value, config.TerrainWidth.Value, config.TerrainIntensity.Value,
                config.TerrainFill.Value, config.TerrainFillStrength.Value);

            Set(VisrCategory.Friendly,
                config.FriendlyOutline.Value, config.FriendlyWidth.Value, config.FriendlyIntensity.Value,
                config.FriendlyFill.Value, config.FriendlyFillStrength.Value);

            Set(VisrCategory.Enemy,
                config.EnemyOutline.Value, config.EnemyWidth.Value, config.EnemyIntensity.Value,
                config.EnemyFill.Value, config.EnemyFillStrength.Value);

            Set(VisrCategory.Neutral,
                config.NeutralOutline.Value, config.NeutralWidth.Value, config.NeutralIntensity.Value,
                config.NeutralFill.Value, config.NeutralFillStrength.Value);

            // Water is deliberately inert for fill: it only feeds the coastline detector.
            Outline[(int)VisrCategory.Water] = Color.black;
            Fill[(int)VisrCategory.Water] = Color.black;
            FillStrength[(int)VisrCategory.Water] = 0f;
            Width[(int)VisrCategory.Water] = Mathf.Clamp(config.CoastWidth.Value, 0.5f, 6f);
            Intensity[(int)VisrCategory.Water] = Mathf.Max(0f, config.CoastStrength.Value);

            SkyFill = ToFillTint(config.SkyFill.Value);
            SkyFillStrength = Mathf.Clamp01(config.SkyFillStrength.Value);
            Coast = ColorUtil.ToLinear(config.CoastOutline.Value);
            CoastWidth = Mathf.Clamp(config.CoastWidth.Value, 0.5f, 6f);
            CoastStrength = Mathf.Max(0f, config.CoastStrength.Value);
        }

        private void Set(
            VisrCategory category,
            Color outline,
            float width,
            float intensity,
            Color fill,
            float fillStrength)
        {
            int index = (int)category;
            Outline[index] = ColorUtil.ToLinear(outline);
            Width[index] = Mathf.Clamp(width, 0.5f, 6f);
            Intensity[index] = Mathf.Max(0f, intensity);
            Fill[index] = ToFillTint(fill);
            FillStrength[index] = Mathf.Clamp01(fillStrength);
        }

        private static Color ToFillTint(Color srgb)
        {
            Color linear = ColorUtil.ToLinear(srgb);
            if (QualitySettings.activeColorSpace != ColorSpace.Linear)
                return linear;

            float maxSrgb = Mathf.Max(srgb.r, Mathf.Max(srgb.g, srgb.b));
            float maxLinear = Mathf.Max(linear.r, Mathf.Max(linear.g, linear.b));
            if (maxLinear <= 1e-4f || maxSrgb <= 1e-4f)
                return linear;

            // Preserve linear hue while preventing gamma compression from crushing dark
            // additive fill colours to near-zero before FillStrength is applied.
            float scale = maxSrgb / maxLinear;
            return new Color(linear.r * scale, linear.g * scale, linear.b * scale, srgb.a);
        }
    }
}
