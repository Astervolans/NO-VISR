using System;
using System.Collections.Generic;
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
    ///        - render a non-MSAA linear-eye-depth prepass of the classified solid
    ///          target set;
    ///        - render the same target set into an R8 category mask with depth
    ///          testing against that prepass;
    ///        - draw the water surface into the mask and depth (coastline source only).
    ///   2. AfterRenderingPostProcessing:
    ///        - additive full-screen composite producing one unified outline,
    ///          object fill, sky fill and coastlines, plus the optional
    ///          night-vision grain and view-centre cone.
    ///
    /// Both steps use exactly one depth source and one classifier result, so a
    /// renderer can never be "solid in the mask but transparent in the depth".
    /// </summary>
    internal sealed class VisrRenderer : IDisposable
    {
        private const float FarSentinel = 1000000f;
        private const float MaskSchemaVersion = 6f;

        private static readonly string[] RequiredCompositeProperties =
        {
            "_VisrMask", "_VisrDepth", "_SkyDepth", "_MaskSchema",
            "_SrcBlend", "_DstBlend", "_DebugMode",
            "_OutlineColor", "_OutlineWidth", "_OutlineIntensity",
            "_ObjectFill", "_ObjectFillStrength",
            "_SkyFill", "_SkyFillStrength",
            "_NoiseEnabled", "_NoiseStrength", "_NoiseTime",
            "_CenterLimitEnabled", "_CenterLimitHalfAngle", "_CenterLimitFeather",
            "_CenterLimitTanHalfFovY", "_CenterLimitAspect",
        };

        private readonly VisrConfig _config;
        private readonly VisrState _state;
        private readonly TargetRegistry _registry;
        private readonly Palette _palette = new Palette();
        private readonly FrameBatcher _batcher = new FrameBatcher();
        private readonly VisrTargets _targets = new VisrTargets();
        private readonly ShaderBundle _bundle = new ShaderBundle();

        private Material[] _depthMaterials;
        private Material[] _probeMaterials;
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

        internal TargetRegistry Registry => _registry;
        internal VisrState State => _state;
        internal VisrConfig Config => _config;
        internal Palette Palette => _palette;
        internal VisrTargets Targets => _targets;
        internal FrameBatcher Batcher => _batcher;

        /// <summary>
        /// Manual diagnostic: reads the whole mask target back once. The caller
        /// can sample it and build a histogram; this avoids relying on viewport
        /// coordinate conventions alone.
        /// </summary>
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
            for (int i = 0; i < _depthMaterials.Length; i++)
            {
                Material material = NewMaterial(_bundle.DepthShader, "NOVISR Depth " + (VisrCategory)i);
                material.SetFloat(ShaderIds.MaskValue, i / 255f);
                material.enableInstancing = true;
                _depthMaterials[i] = material;
            }

            _probeMaterials = new Material[(int)VisrCategory.Count];
            for (int i = 0; i < _probeMaterials.Length; i++)
            {
                Material material = NewMaterial(_bundle.ProbeShader, "NOVISR Probe " + (VisrCategory)i);
                material.SetFloat(ShaderIds.MaskValue, i / 255f);
                material.enableInstancing = true;
                _probeMaterials[i] = material;
            }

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

        private static Unit GetCockpitHiddenUnit()        {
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
                _batcher.Build(_registry, camera, GetCockpitHiddenUnit(),
                    _config.MaskDebug.Value && _config.MaskAll.Value,
                    _config.MaskDebug.Value);
                _maskYFlipped = renderingData.cameraData.IsCameraProjectionMatrixFlipped();

                CommandBuffer cmd = CommandBufferPool.Get("NOVISR Mask");
                try
                {
                    RenderDepthPrepass(cmd, camera);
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
                        "VISR first mask: visible={0}, parts={1}, batches={2}, direct={3}, rt={4}x{5}, map='{6}'.",
                        _batcher.VisibleCount, _batcher.DrawnPartCount, _batcher.ActiveBatchCount,
                        _batcher.SkinnedCount, _targets.Width, _targets.Height, _registry.MapName));
                }

                if (_config.MaskDebug.Value && Time.frameCount % 120 == 0)
                {
                    Log.Always(string.Format(
                        "VISR mask debug: visible={0}, parts={1}, batches={2}, entries={3}; registry: terrain={4}, props={5}, unitEntries={6}, unitGroups={7}; byCat={8}.",
                        _batcher.VisibleCount, _batcher.DrawnPartCount, _batcher.ActiveBatchCount,
                        _batcher.EntryCount, _registry.TerrainCount, _registry.StaticCount,
                        _registry.UnitCount, _registry.UnitGroupCount, _batcher.FormatCategoryCounts()));
                    Log.Always(string.Format(
                        "VISR mask cull: lodGroups={0}, fallback={1}, partial={2} [{3}], unbound={4}, lodDrawn={5}; skipped: disabled={6}, inactive={7}, layer={8}, cockpit={9}, otherLod={10}, frustum={11}; drawSkips: {12}.",
                        _batcher.LodGroupCount, _batcher.LodFallbackGroups, _batcher.LodPartialGroups,
                        _batcher.FormatPartialLodExamples(), _batcher.UnboundLodEntries,
                        _batcher.DrawnLodEntries, _batcher.SkippedDisabled, _batcher.SkippedInactive,
                        _batcher.SkippedLayer, _batcher.SkippedCockpit, _batcher.SkippedOtherLod,
                        _batcher.SkippedFrustum, _batcher.FormatDrawSkips()));
                }

                if (_config.MaskDebug.Value && Time.frameCount % 300 == 0)
                {
                    _registry.LogVisibleUnregistered(camera);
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

        private void RenderDepthPrepass(CommandBuffer cmd, Camera camera)
        {
            // One MRT draw writes linear depth (R32F) and the category mask (R8)
            // from the same fragment. There is no second depth-tested mask pass,
            // so submitted geometry can never be lost to a depth mismatch between
            // two separately drawn passes.
            cmd.SetRenderTarget(_targets.Depth.colorBuffer, _targets.Depth.depthBuffer);
            cmd.ClearRenderTarget(true, true, new Color(FarSentinel, 0f, 0f, 1f));

            cmd.SetRenderTarget(_targets.Mask.colorBuffer);
            cmd.ClearRenderTarget(false, true, Color.clear);

            // Water first, with ZTest Always and ZWrite Off. Solids are drawn
            // afterwards and therefore always overwrite the water category: a
            // unit can no longer be hidden by the ocean plane through a depth tie.
            // Water is drawn after the solids (see RenderMask) so the transparent
            // ocean cannot be overwritten by the seabed terrain that lies behind it.

            RenderTargetIdentifier[] colors =
            {
                _targets.Depth.colorBuffer,
                _targets.Mask.colorBuffer,
            };
            cmd.SetRenderTarget(colors, _targets.Depth.depthBuffer);
            _batcher.DrawCombined(cmd, _depthMaterials);
        }

        private void RenderMask(CommandBuffer cmd, Camera camera, ScriptableRenderer renderer)
        {
            // Solid mask values were already written by the depth prepass MRT.
            // Water is drawn after the solids with ZTest LEqual: it covers the
            // seabed but loses to any solid surface above the waterline.
            cmd.SetRenderTarget(_targets.Mask.colorBuffer, _targets.Depth.depthBuffer);
            DrawWater(cmd, camera, _maskMaterials[(int)VisrCategory.Water]);

            // Write water-surface linear depth after the solid pass so coastlines
            // can distinguish true shorelines (terrain touching water) from ridges
            // silhouetted against distant ocean without risking water/seabed Z-fighting.
            cmd.SetRenderTarget(_targets.Depth.colorBuffer, _targets.Depth.depthBuffer);
            DrawWater(cmd, camera, _depthMaterials[(int)VisrCategory.Water]);

            if (_config.ForceUnits.Value && _config.MaskDebug.Value)
            {
                cmd.SetRenderTarget(_targets.Mask.colorBuffer);
                _batcher.DrawUnitMask(cmd, _probeMaterials);

                // Independent probe: a camera-facing quad at each registered unit
                // pivot and at each entry pivot. If the quads appear where the ship
                // is on screen but the ship mesh does not, the cached entry
                // transforms/meshes are wrong. If even the quads do not appear,
                // the stored world positions do not match the visible unit.
                DrawForceMarkers(cmd, camera);
            }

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

                Camera camera = renderingData.cameraData.camera;
                if (camera == null)
                    return;

                RenderTextureDescriptor descriptor = renderingData.cameraData.cameraTargetDescriptor;
                float aspect = descriptor.height > 0
                    ? (float)descriptor.width / descriptor.height
                    : Mathf.Max(0.1f, camera.aspect);
                ApplyCompositeProperties(camera, aspect);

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

                    cmd.DrawMesh(quad, Matrix4x4.identity, _compositeMaterial, 0, 0);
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

        private void ApplyCompositeProperties(Camera camera, float aspect)
        {
            Material material = _compositeMaterial;

            material.SetTexture(ShaderIds.VisrMask, _targets.Mask);
            material.SetTexture(ShaderIds.VisrDepth, _targets.Depth);
            material.SetFloat(ShaderIds.SkyDepth, VisrTuning.SkyDepth);
            material.SetFloat(ShaderIds.MaskSchema, MaskSchemaVersion);

            bool maskDebug = _config.MaskDebug.Value;
            material.SetFloat(ShaderIds.DebugMode, maskDebug ? 1f : 0f);
            material.SetFloat(ShaderIds.SrcBlend, (float)(maskDebug ? BlendMode.SrcAlpha : BlendMode.One));
            material.SetFloat(ShaderIds.DstBlend, (float)(maskDebug ? BlendMode.OneMinusSrcAlpha : BlendMode.One));

            material.SetColor(ShaderIds.OutlineColor, _palette.Outline);
            material.SetFloat(ShaderIds.OutlineWidth, _palette.Width);
            material.SetFloat(ShaderIds.OutlineIntensity, _palette.Intensity);

            material.SetColor(ShaderIds.ObjectFill, _palette.ObjectFill);
            material.SetFloat(ShaderIds.ObjectFillStrength, _palette.ObjectFillStrength);

            material.SetColor(ShaderIds.SkyFill, _palette.SkyFill);
            material.SetFloat(ShaderIds.SkyFillStrength, _palette.SkyFillStrength);

            material.SetFloat(ShaderIds.NoiseEnabled, _config.NoiseEnabled.Value ? 1f : 0f);
            material.SetFloat(ShaderIds.NoiseStrength, Mathf.Clamp01(_config.NoiseStrength.Value));
            material.SetFloat(ShaderIds.NoiseTime,
                Mathf.Repeat(Time.unscaledTime * VisrTuning.NoiseFrameRate, 4096f));

            material.SetFloat(ShaderIds.CenterLimitEnabled, _config.CenterLimitEnabled.Value ? 1f : 0f);
            float halfAngleDegrees = Mathf.Clamp(_config.CenterLimitAngle.Value, 1f, 180f) * 0.5f;
            material.SetFloat(ShaderIds.CenterLimitHalfAngle, halfAngleDegrees * Mathf.Deg2Rad);
            material.SetFloat(ShaderIds.CenterLimitFeather, VisrTuning.CenterLimitFeatherDegrees * Mathf.Deg2Rad);
            material.SetFloat(ShaderIds.CenterLimitTanHalfFovY,
                Mathf.Tan(Mathf.Clamp(camera.fieldOfView, 1f, 179f) * 0.5f * Mathf.Deg2Rad));
            material.SetFloat(ShaderIds.CenterLimitAspect, Mathf.Max(0.1f, aspect));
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

            if (_probeMaterials != null)
            {
                for (int i = 0; i < _probeMaterials.Length; i++)
                    DestroySafe(_probeMaterials[i]);
                _probeMaterials = null;
            }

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
