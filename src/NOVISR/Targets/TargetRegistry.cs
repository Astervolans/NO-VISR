using System;
using System.Collections.Generic;
using UnityEngine;
using NOVISR.Core;

namespace NOVISR.Targets
{
    internal sealed class UnitGroup
    {
        internal Unit Unit;
        internal TargetEntry[] Entries;
        internal int PartCount;
    }

    /// <summary>
    /// One scan for static map geometry, plus a low-frequency unit refresh.
    /// Every renderer that can enter the VISR mask is classified once here; the
    /// per-frame code only tests visibility and packs matrices.
    /// </summary>
    internal sealed class TargetRegistry
    {
        internal const float UnitRefreshInterval = 0.25f;

        private readonly VisrConfig _config;
        private readonly SolidClassifier _classifier = new SolidClassifier();

        private readonly List<TargetEntry> _statics = new List<TargetEntry>(2048);
        private readonly List<TargetEntry> _units = new List<TargetEntry>(512);
        private readonly Dictionary<Unit, UnitGroup> _unitGroups = new Dictionary<Unit, UnitGroup>(256);
        private readonly HashSet<Unit> _seenUnits = new HashSet<Unit>();
        private readonly List<Unit> _removeUnits = new List<Unit>(32);
        private readonly HashSet<Renderer> _rendererSet = new HashSet<Renderer>();
        private readonly List<Renderer> _rendererList = new List<Renderer>(32);

        private LevelInfo _level;
        private MapSettings _map;
        private PhysicMaterial _terrainMaterial;
        private bool _terrainMaterialResolved;
        private Faction _localFaction;
        private float _nextUnitRefresh;
        private float _nextTerrainRetry;
        private int _terrainCount;
        private int _staticCount;

        internal WaterSource Water { get; } = new WaterSource();

        internal IReadOnlyList<TargetEntry> Statics => _statics;
        internal IReadOnlyList<TargetEntry> Units => _units;

        internal Vector2 MapSize { get; private set; }
        internal string MapName { get; private set; } = "<none>";
        internal int TerrainCount => _terrainCount;
        internal int StaticCount => _staticCount;
        internal int UnitCount => _units.Count;

        internal bool HasAnyTargets => _statics.Count > 0 || _units.Count > 0;

        internal TargetRegistry(VisrConfig config)
        {
            _config = config;
        }

