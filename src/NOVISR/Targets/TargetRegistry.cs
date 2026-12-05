using System;
using System.Collections.Generic;
using System.Text;
using NuclearOption.Effects;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using NOVISR.Core;

namespace NOVISR.Targets
{
    internal sealed class UnitGroup
    {
        internal Unit Unit;
        internal TargetEntry[] Entries;
        internal int Signature;
    }

    internal struct AirbaseStructure
    {
        internal TargetEntry Entry;
        internal Airbase Airbase;
    }

    /// <summary>
    /// One scan for static map geometry, plus a low-frequency unit refresh.
    /// Every renderer that can enter the VISR mask is classified once here; the
    /// per-frame code only tests visibility and packs matrices.
    /// </summary>
    internal sealed class TargetRegistry
    {
        internal const float UnitRefreshInterval = 0.25f;
        private const float HiddenUnitScanInterval = 5.0f;
        private const float PostLoadVerifyDelay = 2.5f;

        private readonly SolidClassifier _classifier = new SolidClassifier();

        private readonly List<TargetEntry> _statics = new List<TargetEntry>(2048);
        private readonly List<TargetEntry> _units = new List<TargetEntry>(512);
        private readonly HashSet<Renderer> _staticRegistered = new HashSet<Renderer>(2048);
        private readonly HashSet<Renderer> _unitRegistered = new HashSet<Renderer>(512);
        private readonly Dictionary<Unit, UnitGroup> _unitGroups = new Dictionary<Unit, UnitGroup>(256);
        private readonly HashSet<Unit> _seenUnits = new HashSet<Unit>();
        private readonly List<Unit> _removeUnits = new List<Unit>(32);
        private readonly List<Unit> _extraUnits = new List<Unit>(128);
        private readonly List<Airbase> _airbases = new List<Airbase>(32);
        private readonly List<AirbaseStructure> _airbaseStructures = new List<AirbaseStructure>(256);
        private readonly HashSet<Renderer> _rendererSet = new HashSet<Renderer>();
        private readonly List<Renderer> _rendererList = new List<Renderer>(32);
        private readonly List<MeshRenderer> _staticCandidates = new List<MeshRenderer>(2048);
        private readonly Dictionary<Component, float> _staticRadiusCache = new Dictionary<Component, float>(256);
        private readonly Dictionary<LODGroup, LodGroupInfo> _lodGroupCache = new Dictionary<LODGroup, LodGroupInfo>(256);

        private LevelInfo _level;
        private MapSettings _map;
        private PhysicMaterial _terrainMaterial;
        private bool _terrainMaterialResolved;
        private Faction _localFaction;
        private float _nextUnitRefresh;
        private float _nextHiddenUnitScan;
        private float _nextTerrainRetry;
        private float _postLoadVerifyAt = -1f;
        private int _lastSceneRendererCount;
        private int _terrainCount;
        private int _staticCount;

        internal WaterSource Water { get; } = new WaterSource();

        internal IReadOnlyList<TargetEntry> Statics => _statics;
        internal IReadOnlyList<TargetEntry> Units => _units;

        internal bool IsRegisteredRenderer(Renderer renderer)
        {
            return renderer != null && (_staticRegistered.Contains(renderer) || _unitRegistered.Contains(renderer));
        }

        /// <summary>
        /// Debug-only: report renderers Unity currently draws that never made it
        /// into the VISR target registry. Such renderers cannot be covered by the
        /// mask no matter how the batcher culls; this separates registration gaps
        /// from culling bugs.
        /// </summary>
        internal void LogVisibleUnregistered(Camera camera)
        {
            try
            {
                Renderer[] renderers = UnityEngine.Object.FindObjectsOfType<Renderer>(true);
                Plane[] planes = camera != null ? GeometryUtility.CalculateFrustumPlanes(camera) : null;
                int world = 0;
                int unitOwned = 0;
                int ignored = 0;
                int otherTypes = 0;
                int[] layers = new int[32];
                Dictionary<string, int> typeCounts = new Dictionary<string, int>();
                string[] nonLightExamples = new string[8];
                int nonLightCount = 0;
                string[] lightExamples = new string[4];
                int lightCount = 0;
                string[] ignoredExamples = new string[4];
                int ignoredCount = 0;
                string[] missedExamples = new string[6];
                int missedCount = 0;
                int transparentCount = 0;
                int noMaterialCount = 0;
                int shadowOnlyCount = 0;

                // Solid materials but no registry entry: a real registration gap.
                int solidUnregisteredCount = 0;

                for (int i = 0; i < renderers.Length; i++)
                {
                    Renderer renderer = renderers[i];
                    if (renderer == null || !renderer.enabled ||
                        !renderer.gameObject.activeInHierarchy)
                        continue;

                    // Registration gap = geometry the game draws inside the view
                    // volume but VISR never classified. This deliberately does not
                    // use Renderer.isVisible, which is per-camera and late.
                    if (planes != null)
                    {
                        Bounds bounds = renderer.bounds;
                        if (bounds.extents.sqrMagnitude > 0.0001f &&
                            !GeometryUtility.TestPlanesAABB(planes, bounds))
                            continue;
                    }

                    string typeName = renderer.GetType().Name;
                    if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer))
                    {
                        otherTypes++;
                        typeCounts.TryGetValue(typeName, out int typeCount);
                        typeCounts[typeName] = typeCount + 1;
                        continue;
                    }

                    if (IsRegisteredRenderer(renderer))
                        continue;

                    int layer = renderer.gameObject.layer;
                    string layerName = LayerMask.LayerToName(layer);
                    Unit owner = renderer.GetComponentInParent<Unit>();
                    string description = string.Format(
                        "{0}[{1}] parent='{2}' unit='{3}'{4}",
                        renderer.gameObject.name,
                        string.IsNullOrEmpty(layerName) ? layer.ToString() : layerName,
                        renderer.transform.parent != null ? renderer.transform.parent.name : "-",
                        owner != null ? owner.name : "-",
                        renderer.GetComponentInParent<LODGroup>() != null ? " lod" : "");

                    bool lightLike = renderer.gameObject.name.IndexOf("light", StringComparison.OrdinalIgnoreCase) >= 0;

                    // Classify why a solid-looking renderer never made it into the
                    // registry: transparent/decal (expected), shadow proxy, or a
                    // genuine registration miss (solid material but no entry).
                    Material[] materials = renderer.sharedMaterials;
                    if (renderer.shadowCastingMode == ShadowCastingMode.ShadowsOnly || renderer.forceRenderingOff)
                    {
                        shadowOnlyCount++;
                    }
                    else if (materials == null || materials.Length == 0)
                    {
                        noMaterialCount++;
                    }
                    else
                    {
                        int solidSubmeshes = 0;
                        for (int m = 0; m < materials.Length; m++)
                        {
                            if (_classifier.IsSolid(materials[m]))
                                solidSubmeshes++;
                        }

                        if (solidSubmeshes == 0)
                        {
                            transparentCount++;
                        }
                        else
                        {
                            solidUnregisteredCount++;
                            if (!lightLike && missedCount < missedExamples.Length)
                                missedExamples[missedCount++] = description;                        }
                    }

                    if (IsIgnoredSceneTransform(renderer.transform))
                    {
                        ignored++;
                        if (ignoredCount < ignoredExamples.Length)
                            ignoredExamples[ignoredCount++] = description;
                        continue;
                    }

                    layers[layer & 31]++;

                    if (owner != null)
                        unitOwned++;
                    else
                        world++;

                    if (lightLike)
                    {
                        if (lightCount < lightExamples.Length)
                            lightExamples[lightCount++] = description;
                    }
                    else if (nonLightCount < nonLightExamples.Length)
                    {
                        nonLightExamples[nonLightCount++] = description;
                    }
                }

