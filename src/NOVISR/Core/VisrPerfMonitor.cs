#if NOVISR_DEV
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BepInEx;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;
using NOVISR.Rendering;
using NOVISR.Targets;

namespace NOVISR.Core
{
    internal struct VisrPerfSample
    {
        internal int Frame;
        internal float Time;
        internal float DeltaMs;
        internal float BuildMs;
        internal float RecordMs;
        internal float ExecMs;
        internal float CompositeMs;
        internal float TickMs;
        internal float ManagedMb;
        internal float GpuMs;
        internal float CpuFrameMs;
        internal float CpuMainThreadMs;
        internal float CpuRenderThreadMs;
        internal float PresentWaitMs;
        internal float DrawCalls;
        internal float SetPassCalls;
        internal float Triangles;
        internal float Vertices;
        internal float BuildSetupMs;
        internal float BuildIndexMs;
        internal float BuildTerrainMs;
        internal float BuildStaticMs;
        internal float BuildUnitGroupsMs;
        internal float DrawRenderersMs;
        internal int StaticDrawRenderers;
        internal int StaticDrawFallback;
        internal int StaticDrawGroups;

        internal bool Cockpit;
        internal bool MaskDebug;
        internal bool HiZ;
        internal int Width;
        internal int Height;

        internal int Visible;
        internal int Parts;
        internal int Entries;
        internal int Batches;
        internal int Direct;
        internal int IndirectBatches;
        internal int IndirectInstances;

        internal int TerrainCount;
        internal int StaticCount;
        internal int UnitCount;
        internal int UnitGroupCount;
        internal int StaticEntries;
        internal int Airbases;
        internal int RefreshQueue;

        internal int GridCellsTested;
        internal int GridCellsHit;
        internal int GridItemsVisited;
        internal int AlwaysStatics;
        internal int AlwaysUnitGroups;

        internal int SkipDisabled;
        internal int SkipInactive;
        internal int SkipLayer;
        internal int SkipCockpit;
        internal int SkipOtherLod;
        internal int SkipFrustum;
        internal int SkipSmallStatic;
        internal int SkipSmallUnit;
        internal int SkipDistance;
        internal int SkipCone;

        internal int LodGroups;
        internal int LodPartialGroups;
        internal uint HiZVisible;
        internal uint HiZOccluded;
    }

    /// <summary>
    /// Lightweight development-only performance recorder. A fixed-size ring buffer of
    /// value-type samples is filled from the render passes without per-frame managed
    /// allocations; F9 (or the mask-debug panel button) writes a chronological CSV and
    /// a compact summary report into the plugin directory for offline analysis.
    /// </summary>
    internal static class VisrPerfMonitor
    {
        internal const int Capacity = 2048;
        private const int ManagedSampleInterval = 30;
        internal const bool AlwaysCaptureGpuStats = true;

        private static readonly VisrPerfSample[] Ring = new VisrPerfSample[Capacity];
        private static readonly FrameTiming[] FrameTimingBuffer = new FrameTiming[1];
        private static int _next;
        private static int _count;
        private static int _currentFrame = -1;
        private static VisrPerfSample _current;
        private static float _cachedManagedMb;
        private static int _managedSampleCounter;
        private static bool _gpuTimingInitDone;
        private static bool _frameTimingFeatureEnabled;
        private static ProfilerRecorder _gpuTimeRecorder;
        private static ProfilerRecorder _drawCallsRecorder;
        private static ProfilerRecorder _setPassRecorder;
        private static ProfilerRecorder _trianglesRecorder;
        private static ProfilerRecorder _verticesRecorder;
        private static string _gpuTimingSource = "unavailable";
        private static string _gpuCounterName = "none";
        private static int _sessionConfigVersion = -1;
        private static string _sessionMapName;

        internal static ref VisrPerfSample CurrentSample => ref _current;

        internal static void ResetSession()
        {
            ClearSamples();
        }

        private static void ClearSamples()
        {
            _count = 0;
            _next = 0;
            _currentFrame = -1;
            _current = default;
            _managedSampleCounter = 0;
        }

