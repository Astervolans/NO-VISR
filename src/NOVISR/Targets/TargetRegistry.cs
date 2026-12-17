using System;
using System.Collections.Generic;
using System.Text;
using NuclearOption.Effects;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using NOVISR.Core;
using NOVISR.Rendering;

namespace NOVISR.Targets
{
    internal sealed class UnitGroup
    {
        internal Unit Unit;
        internal Transform Transform;
        internal float BoundRadius;
        internal bool IsStaticUnit;
        internal bool CanSubpixelCull;
        internal Vector3 StaticPosition;
        internal bool SharesMapOrigin;
        internal VisrCategory Category;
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
        private const float HiddenUnitScanInterval = 10.0f;
        private const float BuildingScanInterval = 20.0f;
        private const float ContainerScanInterval = 30.0f;
        private const float SceneryScanInterval = 60.0f;
        private const int StaticRuntimeValidationPerFrame = 64;
        private const float BuildingAirbaseCacheLifetime = 5.0f;
        private const float PostLoadVerifyDelay = 2.5f;
        private const double UnitRefreshBudgetMs = 0.35;

        private struct BuildingAirbaseCache
        {
            internal Airbase Airbase;
            internal float NextResolve;
        }

        private readonly SolidClassifier _classifier = new SolidClassifier();

        private readonly List<TargetEntry> _statics = new List<TargetEntry>(2048);
        private readonly List<TargetEntry> _units = new List<TargetEntry>(512);
        private readonly HashSet<Renderer> _staticRegistered = new HashSet<Renderer>(2048);
        private readonly HashSet<Renderer> _unitRegistered = new HashSet<Renderer>(512);
        private readonly Dictionary<Unit, UnitGroup> _unitGroups = new Dictionary<Unit, UnitGroup>(256);
        private readonly List<UnitGroup> _unitGroupList = new List<UnitGroup>(256);
        private readonly HashSet<Unit> _seenUnits = new HashSet<Unit>();
        private readonly List<Unit> _removeUnits = new List<Unit>(32);
        private readonly List<Unit> _extraUnits = new List<Unit>(128);
        private readonly List<Unit> _cachedBuildings = new List<Unit>(256);
        private readonly List<Unit> _cachedContainers = new List<Unit>(128);
        private readonly Dictionary<Building, BuildingAirbaseCache> _buildingAirbaseCache =
            new Dictionary<Building, BuildingAirbaseCache>(256);
        private readonly List<Airbase> _airbases = new List<Airbase>(32);
        private readonly List<AirbaseStructure> _airbaseStructures = new List<AirbaseStructure>(256);
        private readonly HashSet<Renderer> _rendererSet = new HashSet<Renderer>();
        private readonly List<Renderer> _rendererList = new List<Renderer>(32);
        private readonly List<Renderer> _rendererScratch = new List<Renderer>(32);
        private readonly List<MeshRenderer> _staticCandidates = new List<MeshRenderer>(2048);
        private readonly List<MeshRenderer> _meshScratch = new List<MeshRenderer>(256);
        private readonly Dictionary<Component, float> _staticRadiusCache = new Dictionary<Component, float>(256);
        private readonly Dictionary<LODGroup, LodGroupInfo> _lodGroupCache = new Dictionary<LODGroup, LodGroupInfo>(256);
        private readonly Dictionary<Building, Airbase> _buildingToAirbase =
            new Dictionary<Building, Airbase>(256);
        private readonly Dictionary<Airbase, VisrCategory> _airbaseCategoryScratch =
            new Dictionary<Airbase, VisrCategory>(32);

        private LevelInfo _level;
        private MapSettings _map;
        private PhysicsMaterial _terrainMaterial;
        private bool _terrainMaterialResolved;
        private Faction _localFaction;
        private FactionHQ _localHq;
        private float _nextUnitRefresh;
        private float _nextHiddenUnitScan;
        private float _nextBuildingScan;
        private float _nextContainerScan;
        private float _nextSceneryScan;
        private float _nextTerrainRetry;
        private float _postLoadVerifyAt = -1f;
        private int _lastMapRendererCount;
        private int _terrainCount;
        private int _staticCount;
        private Transform _originAnchor;
        private Vector3 _originAnchorPos;
        private bool _sceneryScanned;
        private readonly List<Unit> _cachedScenery = new List<Unit>(256);
        private int _staticVersion;
        private int _unitGroupVersion;
        private int _staticUnitVersion;
        private bool _unitGroupListDirty = true;
        private int _staticValidationCursor;

        private readonly List<Unit> _refreshUnits = new List<Unit>(1024);
        private readonly HashSet<Unit> _refreshQueued = new HashSet<Unit>();
        private int _refreshCursor;
        private bool _refreshCycleRunning;
        private readonly List<TargetEntry> _fallbackStatics = new List<TargetEntry>(256);
        private readonly int[] _drawRenderersGroupCounts = new int[StaticDrawRenderers.GroupCount];
        private int _staticDrawRenderersCount;
        private int _staticDrawFallbackCount;
        private int _staticDrawFallbackMixedMaterial;
        private int _staticDrawFallbackStaticBatch;
        private int _staticDrawFallbackCullMixed;
        private int _staticDrawFallbackLodGroup;
        private int _staticDrawFallbackUnboundLod;
        private int _staticDrawFallbackUnsupportedShader;
        private int _staticDrawFallbackLayerMask;
        private int _staticDrawFallbackOther;
        private uint _drawRenderersActiveGroupMask;

        internal WaterSource Water { get; } = new WaterSource();
        internal SolidClassifier Classifier => _classifier;

        internal Transform OriginAnchor => _originAnchor;
        internal Vector3 OriginAnchorPosition => _originAnchorPos;
        internal int StaticVersion => _staticVersion;
        internal int UnitGroupVersion => _unitGroupVersion;
        internal int StaticUnitVersion => _staticUnitVersion;

        internal IReadOnlyList<TargetEntry> Statics => _statics;
        internal IReadOnlyList<TargetEntry> FallbackStatics => _fallbackStatics;
        internal IReadOnlyList<TargetEntry> Units => _units;
        internal IReadOnlyList<UnitGroup> UnitGroups => _unitGroupList;
        internal int StaticDrawRenderersCount => _staticDrawRenderersCount;
        internal int StaticDrawFallbackCount => _staticDrawFallbackCount;
        internal uint DrawRenderersActiveGroupMask => _drawRenderersActiveGroupMask;

        internal bool IsRegisteredRenderer(Renderer renderer)
        {
            return renderer != null && (_staticRegistered.Contains(renderer) || _unitRegistered.Contains(renderer));
        }

#if NOVISR_DEV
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
                Renderer[] renderers = UnityEngine.Object.FindObjectsByType<Renderer>(
                    FindObjectsInactive.Include, FindObjectsSortMode.None);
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

        /// <summary>
        /// Manual diagnostic dump: every unit the registry knows about (plus every
        /// unit outside the registry), sorted by distance from the camera. For each
        /// unit it reports registry membership, LOD levels, entry/part counts and
        /// any renderer with solid materials that never made it into the registry.
        /// </summary>
        internal string BuildUnitDump(Camera camera, MaskReadback maskReadback)
        {
            Vector3 cameraPosition = camera != null ? camera.transform.position : Vector3.zero;
            Plane[] planes = camera != null ? GeometryUtility.CalculateFrustumPlanes(camera) : null;
            int cullingMask = camera != null ? camera.cullingMask : ~0;
            Unit hiddenCockpitUnit = ResolveCockpitHiddenUnit();

            List<Unit> units = new List<Unit>(_unitGroups.Count + _extraUnits.Count + 64);
            HashSet<Unit> seen = new HashSet<Unit>();

            try
            {
                List<Unit> all = UnitRegistry.allUnits;
                if (all != null)
                {
                    for (int i = 0; i < all.Count; i++)
                    {
                        Unit unit = all[i];
                        if (unit != null && seen.Add(unit))
                            units.Add(unit);
                    }
                }
            }
            catch
            {
                // UnitRegistry not ready.
            }

            for (int i = 0; i < _extraUnits.Count; i++)
            {
                Unit unit = _extraUnits[i];
                if (unit != null && seen.Add(unit))
                    units.Add(unit);
            }

            foreach (KeyValuePair<Unit, UnitGroup> pair in _unitGroups)
            {
                Unit unit = pair.Key;
                if (unit != null && seen.Add(unit))
                    units.Add(unit);
            }

            List<UnitDumpEntry> rows = new List<UnitDumpEntry>(units.Count);
            for (int i = 0; i < units.Count; i++)
            {
                Unit unit = units[i];
                try
                {
                    rows.Add(BuildUnitDumpEntry(unit, camera, cameraPosition, planes, cullingMask, hiddenCockpitUnit, maskReadback));
                }
                catch (Exception e)
                {
                    rows.Add(new UnitDumpEntry
                    {
                        Distance = 0f,
                        Line = "ERROR unit='" + (unit != null ? unit.name : "?") + "' " + e.GetType().Name + ": " + e.Message,
                        Details = null,
                        Registered = false,
                        HasGap = true,
                    });
                }
            }
            rows.Sort((a, b) => a.Distance.CompareTo(b.Distance));

            StringBuilder builder = new StringBuilder(128 * 1024);
            builder.AppendLine("NO-VISR unit dump " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            builder.AppendLine(string.Format(
                "camera pos=({0:F1}, {1:F1}, {2:F1}) fov={3:F1} far={4:F0}; units={5}; maskReadback={6}",
                cameraPosition.x, cameraPosition.y, cameraPosition.z,
                camera != null ? camera.fieldOfView : 0f,
                camera != null ? camera.farClipPlane : 0f,
                rows.Count,
                maskReadback != null ? "ok" : "unavailable"));
            if (maskReadback != null)
            {
                builder.AppendLine("maskHistogram: " + maskReadback.FormatHistogram());
                builder.AppendLine("maskBounds: " + maskReadback.FormatBounds((int)VisrCategory.UnitAirFriendly) + " | " +
                                   maskReadback.FormatBounds((int)VisrCategory.UnitSeaFriendly) + " | " +
                                   maskReadback.FormatBounds((int)VisrCategory.Water) + " | " +
                                   maskReadback.FormatBounds((int)VisrCategory.Terrain));
            }

            builder.AppendLine("columns: d=distance(m) type 'name' cat=category dis=disabled act=activeInHierarchy valid=registry-valid reg=registered entries=entries parts=solid submeshes act=active entries en=enabled entries frustum=in-frustum entries forceOff=forceRenderingOff entries batched=parts sent to mask batch layer=layer in camera mask cockpit=hidden as cockpit self screen=unit centre on screen uv=viewport position lod=groups/levels/registered levels/enabled levels unreg=solid unregistered renderers mask=(max sample at part centres, flipped uv)");
            builder.AppendLine();

            int registeredCount = 0;
            int gapCount = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Registered)
                    registeredCount++;
                if (rows[i].HasGap)
                    gapCount++;
                builder.AppendLine(rows[i].Line);
                if (!string.IsNullOrEmpty(rows[i].Details))
                    builder.AppendLine(rows[i].Details);
            }

