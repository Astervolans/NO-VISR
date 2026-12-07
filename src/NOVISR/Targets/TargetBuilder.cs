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
            return BuildPartsCore(renderer, classifier, ownAircraft: false, forceScreenSolid: false);
        }

        internal static SolidPart[] BuildOwnAircraftParts(Renderer renderer, SolidClassifier classifier, bool forceScreenSolid = false)
        {
            if (SolidClassifier.IsOwnAircraftGlassRenderer(renderer))
                return null;

            return BuildPartsCore(renderer, classifier, ownAircraft: true, forceScreenSolid: forceScreenSolid);
        }

        private static SolidPart[] BuildPartsCore(Renderer renderer, SolidClassifier classifier, bool ownAircraft, bool forceScreenSolid)
        {
            if (renderer == null || classifier == null)
                return null;

            if (renderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly || renderer.forceRenderingOff)
                return null;

            Material[] materials = renderer.sharedMaterials;
            if (materials == null || materials.Length == 0)
                return null;

            Mesh mesh = null;
            int meshId = 0;
            int submeshCount = 0;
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
                    meshId = mesh.GetInstanceID();
                    submeshCount = mesh.subMeshCount;
                    count = Math.Min(submeshCount, materials.Length);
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

            Vector3 scale = renderer.transform.lossyScale;
            bool invertedWinding = (scale.x * scale.y * scale.z) < 0f;

            List<SolidPart> parts = null;
            for (int i = 0; i < count; i++)
            {
                Material material = materials[i];
                bool solid;
                if (forceScreenSolid)
                    solid = material != null && !SolidClassifier.IsOwnAircraftGlassMaterial(material);
                else
                    solid = ownAircraft ? classifier.IsOwnAircraftSolid(material) : classifier.IsSolid(material);
                if (!solid)
                    continue;

                if (parts == null)
                    parts = new List<SolidPart>(count);

                bool doubleSided = invertedWinding || classifier.IsDoubleSided(material);
                parts.Add(new SolidPart(renderer, mesh, meshId, i, submeshCount, doubleSided));
            }

            return parts?.ToArray();
        }
    }
}
