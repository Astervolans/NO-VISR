using System;
using System.IO;
using BepInEx;
using UnityEngine;
using NOVISR.Core;
using NOVISR.Rendering;
using NOVISR.Targets;

namespace NOVISR.UI
{
    /// <summary>
    /// Manual diagnostic: writes a complete unit dump, sorted from nearest to
    /// farthest, into the plugin folder. Triggered by a key or by the button in
    /// the mask-debug overlay. This is intentionally one-shot (never per frame):
    /// it walks every unit hierarchy and classifies unregistered renderers.
    /// </summary>
    internal static class VisrUnitDump
    {
        internal static void Export()
        {
            try
            {
                TargetRegistry registry = Plugin.Registry;
                if (registry == null)
                {
                    Log.Warn("Unit dump skipped: registry is not ready.");
                    return;
                }

                Camera camera = FindCamera();
                Func<Vector2, int> maskSampler = null;
                try
                {
                    if (Plugin.Renderer != null)
                        maskSampler = Plugin.Renderer.CreateMaskSampler();
                }
                catch (Exception e)
                {
                    Log.Warn("VISR mask sampler unavailable: " + e.Message);
                }

                string text = registry.BuildUnitDump(camera, maskSampler);

                string directory = ShaderBundle.PluginDirectory();
                if (string.IsNullOrEmpty(directory))
                    directory = Paths.PluginPath;

                string path = Path.Combine(
                    directory,
                    "unit-dump-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt");
                File.WriteAllText(path, text);
                Log.Always("VISR unit dump written: " + path + " (" + text.Length + " chars)");
            }
            catch (Exception e)
            {
                Log.Error("VISR unit dump failed: " + e);
            }
        }

        private static Camera FindCamera()
        {
            try
            {
                CameraStateManager manager = SceneSingleton<CameraStateManager>.i;
                if (manager != null && manager.mainCamera != null)
                    return manager.mainCamera;
            }
            catch
            {
                // Scene not ready.
            }

            return Camera.main;
        }
    }
}