            builder.AppendLine();
            builder.AppendLine(string.Format(
                "summary: {0} units, {1} registered, {2} with gaps (no entries, invalid category, or solid unregistered renderers).",
                rows.Count, registeredCount, gapCount));
            return builder.ToString();
        }

        private struct UnitDumpEntry
        {
            internal float Distance;
            internal string Line;
            internal string Details;
            internal bool Registered;
            internal bool HasGap;
        }

        private UnitDumpEntry BuildUnitDumpEntry(Unit unit, Camera camera, Vector3 cameraPosition, Plane[] planes, int cullingMask, Unit hiddenCockpitUnit, MaskReadback maskReadback)
        {
            float distance = unit.transform != null
                ? (unit.transform.position - cameraPosition).magnitude
                : 0f;

            bool valid = IsValidUnit(unit);
            bool hasCategory = TryResolveCategory(unit, out VisrCategory category);
            _unitGroups.TryGetValue(unit, out UnitGroup group);
            TargetEntry[] entries = group != null ? group.Entries : Array.Empty<TargetEntry>();

            HashSet<Renderer> registeredRenderers = new HashSet<Renderer>();
            Dictionary<LodGroupInfo, uint> registeredByGroup = new Dictionary<LodGroupInfo, uint>();
            Dictionary<LodGroupInfo, uint> enabledByGroup = new Dictionary<LodGroupInfo, uint>();
            Dictionary<LodGroupInfo, int> levelsByGroup = new Dictionary<LodGroupInfo, int>();

            int parts = 0;
            int activeEntries = 0;
            int enabledEntries = 0;
            int frustumEntries = 0;
            int forceOffEntries = 0;
            bool layerVisible = true;

            for (int i = 0; i < entries.Length; i++)
            {
                TargetEntry entry = entries[i];
                if (entry == null)
                    continue;

                if (entry.Renderer != null)
                    registeredRenderers.Add(entry.Renderer);

                parts += entry.Parts != null ? entry.Parts.Length : 0;

                Renderer renderer = entry.Renderer;
                bool active = renderer != null && renderer.gameObject.activeInHierarchy;
                bool enabled = active && renderer.enabled;
                if (active)
                    activeEntries++;
                if (enabled)
                    enabledEntries++;

                if (renderer != null && renderer.forceRenderingOff)
                    forceOffEntries++;

                if ((cullingMask & entry.LayerBit) == 0)
                    layerVisible = false;

                if (planes == null || EntryInFrustum(entry, planes))
                    frustumEntries++;

                if (entry.Lod.Info == null || entry.Lod.LodMask == 0u)
                    continue;

                registeredByGroup.TryGetValue(entry.Lod.Info, out uint registeredLevels);
                registeredByGroup[entry.Lod.Info] = registeredLevels | entry.Lod.LodMask;

                if (enabled)
                {
                    enabledByGroup.TryGetValue(entry.Lod.Info, out uint enabledLevels);
                    enabledByGroup[entry.Lod.Info] = enabledLevels | entry.Lod.LodMask;
                }

                if (!levelsByGroup.ContainsKey(entry.Lod.Info))
                    levelsByGroup[entry.Lod.Info] = CountLevels(entry.Lod.Info.LodRenderers);
            }

            int levelTotal = 0;
            int registeredLevelCount = 0;
            int enabledLevelCount = 0;
            foreach (KeyValuePair<LodGroupInfo, int> pair in levelsByGroup)
            {
                levelTotal += pair.Value;
                if (registeredByGroup.TryGetValue(pair.Key, out uint registeredLevels))
                    registeredLevelCount += CountBits(registeredLevels);
                if (enabledByGroup.TryGetValue(pair.Key, out uint enabledLevels))
                    enabledLevelCount += CountBits(enabledLevels);
            }

            int unregisteredSolid = 0;
            List<string> details = null;
            if (distance <= 1000f && entries.Length > 0)
            {
                details = new List<string>(entries.Length + 8);
                int shown = Math.Min(entries.Length, 80);
                for (int i = 0; i < shown; i++)
                {
                    TargetEntry entry = entries[i];
                    if (entry == null)
                        continue;

                    bool drawn = false;
                    try
                    {
                        drawn = Plugin.Renderer != null && Plugin.Renderer.Batcher.WasDrawn(entry);
                    }
                    catch
                    {
                        // Renderer shutting down.
                    }

                    string meshKind = entry.Parts != null && entry.Parts.Length > 0 &&
                                      entry.Parts[0].Mesh == null
                        ? "direct"
                        : "mesh";

                    Vector3 scale = entry.Transform != null ? entry.Transform.lossyScale : Vector3.zero;
                    Mesh mesh = entry.Parts != null && entry.Parts.Length > 0 ? entry.Parts[0].Mesh : null;
                    int submesh = entry.Parts != null && entry.Parts.Length > 0 ? entry.Parts[0].Submesh : -1;
                    int submeshCount = mesh != null ? mesh.subMeshCount : -1;
                    int vertexCount = mesh != null ? mesh.vertexCount : -1;
                    int indexCount = -1;
                    if (mesh != null && submesh >= 0 && submesh < mesh.subMeshCount)
                        indexCount = (int)mesh.GetIndexCount(submesh);

                    details.Add(string.Format(
                        "      e{0} '{1}' lvl={2} cat={3} en={4} act={5} frust={6} draw={7} parts={8} {9} scale=({10:F2},{11:F2},{12:F2}) sub={13}/{14} v={15} i={16}",
                        i,
                        entry.Renderer != null ? entry.Renderer.gameObject.name : "?",
                        LowestSetBit(entry.Lod.LodMask),
                        entry.Category,
                        entry.Renderer != null && entry.Renderer.enabled ? 1 : 0,
                        entry.Renderer != null && entry.Renderer.gameObject.activeInHierarchy ? 1 : 0,
                        planes == null || EntryInFrustum(entry, planes) ? 1 : 0,
                        drawn ? 1 : 0,
                        entry.Parts != null ? entry.Parts.Length : 0,
                        meshKind,
                        scale.x,
                        scale.y,
                        scale.z,
                        submesh,
                        submeshCount,
                        vertexCount,
                        indexCount));
                }
            }

            try
            {
                _rendererScratch.Clear();
                unit.GetComponentsInChildren(true, _rendererScratch);
                for (int i = 0; i < _rendererScratch.Count; i++)
                {
                    Renderer renderer = _rendererScratch[i];
                    if (renderer == null)
                        continue;
                    if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer))
                        continue;

                    if (registeredRenderers.Contains(renderer) || IsRegisteredRenderer(renderer))
                        continue;

                    Material[] materials = renderer.sharedMaterials;
                    bool solid = false;
                    int materialCount = materials != null ? materials.Length : 0;
                    for (int m = 0; m < materialCount; m++)
                    {
                        if (_classifier.IsSolid(materials[m]))
                        {
                            solid = true;
                            break;
                        }
                    }

                    if (solid)
                        unregisteredSolid++;

                    if (details == null)
                        details = new List<string>(8);
                    if (details.Count < 24)
                    {
                        string layerName = LayerMask.LayerToName(renderer.gameObject.layer);
                        details.Add(string.Format(
                            "    - {0}[{1}]{2}{3}{4}{5}",
                            renderer.gameObject.name,
                            string.IsNullOrEmpty(layerName) ? renderer.gameObject.layer.ToString() : layerName,
                            solid ? " SOLID(unregistered)" : " transparent",
                            renderer.gameObject.activeInHierarchy ? string.Empty : " inactive",
                            renderer.enabled ? string.Empty : " disabled",
                            renderer.GetComponentInParent<LODGroup>() != null ? " lod" : string.Empty));
                    }
                }
            }
            catch (Exception e)
            {
                details = details ?? new List<string>(1);
                details.Add("    (renderer scan failed: " + e.Message + ")");
            }

            string name = (unit.name ?? string.Empty).Replace('\n', ' ').Replace('\r', ' ');
            int batchedParts = 0;
            try
            {
                if (Plugin.Renderer != null)
                    Plugin.Renderer.Batcher.TryGetDrawnParts(unit, out batchedParts);
            }
            catch
            {
                // Renderer may be shutting down.
            }

            bool cockpitSelf = hiddenCockpitUnit != null && hiddenCockpitUnit == unit;

            Vector3 viewport = Vector3.zero;
            bool onScreen = false;
            if (camera != null && unit.transform != null)
            {
                viewport = camera.WorldToViewportPoint(unit.transform.position);
                onScreen = viewport.z > 0f && viewport.x >= 0f && viewport.x <= 1f &&
                           viewport.y >= 0f && viewport.y <= 1f;
            }

            int maskTop = -1;
            int maskFlip = -1;
            if (maskReadback != null && camera != null)
            {
                maskTop = 0;
                maskFlip = 0;
                bool sampled = false;

                Vector3 pivot = unit.transform != null ? unit.transform.position : Vector3.zero;
                SampleUnitMask(maskReadback, camera, pivot + Vector3.up * 1.5f, ref maskTop, ref maskFlip, ref sampled);

                int limit = Math.Min(entries.Length, 24);
                for (int i = 0; i < limit; i++)
                {
                    TargetEntry entry = entries[i];
                    if (entry == null)
                        continue;

                    Vector3 point;
                    if (entry.BoundingRadius > 0.0001f && entry.Transform != null)
                    {
                        point = entry.Transform.TransformPoint(entry.LocalCenter);
                    }
                    else if (entry.Renderer != null)
                    {
                        point = entry.Renderer.bounds.center;
                    }
                    else
                    {
                        continue;
                    }

                    SampleUnitMask(maskReadback, camera, point, ref maskTop, ref maskFlip, ref sampled);
                }

                if (!sampled)
                {
                    maskTop = -1;
                    maskFlip = -1;
                }
            }

            string line = string.Format(
                "d={0,9:F1}m {1,-16} '{2}' cat={3} dis={4} act={5} valid={6} reg={7} entries={8} parts={9} act={10}/{8} en={11}/{8} frustum={12}/{8} forceOff={13} batched={14} layer={15} cockpit={16} screen={17} uv=({18:F2},{19:F2}) lod={20}g/{21}lv/reg:{22}/en:{23} unreg={24} mask=({25},{26})",
                distance,
                unit.GetType().Name,
                name,
                hasCategory ? category.ToString() : "None",
                unit.disabled ? 1 : 0,
                unit.gameObject.activeInHierarchy ? 1 : 0,
                valid ? 1 : 0,
                group != null ? 1 : 0,
                entries.Length,
                parts,
                activeEntries,
                enabledEntries,
                frustumEntries,
                forceOffEntries,
                batchedParts,
                layerVisible ? 1 : 0,
                cockpitSelf ? 1 : 0,
                onScreen ? 1 : 0,
                viewport.x,
                viewport.y,
                levelsByGroup.Count,
                levelTotal,
                registeredLevelCount,
                enabledLevelCount,
                unregisteredSolid,
                maskTop,
                maskFlip);

            bool hasGap = group == null || entries.Length == 0 || !valid || !hasCategory || unregisteredSolid > 0;

            string detailText = null;
            if (hasGap || details != null)
            {
                StringBuilder detailBuilder = new StringBuilder(256);
                detailBuilder.Append("    parts=").Append(unit.partLookup != null ? unit.partLookup.Count : 0);
                detailBuilder.Append(" weapons=").Append(unit.weaponStations != null ? unit.weaponStations.Count : 0);
                detailBuilder.Append(" maxRadius=").Append(unit.maxRadius.ToString("F1"));
                if (details != null)
                {
                    for (int i = 0; i < details.Count; i++)
                    {
                        detailBuilder.AppendLine();
                        detailBuilder.Append(details[i]);
                    }
                }

                detailText = detailBuilder.ToString();
            }

            return new UnitDumpEntry
            {
                Distance = distance,
                Line = line,
                Details = detailText,
                Registered = group != null && entries.Length > 0,
                HasGap = hasGap,
            };
        }

        private static void SampleUnitMask(
            MaskReadback readback,
            Camera camera,
            Vector3 worldPoint,
            ref int maskTop,
            ref int maskFlip,
            ref bool sampled)
        {
            Vector3 viewport = camera.WorldToViewportPoint(worldPoint);
            if (viewport.z <= 0f || viewport.x < 0f || viewport.x > 1f ||
                viewport.y < 0f || viewport.y > 1f)
                return;

            sampled = true;
            maskTop = Math.Max(maskTop, SampleMaskNeighbourhood(readback, viewport.x, viewport.y));
            maskFlip = Math.Max(maskFlip, SampleMaskNeighbourhood(readback, viewport.x, 1f - viewport.y));
        }

        private static int SampleMaskNeighbourhood(MaskReadback readback, float u, float v)
        {
            int max = 0;
            const float offset = 0.01f;
            for (int dy = -1; dy <= 1; dy++)
            {
                for (int dx = -1; dx <= 1; dx++)
                {
                    int sample = readback.Sample(new Vector2(u + dx * offset, v + dy * offset));
                    if (sample > max)
                        max = sample;
                }
            }

            return max;
        }

        private static Unit ResolveCockpitHiddenUnit()
        {
            try
            {
                if (CameraStateManager.cameraMode != CameraMode.cockpit)
                    return null;

                CameraStateManager manager = SceneSingleton<CameraStateManager>.i;
                return manager != null ? manager.followingUnit : null;
            }
            catch
            {
                return null;
            }
        }

        private static bool EntryInFrustum(TargetEntry entry, Plane[] planes)
        {
            if (entry.Transform != null && entry.BoundingRadius > 0.0001f)
            {
                Vector3 center = entry.Transform.TransformPoint(entry.LocalCenter);
                float radius = entry.BoundingRadius;
                for (int i = 0; i < planes.Length; i++)
                {
                    if (planes[i].GetDistanceToPoint(center) < -radius)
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

            return GeometryUtility.TestPlanesAABB(planes, bounds);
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
#endif

        internal Vector2 MapSize { get; private set; }
        internal string MapName { get; private set; } = "<none>";        internal Vector3 ScanOrigin { get; private set; }
        internal int TerrainCount => _terrainCount;
        internal int StaticCount => _staticCount;
        internal int UnitCount => _units.Count;
        internal int UnitGroupCount => _unitGroups.Count;

        // In release builds the flat _units list is not rebuilt every 0.25 s; the
        // grouped registry is the authoritative target set.
        internal bool HasAnyTargets => _statics.Count > 0 || _unitGroupList.Count > 0;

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
                int currentCount = CountMapMeshRenderers(_map);
                if (currentCount > _lastMapRendererCount)
                    ScanMap(_map);
            }

            if (!_refreshCycleRunning && now >= _nextUnitRefresh)
                StartRefreshCycle(now);

            if (_refreshCycleRunning)
                ProcessRefreshBudget(now);

            if (!_terrainMaterialResolved && now >= _nextTerrainRetry)
            {
                _nextTerrainRetry = now + 1f;
                if (TryResolveTerrainMaterial() && _map != null)
                {
                    // Terrain was not classified on the first scan; rescan once.
                    ScanMap(_map);
                }
            }

            ValidateRuntimeSlice();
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
                _lastMapRendererCount = 0;
                _classifier.Clear();
                _staticRadiusCache.Clear();
                _lodGroupCache.Clear();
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
                _classifier.Clear();
                _staticRadiusCache.Clear();
                _lodGroupCache.Clear();
                float now = Time.unscaledTime;
                _nextBuildingScan = now + 0.5f;
                _nextContainerScan = now + 1.25f;
                _nextSceneryScan = now + 0.75f;
                _nextHiddenUnitScan = now + 1.75f;
                _nextUnitRefresh = 0f;
                ScanMap(map);
                if (map != null)
                    _postLoadVerifyAt = now + PostLoadVerifyDelay + 0.11f;
            }

            Water.Resolve(level);
        }

        // ------------------------------------------------------------------
        // Static map scan
        // ------------------------------------------------------------------

        private void ScanMap(MapSettings map)
        {
            ClearStatics();
            _terrainCount = 0;
            _staticCount = 0;
            _originAnchor = null;
            _originAnchorPos = Vector3.zero;
            _sceneryScanned = false;
            _cachedScenery.Clear();
            _staticValidationCursor = 0;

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
            _lastMapRendererCount = CountMapMeshRenderers(map);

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
                {
                    _terrainCount++;
                    if (_originAnchor == null && entry.Transform != null)
                    {
                        _originAnchor = entry.Transform;
                        _originAnchorPos = entry.Transform.position;
                    }
                }
                else
                {
                    _staticCount++;
                }
            }

            if (_originAnchor != null)
            {
                Transform anchorRoot = _originAnchor.root;
                for (int i = 0; i < _statics.Count; i++)
                {
                    TargetEntry entry = _statics[i];
                    if (entry != null && entry.Transform != null && entry.Transform.root == anchorRoot)
                    {
                        entry.SharesMapOrigin = true;
                        LodGroupInfo lodInfo = entry.Lod.Info;
                        if (lodInfo != null && !lodInfo.HasStaticRefPoint && lodInfo.Transform != null &&
                            lodInfo.Transform.root == anchorRoot)
                        {
                            lodInfo.StaticRefPoint = lodInfo.Transform.TransformPoint(lodInfo.LocalReferencePoint);
                            lodInfo.HasStaticRefPoint = true;
                        }
                    }
                }
            }

            ClassifyStaticDrawRenderers();

            _staticCandidates.Clear();
            _rendererSet.Clear();
            _staticRadiusCache.Clear();
            _validateStaticEntriesAfterScan();

            Log.Always(string.Format(
                "Static scan '{0}': {1} terrain, {2} props ({3} airbase); skipped {4} water, {5} small, {6} no-collider, {7} layer ({8} ignored-scene), {9} unit-owned, {10} unsupported. layer-skips: {11}. seaY={12:F1}.",
                MapName, _terrainCount, _staticCount, airbaseProps, skippedWater, skippedSmall, skippedNoCollider,
                skippedLayers, ignoredScene, skippedUnits, skippedUnsupported,
                FormatLayerSkips(layerSkips), Datum.LocalSeaY));

            if (_staticDrawRenderersCount > 0 || _staticDrawFallbackCount > 0)
            {
                Log.Always(string.Format(
                    "Static draw lanes '{0}': DrawRenderers={1}, legacyFallback={2} (mixedMaterial={3}, staticBatch={4}, cullMixed={5}, lodGroup={6}, unboundLod={7}, shader={8}, layerMask={9}, other={10}), activeGroups=0x{11:X}.",
                    MapName, _staticDrawRenderersCount, _staticDrawFallbackCount,
                    _staticDrawFallbackMixedMaterial, _staticDrawFallbackStaticBatch,
                    _staticDrawFallbackCullMixed, _staticDrawFallbackLodGroup,
                    _staticDrawFallbackUnboundLod, _staticDrawFallbackUnsupportedShader,
                    _staticDrawFallbackLayerMask, _staticDrawFallbackOther,
                    _drawRenderersActiveGroupMask));
            }
        }

        private void CollectSceneStaticRenderers(MapSettings map)
        {
            _rendererSet.Clear();
            _staticCandidates.Clear();

            bool mapScanned = false;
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
                    {
                        if (map != null && (root.transform == map.transform ||
                                            map.transform.IsChildOf(root.transform)))
                            mapScanned = true;
                        AddStaticHierarchy(root.transform);
                    }
                }
            }

            if (!mapScanned && map != null)
                AddStaticHierarchy(map.transform);
        }

        private void AddStaticHierarchy(Transform root)
        {
            try
            {
                _meshScratch.Clear();
                root.GetComponentsInChildren(true, _meshScratch);
                for (int i = 0; i < _meshScratch.Count; i++)
                {
                    MeshRenderer renderer = _meshScratch[i];
                    if (renderer != null && _rendererSet.Add(renderer))
                        _staticCandidates.Add(renderer);
                }
            }
            catch (Exception e)
            {
                Log.Warn("Static hierarchy scan warning: " + e.Message);
            }
        }

        private int CountMapMeshRenderers(MapSettings map)
        {
            if (map == null)
                return 0;

            try
            {
                _meshScratch.Clear();
                map.transform.GetComponentsInChildren(true, _meshScratch);
                return _meshScratch.Count;
            }
            catch
            {
                return 0;
            }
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

        private float ComputeGroupRadius(Transform root, float minRadius)
        {
            if (root == null)
                return minRadius;

            Bounds combined = default;
            bool hasBounds = false;

            _rendererScratch.Clear();
            root.GetComponentsInChildren(true, _rendererScratch);
            for (int i = 0; i < _rendererScratch.Count; i++)
            {
                Renderer r = _rendererScratch[i];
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
            for (int i = 0; i < _rendererScratch.Count; i++)
            {
                Renderer r = _rendererScratch[i];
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

            Matrix4x4 staticMatrix = Matrix4x4.identity;
            // Static props/buildings never move relative to the map root, so their
            // scan-space matrix and centre can be cached. FrameBatcher re-applies the
            // floating-origin delta only for entries sharing the anchor root.
            bool hasStaticMatrix = ownerUnit == null;
            if (hasStaticMatrix)
                staticMatrix = tf.localToWorldMatrix;

            LodBinding lod = ResolveLodBinding(renderer, out bool hasLodGroup);
            TargetEntry entry = new TargetEntry
            {
                Renderer = renderer,
                GameObject = renderer.gameObject,
                Transform = tf,
                LayerBit = 1 << renderer.gameObject.layer,
                Category = category,
                Parts = parts,
                LocalCenter = localCenter,
                BoundingRadius = boundingRadius,
                StaticCenter = staticCenter,
                HasStaticCenter = hasStaticCenter,
                UseLiveBounds = useLiveBounds,
                StaticMatrix = staticMatrix,
                HasStaticMatrix = hasStaticMatrix,
                GroupRadius = groupRadius,
                Lod = lod,
                HasUnboundLodGroup = hasLodGroup && lod.Info == null,
                OwnerUnit = ownerUnit,
                IsTerrainSurface = isTerrainSurface,
            };

            entry.CachedRuntimeVisibility = ownerUnit == null || ownerUnit is Building || ownerUnit is Scenery;
            if (entry.HasStaticMatrix)
                entry.StaticMatrixValid = !TargetEntry.IsDegenerateMatrix(staticMatrix);
            entry.RuntimeVisible = entry.CachedRuntimeVisibility
                ? TargetEntry.EvaluateRuntimeVisible(entry)
                : true;
            return entry;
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

            if (mask != 0u)
            {
                info.RegisteredLodMask |= mask;
                return new LodBinding { Info = info, LodMask = mask };
            }

            return default;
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
            // Restore the rendering layer masks of every renderer we tagged. Only
            // entries that actually entered the DrawRenderers lane ever had a
            // reserved bit set, so game-owned rendering layer bits stay untouched.
            for (int i = 0; i < _statics.Count; i++)
            {
                TargetEntry entry = _statics[i];
                if (entry == null || !entry.UseDrawRenderers || entry.Renderer == null)
                    continue;

                Renderer renderer = entry.Renderer;
                renderer.renderingLayerMask &= ~StaticDrawRenderers.ReservedMask;
                entry.UseDrawRenderers = false;
                entry.DrawRenderersEligible = false;
                entry.DrawRenderersGroup = -1;
            }

            _statics.Clear();
            _fallbackStatics.Clear();
            _staticRegistered.Clear();
            _airbaseStructures.Clear();
            _terrainCount = 0;
            _staticCount = 0;
            _originAnchor = null;
            _originAnchorPos = Vector3.zero;
            Array.Clear(_drawRenderersGroupCounts, 0, _drawRenderersGroupCounts.Length);
            _drawRenderersActiveGroupMask = 0u;
            _staticDrawRenderersCount = 0;
            _staticDrawFallbackCount = 0;
            _staticDrawFallbackMixedMaterial = 0;
            _staticDrawFallbackStaticBatch = 0;
            _staticDrawFallbackCullMixed = 0;
            _staticDrawFallbackLodGroup = 0;
            _staticDrawFallbackUnboundLod = 0;
            _staticDrawFallbackUnsupportedShader = 0;
            _staticDrawFallbackLayerMask = 0;
            _staticDrawFallbackOther = 0;
            // FrameBatcher uses this to invalidate its static spatial index.
            _staticVersion++;
        }

        private void _validateStaticEntriesAfterScan()
        {
            _staticValidationCursor = 0;
            for (int i = 0; i < _statics.Count; i++)
            {
                TargetEntry entry = _statics[i];
                if (entry != null && entry.CachedRuntimeVisibility)
                    entry.RuntimeVisible = TargetEntry.EvaluateRuntimeVisible(entry);
            }
        }

        private void ValidateRuntimeSlice()
        {
            int count = _statics.Count;
            if (count == 0)
            {
                _staticValidationCursor = 0;
                return;
            }

            if (_staticValidationCursor >= count)
                _staticValidationCursor = 0;

            int limit = Math.Min(StaticRuntimeValidationPerFrame, count);
            for (int i = 0; i < limit; i++)
            {
                TargetEntry entry = _statics[_staticValidationCursor];
                _staticValidationCursor++;
                if (_staticValidationCursor >= count)
                    _staticValidationCursor = 0;

                if (entry != null && entry.CachedRuntimeVisibility)
                    entry.RuntimeVisible = TargetEntry.EvaluateRuntimeVisible(entry);
            }
        }

        private enum StaticDrawFallbackReason
        {
            Other,
            MixedMaterial,
            StaticBatch,
            CullMixed,
            LodGroup,
            UnboundLod,
            UnsupportedShader,
        }

        /// <summary>
        /// Splits static map entries into the DrawRenderers lane and the legacy
        /// FrameBatcher lane. Eligibility is deliberately strict: anything that
        /// cannot be represented by one all-solid, uniform-cull renderer with a
        /// complete LOD group is kept on the legacy per-submesh path.
        /// </summary>
        private void ClassifyStaticDrawRenderers()
        {
            _fallbackStatics.Clear();
            Array.Clear(_drawRenderersGroupCounts, 0, _drawRenderersGroupCounts.Length);
            _drawRenderersActiveGroupMask = 0u;
            _staticDrawRenderersCount = 0;
            _staticDrawFallbackCount = 0;
            _staticDrawFallbackMixedMaterial = 0;
            _staticDrawFallbackStaticBatch = 0;
            _staticDrawFallbackCullMixed = 0;
            _staticDrawFallbackLodGroup = 0;
            _staticDrawFallbackUnboundLod = 0;
            _staticDrawFallbackUnsupportedShader = 0;
            _staticDrawFallbackLayerMask = 0;
            _staticDrawFallbackOther = 0;

            if (_statics.Count == 0)
                return;

            string conflict;
            if (HasReservedLayerMaskCollision(out conflict))
            {
                _staticDrawFallbackLayerMask = _statics.Count;
                _staticDrawFallbackCount = _statics.Count;
                for (int i = 0; i < _statics.Count; i++)
                {
                    TargetEntry entry = _statics[i];
                    if (entry == null)
                        continue;
                    entry.DrawRenderersEligible = false;
                    entry.UseDrawRenderers = false;
                    entry.DrawRenderersGroup = -1;
                    _fallbackStatics.Add(entry);
                }

                Log.Warn("VISR static DrawRenderers lane disabled: reserved renderingLayerMask bits 22-31 are already in use (" +
                         (conflict ?? "unknown") + "). Static geometry uses the legacy path.");
                return;
            }

            Dictionary<Renderer, TargetEntry> eligibleByRenderer = new Dictionary<Renderer, TargetEntry>(_statics.Count);
            Dictionary<Shader, bool> shaderCache = new Dictionary<Shader, bool>(64);
            for (int i = 0; i < _statics.Count; i++)
            {
                TargetEntry entry = _statics[i];
                if (entry == null)
                    continue;

                entry.DrawRenderersEligible = false;
                entry.UseDrawRenderers = false;
                entry.DrawRenderersGroup = -1;

                StaticDrawFallbackReason reason;
                if (!TryBaseDrawRenderersEligibility(entry, shaderCache, out reason))
                {
                    CountStaticDrawFallbackReason(reason);
                    continue;
                }

                entry.DrawRenderersEligible = true;
                if (entry.Renderer != null)
                    eligibleByRenderer[entry.Renderer] = entry;
            }

            Dictionary<LodGroupInfo, bool> lodGroupComplete = null;
            Dictionary<LodGroupInfo, VisrCategory> lodGroupCategory = null;
            for (int i = 0; i < _statics.Count; i++)
            {
                TargetEntry entry = _statics[i];
                if (entry == null || !entry.DrawRenderersEligible || entry.Lod.Info == null)
                    continue;

                LodGroupInfo info = entry.Lod.Info;
                if (lodGroupComplete == null)
                {
                    lodGroupComplete = new Dictionary<LodGroupInfo, bool>(64);
                    lodGroupCategory = new Dictionary<LodGroupInfo, VisrCategory>(64);
                }

                if (!lodGroupComplete.TryGetValue(info, out bool complete))
                {
                    lodGroupComplete[info] = true;
                    lodGroupCategory[info] = entry.Category;
                }
                else if (complete && lodGroupCategory[info] != entry.Category)
                {
                    lodGroupComplete[info] = false;
                }
            }

            if (lodGroupComplete != null)
            {
                List<LodGroupInfo> groups = new List<LodGroupInfo>(lodGroupComplete.Keys);
                for (int g = 0; g < groups.Count; g++)
                {
                    LodGroupInfo info = groups[g];
                    if (!lodGroupComplete[info])
                        continue;

                    VisrCategory category = lodGroupCategory[info];
                    Renderer[][] levels = info.LodRenderers;
                    bool anyRenderer = false;
                    bool complete = levels != null;
                    if (complete)
                    {
                        for (int level = 0; level < levels.Length && complete; level++)
                        {
                            Renderer[] slot = levels[level];
                            if (slot == null)
                                continue;

                            for (int r = 0; r < slot.Length; r++)
                            {
                                Renderer slotRenderer = slot[r];
                                if (slotRenderer == null)
                                    continue;

                                anyRenderer = true;
                                if (!eligibleByRenderer.TryGetValue(slotRenderer, out TargetEntry slotEntry) ||
                                    !slotEntry.DrawRenderersEligible ||
                                    slotEntry.Lod.Info != info ||
                                    slotEntry.Category != category)
                                {
                                    complete = false;
                                    break;
                                }
                            }
                        }
                    }

                    lodGroupComplete[info] = complete && anyRenderer;
                }
            }

            for (int i = 0; i < _statics.Count; i++)
            {
                TargetEntry entry = _statics[i];
                if (entry == null || !entry.DrawRenderersEligible)
                    continue;

                if (entry.Lod.Info != null)
                {
                    bool complete = lodGroupComplete != null &&
                                    lodGroupComplete.TryGetValue(entry.Lod.Info, out bool groupComplete) &&
                                    groupComplete;
                    if (!complete)
                    {
                        entry.DrawRenderersEligible = false;
                        CountStaticDrawFallbackReason(StaticDrawFallbackReason.LodGroup);
                        continue;
                    }
                }

                int group = StaticDrawRenderers.GroupIndex(entry.Category, entry.Parts[0].DoubleSided);
                if (group < 0)
                {
                    entry.DrawRenderersEligible = false;
                    CountStaticDrawFallbackReason(StaticDrawFallbackReason.Other);
                    continue;
                }

                AddEntryToDrawRenderersLane(entry, group);
            }

            for (int i = 0; i < _statics.Count; i++)
            {
                TargetEntry entry = _statics[i];
                if (entry == null || entry.UseDrawRenderers)
                    continue;

                _fallbackStatics.Add(entry);
                _staticDrawFallbackCount++;
            }
        }

        private bool TryBaseDrawRenderersEligibility(
            TargetEntry entry,
            Dictionary<Shader, bool> shaderCache,
            out StaticDrawFallbackReason reason)
        {
            reason = StaticDrawFallbackReason.Other;

            Renderer renderer = entry.Renderer;
            if (renderer == null || !(renderer is MeshRenderer))
                return false;

            if (entry.HasUnboundLodGroup)
            {
                reason = StaticDrawFallbackReason.UnboundLod;
                return false;
            }

            if (renderer.isPartOfStaticBatch)
            {
                reason = StaticDrawFallbackReason.StaticBatch;
                return false;
            }

            SolidPart[] parts = entry.Parts;
            if (parts == null || parts.Length == 0)
                return false;

            Mesh mesh = parts[0].Mesh;
            if (mesh == null)
                return false;

            Material[] materials = renderer.sharedMaterials;
            if (materials == null || materials.Length != mesh.subMeshCount || parts.Length != mesh.subMeshCount)
            {
                reason = StaticDrawFallbackReason.MixedMaterial;
                return false;
            }

            bool doubleSided = parts[0].DoubleSided;
            for (int i = 0; i < parts.Length; i++)
            {
                SolidPart part = parts[i];
                if (part.Renderer != renderer || part.Submesh != i)
                    return false;

                if (part.DoubleSided != doubleSided)
                {
                    reason = StaticDrawFallbackReason.CullMixed;
                    return false;
                }
            }

            if (!StaticDrawRenderers.TryGetCategorySlot(entry.Category, out _))
                return false;

            for (int i = 0; i < materials.Length; i++)
            {
                if (!StaticDrawRenderers.MaterialUsesForwardPass(materials[i], shaderCache))
                {
                    reason = StaticDrawFallbackReason.UnsupportedShader;
                    return false;
                }
            }

            return true;
        }

        private void CountStaticDrawFallbackReason(StaticDrawFallbackReason reason)
        {
            switch (reason)
            {
                case StaticDrawFallbackReason.MixedMaterial:
                    _staticDrawFallbackMixedMaterial++;
                    break;
                case StaticDrawFallbackReason.StaticBatch:
                    _staticDrawFallbackStaticBatch++;
                    break;
                case StaticDrawFallbackReason.CullMixed:
                    _staticDrawFallbackCullMixed++;
                    break;
                case StaticDrawFallbackReason.LodGroup:
                    _staticDrawFallbackLodGroup++;
                    break;
                case StaticDrawFallbackReason.UnboundLod:
                    _staticDrawFallbackUnboundLod++;
                    break;
                case StaticDrawFallbackReason.UnsupportedShader:
                    _staticDrawFallbackUnsupportedShader++;
                    break;
                default:
                    _staticDrawFallbackOther++;
                    break;
            }
        }

        private void AddEntryToDrawRenderersLane(TargetEntry entry, int group)
        {
            entry.UseDrawRenderers = true;
            entry.DrawRenderersGroup = group;
            _drawRenderersGroupCounts[group]++;
            _drawRenderersActiveGroupMask |= 1u << group;
            _staticDrawRenderersCount++;

            if (entry.Renderer != null)
            {
                Renderer renderer = entry.Renderer;
                renderer.renderingLayerMask =
                    (renderer.renderingLayerMask & ~StaticDrawRenderers.ReservedMask) |
                    StaticDrawRenderers.GroupBit(group);
            }
        }

        private void RemoveEntryFromDrawRenderersLane(TargetEntry entry)
        {
            if (!entry.UseDrawRenderers)
                return;

            int group = entry.DrawRenderersGroup;
            if (group >= 0 && group < _drawRenderersGroupCounts.Length)
            {
                if (_drawRenderersGroupCounts[group] > 0)
                    _drawRenderersGroupCounts[group]--;
                if (_drawRenderersGroupCounts[group] == 0)
                    _drawRenderersActiveGroupMask &= ~(1u << group);
            }

            if (_staticDrawRenderersCount > 0)
                _staticDrawRenderersCount--;

            entry.UseDrawRenderers = false;
            entry.DrawRenderersGroup = -1;

            if (entry.Renderer != null)
            {
                Renderer renderer = entry.Renderer;
                renderer.renderingLayerMask &= ~StaticDrawRenderers.ReservedMask;
            }
        }

        /// <summary>
        /// Airbase structures can change category when ownership or Limited-mode
        /// detection state changes. Keep their rendering-layer tag in sync.
        /// </summary>
        private void UpdateStaticEntryCategory(TargetEntry entry, VisrCategory category)
        {
            if (entry == null || entry.Category == category)
                return;

            entry.Category = category;
            if (!entry.DrawRenderersEligible)
                return;

            bool supported = StaticDrawRenderers.TryGetCategorySlot(category, out _);
            if (!supported)
            {
                if (entry.UseDrawRenderers)
                {
                    RemoveEntryFromDrawRenderersLane(entry);
                    _fallbackStatics.Add(entry);
                    _staticDrawFallbackCount++;
                }
                return;
            }

            int newGroup = StaticDrawRenderers.GroupIndex(category, entry.Parts[0].DoubleSided);
            if (newGroup < 0)
                return;

            if (entry.UseDrawRenderers)
            {
                if (entry.DrawRenderersGroup == newGroup)
                    return;

                RemoveEntryFromDrawRenderersLane(entry);
                AddEntryToDrawRenderersLane(entry, newGroup);
            }
            else
            {
                if (_fallbackStatics.Remove(entry) && _staticDrawFallbackCount > 0)
                    _staticDrawFallbackCount--;
                AddEntryToDrawRenderersLane(entry, newGroup);
            }
        }

        private static bool HasReservedLayerMaskCollision(out string sample)
        {
            sample = null;
            try
            {
                Renderer[] renderers = UnityEngine.Object.FindObjectsByType<Renderer>(
                    FindObjectsInactive.Include, FindObjectsSortMode.None);
                for (int i = 0; i < renderers.Length; i++)
                {
                    Renderer renderer = renderers[i];
                    if (renderer == null || (renderer.renderingLayerMask & StaticDrawRenderers.ReservedMask) == 0u)
                        continue;

                    sample = "Renderer '" + renderer.name + "'";
                    return true;
                }

                Light[] lights = UnityEngine.Object.FindObjectsByType<Light>(
                    FindObjectsInactive.Include, FindObjectsSortMode.None);
                for (int i = 0; i < lights.Length; i++)
                {
                    Light light = lights[i];
                    if (light == null || (((uint)light.renderingLayerMask) & StaticDrawRenderers.ReservedMask) == 0u)
                        continue;

                    sample = "Light '" + light.name + "'";
                    return true;
                }
            }
            catch (Exception e)
            {
                sample = "scan failed: " + e.Message;
                return true;
            }

            return false;
        }

        private void RefreshAirbases()
        {
            _airbases.Clear();
            try
            {
                if (FactionRegistry.airbaseLookup != null)
                {
                    foreach (Airbase airbase in FactionRegistry.airbaseLookup.Values)
                    {
                        if (airbase != null)
                            _airbases.Add(airbase);
                    }
                }
            }
            catch
            {
                // Scene may be unloading.
            }

            if (_airbases.Count == 0)
            {
                try
                {
                    Airbase[] found = UnityEngine.Object.FindObjectsByType<Airbase>(
                        FindObjectsInactive.Include, FindObjectsSortMode.None);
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

            _buildingToAirbase.Clear();
            for (int i = 0; i < _airbases.Count; i++)
            {
                Airbase airbase = _airbases[i];
                if (airbase == null || airbase.buildings == null)
                    continue;

                List<Building> buildings = airbase.buildings;
                for (int b = 0; b < buildings.Count; b++)
                {
                    Building building = buildings[b];
                    if (building != null)
                        _buildingToAirbase[building] = airbase;
                }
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
            _nextBuildingScan = 0f;
            _nextContainerScan = 0f;
            _nextSceneryScan = 0f;
            ResolveScene();
            float now = Time.unscaledTime;
            StartRefreshCycle(now);
            ProcessRefreshBudget(now, unlimited: true);
        }

        private void StartRefreshCycle(float now)
        {
            MultiplayerGuard.EnsureUpdated();
            _localHq = FactionResolver.GetLocalHQ();
            _localFaction = _localHq != null ? _localHq.faction : null;
            _seenUnits.Clear();
            _refreshUnits.Clear();
            _refreshQueued.Clear();

            if (now >= _nextHiddenUnitScan)
            {
                _nextHiddenUnitScan = now + HiddenUnitScanInterval;
                RefreshAirbases();
            }
            RefreshExtraUnits(now);
            UpdateAirbaseStructureCategories();

            try
            {
                List<Unit> allUnits = UnitRegistry.allUnits;
                if (allUnits != null)
                {
                    for (int i = 0; i < allUnits.Count; i++)
                    {
                        Unit unit = allUnits[i];
                        if (unit != null && _refreshQueued.Add(unit))
                            _refreshUnits.Add(unit);
                    }
                }
            }
            catch
            {
                // Registry not ready.
            }

            for (int i = 0; i < _extraUnits.Count; i++)
            {
                Unit unit = _extraUnits[i];
                if (unit != null && _refreshQueued.Add(unit))
                    _refreshUnits.Add(unit);
            }

            _refreshCursor = 0;
            _refreshCycleRunning = true;
            _nextUnitRefresh = now + UnitRefreshInterval;
        }

        private void UpdateAirbaseStructureCategories()
        {
            if (_airbaseStructures.Count == 0)
                return;

            _airbaseCategoryScratch.Clear();
            for (int i = 0; i < _airbaseStructures.Count; i++)
            {
                AirbaseStructure structure = _airbaseStructures[i];
                if (structure.Entry == null || structure.Airbase == null)
                    continue;

                if (!_airbaseCategoryScratch.TryGetValue(structure.Airbase, out VisrCategory category))
                {
                    category = FactionResolver.ResolveAirbase(structure.Airbase, _localFaction,
                        VisrCategory.BuildingFriendly, VisrCategory.BuildingEnemy, VisrCategory.BuildingNeutral);

                    // Airbase structures carry no per-unit datalink track, so Limited mode only
                    // keeps the building channel for our own bases. Every other structure is drawn
                    // as fixed infrastructure (the same channel as roads and terrain props), so the
                    // overlay never turns an airbase into a hostile target marker.
                    if (MultiplayerGuard.LimitedActive && category != VisrCategory.BuildingFriendly)
                        category = VisrCategory.Static;
                    _airbaseCategoryScratch[structure.Airbase] = category;
                }

                UpdateStaticEntryCategory(structure.Entry, category);
            }
        }

        private void ProcessRefreshBudget(float now, bool unlimited = false)
        {
            if (!_refreshCycleRunning)
                return;

            int count = _refreshUnits.Count;
            long budgetTimestamp = unlimited
                ? long.MaxValue
                : (long)(UnitRefreshBudgetMs * 0.001 * System.Diagnostics.Stopwatch.Frequency);
            long start = unlimited ? 0L : System.Diagnostics.Stopwatch.GetTimestamp();
            int processed = 0;

            while (_refreshCursor < count)
            {
                Unit unit = _refreshUnits[_refreshCursor];
                _refreshCursor++;
                ProcessRefreshUnit(unit);
                processed++;

                if (!unlimited && (processed & 7) == 0 &&
                    System.Diagnostics.Stopwatch.GetTimestamp() - start >= budgetTimestamp)
                {
                    break;
                }
            }

            if (_refreshCursor >= count)
            {
                FinishRefreshCycle();
            }
            else if (_unitGroupListDirty)
            {
                FlushUnitGroupList();
            }
        }

        private void FinishRefreshCycle()
        {
            _removeUnits.Clear();
            foreach (KeyValuePair<Unit, UnitGroup> pair in _unitGroups)
            {
                if (pair.Key == null || !_seenUnits.Contains(pair.Key))
                    _removeUnits.Add(pair.Key);
            }

            for (int i = 0; i < _removeUnits.Count; i++)
            {
                Unit removedKey = _removeUnits[i];
                if (_unitGroups.TryGetValue(removedKey, out UnitGroup removedGroup) &&
                    removedGroup != null && removedGroup.IsStaticUnit)
                {
                    _staticUnitVersion++;
                }
                _unitGroups.Remove(removedKey);
                _unitGroupListDirty = true;
            }

            FlushUnitGroupList();
            _refreshCycleRunning = false;
            _refreshCursor = 0;
        }

        private void FlushUnitGroupList()
        {
            if (_unitGroupListDirty)
            {
                _unitGroupList.Clear();
                foreach (UnitGroup group in _unitGroups.Values)
                    _unitGroupList.Add(group);
                _unitGroupListDirty = false;
                _unitGroupVersion++;
            }

#if NOVISR_DEV
            _units.Clear();
            _unitRegistered.Clear();
            foreach (UnitGroup group in _unitGroupList)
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
#endif
        }

        private void ProcessRefreshUnit(Unit unit)
        {
            if (!IsValidUnit(unit))
                return;
            if (!_seenUnits.Add(unit))
                return;

            if (_unitGroups.TryGetValue(unit, out UnitGroup group))
            {
                if (!TryResolveCategory(unit, out VisrCategory category))
                {
                    // A unit that stops qualifying (dead, filtered out, or — in Limited
                    // mode — no longer tracked by the local datalink) must drop its old
                    // group immediately, otherwise the previous category keeps drawing it.
                    _unitGroups.Remove(unit);
                    if (group.IsStaticUnit)
                        _staticUnitVersion++;
                    _unitGroupListDirty = true;
                    return;
                }

                SetCategory(group, category);

                int signature = ComputeUnitSignature(unit);
                if (group.Signature != signature)
                {
                    group.Signature = signature;
                    RebuildUnit(unit, group, category, signature);
                    if (group.IsStaticUnit)
                    {
                        _staticUnitVersion++;
                        ValidateStaticUnitEntries(group);
                    }
                }
                else if (group.IsStaticUnit)
                {
                    ValidateStaticUnitEntries(group);
                }
            }
            else
            {
                if (!TryResolveCategory(unit, out VisrCategory category))
                    return;

                int signature = ComputeUnitSignature(unit);
                group = BuildUnitGroup(unit, category, signature);
                _unitGroups.Add(unit, group);
                if (group.IsStaticUnit)
                    _staticUnitVersion++;
                _unitGroupListDirty = true;
            }
        }

        private static void ValidateStaticUnitEntries(UnitGroup group)
        {
            TargetEntry[] entries = group.Entries;
            for (int i = 0; i < entries.Length; i++)
            {
                TargetEntry entry = entries[i];
                if (entry != null && entry.CachedRuntimeVisibility)
                    entry.RuntimeVisible = TargetEntry.EvaluateRuntimeVisible(entry);
            }
        }

        private void RefreshExtraUnits(float now)
        {
            bool changed = false;
            try
            {
                // Buildings with hideOnMap=true and Scenery structures never enter UnitRegistry.allUnits.
                if (now >= _nextBuildingScan)
                {
                    _nextBuildingScan = now + BuildingScanInterval;
                    _cachedBuildings.Clear();
                    Building[] buildings = UnityEngine.Object.FindObjectsByType<Building>(
                        FindObjectsInactive.Include, FindObjectsSortMode.None);
                    for (int i = 0; i < buildings.Length; i++)
                    {
                        if (buildings[i] != null)
                            _cachedBuildings.Add(buildings[i]);
                    }
                    changed = true;
                }

                if (!_sceneryScanned && now >= _nextSceneryScan)
                {
                    _sceneryScanned = true;
                    _nextSceneryScan = now + SceneryScanInterval;
                    _cachedScenery.Clear();
                    Scenery[] scenery = UnityEngine.Object.FindObjectsByType<Scenery>(
                        FindObjectsInactive.Include, FindObjectsSortMode.None);
                    for (int i = 0; i < scenery.Length; i++)
                    {
                        if (scenery[i] != null)
                            _cachedScenery.Add(scenery[i]);
                    }
                    changed = true;
                }

                if (now >= _nextContainerScan)
                {
                    _nextContainerScan = now + ContainerScanInterval;
                    _cachedContainers.Clear();
                    Container[] containers = UnityEngine.Object.FindObjectsByType<Container>(
                        FindObjectsInactive.Include, FindObjectsSortMode.None);
                    for (int i = 0; i < containers.Length; i++)
                    {
                        if (containers[i] != null)
                            _cachedContainers.Add(containers[i]);
                    }
                    changed = true;
                }
            }
            catch
            {
                // Scene may be unloading.
            }

            if (!changed)
                return;

            _extraUnits.Clear();
            for (int i = 0; i < _cachedBuildings.Count; i++)
            {
                Unit unit = _cachedBuildings[i];
                if (unit != null)
                    _extraUnits.Add(unit);
            }

            for (int i = 0; i < _cachedScenery.Count; i++)
            {
                Unit unit = _cachedScenery[i];
                if (unit != null)
                    _extraUnits.Add(unit);
            }

            for (int i = 0; i < _cachedContainers.Count; i++)
            {
                Unit unit = _cachedContainers[i];
                if (unit != null)
                    _extraUnits.Add(unit);
            }
        }

        private static bool IsValidUnit(Unit unit)
        {
            if (unit == null || unit.disabled)
                return false;

            // Static map structures don't move and their renderers are filtered per
            // entry in FrameBatcher. Skipping activeInHierarchy here removes a native
            // call for every building/scenery on each 4 Hz refresh.
            if (unit is Building || unit is Scenery)
                return true;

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
                category = ResolveBuildingCategory((Building)unit);

                // Limited mode only reveals a structure once the local datalink holds a
                // live contact for it. Undetected enemy AND neutral buildings are hidden
                // outright (no neutral-colour fallback), matching what the player's own
                // map/sensors know. Friendly structures are always drawn.
                if (MultiplayerGuard.LimitedActive &&
                    category != VisrCategory.BuildingFriendly &&
                    !FactionResolver.IsDetectedByLocalFaction(unit, _localHq))
                {
                    category = VisrCategory.None;
                    return false;
                }

                return true;
            }

            if (unit is Aircraft || unit is Missile)
            {
                category = FactionResolver.Resolve(unit, _localFaction, _airbases,
                    VisrCategory.UnitAirFriendly, VisrCategory.UnitAirEnemy, VisrCategory.UnitNeutral);
                return LimitedAllows(unit, category);
            }

            if (unit is Ship)
            {
                category = FactionResolver.Resolve(unit, _localFaction, _airbases,
                    VisrCategory.UnitSeaFriendly, VisrCategory.UnitSeaEnemy, VisrCategory.UnitNeutral);
                return LimitedAllows(unit, category);
            }

            if (unit is GroundVehicle)
            {
                category = FactionResolver.Resolve(unit, _localFaction, _airbases,
                    VisrCategory.UnitGroundFriendly, VisrCategory.UnitGroundEnemy, VisrCategory.UnitNeutral);
                return LimitedAllows(unit, category);
            }

            category = VisrCategory.None;
            return false;
        }

        private VisrCategory ResolveBuildingCategory(Building building)
        {
            FactionHQ hq = null;
            try
            {
                hq = building.NetworkHQ;
            }
            catch
            {
                hq = null;
            }

            if (hq == null)
            {
                Airbase airbase = GetCachedBuildingAirbase(building, Time.unscaledTime);
                if (airbase != null)
                    hq = airbase.CurrentHQ;
                if (hq == null)
                    hq = building.MapHQ;
            }

            return FactionResolver.ResolveHQ(hq, _localFaction,
                VisrCategory.BuildingFriendly, VisrCategory.BuildingEnemy, VisrCategory.BuildingNeutral);
        }

        /// <summary>
        /// Resolving a building's airbase walks its hierarchy and scans every airbase's
        /// building list. That is far too expensive to repeat for hundreds of buildings
        /// at 4 Hz, so cache the result and only re-resolve after a short interval.
        /// </summary>
        private Airbase GetCachedBuildingAirbase(Building building, float now)
        {
            Airbase direct = null;
            try
            {
                direct = building.GetAirbase();
                if (direct == null)
                    direct = building.MapAirbase;
            }
            catch
            {
                direct = null;
            }

            if (direct != null)
                return direct;

            if (_buildingToAirbase.TryGetValue(building, out Airbase mapped) && mapped != null)
                return mapped;

            if (_buildingAirbaseCache.TryGetValue(building, out BuildingAirbaseCache cache) &&
                now < cache.NextResolve)
                return cache.Airbase;

            Airbase airbase = FactionResolver.FindBuildingAirbase(building, _airbases);
            _buildingAirbaseCache[building] = new BuildingAirbaseCache
            {
                Airbase = airbase,
                NextResolve = now + BuildingAirbaseCacheLifetime,
            };
            return airbase;
        }

        /// <summary>
        /// Limited-mode gate for mobile units. Friendly and neutral traffic is always
        /// drawn; enemy units are only drawn while the local faction's own datalink
        /// holds a live track for them. Buildings and static structures are not filtered
        /// here: their ownership follows the airbase they stand on, which the game
        /// already displays on the map.
        /// </summary>
        private bool LimitedAllows(Unit unit, VisrCategory category)
        {
            if (category != VisrCategory.UnitAirEnemy &&
                category != VisrCategory.UnitSeaEnemy &&
                category != VisrCategory.UnitGroundEnemy)
            {
                return true;
            }

            if (!MultiplayerGuard.LimitedActive)
                return true;

            return FactionResolver.IsDetectedByLocalFaction(unit, _localHq);
        }

        private UnitGroup BuildUnitGroup(Unit unit, VisrCategory category, int signature)
        {
            _rendererSet.Clear();
            _rendererList.Clear();
            Transform unitRoot = unit.transform;

            CollectRenderers(unitRoot, unit, _rendererList);

            List<UnitPart> parts = unit.partLookup;
            if (parts != null)
            {
                for (int i = 0; i < parts.Count; i++)
                {
                    UnitPart part = parts[i];
                    if (part != null)
                        CollectRenderersIfDetached(part.transform, unitRoot, unit, _rendererList);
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
                                CollectRenderersIfDetached(weapon.transform, unitRoot, unit, _rendererList);
                        }
                    }

                    List<Turret> turrets = station.Turrets;
                    if (turrets != null)
                    {
                        for (int t = 0; t < turrets.Count; t++)
                        {
                            Turret turret = turrets[t];
                            if (turret != null)
                                CollectRenderersIfDetached(turret.transform, unitRoot, unit, _rendererList);
                        }
                    }
                }
            }

            if (unit.radar != null)
                CollectRenderersIfDetached(unit.radar.transform, unitRoot, unit, _rendererList);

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
                                CollectRenderersIfDetached(hardpoint.transform, unitRoot, unit, _rendererList);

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
                    Category = category,
                    Signature = signature,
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

            Transform unitTransform = unit.transform;
            Vector3 unitPos = unitTransform != null ? unitTransform.position : Vector3.zero;
            float boundRadius = groupRadius * 1.05f;
            for (int i = 0; i < entries.Count; i++)
            {
                TargetEntry e = entries[i];
                if (e.BoundingRadius > 0.0001f && e.Transform != null)
                {
                    Vector3 partCenter = e.Transform.TransformPoint(e.LocalCenter);
                    boundRadius = Mathf.Max(boundRadius, (partCenter - unitPos).magnitude + e.BoundingRadius * 1.1f);
                }
                else if (e.Renderer != null)
                {
                    Bounds b = e.Renderer.bounds;
                    if (b.extents.sqrMagnitude > 0.0001f)
                    {
                        boundRadius = Mathf.Max(boundRadius, (b.center - unitPos).magnitude + b.extents.magnitude * 1.1f);
                    }
                    else if (e.Transform != null)
                    {
                        float est = EstimateExtentMagnitude(e.Renderer);
                        boundRadius = Mathf.Max(boundRadius, (e.Transform.position - unitPos).magnitude + est * 1.15f);
                    }
                }
            }

            if (boundRadius <= 0.0001f)
                boundRadius = 1f;

            bool isStaticUnit = unit is Building || unit is Scenery;
            bool canSubpixelCull = unit is Scenery;
            bool sharesMapOrigin = isStaticUnit && _originAnchor != null && unitTransform != null &&
                                   unitTransform.root == _originAnchor.root;
            Vector3 staticPos = unitPos;
            Vector3 anchorDelta = Vector3.zero;
            if (sharesMapOrigin)
            {
                anchorDelta = _originAnchor.position - _originAnchorPos;
                staticPos -= anchorDelta;
            }

            if (isStaticUnit && _originAnchor != null)
            {
                Transform anchorRoot = _originAnchor.root;
                for (int i = 0; i < entries.Count; i++)
                {
                    LodGroupInfo lodInfo = entries[i].Lod.Info;
                    if (lodInfo != null && !lodInfo.HasStaticRefPoint && lodInfo.Transform != null &&
                        lodInfo.Transform.root == anchorRoot)
                    {
                        lodInfo.StaticRefPoint = lodInfo.Transform.TransformPoint(lodInfo.LocalReferencePoint) - anchorDelta;
                        lodInfo.HasStaticRefPoint = true;
                    }
                }
            }

            // Buildings and scenery are stationary map geometry. Cache their scan-space
            // world matrices so FrameBatcher does not call Transform.localToWorldMatrix
            // for every visible part on every frame (floating-origin offset is re-applied
            // in SubmitEntry exactly like static props).
            if (isStaticUnit && sharesMapOrigin)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    TargetEntry e = entries[i];
                    if (e.Transform == null)
                        continue;

                    Matrix4x4 matrix = e.Transform.localToWorldMatrix;
                    matrix.m03 -= anchorDelta.x;
                    matrix.m13 -= anchorDelta.y;
                    matrix.m23 -= anchorDelta.z;
                    e.StaticMatrix = matrix;
                    e.HasStaticMatrix = true;
                    e.StaticMatrixValid = !TargetEntry.IsDegenerateMatrix(matrix);
                    e.SharesMapOrigin = true;
                }
            }

            return new UnitGroup
            {
                Unit = unit,
                Transform = unitTransform,
                BoundRadius = boundRadius,
                IsStaticUnit = isStaticUnit,
                CanSubpixelCull = canSubpixelCull,
                StaticPosition = staticPos,
                SharesMapOrigin = sharesMapOrigin,
                Category = category,
                Entries = entries.ToArray(),
                Signature = signature,
            };
        }

        private void RebuildUnit(Unit unit, UnitGroup group, VisrCategory category, int signature)
        {
            UnitGroup rebuilt = BuildUnitGroup(unit, category, signature);
            group.Transform = rebuilt.Transform;
            group.BoundRadius = rebuilt.BoundRadius;
            group.IsStaticUnit = rebuilt.IsStaticUnit;
            group.CanSubpixelCull = rebuilt.CanSubpixelCull;
            group.StaticPosition = rebuilt.StaticPosition;
            group.SharesMapOrigin = rebuilt.SharesMapOrigin;
            group.Category = rebuilt.Category;
            group.Entries = rebuilt.Entries;
            group.Signature = rebuilt.Signature;
        }

        private void CollectRenderersIfDetached(Transform root, Transform unitRoot, Unit owner, List<Renderer> output)
        {
            if (root == null)
                return;
            if (unitRoot != null && root != unitRoot && root.IsChildOf(unitRoot))
                return;
            CollectRenderers(root, owner, output);
        }

        private void CollectRenderers(Transform root, Unit owner, List<Renderer> output)
        {
            if (root == null)
                return;

            _rendererScratch.Clear();
            root.GetComponentsInChildren(true, _rendererScratch);
            for (int i = 0; i < _rendererScratch.Count; i++)
                AddSingleRenderer(_rendererScratch[i], owner, output);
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
            if (unit is Scenery || unit is Building || unit is Container)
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
            if (group.Category == category)
                return;

            group.Category = category;
            for (int i = 0; i < group.Entries.Length; i++)
                group.Entries[i].Category = category;
        }

        private void ClearUnits()
        {
            _unitGroups.Clear();
            _unitGroupList.Clear();
            _units.Clear();
            _unitRegistered.Clear();
            _extraUnits.Clear();
            _cachedBuildings.Clear();
            _cachedScenery.Clear();
            _cachedContainers.Clear();
            _sceneryScanned = false;
            _buildingAirbaseCache.Clear();
            _rendererSet.Clear();
            _rendererList.Clear();
            _lodGroupCache.Clear();
            _buildingToAirbase.Clear();
            _refreshUnits.Clear();
            _refreshQueued.Clear();
            _seenUnits.Clear();
            _removeUnits.Clear();
            _refreshCursor = 0;
            _refreshCycleRunning = false;
            float now = 0f;
            try
            {
                now = Time.unscaledTime;
            }
            catch
            {
                now = 0f;
            }
            _nextBuildingScan = now + 0.5f;
            _nextSceneryScan = now + 0.75f;
            _nextContainerScan = now + 1.25f;
            _nextHiddenUnitScan = now + 1.75f;
            _nextUnitRefresh = 0f;
            _unitGroupListDirty = true;
            _unitGroupVersion++;
            _staticUnitVersion++;
        }

        internal void Dispose()
        {
            ClearStatics();
            ClearUnits();
            _classifier.Clear();
        }

#if NOVISR_DEV
        internal void CapturePerfSample(ref VisrPerfSample sample)
        {
            sample.TerrainCount = _terrainCount;
            sample.StaticCount = _staticCount;
            sample.UnitCount = _units.Count;
            sample.UnitGroupCount = _unitGroups.Count;
            sample.StaticEntries = _statics.Count;
            sample.Airbases = _airbases.Count;
            sample.RefreshQueue = _refreshUnits.Count;
            sample.StaticDrawRenderers = _staticDrawRenderersCount;
            sample.StaticDrawFallback = _staticDrawFallbackCount;

            int groups = 0;
            for (int i = 0; i < _drawRenderersGroupCounts.Length; i++)
            {
                if (_drawRenderersGroupCounts[i] > 0)
                    groups++;
            }
            sample.StaticDrawGroups = groups;
        }
#endif
    }
}
