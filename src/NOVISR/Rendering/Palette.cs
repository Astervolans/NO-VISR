using UnityEngine;
using NOVISR.Core;

namespace NOVISR.Rendering
{
    /// <summary>
    /// Resolved per-frame per-category outline and fill tables in linear space,
    /// supporting both Monochrome (unified style) and FullColor (faction/type) modes.
    /// </summary>
    internal sealed class Palette
    {
        internal readonly Vector4[] Outlines = new Vector4[(int)VisrCategory.Count];
        internal readonly Vector4[] Fills = new Vector4[(int)VisrCategory.Count];
        internal Color CoastOutline;
        internal float Width;

        internal void Refresh(VisrConfig config)
        {
            Width = Mathf.Clamp(config.OutlineWidth.Value, 0.5f, 6f);
            float intensity = Mathf.Max(0f, config.OutlineIntensity.Value);

            if (config.ColorMode.Value == VisrColorMode.Monochrome)
            {
                Color outline = ColorUtil.ToLinear(config.OutlineColor.Value) * intensity;
                outline.a = 1f;
                Vector4 outlineVec = outline;

                Color objectFill = ToFillTint(config.ObjectFillColor.Value) *
                                   Mathf.Clamp01(config.ObjectFillStrength.Value);
                objectFill.a = 1f;
                Vector4 objectFillVec = objectFill;

                Color skyFill = ToFillTint(config.SkyFillColor.Value) *
                                Mathf.Clamp01(config.SkyFillStrength.Value);
                skyFill.a = 1f;

                Outlines[(int)VisrCategory.None] = Vector4.zero;
                Fills[(int)VisrCategory.None] = skyFill;

                for (int i = (int)VisrCategory.Terrain; i < (int)VisrCategory.Water; i++)
                {
                    Outlines[i] = outlineVec;
                    Fills[i] = objectFillVec;
                }

                Outlines[(int)VisrCategory.Water] = Vector4.zero;
                Fills[(int)VisrCategory.Water] = Vector4.zero;
                CoastOutline = outline;
                return;
            }

            // FullColor mode: broad units (buildings, air, sea, ground) share Friendly / Enemy / Neutral colours.
            float terrainStrength = Mathf.Clamp01(config.TerrainFillStrength.Value);
            float unitStrength = Mathf.Clamp01(config.UnitFillStrength.Value);
            float skyStrength = Mathf.Clamp01(config.FullSkyFillStrength.Value);

            Outlines[(int)VisrCategory.None] = Vector4.zero;
            Fills[(int)VisrCategory.None] = ScaleFill(config.FullSkyFill.Value, skyStrength);

            SetEntry(VisrCategory.Terrain, config.TerrainOutline.Value, config.TerrainFill.Value, intensity, terrainStrength);
            SetEntry(VisrCategory.Static, config.StaticOutline.Value, config.StaticFill.Value, intensity, terrainStrength);

            SetEntry(VisrCategory.BuildingFriendly, config.FriendlyUnitOutline.Value, config.FriendlyUnitFill.Value, intensity, unitStrength);
            SetEntry(VisrCategory.BuildingEnemy, config.EnemyUnitOutline.Value, config.EnemyUnitFill.Value, intensity, unitStrength);
            SetEntry(VisrCategory.BuildingNeutral, config.NeutralUnitOutline.Value, config.NeutralUnitFill.Value, intensity, unitStrength);

            SetEntry(VisrCategory.UnitAirFriendly, config.FriendlyUnitOutline.Value, config.FriendlyUnitFill.Value, intensity, unitStrength);
            SetEntry(VisrCategory.UnitAirEnemy, config.EnemyUnitOutline.Value, config.EnemyUnitFill.Value, intensity, unitStrength);
            SetEntry(VisrCategory.UnitSeaFriendly, config.FriendlyUnitOutline.Value, config.FriendlyUnitFill.Value, intensity, unitStrength);
            SetEntry(VisrCategory.UnitSeaEnemy, config.EnemyUnitOutline.Value, config.EnemyUnitFill.Value, intensity, unitStrength);
            SetEntry(VisrCategory.UnitGroundFriendly, config.FriendlyUnitOutline.Value, config.FriendlyUnitFill.Value, intensity, unitStrength);
            SetEntry(VisrCategory.UnitGroundEnemy, config.EnemyUnitOutline.Value, config.EnemyUnitFill.Value, intensity, unitStrength);
            SetEntry(VisrCategory.UnitNeutral, config.NeutralUnitOutline.Value, config.NeutralUnitFill.Value, intensity, unitStrength);

            Outlines[(int)VisrCategory.Water] = Vector4.zero;
            Fills[(int)VisrCategory.Water] = Vector4.zero;

            Color coast = ColorUtil.ToLinear(config.CoastOutline.Value) * intensity;
            coast.a = 1f;
            CoastOutline = coast;
        }

        private void SetEntry(VisrCategory category, Color outlineSrgb, Color fillSrgb, float intensity, float fillStrength)
        {
            Color outline = ColorUtil.ToLinear(outlineSrgb) * intensity;
            outline.a = 1f;
            Outlines[(int)category] = outline;
            Fills[(int)category] = ScaleFill(fillSrgb, fillStrength);
        }

        private static Vector4 ScaleFill(Color fillSrgb, float strength)
        {
            Color fill = ToFillTint(fillSrgb) * strength;
            fill.a = 1f;
            return fill;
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
