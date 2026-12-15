using System;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using NOVISR.Core;
using NOVISR.Targets;

namespace NOVISR.Rendering
{
    /// <summary>
    /// Owns every GPU resource and all URP passes:
    ///   1. VisrMaskPass (AfterRenderingTransparents on mainCamera):
    ///        renders non-MSAA linear-eye-depth + R8 category mask via MRT, plus water.
    ///   2. VisrCockpitMaskPass (AfterRenderingOpaques on cockpit camera when
    ///        CenterLimit see-through cockpit is enabled): renders PhysicsLayers.Cockpit
    ///        opaque geometry into an R8 cockpit mask.
    ///   3. VisrCompositePass (AfterRenderingPostProcessing on cockpit camera when
    ///        see-through is active, or on mainCamera otherwise): composites Monochrome
    ///        or FullColor fills/outlines/noise/cone, blending over the cockpit at
    ///        configurable opacity (default 70%).
    /// </summary>
    internal sealed class VisrRenderer : IDisposable
    {
        private const float FarSentinel = 1000000f;
        private const float MaskSchemaVersion = 7f;

        private static readonly string[] RequiredCompositeProperties =
        {
            "_VisrMask", "_VisrDepth", "_VisrCockpitMask", "_SkyDepth", "_MaskSchema",
            "_SrcBlend", "_DstBlend", "_DebugMode",
            "_OutlineWidth", "_CoastOutlineColor",
            "_NoiseEnabled", "_NoiseStrength", "_NoiseTime",
            "_CenterLimitEnabled", "_CenterLimitHalfAngle", "_CenterLimitFeather",
            "_CenterLimitTanHalfFovY", "_CenterLimitAspect",
            "_CockpitMaskActive", "_CockpitOpacity", "_CockpitMaskYFlip",
        };

        private readonly VisrConfig _config;
        private readonly VisrState _state;
        private readonly TargetRegistry _registry;
        private readonly Palette _palette = new Palette();
        private readonly FrameBatcher _batcher = new FrameBatcher();
        private readonly VisrTargets _targets = new VisrTargets();
        private readonly ShaderBundle _bundle = new ShaderBundle();

        private Material[] _depthMaterials;
        private Material[] _depthMaterialsCullOff;
        private Material _depthIndirectMaterial;
        private Material _depthIndirectMaterialCullOff;
#if NOVISR_DEV
        private Material[] _probeMaterials;
#endif
        private Material _cockpitMaskMaterial;
        private Material _cockpitMaskMaterialCullOff;
        private Material _compositeMaterial;
        private Material[] _maskMaterials;
        private HiZCuller _hiZCuller;
        private readonly List<IndirectBatchDesc> _indirectDescs = new List<IndirectBatchDesc>(512);
        private GpuInstanceData[] _indirectInstancesCpu;
        private readonly RenderTargetIdentifier[] _mrtColors = new RenderTargetIdentifier[2];
        private Mesh _fullscreenQuad;
        private Mesh _fullscreenQuadFlipped;
        private VisrMaskPass _maskPass;
        private VisrCockpitMaskPass _cockpitMaskPass;
        private VisrCompositePass _compositePass;
        private bool _registered;
        private bool _ready;
        private bool _maskYFlipped;
        private bool _cockpitYFlipped;
        private float _maskCameraFov = 60f;
        private bool _maskPassConeScissorAllowed = true;
        private bool _loggedNoTargets;
        private bool _loggedFirstFrame;
        private bool _loggedCockpitCam;
        private string _lastMapName;
        private int _lastEnqueueFrame = -1;
        private int _lastMainCompositeFrame = -1;
        private int _lastCockpitEnqueueFrame = -1;
        private int _lastCockpitSeenFrame = -100;
        private int _cockpitMaskClearedFrame = -100;
        private int _cockpitMaskDrawnFrame = -100;
        private float _lastErrorTime;

