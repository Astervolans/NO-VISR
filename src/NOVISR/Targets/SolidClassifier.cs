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
            "lightdecal", "lightcone", "fade", "additive", "multiply",
            "alphablend", "vfx", "fx/", "afterburner", "exhaust", "propblur",
            "windshield", "refract", "distort", "shockwave", "grassblocker",
            "invisible", "trail", "ribbon", "billboard", "heathaze",
            "heatshimmer", "heatdistort", "shimmer", "haze", "plume", "flame",
        };

        private static readonly string[] TransparentMaterialMarkers =
        {
            "grassblocker", "lightblocker", "lightcard", "lightcone",
            "lightdecal", "invisible", "shadowonly", "windshield",
            "canopyglass", "cockpitglass", "heathaze", "heatshimmer",
            "heatdistort", "afterburner", "exhaust", "plume", "flame",
        };

        private static readonly string[] OwnAircraftGlassMarkers =
        {
            "glass", "windshield", "windscreen", "visor", "hologram",
        };

        private static readonly string[] OwnAircraftFrameAllowMarkers =
        {
            "frame", "strut", "brace", "hinge", "trim", "rail", "seal",
        };

        private static readonly string[] TransparentKeywords =
        {
            "_SURFACE_TYPE_TRANSPARENT",
            "_ALPHABLEND_ON",
            "_ALPHAPREMULTIPLY_ON",
            "_ALPHAMODULATE_ON",
            "_FADING_ON",
            "_SOFTPARTICLES_ON",
            "SOFTPARTICLES_ON",
        };

        private readonly Dictionary<Material, bool> _cache = new Dictionary<Material, bool>(512);
        private readonly Dictionary<Material, bool> _ownSolidCache = new Dictionary<Material, bool>(128);
        private readonly Dictionary<Material, bool> _doubleSidedCache = new Dictionary<Material, bool>(512);

        internal bool IsSolid(Material material)
        {
            if (material == null)
                return false;

            if (_cache.TryGetValue(material, out bool cached))
                return cached;

            bool solid = Compute(material, allowPreGeometryQueue: false);
            if (_cache.Count > 8192)
                _cache.Clear();
            _cache[material] = solid;
            return solid;
        }

        internal bool IsDoubleSided(Material material)
        {
            if (material == null)
                return false;

            if (_doubleSidedCache.TryGetValue(material, out bool cached))
                return cached;

            bool doubleSided = ComputeDoubleSided(material);
            if (_doubleSidedCache.Count > 8192)
                _doubleSidedCache.Clear();
            _doubleSidedCache[material] = doubleSided;
            return doubleSided;
        }

        internal bool IsOwnAircraftSolid(Material material)
        {
            if (material == null)
                return false;

            if (_ownSolidCache.TryGetValue(material, out bool cached))
                return cached;

            // Cockpit interiors often use render queues slightly below Geometry (e.g. 1957)
            // so they draw before external/world geometry; accept pre-Geometry opaque queues
            // for our own aircraft while still excluding glass and transparent shaders.
            bool solid = Compute(material, allowPreGeometryQueue: true) && !IsOwnAircraftGlassMaterial(material);
            if (_ownSolidCache.Count > 2048)
                _ownSolidCache.Clear();
            _ownSolidCache[material] = solid;
            return solid;
        }

        internal static bool IsOwnAircraftGlassMaterial(Material material)
        {
            if (material == null)
                return false;

            try
            {
                if (IsGlassString(material.name))
                    return true;

                string shaderName = material.shader != null ? material.shader.name : string.Empty;
                return IsGlassString(shaderName);
            }
            catch (Exception)
            {
                return true;
            }
        }

        internal static bool IsOwnAircraftGlassRenderer(Renderer renderer)
        {
            if (renderer == null)
                return true;

            return IsGlassString(renderer.gameObject.name);
        }

        private static bool IsGlassString(string value)
        {
            if (!ContainsAnyMarker(value, OwnAircraftGlassMarkers))
                return false;

            return !ContainsAnyMarker(value, OwnAircraftFrameAllowMarkers);
        }

        internal void Clear()
        {
            _cache.Clear();
            _ownSolidCache.Clear();
            _doubleSidedCache.Clear();
        }

        private static bool ComputeDoubleSided(Material material)
        {
            try
            {
                if (material.HasProperty("_Cull") && material.GetFloat("_Cull") < 0.5f)
                    return true;
                if (material.HasProperty("_DoubleSidedEnable") && material.GetFloat("_DoubleSidedEnable") > 0.5f)
                    return true;
                if (material.IsKeywordEnabled("_DOUBLESIDED_ON"))
                    return true;
                return false;
            }
            catch
            {
                return false;
            }
        }

        private static bool Compute(Material material, bool allowPreGeometryQueue)
        {
            try
            {
                if (material.shader == null)
                    return false;

                // Keep the world mask set identical to the depth prepass queue range:
                // Background (< Geometry) is excluded so sky domes never become mask targets;
                // Transparent and later is excluded as non-solid. Own-aircraft interiors may
                // use pre-Geometry opaque queues (e.g. 1957).
                int queue = material.renderQueue;
                int minQueue = allowPreGeometryQueue ? 0 : (int)RenderQueue.Geometry;
                if (queue < minQueue || queue >= (int)RenderQueue.Transparent)
                    return false;

                string renderType = material.GetTag("RenderType", false, string.Empty);
                if (Contains(renderType, "transparent") ||
                    Contains(renderType, "overlay") ||
                    (allowPreGeometryQueue && Contains(renderType, "background")))
                    return false;

                string shaderName = material.shader.name ?? string.Empty;
                if (ContainsAnyMarker(shaderName, TransparentShaderMarkers))
                    return false;

                if (ContainsAnyMarker(material.name, TransparentMaterialMarkers))
                    return false;

                if (material.HasProperty("_Surface") && material.GetFloat("_Surface") > 0.5f)
                    return false;

                if (material.HasProperty("_Mode") && material.GetFloat("_Mode") > 1.5f)
                    return false;

                for (int i = 0; i < TransparentKeywords.Length; i++)
                {
                    if (material.IsKeywordEnabled(TransparentKeywords[i]))
                        return false;
                }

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

        private static bool ContainsAnyMarker(string value, string[] markers)
        {
            if (string.IsNullOrEmpty(value))
                return false;

            for (int i = 0; i < markers.Length; i++)
            {
                if (value.IndexOf(markers[i], StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }

            return false;
        }
    }
}