        internal void Tick(bool active, Camera camera)
        {
            ResolveScene();

            if (!active)
                return;

            if (Time.unscaledTime >= _nextUnitRefresh)
            {
                _nextUnitRefresh = Time.unscaledTime + UnitRefreshInterval;
                RefreshUnits();
            }

            if (!_terrainMaterialResolved && Time.unscaledTime >= _nextTerrainRetry)
            {
                _nextTerrainRetry = Time.unscaledTime + 1f;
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
                ScanMap(map);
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
            _terrainCount = 0;
            _staticCount = 0;

            if (map == null)
            {
                MapName = "<none>";
                MapSize = Vector2.zero;
                Log.Info("No map settings loaded yet.");
                return;
            }

            MapName = map.name;
            MapSize = map.MapSize;
            TryResolveTerrainMaterial();

            MeshRenderer[] renderers;
            try
            {
                renderers = map.GetComponentsInChildren<MeshRenderer>(true);
            }
            catch (Exception e)
            {
                Log.Warn("Static scan failed: " + e.Message);
                return;
            }

            int skippedWater = 0;
            int skippedNoCollider = 0;
            int skippedSmall = 0;
            int skippedLayers = 0;
            int skippedUnits = 0;
            int skippedUnsupported = 0;

            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer renderer = renderers[i];
                if (renderer == null)
                    continue;

                if (renderer.gameObject.layer == PhysicsLayers.Water)
                {
                    skippedWater++;
                    continue;
                }

                if (renderer.GetComponentInParent<Unit>() != null)
                {
                    skippedUnits++;
                    continue;
                }

                bool isTerrain = IsTerrain(renderer);
                VisrCategory category;

                if (isTerrain)
                {
                    category = VisrCategory.Terrain;
                }
                else
                {
                    if (!_config.IncludeStatics.Value || renderer.gameObject.layer != PhysicsLayers.Statics)
                    {
                        skippedLayers++;
                        continue;
                    }

                    if (renderer.GetComponentInParent<Collider>() == null)
                    {
                        skippedNoCollider++;
                        continue;
                    }

                    if (renderer.bounds.extents.magnitude < _config.MinPropSize.Value)
                    {
                        skippedSmall++;
                        continue;
                    }

                    category = VisrCategory.Static;
                }

                TargetEntry entry = BuildEntry(renderer, category, onlyMeshRenderer: true);
                if (entry == null)
                {
                    skippedUnsupported++;
                    continue;
                }

                _statics.Add(entry);

                if (isTerrain)
                    _terrainCount++;
                else
                    _staticCount++;
            }

            Log.Always(string.Format(
                "Static scan '{0}': {1} terrain, {2} props; skipped {3} water, {4} small, {5} no-collider, {6} layer, {7} unit-owned, {8} unsupported. seaY={9:F1}.",
                MapName, _terrainCount, _staticCount, skippedWater, skippedSmall, skippedNoCollider,
                skippedLayers, skippedUnits, skippedUnsupported, Datum.LocalSeaY));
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

        private TargetEntry BuildEntry(Renderer renderer, VisrCategory category, bool onlyMeshRenderer)
        {
            if (onlyMeshRenderer && !(renderer is MeshRenderer))
                return null;

            SolidPart[] parts = TargetBuilder.BuildParts(renderer, _classifier);
            if (parts == null || parts.Length == 0)
                return null;

            return new TargetEntry
            {
                Renderer = renderer,
                Category = category,
                Parts = parts,
                InLodGroup = renderer.GetComponentInParent<LODGroup>() != null,
            };
        }

        private void ClearStatics()
        {
            _statics.Clear();
            _terrainCount = 0;
            _staticCount = 0;
        }

        // ------------------------------------------------------------------
        // Unit refresh
        // ------------------------------------------------------------------

        internal void RefreshNow()
        {
            _nextUnitRefresh = 0f;
            ResolveScene();
            RefreshUnits();
        }

        private void RefreshUnits()
        {
            _localFaction = FactionResolver.GetLocalFaction();
            _seenUnits.Clear();

            List<Unit> allUnits;
            try
            {
                allUnits = UnitRegistry.allUnits;
            }
            catch
            {
                allUnits = null;
            }

            if (allUnits != null)
            {
                for (int i = 0; i < allUnits.Count; i++)
                {
                    Unit unit = allUnits[i];
                    if (!IsValidUnit(unit))
                        continue;
                    if (!TryResolveCategory(unit, out VisrCategory category))
                        continue;

                    _seenUnits.Add(unit);

                    if (_unitGroups.TryGetValue(unit, out UnitGroup group))
                    {
                        SetCategory(group, category);

                        int partCount = SafePartCount(unit);
                        if (group.PartCount != partCount)
                        {
                            group.PartCount = partCount;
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

            _removeUnits.Clear();
            foreach (KeyValuePair<Unit, UnitGroup> pair in _unitGroups)
            {
                if (pair.Key == null || !_seenUnits.Contains(pair.Key))
                    _removeUnits.Add(pair.Key);
            }

            for (int i = 0; i < _removeUnits.Count; i++)
                _unitGroups.Remove(_removeUnits[i]);

            _units.Clear();
            foreach (UnitGroup group in _unitGroups.Values)
            {
                for (int i = 0; i < group.Entries.Length; i++)
                {
                    TargetEntry entry = group.Entries[i];
                    if (entry.Renderer != null)
                        _units.Add(entry);
                }
            }

            if (_config.VerboseLogging.Value && Time.frameCount % 120 == 0)
            {
                Log.Info(string.Format("Units refreshed: {0} groups, {1} renderer entries, local faction '{2}'.",
                    _unitGroups.Count, _units.Count, _localFaction != null ? _localFaction.factionName : "none"));
            }
        }

        private static bool IsValidUnit(Unit unit)
        {
            if (unit == null || unit.disabled)
                return false;

            if (!unit.gameObject.activeInHierarchy)
                return false;

            if (unit is Scenery || unit is Container || unit is Observer || unit is PilotDismounted)
                return false;

            return true;
        }

        private bool TryResolveCategory(Unit unit, out VisrCategory category)
        {
            Faction local = _localFaction;

            if (unit is Building)
            {
                category = FactionResolver.Resolve(unit, local,
                    VisrCategory.BuildingFriendly, VisrCategory.BuildingEnemy, VisrCategory.BuildingNeutral);
                return true;
            }

            if (unit is Aircraft)
            {
                category = FactionResolver.Resolve(unit, local,
                    VisrCategory.AirFriendly, VisrCategory.AirEnemy, VisrCategory.UnitNeutral);
                return true;
            }

            if (unit is Missile)
            {
                if (!_config.IncludeMissiles.Value)
                {
                    category = VisrCategory.None;
                    return false;
                }

                category = FactionResolver.Resolve(unit, local,
                    VisrCategory.AirFriendly, VisrCategory.AirEnemy, VisrCategory.UnitNeutral);
                return true;
            }

            if (unit is Ship)
            {
                category = FactionResolver.Resolve(unit, local,
                    VisrCategory.SeaFriendly, VisrCategory.SeaEnemy, VisrCategory.UnitNeutral);
                return true;
            }

            if (unit is GroundVehicle)
            {
                category = FactionResolver.Resolve(unit, local,
                    VisrCategory.GroundFriendly, VisrCategory.GroundEnemy, VisrCategory.UnitNeutral);
                return true;
            }

            category = VisrCategory.None;
            return false;
        }

        private UnitGroup BuildUnitGroup(Unit unit, VisrCategory category)
        {
            _rendererSet.Clear();
            _rendererList.Clear();

            CollectRenderers(unit.transform, _rendererList);
            List<UnitPart> parts = unit.partLookup;
            if (parts != null)
            {
                for (int i = 0; i < parts.Count; i++)
                {
                    UnitPart part = parts[i];
                    if (part != null)
                        CollectRenderers(part.transform, _rendererList);
                }
            }

            List<TargetEntry> entries = new List<TargetEntry>(_rendererList.Count);
            for (int i = 0; i < _rendererList.Count; i++)
            {
                Renderer renderer = _rendererList[i];
                SolidPart[] solidParts = TargetBuilder.BuildParts(renderer, _classifier);
                if (solidParts == null || solidParts.Length == 0)
                    continue;

                entries.Add(new TargetEntry
                {
                    Renderer = renderer,
                    Category = category,
                    Parts = solidParts,
                    InLodGroup = renderer.GetComponentInParent<LODGroup>() != null,
                });
            }

            return new UnitGroup
            {
                Unit = unit,
                Entries = entries.ToArray(),
                PartCount = SafePartCount(unit),
            };
        }

        private void RebuildUnit(Unit unit, UnitGroup group, VisrCategory category)
        {
            UnitGroup rebuilt = BuildUnitGroup(unit, category);
            group.Entries = rebuilt.Entries;
            group.PartCount = rebuilt.PartCount;
        }

        private void CollectRenderers(Transform root, List<Renderer> output)
        {
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                Renderer renderer = renderers[i];
                if (renderer == null)
                    continue;

                if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer))
                    continue;

                if (renderer.sharedMaterials.Length == 0)
                    continue;

                if (!_rendererSet.Add(renderer))
                    continue;

                output.Add(renderer);
            }
        }

        private static int SafePartCount(Unit unit)
        {
            try
            {
                return unit.partLookup != null ? unit.partLookup.Count : 0;
            }
            catch
            {
                return 0;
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
            _rendererSet.Clear();
            _rendererList.Clear();
        }

        internal void Dispose()
        {
            ClearStatics();
            ClearUnits();
            _classifier.Clear();
        }
    }
}
