using System;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;

namespace NOBNV
{
    [BepInPlugin(Guid, PluginName, Version)]
    public sealed class Plugin : BaseUnityPlugin
    {
        public const string Guid = "com.astervolans.nobnv";
        public const string PluginName = "NOBNV - Night Vision Terrain Fusion";
        public const string Version = "0.5.0";

        internal static ManualLogSource Log;
        internal static Plugin Instance;

        internal static ConfigEntry<bool> Enabled;
        internal static ConfigEntry<bool> StartEnabled;
        internal static ConfigEntry<KeyboardShortcut> ToggleKey;
        internal static ConfigEntry<bool> ShowHud;

        internal static ConfigEntry<bool> SimpleMode;
        internal static ConfigEntry<Color> SimpleFriendlyOutline;
        internal static ConfigEntry<Color> SimpleFriendlyFill;
        internal static ConfigEntry<Color> SimpleEnemyOutline;
        internal static ConfigEntry<Color> SimpleEnemyFill;

        internal static ConfigEntry<bool> IncludeStatics;
        internal static ConfigEntry<float> MinPropSize;
        internal static ConfigEntry<bool> StaticPropsAreBuildings;
        internal static ConfigEntry<float> StaticBuildingMinHeight;
        internal static ConfigEntry<float> MinAngularSize;
        internal static ConfigEntry<bool> IncludeMissiles;
        internal static ConfigEntry<float> MaxDistance;
        internal static ConfigEntry<float> Width;
        internal static ConfigEntry<float> DepthScale;
        internal static ConfigEntry<float> MinStep;
        internal static ConfigEntry<float> OutlineIntensity;

        internal static ConfigEntry<Color> GroundOutline;
        internal static ConfigEntry<Color> GroundFill;
        internal static ConfigEntry<float> GroundFillStrength;

        internal static ConfigEntry<Color> FriendlyBuildingOutline;
        internal static ConfigEntry<Color> FriendlyBuildingFill;
        internal static ConfigEntry<Color> EnemyBuildingOutline;
        internal static ConfigEntry<Color> EnemyBuildingFill;
        internal static ConfigEntry<Color> NeutralBuildingOutline;
        internal static ConfigEntry<Color> NeutralBuildingFill;
        internal static ConfigEntry<float> BuildingFillStrength;

        internal static ConfigEntry<Color> FriendlyAirOutline;
        internal static ConfigEntry<Color> FriendlyAirFill;
        internal static ConfigEntry<Color> EnemyAirOutline;
        internal static ConfigEntry<Color> EnemyAirFill;
        internal static ConfigEntry<Color> FriendlySeaOutline;
        internal static ConfigEntry<Color> FriendlySeaFill;
        internal static ConfigEntry<Color> EnemySeaOutline;
        internal static ConfigEntry<Color> EnemySeaFill;
        internal static ConfigEntry<Color> FriendlyGroundUnitOutline;
        internal static ConfigEntry<Color> FriendlyGroundUnitFill;
        internal static ConfigEntry<Color> EnemyGroundUnitOutline;
        internal static ConfigEntry<Color> EnemyGroundUnitFill;
        internal static ConfigEntry<Color> NeutralUnitOutline;
        internal static ConfigEntry<Color> NeutralUnitFill;
        internal static ConfigEntry<float> UnitFillStrength;

        internal static ConfigEntry<Color> CoastOutline;
        internal static ConfigEntry<Color> SkyFill;
        internal static ConfigEntry<float> SkyFillStrength;
        internal static ConfigEntry<bool> DebugLog;

