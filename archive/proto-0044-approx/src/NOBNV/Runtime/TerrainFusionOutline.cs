using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace NOBNV
{
    /// <summary>
    /// VISR overlay.
    ///
    /// Pipeline:
    ///  1. After transparents, render a non-MSAA scene-depth prepass (linear
    ///     depth in R) with the camera's opaque culling results.
    ///  2. Render three category masks against that depth buffer:
    ///       ground/buildings, air/sea units, ground units/water.
    ///  3. After URP post-processing (so VISR is not tinted by night vision),
    ///     a full-screen shader uses depth steps for outlines, the masks for
    ///     category colours/fills, and the water mask for coastlines.
    /// </summary>
    internal sealed class TerrainFusionOutline : MonoBehaviour
    {
        internal enum Channel
        {
            Ground = 0,
            FriendlyBuilding,
            EnemyBuilding,
            NeutralBuilding,
            FriendlyAir,
            EnemyAir,
            FriendlySea,
            EnemySea,
            FriendlyGroundUnit,
            EnemyGroundUnit,
            NeutralUnit,
            Water,
        }

        private enum MaskSet
        {
            Ground = 0,
            AirSea = 1,
            GroundUnit = 2,
        }

        private struct Target
        {
            public Renderer Renderer;
            public Channel Channel;
        }

        private readonly struct PrepassKey : IEquatable<PrepassKey>
        {
            public readonly int MeshId;
            public readonly int Submesh;

            public PrepassKey(int meshId, int submesh) { MeshId = meshId; Submesh = submesh; }
            public bool Equals(PrepassKey other) => MeshId == other.MeshId && Submesh == other.Submesh;
            public override bool Equals(object obj) => obj is PrepassKey other && Equals(other);
            public override int GetHashCode() => (MeshId * 397) ^ Submesh;
        }

        private readonly struct MaskKey : IEquatable<MaskKey>
        {
            public readonly int Channel;
            public readonly int MeshId;
            public readonly int Submesh;

            public MaskKey(int channel, int meshId, int submesh) { Channel = channel; MeshId = meshId; Submesh = submesh; }
            public bool Equals(MaskKey other) => Channel == other.Channel && MeshId == other.MeshId && Submesh == other.Submesh;
            public override bool Equals(object obj) => obj is MaskKey other && Equals(other);
            public override int GetHashCode() => ((Channel * 397) ^ MeshId) * 397 ^ Submesh;
        }

        private sealed class Batch
        {
            public Mesh Mesh;
            public int Submesh;
            public readonly List<Matrix4x4> Matrices = new List<Matrix4x4>(64);
            public Matrix4x4[] Buffer = new Matrix4x4[64];
        }

        private struct SingletonDraw
        {
            public Renderer Renderer;
            public int Submesh;
            public Channel Channel;
        }

        internal static TerrainFusionOutline Instance;

        private readonly List<Target> _staticTargets = new List<Target>(512);
        private readonly List<Target> _unitTargets = new List<Target>(512);
        private readonly List<Target> _waterTargets = new List<Target>(8);
        private Mesh _waterQuad;
        private readonly List<Target> _visible = new List<Target>(512);
        private readonly Dictionary<Unit, Renderer[]> _unitRendererCache = new Dictionary<Unit, Renderer[]>(256);
        private readonly Dictionary<Channel, Material> _maskMaterials = new Dictionary<Channel, Material>();

        private Material _outlineMaterial;
        private Material _depthWriteMaterial;
        private AssetBundle _bundle;
        private MaskPass _maskPass;
        private CompositePass _compositePass;
        private Camera _camera;
        private MapSettings _map;
        private RenderTexture _maskGround;
        private RenderTexture _maskAirSea;
        private RenderTexture _maskGroundUnit;
        private RenderTexture _sceneDepth;
        private int _rtWidth;
        private int _rtHeight;
        private float _nextUnitRefresh;
        private Transform _oceanRoot;
        private int _staticCount;
        private int _buildingCount;
        private int _unitCount;
        private bool _registered;
        private bool _shaderErrorLogged;
        private bool _prepassErrorLogged;
        private bool _hasVisible;
        private readonly Dictionary<PrepassKey, Batch> _prepassBatches = new Dictionary<PrepassKey, Batch>(512);
        private readonly Dictionary<MaskKey, Batch> _maskBatches = new Dictionary<MaskKey, Batch>(512);
        private readonly Dictionary<Renderer, Material[]> _rendererMaterials = new Dictionary<Renderer, Material[]>(1024);
        private readonly Dictionary<Material, bool> _opaqueMaterials = new Dictionary<Material, bool>(512);
        private readonly Dictionary<Material, bool> _opaqueLoose = new Dictionary<Material, bool>(512);
        private readonly List<SingletonDraw> _singletons = new List<SingletonDraw>(64);
        private Matrix4x4[] _instanceChunk;

        internal bool ShouldDraw =>
            Instance != null && Plugin.Enabled.Value && VisrMode.Active &&
            _outlineMaterial != null && _depthWriteMaterial != null && _camera != null &&
            (_staticTargets.Count + _unitTargets.Count + _waterTargets.Count) > 0;

        private void Awake()
        {
            Instance = this;
            LoadShaders();
            _maskPass = new MaskPass(this);
            _compositePass = new CompositePass(this);
            CreateWaterQuad();
        }

        private void OnEnable()
        {
            if (!_registered)
            {
                RenderPipelineManager.beginCameraRendering += OnBeginCamera;
                _registered = true;
            }
        }

        private void OnDisable()
        {
            if (_registered)
            {
                RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
                _registered = false;
            }
        }

        private void OnDestroy()
        {
            if (_registered)
            {
                RenderPipelineManager.beginCameraRendering -= OnBeginCamera;
                _registered = false;
            }
            ReleaseTargets();
            if (_outlineMaterial != null) Destroy(_outlineMaterial);
            if (_depthWriteMaterial != null) Destroy(_depthWriteMaterial);
            foreach (KeyValuePair<Channel, Material> pair in _maskMaterials)
                if (pair.Value != null) Destroy(pair.Value);
            _maskMaterials.Clear();
            if (_waterQuad != null) Destroy(_waterQuad);
            if (_bundle != null) _bundle.Unload(true);
            if (Instance == this) Instance = null;
        }

        private void LoadShaders()
        {
            string dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            string path = Path.Combine(dir ?? string.Empty, "nobnv.shaders");
            try
            {
                if (!File.Exists(path))
                {
                    LogEx.Error($"Shader bundle missing: {path}");
                    return;
                }

                _bundle = AssetBundle.LoadFromFile(path);
                if (_bundle == null)
                {
                    LogEx.Error($"Could not load shader bundle: {path}");
                    return;
                }

                Shader outline = null;
                Shader mask = null;
                Shader depthWrite = null;
                Shader[] shaders = _bundle.LoadAllAssets<Shader>();
                for (int i = 0; i < shaders.Length; i++)
                {
                    Shader shader = shaders[i];
                    if (shader == null || !shader.isSupported) continue;
                    switch (shader.name)
                    {
                        case "Hidden/NOBNV/TerrainOutline": outline = shader; break;
                        case "Hidden/NOBNV/TerrainMask": mask = shader; break;
                        case "Hidden/NOBNV/DepthWrite": depthWrite = shader; break;
                    }
                }

                if (outline == null || mask == null || depthWrite == null)
                {
                    LogEx.Error("Shader bundle did not contain the VISR shaders.");
                    return;
                }

                _outlineMaterial = NewMaterial(outline, "NOBNV VISR Outline");
                _depthWriteMaterial = NewMaterial(depthWrite, "NOBNV Depth Write");
                CreateMaskMaterial(mask, Channel.Ground, new Color(1f, 0f, 0f, 0f));
                CreateMaskMaterial(mask, Channel.FriendlyBuilding, new Color(0f, 1f, 0f, 0f));
                CreateMaskMaterial(mask, Channel.EnemyBuilding, new Color(0f, 0f, 1f, 0f));
                CreateMaskMaterial(mask, Channel.NeutralBuilding, new Color(0f, 0f, 0f, 1f));
                CreateMaskMaterial(mask, Channel.FriendlyAir, new Color(1f, 0f, 0f, 0f));
                CreateMaskMaterial(mask, Channel.EnemyAir, new Color(0f, 1f, 0f, 0f));
                CreateMaskMaterial(mask, Channel.FriendlySea, new Color(0f, 0f, 1f, 0f));
                CreateMaskMaterial(mask, Channel.EnemySea, new Color(0f, 0f, 0f, 1f));
                CreateMaskMaterial(mask, Channel.FriendlyGroundUnit, new Color(1f, 0f, 0f, 0f));
                CreateMaskMaterial(mask, Channel.EnemyGroundUnit, new Color(0f, 1f, 0f, 0f));
                CreateMaskMaterial(mask, Channel.NeutralUnit, new Color(0f, 0f, 1f, 0f));
                CreateMaskMaterial(mask, Channel.Water, new Color(0f, 0f, 0f, 1f));
                LogEx.Always("VISR shaders loaded.");
            }
            catch (Exception e)
            {
                LogEx.Error("VISR shader bundle load failed: " + e);
            }
        }

        private static Material NewMaterial(Shader shader, string name)
        {
            return new Material(shader) { name = name, hideFlags = HideFlags.DontSave, enableInstancing = true };
        }

        private void CreateMaskMaterial(Shader shader, Channel channel, Color color)
        {
            Material material = NewMaterial(shader, "NOBNV Mask " + channel);
            material.SetColor("_NOBNVMaskColor", color);
            material.SetFloat("_NOBNVClipSea", 0f);
            _maskMaterials[channel] = material;
        }

        private void Update()
        {
            ResolveCamera();

            MapSettings map = null;
            try
            {
                LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
                if (level != null) map = level.LoadedMapSettings;
            }
            catch { }

            if (map != _map)
            {
                _map = map;
                ScanStaticTargets(map);
                _unitRendererCache.Clear();
                _unitTargets.Clear();
                _nextUnitRefresh = 0f;
            }

            if (!Plugin.Enabled.Value || !VisrMode.Active) return;

            if (Time.unscaledTime >= _nextUnitRefresh)
            {
                _nextUnitRefresh = Time.unscaledTime + 0.25f;
                RefreshUnitTargets();
            }
        }

        private void ResolveCamera()
        {
            Camera camera = null;
            try
            {
                CameraStateManager manager = SceneSingleton<CameraStateManager>.i;
                if (manager != null) camera = manager.mainCamera;
            }
            catch { }
            if (camera == null) camera = Camera.main;
            _camera = camera;
        }

        private void ScanStaticTargets(MapSettings map)
        {
            _staticTargets.Clear();
            _waterTargets.Clear();
            _prepassBatches.Clear();
            _maskBatches.Clear();
            _rendererMaterials.Clear();
            _opaqueMaterials.Clear();
            _opaqueLoose.Clear();
            _staticCount = 0;
            _oceanRoot = null;
            if (map == null) return;

            try
            {
                LevelInfo level = NetworkSceneSingleton<LevelInfo>.i;
                if (level != null && level.ocean != null)
                    _oceanRoot = level.ocean.transform;
            }
            catch { }

            MeshRenderer[] renderers;
            try { renderers = map.GetComponentsInChildren<MeshRenderer>(true); }
            catch (Exception e)
            {
                LogEx.Warn("VISR static scan failed: " + e.Message);
                return;
            }

            var seen = new HashSet<Renderer>();
            int terrain = 0;
            int props = 0;
            int buildings = 0;
            int skippedWater = 0;
            int skippedLayer = 0;
            int skippedLooks = 0;
            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer renderer = renderers[i];
                if (renderer == null || !seen.Add(renderer)) continue;

                MeshFilter filter = renderer.GetComponent<MeshFilter>();
                if (filter == null || filter.sharedMesh == null) continue;

                MeshCollider meshCollider = renderer.GetComponent<MeshCollider>();
                if (meshCollider == null) meshCollider = renderer.GetComponentInParent<MeshCollider>();
                bool isTerrain = meshCollider != null && meshCollider.sharedMaterial == GameAssets.i.terrainMaterial;

                bool isProp = false;
                if (!isTerrain && Plugin.IncludeStatics.Value && renderer.gameObject.layer == 6 &&
                    renderer.GetComponentInParent<Unit>() == null)
                {
                    isProp = renderer.GetComponentInParent<Collider>() != null;
                }

                if (!isTerrain && !isProp) continue;
                if (_oceanRoot != null &&
                    (renderer.transform == _oceanRoot || renderer.transform.IsChildOf(_oceanRoot)))
                {
                    skippedWater++;
                    continue;
                }
                if (isProp && renderer.bounds.extents.magnitude < Plugin.MinPropSize.Value) continue;
                if (renderer.gameObject.layer == 4) { skippedLayer++; continue; }
                if (LooksLikeWater(renderer)) { skippedLooks++; continue; }

                Channel channel = Channel.Ground;
                if (isProp && Plugin.StaticPropsAreBuildings.Value && IsBuildingProp(renderer))
                {
                    channel = Channel.NeutralBuilding;
                    buildings++;
                }

                _staticTargets.Add(new Target { Renderer = renderer, Channel = channel });
                if (isTerrain) terrain++;
                else props++;
            }

            _staticCount = terrain + props;

            LogEx.Always($"VISR static targets: {terrain} terrain tiles, {props} static props ({buildings} buildings), " +
                         $"{skippedWater} ocean, {skippedLayer} water-layer, {skippedLooks} water-shader skipped in '{map.name}' " +
                         $"(seaY {Datum.LocalSeaY:F1}).");
        }

        private void RefreshUnitTargets()
        {
            _unitTargets.Clear();
            _buildingCount = 0;
            _unitCount = 0;

            Faction localFaction = null;
            try
            {
                if (GameManager.GetLocalHQ(out FactionHQ localHq) && localHq != null)
                    localFaction = localHq.faction;
            }
            catch { }

            List<Unit> units = UnitRegistry.allUnits;
            int count = units.Count;
            for (int i = 0; i < count; i++)
            {
                Unit unit = units[i];
                if (unit == null || unit.disabled) continue;
                if (unit is Scenery || unit is Container || unit is Observer || unit is PilotDismounted)
                    continue;

                Channel channel;
                if (unit is Building)
                {
                    channel = Relation(unit, localFaction, Channel.FriendlyBuilding, Channel.EnemyBuilding, Channel.NeutralBuilding);
                }
                else if (unit is Aircraft || (Plugin.IncludeMissiles.Value && unit is Missile))
                {
                    channel = Relation(unit, localFaction, Channel.FriendlyAir, Channel.EnemyAir, Channel.NeutralUnit);
                }
                else if (unit is Ship)
                {
                    channel = Relation(unit, localFaction, Channel.FriendlySea, Channel.EnemySea, Channel.NeutralUnit);
                }
                else if (unit is GroundVehicle)
                {
                    channel = Relation(unit, localFaction, Channel.FriendlyGroundUnit, Channel.EnemyGroundUnit, Channel.NeutralUnit);
                }
                else
                {
                    continue;
                }

                Renderer[] renderers = GetUnitRenderers(unit);
                for (int r = 0; r < renderers.Length; r++)
                {
                    Renderer renderer = renderers[r];
                    if (renderer == null) continue;
                    _unitTargets.Add(new Target { Renderer = renderer, Channel = channel });
                }

                if (channel <= Channel.NeutralBuilding) _buildingCount++;
                else _unitCount++;
            }

            if (_unitRendererCache.Count > 512)
                _unitRendererCache.Clear();
        }

        private static Channel Relation(Unit unit, Faction localFaction, Channel friendly, Channel enemy, Channel neutral)
        {
            if (localFaction == null) return neutral;
            FactionHQ hq = unit.NetworkHQ;
            if (hq == null || hq.faction == null) return neutral;
            return hq.faction == localFaction ? friendly : enemy;
        }

        private Renderer[] GetUnitRenderers(Unit unit)
        {
            if (_unitRendererCache.TryGetValue(unit, out Renderer[] cached))
                return cached;

            var seen = new HashSet<Renderer>();
            var filtered = new List<Renderer>(32);
            CollectRenderers(unit, seen, filtered);
            if (unit.partLookup != null)
            {
                for (int i = 0; i < unit.partLookup.Count; i++)
                {
                    UnitPart part = unit.partLookup[i];
                    if (part != null) CollectRenderers(part, seen, filtered);
                }
            }

            Renderer[] result = filtered.ToArray();
            _unitRendererCache[unit] = result;
            return result;
        }

        private static void CollectRenderers(Component root, HashSet<Renderer> seen, List<Renderer> filtered)
        {
            Renderer[] all = root.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < all.Length; i++)
            {
                Renderer renderer = all[i];
                if (renderer == null || !seen.Add(renderer)) continue;
                if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer)) continue;
                if (renderer.sharedMaterials.Length == 0) continue;
                filtered.Add(renderer);
            }
        }

        private void CollectVisible(Vector3 cameraPosition)
        {
            _visible.Clear();
            float maxSqr = Plugin.MaxDistance.Value * Plugin.MaxDistance.Value;
            CollectFrom(_staticTargets, cameraPosition, maxSqr);
            CollectFrom(_unitTargets, cameraPosition, maxSqr);
            CollectFrom(_waterTargets, cameraPosition, maxSqr);
        }

        private void CollectFrom(List<Target> targets, Vector3 cameraPosition, float maxSqr)
        {
            for (int i = 0; i < targets.Count; i++)
            {
                Target target = targets[i];
                Renderer renderer = target.Renderer;
                if (renderer == null || !renderer.enabled || !renderer.isVisible) continue;
                float distanceSq = (renderer.bounds.center - cameraPosition).sqrMagnitude;
                if (distanceSq > maxSqr) continue;
                if (distanceSq > 1f)
                {
                    float radius = renderer.bounds.extents.magnitude;
                    if (radius / Mathf.Sqrt(distanceSq) < Plugin.MinAngularSize.Value) continue;
                }
                _visible.Add(target);
            }
        }

        internal bool EnsureTargets(int width, int height)
        {
            if (width <= 0 || height <= 0) return false;
            if (_maskGround != null && _maskAirSea != null && _maskGroundUnit != null && _sceneDepth != null &&
                _rtWidth == width && _rtHeight == height)
                return true;

            ReleaseTargets();

            _maskGround = NewMask(width, height, "NOBNV Mask Ground", false);
            _maskAirSea = NewMask(width, height, "NOBNV Mask AirSea", false);
            _maskGroundUnit = NewMask(width, height, "NOBNV Mask GroundUnit", false);
            _sceneDepth = new RenderTexture(width, height, 24, RenderTextureFormat.RFloat)
            {
                name = "NOBNV Scene Depth",
                hideFlags = HideFlags.DontSave,
                filterMode = FilterMode.Bilinear,
                useMipMap = false,
                autoGenerateMips = false,
            };

            bool ok = _maskGround.Create() && _maskAirSea.Create() && _maskGroundUnit.Create() && _sceneDepth.Create();
            if (!ok)
            {
                LogEx.Error("VISR could not create its render textures.");
                ReleaseTargets();
                return false;
            }

            _rtWidth = width;
            _rtHeight = height;
            return true;
        }

        private static RenderTexture NewMask(int width, int height, string name, bool depth)
        {
            var texture = new RenderTexture(width, height, depth ? 24 : 0, RenderTextureFormat.ARGB32)
            {
                name = name,
                hideFlags = HideFlags.DontSave,
                filterMode = FilterMode.Bilinear,
                useMipMap = false,
                autoGenerateMips = false,
            };
            return texture;
        }

        private void ReleaseTargets()
        {
            if (_maskGround != null) { _maskGround.Release(); Destroy(_maskGround); _maskGround = null; }
            if (_maskAirSea != null) { _maskAirSea.Release(); Destroy(_maskAirSea); _maskAirSea = null; }
            if (_maskGroundUnit != null) { _maskGroundUnit.Release(); Destroy(_maskGroundUnit); _maskGroundUnit = null; }
            if (_sceneDepth != null) { _sceneDepth.Release(); Destroy(_sceneDepth); _sceneDepth = null; }
            _rtWidth = _rtHeight = 0;
        }

        private void BuildBatches()
        {
            foreach (Batch batch in _maskBatches.Values) batch.Matrices.Clear();
            _singletons.Clear();

            for (int i = 0; i < _visible.Count; i++)
            {
                Target entry = _visible[i];
                if (entry.Channel == Channel.Water) continue;

                Renderer renderer = entry.Renderer;
                Material[] materials = MaterialsOf(renderer);
                int submeshes = materials.Length;
                if (submeshes <= 0) continue;
                bool loose = false;

                if (renderer is SkinnedMeshRenderer)
                {
                    for (int submesh = 0; submesh < submeshes; submesh++)
                    {
                        if (!IsOpaqueSubmesh(materials, submesh, loose)) continue;
                        _singletons.Add(new SingletonDraw { Renderer = renderer, Submesh = submesh, Channel = entry.Channel });
                    }
                    continue;
                }

                MeshRenderer meshRenderer = renderer as MeshRenderer;
                if (meshRenderer == null) continue;
                MeshFilter filter = meshRenderer.GetComponent<MeshFilter>();
                Mesh mesh = filter != null ? filter.sharedMesh : null;
                if (mesh == null) continue;

                int meshId = mesh.GetInstanceID();
                Matrix4x4 matrix = renderer.transform.localToWorldMatrix;
                for (int submesh = 0; submesh < submeshes; submesh++)
                {
                    if (!IsOpaqueSubmesh(materials, submesh, loose)) continue;

                    var maskKey = new MaskKey((int)entry.Channel, meshId, submesh);
                    if (!_maskBatches.TryGetValue(maskKey, out Batch maskBatch))
                    {
                        maskBatch = new Batch { Mesh = mesh, Submesh = submesh };
                        _maskBatches[maskKey] = maskBatch;
                    }
                    maskBatch.Matrices.Add(matrix);
                }
            }
        }

        private void DrawBatch(CommandBuffer cmd, Batch batch, Material material)
        {
            int count = batch.Matrices.Count;
            if (count <= 0 || batch.Mesh == null || material == null) return;
            if (count == 1)
            {
                cmd.DrawMesh(batch.Mesh, batch.Matrices[0], material, batch.Submesh, 0);
                return;
            }

            if (batch.Buffer.Length < count)
                batch.Buffer = new Matrix4x4[Mathf.NextPowerOfTwo(count)];
            batch.Matrices.CopyTo(batch.Buffer, 0);

            if (count <= 1023)
            {
                cmd.DrawMeshInstanced(batch.Mesh, batch.Submesh, material, 0, batch.Buffer, count);
                return;
            }

            if (_instanceChunk == null) _instanceChunk = new Matrix4x4[1023];
            int offset = 0;
            while (offset < count)
            {
                int chunk = Mathf.Min(1023, count - offset);
                Array.Copy(batch.Buffer, offset, _instanceChunk, 0, chunk);
                cmd.DrawMeshInstanced(batch.Mesh, batch.Submesh, material, 0, _instanceChunk, chunk);
                offset += chunk;
            }
        }

        private void RenderDepthPrepass(ScriptableRenderContext context, Camera camera, CullingResults cullResults)
        {
            CommandBuffer clear = CommandBufferPool.Get("NOBNV VISR Depth Prepass");
            try
            {
                clear.SetRenderTarget(_sceneDepth.colorBuffer, _sceneDepth.depthBuffer);
                clear.ClearRenderTarget(true, true, new Color(1000000f, 0f, 0f, 1f));
                context.ExecuteCommandBuffer(clear);
            }
            finally
            {
                CommandBufferPool.Release(clear);
            }

            int layerMask = camera.cullingMask;

            var sorting = new SortingSettings(camera);
            var drawing = new DrawingSettings(new ShaderTagId("UniversalForward"), sorting)
            {
                overrideMaterial = _depthWriteMaterial,
                overrideMaterialPassIndex = 0,
                enableDynamicBatching = false,
                enableInstancing = false,
            };
            var filtering = new FilteringSettings(RenderQueueRange.opaque, layerMask);
            context.DrawRenderers(cullResults, ref drawing, ref filtering);
        }

        internal void RenderMasks(CommandBuffer cmd, Camera camera, RTHandle color)
        {
            CollectVisible(camera.transform.position);
            _hasVisible = _visible.Count > 0;
            if (!_hasVisible) return;

            BuildBatches();
            cmd.SetGlobalFloat("_NOBNVSeaY", Datum.LocalSeaY);

            cmd.SetRenderTarget(_maskGround.colorBuffer, _sceneDepth.depthBuffer);
            cmd.ClearRenderTarget(false, true, Color.clear);
            DrawMaskContents(cmd, MaskSet.Ground, camera);

            cmd.SetRenderTarget(_maskAirSea.colorBuffer, _sceneDepth.depthBuffer);
            cmd.ClearRenderTarget(false, true, Color.clear);
            DrawMaskContents(cmd, MaskSet.AirSea, camera);

            cmd.SetRenderTarget(_maskGroundUnit.colorBuffer, _sceneDepth.depthBuffer);
            cmd.ClearRenderTarget(false, true, Color.clear);
            DrawMaskContents(cmd, MaskSet.GroundUnit, camera);

            if (Plugin.DebugLog.Value && Time.frameCount % 120 == 0)
                LogEx.Info($"VISR batches: prepass={_prepassBatches.Count}, masks={_maskBatches.Count}, skinned={_singletons.Count}, visible={_visible.Count}.");

            if (color != null)
                cmd.SetRenderTarget(color);
        }

        private void DrawMaskContents(CommandBuffer cmd, MaskSet set, Camera camera)
        {
            foreach (KeyValuePair<MaskKey, Batch> pair in _maskBatches)
            {
                Channel channel = (Channel)pair.Key.Channel;
                if (MaskSetOf(channel) != set) continue;
                if (!_maskMaterials.TryGetValue(channel, out Material material) || material == null) continue;
                DrawBatch(cmd, pair.Value, material);
            }

            for (int i = 0; i < _singletons.Count; i++)
            {
                SingletonDraw draw = _singletons[i];
                if (MaskSetOf(draw.Channel) != set) continue;
                if (!_maskMaterials.TryGetValue(draw.Channel, out Material material) || material == null) continue;
                cmd.DrawRenderer(draw.Renderer, material, draw.Submesh, 0);
            }
        }

        private static bool IsBuildingProp(MeshRenderer renderer)
        {
            string name = renderer.name.ToLowerInvariant();
            if (name.Contains("road") || name.Contains("terrain") || name.Contains("tree") ||
                name.Contains("grass") || name.Contains("rock") || name.Contains("tunnel") ||
                name.Contains("bridge") || name.Contains("fence") || name.Contains("rail") ||
                name.Contains("pier") || name.Contains("runway") || name.Contains("taxiway"))
                return false;

            if (name.Contains("city") || name.Contains("building") || name.Contains("tower") ||
                name.Contains("house") || name.Contains("apartment") || name.Contains("warehouse") ||
                name.Contains("factory") || name.Contains("hangar") || name.Contains("office"))
                return true;

            Vector3 size = renderer.bounds.size;
            return size.y >= Mathf.Max(8f, Plugin.StaticBuildingMinHeight.Value) &&
                   size.y > Mathf.Max(size.x, size.z) * 0.6f &&
                   size.x < 500f && size.z < 500f;
        }

        private static bool LooksLikeWater(Renderer renderer)
        {
            Material[] materials = renderer.sharedMaterials;
            for (int i = 0; i < materials.Length; i++)
            {
                Material material = materials[i];
                if (material == null || material.shader == null) continue;
                string name = material.shader.name;
                if (name.IndexOf("Water", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Ocean", StringComparison.OrdinalIgnoreCase) >= 0)
                    return true;
            }
            return false;
        }

        private void CreateWaterQuad()
        {
            _waterQuad = new Mesh { name = "NOBNV Water Quad", hideFlags = HideFlags.DontSave };
            _waterQuad.vertices = new[]
            {
                new Vector3(-0.5f, 0f, -0.5f),
                new Vector3(0.5f, 0f, -0.5f),
                new Vector3(0.5f, 0f, 0.5f),
                new Vector3(-0.5f, 0f, 0.5f),
            };
            _waterQuad.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            _waterQuad.RecalculateBounds();
        }

        private void DrawWaterQuad(CommandBuffer cmd, Camera camera)
        {
            if (_waterQuad == null || _map == null) return;
            if (!_maskMaterials.TryGetValue(Channel.Water, out Material material) || material == null) return;

            float size = Mathf.Max(_map.MapSize.x, _map.MapSize.y) * 2f + 20000f;
            Vector3 position = new Vector3(camera.transform.position.x, Datum.LocalSeaY, camera.transform.position.z);
            Matrix4x4 matrix = Matrix4x4.TRS(position, Quaternion.identity, new Vector3(size, 1f, size));
            cmd.DrawMesh(_waterQuad, matrix, material, 0, -1);
        }

        private static MaskSet MaskSetOf(Channel channel)
        {
            if (channel <= Channel.NeutralBuilding) return MaskSet.Ground;
            if (channel <= Channel.EnemySea) return MaskSet.AirSea;
            return MaskSet.GroundUnit;
        }

        private Material[] MaterialsOf(Renderer renderer)
        {
            if (_rendererMaterials.TryGetValue(renderer, out Material[] materials) && materials != null)
                return materials;
            materials = renderer.sharedMaterials;
            _rendererMaterials[renderer] = materials;
            return materials;
        }

        private bool IsOpaqueSubmesh(Material[] materials, int submesh, bool loose)
        {
            if (materials == null || submesh >= materials.Length) return false;
            return IsOpaqueMaterial(materials[submesh], loose);
        }

        private bool IsOpaqueMaterial(Material material, bool loose)
        {
            if (material == null) return false;
            Dictionary<Material, bool> cache = loose ? _opaqueLoose : _opaqueMaterials;
            if (cache.TryGetValue(material, out bool cached)) return cached;

            bool result = ComputeOpaque(material, loose);
            cache[material] = result;
            return result;
        }

        private static bool ComputeOpaque(Material material, bool loose)
        {
            if (material.renderQueue >= 3000) return false;

            string renderType = material.GetTag("RenderType", false, string.Empty);
            if (renderType.IndexOf("Transparent", StringComparison.OrdinalIgnoreCase) >= 0)
                return false;
            Shader shader = material.shader;
            if (shader != null)
            {
                string name = shader.name;
                if (name.IndexOf("Transparent", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Glass", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Light", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Flare", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Smoke", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Cloud", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Tracer", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Glow", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Beam", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Laser", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    name.IndexOf("Water", StringComparison.OrdinalIgnoreCase) >= 0)
                    return false;
            }

            if (loose) return true;

            if (renderType.Equals("Opaque", StringComparison.OrdinalIgnoreCase) && material.renderQueue < 3000)
                return true;

            if (material.HasProperty("_Surface") && material.GetFloat("_Surface") > 0.5f)
                return false;
            if (material.HasProperty("_ZWrite") && material.GetFloat("_ZWrite") < 0.5f)
                return false;
            if (material.HasProperty("_SrcBlend") && material.HasProperty("_DstBlend"))
            {
                float src = material.GetFloat("_SrcBlend");
                float dst = material.GetFloat("_DstBlend");
                if (dst > 0.5f || (src != 0f && src != 1f))
                    return false;
            }
            if (material.IsKeywordEnabled("_SURFACE_TYPE_TRANSPARENT") ||
                material.IsKeywordEnabled("_ALPHABLEND_ON") ||
                material.IsKeywordEnabled("_ALPHAPREMULTIPLY_ON"))
                return false;

            return true;
        }

        internal void DrawComposite(CommandBuffer cmd, Camera camera, RTHandle color)
        {
            if (!_hasVisible) return;
            if (_maskGround == null || _maskAirSea == null || _maskGroundUnit == null || _sceneDepth == null)
                return;

            SetOutlineProperties();
            cmd.SetGlobalTexture("_NOBNVMaskGround", _maskGround);
            cmd.SetGlobalTexture("_NOBNVMaskAirSea", _maskAirSea);
            cmd.SetGlobalTexture("_NOBNVMaskGroundUnit", _maskGroundUnit);
            cmd.SetGlobalTexture("_NOBNVDepthTex", _sceneDepth);
            cmd.SetRenderTarget(color);
            cmd.Blit(Texture2D.blackTexture, color, _outlineMaterial);
        }

        private void SetOutlineProperties()
        {
            if (_outlineMaterial == null) return;

            bool simple = Plugin.SimpleMode.Value;
            Color friendlyOutline = simple ? Plugin.SimpleFriendlyOutline.Value : Plugin.FriendlyBuildingOutline.Value;
            Color friendlyFill = simple ? Plugin.SimpleFriendlyFill.Value : Plugin.FriendlyBuildingFill.Value;
            Color enemyOutline = simple ? Plugin.SimpleEnemyOutline.Value : Plugin.EnemyBuildingOutline.Value;
            Color enemyFill = simple ? Plugin.SimpleEnemyFill.Value : Plugin.EnemyBuildingFill.Value;

            _outlineMaterial.SetColor("_NOBNVColor", Plugin.GroundOutline.Value);
            _outlineMaterial.SetColor("_NOBNVGroundFill", Plugin.GroundFill.Value);
            _outlineMaterial.SetFloat("_NOBNVGroundFillStrength", Plugin.GroundFillStrength.Value);

            _outlineMaterial.SetColor("_NOBNVFriendlyBuildingOutline", friendlyOutline);
            _outlineMaterial.SetColor("_NOBNVFriendlyBuildingFill", friendlyFill);
            _outlineMaterial.SetColor("_NOBNVEnemyBuildingOutline", enemyOutline);
            _outlineMaterial.SetColor("_NOBNVEnemyBuildingFill", enemyFill);
            _outlineMaterial.SetColor("_NOBNVNeutralBuildingOutline", Plugin.NeutralBuildingOutline.Value);
            _outlineMaterial.SetColor("_NOBNVNeutralBuildingFill", Plugin.NeutralBuildingFill.Value);
            _outlineMaterial.SetFloat("_NOBNVBuildingFillStrength", Plugin.BuildingFillStrength.Value);

            _outlineMaterial.SetColor("_NOBNVFriendlyAirOutline",
                simple ? friendlyOutline : Plugin.FriendlyAirOutline.Value);
            _outlineMaterial.SetColor("_NOBNVFriendlyAirFill",
                simple ? friendlyFill : Plugin.FriendlyAirFill.Value);
            _outlineMaterial.SetColor("_NOBNVEnemyAirOutline",
                simple ? enemyOutline : Plugin.EnemyAirOutline.Value);
            _outlineMaterial.SetColor("_NOBNVEnemyAirFill",
                simple ? enemyFill : Plugin.EnemyAirFill.Value);
            _outlineMaterial.SetColor("_NOBNVFriendlySeaOutline",
                simple ? friendlyOutline : Plugin.FriendlySeaOutline.Value);
            _outlineMaterial.SetColor("_NOBNVFriendlySeaFill",
                simple ? friendlyFill : Plugin.FriendlySeaFill.Value);
            _outlineMaterial.SetColor("_NOBNVEnemySeaOutline",
                simple ? enemyOutline : Plugin.EnemySeaOutline.Value);
            _outlineMaterial.SetColor("_NOBNVEnemySeaFill",
                simple ? enemyFill : Plugin.EnemySeaFill.Value);
            _outlineMaterial.SetColor("_NOBNVFriendlyGroundUnitOutline",
                simple ? friendlyOutline : Plugin.FriendlyGroundUnitOutline.Value);
            _outlineMaterial.SetColor("_NOBNVFriendlyGroundUnitFill",
                simple ? friendlyFill : Plugin.FriendlyGroundUnitFill.Value);
            _outlineMaterial.SetColor("_NOBNVEnemyGroundUnitOutline",
                simple ? enemyOutline : Plugin.EnemyGroundUnitOutline.Value);
            _outlineMaterial.SetColor("_NOBNVEnemyGroundUnitFill",
                simple ? enemyFill : Plugin.EnemyGroundUnitFill.Value);
            _outlineMaterial.SetColor("_NOBNVNeutralUnitOutline", Plugin.NeutralUnitOutline.Value);
            _outlineMaterial.SetColor("_NOBNVNeutralUnitFill", Plugin.NeutralUnitFill.Value);
            _outlineMaterial.SetFloat("_NOBNVUnitFillStrength", Plugin.UnitFillStrength.Value);

            _outlineMaterial.SetColor("_NOBNVCoastOutline", Plugin.CoastOutline.Value);
            _outlineMaterial.SetColor("_NOBNVSkyFill", Plugin.SkyFill.Value);
            _outlineMaterial.SetFloat("_NOBNVSkyFillStrength", Plugin.SkyFillStrength.Value);
            _outlineMaterial.SetFloat("_NOBNVOutlineIntensity", Plugin.OutlineIntensity.Value);
            _outlineMaterial.SetFloat("_NOBNVWidth", Plugin.Width.Value);
            _outlineMaterial.SetFloat("_NOBNVDepthScale", Plugin.DepthScale.Value);
            _outlineMaterial.SetFloat("_NOBNVMinStep", Plugin.MinStep.Value);
        }

        internal void ReportMissingShader()
        {
            if (_shaderErrorLogged) return;
            _shaderErrorLogged = true;
            LogEx.Error("VISR pass skipped: a shader material is missing.");
        }

        private void OnBeginCamera(ScriptableRenderContext context, Camera camera)
        {
            if (camera == null || camera != _camera || !ShouldDraw) return;
            UniversalAdditionalCameraData data = camera.GetUniversalAdditionalCameraData();
            if (data == null || data.renderType != CameraRenderType.Base || data.scriptableRenderer == null) return;
            data.scriptableRenderer.EnqueuePass(_maskPass);
            data.scriptableRenderer.EnqueuePass(_compositePass);
        }

        internal sealed class MaskPass : ScriptableRenderPass
        {
            private readonly TerrainFusionOutline _owner;

            internal MaskPass(TerrainFusionOutline owner)
            {
                _owner = owner;
                renderPassEvent = RenderPassEvent.AfterRenderingTransparents;
            }

            public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
            {
                if (_owner == null || !_owner.ShouldDraw) return;

                Camera camera = renderingData.cameraData.camera;
                ScriptableRenderer renderer = renderingData.cameraData.renderer;
                if (camera == null || renderer == null || renderer.cameraColorTargetHandle == null)
                {
                    _owner.ReportMissingShader();
                    return;
                }

                if (!_owner.EnsureTargets(camera.pixelWidth, camera.pixelHeight))
                    return;

                try
                {
                    _owner.RenderDepthPrepass(context, camera, renderingData.cullResults);
                }
                catch (Exception e)
                {
                    if (!_owner._prepassErrorLogged)
                    {
                        _owner._prepassErrorLogged = true;
                        LogEx.Warn("VISR depth prepass failed: " + e.Message);
                    }
                }

                CommandBuffer cmd = CommandBufferPool.Get("NOBNV VISR Masks");
                try
                {
                    _owner.RenderMasks(cmd, camera, renderer.cameraColorTargetHandle);
                    context.ExecuteCommandBuffer(cmd);
                }
                finally
                {
                    CommandBufferPool.Release(cmd);
                }
            }
        }

        internal sealed class CompositePass : ScriptableRenderPass
        {
            private readonly TerrainFusionOutline _owner;

            internal CompositePass(TerrainFusionOutline owner)
            {
                _owner = owner;
                renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing;
            }

            public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
            {
                if (_owner == null || !_owner.ShouldDraw) return;

                ScriptableRenderer renderer = renderingData.cameraData.renderer;
                if (renderer == null || renderer.cameraColorTargetHandle == null)
                {
                    _owner.ReportMissingShader();
                    return;
                }

                CommandBuffer cmd = CommandBufferPool.Get("NOBNV VISR Composite");
                try
                {
                    _owner.DrawComposite(cmd, renderingData.cameraData.camera, renderer.cameraColorTargetHandle);
                    context.ExecuteCommandBuffer(cmd);
                }
                finally
                {
                    CommandBufferPool.Release(cmd);
                }
            }
        }
    }
}