        internal TargetRegistry Registry => _registry;
        internal VisrState State => _state;
        internal VisrConfig Config => _config;
        internal Palette Palette => _palette;
        internal VisrTargets Targets => _targets;
        internal FrameBatcher Batcher => _batcher;

#if NOVISR_DEV
        internal MaskReadback CreateMaskReadback()
        {
            if (_targets.Mask == null || _targets.Width <= 0 || _targets.Height <= 0)
                return null;

            try
            {
                RenderTexture mask = _targets.Mask;
                int width = mask.width;
                int height = mask.height;

                RenderTexture previous = RenderTexture.active;
                RenderTexture temporary = RenderTexture.GetTemporary(
                    width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
                Graphics.Blit(mask, temporary);

                RenderTexture.active = temporary;
                Texture2D texture = new Texture2D(width, height, TextureFormat.RGBA32, false, true);
                texture.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                texture.Apply(false, false);
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(temporary);

                Color32[] pixels = texture.GetPixels32();
                UnityEngine.Object.Destroy(texture);

                return new MaskReadback(width, height, pixels);
            }
            catch (Exception e)
            {
                Log.Warn("VISR mask readback failed: " + e);
                return null;
            }
        }
#endif

        internal VisrRenderer(VisrConfig config, VisrState state, TargetRegistry registry)
        {
            _config = config;
            _state = state;
            _registry = registry;

            try
            {
                LoadResources();
            }
            catch (Exception e)
            {
                Log.Error("VISR resource initialization failed: " + e);
                _ready = false;
            }

            RenderPipelineManager.beginCameraRendering += OnBeginCameraRendering;
            _registered = true;
        }

        // ------------------------------------------------------------------
        // Resources
        // ------------------------------------------------------------------

        private void LoadResources()
        {
            if (!_bundle.Load(ShaderBundle.PluginDirectory()))
                return;

            _depthMaterials = new Material[(int)VisrCategory.Count];
            _depthMaterialsCullOff = new Material[(int)VisrCategory.Count];
            for (int i = 0; i < _depthMaterials.Length; i++)
            {
                Material material = NewMaterial(_bundle.DepthShader, "NOVISR Depth " + (VisrCategory)i);
                material.SetFloat(ShaderIds.MaskValue, i / 255f);
                material.SetFloat(ShaderIds.Cull, (float)CullMode.Back);
                material.enableInstancing = true;
                _depthMaterials[i] = material;

                Material cullOff = NewMaterial(_bundle.DepthShader, "NOVISR Depth DoubleSided " + (VisrCategory)i);
                cullOff.SetFloat(ShaderIds.MaskValue, i / 255f);
                cullOff.SetFloat(ShaderIds.Cull, (float)CullMode.Off);
                cullOff.enableInstancing = true;
                _depthMaterialsCullOff[i] = cullOff;
            }

#if NOVISR_DEV
            _probeMaterials = new Material[(int)VisrCategory.Count];
            for (int i = 0; i < _probeMaterials.Length; i++)
            {
                Material material = NewMaterial(_bundle.ProbeShader, "NOVISR Probe " + (VisrCategory)i);
                material.SetFloat(ShaderIds.MaskValue, i / 255f);
                material.SetFloat(ShaderIds.Cull, (float)CullMode.Off);
                material.enableInstancing = true;
                _probeMaterials[i] = material;
            }
#endif

            _cockpitMaskMaterial = NewMaterial(_bundle.ProbeShader, "NOVISR Cockpit Mask");
            _cockpitMaskMaterial.SetFloat(ShaderIds.MaskValue, 1f);
            _cockpitMaskMaterial.SetFloat(ShaderIds.Cull, (float)CullMode.Back);
            _cockpitMaskMaterial.enableInstancing = true;

            _cockpitMaskMaterialCullOff = NewMaterial(_bundle.ProbeShader, "NOVISR Cockpit Mask DoubleSided");
            _cockpitMaskMaterialCullOff.SetFloat(ShaderIds.MaskValue, 1f);
            _cockpitMaskMaterialCullOff.SetFloat(ShaderIds.Cull, (float)CullMode.Off);
            _cockpitMaskMaterialCullOff.enableInstancing = true;

            _maskMaterials = new Material[(int)VisrCategory.Count];
            for (int i = 0; i < _maskMaterials.Length; i++)
            {
                Material material = NewMaterial(_bundle.MaskShader, "NOVISR Mask " + (VisrCategory)i);
                material.SetFloat(ShaderIds.MaskValue, i / 255f);
                material.enableInstancing = true;
                _maskMaterials[i] = material;
            }

            _compositeMaterial = NewMaterial(_bundle.CompositeShader, "NOVISR Composite");
            if (!ValidateCompositeMaterial())
            {
                Log.Error("VISR composite shader does not match this DLL. Rebuild unity/Build/novisr.shaders with tools/build-shaders.ps1.");
                _ready = false;
                return;
            }

            _fullscreenQuad = CreateFullscreenQuad(flipV: false);
            _fullscreenQuadFlipped = CreateFullscreenQuad(flipV: true);

            if (_bundle.SupportsHiZ)
            {
                _depthIndirectMaterial = NewMaterial(_bundle.DepthIndirectShader, "NOVISR Depth Indirect");
                _depthIndirectMaterial.SetFloat(ShaderIds.Cull, (float)CullMode.Back);

                _depthIndirectMaterialCullOff = NewMaterial(_bundle.DepthIndirectShader, "NOVISR Depth Indirect DoubleSided");
                _depthIndirectMaterialCullOff.SetFloat(ShaderIds.Cull, (float)CullMode.Off);

                _hiZCuller = new HiZCuller(_bundle.HiZCompute);
                if (!_hiZCuller.IsValid)
                {
                    _hiZCuller.Dispose();
                    _hiZCuller = null;
                }
            }

            _maskPass = new VisrMaskPass(this);
            _cockpitMaskPass = new VisrCockpitMaskPass(this);
            _compositePass = new VisrCompositePass(this);
            _ready = true;

            Log.Always(_hiZCuller != null
                ? "VISR renderer ready (GPU Hi-Z occlusion culling enabled)."
                : "VISR renderer ready (standard instanced fallback).");
        }

        private static Material NewMaterial(Shader shader, string name)
        {
            return new Material(shader)
            {
                name = name,
                hideFlags = HideFlags.DontSave,
            };
        }

        private bool ValidateCompositeMaterial()
        {
            bool valid = true;
            for (int i = 0; i < RequiredCompositeProperties.Length; i++)
            {
                string property = RequiredCompositeProperties[i];
                if (_compositeMaterial.HasProperty(property))
                    continue;

                valid = false;
                Log.Error("VISR composite shader is missing property '" + property + "'.");
            }

            return valid;
        }

        private static Mesh CreateFullscreenQuad(bool flipV)
        {
            Mesh mesh = new Mesh
            {
                name = flipV ? "NOVISR Fullscreen Quad Flipped" : "NOVISR Fullscreen Quad",
                hideFlags = HideFlags.DontSave,
            };
            mesh.vertices = new[]
            {
                new Vector3(-1f, -1f, 0f),
                new Vector3(1f, -1f, 0f),
                new Vector3(1f, 1f, 0f),
                new Vector3(-1f, 1f, 0f),
            };
            float bottomV = flipV ? 1f : 0f;
            float topV = flipV ? 0f : 1f;
            mesh.uv = new[]
            {
                new Vector2(0f, bottomV),
                new Vector2(1f, bottomV),
                new Vector2(1f, topV),
                new Vector2(0f, topV),
            };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateBounds();
            return mesh;
        }

        // ------------------------------------------------------------------
        // Camera hook
        // ------------------------------------------------------------------

        private void OnBeginCameraRendering(ScriptableRenderContext context, Camera camera)
        {
            try
            {
                if (!_ready || camera == null)
                    return;
                if (!_config.Enabled.Value || !_state.Active)
                    return;

                Camera main = FindMainCamera();
                if (main == null)
                    return;

                bool cockpitMode = IsCockpitMode();
#if NOVISR_DEV
                bool useCockpitMask = cockpitMode && !Diag.MaskDebug;
#else
                bool useCockpitMask = cockpitMode;
#endif

                if (camera == main)
                {
                    UniversalAdditionalCameraData data = camera.GetUniversalAdditionalCameraData();
                    if (data == null || data.renderType != CameraRenderType.Base || data.scriptableRenderer == null)
                        return;

                    _registry.Tick(true, camera);

                    if (!_registry.HasAnyTargets)
                    {
                        if (!_loggedNoTargets)
                        {
                            _loggedNoTargets = true;
                            Log.Warn("VISR is active but no targets have been classified yet.");
                        }
                        return;
                    }

                    _loggedNoTargets = false;
                    if (_lastEnqueueFrame == Time.frameCount)
                        return;

                    _lastEnqueueFrame = Time.frameCount;
                    data.scriptableRenderer.EnqueuePass(_maskPass);

                    bool deferCompositeToCockpitCam = cockpitMode && _lastCockpitSeenFrame >= Time.frameCount - 2;
                    // When the composite runs on the separate cockpit camera, scissoring
                    // the main-camera mask pass with the main aspect could clip pixels the
                    // cockpit composite still reads. Keep the mask pass full-screen there.
                    _maskPassConeScissorAllowed = !deferCompositeToCockpitCam;
                    if (!deferCompositeToCockpitCam)
                    {
                        if (useCockpitMask && (camera.cullingMask & (1 << PhysicsLayers.Cockpit)) != 0)
                            data.scriptableRenderer.EnqueuePass(_cockpitMaskPass);

                        _lastMainCompositeFrame = Time.frameCount;
                        data.scriptableRenderer.EnqueuePass(_compositePass);
                    }

                    return;
                }

                if (cockpitMode && _registry.HasAnyTargets && IsCockpitCamera(camera, main))
                {
                    UniversalAdditionalCameraData cockpitData = camera.GetUniversalAdditionalCameraData();
                    if (cockpitData == null || cockpitData.scriptableRenderer == null)
                        return;

                    _lastCockpitSeenFrame = Time.frameCount;
                    if (!_loggedCockpitCam)
                    {
                        _loggedCockpitCam = true;
                        Log.Always("VISR cockpit camera hooked: '" + camera.name + "' (" + cockpitData.renderType + ").");
                    }

                    if (_lastCockpitEnqueueFrame == Time.frameCount)
                        return;

                    _lastCockpitEnqueueFrame = Time.frameCount;
                    if (useCockpitMask)
                        cockpitData.scriptableRenderer.EnqueuePass(_cockpitMaskPass);

                    if (_lastMainCompositeFrame != Time.frameCount)
                        cockpitData.scriptableRenderer.EnqueuePass(_compositePass);
                }
            }
            catch (Exception e)
            {
                ReportError("camera hook", e);
            }
        }

        private static Camera FindMainCamera()
        {
            Camera main = null;
            try
            {
                CameraStateManager manager = SceneSingleton<CameraStateManager>.i;
                if (manager != null)
                    main = manager.mainCamera;
            }
            catch
            {
                // Scene not ready.
            }

            if (main == null)
                main = Camera.main;

            return main;
        }

        private static bool IsCockpitCamera(Camera camera, Camera main)
        {
            if (camera == null || main == null || camera == main)
                return false;
            if (camera.targetTexture != null)
                return false;
            if ((camera.cullingMask & (1 << PhysicsLayers.Cockpit)) == 0)
                return false;

            return (camera.transform.position - main.transform.position).sqrMagnitude < 4f;
        }

        private static bool IsCockpitMode()
        {
            try
            {
                return CameraStateManager.cameraMode == CameraMode.cockpit;
            }
            catch
            {
                return false;
            }
        }

        private bool IsCockpitSeeThroughActive()
        {
            return _config.CenterLimitEnabled.Value &&
                   _config.CenterLimitCockpitOverlay.Value &&
#if NOVISR_DEV
                   !Diag.MaskDebug &&
#endif
                   _config.CenterLimitCockpitOpacity.Value > 0.001f &&
                   IsCockpitMode();
        }

#if NOVISR_DEV
        private void DrawForceMarkers(CommandBuffer cmd, Camera camera)
        {
            if (_fullscreenQuad == null || camera == null || _registry.Units == null)
                return;

            Transform cameraTransform = camera.transform;
            Quaternion rotation = cameraTransform.rotation;
            Vector3 cameraPosition = cameraTransform.position;
            HashSet<Unit> unitMarkers = new HashSet<Unit>();
            int markers = 0;

            for (int i = 0; i < _registry.Units.Count && markers < 96; i++)
            {
                TargetEntry entry = _registry.Units[i];
                if (entry == null || entry.Transform == null)
                    continue;

                Vector3 position = entry.Transform.position;
                if ((position - cameraPosition).sqrMagnitude > 4000000f)
                    continue;

                cmd.DrawMesh(_fullscreenQuad,
                    Matrix4x4.TRS(position, rotation, new Vector3(1.5f, 1.5f, 1f)),
                    _probeMaterials[(int)entry.Category], 0, 0);
                markers++;

                if (entry.OwnerUnit != null && unitMarkers.Add(entry.OwnerUnit) &&
                    entry.OwnerUnit.transform != null)
                {
                    Vector3 unitPosition = entry.OwnerUnit.transform.position + Vector3.up * 4f;
                    cmd.DrawMesh(_fullscreenQuad,
                        Matrix4x4.TRS(unitPosition, rotation, new Vector3(4f, 4f, 1f)),
                        _probeMaterials[(int)entry.Category], 0, 0);
                    markers++;
                }
            }
        }
#endif

        private static Unit GetCockpitHiddenUnit()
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

        private bool ShouldRender()
        {
            return _ready && _state.Active && _config.Enabled.Value && _registry.HasAnyTargets;
        }

        // ------------------------------------------------------------------
        // Mask pass
        // ------------------------------------------------------------------

        internal void ExecuteMask(ScriptableRenderContext context, ref RenderingData renderingData)
        {
            try
            {
                if (!ShouldRender())
                    return;

                Camera camera = renderingData.cameraData.camera;
                ScriptableRenderer renderer = renderingData.cameraData.renderer;
                if (camera == null || renderer == null || renderer.cameraColorTargetHandle == null)
                    return;

                RenderTextureDescriptor descriptor = renderingData.cameraData.cameraTargetDescriptor;
                if (!_targets.Ensure(descriptor.width, descriptor.height))
                    return;

                if (_lastMapName != _registry.MapName)
                {
                    _lastMapName = _registry.MapName;
                    _batcher.Reset();
                }

                _palette.Refresh(_config);
                _maskCameraFov = camera.fieldOfView;

#if NOVISR_DEV
                bool maskDebug = Diag.MaskDebug;
#else
                const bool maskDebug = false;
#endif
                bool cockpitMode = IsCockpitMode();
                bool useCockpitMask = cockpitMode && !maskDebug;
                bool collectCockpit = useCockpitMask || (maskDebug && _config.CenterLimitCockpitOverlay.Value && cockpitMode);
                bool useHiZ = _config.HiZOcclusionCulling.Value &&
                              _hiZCuller != null &&
                              _depthIndirectMaterial != null &&
#if NOVISR_DEV
                              !(maskDebug && Diag.ForceUnits) &&
                              !(maskDebug && Diag.MaskAll) &&
#endif
                              _targets.EnsureHiZ(descriptor.width, descriptor.height);

                bool allowScissor = true;
#if NOVISR_DEV
                allowScissor = !maskDebug && !Diag.MaskAll && !Diag.ForceUnits;
#endif
                float maskAspect = descriptor.height > 0
                    ? (float)descriptor.width / descriptor.height
                    : 1f;
                Rect maskScissor = default;
                bool useConeScissor = allowScissor &&
                                      _maskPassConeScissorAllowed &&
                                      TryGetCenterConeScissorRect(
                                          _maskCameraFov, maskAspect,
                                          _targets.Width, _targets.Height,
                                          out maskScissor);

#if NOVISR_DEV
                long t0 = maskDebug ? Stopwatch.GetTimestamp() : 0L;
#endif
                _batcher.Build(_registry, camera, _targets.Height, GetCockpitHiddenUnit(),
                    _config,
#if NOVISR_DEV
                    maskDebug && Diag.MaskAll,
#else
                    false,
#endif
                    maskDebug,
                    collectCockpit,
                    useHiZ);

                // No mid/far instances means the Hi-Z path has nothing to cull.
                // Skipping it lets the mask/depth clears be limited to the cone too.
                if (useHiZ && _batcher.IndirectBatchCount == 0)
                    useHiZ = false;
#if NOVISR_DEV
                long t1 = maskDebug ? Stopwatch.GetTimestamp() : 0L;
#endif
                _maskYFlipped = renderingData.cameraData.IsCameraProjectionMatrixFlipped();

#if NOVISR_DEV
                long t2 = 0L;
                long t3 = 0L;
#endif
                CommandBuffer cmd = CommandBufferPool.Get("NOVISR Mask");
                try
                {
                    RenderDepthPrepass(cmd, camera, useHiZ, maskDebug, useConeScissor, maskScissor);
                    RenderMask(cmd, camera, renderer);
                    RenderCockpitUnitMask(cmd, camera, renderer, useCockpitMask);
#if NOVISR_DEV
                    t2 = maskDebug ? Stopwatch.GetTimestamp() : 0L;
#endif
                    context.ExecuteCommandBuffer(cmd);
#if NOVISR_DEV
                    t3 = maskDebug ? Stopwatch.GetTimestamp() : 0L;
#endif
                }
                finally
                {
                    CommandBufferPool.Release(cmd);
                }

                if (!_loggedFirstFrame)
                {
                    _loggedFirstFrame = true;
                    Log.Always(string.Format(
                        "VISR first mask: visible={0}, parts={1}, batches={2}, direct={3}, rt={4}x{5}, map='{6}'.",
                        _batcher.VisibleCount, _batcher.DrawnPartCount, _batcher.ActiveBatchCount,
                        _batcher.SkinnedCount, _targets.Width, _targets.Height, _registry.MapName));
                }

#if NOVISR_DEV
                if (maskDebug && Time.frameCount % 120 == 0)
                {
                    double msScale = 1000.0 / Stopwatch.Frequency;
                    double buildMs = (t1 - t0) * msScale;
                    double recordMs = (t2 - t1) * msScale;
                    double execMs = (t3 - t2) * msScale;

                    Log.Always(string.Format(
                        "VISR mask debug: mode={0}, fov={1:F0}, visible={2}, parts={3}, batches={4}, direct={5}, cockpitParts={6}, entries={7}; cpu(ms): build={8:F2}, record={9:F2}, exec={10:F2}; registry: terrain={11}, props={12}, unitEntries={13}, unitGroups={14}; byCat={15}.",
                        cockpitMode ? "cockpit" : "ext", camera.fieldOfView,
                        _batcher.VisibleCount, _batcher.DrawnPartCount, _batcher.ActiveBatchCount,
                        _batcher.SkinnedCount, _batcher.CockpitPartCount, _batcher.EntryCount,
                        buildMs, recordMs, execMs,
                        _registry.TerrainCount, _registry.StaticCount, _registry.UnitCount,
                        _registry.UnitGroupCount, _batcher.FormatCategoryCounts()));
                    Log.Always(string.Format(
                        "VISR mask cull: lodGroups={0}, fallback={1}, partial={2} [{3}], unbound={4}, lodDrawn={5}; skipped: disabled={6}, inactive={7}, layer={8}, cockpit={9}, otherLod={10}, frustum={11}, smallStatic={12}, smallUnit={13}, dist={14}, cone={15}; drawSkips: {16}{17}.",
                        _batcher.LodGroupCount, _batcher.LodFallbackGroups, _batcher.LodPartialGroups,
                        _batcher.FormatPartialLodExamples(), _batcher.UnboundLodEntries,
                        _batcher.DrawnLodEntries, _batcher.SkippedDisabled, _batcher.SkippedInactive,
                        _batcher.SkippedLayer, _batcher.SkippedCockpit, _batcher.SkippedOtherLod,
                        _batcher.SkippedFrustum, _batcher.SkippedSmallStatic, _batcher.SkippedSmallUnit,
                        _batcher.SkippedDistance, _batcher.SkippedCone, _batcher.FormatDrawSkips(),
                        useHiZ && _hiZCuller != null
                            ? string.Format("; hiZ: p1Batches={0}, indBatches={1}, indInst={2}, gpuVis={3}, gpuCull={4}",
                                _batcher.Phase1BatchCount, _batcher.IndirectBatchCount, _indirectDescs.Count > 0 ? CountIndirectInstances() : 0,
                                _hiZCuller.LastDebugVisible, _hiZCuller.LastDebugOccluded)
                            : string.Empty));
                }

                if (maskDebug && Time.frameCount % 300 == 0)
                {
                    _registry.LogVisibleUnregistered(camera);
                }
#endif
            }
            catch (Exception e)
            {
                SafeRestoreCameraTarget(context, renderingData.cameraData.renderer);
                ReportError("mask pass", e);
            }
        }

        private int CountIndirectInstances()
        {
            int count = 0;
            for (int i = 0; i < _indirectDescs.Count; i++)
                count += _indirectDescs[i].Count;
            return count;
        }

        private void RenderDepthPrepass(
            CommandBuffer cmd,
            Camera camera,
            bool useHiZ,
            bool enableDebugStats,
            bool useConeScissor,
            Rect coneScissor)
        {
            // The composite only reads inside the center cone, so without Hi-Z the
            // clears can be limited to that scissor too. With Hi-Z the pyramid still
            // consumes the full depth target, so keep full-screen clears there.
            bool scissorClears = useConeScissor && !useHiZ;
            cmd.SetRenderTarget(_targets.Depth.colorBuffer, _targets.Depth.depthBuffer);
            if (scissorClears)
                cmd.EnableScissorRect(coneScissor);
            else
                cmd.DisableScissorRect();
            cmd.ClearRenderTarget(true, true, new Color(FarSentinel, 0f, 0f, 1f));

            cmd.SetRenderTarget(_targets.Mask.colorBuffer);
            if (scissorClears)
                cmd.EnableScissorRect(coneScissor);
            else
                cmd.DisableScissorRect();
            cmd.ClearRenderTarget(false, true, Color.clear);

            _mrtColors[0] = _targets.Depth.colorBuffer;
            _mrtColors[1] = _targets.Mask.colorBuffer;
            cmd.SetRenderTarget(_mrtColors, _targets.Depth.depthBuffer);

            // Composite only reads mask/depth inside the center cone. Scissoring the
            // mask pass to the cone's screen-space bounding box (plus outline margin)
            // is pixel-identical for every pixel the composite can emit.
            if (useConeScissor)
                cmd.EnableScissorRect(coneScissor);

            if (!useHiZ)
            {
                _batcher.DrawCombined(cmd, _depthMaterials, _depthMaterialsCullOff);
                return;
            }

            _batcher.DrawPhase1Occluders(cmd, _depthMaterials, _depthMaterialsCullOff);
            int indirectCount = _batcher.PackIndirectInstances(_indirectDescs, ref _indirectInstancesCpu);
            if (indirectCount > 0)
            {
                _hiZCuller.Execute(
                    cmd,
                    camera,
                    _maskYFlipped,
                    _targets,
                    _mrtColors,
                    _indirectDescs,
                    _indirectInstancesCpu,
                    indirectCount,
                    _depthIndirectMaterial,
                    _depthIndirectMaterialCullOff,
                    enableDebugStats);
            }
        }

        private void RenderMask(CommandBuffer cmd, Camera camera, ScriptableRenderer renderer)
        {
            DrawWater(cmd, camera, _depthMaterialsCullOff[(int)VisrCategory.Water]);

#if NOVISR_DEV
            if (Diag.ForceUnits && Diag.MaskDebug)
            {
                cmd.SetRenderTarget(_targets.Mask.colorBuffer);
                _batcher.DrawUnitMask(cmd, _probeMaterials);
                DrawForceMarkers(cmd, camera);
            }
#endif

            cmd.DisableScissorRect();
            RestoreCameraTarget(cmd, renderer);
        }

        private void DrawWater(CommandBuffer cmd, Camera camera, Material material)
        {
            if (material == null)
                return;

            if (!_registry.Water.TryGetDraw(camera, _registry.MapSize, out Mesh mesh, out Matrix4x4 matrix))
                return;

            if (mesh == null)
                return;

            int submeshCount = mesh.subMeshCount;
            for (int i = 0; i < submeshCount; i++)
                cmd.DrawMesh(mesh, matrix, material, i, 0);
        }

        private void RenderCockpitUnitMask(
            CommandBuffer cmd,
            Camera camera,
            ScriptableRenderer renderer,
            bool seeThrough)
        {
            if (!seeThrough || _cockpitMaskMaterial == null)
                return;

            if (!_targets.EnsureCockpitMask(_targets.Width, _targets.Height))
                return;

            cmd.SetRenderTarget(_targets.CockpitMask.colorBuffer);
            if (_cockpitMaskClearedFrame != Time.frameCount)
            {
                cmd.ClearRenderTarget(false, true, Color.clear);
                _cockpitMaskClearedFrame = Time.frameCount;
            }

            bool separateCockpitCam = _lastCockpitSeenFrame >= Time.frameCount - 2;
            bool targetFlip = separateCockpitCam ? _cockpitYFlipped : _maskYFlipped;

            if (_batcher.CockpitPartCount > 0)
            {
                if (targetFlip != _maskYFlipped)
                {
                    cmd.SetViewProjectionMatrices(
                        camera.worldToCameraMatrix,
                        GL.GetGPUProjectionMatrix(camera.projectionMatrix, targetFlip));
                }

                _batcher.DrawCockpitMainMask(cmd, _cockpitMaskMaterial, _cockpitMaskMaterialCullOff);

                if (targetFlip != _maskYFlipped)
                {
                    cmd.SetViewProjectionMatrices(
                        camera.worldToCameraMatrix,
                        GL.GetGPUProjectionMatrix(camera.projectionMatrix, _maskYFlipped));
                }
            }

            _cockpitMaskDrawnFrame = Time.frameCount;
            if (!separateCockpitCam)
                _cockpitYFlipped = _maskYFlipped;

            RestoreCameraTarget(cmd, renderer);
        }

        // ------------------------------------------------------------------
        // Cockpit mask pass (F-35 see-through overlay)
        // ------------------------------------------------------------------

        internal void ExecuteCockpitMask(ScriptableRenderContext context, ref RenderingData renderingData)
        {
            try
            {
#if NOVISR_DEV
                if (!ShouldRender() || !IsCockpitMode() || Diag.MaskDebug)
#else
                if (!ShouldRender() || !IsCockpitMode())
#endif
                    return;

                Camera camera = renderingData.cameraData.camera;
                ScriptableRenderer renderer = renderingData.cameraData.renderer;
                if (camera == null || renderer == null || renderer.cameraColorTargetHandle == null)
                    return;

                if (_cockpitMaskMaterial == null)
                    return;

                RenderTextureDescriptor descriptor = renderingData.cameraData.cameraTargetDescriptor;
                if (!_targets.EnsureCockpitMask(descriptor.width, descriptor.height))
                    return;

                if ((camera.cullingMask & (1 << PhysicsLayers.Cockpit)) == 0)
                    return;

                _cockpitYFlipped = renderingData.cameraData.IsCameraProjectionMatrixFlipped();
                _cockpitMaskDrawnFrame = Time.frameCount;

                bool needClear = _cockpitMaskClearedFrame != Time.frameCount;
                _cockpitMaskClearedFrame = Time.frameCount;

                CommandBuffer cmd = CommandBufferPool.Get("NOVISR Cockpit Mask");
                try
                {
                    cmd.SetRenderTarget(_targets.CockpitMask.colorBuffer);
                    if (needClear)
                        cmd.ClearRenderTarget(false, true, Color.clear);
                    _batcher.DrawCockpitOverlayMask(cmd, _cockpitMaskMaterial, _cockpitMaskMaterialCullOff);
                    RestoreCameraTarget(cmd, renderer);
                    context.ExecuteCommandBuffer(cmd);
                }
                finally
                {
                    CommandBufferPool.Release(cmd);
                }
            }
            catch (Exception e)
            {
                SafeRestoreCameraTarget(context, renderingData.cameraData.renderer);
                ReportError("cockpit mask pass", e);
            }
        }

        private static void RestoreCameraTarget(CommandBuffer cmd, ScriptableRenderer renderer)
        {
            RTHandle color = renderer.cameraColorTargetHandle;
            RTHandle depth = renderer.cameraDepthTargetHandle;
            if (depth != null)
                cmd.SetRenderTarget(color, depth);
            else
                cmd.SetRenderTarget(color);
        }

        private void SafeRestoreCameraTarget(ScriptableRenderContext context, ScriptableRenderer renderer)
        {
            if (renderer == null || renderer.cameraColorTargetHandle == null)
                return;

            CommandBuffer cmd = CommandBufferPool.Get("NOVISR Restore");
            try
            {
                if (_targets.Width > 0 && _targets.Height > 0)
                    cmd.DisableScissorRect();
                RestoreCameraTarget(cmd, renderer);
                context.ExecuteCommandBuffer(cmd);
            }
            catch
            {
                // Nothing else we can do; the next URP pass will configure its own target.
            }
            finally
            {
                CommandBufferPool.Release(cmd);
            }
        }

        // ------------------------------------------------------------------
        // Composite pass
        // ------------------------------------------------------------------

        internal void ExecuteComposite(ScriptableRenderContext context, ref RenderingData renderingData)
        {
            try
            {
                if (!ShouldRender())
                    return;

                ScriptableRenderer renderer = renderingData.cameraData.renderer;
                if (renderer == null || renderer.cameraColorTargetHandle == null)
                    return;

                if (_targets.Depth == null || _targets.Mask == null || _compositeMaterial == null)
                    return;

                Camera camera = renderingData.cameraData.camera;
                if (camera == null)
                    return;

                RenderTextureDescriptor descriptor = renderingData.cameraData.cameraTargetDescriptor;
                float aspect = descriptor.height > 0
                    ? (float)descriptor.width / descriptor.height
                    : Mathf.Max(0.1f, camera.aspect);
                ApplyCompositeProperties(aspect);

                bool allowScissor = true;
#if NOVISR_DEV
                allowScissor = !Diag.MaskDebug && !Diag.MaskAll && !Diag.ForceUnits;
#endif
                Rect compositeScissor = default;
                bool useConeScissor = allowScissor &&
                                      TryGetCenterConeScissorRect(
                                          _maskCameraFov, aspect,
                                          descriptor.width, descriptor.height,
                                          out compositeScissor);

                CommandBuffer cmd = CommandBufferPool.Get("NOVISR Composite");
                try
                {
                    RTHandle color = renderer.cameraColorTargetHandle;
                    cmd.SetRenderTarget(color);

                    bool compositeYFlipped = renderingData.cameraData.IsCameraProjectionMatrixFlipped();
                    bool flipV = SystemInfo.graphicsUVStartsAtTop && (_maskYFlipped == compositeYFlipped);
                    Mesh quad = flipV ? _fullscreenQuadFlipped : _fullscreenQuad;

                    if (useConeScissor)
                        cmd.EnableScissorRect(compositeScissor);
                    cmd.DrawMesh(quad, Matrix4x4.identity, _compositeMaterial, 0, 0);
                    if (useConeScissor)
                        cmd.DisableScissorRect();
                    context.ExecuteCommandBuffer(cmd);
                }
                finally
                {
                    CommandBufferPool.Release(cmd);
                }
            }
            catch (Exception e)
            {
                ReportError("composite pass", e);
            }
        }

        /// <summary>
        /// Screen-space bounding box of the center-limit cone, expanded by the
        /// maximum outline sample radius. Returns false when the whole target must
        /// be drawn (feature off, cone covering the screen, or invalid size).
        /// </summary>
        private bool TryGetCenterConeScissorRect(
            float fovY,
            float aspect,
            int width,
            int height,
            out Rect scissor)
        {
            scissor = new Rect(0f, 0f, width, height);
            if (!_config.CenterLimitEnabled.Value || width <= 0 || height <= 0)
                return false;

            float halfAngle = Mathf.Clamp(_config.CenterLimitAngle.Value, 1f, 180f) * 0.5f * Mathf.Deg2Rad;
            if (halfAngle >= Mathf.PI * 0.5f - 0.001f)
                return false;

            float tanHalfFovY = Mathf.Tan(Mathf.Clamp(fovY, 1f, 179f) * 0.5f * Mathf.Deg2Rad);
            if (tanHalfFovY <= 0.00001f)
                return false;

            float tanHalfAngle = Mathf.Tan(halfAngle);
            float safeAspect = Mathf.Max(0.1f, aspect);
            float halfNdcX = tanHalfAngle / (tanHalfFovY * safeAspect);
            float halfNdcY = tanHalfAngle / tanHalfFovY;

            // The shader samples up to OutlineWidth pixels away from each pixel that
            // lies inside the cone. Pad by that radius plus a little rounding room.
            float outlinePad = Mathf.Clamp(_config.OutlineWidth.Value, 0.5f, 6f) + 2f;
            float halfPxX = halfNdcX * width * 0.5f + outlinePad;
            float halfPxY = halfNdcY * height * 0.5f + outlinePad;

            int xMin = Mathf.Clamp(Mathf.FloorToInt(width * 0.5f - halfPxX), 0, width);
            int xMax = Mathf.Clamp(Mathf.CeilToInt(width * 0.5f + halfPxX), 0, width);
            int yMin = Mathf.Clamp(Mathf.FloorToInt(height * 0.5f - halfPxY), 0, height);
            int yMax = Mathf.Clamp(Mathf.CeilToInt(height * 0.5f + halfPxY), 0, height);

            if (xMax <= xMin || yMax <= yMin)
                return false;

            if (xMin == 0 && yMin == 0 && xMax == width && yMax == height)
                return false;

            scissor = new Rect(xMin, yMin, xMax - xMin, yMax - yMin);
            return true;
        }

        private void ApplyCompositeProperties(float aspect)
        {
            Material material = _compositeMaterial;

            material.SetTexture(ShaderIds.VisrMask, _targets.Mask);
            material.SetTexture(ShaderIds.VisrDepth, _targets.Depth);
            material.SetFloat(ShaderIds.SkyDepth, VisrTuning.SkyDepth);
            material.SetFloat(ShaderIds.MaskSchema, MaskSchemaVersion);

#if NOVISR_DEV
            bool maskDebug = Diag.MaskDebug;
            material.SetFloat(ShaderIds.DebugMode, maskDebug ? 1f : 0f);
            material.SetFloat(ShaderIds.SrcBlend, (float)(maskDebug ? BlendMode.SrcAlpha : BlendMode.One));
#else
            material.SetFloat(ShaderIds.DebugMode, 0f);
            material.SetFloat(ShaderIds.SrcBlend, (float)BlendMode.One);
#endif
            material.SetFloat(ShaderIds.DstBlend, (float)BlendMode.OneMinusSrcAlpha);

            material.SetVectorArray(ShaderIds.CatOutline, _palette.Outlines);
            material.SetVectorArray(ShaderIds.CatFill, _palette.Fills);
            material.SetColor(ShaderIds.CoastOutlineColor, _palette.CoastOutline);
            material.SetFloat(ShaderIds.OutlineWidth, _palette.Width);

            material.SetFloat(ShaderIds.NoiseEnabled, _config.NoiseEnabled.Value ? 1f : 0f);
            material.SetFloat(ShaderIds.NoiseStrength, Mathf.Clamp01(_config.NoiseStrength.Value));
            material.SetFloat(ShaderIds.NoiseTime,
                Mathf.Repeat(Time.unscaledTime * VisrTuning.NoiseFrameRate, 4096f));

            material.SetFloat(ShaderIds.CenterLimitEnabled, _config.CenterLimitEnabled.Value ? 1f : 0f);
            float halfAngleDegrees = Mathf.Clamp(_config.CenterLimitAngle.Value, 1f, 180f) * 0.5f;
            material.SetFloat(ShaderIds.CenterLimitHalfAngle, halfAngleDegrees * Mathf.Deg2Rad);
            material.SetFloat(ShaderIds.CenterLimitFeather, VisrTuning.CenterLimitFeatherDegrees * Mathf.Deg2Rad);
            material.SetFloat(ShaderIds.CenterLimitTanHalfFovY,
                Mathf.Tan(Mathf.Clamp(_maskCameraFov, 1f, 179f) * 0.5f * Mathf.Deg2Rad));
            material.SetFloat(ShaderIds.CenterLimitAspect, Mathf.Max(0.1f, aspect));

            bool cockpitMaskActive = IsCockpitMode() &&
#if NOVISR_DEV
                                     !Diag.MaskDebug &&
#endif
                                     _cockpitMaskDrawnFrame == Time.frameCount &&
                                     _targets.CockpitMask != null;
            if (cockpitMaskActive)
            {
                float cockpitOpacity = IsCockpitSeeThroughActive()
                    ? Mathf.Clamp01(_config.CenterLimitCockpitOpacity.Value)
                    : 0f;
                material.SetFloat(ShaderIds.CockpitMaskActive, 1f);
                material.SetTexture(ShaderIds.VisrCockpitMask, _targets.CockpitMask);
                material.SetFloat(ShaderIds.CockpitOpacity, cockpitOpacity);
                material.SetFloat(ShaderIds.CockpitMaskYFlip, (_cockpitYFlipped != _maskYFlipped) ? 1f : 0f);
            }
            else
            {
                material.SetFloat(ShaderIds.CockpitMaskActive, 0f);
                material.SetTexture(ShaderIds.VisrCockpitMask, Texture2D.blackTexture);
                material.SetFloat(ShaderIds.CockpitOpacity, 0f);
                material.SetFloat(ShaderIds.CockpitMaskYFlip, 0f);
            }
        }

        // ------------------------------------------------------------------
        // Diagnostics / lifetime
        // ------------------------------------------------------------------

        private void ReportError(string phase, Exception e)
        {
            if (Time.unscaledTime - _lastErrorTime < 5f)
                return;

            _lastErrorTime = Time.unscaledTime;
            Log.Error("VISR " + phase + " failed: " + e);
        }

        public void Dispose()
        {
            if (_registered)
            {
                RenderPipelineManager.beginCameraRendering -= OnBeginCameraRendering;
                _registered = false;
            }

            if (_depthMaterials != null)
            {
                for (int i = 0; i < _depthMaterials.Length; i++)
                    DestroySafe(_depthMaterials[i]);
                _depthMaterials = null;
            }

            if (_depthMaterialsCullOff != null)
            {
                for (int i = 0; i < _depthMaterialsCullOff.Length; i++)
                    DestroySafe(_depthMaterialsCullOff[i]);
                _depthMaterialsCullOff = null;
            }

#if NOVISR_DEV
            if (_probeMaterials != null)
            {
                for (int i = 0; i < _probeMaterials.Length; i++)
                    DestroySafe(_probeMaterials[i]);
                _probeMaterials = null;
            }
#endif

            DestroySafe(_depthIndirectMaterial);
            DestroySafe(_depthIndirectMaterialCullOff);
            DestroySafe(_cockpitMaskMaterial);
            DestroySafe(_cockpitMaskMaterialCullOff);
            DestroySafe(_compositeMaterial);
            DestroySafe(_fullscreenQuad);
            DestroySafe(_fullscreenQuadFlipped);

            if (_hiZCuller != null)
            {
                _hiZCuller.Dispose();
                _hiZCuller = null;
            }

            if (_maskMaterials != null)
            {
                for (int i = 0; i < _maskMaterials.Length; i++)
                    DestroySafe(_maskMaterials[i]);
                _maskMaterials = null;
            }

            _batcher.Reset();
            _targets.Dispose();
            _bundle.Dispose();
            _ready = false;
        }

        private static void DestroySafe(UnityEngine.Object obj)
        {
            if (obj != null)
                UnityEngine.Object.Destroy(obj);
        }

        private sealed class VisrMaskPass : ScriptableRenderPass
        {
            private readonly VisrRenderer _owner;

            internal VisrMaskPass(VisrRenderer owner)
            {
                _owner = owner;
                renderPassEvent = RenderPassEvent.AfterRenderingTransparents;
            }

            public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
            {
                _owner.ExecuteMask(context, ref renderingData);
            }
        }

        private sealed class VisrCockpitMaskPass : ScriptableRenderPass
        {
            private readonly VisrRenderer _owner;

            internal VisrCockpitMaskPass(VisrRenderer owner)
            {
                _owner = owner;
                renderPassEvent = RenderPassEvent.AfterRenderingOpaques;
            }

            public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
            {
                _owner.ExecuteCockpitMask(context, ref renderingData);
            }
        }

        private sealed class VisrCompositePass : ScriptableRenderPass
        {
            private readonly VisrRenderer _owner;

            internal VisrCompositePass(VisrRenderer owner)
            {
                _owner = owner;
                renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing;
            }

            public override void Execute(ScriptableRenderContext context, ref RenderingData renderingData)
            {
                _owner.ExecuteComposite(context, ref renderingData);
            }
        }
    }
}
