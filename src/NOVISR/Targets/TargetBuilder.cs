using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace NOVISR.Targets
{
    internal static class TargetBuilder
    {
        /// <summary>
        /// Resolves the solid submeshes of one renderer. Returns null when the
        /// renderer is shadow-only, has no drawable geometry, or every submesh
        /// was classified as non-solid (transparent, water, particle, ...).
        /// </summary>
        internal static int[] GetSolidSubmeshes(Renderer renderer, SolidClassifier classifier, List<Material> materials, out Mesh mesh)
        {
            mesh = null;
            if (renderer == null || classifier == null)
                return null;

            // forceRenderingOff can change without a registry rebuild. FrameBatcher
            // checks it when selecting visible renderers and LODs for both passes.
            if (renderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly)
                return null;

            renderer.GetSharedMaterials(materials);
            if (materials.Count == 0)
                return null;

            int count;

            if (renderer is MeshRenderer)
            {
                if (renderer.isPartOfStaticBatch)
                {
                    // Static-batched renderers reference a shared combined mesh; leave Mesh null
                    // so FrameBatcher uses CommandBuffer.DrawRenderer with local material slots.
                    count = materials.Count;
                }
                else
                {
                    MeshFilter filter = renderer.GetComponent<MeshFilter>();
                    if (filter == null || filter.sharedMesh == null)
                        return null;

                    mesh = filter.sharedMesh;
                    count = Math.Min(mesh.subMeshCount, materials.Count);
                }
            }
            else if (renderer is SkinnedMeshRenderer skinned)
            {
                if (skinned.sharedMesh == null)
                    return null;

                count = Math.Min(skinned.sharedMesh.subMeshCount, materials.Count);
            }
            else
            {
                return null;
            }

            if (count <= 0)
                return null;

            List<int> submeshes = null;
            for (int i = 0; i < count; i++)
            {
                if (!classifier.IsSolid(materials[i]))
                    continue;

                if (submeshes == null)
                    submeshes = new List<int>(count);

                submeshes.Add(i);
            }

            return submeshes?.ToArray();
        }
    }
}
