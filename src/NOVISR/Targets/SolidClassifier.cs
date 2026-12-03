using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace NOVISR.Targets
{
    /// <summary>
    /// Decides whether a material is a solid, depth-writing surface that may take
    /// part in the VISR mask and the depth prepass.
    ///
    /// The result is cached per Material: tag lookups and keyword checks are done
    /// once per material, never per frame.
    /// </summary>
    internal sealed class SolidClassifier
    {
        private static readonly string[] TransparentShaderMarkers =
        {
            "transparent", "glass", "smoke", "cloud", "particle", "sprite",
            "decal", "flare", "glow", "beam", "laser", "tracer", "hologram",
            "water", "ocean", "skybox", "fog", "volume", "halo", "lightcard",
            "lightdecal", "lightcone", "lightcone",
        };

        private readonly Dictionary<Material, bool> _cache = new Dictionary<Material, bool>(512);

        internal bool IsSolid(Material material)
        {
            if (material == null)
                return false;

            if (_cache.TryGetValue(material, out bool cached))
                return cached;

            bool solid = Compute(material);
            if (_cache.Count > 8192)
                _cache.Clear();
            _cache[material] = solid;
            return solid;
        }

        internal void Clear()
        {
            _cache.Clear();
        }

        private static bool Compute(Material material)
        {
            try
            {
                if (material.shader == null)
                    return false;

                // Keep the mask set identical to the depth prepass queue range:
                // Background (< Geometry) is excluded so sky domes never become
                // mask targets; Transparent and later is excluded as non-solid.
                int queue = material.renderQueue;
                if (queue < (int)RenderQueue.Geometry || queue >= (int)RenderQueue.Transparent)
                    return false;

                string renderType = material.GetTag("RenderType", false, string.Empty);
                if (Contains(renderType, "transparent") || Contains(renderType, "overlay"))
                    return false;

                string shaderName = material.shader.name ?? string.Empty;
                string lowerShader = shaderName.ToLowerInvariant();
                for (int i = 0; i < TransparentShaderMarkers.Length; i++)
                {
                    if (lowerShader.Contains(TransparentShaderMarkers[i]))
                        return false;
                }

                if (material.HasProperty("_Surface") && material.GetFloat("_Surface") > 0.5f)
                    return false;

                if (material.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT") ||
                    material.IsKeywordEnabled("_ALPHABLEND_ON") ||
                    material.IsKeywordEnabled("_ALPHAPREMULTIPLY_ON"))
                    return false;

                if (material.HasProperty("_ZWrite") && material.GetFloat("_ZWrite") < 0.5f)
                    return false;

                if (material.HasProperty("_DstBlend") && material.GetFloat("_DstBlend") > 0.5f)
                    return false;

                if (material.HasProperty("_SrcBlend"))
                {
                    float src = material.GetFloat("_SrcBlend");
                    // 0 = Zero, 1 = One, 5 = SrcAlpha. Anything else implies custom blending.
                    if (src != 0f && src != 1f && src != 5f)
                        return false;
                }

                return true;
            }
            catch (Exception)
            {
                // A broken material must never break the frame.
                return false;
            }
        }

        private static bool Contains(string value, string needle)
        {
            return !string.IsNullOrEmpty(value) &&
                   value.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