                StringBuilder typeBuilder = new StringBuilder();
                foreach (KeyValuePair<string, int> pair in typeCounts)
                {
                    if (typeBuilder.Length > 0)
                        typeBuilder.Append(", ");
                    typeBuilder.Append(pair.Key).Append('=').Append(pair.Value);
                }

                Log.Always(string.Format(
                    "VISR mask debug: UNREGISTERED in view (enabled+frustum): world={0}, unit-owned={1}, ignored={2}, other-types={3} [{4}]; layers: {5}; non-light: {6}; light: {7}; ignored: {8}; solid-unregistered={9} [{10}]; transparent={11}, no-materials={12}, shadow-only={13}.",
                    world, unitOwned, ignored, otherTypes,
                    typeBuilder.Length > 0 ? typeBuilder.ToString() : "none",
                    FormatLayerSkips(layers),
                    nonLightCount > 0 ? string.Join(" | ", nonLightExamples, 0, nonLightCount) : "none",
                    lightCount > 0 ? string.Join(" | ", lightExamples, 0, lightCount) : "none",
                    ignoredCount > 0 ? string.Join(" | ", ignoredExamples, 0, ignoredCount) : "none",
                    solidUnregisteredCount,
                    missedCount > 0 ? string.Join(" | ", missedExamples, 0, missedCount) : "none",
                    transparentCount, noMaterialCount, shadowOnlyCount));
            }
            catch (Exception e)
            {
                Log.Warn("VISR visible-unregistered scan failed: " + e.Message);
            }
        }

        internal Vector2 MapSize { get; private set; }
        internal string MapName { get; private set; } = "<none>";
        internal Vector3 ScanOrigin { get; private set; }
        internal int TerrainCount => _terrainCount;
        internal int StaticCount => _staticCount;
        internal int UnitCount => _units.Count;
        internal int UnitGroupCount => _unitGroups.Count;

        internal bool HasAnyTargets => _statics.Count > 0 || _units.Count > 0;

        internal TargetRegistry()
        {
        }

        internal void Tick(bool active, Camera camera)
        {
            ResolveScene();

            if (!active)
                return;

            float now = Time.unscaledTime;

            if (_postLoadVerifyAt >= 0f && now >= _postLoadVerifyAt && _map != null)
            {
                _postLoadVerifyAt = -1f;
                int currentCount = CountSceneMeshRenderers();
                if (currentCount > _lastSceneRendererCount)
                    ScanMap(_map);
            }

            if (now >= _nextUnitRefresh)
            {
                _nextUnitRefresh = now + UnitRefreshInterval;
                RefreshUnits(now);
            }

            if (!_terrainMaterialResolved && now >= _nextTerrainRetry)
            {
                _nextTerrainRetry = now + 1f;
                if (TryResolveTerrainMaterial() && _map != null)
                {
                    // Terrain was not classified on the first scan; rescan once.
                    ScanMap(_map);
                }
            }
        }

        private void ResolveScene()
        {
            LevelInfo level = null;
            try
            {
                level = NetworkSceneSingleton<LevelInfo>.i;
            }
            catch
            {
                // Scene is loading or unloading.
            }

            if (level != _level)
            {
                _level = level;
                _map = null;
                _terrainMaterialResolved = false;
                _nextHiddenUnitScan = 0f;
                _postLoadVerifyAt = -1f;
                _lastSceneRendererCount = 0;
                Water.Reset();

                ClearStatics();
                ClearUnits();
            }

            if (level == null)
                return;

            MapSettings map = null;
            try
            {
                map = level.LoadedMapSettings;
            }
            catch
            {
                // Ignore transient states.
            }

            if (map != _map)
            {
                _map = map;
                _nextHiddenUnitScan = 0f;
                ScanMap(map);
                if (map != null)
                    _postLoadVerifyAt = Time.unscaledTime + PostLoadVerifyDelay;
            }

            Water.Resolve(level);
        }

        // ------------------------------------------------------------------
        // Static map scan
        // ------------------------------------------------------------------

        private void ScanMap(MapSettings map)
        {
            ClearStatics();
            _classifier.Clear();
            _staticRadiusCache.Clear();
            _lodGroupCache.Clear();
            _terrainCount = 0;
            _staticCount = 0;

            if (map == null)
            {
                MapName = "<none>";
                MapSize = Vector2.zero;
                return;
            }

            MapName = map.name;
            MapSize = map.MapSize;
            try
            {
                ScanOrigin = Datum.originPosition;
            }
            catch
            {
                ScanOrigin = Vector3.zero;
            }
            TryResolveTerrainMaterial();
            RefreshAirbases();

            CollectSceneStaticRenderers(map);
            _lastSceneRendererCount = _staticCandidates.Count;

            int skippedWater = 0;
            int skippedNoCollider = 0;
            int skippedSmall = 0;
            int skippedLayers = 0;
            int skippedUnits = 0;
            int skippedUnsupported = 0;
            int airbaseProps = 0;
            int ignoredScene = 0;
            int[] layerSkips = new int[32];

            for (int i = 0; i < _staticCandidates.Count; i++)
            {
                MeshRenderer renderer = _staticCandidates[i];
                if (renderer == null)
                    continue;

                if (renderer.gameObject.layer == PhysicsLayers.Water)
                {
                    skippedWater++;
                    continue;
                }

                if (IsIgnoredSceneTransform(renderer.transform))
                {
                    ignoredScene++;
                    skippedLayers++;
                    continue;
                }

                if (renderer.GetComponentInParent<Unit>() != null)
                {
                    skippedUnits++;
                    continue;
                }

                bool isTerrain = IsTerrain(renderer);
                VisrCategory category;
                float groupRadius = 0f;
                Airbase ownerAirbase = null;

                if (isTerrain)
                {
                    category = VisrCategory.Terrain;
                }
                else
                {
                    int layer = renderer.gameObject.layer;
                    if (!IsStaticLayer(layer))
                    {
                        layerSkips[layer & 31]++;
                        skippedLayers++;
                        continue;
                    }

                    // PhysicsLayers.Statics holds static world buildings and props exclusively,
                    // even when colliders live on a separate sibling hierarchy; only non-Statics
                    // layers (Default / IgnoreCollisions / IgnoreRaycast) need a structure check.
                    if (layer != PhysicsLayers.Statics && !HasStructureCollider(renderer))
                    {
                        skippedNoCollider++;
                        continue;
                    }

                    float selfExtent = EstimateExtentMagnitude(renderer);
                    groupRadius = ComputeStaticGroupRadius(renderer, selfExtent);
                    if (Mathf.Max(selfExtent, groupRadius) < VisrTuning.MinPropSize)
                    {
                        skippedSmall++;
                        continue;
                    }

                    ownerAirbase = ResolveStaticAirbase(renderer);
                    category = ownerAirbase != null
                        ? FactionResolver.ResolveAirbase(ownerAirbase, _localFaction,
                            VisrCategory.BuildingFriendly, VisrCategory.BuildingEnemy, VisrCategory.BuildingNeutral)
                        : VisrCategory.Static;
                }

                TargetEntry entry = BuildEntry(renderer, category, groupRadius, onlyMeshRenderer: true, isTerrainSurface: isTerrain);
                if (entry == null)
                {
                    skippedUnsupported++;
                    continue;
                }

                _statics.Add(entry);
                _staticRegistered.Add(renderer);
                if (ownerAirbase != null)
                {
                    _airbaseStructures.Add(new AirbaseStructure
                    {
                        Entry = entry,
                        Airbase = ownerAirbase,
                    });
                    airbaseProps++;
                }

                if (isTerrain)
                    _terrainCount++;
                else
                    _staticCount++;
            }

            _staticCandidates.Clear();
            _rendererSet.Clear();
            _staticRadiusCache.Clear();
            _lodGroupCache.Clear();

            Log.Always(string.Format(
                "Static scan '{0}': {1} terrain, {2} props ({3} airbase); skipped {4} water, {5} small, {6} no-collider, {7} layer ({8} ignored-scene), {9} unit-owned, {10} unsupported. layer-skips: {11}. seaY={12:F1}.",
                MapName, _terrainCount, _staticCount, airbaseProps, skippedWater, skippedSmall, skippedNoCollider,
                skippedLayers, ignoredScene, skippedUnits, skippedUnsupported,
                FormatLayerSkips(layerSkips), Datum.LocalSeaY));
        }

        private void CollectSceneStaticRenderers(MapSettings map)
        {
            _rendererSet.Clear();
            _staticCandidates.Clear();

            AddStaticHierarchy(map.transform);

            int sceneCount = SceneManager.sceneCount;
            for (int s = 0; s < sceneCount; s++)
            {
                Scene scene = SceneManager.GetSceneAt(s);
                if (!scene.isLoaded)
                    continue;

                GameObject[] roots = scene.GetRootGameObjects();
                for (int r = 0; r < roots.Length; r++)
                {
                    GameObject root = roots[r];
                    if (root != null)
                        AddStaticHierarchy(root.transform);
                }
            }
        }

        private void AddStaticHierarchy(Transform root)
        {
            try
            {
                MeshRenderer[] found = root.GetComponentsInChildren<MeshRenderer>(true);
                for (int i = 0; i < found.Length; i++)
                {
                    MeshRenderer renderer = found[i];
                    if (renderer != null && _rendererSet.Add(renderer))
                        _staticCandidates.Add(renderer);
                }
            }
            catch (Exception e)
            {
                Log.Warn("Static hierarchy scan warning: " + e.Message);
            }
        }

        private static int CountSceneMeshRenderers()
        {
            int count = 0;
            int sceneCount = SceneManager.sceneCount;
            for (int s = 0; s < sceneCount; s++)
            {
                Scene scene = SceneManager.GetSceneAt(s);
                if (!scene.isLoaded)
                    continue;

                GameObject[] roots = scene.GetRootGameObjects();
                for (int r = 0; r < roots.Length; r++)
                {
                    GameObject root = roots[r];
                    if (root != null)
                        count += root.GetComponentsInChildren<MeshRenderer>(true).Length;
                }
            }

            return count;
        }

        private bool IsIgnoredSceneTransform(Transform t)
        {
            if (t == null)
                return true;

            if (t.GetComponentInParent<CloudLayer>() != null ||
                t.GetComponentInParent<DetailRenderer>() != null ||
                t.GetComponentInParent<CameraStateManager>() != null ||
                t.GetComponentInParent<TerrainHeightMapBlocker>() != null)
            {
                return true;
            }

            if (_level != null)
            {
                if (IsChildOf(t, _level.starfield) ||
                    IsChildOf(t, _level.sunObject) ||
                    IsChildOf(t, _level.moonObject) ||
                    IsChildOf(t, _level.ocean))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsChildOf(Transform candidate, GameObject root)
        {
            return root != null && candidate.IsChildOf(root.transform);
        }

        private static bool IsStaticLayer(int layer)
        {
            return layer == PhysicsLayers.Statics ||
                   layer == PhysicsLayers.Default ||
                   layer == PhysicsLayers.IgnoreCollisions ||
                   layer == PhysicsLayers.IgnoreRaycast;
        }

        private static string FormatLayerSkips(int[] counts)
        {
            StringBuilder builder = new StringBuilder();
            for (int i = 0; i < counts.Length; i++)
            {
                if (counts[i] <= 0)
                    continue;

                if (builder.Length > 0)
                    builder.Append(", ");

                string name = LayerMask.LayerToName(i);
                builder.Append(string.IsNullOrEmpty(name) ? "Layer" + i : name);
                builder.Append('=');
                builder.Append(counts[i]);
            }

            return builder.Length > 0 ? builder.ToString() : "none";
        }

        private static bool HasStructureCollider(MeshRenderer renderer)
        {
            if (renderer.GetComponentInParent<Collider>() != null ||
                renderer.GetComponentInChildren<Collider>(true) != null)
            {
                return true;
            }

            Component structureRoot = FindStructureRoot(renderer);
            if (structureRoot != null)
                return true;

            Transform parent = renderer.transform.parent;
            return parent != null && parent.GetComponentInChildren<Collider>(true) != null;
        }

        private static Component FindStructureRoot(Renderer renderer)
        {
            MapBuilding mapBuilding = renderer.GetComponentInParent<MapBuilding>();
            if (mapBuilding != null)
                return mapBuilding;

            Hangar hangar = renderer.GetComponentInParent<Hangar>();
            if (hangar != null)
                return hangar;

            return renderer.GetComponentInParent<LODGroup>();
        }

        private float ComputeStaticGroupRadius(Renderer renderer, float selfExtent)
        {
            Component root = FindStructureRoot(renderer);
            if (root == null)
                return selfExtent;

            if (_staticRadiusCache.TryGetValue(root, out float cached))
                return cached;

            float radius = ComputeGroupRadius(root.transform, selfExtent);
            _staticRadiusCache[root] = radius;
            return radius;
        }

        private static float EstimateExtentMagnitude(Renderer renderer)
        {
            if (renderer.enabled && renderer.gameObject.activeInHierarchy)
            {
                Vector3 liveExtents = renderer.bounds.extents;
                if (liveExtents.sqrMagnitude > 0.0001f)
                    return liveExtents.magnitude;
            }

            if (renderer is MeshRenderer && !renderer.isPartOfStaticBatch)
            {
                MeshFilter filter = renderer.GetComponent<MeshFilter>();
                if (filter != null && filter.sharedMesh != null)
                {
                    Vector3 scaled = Vector3.Scale(filter.sharedMesh.bounds.extents, renderer.transform.lossyScale);
                    return scaled.magnitude;
                }
            }
            else if (renderer is SkinnedMeshRenderer skinned && skinned.sharedMesh != null)
            {
                Vector3 scaled = Vector3.Scale(skinned.sharedMesh.bounds.extents, renderer.transform.lossyScale);
                return scaled.magnitude;
            }

            return renderer.bounds.extents.magnitude;
        }

        private static float ComputeGroupRadius(Transform root, float minRadius)
        {
            if (root == null)
                return minRadius;

            Bounds combined = default;
            bool hasBounds = false;

            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r == null || (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)))
                    continue;

                if (!r.enabled || !r.gameObject.activeInHierarchy)
                    continue;

                Bounds b = r.bounds;
                if (b.extents.sqrMagnitude <= 0.0001f)
                    continue;

                if (!hasBounds)
                {
                    combined = b;
                    hasBounds = true;
                }
                else
                {
                    combined.Encapsulate(b);
                }
            }

            if (hasBounds)
                return Mathf.Max(minRadius, combined.extents.magnitude);

            float maxExtent = minRadius;
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer r = renderers[i];
                if (r != null)
                    maxExtent = Mathf.Max(maxExtent, EstimateExtentMagnitude(r));
            }

            return maxExtent;
        }

        private bool TryResolveTerrainMaterial()
        {
            if (_terrainMaterialResolved)
                return _terrainMaterial != null;

            try
            {
                GameAssets assets = GameAssets.i;
                if (assets != null)
                    _terrainMaterial = assets.terrainMaterial;
            }
            catch
            {
                // GameAssets not loaded yet.
            }

            if (_terrainMaterial != null)
            {
                _terrainMaterialResolved = true;
                return true;
            }

            return false;
        }

        private bool IsTerrain(MeshRenderer renderer)
        {
            if (_terrainMaterial == null)
                return false;

            MeshCollider collider = renderer.GetComponent<MeshCollider>();
            if (collider == null)
                collider = renderer.GetComponentInParent<MeshCollider>();

            return collider != null && collider.sharedMaterial == _terrainMaterial;
        }

        private TargetEntry BuildEntry(
            Renderer renderer,
            VisrCategory category,
            float groupRadius,
            bool onlyMeshRenderer,
            bool isTerrainSurface = false,
            Unit ownerUnit = null)
        {
            if (onlyMeshRenderer && !(renderer is MeshRenderer))
                return null;

            SolidPart[] parts = TargetBuilder.BuildParts(renderer, _classifier);
            if (parts == null || parts.Length == 0)
                return null;

            Transform tf = renderer.transform;
            Vector3 localCenter = Vector3.zero;
            float boundingRadius = 0f;
            Vector3 staticCenter = Vector3.zero;
            bool hasStaticCenter = false;
            bool useLiveBounds = renderer.isPartOfStaticBatch || !(renderer is MeshRenderer);

            if (!useLiveBounds)
            {
                MeshFilter filter = renderer.GetComponent<MeshFilter>();
                if (filter != null && filter.sharedMesh != null)
                {
                    Bounds meshBounds = filter.sharedMesh.bounds;
                    localCenter = meshBounds.center;
                    Vector3 scale = tf.lossyScale;
                    Vector3 absScale = new Vector3(Mathf.Abs(scale.x), Mathf.Abs(scale.y), Mathf.Abs(scale.z));
                    boundingRadius = Vector3.Scale(meshBounds.extents, absScale).magnitude;

                    if (ownerUnit == null)
                    {
                        hasStaticCenter = true;
                        staticCenter = tf.TransformPoint(localCenter);
                    }
                }
                else
                {
                    useLiveBounds = true;
                }
            }

            if (useLiveBounds && ownerUnit == null && renderer.enabled && renderer.gameObject.activeInHierarchy)
            {
                Bounds b = renderer.bounds;
                if (b.extents.sqrMagnitude > 0.0001f)
                {
                    hasStaticCenter = true;
                    staticCenter = b.center;
                    boundingRadius = b.extents.magnitude;
                    useLiveBounds = false;
                }
            }

            LodBinding lod = ResolveLodBinding(renderer, out bool hasLodGroup);
            return new TargetEntry
            {
                Renderer = renderer,
                Transform = tf,
                LayerBit = 1 << renderer.gameObject.layer,
                Category = category,
                Parts = parts,
                LocalCenter = localCenter,
                BoundingRadius = boundingRadius,
                StaticCenter = staticCenter,
                HasStaticCenter = hasStaticCenter,
                UseLiveBounds = useLiveBounds,
                GroupRadius = groupRadius,
                Lod = lod,
                HasUnboundLodGroup = hasLodGroup && lod.Info == null,
                OwnerUnit = ownerUnit,
                IsTerrainSurface = isTerrainSurface,
            };
        }

        private LodBinding ResolveLodBinding(Renderer renderer, out bool hasLodGroup)
        {
            LODGroup group = renderer.GetComponentInParent<LODGroup>();
            hasLodGroup = group != null;
            if (group == null)
                return default;

            if (!_lodGroupCache.TryGetValue(group, out LodGroupInfo info))
            {
                info = BuildLodGroupInfo(group);
                _lodGroupCache[group] = info;
            }

            if (info == null || info.LodRenderers == null)
                return default;

            uint mask = 0u;
            int maxBits = Math.Min(info.LodRenderers.Length, 32);
            for (int level = 0; level < maxBits; level++)
            {
                Renderer[] lodRenderers = info.LodRenderers[level];
                if (lodRenderers == null)
                    continue;

                for (int i = 0; i < lodRenderers.Length; i++)
                {
                    if (lodRenderers[i] == renderer)
                    {
                        mask |= 1u << level;
                        break;
                    }
                }
            }

            return mask != 0u
                ? new LodBinding { Info = info, LodMask = mask }
                : default;
        }

        private static LodGroupInfo BuildLodGroupInfo(LODGroup group)
        {
            LOD[] lods = group.GetLODs();
            if (lods == null || lods.Length == 0)
                return null;

            float[] heights = new float[lods.Length];
            Renderer[][] renderers = new Renderer[lods.Length][];
            for (int i = 0; i < lods.Length; i++)
            {
                heights[i] = lods[i].screenRelativeTransitionHeight;
                renderers[i] = lods[i].renderers;
            }

            Transform tf = group.transform;
            Vector3 scale = tf.lossyScale;
            float maxScale = Mathf.Max(Mathf.Abs(scale.x), Mathf.Max(Mathf.Abs(scale.y), Mathf.Abs(scale.z)));

            return new LodGroupInfo
            {
                Group = group,
                Transform = tf,
                LocalReferencePoint = group.localReferencePoint,
                BaseSize = group.size * maxScale,
                TransitionHeights = heights,
                LodRenderers = renderers,
            };
        }

        private void ClearStatics()
        {
            _statics.Clear();
            _staticRegistered.Clear();
            _airbaseStructures.Clear();
            _terrainCount = 0;
            _staticCount = 0;
        }

        private void RefreshAirbases()
        {
            _airbases.Clear();
            try
            {
                Airbase[] found = UnityEngine.Object.FindObjectsOfType<Airbase>(true);
                for (int i = 0; i < found.Length; i++)
                {
                    if (found[i] != null)
                        _airbases.Add(found[i]);
                }
            }
            catch
            {
                // Scene may be unloading.
            }
        }

        private Airbase ResolveStaticAirbase(MeshRenderer renderer)
        {
            Hangar hangar = renderer.GetComponentInParent<Hangar>();
            if (hangar != null && hangar.parentAirbase != null)
                return hangar.parentAirbase;

            Airbase direct = renderer.GetComponentInParent<Airbase>();
            bool isFacilityComponent =
                hangar != null ||
                renderer.GetComponentInParent<UnitStorage>() != null ||
                renderer.GetComponentInParent<WarheadStorage>() != null ||
                renderer.GetComponentInParent<Factory>() != null;

            if (direct != null)
            {
                if (isFacilityComponent || !IsFlatPavement(renderer))
                    return direct;
                return null;
            }

            // Do not pull standalone city/terrain MapBuildings inside an airbase's radius
            // into the airbase category; only detached facility components use proximity.
            if (!isFacilityComponent)
                return null;

            Vector3 pos = renderer.transform.position;
            Airbase closest = null;
            float bestDistSq = float.MaxValue;
            for (int i = 0; i < _airbases.Count; i++)
            {
                Airbase airbase = _airbases[i];
                if (airbase == null)
                    continue;

                float radius = airbase.GetRadius();
                if (radius <= 0f)
                    continue;

                Vector3 center = airbase.center != null ? airbase.center.position : airbase.transform.position;
                float distSq = (pos - center).sqrMagnitude;
                if (distSq <= radius * radius && distSq < bestDistSq)
                {
                    bestDistSq = distSq;
                    closest = airbase;
                }
            }

            return closest;
        }

        private static bool IsFlatPavement(MeshRenderer renderer)
        {
            Vector3 size = EstimateBoundsSize(renderer);
            if (size.sqrMagnitude <= 0.0001f)
                return false;

            float horiz = Mathf.Max(size.x, size.z);
            return size.y < 0.75f || (size.y < 1.8f && horiz > 10f);
        }

        private static Vector3 EstimateBoundsSize(Renderer renderer)
        {
            if (renderer.enabled && renderer.gameObject.activeInHierarchy)
            {
                Vector3 liveSize = renderer.bounds.size;
                if (liveSize.sqrMagnitude > 0.0001f)
                    return liveSize;
            }

            if (renderer is MeshRenderer && !renderer.isPartOfStaticBatch)
            {
                MeshFilter filter = renderer.GetComponent<MeshFilter>();
                if (filter != null && filter.sharedMesh != null)
                    return Vector3.Scale(filter.sharedMesh.bounds.size, renderer.transform.lossyScale);
            }

            return renderer.bounds.size;
        }

        // ------------------------------------------------------------------
        // Unit refresh
        // ------------------------------------------------------------------

        internal void RefreshNow()
        {
            _nextUnitRefresh = 0f;
            _nextHiddenUnitScan = 0f;
            ResolveScene();
            RefreshUnits(Time.unscaledTime);
        }

        private void RefreshUnits(float now)
        {
            _localFaction = FactionResolver.GetLocalFaction();
            _seenUnits.Clear();
            _lodGroupCache.Clear();

            if (now >= _nextHiddenUnitScan)
            {
                _nextHiddenUnitScan = now + HiddenUnitScanInterval;
                RefreshAirbases();
                RefreshExtraUnits();
            }

            for (int i = 0; i < _airbaseStructures.Count; i++)
            {
                AirbaseStructure structure = _airbaseStructures[i];
                if (structure.Entry != null && structure.Airbase != null)
                    structure.Entry.Category = FactionResolver.ResolveAirbase(structure.Airbase, _localFaction,
                        VisrCategory.BuildingFriendly, VisrCategory.BuildingEnemy, VisrCategory.BuildingNeutral);
            }

            List<Unit> allUnits;
            try
            {
                allUnits = UnitRegistry.allUnits;
            }
            catch
            {
                allUnits = null;
            }

            ProcessUnitList(allUnits);
            ProcessUnitList(_extraUnits);
            _lodGroupCache.Clear();

            _removeUnits.Clear();
            foreach (KeyValuePair<Unit, UnitGroup> pair in _unitGroups)
            {
                if (pair.Key == null || !_seenUnits.Contains(pair.Key))
                    _removeUnits.Add(pair.Key);
            }

            for (int i = 0; i < _removeUnits.Count; i++)
                _unitGroups.Remove(_removeUnits[i]);

            _units.Clear();
            _unitRegistered.Clear();
            foreach (UnitGroup group in _unitGroups.Values)
            {
                for (int i = 0; i < group.Entries.Length; i++)
                {
                    TargetEntry entry = group.Entries[i];
                    if (entry.Renderer != null)
                    {
                        _units.Add(entry);
                        _unitRegistered.Add(entry.Renderer);
                    }
                }
            }
        }

        private void ProcessUnitList(List<Unit> list)
        {
            if (list == null)
                return;

            for (int i = 0; i < list.Count; i++)
            {
                Unit unit = list[i];
                if (!IsValidUnit(unit))
                    continue;
                if (!_seenUnits.Add(unit))
                    continue;
                if (!TryResolveCategory(unit, out VisrCategory category))
                    continue;

                if (_unitGroups.TryGetValue(unit, out UnitGroup group))
                {
                    SetCategory(group, category);

                    int signature = ComputeUnitSignature(unit);
                    if (group.Signature != signature)
                    {
                        group.Signature = signature;
                        RebuildUnit(unit, group, category);
                    }
                }
                else
                {
                    group = BuildUnitGroup(unit, category);
                    _unitGroups.Add(unit, group);
                }
            }
        }

        private void RefreshExtraUnits()
        {
            _extraUnits.Clear();

            try
            {
                // Buildings with hideOnMap=true and Scenery structures never enter UnitRegistry.allUnits.
                Building[] buildings = UnityEngine.Object.FindObjectsOfType<Building>(true);
                for (int i = 0; i < buildings.Length; i++)
                {
                    if (buildings[i] != null)
                        _extraUnits.Add(buildings[i]);
                }

                Scenery[] scenery = UnityEngine.Object.FindObjectsOfType<Scenery>(true);
                for (int i = 0; i < scenery.Length; i++)
                {
                    if (scenery[i] != null)
                        _extraUnits.Add(scenery[i]);
                }

                Container[] containers = UnityEngine.Object.FindObjectsOfType<Container>(true);
                for (int i = 0; i < containers.Length; i++)
                {
                    if (containers[i] != null)
                        _extraUnits.Add(containers[i]);
                }
            }
            catch
            {
                // Scene may be unloading.
            }
        }

        private static bool IsValidUnit(Unit unit)
        {
            if (unit == null || unit.disabled)
                return false;

            if (!unit.gameObject.activeInHierarchy)
                return false;

            if (unit is Observer || unit is PilotDismounted)
                return false;

            return true;
        }

        private bool TryResolveCategory(Unit unit, out VisrCategory category)
        {
            if (unit is Scenery)
            {
                // Scenery stays terrain-like: it is part of the ground clutter, not
                // an independent building silhouette.
                category = VisrCategory.Terrain;
                return true;
            }

            if (unit is Container)
            {
                // Cargo/supply containers are visible world objects but have no
                // faction channel; use the static category so they get a mask entry.
                category = VisrCategory.Static;
                return true;
            }

            if (unit is Building)
            {
                category = FactionResolver.Resolve(unit, _localFaction, _airbases,
                    VisrCategory.BuildingFriendly, VisrCategory.BuildingEnemy, VisrCategory.BuildingNeutral);
                return true;
            }

            if (unit is Aircraft || unit is Missile || unit is Ship || unit is GroundVehicle)
            {
                category = FactionResolver.Resolve(unit, _localFaction, _airbases,
                    VisrCategory.UnitFriendly, VisrCategory.UnitEnemy, VisrCategory.UnitNeutral);
                return true;
            }

            category = VisrCategory.None;
            return false;
        }

        private UnitGroup BuildUnitGroup(Unit unit, VisrCategory category)
        {
            _rendererSet.Clear();
            _rendererList.Clear();

            CollectRenderers(unit.transform, unit, _rendererList);

            List<UnitPart> parts = unit.partLookup;
            if (parts != null)
            {
                for (int i = 0; i < parts.Count; i++)
                {
                    UnitPart part = parts[i];
                    if (part != null)
                        CollectRenderers(part.transform, unit, _rendererList);
                }
            }

            List<WeaponStation> stations = unit.weaponStations;
            if (stations != null)
            {
                for (int i = 0; i < stations.Count; i++)
                {
                    WeaponStation station = stations[i];
                    if (station == null)
                        continue;

                    List<Weapon> weapons = station.Weapons;
                    if (weapons != null)
                    {
                        for (int w = 0; w < weapons.Count; w++)
                        {
                            Weapon weapon = weapons[w];
                            if (weapon != null && (weapon.attachedUnit == null || weapon.attachedUnit == unit))
                                CollectRenderers(weapon.transform, unit, _rendererList);
                        }
                    }

                    List<Turret> turrets = station.Turrets;
                    if (turrets != null)
                    {
                        for (int t = 0; t < turrets.Count; t++)
                        {
                            Turret turret = turrets[t];
                            if (turret != null)
                                CollectRenderers(turret.transform, unit, _rendererList);
                        }
                    }
                }
            }

            if (unit.radar != null)
                CollectRenderers(unit.radar.transform, unit, _rendererList);

            if (unit is Aircraft aircraft && aircraft.weaponManager != null)
            {
                HardpointSet[] sets = aircraft.weaponManager.hardpointSets;
                if (sets != null)
                {
                    for (int s = 0; s < sets.Length; s++)
                    {
                        HardpointSet set = sets[s];
                        if (set == null || set.hardpoints == null)
                            continue;

                        for (int h = 0; h < set.hardpoints.Count; h++)
                        {
                            Hardpoint hardpoint = set.hardpoints[h];
                            if (hardpoint == null)
                                continue;

                            if (hardpoint.transform != null)
                                CollectRenderers(hardpoint.transform, unit, _rendererList);

                            AddSingleRenderer(hardpoint.Pylon, unit, _rendererList);
                            AddSingleRenderer(hardpoint.Plug, unit, _rendererList);
                        }
                    }
                }
            }

            float groupRadius = ComputeUnitGroupRadius(unit, _rendererList);
            if (unit is Scenery && groupRadius < VisrTuning.MinPropSize)
            {
                return new UnitGroup
                {
                    Unit = unit,
                    Entries = Array.Empty<TargetEntry>(),
                    Signature = ComputeUnitSignature(unit),
                };
            }

            List<TargetEntry> entries = new List<TargetEntry>(_rendererList.Count);
            for (int i = 0; i < _rendererList.Count; i++)
            {
                TargetEntry entry = BuildEntry(
                    _rendererList[i],
                    category,
                    groupRadius,
                    onlyMeshRenderer: false,
                    isTerrainSurface: false,
                    ownerUnit: unit);
                if (entry != null)
                    entries.Add(entry);
            }

            return new UnitGroup
            {
                Unit = unit,
                Entries = entries.ToArray(),
                Signature = ComputeUnitSignature(unit),
            };
        }

        private void RebuildUnit(Unit unit, UnitGroup group, VisrCategory category)
        {
            UnitGroup rebuilt = BuildUnitGroup(unit, category);
            group.Entries = rebuilt.Entries;
            group.Signature = rebuilt.Signature;
        }

        private void CollectRenderers(Transform root, Unit owner, List<Renderer> output)
        {
            if (root == null)
                return;

            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
                AddSingleRenderer(renderers[i], owner, output);
        }

        private void AddSingleRenderer(Renderer renderer, Unit owner, List<Renderer> output)
        {
            if (renderer == null)
                return;

            if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer))
                return;

            if (IsNonWorldUnitLayer(renderer.gameObject.layer))
                return;

            Unit parentUnit = renderer.GetComponentInParent<Unit>();
            if (parentUnit != null && parentUnit != owner)
                return;

            if (renderer.sharedMaterials.Length == 0)
                return;

            if (!_rendererSet.Add(renderer))
                return;

            output.Add(renderer);
        }

        private static bool IsNonWorldUnitLayer(int layer)
        {
            return layer == PhysicsLayers.Cockpit ||
                   layer == PhysicsLayers.Water ||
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

        private static float ComputeUnitGroupRadius(Unit unit, List<Renderer> renderers)
        {
            float maxExtent = unit != null && unit.maxRadius > 0f ? unit.maxRadius : 0f;
            for (int i = 0; i < renderers.Count; i++)
            {
                Renderer r = renderers[i];
                if (r != null)
                    maxExtent = Mathf.Max(maxExtent, EstimateExtentMagnitude(r));
            }

            return maxExtent;
        }

        private static int ComputeUnitSignature(Unit unit)
        {
            if (unit is Scenery || unit is Building)
                return 0;

            unchecked
            {
                int hash = 17;
                try
                {
                    List<UnitPart> parts = unit.partLookup;
                    if (parts != null)
                    {
                        hash = (hash * 397) ^ parts.Count;
                        for (int i = 0; i < parts.Count; i++)
                        {
                            UnitPart part = parts[i];
                            if (part == null)
                            {
                                hash = (hash * 397) ^ 1;
                                continue;
                            }

                            hash = (hash * 397) ^ part.GetInstanceID();
                            hash = (hash * 397) ^ (part.IsDetached() ? 2 : 1);
                            hash = (hash * 397) ^ (part.gameObject.activeInHierarchy ? 7 : 3);
                        }
                    }

                    List<WeaponStation> stations = unit.weaponStations;
                    if (stations != null)
                    {
                        hash = (hash * 397) ^ stations.Count;
                        for (int i = 0; i < stations.Count; i++)
                        {
                            WeaponStation station = stations[i];
                            if (station == null)
                                continue;

                            if (station.Weapons != null)
                            {
                                hash = (hash * 397) ^ station.Weapons.Count;
                                for (int w = 0; w < station.Weapons.Count; w++)
                                {
                                    Weapon weapon = station.Weapons[w];
                                    hash = (hash * 397) ^ (weapon != null ? weapon.GetInstanceID() : 0);
                                }
                            }

                            if (station.Turrets != null)
                            {
                                hash = (hash * 397) ^ station.Turrets.Count;
                                for (int t = 0; t < station.Turrets.Count; t++)
                                {
                                    Turret turret = station.Turrets[t];
                                    hash = (hash * 397) ^ (turret != null ? turret.GetInstanceID() : 0);
                                }
                            }
                        }
                    }

                    if (unit is Aircraft aircraft && aircraft.weaponManager != null)
                    {
                        HardpointSet[] sets = aircraft.weaponManager.hardpointSets;
                        if (sets != null)
                        {
                            hash = (hash * 397) ^ sets.Length;
                            for (int s = 0; s < sets.Length; s++)
                            {
                                HardpointSet set = sets[s];
                                if (set == null || set.hardpoints == null)
                                    continue;

                                for (int h = 0; h < set.hardpoints.Count; h++)
                                {
                                    Hardpoint hardpoint = set.hardpoints[h];
                                    if (hardpoint == null)
                                        continue;

                                    if (hardpoint.transform != null)
                                    {
                                        int childCount = hardpoint.transform.childCount;
                                        hash = (hash * 397) ^ childCount;
                                        for (int c = 0; c < childCount; c++)
                                        {
                                            Transform child = hardpoint.transform.GetChild(c);
                                            if (child != null)
                                            {
                                                hash = (hash * 397) ^ child.GetInstanceID();
                                                hash = (hash * 397) ^ (child.gameObject.activeSelf ? 11 : 13);
                                            }
                                        }
                                    }

                                    if (hardpoint.Pylon != null)
                                        hash = (hash * 397) ^ (hardpoint.Pylon.enabled ? 3 : 1);
                                    if (hardpoint.Plug != null)
                                        hash = (hash * 397) ^ (hardpoint.Plug.enabled ? 5 : 2);
                                }
                            }
                        }
                    }
                }
                catch
                {
                    // Unit or subcomponents may be partially torn down.
                }

                return hash;
            }
        }

        private static void SetCategory(UnitGroup group, VisrCategory category)
        {
            for (int i = 0; i < group.Entries.Length; i++)
                group.Entries[i].Category = category;
        }

        private void ClearUnits()
        {
            _unitGroups.Clear();
            _units.Clear();
            _unitRegistered.Clear();
            _extraUnits.Clear();
            _rendererSet.Clear();
            _rendererList.Clear();
            _lodGroupCache.Clear();
        }

        internal void Dispose()
        {
            ClearStatics();
            ClearUnits();
            _classifier.Clear();
        }
    }
}
