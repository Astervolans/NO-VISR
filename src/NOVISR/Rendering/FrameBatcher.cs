using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using NOVISR.Core;
using NOVISR.Targets;

namespace NOVISR.Rendering
{
    /// <summary>
    /// Turns the visible subset of the target registry into instanced draw batches.
    ///
    /// Invariants:
    ///  - Visibility is Unity's own: a target is drawn only when Renderer.isVisible
    ///    is true (plus enabled/active/layer/cockpit checks). The mod adds no
    ///    frustum, distance, angular-size or LOD heuristics.
    ///  - Geometry is grouped by (mesh, submesh, category). Skinned meshes use
    ///    DrawRenderer because they cannot be instanced.
    ///  - Matrices are copied into persistent lists only; no per-frame allocation
    ///    once the buffers have grown.
    /// </summary>
    internal sealed class FrameBatcher
    {
        private const int InstanceLimit = 1023;

        private readonly struct BatchKey : IEquatable<BatchKey>
        {
            private readonly int _meshId;
            private readonly int _submesh;
            private readonly int _category;

            internal BatchKey(int meshId, int submesh, int category)
            {
                _meshId = meshId;
                _submesh = submesh;
                _category = category;
            }

            public bool Equals(BatchKey other)
            {
                return _meshId == other._meshId && _submesh == other._submesh && _category == other._category;
            }

            public override bool Equals(object obj)
            {
                return obj is BatchKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = _meshId;
                    hash = (hash * 397) ^ _submesh;
                    hash = (hash * 397) ^ _category;
                    return hash;
                }
            }
        }

        private sealed class Batch
        {
            internal Mesh Mesh;
            internal int Submesh;
            internal VisrCategory Category;
            internal readonly List<Matrix4x4> Matrices = new List<Matrix4x4>(64);
            internal Matrix4x4[] Buffer;
            internal bool Active;
        }

        private struct DirectDraw
        {
            internal Renderer Renderer;
            internal int Submesh;
            internal VisrCategory Category;
        }

        private readonly Dictionary<BatchKey, Batch> _batches = new Dictionary<BatchKey, Batch>(1024);
        private readonly Dictionary<BatchKey, Batch> _depthBatches = new Dictionary<BatchKey, Batch>(1024);
        private readonly List<Batch> _activeBatches = new List<Batch>(512);
        private readonly List<Batch> _activeDepthBatches = new List<Batch>(512);
        private readonly List<DirectDraw> _directDraws = new List<DirectDraw>(256);
        private readonly Matrix4x4[] _instanceChunk = new Matrix4x4[InstanceLimit];

        private int _cullingMask;
        private Unit _cockpitUnit;
        private bool _ignoreUnityVisibility;
        private int _visibleCount;
        private int _partCount;

        internal int VisibleCount => _visibleCount;
        internal int ActiveBatchCount => _activeBatches.Count;
        internal int SkinnedCount => _directDraws.Count;
        internal int DrawnPartCount => _partCount;

        internal void Reset()
        {
            _batches.Clear();
            _depthBatches.Clear();
            _activeBatches.Clear();
            _activeDepthBatches.Clear();
            _directDraws.Clear();
            _visibleCount = 0;
            _partCount = 0;
        }

        internal void Build(TargetRegistry registry, Camera camera, Unit cockpitUnit, bool ignoreUnityVisibility)
        {
            for (int i = 0; i < _activeBatches.Count; i++)
            {
                Batch b = _activeBatches[i];
                b.Matrices.Clear();
                b.Active = false;
            }

            for (int i = 0; i < _activeDepthBatches.Count; i++)
            {
                Batch db = _activeDepthBatches[i];
                db.Matrices.Clear();
                db.Active = false;
            }

            _activeBatches.Clear();
            _activeDepthBatches.Clear();
            _directDraws.Clear();
            _visibleCount = 0;
            _partCount = 0;

            _cullingMask = camera.cullingMask;
            _cockpitUnit = cockpitUnit;
            _ignoreUnityVisibility = ignoreUnityVisibility;

            AddEntries(registry.Statics);
            AddEntries(registry.Units);
        }

        private void AddEntries(IReadOnlyList<TargetEntry> entries)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                TargetEntry entry = entries[i];
                if (entry == null || !IsVisible(entry))
                    continue;

                _visibleCount++;
                Matrix4x4 matrix = entry.Transform.localToWorldMatrix;