        private static void SyncSession()
        {
            VisrConfig config = Plugin.Settings;
            int configVersion = config != null ? config.Version : 0;
            if (configVersion != _sessionConfigVersion)
            {
                _sessionConfigVersion = configVersion;
                ClearSamples();
            }

            TargetRegistry registry = Plugin.Registry;
            string mapName = registry != null ? registry.MapName : null;
            if (!string.Equals(mapName ?? string.Empty, _sessionMapName ?? string.Empty, StringComparison.Ordinal))
            {
                _sessionMapName = mapName;
                ClearSamples();
            }
        }

        internal static void BeginFrame(int frame, float time, float deltaMs)
        {
            SyncSession();
            if (_currentFrame == frame)
                return;

            CommitCurrent();

            _current = default;
            _currentFrame = frame;
            _current.Frame = frame;
            _current.Time = time;
            _current.DeltaMs = deltaMs;
            CaptureGpuCounters();
            if (_managedSampleCounter <= 0)
            {
                _managedSampleCounter = ManagedSampleInterval;
                _cachedManagedMb = (float)(GC.GetTotalMemory(false) / (1024.0 * 1024.0));
            }
            _managedSampleCounter--;
            _current.ManagedMb = _cachedManagedMb;
        }

        private static void EnsureGpuRecorders()
        {
            if (_gpuTimingInitDone)
                return;
            _gpuTimingInitDone = true;

            try
            {
                _frameTimingFeatureEnabled = FrameTimingManager.IsFeatureEnabled();
            }
            catch
            {
                _frameTimingFeatureEnabled = false;
            }

            try
            {
                _gpuTimeRecorder = TryCreateRecorder(ProfilerCategory.Render, "GPU Time", tryGpuOption: true);
                if (!_gpuTimeRecorder.Valid)
                    _gpuTimeRecorder = TryCreateRecorder(ProfilerCategory.Render, "GPU Frame Time", tryGpuOption: true);
                if (!_gpuTimeRecorder.Valid)
                    _gpuTimeRecorder = TryCreateRecorder(ProfilerCategory.Internal, "GPU Time", tryGpuOption: true);
                if (!_gpuTimeRecorder.Valid)
                    _gpuTimeRecorder = DiscoverGpuTimeRecorder();

                if (_gpuTimeRecorder.Valid)
                    _gpuTimingSource = "ProfilerRecorder:" + _gpuCounterName;
                else if (_frameTimingFeatureEnabled)
                    _gpuTimingSource = "FrameTimingManager";

                _drawCallsRecorder = TryCreateRecorder(ProfilerCategory.Render, "Draw Calls Count", tryGpuOption: false);
                _setPassRecorder = TryCreateRecorder(ProfilerCategory.Render, "SetPass Calls Count", tryGpuOption: false);
                _trianglesRecorder = TryCreateRecorder(ProfilerCategory.Render, "Triangles Count", tryGpuOption: false);
                _verticesRecorder = TryCreateRecorder(ProfilerCategory.Render, "Vertices Count", tryGpuOption: false);
            }
            catch
            {
                // Profiler counters are optional; keep the zero-filled defaults.
            }
        }

        private static ProfilerRecorder TryCreateRecorder(ProfilerCategory category, string name, bool tryGpuOption)
        {
            try
            {
                ProfilerRecorderOptions options = ProfilerRecorderOptions.Default | ProfilerRecorderOptions.StartImmediately;
                ProfilerRecorder recorder = ProfilerRecorder.StartNew(category, name, 1, options);
                if (recorder.Valid)
                {
                    if (tryGpuOption && name.IndexOf("GPU", StringComparison.OrdinalIgnoreCase) >= 0)
                        _gpuCounterName = name;
                    return recorder;
                }
                recorder.Dispose();

                if (tryGpuOption)
                {
                    recorder = ProfilerRecorder.StartNew(category, name, 1, options | ProfilerRecorderOptions.GpuRecorder);
                    if (recorder.Valid)
                    {
                        _gpuCounterName = name;
                        return recorder;
                    }
                    recorder.Dispose();
                }
            }
            catch
            {
                // Counter unavailable on this player/platform.
            }
            return default;
        }

