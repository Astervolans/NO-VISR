using System;
using System.Collections.Generic;
using System.Text;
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
    ///  - Coverage does not depend on Unity's per-camera LOD bookkeeping. Every
    ///    LODGroup draws exactly one level (the most detailed registered level,
    ///    normally LOD0) whenever the group is inside the camera frustum.
    ///    Renderer.enabled / Renderer.isVisible are per-camera state that changes
    ///    with distance, view angle, shadow passes and reflection probes; using
    ///    them here makes the mask come and go.
    ///  - Non-LOD targets are drawn when enabled, active and inside the camera
    ///    frustum. Renderer.isVisible is not used.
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

        // Per-frame LOD analysis. _registeredLods / _enabledLods / _lodLevelUnion
        // are working sets; _preferredLods is what the visibility test reads.
        private readonly Dictionary<LodGroupInfo, int> _registeredLods = new Dictionary<LodGroupInfo, int>(256);
        private readonly Dictionary<LodGroupInfo, int> _enabledLods = new Dictionary<LodGroupInfo, int>(256);
        private readonly Dictionary<LodGroupInfo, int> _preferredLods = new Dictionary<LodGroupInfo, int>(256);
        private readonly Dictionary<LodGroupInfo, uint> _lodLevelUnion = new Dictionary<LodGroupInfo, uint>(256);
        private readonly Plane[] _frustumPlanes = new Plane[6];
        private readonly string[] _lodPartialExamples = new string[3];

        private int _cullingMask;
        private Unit _cockpitUnit;
        private bool _ignoreUnityVisibility;
        private int _visibleCount;
        private int _partCount;
        private int _entryCount;

        private int _skipDisabled;
        private int _skipInactive;
        private int _skipLayer;
        private int _skipCockpit;
        private int _skipLodOtherLevel;
        private int _skipFrustum;
        private int _lodGroupCount;
        private int _lodFallbackGroups;
        private int _lodPartialGroups;
        private int _lodPartialExampleCount;
        private int _unboundLodEntries;
        private int _drawnLodEntries;
        private readonly int[] _visibleByCategory = new int[(int)VisrCategory.Count];

        // Debug-only: why unit entries were not drawn (kept to a few examples).
        private bool _debugEntries;
        private Vector3 _cameraPosition;
        private string _skipReason = string.Empty;
        private readonly string[] _unitSkipExamples = new string[3];
        private readonly float[] _unitSkipDistances = new float[3];
        private int _unitSkipExampleCount;

        internal int VisibleCount => _visibleCount;
        internal int ActiveBatchCount => _activeBatches.Count;
        internal int SkinnedCount => _directDraws.Count;
        internal int DrawnPartCount => _partCount;
        internal int EntryCount => _entryCount;
        internal int SkippedDisabled => _skipDisabled;
        internal int SkippedInactive => _skipInactive;
        internal int SkippedLayer => _skipLayer;
        internal int SkippedCockpit => _skipCockpit;
        internal int SkippedOtherLod => _skipLodOtherLevel;
        internal int SkippedFrustum => _skipFrustum;
        internal int LodGroupCount => _lodGroupCount;
        internal int LodFallbackGroups => _lodFallbackGroups;
        internal int LodPartialGroups => _lodPartialGroups;
        internal int UnboundLodEntries => _unboundLodEntries;
        internal int DrawnLodEntries => _drawnLodEntries;
        internal int UnitSkipExampleCount => _unitSkipExampleCount;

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

        internal void Build(TargetRegistry registry, Camera camera, Unit cockpitUnit, bool ignoreUnityVisibility, bool debugEntries = false)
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
            _entryCount = 0;

            _skipDisabled = 0;
            _skipInactive = 0;
            _skipLayer = 0;
            _skipCockpit = 0;
            _skipLodOtherLevel = 0;
            _skipFrustum = 0;
            _lodGroupCount = 0;
            _lodFallbackGroups = 0;
            _lodPartialGroups = 0;
            _lodPartialExampleCount = 0;
            _unboundLodEntries = 0;
            _drawnLodEntries = 0;
            Array.Clear(_visibleByCategory, 0, _visibleByCategory.Length);

            _cullingMask = camera.cullingMask;
            _cockpitUnit = cockpitUnit;
            _ignoreUnityVisibility = ignoreUnityVisibility;
            _debugEntries = debugEntries;
            _cameraPosition = camera.transform.position;
            _unitSkipExampleCount = 0;
            _skipReason = string.Empty;

            GeometryUtility.CalculateFrustumPlanes(camera, _frustumPlanes);

            _registeredLods.Clear();
            _enabledLods.Clear();
            _preferredLods.Clear();
            _lodLevelUnion.Clear();
            AccumulateLods(registry.Statics);
            AccumulateLods(registry.Units);
            ResolvePreferredLods();

            AddEntries(registry.Statics);
            AddEntries(registry.Units);
        }

        /// <summary>
        /// Collects, per LODGroup, the union of registered levels plus the most
        /// detailed level that is currently enabled. A group whose enabled level
        /// was rejected by material classification still has a registered level
        /// to fall back to.
        /// </summary>
        private void AccumulateLods(IReadOnlyList<TargetEntry> entries)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                TargetEntry entry = entries[i];
                if (entry == null)
                    continue;

                if (entry.HasUnboundLodGroup)
                    _unboundLodEntries++;

                if (entry.Lod.Info == null || entry.Lod.LodMask == 0u)
                    continue;

                int level = LowestSetBit(entry.Lod.LodMask);
                if (level < 0)
                    continue;

                LodGroupInfo info = entry.Lod.Info;

                if (!_registeredLods.TryGetValue(info, out int registered) || level < registered)
                    _registeredLods[info] = level;

                _lodLevelUnion.TryGetValue(info, out uint union);
                _lodLevelUnion[info] = union | entry.Lod.LodMask;

                Renderer renderer = entry.Renderer;
                if (renderer != null && renderer.enabled && renderer.gameObject.activeInHierarchy)
                {
                    if (!_enabledLods.TryGetValue(info, out int enabledLevel) || level < enabledLevel)
                        _enabledLods[info] = level;
                }
            }
        }

        private void ResolvePreferredLods()
        {
            _lodGroupCount = _registeredLods.Count;

            foreach (KeyValuePair<LodGroupInfo, uint> pair in _lodLevelUnion)
            {
                LodGroupInfo info = pair.Key;
                int registeredLevels = CountBits(pair.Value);
                int totalLevels = CountLevels(info.LodRenderers);
                if (registeredLevels >= totalLevels)
                    continue;

                _lodPartialGroups++;
                if (_lodPartialExampleCount < _lodPartialExamples.Length)
                {
                    string name = info.Group != null ? info.Group.name : "<lod>";
                    _lodPartialExamples[_lodPartialExampleCount++] =
                        name + " " + registeredLevels + "/" + totalLevels;
                }
            }

            foreach (KeyValuePair<LodGroupInfo, int> pair in _registeredLods)
            {
                if (_enabledLods.TryGetValue(pair.Key, out int enabledLevel))
                {
                    _preferredLods[pair.Key] = enabledLevel;
                }
                else
                {
                    // No enabled registered level: the level the game is drawing
                    // either has no solid submeshes or is not registered. Draw the
                    // most detailed registered level instead of dropping the object.
                    _preferredLods[pair.Key] = pair.Value;
                    _lodFallbackGroups++;
                }
            }
        }

        private static int CountLevels(Renderer[][] levels)
        {
            if (levels == null)
                return 0;

            int count = 0;
            for (int i = 0; i < levels.Length; i++)
            {
                if (levels[i] != null && levels[i].Length > 0)
                    count++;
            }

            return count;
        }

        private static int CountBits(uint value)
        {
            int count = 0;
            while (value != 0u)
            {
                value &= value - 1u;
                count++;
            }

            return count;
        }

        private static int LowestSetBit(uint mask)
        {
            for (int i = 0; i < 32; i++)
            {
                if ((mask & (1u << i)) != 0u)
                    return i;
            }

            return -1;
        }

        private void AddEntries(IReadOnlyList<TargetEntry> entries)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                TargetEntry entry = entries[i];
                if (entry == null)
                    continue;

                _entryCount++;
                if (!IsVisible(entry))
                {
                    if (_debugEntries && entry.Category.IsUnit() && entry.OwnerUnit != null &&
                        IsInterestingUnitSkip(_skipReason))
                    {
                        RecordUnitSkip(entry);
                    }

                    continue;
                }

                _visibleCount++;
                if ((uint)entry.Category < (uint)_visibleByCategory.Length)
                    _visibleByCategory[(int)entry.Category]++;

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
            if (renderer == null || renderer.forceRenderingOff)
                return Skip("force");

            if (_cockpitUnit != null && entry.OwnerUnit == _cockpitUnit)
            {
                _skipCockpit++;
                return Skip("cockpit");
            }

            if ((_cullingMask & entry.LayerBit) == 0)
            {
                _skipLayer++;
                return Skip("layer");
            }

            if (!renderer.gameObject.activeInHierarchy)
            {
                _skipInactive++;
                return Skip("inactive");
            }

            if (entry.Lod.Info != null && entry.Lod.LodMask != 0u)
            {
                // Faction-owned units/buildings draw every registered LOD level.
                // Their LOD meshes share one silhouette, so the union is still a
                // single object; this removes any dependence on which level Unity
                // selects (or which level's materials survived classification).
                if (entry.OwnerUnit != null)
                {
                    if (_ignoreUnityVisibility)
                        return true;

                    if (!FrustumTest(entry))
                    {
                        _skipFrustum++;
                        return Skip("frustum");
                    }

                    _drawnLodEntries++;
                    return true;
                }

                if (!_preferredLods.TryGetValue(entry.Lod.Info, out int preferredLod))
                    return Skip("lod-nogroup");

                if ((entry.Lod.LodMask & (1u << preferredLod)) == 0u)
                {
                    _skipLodOtherLevel++;
                    return Skip("lod-otherlevel");
                }

                // Never ask Renderer.enabled here: Unity selects LOD levels with an
                // internal per-camera visibility flag and may disable this renderer
                // while another level is on screen. Draw the chosen level whenever
                // the group is inside the frustum.
                if (_ignoreUnityVisibility)
                    return true;

                if (!renderer.enabled && !HasVisibleLevel(entry.Lod.Info))
                {
                    // The whole group is culled by Unity at this distance; drawing
                    // it would add mask for geometry the game does not render.
                    _skipDisabled++;
                    return Skip("lod-culled");
                }

                if (!FrustumTest(entry))
                {
                    _skipFrustum++;
                    return Skip("frustum");
                }

                _drawnLodEntries++;
                return true;
            }

            if (!renderer.enabled)
            {
                _skipDisabled++;
                return Skip("disabled");
            }

            if (_ignoreUnityVisibility)
                return true;

            if (!FrustumTest(entry))
            {
                _skipFrustum++;
                return Skip("frustum");
            }

            return true;
        }

        private bool Skip(string reason)
        {
            _skipReason = reason;
            return false;
        }

        private void RecordUnitSkip(TargetEntry entry)
        {
            if (entry.Transform == null)
                return;

            float distance = (entry.Transform.position - _cameraPosition).magnitude;
            if (distance > 4000f)
                return;

            int insert = _unitSkipExampleCount;
            for (int i = 0; i < _unitSkipExampleCount; i++)
            {
                if (distance < _unitSkipDistances[i])
                {
                    insert = i;
                    break;
                }
            }

            if (insert >= _unitSkipExamples.Length)
                return;

            int last = Math.Min(_unitSkipExampleCount, _unitSkipExamples.Length - 1);
            for (int i = last; i > insert; i--)
            {
                _unitSkipExamples[i] = _unitSkipExamples[i - 1];
                _unitSkipDistances[i] = _unitSkipDistances[i - 1];
            }

            _unitSkipExamples[insert] = DescribeUnitSkip(entry, distance);
            _unitSkipDistances[insert] = distance;
            if (_unitSkipExampleCount < _unitSkipExamples.Length)
                _unitSkipExampleCount++;
        }

        private string DescribeUnitSkip(TargetEntry entry, float distance)
        {
            Renderer renderer = entry.Renderer;
            int level = entry.Lod.Info != null ? LowestSetBit(entry.Lod.LodMask) : -1;
            int preferred = -1;
            if (entry.Lod.Info != null)
                _preferredLods.TryGetValue(entry.Lod.Info, out preferred);

            return string.Format(
                "{0}/{1} d={2:F0}m lod={3}->{4} en={5} vis={6} {7}",
                entry.OwnerUnit != null ? entry.OwnerUnit.name : "?",
                renderer != null ? renderer.name : "?",
                distance,
                level,
                preferred,
                renderer != null && renderer.enabled ? 1 : 0,
                renderer != null && renderer.isVisible ? 1 : 0,
                _skipReason);
        }

        private static bool IsInterestingUnitSkip(string reason)
        {
            return reason != "frustum" &&
                   reason != "lod-otherlevel" &&
                   reason != "cockpit";
        }

        private static bool HasVisibleLevel(LodGroupInfo info)
        {
            Renderer[][] levels = info.LodRenderers;
            if (levels == null)
                return false;

            for (int i = 0; i < levels.Length; i++)
            {
                Renderer[] renderers = levels[i];
                if (renderers == null)
                    continue;

                for (int r = 0; r < renderers.Length; r++)
                {
                    Renderer renderer = renderers[r];
                    if (renderer != null && renderer.isVisible)
                        return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Frustum test that does not depend on Unity's per-camera visibility flags.
        /// Mesh renderers use the cheap precomputed sphere; skinned and
        /// static-batched renderers fall back to Renderer.bounds.
        /// </summary>
        private bool FrustumTest(TargetEntry entry)
        {
            if (entry.Transform != null && entry.BoundingRadius > 0.0001f)
            {
                Vector3 center = entry.Transform.TransformPoint(entry.LocalCenter);
                float radius = entry.BoundingRadius;
                for (int i = 0; i < _frustumPlanes.Length; i++)
                {
                    if (_frustumPlanes[i].GetDistanceToPoint(center) < -radius)
                        return false;
                }

                return true;
            }

            Renderer renderer = entry.Renderer;
            if (renderer == null)
                return false;

            Bounds bounds = renderer.bounds;
            if (bounds.extents.sqrMagnitude <= 0.0001f)
                return true;

            return GeometryUtility.TestPlanesAABB(_frustumPlanes, bounds);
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

        // ------------------------------------------------------------------
        // Diagnostics
        // ------------------------------------------------------------------

        internal string FormatCategoryCounts()
        {
            StringBuilder builder = new StringBuilder();
            for (int i = 0; i < _visibleByCategory.Length; i++)
            {
                if (_visibleByCategory[i] <= 0)
                    continue;

                if (builder.Length > 0)
                    builder.Append(", ");

                builder.Append((VisrCategory)i).Append('=').Append(_visibleByCategory[i]);
            }

            return builder.Length > 0 ? builder.ToString() : "none";
        }

        internal string FormatPartialLodExamples()
        {
            if (_lodPartialExampleCount == 0)
                return "none";

            StringBuilder builder = new StringBuilder();
            for (int i = 0; i < _lodPartialExampleCount; i++)
            {
                if (builder.Length > 0)
                    builder.Append(" | ");
                builder.Append(_lodPartialExamples[i]);
            }

            return builder.ToString();
        }

        internal string FormatUnitSkipExamples()
        {
            if (_unitSkipExampleCount == 0)
                return "none";

            StringBuilder builder = new StringBuilder();
            for (int i = 0; i < _unitSkipExampleCount; i++)
            {
                if (builder.Length > 0)
                    builder.Append(" | ");
                builder.Append(_unitSkipExamples[i]);
            }

            return builder.ToString();
        }
    }
}
