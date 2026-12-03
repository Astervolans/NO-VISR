using UnityEngine;

namespace NOVISR.Core
{
    internal static class ColorUtil
    {
        /// <summary>
        /// Config entries are authored as sRGB colours (the values a colour picker
        /// shows). The VISR composite writes into a linear HDR target, so colours
        /// must be converted before they are handed to the shader.
        /// </summary>
        internal static Color ToLinear(Color color)
        {
            if (QualitySettings.activeColorSpace != ColorSpace.Linear)
                return color;

            return new Color(
                Mathf.GammaToLinearSpace(color.r),
                Mathf.GammaToLinearSpace(color.g),
                Mathf.GammaToLinearSpace(color.b),
                color.a);
        }

        internal static Vector4 ToLinearVector(Color color)
        {
            Color linear = ToLinear(color);
            return new Vector4(linear.r, linear.g, linear.b, linear.a);
        }
    }
}
