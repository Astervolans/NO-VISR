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
    ///  - Visibility is decided here, once per frame, with the camera frustum,
    ///    max distance and minimum angular size.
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

        private struct SkinnedDraw
        {
            internal Renderer Renderer;
            internal int Submesh;
            internal VisrCategory Category;
        }

        private readonly Dictionary<BatchKey, Batch> _batches = new Dictionary<BatchKey, Batch>(1024);
        private readonly List<Batch> _activeBatches = new List<Batch>(512);
        private readonly List<SkinnedDraw> _skinned = new List<SkinnedDraw>(128);
        private readonly Plane[] _planes = new Plane[6];
        private readonly Matrix4x4[] _instanceChunk = new Matrix4x4[InstanceLimit];

        private Vector3 _cameraPosition;
        private int _cullingMask;
        private float _maxDistanceSq;
        private float _minAngularSize;
        private int _visibleCount;
        private int _partCount;

        internal int VisibleCount => _visibleCount;
        internal int ActiveBatchCount => _activeBatches.Count;
        internal int SkinnedCount => _skinned.Count;
        internal int DrawnPartCount => _partCount;

        internal void Reset()
        {
            _batches.Clear();
            _activeBatches.Clear();
            _skinned.Clear();
            _visibleCount = 0;
            _partCount = 0;
        }

        internal void Build(TargetRegistry registry, Camera camera, VisrConfig config)
        {
            for (int i = 0; i < _activeBatches.Count; i++)
                _activeBatches[i].Active = false;

            foreach (Batch batch in _batches.Values)
            {
                batch.Matrices.Clear();
                batch.Active = false;
            }

            _activeBatches.Clear();
            _skinned.Clear();
            _visibleCount = 0;
            _partCount = 0;

            GeometryUtility.CalculateFrustumPlanes(camera, _planes);
            _cameraPosition = camera.transform.position;
            _cullingMask = camera.cullingMask;
            float maxDistance = Mathf.Max(1f, config.MaxDistance.Value);
            _maxDistanceSq = maxDistance * maxDistance;
            _minAngularSize = Mathf.Max(0f, config.MinAngularSize.Value);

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
                Matrix4x4 matrix = entry.Renderer.transform.localToWorldMatrix;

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
            if (renderer == null || !renderer.enabled)
                return false;

            if (!renderer.gameObject.activeInHierarchy)
                return false;

            // LODGroup children: Unity culls the inactive levels, so isVisible is
            // the cheapest way to avoid drawing every LOD into the mask.
            if (entry.InLodGroup && !renderer.isVisible)
                return false;

            // Match the depth prepass, which is restricted to camera.cullingMask.
            // Without this, cockpit-only or HUD-layer parts would be masked even
            // though the camera never rendered them.
            if ((_cullingMask & (1 << renderer.gameObject.layer)) == 0)
                return false;

            Bounds bounds = renderer.bounds;
            if (!GeometryUtility.TestPlanesAABB(_planes, bounds))
                return false;

            float distanceSq = (bounds.center - _cameraPosition).sqrMagnitude;
            if (entry.Category != VisrCategory.Terrain)
            {
                if (distanceSq > _maxDistanceSq)
                    return false;

                if (distanceSq > 1f && _minAngularSize > 0f)
                {
                    float angular = bounds.extents.magnitude / Mathf.Sqrt(distanceSq);
                    if (angular < _minAngularSize)
                        return false;
                }
            }

            return true;
        }

        private void AddPart(SolidPart part, VisrCategory category, Matrix4x4 matrix)
        {
            _partCount++;

            if (part.Mesh == null)
            {
                _skinned.Add(new SkinnedDraw
                {
                    Renderer = part.Renderer,
                    Submesh = part.Submesh,
                    Category = category,
                });
                return;
            }

            var key = new BatchKey(part.Mesh.GetInstanceID(), part.Submesh, (int)category);
            if (!_batches.TryGetValue(key, out Batch batch))
            {
                batch = new Batch
                {
                    Mesh = part.Mesh,
                    Submesh = part.Submesh,
                    Category = category,
                };
                _batches.Add(key, batch);
            }

            batch.Matrices.Add(matrix);

            if (!batch.Active)
            {
                batch.Active = true;
                _activeBatches.Add(batch);
            }
        }

        internal void Draw(CommandBuffer cmd, Material[] maskMaterials)
        {
            if (maskMaterials == null)
                return;

            for (int i = 0; i < _activeBatches.Count; i++)
            {
                Batch batch = _activeBatches[i];
                if (batch.Mesh == null)
                    continue;

                Material material = maskMaterials[(int)batch.Category];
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

                if (count <= InstanceLimit)
                {
                    cmd.DrawMeshInstanced(batch.Mesh, batch.Submesh, material, 0, batch.Buffer, count);
                    continue;
                }

                int offset = 0;
                while (offset < count)
                {
                    int chunk = Mathf.Min(InstanceLimit, count - offset);
                    Array.Copy(batch.Buffer, offset, _instanceChunk, 0, chunk);
                    cmd.DrawMeshInstanced(batch.Mesh, batch.Submesh, material, 0, _instanceChunk, chunk);
                    offset += chunk;
                }
            }

            for (int i = 0; i < _skinned.Count; i++)
            {
                SkinnedDraw draw = _skinned[i];
                if (draw.Renderer == null)
                    continue;

                Material material = maskMaterials[(int)draw.Category];
                if (material == null)
                    continue;

                cmd.DrawRenderer(draw.Renderer, material, draw.Submesh, 0);
            }
        }
    }
}
