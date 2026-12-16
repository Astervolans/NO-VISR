using System;
using BepInEx;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using NOVISR.Core;
using NOVISR.Rendering;
using NOVISR.Targets;
using NOVISR.UI;

namespace NOVISR
{
    /// <summary>
    /// BepInEx 5 entry point. Owns the config, VISR state, target registry and the
    /// URP renderer hook.
    /// </summary>
    [BepInPlugin(VisrInfo.Guid, VisrInfo.Name, VisrInfo.Version)]
    public sealed class Plugin : BaseUnityPlugin
    {
        internal static Plugin Instance { get; private set; }
        internal static VisrConfig Settings { get; private set; }
        internal static VisrState State { get; private set; }
        internal static TargetRegistry Registry { get; private set; }
        internal static VisrRenderer Renderer { get; private set; }
        internal static Harmony HarmonyInstance { get; private set; }

        private Harmony _harmony;

        private void Awake()
        {
            Instance = this;
            Log.Source = Logger;

            Settings = new VisrConfig(base.Config);
            State = new VisrState();
#if NOVISR_DEV
            State.Changed += active =>
            {
                if (active)
                    VisrPerfMonitor.ResetSession();
            };
#endif
            Registry = new TargetRegistry();
            Renderer = new VisrRenderer(Settings, State, Registry);
            MultiplayerGuard.Bind(Settings);

            _harmony = new Harmony(VisrInfo.Guid);
            HarmonyInstance = _harmony;
            try
            {
                _harmony.PatchAll(typeof(Plugin).Assembly);
                ConfigMenuPatch.TryInstall(_harmony);
                Log.Always("Harmony patches installed.");
            }
            catch (Exception e)
            {
                Log.Warn("Harmony patching failed; the keyboard toggle still works: " + e);
            }

            gameObject.AddComponent<VisrController>();

            Log.Always(VisrInfo.Name + " " + VisrInfo.DisplayVersion + " loaded.");
            Log.Always("Game dir: " + Paths.GameRootPath);
            Log.Always("Shader bundle: " + ShaderBundle.PluginDirectory());
        }

        private void OnDestroy()
        {
            try
            {
                Renderer?.Dispose();
            }
            catch (Exception e)
            {
                Logger.LogWarning("VISR renderer dispose failed: " + e.Message);
            }

            Renderer = null;

            try
            {
                Registry?.Dispose();
            }
            catch (Exception e)
            {
                Logger.LogWarning("VISR registry dispose failed: " + e.Message);
            }

            Registry = null;

            VisrRadialMenu.Cleanup();
            ConfigMenuPatch.Cleanup();
            HslColorDrawer.Cleanup();

            MultiplayerGuard.Unbind();

            try
            {
                _harmony?.UnpatchSelf();
            }
            catch
            {
                // Ignore.
            }

            _harmony = null;
            HarmonyInstance = null;
            State = null;
            Settings = null;
            Instance = null;
        }
    }
}
