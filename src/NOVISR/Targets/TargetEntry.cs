using UnityEngine;
using NOVISR.Core;

namespace NOVISR.Targets
{
    /// <summary>One drawable submesh of a target renderer.</summary>
    internal struct SolidPart
    {
        internal Renderer Renderer;
        internal Mesh Mesh;      // null for skinned meshes (drawn through DrawRenderer)
        internal int Submesh;

        internal SolidPart(Renderer renderer, Mesh mesh, int submesh)
        {
            Renderer = renderer;
            Mesh = mesh;
            Submesh = submesh;
        }
    }

    /// <summary>
    /// One renderer that belongs to the VISR target set, with its solid submeshes
    /// resolved once. Category may change on refresh (captures, faction changes).
    /// </summary>
    internal sealed class TargetEntry
    {
        internal Renderer Renderer;
        internal VisrCategory Category;
        internal SolidPart[] Parts;

        /// <summary>
        /// True when the renderer belongs to a LODGroup. Such renderers are only
        /// drawn when the game's culling marked them visible; otherwise every LOD
        /// level would be drawn into the mask at once.
        /// </summary>
        internal bool InLodGroup;
    }
}
