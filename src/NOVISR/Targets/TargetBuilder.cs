using System;
using System.Collections.Generic;
using UnityEngine;

namespace NOVISR.Targets
{
    internal static class TargetBuilder
    {
        /// <summary>
        /// Resolves the solid submeshes of one renderer. Returns null when the
        /// renderer has no mesh or every submesh was classified as non-solid
        /// (transparent, water, particle, ...).
        /// </summary>
        internal static SolidPart[] BuildParts(Renderer renderer, SolidClassifier classifier)
        {
            if (renderer == null || classifier == null)
                return null;

            Mesh mesh = null;
            int submeshCount;

            if (renderer is MeshRenderer)
            {
                MeshFilter filter = renderer.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null)
                    return null;

                mesh = filter.sharedMesh;
                submeshCount = mesh.subMeshCount;
            }
            else if (renderer is SkinnedMeshRenderer skinned)
            {
                if (skinned.sharedMesh == null)
                    return null;

                submeshCount = skinned.sharedMesh.subMeshCount;
            }
            else
            {
                return null;
            }

            Material[] materials = renderer.sharedMaterials;
            if (materials == null || materials.Length == 0)
                return null;

            int count = Math.Min(submeshCount, materials.Length);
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
