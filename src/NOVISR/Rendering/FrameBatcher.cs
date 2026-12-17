using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;
using NOVISR.Core;
using NOVISR.Targets;
using VisrUnitGroup = NOVISR.Targets.UnitGroup;

namespace NOVISR.Rendering
{
    /// <summary>
    /// Turns the visible subset of the target registry into instanced draw batches.
    ///
    /// Visibility & performance pipeline:
    ///  1. Pure managed C# frustum, distance and screen-pixel checks run BEFORE any
    ///     UnityEngine.Object / Transform native interop.
    ///  2. Unit groups are frustum/distance/sub-pixel tested once at the group root;
    ///     culled units never touch their child entries.
    ///  3. Terrain and stationary map buildings/scenery reuse scan-time anchor coords
    ///     shifted by the per-frame floating-origin delta.
    ///  4. Terrain draws first, followed by Near / Mid / Far buckets so hardware Early-Z
    ///     rejects distant geometry behind closer buildings and hills.
    /// </summary>
    internal sealed class FrameBatcher
    {
        private const int InstanceLimit = 1023;
        private const float StaticLodCullSafetyFactor = 0.85f;
        private const float NearDistSq = 1500f * 1500f;
        private const float MidDistSq = 10000f * 10000f;
        private const float CockpitExtraScanInterval = 2.0f;
        private const float CockpitGlobalScanInterval = 10.0f;
        private const float StaticGridCellSize = 1024f;

