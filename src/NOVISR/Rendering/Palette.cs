using UnityEngine;
using NOVISR.Core;

namespace NOVISR.Rendering
{
    /// <summary>
    /// Resolved per-frame style for the minimal VISR overlay: one outline style
    /// shared by terrain edges, coastlines and unit silhouettes, plus exactly
    /// two fills (solid objects and sky).
    /// </summary>
    internal sealed class Palette
    {
        internal Color Outline;
        internal float Width;
        internal float Intensity;

        internal Color ObjectFill;
        internal float ObjectFillStrength;

        internal Color SkyFill;
        internal float SkyFillStrength;

        internal void Refresh(VisrConfig config)
        {
            Outline = ColorUtil.ToLinear(config.OutlineColor.Value);
            Width = Mathf.Clamp(config.OutlineWidth.Value, 0.5f, 6f);
            Intensity = Mathf.Max(0f, config.OutlineIntensity.Value);

            ObjectFill = ToFillTint(config.ObjectFillColor.Value);
            ObjectFillStrength = Mathf.Clamp01(config.ObjectFillStrength.Value);

            SkyFill = ToFillTint(config.SkyFillColor.Value);
            SkyFillStrength = Mathf.Clamp01(config.SkyFillStrength.Value);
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
