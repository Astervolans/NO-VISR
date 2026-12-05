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

        private TargetRegistry _registry;
        private Vector3 _cameraPosition;
        private Vector3 _cameraForward;
        private Vector3 _cameraRight;
        private Vector3 _cameraUp;
        private Vector3 _originDelta;
        private float _cameraFar;
        private float _tanHalfFovV;
        private float _tanHalfFovH;
        private float _secHalfFovV;
        private float _secHalfFovH;
        private float _orthoHalfW;
        private float _orthoHalfH;
        private int _cullingMask;
        private Unit _cockpitUnit;
        private float _maxDistance;
        private float _maxDistanceSq;
        private float _minAngularSize;
        private bool _isOrtho;
        private float _lodScale;
        private int _maxLodLevel;
        private int _frameId;
        private int _visibleCount;
        private int _partCount;
        private int _unityRescuedCount;
        private int _unityRescuedFrustum;
        private int _unityRescuedLod;

        internal int VisibleCount => _visibleCount;
        internal int ActiveBatchCount => _activeBatches.Count;
        internal int SkinnedCount => _directDraws.Count;
        internal int DrawnPartCount => _partCount;
        internal int UnityRescuedCount => _unityRescuedCount;
        internal int UnityRescuedFrustum => _unityRescuedFrustum;
        internal int UnityRescuedLod => _unityRescuedLod;

        internal void Reset()
        {
            _batches.Clear();
            _depthBatches.Clear();
            _activeBatches.Clear();
            _activeDepthBatches.Clear();
            _directDraws.Clear();
            _visibleCount = 0;
            _partCount = 0;
            _unityRescuedCount = 0;
        }

        internal void Build(TargetRegistry registry, Camera camera, Unit cockpitUnit)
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
            _unityRescuedCount = 0;
            _unityRescuedFrustum = 0;
            _unityRescuedLod = 0;
            _frameId++;

            _registry = registry;
            Transform camTf = camera.transform;
            _cameraPosition = camTf.position;
            _cameraForward = camTf.forward;
            _cameraRight = camTf.right;
            _cameraUp = camTf.up;
            _cameraFar = camera.farClipPlane;

            try
            {
                _originDelta = Datum.originPosition - registry.ScanOrigin;
            }
            catch
            {
                _originDelta = Vector3.zero;
            }

            _cullingMask = camera.cullingMask;
            _cockpitUnit = cockpitUnit;
            _maxDistance = VisrTuning.MaxTargetDistance;
            _maxDistanceSq = _maxDistance * _maxDistance;
            _minAngularSize = VisrTuning.MinAngularSize;

            _isOrtho = camera.orthographic;
            if (_isOrtho)
            {
                _orthoHalfH = camera.orthographicSize * 1.08f + 2f;
                _orthoHalfW = _orthoHalfH * Mathf.Max(0.1f, camera.aspect);
            }
            else
            {
                float halfFovRad = camera.fieldOfView * 0.5f * Mathf.Deg2Rad;
                float tanV = Mathf.Tan(halfFovRad) * 1.08f;
                float tanH = tanV * Mathf.Max(0.1f, camera.aspect);
                _tanHalfFovV = tanV;
                _tanHalfFovH = tanH;
                _secHalfFovV = Mathf.Sqrt(1f + tanV * tanV);
                _secHalfFovH = Mathf.Sqrt(1f + tanH * tanH);
            }

            float viewSpan = _isOrtho
                ? 2f * Mathf.Max(0.001f, camera.orthographicSize)
                : 2f * Mathf.Max(0.001f, Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad));
            _lodScale = QualitySettings.lodBias / viewSpan;
            _maxLodLevel = Mathf.Max(0, QualitySettings.maximumLODLevel);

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

            // Unity's own per-renderer visibility is the ground truth for what the
            // game is actually drawing this frame. Our conservative sphere/LOD
            // tests may add targets, but they must never hide a renderer Unity
            // reports visible: a slightly different LOD pick or an underestimated
            // bounds sphere otherwise makes a rendered building/unit drop out of
            // the mask as soon as the camera rotates or crosses an LOD threshold.
            bool unityVisible = renderer.isVisible;
            bool rescued = false;

            Vector3 center;
            float radius;
            if (entry.HasStaticCenter)
            {
                center.x = entry.StaticCenter.x + _originDelta.x;
                center.y = entry.StaticCenter.y + _originDelta.y;
                center.z = entry.StaticCenter.z + _originDelta.z;
                radius = entry.BoundingRadius;
            }
            else if (!entry.UseLiveBounds)
            {
                center = entry.Transform.TransformPoint(entry.LocalCenter);
                radius = entry.BoundingRadius;
            }
            else
            {
                Bounds bounds = renderer.bounds;
                if (bounds.extents.sqrMagnitude > 0.0001f)
                {
                    center = bounds.center;
                    radius = bounds.extents.magnitude;
                }
                else
                {
                    center = entry.Transform.position;
                    radius = Mathf.Max(4f, entry.GroupRadius);
                }
            }

            float testRadius = Mathf.Max(2f, radius * 1.15f);
            float dx = center.x - _cameraPosition.x;
            float dy = center.y - _cameraPosition.y;
            float dz = center.z - _cameraPosition.z;
            float distanceSq = dx * dx + dy * dy + dz * dz;

            // Exact sphere-frustum half-space test with generous margin: independent of
            // projection matrix conventions and immune to bounds-center corner cases.
            float forwardDist = dx * _cameraForward.x + dy * _cameraForward.y + dz * _cameraForward.z;
            float forwardClamp = forwardDist > 0f ? forwardDist : 0f;
            float rightDist = dx * _cameraRight.x + dy * _cameraRight.y + dz * _cameraRight.z;
            float upDist = dx * _cameraUp.x + dy * _cameraUp.y + dz * _cameraUp.z;

            bool insideFrustum;
            if (forwardDist + testRadius < 0f || forwardDist - testRadius > _cameraFar)
            {
                insideFrustum = false;
            }
            else if (_isOrtho)
            {
                insideFrustum =
                    Mathf.Abs(rightDist) <= _orthoHalfW + testRadius &&
                    Mathf.Abs(upDist) <= _orthoHalfH + testRadius;
            }
            else
            {
                insideFrustum =
                    Mathf.Abs(rightDist) <= forwardClamp * _tanHalfFovH + testRadius * _secHalfFovH &&
                    Mathf.Abs(upDist) <= forwardClamp * _tanHalfFovV + testRadius * _secHalfFovV;
            }

            if (!insideFrustum)
            {
                if (!unityVisible)
                    return false;
                rescued = true;
                _unityRescuedFrustum++;
            }

            // Distance/angular culling stays authoritative even for Unity-visible
            // targets: it exists to cap mask cost, not to guess visibility.
            if (!entry.IsTerrainSurface)
            {
                float maxDist = _maxDistance + testRadius;
                if (distanceSq > maxDist * maxDist)
                    return false;

                if (entry.OwnerUnit == null &&
                    entry.Category == VisrCategory.Static &&
                    distanceSq > 1f && _minAngularSize > 0f)
                {
                    float effRadius = entry.GroupRadius > 0f ? Mathf.Max(radius, entry.GroupRadius) : radius;
                    float angular = effRadius / Mathf.Sqrt(distanceSq);
                    if (angular < _minAngularSize)
                        return false;
                }
            }

            // A renderer the game actually draws must not be hidden by our own LOD
            // approximation (native LODGroup may be cross-fading two levels or may
            // have hysteresis the approximation does not model).
            if (entry.Lod.Info != null && !IsLodActive(entry))
            {
                if (!unityVisible)
                    return false;
                rescued = true;
                _unityRescuedLod++;
            }

            if (rescued)
                _unityRescuedCount++;

            return true;
        }

        private bool IsLodActive(TargetEntry entry)
        {
            LodGroupInfo info = entry.Lod.Info;
            LODGroup group = info.Group;
            if (group == null || !group.enabled)
                return true;

            if (info.LastFrame != _frameId)
            {
                info.LastFrame = _frameId;
                EvaluateLodGroup(info, out info.CachedRawLod, out info.CachedFallbackLod);
            }

            bool keepBeyondLodCull =
                entry.OwnerUnit != null ||
                (entry.Category != VisrCategory.Terrain && entry.Category != VisrCategory.Static) ||
                entry.IsTerrainSurface ||
                entry.GroupRadius >= 12f;

            int activeLod = info.CachedRawLod >= 0
                ? info.CachedRawLod
                : (keepBeyondLodCull ? info.CachedFallbackLod : -1);

            if (activeLod < 0)
                return false;

            if (activeLod >= 32)
                return true;

            return (entry.Lod.LodMask & (1u << activeLod)) != 0u;
        }

        private void EvaluateLodGroup(LodGroupInfo info, out int resolvedLod, out int fallbackLod)
        {
            float[] heights = info.TransitionHeights;
            Renderer[][] lodRenderers = info.LodRenderers;
            int len = heights.Length;

            float relativeHeight;
            if (_isOrtho)
            {
                relativeHeight = info.BaseSize * _lodScale;
            }
            else
            {
                Vector3 center = info.Transform.TransformPoint(info.LocalReferencePoint);
                float dx = center.x - _cameraPosition.x;
                float dy = center.y - _cameraPosition.y;
                float dz = center.z - _cameraPosition.z;
                float distance = Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
                relativeHeight = (info.BaseSize * _lodScale) / Mathf.Max(0.01f, distance);
            }

            int start = Mathf.Min(_maxLodLevel, len - 1);
            int candidate = -1;
            for (int i = start; i < len; i++)
            {
                if (relativeHeight >= heights[i])
                {
                    candidate = i;
                    break;
                }
            }

            fallbackLod = -1;
            for (int i = len - 1; i >= 0; i--)
            {
                if (HasRegisteredRenderer(lodRenderers[i]))
                {
                    fallbackLod = i;
                    break;
                }
            }

            if (candidate < 0)
            {
                resolvedLod = -1;
                return;
            }

            for (int i = candidate; i < len; i++)
            {
                if (HasRegisteredRenderer(lodRenderers[i]))
                {
                    resolvedLod = i;
                    return;
                }
            }

            resolvedLod = fallbackLod;
        }

        private bool HasRegisteredRenderer(Renderer[] renderers)
        {
            if (renderers == null || renderers.Length == 0)
                return false;

            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null || !r.enabled || r.forceRenderingOff || !r.gameObject.activeInHierarchy)
                    continue;

                if ((_cullingMask & (1 << r.gameObject.layer)) == 0)
                    continue;

                if (_registry == null || _registry.IsRegisteredRenderer(r))
                    return true;
            }

            return false;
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
