using System;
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

        private Material _depthMaterial;
        private Material _compositeMaterial;
        private Material[] _maskMaterials;
        private Mesh _fullscreenQuad;
        private VisrMaskPass _maskPass;
        private VisrCompositePass _compositePass;
        private bool _registered;
        private bool _ready;
        private bool _loggedNoTargets;
        private bool _loggedFirstFrame;
        private string _lastMapName;
        private int _lastEnqueueFrame = -1;
        private float _lastErrorTime;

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
            _fullscreenQuad = CreateFullscreenQuad();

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

        private static Mesh CreateFullscreenQuad()
        {
            Mesh mesh = new Mesh
            {
                name = "NOVISR Fullscreen Quad",
                hideFlags = HideFlags.DontSave,
            };
            mesh.vertices = new[]
            {
                new Vector3(-1f, -1f, 0f),
                new Vector3(1f, -1f, 0f),
                new Vector3(1f, 1f, 0f),
                new Vector3(-1f, 1f, 0f),
            };
            mesh.uv = new[]
            {
                new Vector2(0f, 0f),
                new Vector2(1f, 0f),
                new Vector2(1f, 1f),
                new Vector2(0f, 1f),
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

                _registry.Tick(true, camera);
                if (_lastMapName != _registry.MapName)
                {
                    _lastMapName = _registry.MapName;
                    _batcher.Reset();
                }

                _palette.Refresh(_config);
                _batcher.Build(_registry, camera, _config);

                RenderDepthPrepass(context, camera, renderingData.cullResults);

                CommandBuffer cmd = CommandBufferPool.Get("NOVISR Mask");
                try
                {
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
                        "VISR first mask: visible={0}, parts={1}, batches={2}, skinned={3}, rt={4}x{5}, map='{6}'.",
                        _batcher.VisibleCount, _batcher.DrawnPartCount, _batcher.ActiveBatchCount,
                        _batcher.SkinnedCount, _targets.Width, _targets.Height, _registry.MapName));
                }

                if (_config.VerboseLogging.Value && Time.frameCount % 120 == 0)
                {
                    Log.Info(string.Format(
                        "VISR frame: visible={0}, parts={1}, batches={2}, skinned={3}, rt={4}x{5}, map='{6}'.",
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

        private void RenderDepthPrepass(ScriptableRenderContext context, Camera camera, CullingResults cullResults)
        {
            CommandBuffer clear = CommandBufferPool.Get("NOVISR Depth Clear");
            try
            {
                clear.SetRenderTarget(_targets.Depth.colorBuffer, _targets.Depth.depthBuffer);
                clear.ClearRenderTarget(true, true, new Color(FarSentinel, 0f, 0f, 1f));
                context.ExecuteCommandBuffer(clear);
            }
            finally
            {
                CommandBufferPool.Release(clear);
            }

            var sorting = new SortingSettings(camera)
            {
                criteria = SortingCriteria.CommonOpaque,
            };

            var drawing = new DrawingSettings(new ShaderTagId("UniversalForward"), sorting)
            {
                overrideMaterial = _depthMaterial,
                overrideMaterialPassIndex = 0,
                enableDynamicBatching = false,
                enableInstancing = true,
                perObjectData = PerObjectData.None,
            };
            drawing.SetShaderPassName(1, new ShaderTagId("UniversalForwardOnly"));
            drawing.SetShaderPassName(2, new ShaderTagId("SRPDefaultUnlit"));
            drawing.SetShaderPassName(3, new ShaderTagId("LightweightForward"));
            drawing.SetShaderPassName(4, new ShaderTagId("UniversalGBuffer"));

            // Geometry..(Transparent-1) deliberately excludes the Background queue
            // (sky domes / starfields / sun sprites). Those would otherwise write
            // prepass depth over the whole sky and break sky detection.
            var queueRange = new RenderQueueRange((int)RenderQueue.Geometry, (int)RenderQueue.Transparent - 1);
            var filtering = new FilteringSettings(queueRange, camera.cullingMask);
            context.DrawRenderers(cullResults, ref drawing, ref filtering);
        }

        private void RenderMask(CommandBuffer cmd, Camera camera, ScriptableRenderer renderer)
        {
            cmd.SetRenderTarget(_targets.Mask.colorBuffer, _targets.Depth.depthBuffer);
            cmd.ClearRenderTarget(false, true, Color.clear);

            _batcher.Draw(cmd, _maskMaterials);

            DrawWater(cmd, camera);

            RestoreCameraTarget(cmd, renderer);
        }

        private void DrawWater(CommandBuffer cmd, Camera camera)
        {
            Material waterMaterial = _maskMaterials[(int)VisrCategory.Water];
            if (waterMaterial == null)
                return;

            if (!_registry.Water.TryGetDraw(camera, _registry.MapSize, out Mesh mesh, out Matrix4x4 matrix))
                return;

            if (mesh == null)
                return;

            int submeshCount = mesh.subMeshCount;
            for (int i = 0; i < submeshCount; i++)
                cmd.DrawMesh(mesh, matrix, waterMaterial, i, 0);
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
                    RTHandle depth = renderer.cameraDepthTargetHandle;
                    if (depth != null)
                        cmd.SetRenderTarget(color, depth);
                    else
                        cmd.SetRenderTarget(color);

                    cmd.DrawMesh(_fullscreenQuad, Matrix4x4.identity, _compositeMaterial, 0, 0);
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

        private void ApplyCompositeProperties()
        {
            Material material = _compositeMaterial;
            Color[] outline = _palette.Outline;
            Color[] fill = _palette.Fill;
            float[] fillStrength = _palette.FillStrength;

            material.SetTexture(ShaderIds.VisrMask, _targets.Mask);
            material.SetTexture(ShaderIds.VisrDepth, _targets.Depth);
            material.SetFloat(ShaderIds.SkyDepth, SkyDepthThreshold);
            material.SetFloat(ShaderIds.Width, Mathf.Max(0.5f, _config.Width.Value));
            material.SetFloat(ShaderIds.Intensity, Mathf.Max(0f, _config.Intensity.Value));

            material.SetColor(ShaderIds.TerrainOutline, outline[(int)VisrCategory.Terrain]);
            material.SetColor(ShaderIds.TerrainFill, fill[(int)VisrCategory.Terrain]);
            material.SetFloat(ShaderIds.TerrainFillStrength, fillStrength[(int)VisrCategory.Terrain]);

            material.SetColor(ShaderIds.StaticOutline, outline[(int)VisrCategory.Static]);
            material.SetColor(ShaderIds.StaticFill, fill[(int)VisrCategory.Static]);
            material.SetFloat(ShaderIds.StaticFillStrength, fillStrength[(int)VisrCategory.Static]);

            material.SetColor(ShaderIds.BuildingFriendlyOutline, outline[(int)VisrCategory.BuildingFriendly]);
            material.SetColor(ShaderIds.BuildingFriendlyFill, fill[(int)VisrCategory.BuildingFriendly]);
            material.SetColor(ShaderIds.BuildingEnemyOutline, outline[(int)VisrCategory.BuildingEnemy]);
            material.SetColor(ShaderIds.BuildingEnemyFill, fill[(int)VisrCategory.BuildingEnemy]);
            material.SetColor(ShaderIds.BuildingNeutralOutline, outline[(int)VisrCategory.BuildingNeutral]);
            material.SetColor(ShaderIds.BuildingNeutralFill, fill[(int)VisrCategory.BuildingNeutral]);
            material.SetFloat(ShaderIds.BuildingFillStrength, fillStrength[(int)VisrCategory.BuildingFriendly]);

            material.SetColor(ShaderIds.AirFriendlyOutline, outline[(int)VisrCategory.AirFriendly]);
            material.SetColor(ShaderIds.AirFriendlyFill, fill[(int)VisrCategory.AirFriendly]);
            material.SetColor(ShaderIds.AirEnemyOutline, outline[(int)VisrCategory.AirEnemy]);
            material.SetColor(ShaderIds.AirEnemyFill, fill[(int)VisrCategory.AirEnemy]);

            material.SetColor(ShaderIds.SeaFriendlyOutline, outline[(int)VisrCategory.SeaFriendly]);
            material.SetColor(ShaderIds.SeaFriendlyFill, fill[(int)VisrCategory.SeaFriendly]);
            material.SetColor(ShaderIds.SeaEnemyOutline, outline[(int)VisrCategory.SeaEnemy]);
            material.SetColor(ShaderIds.SeaEnemyFill, fill[(int)VisrCategory.SeaEnemy]);

            material.SetColor(ShaderIds.GroundFriendlyOutline, outline[(int)VisrCategory.GroundFriendly]);
            material.SetColor(ShaderIds.GroundFriendlyFill, fill[(int)VisrCategory.GroundFriendly]);
            material.SetColor(ShaderIds.GroundEnemyOutline, outline[(int)VisrCategory.GroundEnemy]);
            material.SetColor(ShaderIds.GroundEnemyFill, fill[(int)VisrCategory.GroundEnemy]);

            material.SetColor(ShaderIds.UnitNeutralOutline, outline[(int)VisrCategory.UnitNeutral]);
            material.SetColor(ShaderIds.UnitNeutralFill, fill[(int)VisrCategory.UnitNeutral]);
            material.SetFloat(ShaderIds.UnitFillStrength, fillStrength[(int)VisrCategory.UnitNeutral]);

            material.SetColor(ShaderIds.SkyFill, _palette.SkyFill);
            material.SetFloat(ShaderIds.SkyFillStrength, _palette.SkyFillStrength);
            material.SetColor(ShaderIds.CoastColor, _palette.Coast);
            material.SetFloat(ShaderIds.CoastStrength, _palette.CoastStrength);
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

            DestroySafe(_depthMaterial);
            DestroySafe(_compositeMaterial);
            DestroySafe(_fullscreenQuad);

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