                for (int p = 0; p < entry.Parts.Length; p++)
                {
                    SolidPart part = entry.Parts[p];
                    if (part.Renderer == null)
                        continue;

                    AddPart(part, entry.Category, matrix);
                }
            }
        }

        private bool IsVisible(TargetEntry entry)
        {
            Renderer renderer = entry.Renderer;
            if (renderer == null || !renderer.enabled || renderer.forceRenderingOff)
                return false;

            if (_cockpitUnit != null && entry.OwnerUnit == _cockpitUnit)
                return false;

            if (!renderer.gameObject.activeInHierarchy)
                return false;

            if ((_cullingMask & entry.LayerBit) == 0)
                return false;

            // Diagnostic MaskAll: ignore Unity's visibility, but still respect
            // enabled/active/layer and the cockpit-self exclusion.
            if (_ignoreUnityVisibility)
                return true;

            // Visibility is Unity's decision. Renderer.isVisible reflects the
            // camera culling result (including the active LOD level), is updated
            // before this pass, and is "any camera" rather than just the base
            // camera. The mod deliberately does not add its own frustum, distance,
            // angular-size or LOD heuristics here: those produced false negatives
            // (notably for distant or LOD-transitioning buildings/units). The
            // registry/classifier still decides what geometry can enter the mask.
            return renderer.isVisible;
        }

        private void AddPart(SolidPart part, VisrCategory category, Matrix4x4 matrix)
        {
            _partCount++;

            if (part.Mesh == null)
            {
                _directDraws.Add(new DirectDraw
                {
                    Renderer = part.Renderer,
                    Submesh = part.Submesh,
                    Category = category,
                });
                return;
            }

            int meshId = part.Mesh.GetInstanceID();
            AddToBatch(_batches, _activeBatches, new BatchKey(meshId, part.Submesh, (int)category),
                part.Mesh, part.Submesh, category, matrix);
            AddToBatch(_depthBatches, _activeDepthBatches, new BatchKey(meshId, part.Submesh, 0),
                part.Mesh, part.Submesh, VisrCategory.None, matrix);
        }

        private static void AddToBatch(
            Dictionary<BatchKey, Batch> table,
            List<Batch> activeList,
            BatchKey key,
            Mesh mesh,
            int submesh,
            VisrCategory category,
            Matrix4x4 matrix)
        {
            if (!table.TryGetValue(key, out Batch batch))
            {
                batch = new Batch
                {
                    Mesh = mesh,
                    Submesh = submesh,
                    Category = category,
                };
                table.Add(key, batch);
            }

            batch.Matrices.Add(matrix);

            if (!batch.Active)
            {
                batch.Active = true;
                activeList.Add(batch);
            }
        }

        internal void DrawDepth(CommandBuffer cmd, Material depthMaterial)
        {
            if (depthMaterial == null)
                return;

            DrawBatches(cmd, _activeDepthBatches, depthMaterial, null);
        }

        internal void Draw(CommandBuffer cmd, Material[] maskMaterials)
        {
            if (maskMaterials == null)
                return;

            DrawBatches(cmd, _activeBatches, null, maskMaterials);
        }

        private void DrawBatches(CommandBuffer cmd, List<Batch> batches, Material overrideMaterial, Material[] maskMaterials)
        {
            for (int i = 0; i < batches.Count; i++)
            {
                Batch batch = batches[i];
                if (batch.Mesh == null)
                    continue;

                Material material = overrideMaterial ?? maskMaterials[(int)batch.Category];
                if (material == null)
                    continue;

                int count = batch.Matrices.Count;
                if (count <= 0)
                    continue;

                if (count == 1)
                {
                    cmd.DrawMesh(batch.Mesh, batch.Matrices[0], material, batch.Submesh, 0);
                    continue;
                }

                if (batch.Buffer == null || batch.Buffer.Length < count)
                    batch.Buffer = new Matrix4x4[Mathf.NextPowerOfTwo(count)];

                batch.Matrices.CopyTo(batch.Buffer, 0);
                EmitInstanced(cmd, batch.Mesh, batch.Submesh, material, batch.Buffer, count);
            }

            for (int i = 0; i < _directDraws.Count; i++)
            {
                DirectDraw draw = _directDraws[i];
                if (draw.Renderer == null)
                    continue;

                Material material = overrideMaterial ?? maskMaterials[(int)draw.Category];
                if (material == null)
                    continue;

                cmd.DrawRenderer(draw.Renderer, material, draw.Submesh, 0);
            }
        }

        private void EmitInstanced(CommandBuffer cmd, Mesh mesh, int submesh, Material material, Matrix4x4[] buffer, int count)
        {
            if (count <= InstanceLimit)
            {
                cmd.DrawMeshInstanced(mesh, submesh, material, 0, buffer, count);
                return;
            }

            int offset = 0;
            while (offset < count)
            {
                int chunk = Mathf.Min(InstanceLimit, count - offset);
                Array.Copy(buffer, offset, _instanceChunk, 0, chunk);
                cmd.DrawMeshInstanced(mesh, submesh, material, 0, _instanceChunk, chunk);
                offset += chunk;
            }
        }
    }
}