        private static readonly FieldInfo AircraftCanopiesField =
            typeof(Aircraft).GetField("canopies", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo CanopyGlassRenderersField =
            typeof(Canopy).GetField("glassRenderers", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo AircraftCockpitRenderersField =
            typeof(Aircraft).GetField("cockpitRenderers", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo AircraftExteriorRenderersField =
            typeof(Aircraft).GetField("exteriorRenderers", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo AircraftCockpitPartField =
            typeof(Aircraft).GetField("cockpit", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo AircraftPilotsField =
            typeof(Aircraft).GetField("pilots", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo CockpitAircraftField =
            typeof(Cockpit).GetField("aircraft", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        private static readonly FieldInfo CockpitTacScreenRenderField =
            typeof(Cockpit).GetField("tacScreenRender", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);

        private readonly struct BatchKey : IEquatable<BatchKey>
        {
            private readonly int _meshId;
            private readonly int _submesh;
            private readonly int _category;
            private readonly bool _unitOwned;
            private readonly bool _doubleSided;

            internal BatchKey(int meshId, int submesh, int category, bool unitOwned, bool doubleSided)
            {
                _meshId = meshId;
                _submesh = submesh;
                _category = category;
                _unitOwned = unitOwned;
                _doubleSided = doubleSided;
            }

            public bool Equals(BatchKey other)
            {
                return _meshId == other._meshId && _submesh == other._submesh &&
                       _category == other._category && _unitOwned == other._unitOwned &&
                       _doubleSided == other._doubleSided;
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
                    hash = (hash * 397) ^ (_unitOwned ? 1 : 0);
                    hash = (hash * 397) ^ (_doubleSided ? 2 : 0);
                    return hash;
                }
            }
        }

        private sealed class Batch
        {
            internal Mesh Mesh;
            internal int Submesh;
            internal int SubmeshCount;
            internal VisrCategory Category;
            internal bool UnitOwned;
            internal bool DoubleSided;
            internal Matrix4x4[] Matrices = new Matrix4x4[64];
            internal int Count;
            internal bool Active;
            internal int Generation;

            internal void Add(in Matrix4x4 matrix)
            {
                if (Count == Matrices.Length)
                    Array.Resize(ref Matrices, Count == 0 ? 64 : Count * 2);
                Matrices[Count++] = matrix;
            }
        }

        private readonly struct IndirectBatchKey : IEquatable<IndirectBatchKey>
        {
            private readonly int _meshId;
            private readonly int _submesh;
            private readonly bool _doubleSided;

            internal IndirectBatchKey(int meshId, int submesh, bool doubleSided)
            {
                _meshId = meshId;
                _submesh = submesh;
                _doubleSided = doubleSided;
            }

            public bool Equals(IndirectBatchKey other)
            {
                return _meshId == other._meshId && _submesh == other._submesh && _doubleSided == other._doubleSided;
            }

            public override bool Equals(object obj)
            {
                return obj is IndirectBatchKey other && Equals(other);
            }

            public override int GetHashCode()
            {
                unchecked
                {
                    int hash = _meshId;
                    hash = (hash * 397) ^ _submesh;
                    hash = (hash * 397) ^ (_doubleSided ? 1 : 0);
                    return hash;
                }
            }
        }

        private sealed class IndirectBatch
        {
            internal Mesh Mesh;
            internal int Submesh;
            internal int SubmeshCount;
            internal bool DoubleSided;
            internal GpuInstanceData[] Instances = new GpuInstanceData[64];
            internal int Count;
            internal bool Active;

            internal bool MetadataValid;
            internal uint IndexCount;
            internal uint IndexStart;
            internal uint BaseVertex;
            internal GpuBatchBounds Bounds;
            internal int Generation;

            internal void Add(in GpuInstanceData instance)
            {
                if (Count == Instances.Length)
                    Array.Resize(ref Instances, Count == 0 ? 64 : Count * 2);
                Instances[Count++] = instance;
            }

            internal void EnsureMetadata(Mesh mesh, int submesh)
            {
                if (MetadataValid)
                    return;

                MetadataValid = true;
                if (mesh == null || submesh < 0 || submesh >= mesh.subMeshCount)
                {
                    IndexCount = 0u;
                    Bounds = new GpuBatchBounds { MaxPad = new Vector4(0f, 0f, 0f, 1f) };
                    return;
                }

                IndexCount = mesh.GetIndexCount(submesh);
                IndexStart = mesh.GetIndexStart(submesh);
                BaseVertex = mesh.GetBaseVertex(submesh);

                Bounds bounds = mesh.bounds;
                Vector3 extents = bounds.extents;
                if (extents.sqrMagnitude <= 1e-6f)
                {
                    Bounds = new GpuBatchBounds { MaxPad = new Vector4(0f, 0f, 0f, 1f) };
                }
                else
                {
                    Vector3 center = bounds.center;
                    float pad = Mathf.Max(0.25f, extents.magnitude * 0.02f);
                    Vector3 padVec = new Vector3(pad, pad, pad);
                    Vector3 min = center - extents - padVec;
                    Vector3 max = center + extents + padVec;
                    Bounds = new GpuBatchBounds
                    {
                        MinPad = new Vector4(min.x, min.y, min.z, 0f),
                        MaxPad = new Vector4(max.x, max.y, max.z, 0f),
                    };
                }
            }
        }

        private struct DirectDraw
        {
            internal Renderer Renderer;
            internal int Submesh;
            internal VisrCategory Category;
            internal bool UnitOwned;
            internal bool DoubleSided;
        }

        private struct CockpitExtraEntry
        {
            internal Renderer Renderer;
            internal Transform Transform;
            internal GameObject GameObject;
            internal int LayerBit;
            internal bool IsCockpitLayer;
            internal SolidPart[] Parts;
        }

        private readonly Dictionary<BatchKey, Batch> _batches = new Dictionary<BatchKey, Batch>(1024);
        private readonly Dictionary<IndirectBatchKey, IndirectBatch> _indirectBatches = new Dictionary<IndirectBatchKey, IndirectBatch>(512);
        private readonly Dictionary<BatchKey, Batch> _cockpitMainBatches = new Dictionary<BatchKey, Batch>(64);
        private readonly Dictionary<BatchKey, Batch> _cockpitOverlayBatches = new Dictionary<BatchKey, Batch>(64);
        private readonly List<Batch> _activeTerrainBatches = new List<Batch>(256);
        private readonly List<Batch> _activeNearBatches = new List<Batch>(256);
        private readonly List<Batch> _activeMidBatches = new List<Batch>(256);
        private readonly List<Batch> _activeFarBatches = new List<Batch>(256);
        private readonly List<IndirectBatch> _activeIndirectBatches = new List<IndirectBatch>(512);
        private readonly List<Batch> _activeCockpitMainBatches = new List<Batch>(64);
        private readonly List<Batch> _activeCockpitOverlayBatches = new List<Batch>(64);
        private readonly List<DirectDraw> _directDraws = new List<DirectDraw>(256);
        private readonly List<DirectDraw> _cockpitMainDirectDraws = new List<DirectDraw>(16);
        private readonly List<DirectDraw> _cockpitOverlayDirectDraws = new List<DirectDraw>(16);
        private readonly List<CockpitExtraEntry> _cockpitExtraEntries = new List<CockpitExtraEntry>(64);
        private readonly HashSet<Renderer> _cockpitGlassRenderers = new HashSet<Renderer>();
        private readonly Dictionary<Renderer, int> _cockpitGroupRenderers = new Dictionary<Renderer, int>();
        private readonly Dictionary<Renderer, Material[]> _cockpitGroupMaterials = new Dictionary<Renderer, Material[]>(64);
        private readonly HashSet<Renderer> _seenCockpitExtras = new HashSet<Renderer>();
        private readonly List<Renderer> _cockpitLayerFilter = new List<Renderer>(64);
        private Renderer[] _cockpitLayerRenderers;
        private UnitPart[] _cockpitUnitParts;
        private Cockpit[] _cockpitComponents;
        private float _nextCockpitRendererScan;
        private float _nextCockpitUnitPartScan;
        private float _nextCockpitComponentScan;
        private int _cachedCockpitSignature;
        private readonly SpatialGrid<TargetEntry> _staticGrid = new SpatialGrid<TargetEntry>(StaticGridCellSize);
        private readonly SpatialGrid<TargetEntry> _terrainGrid = new SpatialGrid<TargetEntry>(StaticGridCellSize);
        private readonly SpatialGrid<VisrUnitGroup> _unitGroupGrid = new SpatialGrid<VisrUnitGroup>(StaticGridCellSize);
        private readonly List<TargetEntry> _alwaysStatics = new List<TargetEntry>(256);
        private readonly List<TargetEntry> _terrainStatics = new List<TargetEntry>(512);
        private readonly List<SpatialGrid<TargetEntry>.CellHit> _terrainHits = new List<SpatialGrid<TargetEntry>.CellHit>(256);
        private readonly List<SpatialGrid<TargetEntry>.CellHit> _staticHits = new List<SpatialGrid<TargetEntry>.CellHit>(256);
        private readonly List<VisrUnitGroup> _alwaysUnitGroups = new List<VisrUnitGroup>(512);
        private readonly List<SpatialGrid<VisrUnitGroup>.CellHit> _unitGroupHits = new List<SpatialGrid<VisrUnitGroup>.CellHit>(128);
        private int _indexedStaticVersion = -1;
        private IReadOnlyList<TargetEntry> _indexedStaticSource;
        private int _indexedStaticUnitVersion = -1;
        private int _indexedDynamicUnitVersion = -1;
        private int _batchGeneration = 1;
        private readonly Matrix4x4[] _instanceChunk = new Matrix4x4[InstanceLimit];
        private Unit _cachedCockpitExtraUnit;
        private float _nextCockpitExtraScan;
        private Unit _lastLoggedCockpitUnit;
        private int _lastCockpitLogFrame = -300;

        private readonly Plane[] _frustumPlanes = new Plane[6];
        private readonly Plane[] _scanFrustumPlanes = new Plane[6];
        private readonly HashSet<LodGroupInfo> _debugSeenLodGroups = new HashSet<LodGroupInfo>(256);
        private readonly string[] _lodPartialExamples = new string[3];

        private int _frameId;
        private int _cullingMask;
        private Unit _cockpitUnit;
        private bool _collectCockpitUnit;
        private bool _useIndirect;
        private bool _ignoreUnityVisibility;
        private bool _collectUnitStats;
        private Vector3 _cameraPos;
        private Vector3 _camForward;
        private Vector3 _originDelta;
        private bool _hasOriginDelta;
        private float _lodScaleFactor;
        private bool _orthographic;
        private float _orthoLodHeight;
        private float _projScaleSq;
        private float _minDetailPxSq;
        private float _unitMinDetailPxSq;
        private float _propMaxDistSq;
        private float _propMaxDist;
        private float _buildingMaxDist;
        private float _buildingMaxDistSq;
        private float _terrainMaxDist;
        private float _terrainMaxDistSq;
        private float _unitMaxDist;
        private float _unitMaxDistSq;
        private bool _useCone;
        private float _coneCos;
        private float _coneSin;

        private int _visibleCount;
        private int _partCount;
        private int _cockpitPartCount;
        private int _entryCount;
        private int _indirectInstanceCount;

        private int _skipDisabled;
        private int _skipInactive;
        private int _skipLayer;
        private int _skipCockpit;
        private int _skipLodOtherLevel;
        private int _skipFrustum;
        private int _skipSmallStatic;
        private int _skipSmallUnit;
        private int _skipDistance;
        private int _skipCone;
        private int _lodGroupCount;
        private int _lodFallbackGroups;
        private int _lodPartialGroups;
        private int _lodPartialExampleCount;
        private int _unboundLodEntries;
        private int _drawnLodEntries;
        private int _skippedNullMesh;
        private int _skippedBadSubmesh;
        private int _skippedDegenerateMatrix;

#if NOVISR_DEV
        private float _devBuildSetupMs;
        private float _devBuildIndexMs;
        private float _devBuildTerrainMs;
        private float _devBuildStaticMs;
        private float _devBuildUnitGroupsMs;
#endif

        private readonly HashSet<TargetEntry> _drawnEntries = new HashSet<TargetEntry>();
        private readonly int[] _visibleByCategory = new int[(int)VisrCategory.Count];
        private readonly Dictionary<Unit, int> _drawnPartsByUnit = new Dictionary<Unit, int>(256);

        internal bool TryGetDrawnParts(Unit unit, out int parts)
        {
            parts = 0;
            return unit != null && _drawnPartsByUnit.TryGetValue(unit, out parts);
        }

        internal bool WasDrawn(TargetEntry entry)
        {
            return entry != null && _drawnEntries.Contains(entry);
        }

        internal int VisibleCount => _visibleCount;
        internal int IndirectInstanceCount => _indirectInstanceCount;
        internal int ActiveBatchCount =>
            _activeTerrainBatches.Count + _activeNearBatches.Count +
            _activeMidBatches.Count + _activeFarBatches.Count +
            _activeIndirectBatches.Count;
        internal int Phase1BatchCount =>
            _activeTerrainBatches.Count + _activeNearBatches.Count;
        internal int IndirectBatchCount => _activeIndirectBatches.Count;
        internal int SkinnedCount => _directDraws.Count;
        internal int DrawnPartCount => _partCount;
        internal int CockpitPartCount => _cockpitPartCount;
        internal int CockpitMainBatchCount => _activeCockpitMainBatches.Count;
        internal int CockpitMainDirectCount => _cockpitMainDirectDraws.Count;
        internal int CockpitOverlayBatchCount => _activeCockpitOverlayBatches.Count;
        internal int CockpitOverlayDirectCount => _cockpitOverlayDirectDraws.Count;
        internal int EntryCount => _entryCount;
        internal int SkippedDisabled => _skipDisabled;
        internal int SkippedInactive => _skipInactive;
        internal int SkippedLayer => _skipLayer;
        internal int SkippedCockpit => _skipCockpit;
        internal int SkippedOtherLod => _skipLodOtherLevel;
        internal int SkippedFrustum => _skipFrustum;
        internal int SkippedSmallStatic => _skipSmallStatic;
        internal int SkippedSmallUnit => _skipSmallUnit;
        internal int SkippedDistance => _skipDistance;
        internal int SkippedCone => _skipCone;
        internal int LodGroupCount => _lodGroupCount;
        internal int LodFallbackGroups => _lodFallbackGroups;
        internal int LodPartialGroups => _lodPartialGroups;
        internal int UnboundLodEntries => _unboundLodEntries;
        internal int DrawnLodEntries => _drawnLodEntries;

        internal string FormatDrawSkips()
        {
            return string.Format("nullMesh={0}, badSubmesh={1}, degenerate={2}",
                _skippedNullMesh, _skippedBadSubmesh, _skippedDegenerateMatrix);
        }

        internal void Reset()
        {
            _batches.Clear();
            _indirectBatches.Clear();
            _cockpitMainBatches.Clear();
            _cockpitOverlayBatches.Clear();
            _activeTerrainBatches.Clear();
            _activeNearBatches.Clear();
            _activeMidBatches.Clear();
            _activeFarBatches.Clear();
            _activeIndirectBatches.Clear();
            _activeCockpitMainBatches.Clear();
            _activeCockpitOverlayBatches.Clear();
            _directDraws.Clear();
            _cockpitMainDirectDraws.Clear();
            _cockpitOverlayDirectDraws.Clear();
            _cockpitExtraEntries.Clear();
            _cockpitGlassRenderers.Clear();
            _cockpitGroupRenderers.Clear();
            _cockpitGroupMaterials.Clear();
            _seenCockpitExtras.Clear();
            _cockpitLayerFilter.Clear();
            _cockpitLayerRenderers = null;
            _cockpitUnitParts = null;
            _cockpitComponents = null;
            _nextCockpitRendererScan = 0f;
            _nextCockpitUnitPartScan = 0f;
            _nextCockpitComponentScan = 0f;
            _cachedCockpitSignature = 0;
            _staticGrid.Clear();
            _terrainGrid.Clear();
            _unitGroupGrid.Clear();
            _alwaysStatics.Clear();
            _terrainStatics.Clear();
            _terrainHits.Clear();
            _staticHits.Clear();
            _alwaysUnitGroups.Clear();
            _unitGroupHits.Clear();
            _indexedStaticVersion = -1;
            _indexedStaticUnitVersion = -1;
            _indexedDynamicUnitVersion = -1;
            _batchGeneration++;
            _cachedCockpitExtraUnit = null;
            _nextCockpitExtraScan = 0f;
            _lastLoggedCockpitUnit = null;
            _lastCockpitLogFrame = -300;
            _visibleCount = 0;
            _partCount = 0;
            _cockpitPartCount = 0;
        }

        internal void Build(
            TargetRegistry registry,
            IReadOnlyList<TargetEntry> staticEntries,
            Camera camera,
            int targetHeight,
            Unit cockpitUnit,
            VisrConfig config,
            bool ignoreUnityVisibility,
            bool collectUnitStats,
            bool collectCockpitUnit,
            bool useIndirect)
        {
#if NOVISR_DEV
            long perfSetupStart = Stopwatch.GetTimestamp();
#endif
            ClearActiveBatches(_activeTerrainBatches);
            ClearActiveBatches(_activeNearBatches);
            ClearActiveBatches(_activeMidBatches);
            ClearActiveBatches(_activeFarBatches);
            ClearActiveIndirectBatches(_activeIndirectBatches);
            ClearActiveBatches(_activeCockpitMainBatches);
            ClearActiveBatches(_activeCockpitOverlayBatches);
            _directDraws.Clear();
            _cockpitMainDirectDraws.Clear();
            _cockpitOverlayDirectDraws.Clear();

            _frameId = Time.frameCount;
            _visibleCount = 0;
            _partCount = 0;
            _cockpitPartCount = 0;
            _entryCount = 0;
            _indirectInstanceCount = 0;

            _skipDisabled = 0;
            _skipInactive = 0;
            _skipLayer = 0;
            _skipCockpit = 0;
            _skipLodOtherLevel = 0;
            _skipFrustum = 0;
            _skipSmallStatic = 0;
            _skipSmallUnit = 0;
            _skipDistance = 0;
            _skipCone = 0;
            _lodGroupCount = 0;
            _lodFallbackGroups = 0;
            _lodPartialGroups = 0;
            _lodPartialExampleCount = 0;
            _unboundLodEntries = 0;
            _drawnLodEntries = 0;
            _skippedNullMesh = 0;
            _skippedBadSubmesh = 0;
            _skippedDegenerateMatrix = 0;

            _cullingMask = camera.cullingMask;
            _cockpitUnit = cockpitUnit;
            _collectCockpitUnit = collectCockpitUnit && cockpitUnit != null;
            _useIndirect = useIndirect;
            _ignoreUnityVisibility = ignoreUnityVisibility;
            _collectUnitStats = collectUnitStats;

            if (_collectUnitStats)
            {
                Array.Clear(_visibleByCategory, 0, _visibleByCategory.Length);
                _drawnPartsByUnit.Clear();
                _drawnEntries.Clear();
                _debugSeenLodGroups.Clear();
            }

            Transform camTf = camera.transform;
            _cameraPos = camTf.position;
            _camForward = camTf.forward;
            float tanHalfFovY = Mathf.Max(0.001f, Mathf.Tan(Mathf.Clamp(camera.fieldOfView, 1f, 179f) * 0.5f * Mathf.Deg2Rad));
            float lodBias = Mathf.Max(0.01f, QualitySettings.lodBias);
            _orthographic = camera.orthographic;
            if (_orthographic)
            {
                float orthoSpan = Mathf.Max(0.01f, 2f * camera.orthographicSize);
                _orthoLodHeight = lodBias / orthoSpan;
                float pxPerMeter = targetHeight / orthoSpan;
                _projScaleSq = pxPerMeter * pxPerMeter;
            }
            else
            {
                _lodScaleFactor = lodBias / (2f * tanHalfFovY);
                // Cap reference FOV at 60° so widening cockpit FOV never culls previously visible props.
                float refTanHalfFovY = Mathf.Min(tanHalfFovY, 0.57735f);
                float projScale = (0.5f * Mathf.Max(1, targetHeight)) / refTanHalfFovY;
                _projScaleSq = projScale * projScale;
            }

            float minPx = Mathf.Max(0f, config.MinDetailPixels.Value);
            _minDetailPxSq = minPx * minPx;
            float unitMinPx = Mathf.Max(0f, config.UnitMinDetailPixels.Value);
            _unitMinDetailPxSq = unitMinPx * unitMinPx;
            float propMax = config.PropMaxDistance.Value;
            _propMaxDist = propMax > 1f ? propMax : 0f;
            _propMaxDistSq = propMax > 1f ? propMax * propMax : 0f;
            float buildingMax = config.BuildingMaxDistance.Value;
            _buildingMaxDist = buildingMax > 1f ? buildingMax : 0f;
            _buildingMaxDistSq = _buildingMaxDist * _buildingMaxDist;
            float terrainMax = config.TerrainMaxDistance.Value;
            _terrainMaxDist = terrainMax > 1f ? terrainMax : 0f;
            _terrainMaxDistSq = _terrainMaxDist * _terrainMaxDist;
            float unitMax = config.UnitMaxDistance.Value;
            _unitMaxDist = unitMax > 1f ? unitMax : 0f;
            _unitMaxDistSq = _unitMaxDist * _unitMaxDist;

            _useCone = false;
            if (!ignoreUnityVisibility && !_orthographic &&
                config.CenterLimitEnabled.Value && config.ExperimentalConeCulling.Value)
            {
                float halfAngleRad = Mathf.Clamp(config.CenterLimitAngle.Value, 10f, 180f) * 0.5f * Mathf.Deg2Rad;
                if (halfAngleRad < 89.5f * Mathf.Deg2Rad)
                {
                    // Pad by ~1.15° so objects whose outline ring touches the cone edge are never skipped.
                    float effHalf = Mathf.Min(Mathf.PI * 0.499f, halfAngleRad + 0.02f);
                    _coneCos = Mathf.Cos(effHalf);
                    _coneSin = Mathf.Sin(effHalf);
                    _useCone = true;
                }
            }

            Transform anchor = registry.OriginAnchor;
            if (anchor != null)
            {
                _originDelta = anchor.position - registry.OriginAnchorPosition;
                _hasOriginDelta = _originDelta.sqrMagnitude > 1e-6f;
            }
            else
            {
                _originDelta = Vector3.zero;
                _hasOriginDelta = false;
            }

            GeometryUtility.CalculateFrustumPlanes(camera, _frustumPlanes);
            if (_hasOriginDelta)
            {
                // Static grid entries are stored in scan (pre-floating-origin) space.
                // Shift each world-space frustum plane to that same space so the grid
                // query can pre-cull cells without touching their entries.
                for (int i = 0; i < _scanFrustumPlanes.Length; i++)
                {
                    Plane plane = _frustumPlanes[i];
                    _scanFrustumPlanes[i] = new Plane(
                        plane.normal,
                        plane.distance + Vector3.Dot(plane.normal, _originDelta));
                }
            }
            else
            {
                for (int i = 0; i < _scanFrustumPlanes.Length; i++)
                    _scanFrustumPlanes[i] = _frustumPlanes[i];
            }

#if NOVISR_DEV
            long perfSetupEnd = Stopwatch.GetTimestamp();
#endif
            EnsureStaticIndex(registry, staticEntries);
            EnsureUnitGroupIndex(registry);
#if NOVISR_DEV
            long perfIndexEnd = Stopwatch.GetTimestamp();
            _devBuildTerrainMs = 0f;
            _devBuildStaticMs = 0f;
#endif
            AddStaticEntries(staticEntries);
#if NOVISR_DEV
            long perfStaticEnd = Stopwatch.GetTimestamp();
#endif
            AddUnitGroups(registry, registry.Classifier);
#if NOVISR_DEV
            long perfEnd = Stopwatch.GetTimestamp();
            double perfScale = 1000.0 / Stopwatch.Frequency;
            _devBuildSetupMs = (float)((perfSetupEnd - perfSetupStart) * perfScale);
            _devBuildIndexMs = (float)((perfIndexEnd - perfSetupEnd) * perfScale);
            _devBuildUnitGroupsMs = (float)((perfEnd - perfStaticEnd) * perfScale);
#endif
        }

        private static void ClearActiveBatches(List<Batch> batches)
        {
            for (int i = 0; i < batches.Count; i++)
            {
                Batch b = batches[i];
                b.Count = 0;
                b.Active = false;
            }

            batches.Clear();
        }

        private static void ClearActiveIndirectBatches(List<IndirectBatch> batches)
        {
            for (int i = 0; i < batches.Count; i++)
            {
                IndirectBatch b = batches[i];
                b.Count = 0;
                b.Active = false;
            }

            batches.Clear();
        }

        private bool SphereInFrustum(Vector3 center, float radius)
        {
            for (int i = 0; i < _frustumPlanes.Length; i++)
            {
                if (_frustumPlanes[i].GetDistanceToPoint(center) < -radius)
                    return false;
            }

            return true;
        }

        private bool SphereInCone(Vector3 center, float radius)
        {
            if (!_useCone || radius <= 0.0001f)
                return true;

            Vector3 toCenter = center - _cameraPos;
            float distSq = toCenter.sqrMagnitude;
            float safeRadius = radius * 1.5f;
            if (distSq <= safeRadius * safeRadius)
                return true;

            float dot = Vector3.Dot(toCenter, _camForward);
            if (dot >= 0f && (dot * dot) >= distSq * (_coneCos * _coneCos))
                return true;

            float dist = Mathf.Sqrt(distSq);
            float sinDelta = radius / dist;
            float cosDelta = Mathf.Sqrt(Mathf.Max(0f, 1f - sinDelta * sinDelta));
            float minCos = _coneCos * cosDelta - _coneSin * sinDelta;
            return dot >= dist * minCos;
        }

        private bool IsSubpixel(float distSq, float radius, float minPxSq)
        {
            if (minPxSq <= 0f || radius <= 0.0001f)
                return false;

            if (_orthographic)
                return (radius * radius * _projScaleSq) < minPxSq;

            return distSq > 1f && (radius * radius * _projScaleSq) < (distSq * minPxSq);
        }

        private void EnsureStaticIndex(TargetRegistry registry, IReadOnlyList<TargetEntry> staticEntries)
        {
            if (_indexedStaticVersion == registry.StaticVersion &&
                ReferenceEquals(_indexedStaticSource, staticEntries))
                return;

            _staticGrid.Clear();
            _terrainGrid.Clear();
            _alwaysStatics.Clear();
            _terrainStatics.Clear();

            IReadOnlyList<TargetEntry> entries = staticEntries;
            for (int i = 0; i < entries.Count; i++)
            {
                TargetEntry entry = entries[i];
                if (entry == null)
                    continue;

                if (!entry.HasStaticCenter || !entry.SharesMapOrigin || entry.BoundingRadius <= 0.0001f)
                {
                    // Moving/unknown-origin entries stay in a small always-scanned list
                    // rather than polluting the fixed scan-space grids.
                    _alwaysStatics.Add(entry);
                }
                else if (entry.IsTerrainSurface)
                {
                    _terrainStatics.Add(entry);
                    // Match StaticFrustumTest's 10% frustum padding so grid pre-culling
                    // never drops a tile the per-entry test would still have kept.
                    _terrainGrid.Add(entry.StaticCenter, entry.BoundingRadius * 1.1f, entry);
                }
                else
                {
                    _staticGrid.Add(entry.StaticCenter, entry.BoundingRadius * 1.1f, entry);
                }
            }

            _indexedStaticVersion = registry.StaticVersion;
            _indexedStaticSource = staticEntries;
        }

        private void AddStaticEntries(IReadOnlyList<TargetEntry> staticEntries)
        {
            // A debug view that ignores culling must visit every registered static
            // entry (the spatial grids only contain scan-space entries).
            if (_ignoreUnityVisibility)
            {
                AddStaticList(staticEntries);
                return;
            }

#if NOVISR_DEV
            _devBuildTerrainMs = 0f;
            _devBuildStaticMs = 0f;
            long perfTerrainStart = Stopwatch.GetTimestamp();
#endif
            Vector3 scanCamera = _hasOriginDelta ? _cameraPos - _originDelta : _cameraPos;

            if (_terrainMaxDist <= 0f)
            {
                // With no terrain distance limit the grid cannot pre-cull by distance
                // and the ~hundreds of tiles are cheaper to test directly than to route
                // through per-cell bounds.
                for (int i = 0; i < _terrainStatics.Count; i++)
                    AddStaticEntry(_terrainStatics[i], skipFrustumTest: false, skipDistanceTest: false);
            }
            else
            {
                _terrainGrid.QueryFrustum(_scanFrustumPlanes, scanCamera, _terrainMaxDist, _terrainHits);
                for (int h = 0; h < _terrainHits.Count; h++)
                {
                    SpatialGrid<TargetEntry>.CellHit hit = _terrainHits[h];
                    List<TargetEntry> items = hit.Cell.Items;
                    for (int i = 0; i < items.Count; i++)
                    {
                        AddStaticEntry(items[i], hit.FullyInsideFrustum, hit.FullyWithinDistance);
                    }
                }
            }

#if NOVISR_DEV
            long perfTerrainEnd = Stopwatch.GetTimestamp();
#endif

            float queryRadius = _propMaxDist > 0f && _buildingMaxDist > 0f
                ? Mathf.Max(_propMaxDist, _buildingMaxDist)
                : 0f;
            bool equalDistances = _propMaxDistSq == _buildingMaxDistSq;
            _staticGrid.QueryFrustum(_scanFrustumPlanes, scanCamera, queryRadius, _staticHits);
            for (int h = 0; h < _staticHits.Count; h++)
            {
                SpatialGrid<TargetEntry>.CellHit hit = _staticHits[h];
                bool skipDistance = equalDistances && hit.FullyWithinDistance;
                List<TargetEntry> items = hit.Cell.Items;
                for (int i = 0; i < items.Count; i++)
                    AddStaticEntry(items[i], hit.FullyInsideFrustum, skipDistance);
            }

            for (int i = 0; i < _alwaysStatics.Count; i++)
                AddStaticEntry(_alwaysStatics[i], skipFrustumTest: false, skipDistanceTest: false);

#if NOVISR_DEV
            long perfStaticEnd = Stopwatch.GetTimestamp();
            double perfScale = 1000.0 / Stopwatch.Frequency;
            _devBuildTerrainMs = (float)((perfTerrainEnd - perfTerrainStart) * perfScale);
            _devBuildStaticMs = (float)((perfStaticEnd - perfTerrainEnd) * perfScale);
#endif
        }

        private void AddStaticList(IReadOnlyList<TargetEntry> entries)
        {
            for (int i = 0; i < entries.Count; i++)
                AddStaticEntry(entries[i], skipFrustumTest: false, skipDistanceTest: false);
        }

        private void AddStaticEntry(TargetEntry entry, bool skipFrustumTest, bool skipDistanceTest)
        {
            if (entry == null)
                return;

            _entryCount++;
            if (!IsStaticVisible(entry, skipFrustumTest, skipDistanceTest, out float distSq))
                return;

            SubmitEntry(entry, isUnit: false, distSq);
        }

        private void EnsureUnitGroupIndex(TargetRegistry registry)
        {
            bool staticChanged = _indexedStaticUnitVersion != registry.StaticUnitVersion;
            bool listChanged = _indexedDynamicUnitVersion != registry.UnitGroupVersion;
            if (!staticChanged && !listChanged)
                return;

            // Dynamic unit churn (missiles, aircraft, Limited tracking flips) only
            // changes the membership of the always-scanned list. Rebuilding the
            // stationary-unit spatial grid is reserved for static unit changes.
            if (staticChanged)
                _unitGroupGrid.Clear();

            if (listChanged || staticChanged)
                _alwaysUnitGroups.Clear();

            IReadOnlyList<VisrUnitGroup> groups = registry.UnitGroups;
            for (int i = 0; i < groups.Count; i++)
            {
                VisrUnitGroup group = groups[i];
                if (group == null || group.Entries == null || group.Entries.Length == 0)
                    continue;

                if (group.IsStaticUnit && group.SharesMapOrigin && group.BoundRadius > 0.0001f)
                {
                    if (!staticChanged)
                        continue;

                    // Same padding as the per-group SphereInFrustum test.
                    float frustumRadius = Mathf.Max(group.BoundRadius * 1.15f, group.BoundRadius + 2f);
                    _unitGroupGrid.Add(group.StaticPosition, frustumRadius, group);
                }
                else
                    _alwaysUnitGroups.Add(group);
            }

            _indexedStaticUnitVersion = registry.StaticUnitVersion;
            _indexedDynamicUnitVersion = registry.UnitGroupVersion;
        }

        private void AddUnitGroups(TargetRegistry registry, SolidClassifier classifier)
        {
            IReadOnlyList<VisrUnitGroup> groups = registry.UnitGroups;
            if (_ignoreUnityVisibility)
            {
                for (int g = 0; g < groups.Count; g++)
                    AddUnitGroup(groups[g], classifier, skipFrustumTest: false, skipDistanceTest: false);
                return;
            }

            // Dynamic units (and static units not sharing the map origin) are few and
            // still get the per-group frustum/distance test. Stationary map buildings
            // and scenery are pre-filtered by the grid before their entries are touched.
            for (int g = 0; g < _alwaysUnitGroups.Count; g++)
                AddUnitGroup(_alwaysUnitGroups[g], classifier, skipFrustumTest: false, skipDistanceTest: false);

            Vector3 scanCamera = _hasOriginDelta ? _cameraPos - _originDelta : _cameraPos;
            _unitGroupGrid.QueryFrustum(_scanFrustumPlanes, scanCamera, _buildingMaxDist, _unitGroupHits);
            for (int h = 0; h < _unitGroupHits.Count; h++)
            {
                SpatialGrid<VisrUnitGroup>.CellHit hit = _unitGroupHits[h];
                List<VisrUnitGroup> items = hit.Cell.Items;
                for (int g = 0; g < items.Count; g++)
                    AddUnitGroup(items[g], classifier, hit.FullyInsideFrustum, hit.FullyWithinDistance);
            }
        }

        private void AddUnitGroup(VisrUnitGroup group, SolidClassifier classifier, bool skipFrustumTest, bool skipDistanceTest)
        {
            if (group == null || group.Entries == null || group.Entries.Length == 0)
                return;

            if (_cockpitUnit != null && group.Unit == _cockpitUnit)
            {
                _entryCount += group.Entries.Length;
                _skipCockpit += group.Entries.Length;
                if (_collectCockpitUnit)
                    AddCockpitUnitEntries(group, classifier);
                return;
            }

            float distSq = 0f;
            if (!_ignoreUnityVisibility)
            {
                Vector3 center;
                if (group.IsStaticUnit && group.SharesMapOrigin)
                    center = _hasOriginDelta ? group.StaticPosition + _originDelta : group.StaticPosition;
                else if (group.Transform != null)
                    center = group.Transform.position;
                else
                    center = Vector3.zero;

                distSq = (center - _cameraPos).sqrMagnitude;

                if (!skipDistanceTest && group.IsStaticUnit && _buildingMaxDistSq > 0f && distSq > _buildingMaxDistSq)
                {
                    float maxR = _buildingMaxDist + group.BoundRadius;
                    if (distSq > maxR * maxR)
                    {
                        _entryCount += group.Entries.Length;
                        _skipDistance += group.Entries.Length;
                        return;
                    }
                }
                else if (!skipDistanceTest && !group.IsStaticUnit && _unitMaxDistSq > 0f && distSq > _unitMaxDistSq)
                {
                    float maxR = _unitMaxDist + group.BoundRadius;
                    if (distSq > maxR * maxR)
                    {
                        _entryCount += group.Entries.Length;
                        _skipDistance += group.Entries.Length;
                        return;
                    }
                }

                float unitSubpixelSq = group.CanSubpixelCull ? _minDetailPxSq : _unitMinDetailPxSq;
                if (unitSubpixelSq > 0f && IsSubpixel(distSq, group.BoundRadius, unitSubpixelSq))
                {
                    _entryCount += group.Entries.Length;
                    _skipSmallUnit += group.Entries.Length;
                    return;
                }

                float frustumRadius = Mathf.Max(group.BoundRadius * 1.15f, group.BoundRadius + 2f);
                if (!skipFrustumTest && !SphereInFrustum(center, frustumRadius))
                {
                    _entryCount += group.Entries.Length;
                    _skipFrustum += group.Entries.Length;
                    return;
                }

                if (!SphereInCone(center, group.BoundRadius))
                {
                    _entryCount += group.Entries.Length;
                    _skipCone += group.Entries.Length;
                    return;
                }
            }

            TargetEntry[] entries = group.Entries;
            for (int i = 0; i < entries.Length; i++)
            {
                TargetEntry entry = entries[i];
                if (entry == null)
                    continue;

                _entryCount++;
                if (!IsUnitEntryVisible(entry))
                    continue;

                SubmitEntry(entry, isUnit: true, distSq);
            }
        }

        private void AddCockpitUnitEntries(VisrUnitGroup group, SolidClassifier classifier)
        {
            float now = Time.unscaledTime;
            if (_cachedCockpitExtraUnit != group.Unit ||
                _cachedCockpitSignature != group.Signature ||
                now >= _nextCockpitExtraScan)
            {
                _cachedCockpitExtraUnit = group.Unit;
                _cachedCockpitSignature = group.Signature;
                _nextCockpitExtraScan = now + CockpitExtraScanInterval;
                RefreshCockpitCache(group, classifier, now);
            }

            TargetEntry[] entries = group.Entries;
            for (int i = 0; i < entries.Length; i++)
            {
                TargetEntry entry = entries[i];
                if (entry == null || !IsCockpitUnitEntryVisible(entry))
                    continue;

                Matrix4x4 matrix = entry.Transform != null
                    ? entry.Transform.localToWorldMatrix
                    : Matrix4x4.identity;
                if (IsDegenerateMatrix(matrix))
                    continue;

                Material[] materials = null;
                if (entry.Renderer != null)
                    _cockpitGroupMaterials.TryGetValue(entry.Renderer, out materials);
                bool isCockpitLayer = entry.LayerBit == (1 << (PhysicsLayers.Cockpit & 31));
                bool isOverlayShared = !isCockpitLayer &&
                    entry.LayerBit == (1 << (PhysicsLayers.CockpitAndExternal & 31)) &&
                    (((Vector3)matrix.GetColumn(3)) - _cameraPos).sqrMagnitude < 49f;

                for (int p = 0; p < entry.Parts.Length; p++)
                {
                    SolidPart part = entry.Parts[p];
                    if (part.Renderer == null)
                        continue;

                    if (classifier != null && materials != null &&
                        (uint)part.Submesh < (uint)materials.Length &&
                        !classifier.IsOwnAircraftSolid(materials[part.Submesh]))
                    {
                        continue;
                    }

                    SubmitCockpitPart(part, matrix, isCockpitLayer);
                    if (isOverlayShared)
                        SubmitCockpitPart(part, matrix, isCockpitLayer: true);
                }
            }

            for (int i = 0; i < _cockpitExtraEntries.Count; i++)
            {
                CockpitExtraEntry extra = _cockpitExtraEntries[i];
                if (!extra.IsCockpitLayer && (_cullingMask & extra.LayerBit) == 0)
                    continue;

                GameObject go = extra.GameObject;
                if (go == null || !go.activeInHierarchy)
                    continue;

                Renderer renderer = extra.Renderer;
                if (renderer == null || renderer.forceRenderingOff || !renderer.enabled)
                    continue;

                Matrix4x4 matrix = extra.Transform != null
                    ? extra.Transform.localToWorldMatrix
                    : Matrix4x4.identity;
                if (IsDegenerateMatrix(matrix))
                    continue;

                // cockpitCamRender (camMask 0x4008, near=0.01m, far=5m) also renders CockpitAndExternal;
                // draw nearby CockpitAndExternal geometry in ExecuteCockpitMask too so parts closer than
                // mainCamera's 0.2m near clip are never cut out of the mask.
                bool isOverlayShared = !extra.IsCockpitLayer &&
                    extra.LayerBit == (1 << (PhysicsLayers.CockpitAndExternal & 31)) &&
                    (((Vector3)matrix.GetColumn(3)) - _cameraPos).sqrMagnitude < 49f;

                for (int p = 0; p < extra.Parts.Length; p++)
                {
                    SolidPart part = extra.Parts[p];
                    if (part.Renderer == null)
                        continue;

                    SubmitCockpitPart(part, matrix, extra.IsCockpitLayer);
                    if (isOverlayShared)
                        SubmitCockpitPart(part, matrix, isCockpitLayer: true);
                }
            }
        }

        private void RefreshCockpitCache(VisrUnitGroup group, SolidClassifier classifier, float now)
        {
            _cockpitGlassRenderers.Clear();
            _cockpitGroupRenderers.Clear();
            _cockpitExtraEntries.Clear();
            _seenCockpitExtras.Clear();
            _cockpitGroupMaterials.Clear();

            for (int i = 0; i < group.Entries.Length; i++)
            {
                TargetEntry entry = group.Entries[i];
                if (entry != null && entry.Renderer != null)
                {
                    _cockpitGroupRenderers[entry.Renderer] = entry.Parts != null ? entry.Parts.Length : 0;
                    if (!_cockpitGroupMaterials.ContainsKey(entry.Renderer))
                        _cockpitGroupMaterials[entry.Renderer] = entry.Renderer.sharedMaterials;
                    if (SolidClassifier.IsOwnAircraftGlassRenderer(entry.Renderer))
                        _cockpitGlassRenderers.Add(entry.Renderer);
                }
            }

            Unit unit = group.Unit;
            if (unit != null)
            {
                CollectCockpitExtraHierarchy(unit.transform, classifier);

                List<UnitPart> unitParts = unit.partLookup;
                if (unitParts != null)
                {
                    for (int i = 0; i < unitParts.Count; i++)
                    {
                        UnitPart part = unitParts[i];
                        if (part != null)
                            CollectCockpitExtraHierarchy(part.transform, classifier);
                    }
                }
            }

            if (unit is Aircraft aircraft)
            {
                if (AircraftCanopiesField != null && CanopyGlassRenderersField != null &&
                    AircraftCanopiesField.GetValue(aircraft) is Canopy[] canopies)
                {
                    for (int c = 0; c < canopies.Length; c++)
                    {
                        Canopy canopy = canopies[c];
                        if (canopy == null)
                            continue;

                        if (CanopyGlassRenderersField.GetValue(canopy) is Renderer[] glassRenderers)
                        {
                            for (int r = 0; r < glassRenderers.Length; r++)
                            {
                                Renderer glass = glassRenderers[r];
                                if (glass != null)
                                    _cockpitGlassRenderers.Add(glass);
                            }
                        }
                    }

                    for (int c = 0; c < canopies.Length; c++)
                    {
                        Canopy canopy = canopies[c];
                        if (canopy != null)
                            CollectCockpitExtraHierarchy(canopy.transform, classifier);
                    }
                }

                if (AircraftCockpitRenderersField != null &&
                    AircraftCockpitRenderersField.GetValue(aircraft) is Renderer[] cockpitRenderers)
                {
                    for (int i = 0; i < cockpitRenderers.Length; i++)
                        TryAddCockpitExtraRenderer(cockpitRenderers[i], classifier);
                }

                if (AircraftExteriorRenderersField != null &&
                    AircraftExteriorRenderersField.GetValue(aircraft) is Renderer[] exteriorRenderers)
                {
                    for (int i = 0; i < exteriorRenderers.Length; i++)
                        TryAddCockpitExtraRenderer(exteriorRenderers[i], classifier);
                }

                if (AircraftCockpitPartField != null &&
                    AircraftCockpitPartField.GetValue(aircraft) is UnitPart cockpitPart &&
                    cockpitPart != null)
                {
                    CollectCockpitExtraHierarchy(cockpitPart.transform, classifier);
                }

                if (AircraftPilotsField != null &&
                    AircraftPilotsField.GetValue(aircraft) is Pilot[] pilots)
                {
                    for (int i = 0; i < pilots.Length; i++)
                    {
                        Pilot pilot = pilots[i];
                        if (pilot != null)
                            CollectCockpitExtraHierarchy(pilot.transform, classifier);
                    }
                }
            }

            try
            {
                Cockpit[] cockpits = GetCockpitComponents(now);
                for (int i = 0; i < cockpits.Length; i++)
                {
                    Cockpit cockpit = cockpits[i];
                    if (cockpit == null)
                        continue;

                    Unit owner = CockpitAircraftField != null
                        ? CockpitAircraftField.GetValue(cockpit) as Unit
                        : null;
                    if (owner != null && owner != unit)
                        continue;

                    CollectCockpitExtraHierarchy(cockpit.transform, classifier);

                    if (CockpitTacScreenRenderField != null &&
                        CockpitTacScreenRenderField.GetValue(cockpit) is Renderer screenRenderer)
                    {
                        TryAddCockpitExtraRenderer(screenRenderer, classifier, forceScreenSolid: true);
                    }
                }

                // Detached UnitParts (e.g. cockpit/nose/doors separated from Unit.transform)
                // still carry parentUnit == unit even when GetComponentInParent<Unit>() is null.
                if (unit != null)
                {
                    UnitPart[] allParts = GetCockpitUnitParts(now);
                    for (int i = 0; i < allParts.Length; i++)
                    {
                        UnitPart part = allParts[i];
                        if (part != null && part.parentUnit == unit)
                            CollectCockpitExtraHierarchy(part.transform, classifier);
                    }

                    Vector3 cockpitRefPos = unit.cockpitViewPoint != null
                        ? unit.cockpitViewPoint.position
                        : (group.Transform != null ? group.Transform.position : _cameraPos);

                    Renderer[] allRenderers = GetCockpitLayerRenderers(now);
                    for (int i = 0; i < allRenderers.Length; i++)
                    {
                        Renderer r = allRenderers[i];
                        if (r == null || _seenCockpitExtras.Contains(r))
                            continue;

                        int layer = r.gameObject.layer;

                        Unit owner = r.GetComponentInParent<Unit>();
                        if (owner != null && owner != unit)
                            continue;

                        if (layer == PhysicsLayers.CockpitAndExternal)
                        {
                            if (owner == null && (r.transform.position - cockpitRefPos).sqrMagnitude > 144f)
                                continue;
                        }
                        else if ((r.transform.position - cockpitRefPos).sqrMagnitude > 225f)
                        {
                            continue;
                        }

                        TryAddCockpitExtraRenderer(r, classifier);
                    }
                }
            }
            catch (Exception ex)
            {
                Log.Warn("VISR cockpit cache scan failed: " + ex);
            }

            if (_collectUnitStats && (unit != _lastLoggedCockpitUnit || Time.frameCount - _lastCockpitLogFrame >= 300))
            {
                _lastLoggedCockpitUnit = unit;
                _lastCockpitLogFrame = Time.frameCount;
                Log.Always(string.Format(
                    "VISR cockpit cache: unit='{0}', groupEntries={1}, extraRenderers={2}, canopyGlass={3}, extras=[{4}].",
                    unit != null ? unit.name : "-",
                    group.Entries.Length,
                    _cockpitExtraEntries.Count,
                    _cockpitGlassRenderers.Count,
                    FormatCockpitExtraSample()));
            }
        }

        /// <summary>
        /// Scene-wide searches (Cockpit / UnitPart / Renderer) are expensive and were
        /// previously repeated every 0.5 s, creating a regular CPU/GC spike. Cache the
        /// results and refresh them on staggered low-frequency timers instead. Objects
        /// created between refreshes are picked up within a few seconds; the player's
        /// own hierarchy is still re-scanned every CockpitExtraScanInterval.
        /// </summary>
        private Cockpit[] GetCockpitComponents(float now)
        {
            if (_cockpitComponents == null || now >= _nextCockpitComponentScan)
            {
                _cockpitComponents = UnityEngine.Object.FindObjectsByType<Cockpit>(
                    FindObjectsInactive.Include, FindObjectsSortMode.None);
                _nextCockpitComponentScan = now + CockpitGlobalScanInterval;
            }

            return _cockpitComponents;
        }

        private UnitPart[] GetCockpitUnitParts(float now)
        {
            if (_cockpitUnitParts == null || now >= _nextCockpitUnitPartScan)
            {
                _cockpitUnitParts = UnityEngine.Object.FindObjectsByType<UnitPart>(
                    FindObjectsInactive.Include, FindObjectsSortMode.None);
                _nextCockpitUnitPartScan = now + CockpitGlobalScanInterval + 1.5f;
            }

            return _cockpitUnitParts;
        }

        private Renderer[] GetCockpitLayerRenderers(float now)
        {
            if (_cockpitLayerRenderers == null || now >= _nextCockpitRendererScan)
            {
                Renderer[] all = UnityEngine.Object.FindObjectsByType<Renderer>(
                    FindObjectsInactive.Include, FindObjectsSortMode.None);
                _cockpitLayerFilter.Clear();
                for (int i = 0; i < all.Length; i++)
                {
                    Renderer r = all[i];
                    if (r == null || (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)))
                        continue;

                    int layer = r.gameObject.layer;
                    if (layer != PhysicsLayers.Cockpit && layer != PhysicsLayers.CockpitAndExternal)
                        continue;

                    if (r.GetComponentInParent<CameraStateManager>() != null)
                        continue;

                    _cockpitLayerFilter.Add(r);
                }

                _cockpitLayerRenderers = _cockpitLayerFilter.ToArray();
                // Offset from the other global scans so they never land in one frame.
                _nextCockpitRendererScan = now + CockpitGlobalScanInterval + 3.0f;
            }

            return _cockpitLayerRenderers;
        }

        private void CollectCockpitExtraHierarchy(Transform root, SolidClassifier classifier)
        {
            if (root == null)
                return;

            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
                TryAddCockpitExtraRenderer(renderers[i], classifier);
        }

        private void TryAddCockpitExtraRenderer(Renderer renderer, SolidClassifier classifier, bool forceScreenSolid = false)
        {
            if (renderer == null)
                return;

            if (!forceScreenSolid && !_seenCockpitExtras.Add(renderer))
                return;

            if (forceScreenSolid && !_seenCockpitExtras.Add(renderer))
            {
                // Keep non-screen add if already accepted, otherwise retry with forceScreenSolid.
                for (int i = 0; i < _cockpitExtraEntries.Count; i++)
                {
                    if (_cockpitExtraEntries[i].Renderer == renderer)
                        return;
                }
            }

            bool hasGroupParts = _cockpitGroupRenderers.TryGetValue(renderer, out int groupPartCount);

            if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer))
                return;

            int layer = renderer.gameObject.layer;
            if (IsIgnoredCockpitExtraLayer(layer))
                return;

            if (_cockpitGlassRenderers.Contains(renderer))
                return;

            SolidPart[] parts = TargetBuilder.BuildOwnAircraftParts(renderer, classifier, forceScreenSolid);
            if (parts == null || parts.Length == 0)
                return;

            // If this renderer is already in TargetRegistry (groupEntries) with the same solid submeshes,
            // AddCockpitUnitEntries already submits them; only add extra entries when missing submeshes
            // (e.g. multi-material meshes with a pre-Geometry cockpit submesh) were uncovered.
            if (hasGroupParts && parts.Length <= groupPartCount)
                return;

            _cockpitExtraEntries.Add(new CockpitExtraEntry
            {
                Renderer = renderer,
                Transform = renderer.transform,
                GameObject = renderer.gameObject,
                LayerBit = 1 << (layer & 31),
                IsCockpitLayer = layer == PhysicsLayers.Cockpit,
                Parts = parts,
            });
        }

        private static bool IsIgnoredCockpitExtraLayer(int layer)
        {
            return layer == PhysicsLayers.Water ||
                   layer == PhysicsLayers.UI ||
                   layer == PhysicsLayers.PP ||
                   layer == PhysicsLayers.TargetCamPP ||
                   layer == PhysicsLayers.HUD ||
                   layer == PhysicsLayers.Effects ||
                   layer == PhysicsLayers.Sun ||
                   layer == PhysicsLayers.ExclusionZones ||
                   layer == PhysicsLayers.PreviewRender ||
                   layer == PhysicsLayers.EditorSelectOnly ||
                   layer == PhysicsLayers.GrassBlockerProxy;
        }

        private void SubmitCockpitPart(SolidPart part, in Matrix4x4 matrix, bool isCockpitLayer)
        {
            _cockpitPartCount++;
            if (!part.HasMesh)
            {
                List<DirectDraw> directList = isCockpitLayer ? _cockpitOverlayDirectDraws : _cockpitMainDirectDraws;
                directList.Add(new DirectDraw
                {
                    Renderer = part.Renderer,
                    Submesh = part.Submesh,
                    Category = VisrCategory.None,
                    UnitOwned = true,
                    DoubleSided = part.DoubleSided,
                });
                return;
            }

            Dictionary<BatchKey, Batch> table = isCockpitLayer ? _cockpitOverlayBatches : _cockpitMainBatches;
            List<Batch> activeList = isCockpitLayer ? _activeCockpitOverlayBatches : _activeCockpitMainBatches;
            AddToBatch(
                table,
                activeList,
                new BatchKey(part.MeshId, part.Submesh, 0, unitOwned: true, doubleSided: part.DoubleSided),
                part.Mesh,
                part.Submesh,
                part.SubmeshCount,
                VisrCategory.None,
                matrix,
                unitOwned: true,
                doubleSided: part.DoubleSided);
        }

        private string FormatCockpitExtraSample()
        {
            if (_cockpitExtraEntries.Count == 0)
                return "none";

            StringBuilder sb = new StringBuilder();
            int limit = Math.Min(12, _cockpitExtraEntries.Count);
            for (int i = 0; i < limit; i++)
            {
                CockpitExtraEntry e = _cockpitExtraEntries[i];
                if (i > 0)
                    sb.Append(", ");
                sb.Append(e.GameObject != null ? e.GameObject.name : "-")
                  .Append(e.IsCockpitLayer ? "[Cockpit]" : "[Ext]");
            }
            if (_cockpitExtraEntries.Count > limit)
                sb.Append(" ...+").Append(_cockpitExtraEntries.Count - limit);
            return sb.ToString();
        }

        private bool IsCockpitUnitEntryVisible(TargetEntry entry)
        {
            if (entry.LayerBit != (1 << (PhysicsLayers.Cockpit & 31)) && (_cullingMask & entry.LayerBit) == 0)
                return false;

            GameObject go = entry.GameObject;
            if (go == null || !go.activeInHierarchy)
                return false;

            Renderer renderer = entry.Renderer;
            if (renderer == null || renderer.forceRenderingOff || !renderer.enabled)
                return false;

            if (_cockpitGlassRenderers.Contains(renderer))
                return false;

            if (entry.Lod.Info != null && entry.Lod.LodMask != 0u)
            {
                int selectedLod = EvaluateLodLevel(entry.Lod.Info, allowCull: false);
                if (selectedLod >= 0 && (entry.Lod.LodMask & (1u << selectedLod)) == 0u)
                    return false;
            }

            return true;
        }

        private void SubmitEntry(TargetEntry entry, bool isUnit, float distSq)
        {
            Matrix4x4 matrix;
            bool useCachedMatrix = entry.HasStaticMatrix && entry.SharesMapOrigin;
            if (useCachedMatrix)
            {
                // Cached-visibility entries skip the per-frame GameObject checks, so a
                // transform destroyed between registry refresh cycles can still look
                // visible. Never trust it without verifying the Unity object is alive.
                if (entry.CachedRuntimeVisibility && entry.Transform == null)
                {
                    entry.RuntimeVisible = false;
                    _skipInactive++;
                    return;
                }

                if (!entry.StaticMatrixValid)
                {
                    _skippedDegenerateMatrix += entry.Parts.Length;
                    return;
                }

                matrix = entry.StaticMatrix;
                if (_hasOriginDelta)
                {
                    matrix.m03 += _originDelta.x;
                    matrix.m13 += _originDelta.y;
                    matrix.m23 += _originDelta.z;
                }
            }
            else
            {
                Transform transform = entry.Transform;
                if (transform == null)
                {
                    if (entry.CachedRuntimeVisibility)
                        entry.RuntimeVisible = false;
                    _skipInactive++;
                    return;
                }

                matrix = transform.localToWorldMatrix;
                if (IsDegenerateMatrix(matrix))
                {
                    _skippedDegenerateMatrix += entry.Parts.Length;
                    return;
                }
            }

            _visibleCount++;
            if (_collectUnitStats)
            {
                if ((uint)entry.Category < (uint)_visibleByCategory.Length)
                    _visibleByCategory[(int)entry.Category]++;

                _drawnEntries.Add(entry);
                if (isUnit && entry.OwnerUnit != null)
                {
                    int drawableParts = 0;
                    for (int p = 0; p < entry.Parts.Length; p++)
                    {
                        if (entry.Parts[p].Renderer != null)
                            drawableParts++;
                    }

                    _drawnPartsByUnit.TryGetValue(entry.OwnerUnit, out int drawnParts);
                    _drawnPartsByUnit[entry.OwnerUnit] = drawnParts + drawableParts;
                }
            }

            bool useIndirectPool = _useIndirect && entry.Category != VisrCategory.Terrain && distSq >= NearDistSq;
            List<Batch> targetBatchList = null;
            if (!useIndirectPool)
            {
                if (entry.Category == VisrCategory.Terrain)
                    targetBatchList = _activeTerrainBatches;
                else if (distSq < NearDistSq)
                    targetBatchList = _activeNearBatches;
                else if (distSq < MidDistSq)
                    targetBatchList = _activeMidBatches;
                else
                    targetBatchList = _activeFarBatches;
            }

            for (int p = 0; p < entry.Parts.Length; p++)
            {
                SolidPart part = entry.Parts[p];
                if (useIndirectPool)
                    AddIndirectPart(ref entry.Parts[p], entry.Category, matrix, isUnit);
                else
                    AddPart(ref entry.Parts[p], entry.Category, matrix, isUnit, targetBatchList);
            }
        }

        private static bool IsDegenerateMatrix(in Matrix4x4 m)
        {
            float c0 = m.m00 * m.m00 + m.m10 * m.m10 + m.m20 * m.m20;
            float c1 = m.m01 * m.m01 + m.m11 * m.m11 + m.m21 * m.m21;
            float c2 = m.m02 * m.m02 + m.m12 * m.m12 + m.m22 * m.m22;
            return (c0 + c1 + c2) <= 0.0000001f;
        }

        private bool IsStaticVisible(TargetEntry entry, bool skipFrustumTest, bool skipDistanceTest, out float distSq)
        {
            distSq = 0f;
            if ((_cullingMask & entry.LayerBit) == 0)
            {
                _skipLayer++;
                return false;
            }

            if (entry.CachedRuntimeVisibility && !entry.RuntimeVisible)
            {
                _skipInactive++;
                return false;
            }

            if (!_ignoreUnityVisibility)
            {
                if (!StaticFrustumTest(entry, skipFrustumTest, out Vector3 worldCenter, out float radius))
                {
                    _skipFrustum++;
                    return false;
                }

                if (!entry.IsTerrainSurface && !SphereInCone(worldCenter, radius))
                {
                    _skipCone++;
                    return false;
                }

                distSq = (worldCenter - _cameraPos).sqrMagnitude;

                if (entry.IsTerrainSurface)
                {
                    if (!skipDistanceTest && _terrainMaxDistSq > 0f)
                    {
                        float maxR = _terrainMaxDist + radius;
                        if (distSq > maxR * maxR)
                        {
                            _skipDistance++;
                            return false;
                        }
                    }
                }
                else if (entry.Category == VisrCategory.Static)
                {
                    if (!skipDistanceTest && _propMaxDistSq > 0f && distSq > _propMaxDistSq)
                    {
                        _skipDistance++;
                        return false;
                    }

                    float effectiveRadius = entry.GroupRadius > 0.0001f
                        ? Mathf.Min(entry.GroupRadius, radius * 2.5f)
                        : radius;
                    if (IsSubpixel(distSq, effectiveRadius, _minDetailPxSq))
                    {
                        _skipSmallStatic++;
                        return false;
                    }
                }
                else if (!entry.IsTerrainSurface && !skipDistanceTest && _buildingMaxDistSq > 0f && distSq > _buildingMaxDistSq)
                {
                    _skipDistance++;
                    return false;
                }
            }

            if (_collectUnitStats && entry.HasUnboundLodGroup)
                _unboundLodEntries++;

            if (entry.Lod.Info != null && entry.Lod.LodMask != 0u)
            {
                if (_collectUnitStats)
                    RecordLodDebugStats(entry.Lod.Info);

                bool allowLodCull = !_ignoreUnityVisibility && entry.Category == VisrCategory.Static;
                int preferredLod = EvaluateLodLevel(entry.Lod.Info, allowCull: allowLodCull);
                if (preferredLod < 0)
                {
                    _skipDisabled++;
                    return false;
                }

                if ((entry.Lod.LodMask & (1u << preferredLod)) == 0u)
                {
                    _skipLodOtherLevel++;
                    return false;
                }

                if (entry.CachedRuntimeVisibility)
                {
                    _drawnLodEntries++;
                    return true;
                }

                GameObject go = entry.GameObject;
                if (go == null || !go.activeInHierarchy)
                {
                    _skipInactive++;
                    return false;
                }

                Renderer renderer = entry.Renderer;
                if (renderer == null || renderer.forceRenderingOff)
                    return false;

                _drawnLodEntries++;
                return true;
            }

            if (entry.CachedRuntimeVisibility)
                return true;

            GameObject nonLodGo = entry.GameObject;
            if (nonLodGo == null || !nonLodGo.activeInHierarchy)
            {
                _skipInactive++;
                return false;
            }

            Renderer nonLodRenderer = entry.Renderer;
            if (nonLodRenderer == null || nonLodRenderer.forceRenderingOff)
                return false;

            if (!nonLodRenderer.enabled)
            {
                _skipDisabled++;
                return false;
            }

            return true;
        }

        private bool IsUnitEntryVisible(TargetEntry entry)
        {
            if ((_cullingMask & entry.LayerBit) == 0)
            {
                _skipLayer++;
                return false;
            }

            if (_collectUnitStats && entry.HasUnboundLodGroup)
                _unboundLodEntries++;

            // Evaluate LOD in pure managed C# first so other-LOD entries skip
            // Unity GameObject/Renderer native interop calls.
            bool hasLod = entry.Lod.Info != null && entry.Lod.LodMask != 0u;
            if (hasLod)
            {
                if (_collectUnitStats)
                    RecordLodDebugStats(entry.Lod.Info);

                if (!_ignoreUnityVisibility)
                {
                    int selectedLod = EvaluateLodLevel(entry.Lod.Info, allowCull: false);
                    if (selectedLod >= 0 && (entry.Lod.LodMask & (1u << selectedLod)) == 0u)
                    {
                        _skipLodOtherLevel++;
                        return false;
                    }
                }
            }

            if (entry.CachedRuntimeVisibility)
            {
                if (!entry.RuntimeVisible)
                {
                    _skipInactive++;
                    return false;
                }

                if (hasLod)
                {
                    _drawnLodEntries++;
                    return true;
                }

                return true;
            }

            GameObject go = entry.GameObject;
            if (go == null || !go.activeInHierarchy)
            {
                _skipInactive++;
                return false;
            }

            Renderer renderer = entry.Renderer;
            if (renderer == null || renderer.forceRenderingOff)
                return false;

            if (hasLod)
            {
                _drawnLodEntries++;
                return true;
            }

            if (!renderer.enabled)
            {
                _skipDisabled++;
                return false;
            }

            return true;
        }

        private int EvaluateLodLevel(LodGroupInfo info, bool allowCull)
        {
            if (info.LastFrame == _frameId)
                return info.CachedSelectedLod;

            info.LastFrame = _frameId;

            uint registeredMask = info.RegisteredLodMask;
            if (registeredMask == 0u || info.TransitionHeights == null || info.TransitionHeights.Length == 0)
            {
                info.CachedSelectedLod = -1;
                return -1;
            }

            float screenHeight;
            if (_orthographic)
            {
                screenHeight = info.BaseSize * _orthoLodHeight;
            }
            else
            {
                Vector3 worldRef;
                if (info.HasStaticRefPoint)
                    worldRef = _hasOriginDelta ? info.StaticRefPoint + _originDelta : info.StaticRefPoint;
                else if (info.Transform != null)
                    worldRef = info.Transform.TransformPoint(info.LocalReferencePoint);
                else
                    worldRef = info.LocalReferencePoint;

                float distance = Mathf.Max(0.01f, (worldRef - _cameraPos).magnitude);
                screenHeight = info.BaseSize * _lodScaleFactor / distance;
            }

            float[] heights = info.TransitionHeights;
            int desired = -1;
            for (int i = 0; i < heights.Length; i++)
            {
                if (screenHeight >= heights[i])
                {
                    desired = i;
                    break;
                }
            }

            if (desired < 0)
            {
                if (allowCull && screenHeight < heights[heights.Length - 1] * StaticLodCullSafetyFactor)
                {
                    info.CachedSelectedLod = -1;
                    return -1;
                }

                desired = heights.Length - 1;
            }

            int selected = ResolveRegisteredLod(registeredMask, desired, heights.Length);
            if (_collectUnitStats && selected != desired)
                _lodFallbackGroups++;

            info.CachedSelectedLod = selected;
            return selected;
        }

        private static int ResolveRegisteredLod(uint registeredMask, int desired, int levelCount)
        {
            if ((registeredMask & (1u << desired)) != 0u)
                return desired;

            for (int level = desired - 1; level >= 0; level--)
            {
                if ((registeredMask & (1u << level)) != 0u)
                    return level;
            }

            for (int level = desired + 1; level < levelCount && level < 32; level++)
            {
                if ((registeredMask & (1u << level)) != 0u)
                    return level;
            }

            return LowestSetBit(registeredMask);
        }

        private void RecordLodDebugStats(LodGroupInfo info)
        {
            if (!_debugSeenLodGroups.Add(info))
                return;

            _lodGroupCount++;
            int registeredLevels = CountBits(info.RegisteredLodMask);
            int totalLevels = CountLevels(info.LodRenderers);
            if (registeredLevels < totalLevels)
            {
                _lodPartialGroups++;
                if (_lodPartialExampleCount < _lodPartialExamples.Length)
                {
                    string name = info.Group != null ? info.Group.name : "<lod>";
                    _lodPartialExamples[_lodPartialExampleCount++] =
                        name + " " + registeredLevels + "/" + totalLevels;
                }
            }
        }

        private bool StaticFrustumTest(TargetEntry entry, bool skipFrustumTest, out Vector3 worldCenter, out float radius)
        {
            if (entry.HasStaticCenter && entry.BoundingRadius > 0.0001f)
            {
                if (entry.SharesMapOrigin)
                {
                    worldCenter = _hasOriginDelta ? entry.StaticCenter + _originDelta : entry.StaticCenter;
                    radius = entry.BoundingRadius;
                    return skipFrustumTest || SphereInFrustum(worldCenter, radius * 1.1f);
                }

                if (entry.Transform != null)
                {
                    worldCenter = entry.Transform.TransformPoint(entry.LocalCenter);
                    radius = entry.BoundingRadius;
                    return skipFrustumTest || SphereInFrustum(worldCenter, radius * 1.1f);
                }
            }

            if (entry.Transform != null && entry.BoundingRadius > 0.0001f)
            {
                worldCenter = entry.Transform.TransformPoint(entry.LocalCenter);
                radius = entry.BoundingRadius;
                return skipFrustumTest || SphereInFrustum(worldCenter, radius * 1.1f);
            }

            Renderer renderer = entry.Renderer;
            if (renderer == null)
            {
                worldCenter = Vector3.zero;
                radius = 0f;
                return false;
            }

            Bounds bounds = renderer.bounds;
            if (bounds.extents.sqrMagnitude <= 0.0001f)
            {
                worldCenter = entry.Transform != null ? entry.Transform.position : bounds.center;
                radius = 0f;
                return true;
            }

            worldCenter = bounds.center;
            radius = bounds.extents.magnitude;
            return skipFrustumTest || GeometryUtility.TestPlanesAABB(_frustumPlanes, bounds);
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

        private void AddIndirectPart(
            ref SolidPart part,
            VisrCategory category,
            in Matrix4x4 matrix,
            bool unitOwned)
        {
            _partCount++;
            _indirectInstanceCount++;

            if (!part.HasMesh)
            {
                _directDraws.Add(new DirectDraw
                {
                    Renderer = part.Renderer,
                    Submesh = part.Submesh,
                    Category = category,
                    UnitOwned = unitOwned,
                    DoubleSided = part.DoubleSided,
                });
                return;
            }

            IndirectBatch batch = part.IndirectBatchRef as IndirectBatch;
            if (batch == null || batch.Generation != _batchGeneration)
            {
                IndirectBatchKey key = new IndirectBatchKey(part.MeshId, part.Submesh, part.DoubleSided);
                if (!_indirectBatches.TryGetValue(key, out batch))
                {
                    batch = new IndirectBatch
                    {
                        Mesh = part.Mesh,
                        Submesh = part.Submesh,
                        SubmeshCount = part.SubmeshCount,
                        DoubleSided = part.DoubleSided,
                        Generation = _batchGeneration,
                    };
                    _indirectBatches.Add(key, batch);
                }
                part.IndirectBatchRef = batch;
            }

            batch.Add(new GpuInstanceData
            {
                Row0 = new Vector4(matrix.m00, matrix.m01, matrix.m02, matrix.m03),
                Row1 = new Vector4(matrix.m10, matrix.m11, matrix.m12, matrix.m13),
                Row2 = new Vector4(matrix.m20, matrix.m21, matrix.m22, matrix.m23),
                Category = (uint)category,
                UnitOwned = unitOwned ? 1u : 0u,
            });

            if (!batch.Active)
            {
                batch.Active = true;
                _activeIndirectBatches.Add(batch);
            }
        }

        internal int PackIndirectInstances(List<IndirectBatchDesc> descs, ref GpuInstanceData[] instancesBuffer)
        {
            descs.Clear();
            int total = 0;
            for (int i = 0; i < _activeIndirectBatches.Count; i++)
                total += _activeIndirectBatches[i].Count;

            if (total <= 0)
                return 0;

            if (instancesBuffer == null || instancesBuffer.Length < total)
                instancesBuffer = new GpuInstanceData[Math.Max(4096, Mathf.NextPowerOfTwo(total))];

            int offset = 0;
            for (int b = 0; b < _activeIndirectBatches.Count; b++)
            {
                IndirectBatch batch = _activeIndirectBatches[b];
                int count = batch.Count;
                if (count <= 0)
                    continue;

                if (batch.Mesh == null)
                {
                    _skippedNullMesh += count;
                    continue;
                }

                if (batch.Submesh < 0 || batch.Submesh >= batch.SubmeshCount)
                {
                    _skippedBadSubmesh += count;
                    continue;
                }

                batch.EnsureMetadata(batch.Mesh, batch.Submesh);
                uint batchIdx = (uint)descs.Count;
                descs.Add(new IndirectBatchDesc
                {
                    Mesh = batch.Mesh,
                    Submesh = batch.Submesh,
                    DoubleSided = batch.DoubleSided,
                    BaseOffset = offset,
                    Count = count,
                    IndexCount = batch.IndexCount,
                    IndexStart = batch.IndexStart,
                    BaseVertex = batch.BaseVertex,
                    Bounds = batch.Bounds,
                });

                Array.Copy(batch.Instances, 0, instancesBuffer, offset, count);
                for (int k = 0; k < count; k++)
                    instancesBuffer[offset + k].BatchIndex = batchIdx;
                offset += count;
            }

            return offset;
        }

        private void AddPart(
            ref SolidPart part,
            VisrCategory category,
            in Matrix4x4 matrix,
            bool unitOwned,
            List<Batch> activeList)
        {
            _partCount++;

            if (!part.HasMesh)
            {
                _directDraws.Add(new DirectDraw
                {
                    Renderer = part.Renderer,
                    Submesh = part.Submesh,
                    Category = category,
                    UnitOwned = unitOwned,
                    DoubleSided = part.DoubleSided,
                });
                return;
            }

            Batch cached = part.DirectBatchRef as Batch;
            if (cached != null && cached.Generation == _batchGeneration &&
                part.DirectBatchCategory == (int)category)
            {
                cached.Add(matrix);
                if (!cached.Active)
                {
                    cached.Active = true;
                    activeList.Add(cached);
                }
                return;
            }

            BatchKey key = new BatchKey(part.MeshId, part.Submesh, (int)category, unitOwned, part.DoubleSided);
            if (!_batches.TryGetValue(key, out Batch batch))
            {
                batch = new Batch
                {
                    Mesh = part.Mesh,
                    Submesh = part.Submesh,
                    SubmeshCount = part.SubmeshCount,
                    Category = category,
                    UnitOwned = unitOwned,
                    DoubleSided = part.DoubleSided,
                    Generation = _batchGeneration,
                };
                _batches.Add(key, batch);
            }

            part.DirectBatchRef = batch;
            part.DirectBatchCategory = (int)category;
            batch.Add(matrix);
            if (!batch.Active)
            {
                batch.Active = true;
                activeList.Add(batch);
            }
        }

        private void AddToBatch(
            Dictionary<BatchKey, Batch> table,
            List<Batch> activeList,
            BatchKey key,
            Mesh mesh,
            int submesh,
            int submeshCount,
            VisrCategory category,
            in Matrix4x4 matrix,
            bool unitOwned,
            bool doubleSided)
        {
            if (!table.TryGetValue(key, out Batch batch))
            {
                batch = new Batch
                {
                    Mesh = mesh,
                    Submesh = submesh,
                    SubmeshCount = submeshCount,
                    Category = category,
                    UnitOwned = unitOwned,
                    DoubleSided = doubleSided,
                    Generation = _batchGeneration,
                };
                table.Add(key, batch);
            }

            batch.Add(matrix);

            if (!batch.Active)
            {
                batch.Active = true;
                activeList.Add(batch);
            }
        }

#if NOVISR_DEV
        internal void DrawUnitMask(CommandBuffer cmd, Material[] probeMaterials)
        {
            if (probeMaterials == null)
                return;

            DrawBatchList(cmd, _activeNearBatches, probeMaterials, null, unitOnly: true);
            DrawBatchList(cmd, _activeMidBatches, probeMaterials, null, unitOnly: true);
            DrawBatchList(cmd, _activeFarBatches, probeMaterials, null, unitOnly: true);

            for (int i = 0; i < _directDraws.Count; i++)
            {
                DirectDraw draw = _directDraws[i];
                if (!draw.UnitOwned || draw.Renderer == null)
                    continue;

                Material material = probeMaterials[(int)draw.Category];
                if (material == null)
                    continue;

                cmd.DrawRenderer(draw.Renderer, material, draw.Submesh, 0);
            }
        }
#endif

        internal void DrawCombined(CommandBuffer cmd, Material[] depthMaterials, Material[] depthMaterialsCullOff)
        {
            if (depthMaterials == null)
                return;

            // Terrain -> Near -> Mid -> Far so hardware Early-Z rejects distant
            // cities and units occluded by hills or nearby buildings.
            DrawBatchList(cmd, _activeTerrainBatches, depthMaterials, depthMaterialsCullOff, unitOnly: false);
            DrawBatchList(cmd, _activeNearBatches, depthMaterials, depthMaterialsCullOff, unitOnly: false);
            DrawBatchList(cmd, _activeMidBatches, depthMaterials, depthMaterialsCullOff, unitOnly: false);
            DrawBatchList(cmd, _activeFarBatches, depthMaterials, depthMaterialsCullOff, unitOnly: false);

            DrawDirectDraws(cmd, depthMaterials, depthMaterialsCullOff);
        }

        internal void DrawPhase1Occluders(CommandBuffer cmd, Material[] depthMaterials, Material[] depthMaterialsCullOff)
        {
            if (depthMaterials == null)
                return;

            DrawBatchList(cmd, _activeTerrainBatches, depthMaterials, depthMaterialsCullOff, unitOnly: false);
            DrawBatchList(cmd, _activeNearBatches, depthMaterials, depthMaterialsCullOff, unitOnly: false);
            DrawDirectDraws(cmd, depthMaterials, depthMaterialsCullOff);
        }

        private void DrawDirectDraws(CommandBuffer cmd, Material[] depthMaterials, Material[] depthMaterialsCullOff)
        {
            for (int i = 0; i < _directDraws.Count; i++)
            {
                DirectDraw draw = _directDraws[i];
                if (draw.Renderer == null)
                    continue;

                Material[] set = draw.DoubleSided && depthMaterialsCullOff != null
                    ? depthMaterialsCullOff
                    : depthMaterials;
                Material material = set[(int)draw.Category];
                if (material == null)
                    continue;

                cmd.DrawRenderer(draw.Renderer, material, draw.Submesh, 0);
            }
        }

        internal void DrawCockpitMainMask(CommandBuffer cmd, Material cullBack, Material cullOff)
        {
            DrawSingleMaterialList(cmd, _activeCockpitMainBatches, _cockpitMainDirectDraws, cullBack, cullOff);
        }

        internal void DrawCockpitOverlayMask(CommandBuffer cmd, Material cullBack, Material cullOff)
        {
            DrawSingleMaterialList(cmd, _activeCockpitOverlayBatches, _cockpitOverlayDirectDraws, cullBack, cullOff);
        }

        private void DrawSingleMaterialList(
            CommandBuffer cmd,
            List<Batch> batches,
            List<DirectDraw> directDraws,
            Material cullBack,
            Material cullOff)
        {
            if (cullBack == null)
                return;

            for (int i = 0; i < batches.Count; i++)
            {
                Batch batch = batches[i];
                Material mat = batch.DoubleSided && cullOff != null ? cullOff : cullBack;
                EmitBatch(cmd, batch, mat);
            }

            for (int i = 0; i < directDraws.Count; i++)
            {
                DirectDraw draw = directDraws[i];
                if (draw.Renderer == null)
                    continue;
                Material mat = draw.DoubleSided && cullOff != null ? cullOff : cullBack;
                cmd.DrawRenderer(draw.Renderer, mat, draw.Submesh, 0);
            }
        }

        private void DrawBatchList(
            CommandBuffer cmd,
            List<Batch> batches,
            Material[] defaultMaterials,
            Material[] cullOffMaterials,
            bool unitOnly)
        {
            for (int i = 0; i < batches.Count; i++)
            {
                Batch batch = batches[i];
                if (unitOnly && !batch.UnitOwned)
                    continue;

                Material[] set = batch.DoubleSided && cullOffMaterials != null
                    ? cullOffMaterials
                    : defaultMaterials;
                Material material = set[(int)batch.Category];
                EmitBatch(cmd, batch, material);
            }
        }

        private void EmitBatch(CommandBuffer cmd, Batch batch, Material material)
        {
            if (material == null)
                return;

            if (batch.Mesh == null)
            {
                _skippedNullMesh++;
                return;
            }

            if (batch.Submesh < 0 || batch.Submesh >= batch.SubmeshCount)
            {
                _skippedBadSubmesh++;
                return;
            }

            int count = batch.Count;
            if (count <= 0)
                return;

            if (count == 1)
            {
                cmd.DrawMesh(batch.Mesh, batch.Matrices[0], material, batch.Submesh, 0);
                return;
            }

            EmitInstanced(cmd, batch.Mesh, batch.Submesh, material, batch.Matrices, count);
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

#if NOVISR_DEV
        internal void CapturePerfSample(ref VisrPerfSample sample)
        {
            sample.Visible = _visibleCount;
            sample.Parts = _partCount;
            sample.Entries = _entryCount;
            sample.Batches = ActiveBatchCount;
            sample.Direct = _directDraws.Count;
            sample.IndirectBatches = _activeIndirectBatches.Count;
            sample.IndirectInstances = _indirectInstanceCount;
            sample.AlwaysStatics = _alwaysStatics.Count;
            sample.AlwaysUnitGroups = _alwaysUnitGroups.Count;

            sample.SkipDisabled = _skipDisabled;
            sample.SkipInactive = _skipInactive;
            sample.SkipLayer = _skipLayer;
            sample.SkipCockpit = _skipCockpit;
            sample.SkipOtherLod = _skipLodOtherLevel;
            sample.SkipFrustum = _skipFrustum;
            sample.SkipSmallStatic = _skipSmallStatic;
            sample.SkipSmallUnit = _skipSmallUnit;
            sample.SkipDistance = _skipDistance;
            sample.SkipCone = _skipCone;
            sample.LodGroups = _lodGroupCount;
            sample.LodPartialGroups = _lodPartialGroups;
            sample.BuildSetupMs = _devBuildSetupMs;
            sample.BuildIndexMs = _devBuildIndexMs;
            sample.BuildTerrainMs = _devBuildTerrainMs;
            sample.BuildStaticMs = _devBuildStaticMs;
            sample.BuildUnitGroupsMs = _devBuildUnitGroupsMs;

            sample.GridCellsTested = _terrainGrid.LastCellsTested + _staticGrid.LastCellsTested + _unitGroupGrid.LastCellsTested;
            sample.GridCellsHit = _terrainGrid.LastCellsHit + _staticGrid.LastCellsHit + _unitGroupGrid.LastCellsHit;
            sample.GridItemsVisited = _terrainGrid.LastItemsVisited + _staticGrid.LastItemsVisited + _unitGroupGrid.LastItemsVisited;
        }
#endif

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
    }
}