        private void Awake()
        {
            Instance = this;
            Log = Logger;

            Enabled = Config.Bind("VISR", "Enabled", true,
                "Master switch for the VISR overlay.");
            StartEnabled = Config.Bind("VISR", "StartEnabled", false,
                "Start a mission with VISR already on.");
            ToggleKey = Config.Bind("VISR", "ToggleKey", new KeyboardShortcut(KeyCode.V),
                "Keyboard shortcut that toggles VISR. The radial menu also has a VISR entry.");
            ShowHud = Config.Bind("VISR", "ShowHud", true,
                "Show the VISR indicator in the top-left corner.");

            SimpleMode = Config.Bind("SimpleMode", "Enabled", false,
                "Use only two faction colours for every category. When enabled, the eight independent colour pairs below are ignored.");
            SimpleFriendlyOutline = Config.Bind("SimpleMode", "FriendlyOutline", new Color(0.30f, 0.90f, 1f, 1f),
                "Friendly outline colour used by every friendly category in simple mode.");
            SimpleFriendlyFill = Config.Bind("SimpleMode", "FriendlyFill", new Color(0.08f, 0.28f, 0.45f, 1f),
                "Friendly fill colour used by every friendly category in simple mode.");
            SimpleEnemyOutline = Config.Bind("SimpleMode", "EnemyOutline", new Color(1f, 0.32f, 0.20f, 1f),
                "Enemy outline colour used by every enemy category in simple mode.");
            SimpleEnemyFill = Config.Bind("SimpleMode", "EnemyFill", new Color(0.45f, 0.10f, 0.05f, 1f),
                "Enemy fill colour used by every enemy category in simple mode.");

            IncludeStatics = Config.Bind("Ground", "IncludeStatics", true,
                "Include static map props on the Statics layer in the ground mask.");
            MinPropSize = Config.Bind("Ground", "MinPropSize", 1.5f,
                new ConfigDescription("Static props smaller than this (metres) are ignored to keep city scenes fast.",
                    new AcceptableValueRange<float>(0f, 30f)));
            StaticPropsAreBuildings = Config.Bind("Ground", "StaticPropsAreBuildings", false,
                "Treat tall static map props (city blocks) as neutral buildings instead of ground.");
            StaticBuildingMinHeight = Config.Bind("Ground", "StaticBuildingMinHeight", 4f,
                new ConfigDescription("Minimum height (metres) for a static prop to be classified as a building.",
                    new AcceptableValueRange<float>(0.5f, 100f)));
            GroundOutline = Config.Bind("Ground", "Outline", new Color(0.40f, 1f, 0.60f, 1f),
                "Terrain/static outline colour.");
            GroundFill = Config.Bind("Ground", "Fill", new Color(0.18f, 0.75f, 0.38f, 1f),
                "Terrain/static fill colour.");
            GroundFillStrength = Config.Bind("Ground", "FillStrength", 0.12f,
                new ConfigDescription("Terrain/static fill strength.",
                    new AcceptableValueRange<float>(0f, 1f)));

            FriendlyBuildingOutline = Config.Bind("Buildings", "FriendlyOutline", new Color(0.25f, 0.85f, 1f, 1f),
                "Friendly building outline (independent mode).");
            FriendlyBuildingFill = Config.Bind("Buildings", "FriendlyFill", new Color(0.10f, 0.35f, 0.55f, 1f),
                "Friendly building fill (independent mode).");
            EnemyBuildingOutline = Config.Bind("Buildings", "EnemyOutline", new Color(1f, 0.28f, 0.18f, 1f),
                "Enemy building outline (independent mode).");
            EnemyBuildingFill = Config.Bind("Buildings", "EnemyFill", new Color(0.45f, 0.08f, 0.05f, 1f),
                "Enemy building fill (independent mode).");
            NeutralBuildingOutline = Config.Bind("Buildings", "NeutralOutline", new Color(0.85f, 0.85f, 0.85f, 1f),
                "Neutral building outline.");
            NeutralBuildingFill = Config.Bind("Buildings", "NeutralFill", new Color(0.28f, 0.28f, 0.28f, 1f),
                "Neutral building fill.");
            BuildingFillStrength = Config.Bind("Buildings", "FillStrength", 0.10f,
                new ConfigDescription("Building fill strength.",
                    new AcceptableValueRange<float>(0f, 1f)));

            FriendlyAirOutline = Config.Bind("Units", "FriendlyAirOutline", new Color(0.55f, 0.85f, 1f, 1f),
                "Friendly air unit outline (independent mode).");
            FriendlyAirFill = Config.Bind("Units", "FriendlyAirFill", new Color(0.12f, 0.30f, 0.50f, 1f),
                "Friendly air unit fill (independent mode).");
            EnemyAirOutline = Config.Bind("Units", "EnemyAirOutline", new Color(1f, 0.42f, 0.25f, 1f),
                "Enemy air unit outline (independent mode).");
            EnemyAirFill = Config.Bind("Units", "EnemyAirFill", new Color(0.42f, 0.10f, 0.05f, 1f),
                "Enemy air unit fill (independent mode).");
            FriendlySeaOutline = Config.Bind("Units", "FriendlySeaOutline", new Color(0.25f, 0.75f, 1f, 1f),
                "Friendly sea unit outline (independent mode).");
            FriendlySeaFill = Config.Bind("Units", "FriendlySeaFill", new Color(0.06f, 0.25f, 0.50f, 1f),
                "Friendly sea unit fill (independent mode).");
            EnemySeaOutline = Config.Bind("Units", "EnemySeaOutline", new Color(1f, 0.45f, 0.20f, 1f),
                "Enemy sea unit outline (independent mode).");
            EnemySeaFill = Config.Bind("Units", "EnemySeaFill", new Color(0.45f, 0.12f, 0.04f, 1f),
                "Enemy sea unit fill (independent mode).");
            FriendlyGroundUnitOutline = Config.Bind("Units", "FriendlyGroundOutline", new Color(0.55f, 1f, 0.55f, 1f),
                "Friendly ground unit outline (independent mode).");
            FriendlyGroundUnitFill = Config.Bind("Units", "FriendlyGroundFill", new Color(0.12f, 0.40f, 0.12f, 1f),
                "Friendly ground unit fill (independent mode).");
            EnemyGroundUnitOutline = Config.Bind("Units", "EnemyGroundOutline", new Color(1f, 0.55f, 0.20f, 1f),
                "Enemy ground unit outline (independent mode).");
            EnemyGroundUnitFill = Config.Bind("Units", "EnemyGroundFill", new Color(0.45f, 0.18f, 0.04f, 1f),
                "Enemy ground unit fill (independent mode).");
            NeutralUnitOutline = Config.Bind("Units", "NeutralOutline", new Color(0.85f, 0.85f, 0.85f, 1f),
                "Neutral unit outline.");
            NeutralUnitFill = Config.Bind("Units", "NeutralFill", new Color(0.30f, 0.30f, 0.30f, 1f),
                "Neutral unit fill.");
            UnitFillStrength = Config.Bind("Units", "FillStrength", 0.12f,
                new ConfigDescription("Unit fill strength.",
                    new AcceptableValueRange<float>(0f, 1f)));
            IncludeMissiles = Config.Bind("Units", "IncludeMissiles", true,
                "Classify missiles as air units.");

            SkyFill = Config.Bind("Sky", "Fill", new Color(0.08f, 0.22f, 0.50f, 1f),
                "Sky fill colour.");
            SkyFillStrength = Config.Bind("Sky", "FillStrength", 0.12f,
                new ConfigDescription("Sky fill strength.",
                    new AcceptableValueRange<float>(0f, 1f)));
            CoastOutline = Config.Bind("Sky", "CoastOutline", new Color(0.35f, 0.85f, 1f, 1f),
                "Coastline outline colour.");

            MaxDistance = Config.Bind("Shared", "MaxDistance", 15000f,
                new ConfigDescription("Targets farther than this are skipped (metres).",
                    new AcceptableValueRange<float>(500f, 60000f)));
            MinAngularSize = Config.Bind("Shared", "MinAngularSize", 0.0012f,
                new ConfigDescription("Targets smaller than this angular size (radius/distance) are skipped. Raises FPS in dense cities.",
                    new AcceptableValueRange<float>(0f, 0.02f)));
            Width = Config.Bind("Shared", "Width", 1.2f,
                new ConfigDescription("Outline width in screen pixels.",
                    new AcceptableValueRange<float>(0.5f, 8f)));
            DepthScale = Config.Bind("Shared", "DepthStepFraction", 0.02f,
                new ConfigDescription("Depth jump, as a fraction of distance, needed for an outline.",
                    new AcceptableValueRange<float>(0.001f, 0.2f)));
            MinStep = Config.Bind("Shared", "MinDepthStep", 2f,
                new ConfigDescription("Minimum depth jump in metres needed for an outline.",
                    new AcceptableValueRange<float>(0.2f, 100f)));
            OutlineIntensity = Config.Bind("Shared", "OutlineIntensity", 1f,
                new ConfigDescription("Global multiplier for all outline colours.",
                    new AcceptableValueRange<float>(0.1f, 5f)));

            DebugLog = Config.Bind("Debug", "VerboseLogging", false,
                "Log VISR target counts and mask passes.");

            Log.LogInfo($"{PluginName} {Version} loaded.");
            Log.LogInfo($"Game dir: {Paths.GameRootPath}");
            Log.LogInfo($"BepInEx dir: {Paths.BepInExRootPath}");

            try
            {
                new Harmony(Guid).PatchAll();
                Log.LogInfo("VISR radial-menu Harmony patches installed.");
            }
            catch (Exception e)
            {
                Log.LogWarning("VISR radial-menu patch failed; the keyboard toggle still works: " + e);
            }

            gameObject.AddComponent<TerrainFusionOutline>();
            gameObject.AddComponent<VisrController>();
        }
    }

    internal static class LogEx
    {
        internal static void Info(string message)
        {
            if (Plugin.DebugLog != null && Plugin.DebugLog.Value)
                Plugin.Log.LogInfo(message);
        }

        internal static void Always(string message) => Plugin.Log.LogInfo(message);
        internal static void Warn(string message) => Plugin.Log.LogWarning(message);
        internal static void Error(string message) => Plugin.Log.LogError(message);
    }
}