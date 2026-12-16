using UnityEngine;
using NOVISR.Core;

namespace NOVISR.Targets
{
    /// <summary>One drawable submesh of a target renderer.</summary>
    internal struct SolidPart
    {
        internal Renderer Renderer;
        internal Mesh Mesh;      // null for skinned and static-batched meshes (drawn via DrawRenderer)
        internal int MeshId;
        internal int Submesh;
        internal int SubmeshCount;
        internal bool DoubleSided;
        internal bool HasMesh;
        internal object DirectBatchRef;
        internal int DirectBatchCategory = -1;
        internal object IndirectBatchRef;

        internal SolidPart(Renderer renderer, Mesh mesh, int meshId, int submesh, int submeshCount, bool doubleSided)
        {
            Renderer = renderer;
            Mesh = mesh;
            MeshId = meshId;
            Submesh = submesh;
            SubmeshCount = submeshCount;
            DoubleSided = doubleSided;
            HasMesh = mesh != null;
        }
    }

    /// <summary>
    /// Cached LODGroup layout and per-frame evaluation slot so FrameBatcher
    /// never calls LODGroup.GetLODs() (which allocates arrays) during rendering.
    /// </summary>
    internal sealed class LodGroupInfo
    {
        internal LODGroup Group;
        internal Transform Transform;
        internal Vector3 LocalReferencePoint;
        internal Vector3 StaticRefPoint;
        internal bool HasStaticRefPoint;
        internal float BaseSize;
        internal float[] TransitionHeights;
        internal Renderer[][] LodRenderers;
        internal uint RegisteredLodMask;

        internal int LastFrame = -1;
        internal int CachedSelectedLod;
    }

    /// <summary>Links a renderer to all LOD slots in its controlling LODGroup.</summary>
    internal struct LodBinding
    {
        internal LodGroupInfo Info;
        internal uint LodMask;
    }

    /// <summary>
    /// One renderer that belongs to the VISR target set, with its solid submeshes
    /// resolved once. Category may change on refresh (captures, faction changes).
    /// </summary>
    internal sealed class TargetEntry
    {
        internal Renderer Renderer;
        internal GameObject GameObject;
        internal Transform Transform;
        internal int LayerBit;
        internal VisrCategory Category;
        internal SolidPart[] Parts;

        /// <summary>
        /// Precomputed bounding sphere in local (or scan-origin world) space so
        /// FrameBatcher avoids per-frame Renderer.bounds native interop.
        /// </summary>
        internal Vector3 LocalCenter;
        internal float BoundingRadius;
        internal Vector3 StaticCenter;
        internal bool HasStaticCenter;
        internal bool UseLiveBounds;
        internal Matrix4x4 StaticMatrix;
        internal bool HasStaticMatrix;
        internal bool StaticMatrixValid = true;
        internal bool SharesMapOrigin;

        /// <summary>
        /// Effective bounding radius of the owning unit or static structure, used so
        /// small sub-parts (wings, pylons, wall panels) are not culled individually
        /// before the whole object. Zero falls back to the renderer's own bounds.
        /// </summary>
        internal float GroupRadius;

        /// <summary>
        /// Direct LODGroup membership resolved at target build time. Avoids frame-delayed
        /// Renderer.isVisible checks when a LODGroup is available.
        /// </summary>
        internal LodBinding Lod;

        /// <summary>
        /// True when the renderer sits under a LODGroup but none of the group's
        /// LOD slots reference it. Such a renderer is not managed by that group
        /// (Unity renders it independently); the flag exists so the diagnostics
        /// can distinguish "LOD membership lost" from "no LOD group at all".
        /// </summary>
        internal bool HasUnboundLodGroup;

        /// <summary>
        /// Owning Unit for dynamic/building units (aircraft, vehicles, ships,
        /// missiles, buildings). Null for static map scenery/terrain. Used to hide
        /// the camera's own aircraft in cockpit view and exempt units from prop culling.
        /// </summary>
        internal Unit OwnerUnit;

        /// <summary>
        /// True only for base terrain mesh chunks. Kept for classification/debug;
        /// visibility is decided by the camera frustum in FrameBatcher.
        /// </summary>
        internal bool IsTerrainSurface;

        /// <summary>
        /// Static map targets that passed every DrawRenderers eligibility check
        /// (all submeshes solid, uniform cull mode, supported URP pass tag, complete
        /// LOD group when present). Eligible entries may still be temporarily moved
        /// to the legacy lane if their category becomes unsupported.
        /// </summary>
        internal bool DrawRenderersEligible;

        /// <summary>
        /// True while this static entry is drawn by the DrawRenderers lane instead of
        /// FrameBatcher. Set only for entries in TargetRegistry.Statics.
        /// </summary>
        internal bool UseDrawRenderers;

        /// <summary>
        /// StaticDrawRenderers group index (category slot * 2 + doubleSided) for
        /// entries currently tagged for the DrawRenderers lane; -1 otherwise.
        /// </summary>
        internal int DrawRenderersGroup = -1;

        /// <summary>
        /// True when RuntimeVisible is periodically validated by TargetRegistry
        /// instead of checking GameObject.activeInHierarchy / Renderer flags on
        /// every frame. Used for static map geometry and stationary unit bodies.
        /// </summary>
        internal bool CachedRuntimeVisibility;
        internal bool RuntimeVisible = true;

        internal static bool EvaluateRuntimeVisible(TargetEntry entry)
        {
            if (entry == null)
                return false;

            GameObject go = entry.GameObject;
            if (go == null || !go.activeInHierarchy)
                return false;

            Renderer renderer = entry.Renderer;
            if (renderer == null || renderer.forceRenderingOff)
                return false;

            bool hasLod = entry.Lod.Info != null && entry.Lod.LodMask != 0u;
            if (!hasLod && !renderer.enabled)
                return false;

            return true;
        }

        internal static bool IsDegenerateMatrix(in Matrix4x4 m)
        {
            float c0 = m.m00 * m.m00 + m.m10 * m.m10 + m.m20 * m.m20;
            float c1 = m.m01 * m.m01 + m.m11 * m.m11 + m.m21 * m.m21;
            float c2 = m.m02 * m.m02 + m.m12 * m.m12 + m.m22 * m.m22;
            return (c0 + c1 + c2) <= 0.0000001f;
        }
    }
}
