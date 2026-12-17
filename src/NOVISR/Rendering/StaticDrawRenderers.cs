using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using NOVISR.Core;

namespace NOVISR.Rendering
{
    /// <summary>
    /// Draws registered static map targets through Render Graph renderer lists
    /// (<see cref="RenderGraph.CreateRendererList(in RendererListParams)"/> +
    /// <see cref="CommandBuffer.DrawRendererList(RendererList)"/>).
    ///
    /// Renderers are tagged with one bit in the reserved top 10 bits of
    /// <see cref="Renderer.renderingLayerMask"/>: five static categories x two cull
    /// modes. Each renderer list filters on exactly one bit and therefore draws
    /// one category with its own mask value.
    /// The reserved bits are only set on registry-approved, all-solid renderers and
    /// are cleared again when the map is unloaded or the plugin is disposed.
    /// </summary>
    internal static class StaticDrawRenderers
    {
        internal const int CategorySlotCount = 5;
        internal const int GroupCount = CategorySlotCount * 2;

        // Top 10 bits of the 32-bit rendering layer mask: bits 22..31.
        internal const uint ReservedMask = 0xFFC00000u;
        private const int FirstGroupBit = 22;

        private static readonly ShaderTagId LightModeTag = new ShaderTagId("LightMode");

        // Forward passes URP itself draws for a camera; used to verify that the
        // original material has a pass that DrawRenderers can select.
        private static readonly ShaderTagId[] ForwardPassTags =
        {
            new ShaderTagId("UniversalForward"),
            new ShaderTagId("UniversalForwardOnly"),
            new ShaderTagId("SRPDefaultUnlit"),
            new ShaderTagId("UniversalGBuffer"),
            new ShaderTagId("LightweightForward"),
        };

        // Keep our own pass tag in the list as well so the override material is
        // selectable regardless of whether the engine matches the tag against the
        // original material or the override material.
        private static readonly ShaderTagId OverridePassTag = new ShaderTagId("NOVISRDepth");
        private static readonly ShaderTagId[] DrawingPassTags = BuildDrawingPassTags();

        private static ShaderTagId[] BuildDrawingPassTags()
        {
            ShaderTagId[] tags = new ShaderTagId[ForwardPassTags.Length + 1];
            Array.Copy(ForwardPassTags, tags, ForwardPassTags.Length);
            tags[ForwardPassTags.Length] = OverridePassTag;
            return tags;
        }

        internal static bool TryGetCategorySlot(VisrCategory category, out int slot)
        {
            switch (category)
            {
                case VisrCategory.Terrain:
                    slot = 0;
                    return true;
                case VisrCategory.Static:
                    slot = 1;
                    return true;
                case VisrCategory.BuildingFriendly:
                    slot = 2;
                    return true;
                case VisrCategory.BuildingEnemy:
                    slot = 3;
                    return true;
                case VisrCategory.BuildingNeutral:
                    slot = 4;
                    return true;
                default:
                    slot = -1;
                    return false;
            }
        }

        internal static VisrCategory CategoryForSlot(int slot)
        {
            switch (slot)
            {
                case 0:
                    return VisrCategory.Terrain;
                case 1:
                    return VisrCategory.Static;
                case 2:
                    return VisrCategory.BuildingFriendly;
                case 3:
                    return VisrCategory.BuildingEnemy;
                case 4:
                    return VisrCategory.BuildingNeutral;
                default:
                    return VisrCategory.None;
            }
        }

        internal static int GroupIndex(VisrCategory category, bool doubleSided)
        {
            int slot;
            if (!TryGetCategorySlot(category, out slot))
                return -1;
            return slot * 2 + (doubleSided ? 1 : 0);
        }

        internal static uint GroupBit(int groupIndex)
        {
            return 1u << (FirstGroupBit + groupIndex);
        }

        internal static uint GroupBit(VisrCategory category, bool doubleSided)
        {
            int group = GroupIndex(category, doubleSided);
            return group >= 0 ? GroupBit(group) : 0u;
        }

