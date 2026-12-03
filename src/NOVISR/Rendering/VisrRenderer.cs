using System;
using System.Threading;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using NOVISR.Core;
using NOVISR.Targets;

namespace NOVISR.Rendering
{
    /// <summary>
    /// Owns every GPU resource and both URP passes.
    ///
    /// Frame flow (base camera only):
    ///   1. AfterRenderingTransparents:
    ///        - render a non-MSAA linear-eye-depth prepass of all opaque geometry
    ///          from the camera's culling results;
    ///        - render the VISR target set into an R8 category mask with depth
    ///          testing against that prepass;
    ///        - draw the water surface into the mask (coastline source only).
    ///   2. AfterRenderingPostProcessing:
    ///        - additive full-screen composite that turns the mask + depth into
    ///          silhouettes, category fills, sky fill and coastlines.
    ///
    /// Both steps use exactly one depth source and one classifier result, so a
    /// renderer can never be "solid in the mask but transparent in the depth".
    /// </summary>
    internal sealed class VisrRenderer : IDisposable
    {
        private const float FarSentinel = 1000000f;
        private const float SkyDepthThreshold = 500000f;

        private readonly VisrConfig _config;
        private readonly VisrState _state;
        private readonly TargetRegistry _registry;
        private readonly Palette _palette = new Palette();
        private readonly FrameBatcher _batcher = new FrameBatcher();
        private readonly VisrTargets _targets = new VisrTargets();
        private readonly ShaderBundle _bundle = new ShaderBundle();

        private int _packedMaskPass;
        private int _packedCompositePass;
        private Material _depthMaterial;
        private Material _compositeMaterial;
        private Material[] _maskMaterials;
        private Mesh _fullscreenQuad;
        private Mesh _fullscreenQuadFlipped;
        private VisrMaskPass _maskPass;
        private VisrCompositePass _compositePass;
        private bool _registered;
        private bool _ready;
        private bool _maskYFlipped;
        private bool _loggedNoTargets;
        private bool _loggedFirstFrame;
        private string _lastMapName;
        private int _lastEnqueueFrame = -1;
        private float _lastErrorTime;
        private int _configRevision;
        private int _appliedConfigRevision = -1;
        private ColorSpace _appliedColorSpace;
        private RenderTexture _boundMask;

        internal TargetRegistry Registry => _registry;
        internal VisrState State => _state;
        internal VisrConfig Config => _config;
        internal Palette Palette => _palette;
        internal VisrTargets Targets => _targets;
        internal FrameBatcher Batcher => _batcher;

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
            _config.File.SettingChanged += OnSettingChanged;
            _registered = true;
        }

        // ------------------------------------------------------------------
        // Resources
        // ------------------------------------------------------------------

        private void LoadResources()
        {
            if (!_bundle.Load(ShaderBundle.PluginDirectory()))
                return;

            _depthMaterial = NewMaterial(_bundle.DepthShader, "NOVISR Depth");
            _depthMaterial.enableInstancing = true;

            _maskMaterials = new Material[(int)VisrCategory.Count];
            for (int i = 0; i < _maskMaterials.Length; i++)
            {
                Material material = NewMaterial(_bundle.MaskShader, "NOVISR Mask " + (VisrCategory)i);
                material.SetFloat(ShaderIds.MaskValue, i / 255f);
                material.enableInstancing = true;
                _maskMaterials[i] = material;
            }

            _compositeMaterial = NewMaterial(_bundle.CompositeShader, "NOVISR Composite");
            _packedMaskPass = _maskMaterials[0].FindPass("NOVISR_PACKED_MASK");
            _packedCompositePass = _compositeMaterial.FindPass("NOVISR_PACKED_COMPOSITE");
            _fullscreenQuad = CreateFullscreenQuad(flipV: false);
            _fullscreenQuadFlipped = CreateFullscreenQuad(flipV: true);

            _maskPass = new VisrMaskPass(this);
            _compositePass = new VisrCompositePass(this);
            _ready = true;

            Log.Always("VISR renderer ready.");
        }