        private static ProfilerRecorder DiscoverGpuTimeRecorder()
        {
            try
            {
                var handles = new List<ProfilerRecorderHandle>(256);
                ProfilerRecorderHandle.GetAvailable(handles);
                for (int i = 0; i < handles.Count; i++)
                {
                    ProfilerRecorderHandle handle = handles[i];
                    if (!handle.Valid)
                        continue;
                    ProfilerRecorderDescription desc = ProfilerRecorderHandle.GetDescription(handle);
                    string name = desc.Name;
                    if (string.IsNullOrEmpty(name))
                        continue;
                    if (name.IndexOf("gpu", StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    if (name.IndexOf("wait", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("memory", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        name.IndexOf("alloc", StringComparison.OrdinalIgnoreCase) >= 0)
                        continue;
                    if (name.IndexOf("time", StringComparison.OrdinalIgnoreCase) < 0 &&
                        name.IndexOf("frame", StringComparison.OrdinalIgnoreCase) < 0)
                        continue;
                    if (desc.UnitType != ProfilerMarkerDataUnit.TimeNanoseconds)
                        continue;

                    ProfilerRecorder recorder = new ProfilerRecorder(
                        handle, 1, ProfilerRecorderOptions.Default | ProfilerRecorderOptions.StartImmediately);
                    if (recorder.Valid)
                    {
                        _gpuCounterName = name;
                        return recorder;
                    }
                    recorder.Dispose();
                }
            }
            catch
            {
                // Handle enumeration is not available in this player.
            }
            return default;
        }

        private static float ReadRecorderTimeMs(ref ProfilerRecorder recorder)
        {
            if (!recorder.Valid)
                return 0f;
            try
            {
                double value = recorder.CurrentValueAsDouble;
                if (recorder.UnitType == ProfilerMarkerDataUnit.TimeNanoseconds)
                    value *= 1e-6;
                return (float)value;
            }
            catch
            {
                return 0f;
            }
        }

        private static float ReadRecorderValue(ref ProfilerRecorder recorder)
        {
            if (!recorder.Valid)
                return 0f;
            try
            {
                return (float)recorder.CurrentValueAsDouble;
            }
            catch
            {
                return 0f;
            }
        }

        private static void CaptureGpuCounters()
        {
            EnsureGpuRecorders();

            float gpuMs = 0f;
            float cpuFrameMs = 0f;
            float cpuMainMs = 0f;
            float cpuRenderMs = 0f;
            float presentWaitMs = 0f;

            if (_frameTimingFeatureEnabled)
            {
                try
                {
                    FrameTimingManager.CaptureFrameTimings();
                    uint count = FrameTimingManager.GetLatestTimings(1, FrameTimingBuffer);
                    if (count > 0)
                    {
                        FrameTiming timing = FrameTimingBuffer[0];
                        gpuMs = (float)timing.gpuFrameTime;
                        cpuFrameMs = (float)timing.cpuFrameTime;
                        cpuMainMs = (float)timing.cpuMainThreadFrameTime;
                        cpuRenderMs = (float)timing.cpuRenderThreadFrameTime;
                        presentWaitMs = (float)timing.cpuMainThreadPresentWaitTime;
                    }
                }
                catch
                {
                    _frameTimingFeatureEnabled = false;
                }
            }

            if (gpuMs <= 0f)
                gpuMs = ReadRecorderTimeMs(ref _gpuTimeRecorder);

            _current.GpuMs = gpuMs;
            _current.CpuFrameMs = cpuFrameMs;
            _current.CpuMainThreadMs = cpuMainMs;
            _current.CpuRenderThreadMs = cpuRenderMs;
            _current.PresentWaitMs = presentWaitMs;
            _current.DrawCalls = ReadRecorderValue(ref _drawCallsRecorder);
            _current.SetPassCalls = ReadRecorderValue(ref _setPassRecorder);
            _current.Triangles = ReadRecorderValue(ref _trianglesRecorder);
            _current.Vertices = ReadRecorderValue(ref _verticesRecorder);
        }

        internal static void RecordTick(double milliseconds)
        {
            _current.TickMs = (float)milliseconds;
        }

        internal static void RecordMaskTimings(double buildMs, double recordMs, double execMs)
        {
            _current.BuildMs = (float)buildMs;
            _current.RecordMs = (float)recordMs;
            _current.ExecMs = (float)execMs;
        }

        internal static void RecordComposite(double milliseconds)
        {
            _current.CompositeMs = (float)milliseconds;
        }

        internal static void RecordDrawRenderers(double milliseconds)
        {
            _current.DrawRenderersMs = (float)milliseconds;
        }

        private static void CommitCurrent()
        {
            if (_currentFrame < 0)
                return;

            Ring[_next] = _current;
            _next++;
            if (_next >= Capacity)
                _next = 0;
            if (_count < Capacity)
                _count++;
        }

        internal static void Export()
        {
            try
            {
                SyncSession();
                EnsureGpuRecorders();
                var samples = Snapshot();

                string directory = ShaderBundle.PluginDirectory();
                if (string.IsNullOrEmpty(directory))
                    directory = Paths.PluginPath;

                string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
                string csvPath = Path.Combine(directory, "perf-dump-" + stamp + ".csv");
                string summaryPath = Path.Combine(directory, "perf-dump-" + stamp + "-summary.txt");

                WriteCsv(csvPath, samples);
                WriteSummary(summaryPath, samples);

                Log.Always("VISR perf report written: " + csvPath + " (" + samples.Count + " samples)");
                Log.Always("VISR perf summary written: " + summaryPath);
            }
            catch (Exception e)
            {
                Log.Error("VISR perf report failed: " + e);
            }
        }

        private static List<VisrPerfSample> Snapshot()
        {
            var samples = new List<VisrPerfSample>(_count + 1);
            int start = _count < Capacity ? 0 : _next;
            for (int i = 0; i < _count; i++)
                samples.Add(Ring[(start + i) % Capacity]);
            if (_currentFrame >= 0)
                samples.Add(_current);
            return samples;
        }

        private static void AppendF(StringBuilder sb, float value)
        {
            sb.AppendFormat(CultureInfo.InvariantCulture, "{0:0.###}", value);
        }

        private static void AppendI(StringBuilder sb, int value)
        {
            sb.Append(value);
        }

        private static void WriteCsv(string path, List<VisrPerfSample> samples)
        {
            var sb = new StringBuilder(1024);
            sb.AppendLine(
                "frame,time_s,dt_ms,build_ms,build_setup_ms,build_index_ms,build_terrain_ms,build_static_ms,build_unit_groups_ms," +
                "record_ms,exec_ms,composite_ms,tick_ms,managed_mb,gpu_ms,cpu_frame_ms,cpu_main_ms,cpu_render_ms,present_wait_ms," +
                "draw_calls,setpass_calls,triangles,vertices," +
                "cockpit,mask_debug,hiz,width,height,visible,parts,entries,batches,direct," +
                "indirect_batches,indirect_instances,terrain,props,units,unit_groups,static_entries," +
                "airbases,refresh_queue,grid_cells_tested,grid_cells_hit,grid_items_visited," +
                "always_statics,always_unit_groups,skip_disabled,skip_inactive,skip_layer,skip_cockpit," +
                "skip_other_lod,skip_frustum,skip_small_static,skip_small_unit,skip_distance,skip_cone," +
                "lod_groups,lod_partial,hiZ_visible,hiZ_occluded," +
                "draw_renderers_ms,static_draw_renderers,static_draw_fallback,static_draw_groups");

            using (var writer = new StreamWriter(path, false, new UTF8Encoding(false)))
            {
                writer.Write(sb.ToString());
                sb.Clear();

                for (int i = 0; i < samples.Count; i++)
                {
                    VisrPerfSample s = samples[i];
                    AppendI(sb, s.Frame); sb.Append(',');
                    AppendF(sb, s.Time); sb.Append(',');
                    AppendF(sb, s.DeltaMs); sb.Append(',');
                    AppendF(sb, s.BuildMs); sb.Append(',');
                    AppendF(sb, s.BuildSetupMs); sb.Append(',');
                    AppendF(sb, s.BuildIndexMs); sb.Append(',');
                    AppendF(sb, s.BuildTerrainMs); sb.Append(',');
                    AppendF(sb, s.BuildStaticMs); sb.Append(',');
                    AppendF(sb, s.BuildUnitGroupsMs); sb.Append(',');
                    AppendF(sb, s.RecordMs); sb.Append(',');
                    AppendF(sb, s.ExecMs); sb.Append(',');
                    AppendF(sb, s.CompositeMs); sb.Append(',');
                    AppendF(sb, s.TickMs); sb.Append(',');
                    AppendF(sb, s.ManagedMb); sb.Append(',');
                    AppendF(sb, s.GpuMs); sb.Append(',');
                    AppendF(sb, s.CpuFrameMs); sb.Append(',');
                    AppendF(sb, s.CpuMainThreadMs); sb.Append(',');
                    AppendF(sb, s.CpuRenderThreadMs); sb.Append(',');
                    AppendF(sb, s.PresentWaitMs); sb.Append(',');
                    AppendF(sb, s.DrawCalls); sb.Append(',');
                    AppendF(sb, s.SetPassCalls); sb.Append(',');
                    AppendF(sb, s.Triangles); sb.Append(',');
                    AppendF(sb, s.Vertices); sb.Append(',');
                    sb.Append(s.Cockpit ? '1' : '0'); sb.Append(',');
                    sb.Append(s.MaskDebug ? '1' : '0'); sb.Append(',');
                    sb.Append(s.HiZ ? '1' : '0'); sb.Append(',');
                    AppendI(sb, s.Width); sb.Append(',');
                    AppendI(sb, s.Height); sb.Append(',');
                    AppendI(sb, s.Visible); sb.Append(',');
                    AppendI(sb, s.Parts); sb.Append(',');
                    AppendI(sb, s.Entries); sb.Append(',');
                    AppendI(sb, s.Batches); sb.Append(',');
                    AppendI(sb, s.Direct); sb.Append(',');
                    AppendI(sb, s.IndirectBatches); sb.Append(',');
                    AppendI(sb, s.IndirectInstances); sb.Append(',');
                    AppendI(sb, s.TerrainCount); sb.Append(',');
                    AppendI(sb, s.StaticCount); sb.Append(',');
                    AppendI(sb, s.UnitCount); sb.Append(',');
                    AppendI(sb, s.UnitGroupCount); sb.Append(',');
                    AppendI(sb, s.StaticEntries); sb.Append(',');
                    AppendI(sb, s.Airbases); sb.Append(',');
                    AppendI(sb, s.RefreshQueue); sb.Append(',');
                    AppendI(sb, s.GridCellsTested); sb.Append(',');
                    AppendI(sb, s.GridCellsHit); sb.Append(',');
                    AppendI(sb, s.GridItemsVisited); sb.Append(',');
                    AppendI(sb, s.AlwaysStatics); sb.Append(',');
                    AppendI(sb, s.AlwaysUnitGroups); sb.Append(',');
                    AppendI(sb, s.SkipDisabled); sb.Append(',');
                    AppendI(sb, s.SkipInactive); sb.Append(',');
                    AppendI(sb, s.SkipLayer); sb.Append(',');
                    AppendI(sb, s.SkipCockpit); sb.Append(',');
                    AppendI(sb, s.SkipOtherLod); sb.Append(',');
                    AppendI(sb, s.SkipFrustum); sb.Append(',');
                    AppendI(sb, s.SkipSmallStatic); sb.Append(',');
                    AppendI(sb, s.SkipSmallUnit); sb.Append(',');
                    AppendI(sb, s.SkipDistance); sb.Append(',');
                    AppendI(sb, s.SkipCone); sb.Append(',');
                    AppendI(sb, s.LodGroups); sb.Append(',');
                    AppendI(sb, s.LodPartialGroups); sb.Append(',');
                    sb.Append(s.HiZVisible.ToString(CultureInfo.InvariantCulture)); sb.Append(',');
                    sb.Append(s.HiZOccluded.ToString(CultureInfo.InvariantCulture)); sb.Append(',');
                    AppendF(sb, s.DrawRenderersMs); sb.Append(',');
                    AppendI(sb, s.StaticDrawRenderers); sb.Append(',');
                    AppendI(sb, s.StaticDrawFallback); sb.Append(',');
                    AppendI(sb, s.StaticDrawGroups);
                    writer.WriteLine(sb.ToString());
                    sb.Clear();
                }
            }
        }

        private static void WriteSummary(string path, List<VisrPerfSample> samples)
        {
            var sb = new StringBuilder(2048);
            sb.AppendLine("NO-VISR performance summary");
            sb.AppendLine("version: " + VisrInfo.DisplayVersion);
            sb.AppendLine("timestamp: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
            sb.AppendLine("capture_scope: since last VISR activation, config change or map change (ring capacity " + Capacity + " frames)");
            sb.AppendLine("samples: " + samples.Count);
            if (samples.Count > 0)
            {
                sb.AppendLine("time_span_s: " + (samples[samples.Count - 1].Time - samples[0].Time).ToString("0.###", CultureInfo.InvariantCulture));
                sb.AppendLine("first_frame: " + samples[0].Frame + " last_frame: " + samples[samples.Count - 1].Frame);
            }

            AppendConfigSnapshot(sb);
            AppendDeviceInfo(sb);

            if (samples.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("timings_ms (min / avg / max / p95):");
                AppendMetric(sb, "frame_dt", samples, s => s.DeltaMs);
                AppendMetric(sb, "build", samples, s => s.BuildMs);
                AppendMetric(sb, "build_setup", samples, s => s.BuildSetupMs);
                AppendMetric(sb, "build_index", samples, s => s.BuildIndexMs);
                AppendMetric(sb, "build_terrain", samples, s => s.BuildTerrainMs);
                AppendMetric(sb, "build_static", samples, s => s.BuildStaticMs);
                AppendMetric(sb, "build_unit_groups", samples, s => s.BuildUnitGroupsMs);
                AppendMetric(sb, "draw_renderers_record", samples, s => s.DrawRenderersMs);
                AppendMetric(sb, "record", samples, s => s.RecordMs);
                AppendMetric(sb, "exec", samples, s => s.ExecMs);
                AppendMetric(sb, "composite", samples, s => s.CompositeMs);
                AppendMetric(sb, "registry_tick", samples, s => s.TickMs);
                AppendMetric(sb, "gpu_frame", samples, s => s.GpuMs);
                AppendMetric(sb, "cpu_frame", samples, s => s.CpuFrameMs);
                AppendMetric(sb, "cpu_main_thread", samples, s => s.CpuMainThreadMs);
                AppendMetric(sb, "cpu_render_thread", samples, s => s.CpuRenderThreadMs);
                AppendMetric(sb, "present_wait", samples, s => s.PresentWaitMs);

                sb.AppendLine();
                sb.AppendLine("counts (min / avg / max / p95):");
                AppendMetric(sb, "visible", samples, s => s.Visible);
                AppendMetric(sb, "parts", samples, s => s.Parts);
                AppendMetric(sb, "entries", samples, s => s.Entries);
                AppendMetric(sb, "batches", samples, s => s.Batches);
                AppendMetric(sb, "direct", samples, s => s.Direct);
                AppendMetric(sb, "indirect_instances", samples, s => s.IndirectInstances);
                AppendMetric(sb, "grid_cells_tested", samples, s => s.GridCellsTested);
                AppendMetric(sb, "grid_items_visited", samples, s => s.GridItemsVisited);
                AppendMetric(sb, "static_draw_renderers", samples, s => s.StaticDrawRenderers);
                AppendMetric(sb, "static_draw_fallback", samples, s => s.StaticDrawFallback);
                AppendMetric(sb, "static_draw_groups", samples, s => s.StaticDrawGroups);
                AppendMetric(sb, "draw_calls", samples, s => s.DrawCalls);
                AppendMetric(sb, "setpass_calls", samples, s => s.SetPassCalls);
                AppendMetric(sb, "triangles", samples, s => s.Triangles);
                AppendMetric(sb, "vertices", samples, s => s.Vertices);

                int cockpitFrames = 0;
                int hiZFrames = 0;
                int maskDebugFrames = 0;
                for (int i = 0; i < samples.Count; i++)
                {
                    if (samples[i].Cockpit) cockpitFrames++;
                    if (samples[i].HiZ) hiZFrames++;
                    if (samples[i].MaskDebug) maskDebugFrames++;
                }
                sb.AppendLine();
                sb.AppendLine("cockpit_frames: " + cockpitFrames);
                sb.AppendLine("hiz_frames: " + hiZFrames);
                sb.AppendLine("mask_debug_frames: " + maskDebugFrames);
                sb.AppendLine("managed_mb_last: " + samples[samples.Count - 1].ManagedMb.ToString("0.0", CultureInfo.InvariantCulture));
            }

            File.WriteAllText(path, sb.ToString());
        }

        private static void AppendConfigSnapshot(StringBuilder sb)
        {
            VisrConfig config = Plugin.Settings;
            if (config == null)
                return;

            sb.AppendLine("config: ColorMode=" + config.ColorMode.Value +
                          " Mode=" + config.Mode.Value +
                          " Width=" + config.OutlineWidth.Value.ToString("0.###", CultureInfo.InvariantCulture) +
                          " Intensity=" + config.OutlineIntensity.Value.ToString("0.###", CultureInfo.InvariantCulture) +
                          " CenterLimit=" + config.CenterLimitEnabled.Value +
                          " Angle=" + config.CenterLimitAngle.Value.ToString("0.###", CultureInfo.InvariantCulture) +
                          " CockpitOverlay=" + config.CenterLimitCockpitOverlay.Value +
                          " CockpitOpacity=" + config.CenterLimitCockpitOpacity.Value.ToString("0.###", CultureInfo.InvariantCulture));
            sb.AppendLine("perf: HiZ=" + config.HiZOcclusionCulling.Value +
                          " TerrainMaxDistance=" + config.TerrainMaxDistance.Value.ToString("0.#", CultureInfo.InvariantCulture) +
                          " PropMaxDistance=" + config.PropMaxDistance.Value.ToString("0.#", CultureInfo.InvariantCulture) +
                          " BuildingMaxDistance=" + config.BuildingMaxDistance.Value.ToString("0.#", CultureInfo.InvariantCulture) +
                          " MinDetailPixels=" + config.MinDetailPixels.Value.ToString("0.###", CultureInfo.InvariantCulture) +
                          " UnitMaxDistance=" + config.UnitMaxDistance.Value.ToString("0.#", CultureInfo.InvariantCulture) +
                          " UnitMinDetailPixels=" + config.UnitMinDetailPixels.Value.ToString("0.###", CultureInfo.InvariantCulture) +
                          " ExperimentalConeCulling=" + config.ExperimentalConeCulling.Value +
                          " Noise=" + config.NoiseEnabled.Value);
        }

        private static void AppendDeviceInfo(StringBuilder sb)
        {
            try
            {
                sb.AppendLine("map: " + (Plugin.Registry != null ? Plugin.Registry.MapName : "<none>") +
                              " origin: " + (Plugin.Registry != null ? Plugin.Registry.ScanOrigin.ToString("0.0", CultureInfo.InvariantCulture) : "-"));
            }
            catch
            {
                // Ignore registry not ready.
            }

            try
            {
                sb.AppendLine("device: " + SystemInfo.processorType + " (" + SystemInfo.processorCount + " threads), " +
                              SystemInfo.graphicsDeviceName + " [" + SystemInfo.graphicsDeviceType + "]");
            }
            catch
            {
                // Ignore unavailable system info.
            }

            sb.AppendLine("gpu_timing_source: " + _gpuTimingSource +
                          " (FrameTimingManager enabled=" + _frameTimingFeatureEnabled +
                          ", profiler_counter=" + _gpuCounterName + ")");
            sb.AppendLine("render_counters_available: draw_calls=" + _drawCallsRecorder.Valid +
                          ", setpass=" + _setPassRecorder.Valid +
                          ", triangles=" + _trianglesRecorder.Valid +
                          ", vertices=" + _verticesRecorder.Valid);
            sb.AppendLine("gpu_timing_note: FrameTimingManager values are latest completed frame (1-2 frame lag); " +
                          "FrameTiming Stats must be enabled in the player for FrameTimingManager to report.");
        }

        private static void AppendMetric(
            StringBuilder sb,
            string name,
            List<VisrPerfSample> samples,
            Func<VisrPerfSample, float> selector)
        {
            var values = new float[samples.Count];
            double sum = 0.0;
            for (int i = 0; i < samples.Count; i++)
            {
                float value = selector(samples[i]);
                values[i] = value;
                sum += value;
            }
            Array.Sort(values);
            int p95Index = Math.Min(values.Length - 1, Math.Max(0, (int)Math.Ceiling(values.Length * 0.95) - 1));
            sb.Append("  ").Append(name).Append(": ")
              .Append(values[0].ToString("0.###", CultureInfo.InvariantCulture)).Append(" / ")
              .Append((sum / values.Length).ToString("0.###", CultureInfo.InvariantCulture)).Append(" / ")
              .Append(values[values.Length - 1].ToString("0.###", CultureInfo.InvariantCulture)).Append(" / ")
              .Append(values[p95Index].ToString("0.###", CultureInfo.InvariantCulture))
              .AppendLine();
        }
    }
}
#endif