        internal static bool MaterialUsesForwardPass(Material material, Dictionary<Shader, bool> cache)
        {
            if (material == null)
                return false;

            Shader shader = material.shader;
            if (shader == null)
                return false;

            if (cache != null && cache.TryGetValue(shader, out bool cached))
                return cached;

            bool supported = ComputeShaderUsesForwardPass(shader);
            if (cache != null)
            {
                if (cache.Count > 512)
                    cache.Clear();
                cache[shader] = supported;
            }

            return supported;
        }

        private static bool ComputeShaderUsesForwardPass(Shader shader)
        {
            try
            {
                int passCount = shader.passCount;
                for (int pass = 0; pass < passCount; pass++)
                {
                    ShaderTagId tag = shader.FindPassTagValue(pass, LightModeTag);
                    if (string.IsNullOrEmpty(tag.name))
                        continue;

                    for (int i = 0; i < ForwardPassTags.Length; i++)
                    {
                        if (string.Equals(tag.name, ForwardPassTags[i].name, StringComparison.Ordinal))
                            return true;
                    }
                }
            }
            catch (Exception)
            {
                // If the shader cannot be inspected, keep the renderer on the
                // conservative legacy path instead of risking a missing mask.
                return false;
            }

            return false;
        }

        internal struct RendererListGroup
        {
            internal int Group;
            internal RendererListHandle Handle;
        }

        /// <summary>
        /// Render Graph replacement for the legacy DrawRenderers call: builds one
        /// renderer list per active category/cull group and registers every list with
        /// the owning pass so Render Graph creates it before execution.
        /// </summary>
        internal static RendererListGroup[] CreateRendererLists(
            RenderGraph renderGraph,
            IBaseRenderGraphBuilder builder,
            CullingResults cullResults,
            Camera camera,
            uint activeGroupMask,
            Material[] cullBackMaterials,
            Material[] cullOffMaterials)
        {
            if (activeGroupMask == 0u || camera == null || cullBackMaterials == null)
                return Array.Empty<RendererListGroup>();

            List<RendererListGroup> groups = null;

            SortingSettings sorting = new SortingSettings(camera)
            {
                criteria = SortingCriteria.CommonOpaque,
            };

            FilteringSettings filteringBase = new FilteringSettings(
                new RenderQueueRange((int)RenderQueue.Geometry, (int)RenderQueue.Transparent - 1),
                camera.cullingMask,
                uint.MaxValue,
                0);

            for (int group = 0; group < GroupCount; group++)
            {
                uint groupBit = 1u << group;
                if ((activeGroupMask & groupBit) == 0u)
                    continue;

                int slot = group >> 1;
                bool doubleSided = (group & 1) != 0;
                VisrCategory category = CategoryForSlot(slot);
                Material[] set = doubleSided && cullOffMaterials != null ? cullOffMaterials : cullBackMaterials;
                Material material = set[(int)category];
                if (material == null)
                    continue;

                DrawingSettings drawing = new DrawingSettings(DrawingPassTags[0], sorting)
                {
                    overrideMaterial = material,
                    overrideMaterialPassIndex = 0,
                    enableDynamicBatching = false,
                    enableInstancing = true,
                };
                for (int i = 1; i < DrawingPassTags.Length; i++)
                    drawing.SetShaderPassName(i, DrawingPassTags[i]);

                FilteringSettings filtering = filteringBase;
                filtering.renderingLayerMask = GroupBit(group);

                RendererListParams desc = new RendererListParams(cullResults, drawing, filtering);
                RendererListHandle handle = renderGraph.CreateRendererList(in desc);
                builder.UseRendererList(in handle);

                if (groups == null)
                    groups = new List<RendererListGroup>(GroupCount);
                groups.Add(new RendererListGroup
                {
                    Group = group,
                    Handle = handle,
                });
            }

            return groups != null ? groups.ToArray() : Array.Empty<RendererListGroup>();
        }

        internal static void DrawRendererLists(CommandBuffer cmd, RendererListGroup[] groups)
        {
            if (cmd == null || groups == null)
                return;

            for (int i = 0; i < groups.Length; i++)
                cmd.DrawRendererList(groups[i].Handle);
        }
    }
}