        private static Material NewMaterial(Shader shader, string name)
        {
            return new Material(shader)
            {
                name = name,
                hideFlags = HideFlags.DontSave,
            };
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
                if (!IsMainCamera(camera))
                    return;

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
                data.scriptableRenderer.EnqueuePass(_compositePass);
            }
            catch (Exception e)
            {
                ReportError("camera hook", e);
            }
        }

        private static bool IsMainCamera(Camera camera)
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

            return main != null && main == camera;
        }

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
                if (!_targets.Ensure(descriptor.width, descriptor.height, _packedMaskPass >= 0 && _packedCompositePass >= 0))
                    return;

                if (_lastMapName != _registry.MapName)
                {
                    _lastMapName = _registry.MapName;
                    _batcher.Reset();
                }

                _batcher.Build(_registry, camera, GetCockpitHiddenUnit(), _config);
                _maskYFlipped = renderingData.cameraData.IsCameraProjectionMatrixFlipped();

                CommandBuffer cmd = CommandBufferPool.Get("NOVISR Mask");
                try
                {
                    RenderDepthPrepass(cmd);
                    RenderMask(cmd, camera, renderer);
                    context.ExecuteCommandBuffer(cmd);
                }
                finally
                {
                    CommandBufferPool.Release(cmd);
                }

                if (!_loggedFirstFrame)
                {
                    _loggedFirstFrame = true;
                    Log.Always(string.Format(
                        "VISR first mask: visible={0}, parts={1}, batches={2}, direct={3}, rt={4}x{5}, map='{6}', packed={7}.",
                        _batcher.VisibleCount, _batcher.DrawnPartCount, _batcher.ActiveBatchCount,
                        _batcher.SkinnedCount, _targets.Width, _targets.Height, _registry.MapName, _targets.Packed));
                }

                if (_config.VerboseLogging.Value && Time.frameCount % 120 == 0)
                {
                    Log.Info(string.Format(
                        "VISR frame: visible={0}, parts={1}, batches={2}, direct={3}, rt={4}x{5}, map='{6}'.",
                        _batcher.VisibleCount, _batcher.DrawnPartCount, _batcher.ActiveBatchCount,
                        _batcher.SkinnedCount, _targets.Width, _targets.Height, _registry.MapName));
                }
            }
            catch (Exception e)
            {
                // Never leave URP rendering into the VISR depth/mask targets after
                // a failed pass: restore the camera targets first, then report.
                SafeRestoreCameraTarget(context, renderingData.cameraData.renderer);
                ReportError("mask pass", e);
            }
        }

        private void RenderDepthPrepass(CommandBuffer cmd)
        {
            // Render the depth prepass strictly from the classified solid batcher so
            // Depth and Mask contain identical geometry and non-solid transparent,
            // particle, cloud, or proxy materials never enter VISR depth.
            cmd.SetRenderTarget(_targets.Depth.colorBuffer, _targets.Depth.depthBuffer);
            cmd.ClearRenderTarget(true, true, new Color(FarSentinel, 0f, 0f, 1f));
            _batcher.DrawDepth(cmd, _depthMaterial);
        }

        private void RenderMask(CommandBuffer cmd, Camera camera, ScriptableRenderer renderer)
        {
            // The packed target is already bound and both channels were cleared in the prepass.
            int maskPass = _targets.Packed ? _packedMaskPass : 0;
            if (!_targets.Packed)
            {
                cmd.SetRenderTarget(_targets.Mask.colorBuffer, _targets.Depth.depthBuffer);
                cmd.ClearRenderTarget(false, true, Color.clear);
            }

            _batcher.Draw(cmd, _maskMaterials, maskPass);

            if (_registry.Water.TryGetDraw(camera, _registry.MapSize, out Mesh mesh, out Matrix4x4 matrix) && mesh != null)
            {
                int count = mesh.subMeshCount;
                DrawWater(cmd, mesh, matrix, count, _maskMaterials[(int)VisrCategory.Water], maskPass);
                // Both passes use the same water surface, including the camera-following proxy.
                if (!_targets.Packed)
                    cmd.SetRenderTarget(_targets.Depth.colorBuffer, _targets.Depth.depthBuffer);
                DrawWater(cmd, mesh, matrix, count, _depthMaterial, 0);
            }

            RestoreCameraTarget(cmd, renderer);
        }

        private static void DrawWater(CommandBuffer cmd, Mesh mesh, Matrix4x4 matrix, int submeshCount, Material material, int pass)
        {
            if (material == null)
                return;

            for (int i = 0; i < submeshCount; i++)
                cmd.DrawMesh(mesh, matrix, material, i, pass);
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

        private static void SafeRestoreCameraTarget(ScriptableRenderContext context, ScriptableRenderer renderer)
        {
            if (renderer == null || renderer.cameraColorTargetHandle == null)
                return;

            CommandBuffer cmd = CommandBufferPool.Get("NOVISR Restore");
            try
            {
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

                ApplyCompositeProperties();

                CommandBuffer cmd = CommandBufferPool.Get("NOVISR Composite");
                try
                {
                    RTHandle color = renderer.cameraColorTargetHandle;
                    cmd.SetRenderTarget(color);

                    // Match the mask's projection Y-flip against the composite destination:
                    // on UV-top-down APIs (D3D11), V must flip whenever both passes share
                    // the same Y-flip state (e.g., offscreen RT -> offscreen RT).
                    bool compositeYFlipped = renderingData.cameraData.IsCameraProjectionMatrixFlipped();
                    bool flipV = SystemInfo.graphicsUVStartsAtTop && (_maskYFlipped == compositeYFlipped);
                    Mesh quad = flipV ? _fullscreenQuadFlipped : _fullscreenQuad;

                    cmd.DrawMesh(quad, Matrix4x4.identity, _compositeMaterial, 0, _targets.Packed ? _packedCompositePass : 0);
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

        private void OnSettingChanged(object sender, EventArgs args)
        {
            Interlocked.Increment(ref _configRevision);
        }

        private void ApplyCompositeProperties()
        {
            int revision = Volatile.Read(ref _configRevision);
            ColorSpace colorSpace = QualitySettings.activeColorSpace;
            // VisrTargets recreates the mask and depth as a pair on resize.
            if (_appliedConfigRevision == revision && _appliedColorSpace == colorSpace &&
                ReferenceEquals(_boundMask, _targets.Mask))
                return;

            _palette.Refresh(_config);
            Material material = _compositeMaterial;
            Color[] outline = _palette.Outline;
            Color[] fill = _palette.Fill;
            float[] fillStrength = _palette.FillStrength;
            float[] width = _palette.Width;
            float[] intensity = _palette.Intensity;

            material.SetTexture(ShaderIds.VisrMask, _targets.Mask);
            material.SetTexture(ShaderIds.VisrDepth, _targets.Depth);
            material.SetFloat(ShaderIds.SkyDepth, SkyDepthThreshold);

            material.SetColor(ShaderIds.TerrainOutline, outline[(int)VisrCategory.Terrain]);
            material.SetColor(ShaderIds.TerrainFill, fill[(int)VisrCategory.Terrain]);
            material.SetFloat(ShaderIds.TerrainFillStrength, fillStrength[(int)VisrCategory.Terrain]);
            material.SetFloat(ShaderIds.TerrainWidth, width[(int)VisrCategory.Terrain]);
            material.SetFloat(ShaderIds.TerrainIntensity, intensity[(int)VisrCategory.Terrain]);
            material.SetFloat(ShaderIds.TerrainRidgeEnabled, _config.TerrainRidgeOutlines.Value ? 1f : 0f);
            material.SetFloat(ShaderIds.TerrainRidgeSensitivity, Mathf.Max(0.002f, _config.TerrainRidgeSensitivity.Value));
            material.SetFloat(ShaderIds.TerrainRidgeIntensity, Mathf.Max(0f, _config.TerrainRidgeIntensity.Value));

            material.SetColor(ShaderIds.FriendlyOutline, outline[(int)VisrCategory.Friendly]);
            material.SetColor(ShaderIds.FriendlyFill, fill[(int)VisrCategory.Friendly]);
            material.SetFloat(ShaderIds.FriendlyFillStrength, fillStrength[(int)VisrCategory.Friendly]);
            material.SetFloat(ShaderIds.FriendlyWidth, width[(int)VisrCategory.Friendly]);
            material.SetFloat(ShaderIds.FriendlyIntensity, intensity[(int)VisrCategory.Friendly]);

            material.SetColor(ShaderIds.EnemyOutline, outline[(int)VisrCategory.Enemy]);
            material.SetColor(ShaderIds.EnemyFill, fill[(int)VisrCategory.Enemy]);
            material.SetFloat(ShaderIds.EnemyFillStrength, fillStrength[(int)VisrCategory.Enemy]);
            material.SetFloat(ShaderIds.EnemyWidth, width[(int)VisrCategory.Enemy]);
            material.SetFloat(ShaderIds.EnemyIntensity, intensity[(int)VisrCategory.Enemy]);

            material.SetColor(ShaderIds.NeutralOutline, outline[(int)VisrCategory.Neutral]);
            material.SetColor(ShaderIds.NeutralFill, fill[(int)VisrCategory.Neutral]);
            material.SetFloat(ShaderIds.NeutralFillStrength, fillStrength[(int)VisrCategory.Neutral]);
            material.SetFloat(ShaderIds.NeutralWidth, width[(int)VisrCategory.Neutral]);
            material.SetFloat(ShaderIds.NeutralIntensity, intensity[(int)VisrCategory.Neutral]);

            material.SetColor(ShaderIds.SkyFill, _palette.SkyFill);
            material.SetFloat(ShaderIds.SkyFillStrength, _palette.SkyFillStrength);
            material.SetColor(ShaderIds.CoastColor, _palette.Coast);
            material.SetFloat(ShaderIds.CoastWidth, _palette.CoastWidth);
            material.SetFloat(ShaderIds.CoastStrength, _palette.CoastStrength);
            _boundMask = _targets.Mask;
            _appliedColorSpace = colorSpace;
            _appliedConfigRevision = revision;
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
                _config.File.SettingChanged -= OnSettingChanged;
                _registered = false;
            }

            DestroySafe(_depthMaterial);
            DestroySafe(_compositeMaterial);
            DestroySafe(_fullscreenQuad);
            DestroySafe(_fullscreenQuadFlipped);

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
