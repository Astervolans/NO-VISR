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
        /// renderer is a shadow-only/hidden proxy, has no mesh, or every submesh
        /// was classified as non-solid (transparent, water, particle, ...).
        /// </summary>
        internal static SolidPart[] BuildParts(Renderer renderer, SolidClassifier classifier)
        {
            if (renderer == null || classifier == null)
                return null;

            if (renderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly || renderer.forceRenderingOff)
                return null;

            Material[] materials = renderer.sharedMaterials;
            if (materials == null || materials.Length == 0)
                return null;

            Mesh mesh = null;
            int count;

            if (renderer is MeshRenderer)
            {
                if (renderer.isPartOfStaticBatch)
                {
                    // Static-batched renderers reference a shared combined mesh; leave Mesh null
                    // so FrameBatcher uses CommandBuffer.DrawRenderer with local material slots.
                    count = materials.Length;
                }
                else
                {
                    MeshFilter filter = renderer.GetComponent<MeshFilter>();
                    if (filter == null || filter.sharedMesh == null)
                        return null;

                    mesh = filter.sharedMesh;
                    count = Math.Min(mesh.subMeshCount, materials.Length);
                }
            }
            else if (renderer is SkinnedMeshRenderer skinned)
            {
                if (skinned.sharedMesh == null)
                    return null;

                count = Math.Min(skinned.sharedMesh.subMeshCount, materials.Length);
            }
            else
            {
                return null;
            }

            if (count <= 0)
                return null;

            List<SolidPart> parts = null;
            for (int i = 0; i < count; i++)
            {
                if (!classifier.IsSolid(materials[i]))
                    continue;

                if (parts == null)
                    parts = new List<SolidPart>(count);

                parts.Add(new SolidPart(renderer, mesh, i));
            }

            return parts?.ToArray();
        }
    }
}
