using System;
using BepInEx.Configuration;
using UnityEngine;
using NOVISR.UI;

namespace NOVISR.Core
{
    internal enum VisrColorMode
    {
        Monochrome = 0,
        FullColor = 1,
    }

    /// <summary>
    /// How much of the scene VISR is allowed to reveal.
    /// <para>
    /// <b>Boost</b> renders every unit the scene contains, regardless of whether the
    /// player's faction has detected it. It is the single-player behaviour.
    /// </para>
    /// <para>
    /// <b>Limited</b> renders friendly and neutral targets plus only those enemy
    /// targets the local faction's own datalink (<c>FactionHQ.trackingDatabase</c>)
    /// currently holds a live track for. Undetected or stale enemy units are never
    /// drawn, so VISR can never reveal more than the aircraft's own sensors would.
    /// </para>
    /// </summary>
    internal enum VisrMode
    {
        Boost = 0,
        Limited = 1,
    }

    /// <summary>
    /// Hierarchical user-facing settings supporting both Monochrome (unified
    /// outline) and FullColor (3-faction broad units + environment) modes, plus
    /// effects, cockpit see-through overlay and performance culling budgets.
    /// </summary>
    internal sealed class VisrConfig
    {
        private int _version = 1;
        internal int Version => _version;

        // Recognized by BepInEx.ConfigurationManager via reflection for ordering and custom HSL drawing.
        private sealed class ConfigMetaTag
        {
            public int Order;
            public Action<ConfigEntryBase> CustomDrawer;
        }

        private static ConfigDescription Desc(string text, int order, AcceptableValueBase range = null)
        {
            return new ConfigDescription(text, range, new ConfigMetaTag { Order = order });
        }

        private static ConfigDescription DescColor(string text, int order)
        {
            return new ConfigDescription(text, null, new ConfigMetaTag
            {
                Order = order,
                CustomDrawer = HslColorDrawer.Draw,
            });
        }

        // ------------------------------------------------------------------
        // 1. General
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<bool> Enabled;
        internal readonly ConfigEntry<bool> StartEnabled;
        internal readonly ConfigEntry<bool> ShowHud;
        internal readonly ConfigEntry<VisrColorMode> ColorMode;
        internal readonly ConfigEntry<VisrMode> Mode;

        // ------------------------------------------------------------------
        // 2. Shared Style
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<float> OutlineWidth;
        internal readonly ConfigEntry<float> OutlineIntensity;

        // ------------------------------------------------------------------
        // 3. Monochrome
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<Color> OutlineColor;
        internal readonly ConfigEntry<Color> ObjectFillColor;
        internal readonly ConfigEntry<float> ObjectFillStrength;
        internal readonly ConfigEntry<Color> SkyFillColor;
        internal readonly ConfigEntry<float> SkyFillStrength;

        // ------------------------------------------------------------------
        // 4. Full Color - Environment
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<Color> TerrainOutline;
        internal readonly ConfigEntry<Color> TerrainFill;
        internal readonly ConfigEntry<float> TerrainFillStrength;
        internal readonly ConfigEntry<Color> StaticOutline;
        internal readonly ConfigEntry<Color> StaticFill;
        internal readonly ConfigEntry<Color> CoastOutline;
        internal readonly ConfigEntry<Color> FullSkyFill;
        internal readonly ConfigEntry<float> FullSkyFillStrength;

        // ------------------------------------------------------------------
        // 4. Full Color - Units (Friendly / Enemy / Neutral)
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<Color> FriendlyUnitOutline;
        internal readonly ConfigEntry<Color> FriendlyUnitFill;
        internal readonly ConfigEntry<Color> EnemyUnitOutline;
        internal readonly ConfigEntry<Color> EnemyUnitFill;
        internal readonly ConfigEntry<Color> NeutralUnitOutline;
        internal readonly ConfigEntry<Color> NeutralUnitFill;
        internal readonly ConfigEntry<float> UnitFillStrength;

        // ------------------------------------------------------------------
        // 5. Effects
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<bool> NoiseEnabled;
        internal readonly ConfigEntry<float> NoiseStrength;
        internal readonly ConfigEntry<bool> CenterLimitEnabled;
        internal readonly ConfigEntry<float> CenterLimitAngle;
        internal readonly ConfigEntry<bool> CenterLimitCockpitOverlay;
        internal readonly ConfigEntry<float> CenterLimitCockpitOpacity;

        // ------------------------------------------------------------------
        // 6. Performance
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<bool> HiZOcclusionCulling;
        internal readonly ConfigEntry<float> TerrainMaxDistance;
        internal readonly ConfigEntry<float> PropMaxDistance;
        internal readonly ConfigEntry<float> BuildingMaxDistance;
        internal readonly ConfigEntry<float> MinDetailPixels;
        internal readonly ConfigEntry<float> UnitMaxDistance;
        internal readonly ConfigEntry<float> UnitMinDetailPixels;
        internal readonly ConfigEntry<bool> ExperimentalConeCulling;

        // ------------------------------------------------------------------
        // 99. Debug - development builds only (see Diag)
        // ------------------------------------------------------------------
#if NOVISR_DEV
        internal readonly ConfigEntry<bool> MaskDebug;
        internal readonly ConfigEntry<bool> MaskAll;
        internal readonly ConfigEntry<bool> ForceUnits;
        internal readonly ConfigEntry<KeyboardShortcut> ExportUnitsKey;
        internal readonly ConfigEntry<KeyboardShortcut> ExportPerfKey;
#endif

        internal VisrConfig(ConfigFile file)
        {
            // -- 1. General ------------------------------------------------
            Enabled = file.Bind("1. General", "Enabled", true,
                Desc("Master switch for the whole VISR overlay. Turning this off costs nothing.", 100));
            StartEnabled = file.Bind("1. General", "StartEnabled", false,
                Desc("Start with VISR already active when a mission loads.", 90));
            ShowHud = file.Bind("1. General", "ShowHud", true,
                Desc("Show the small VISR indicator in the top-left corner while VISR is active.", 70));
            ColorMode = file.Bind("1. General", "ColorMode", VisrColorMode.FullColor,
                Desc("Monochrome = unified outline/fill (uses 3. Monochrome). FullColor = faction colours (uses 4. Full Color - *).", 60));
            Mode = file.Bind("1. General", "Mode", VisrMode.Limited,
                Desc("Limited = only enemy targets your faction's datalink currently tracks are revealed (default, always forced in multiplayer). Boost = render every target the scene contains; single-player only.", 85));

            // -- 2. Shared Style -------------------------------------------
            OutlineWidth = file.Bind("2. Shared Style", "Width", 0.89f,
                Desc("Outline radius in screen pixels (shared by both Monochrome and FullColor).", 100,
                    new AcceptableValueRange<float>(0.5f, 6f)));
            OutlineIntensity = file.Bind("2. Shared Style", "Intensity", 0.42f,
                Desc("Brightness multiplier for every outline (shared by both Monochrome and FullColor).", 90,
                    new AcceptableValueRange<float>(0f, 5f)));

            // -- 3. Monochrome ---------------------------------------------
            OutlineColor = file.Bind("3. Monochrome", "OutlineColor", new Color(0.30f, 0.90f, 1.00f, 1f),
                DescColor("Unified outline colour used when ColorMode = Monochrome.", 100));
            ObjectFillColor = file.Bind("3. Monochrome", "ObjectColor", new Color(0.06f, 0.28f, 0.45f, 1f),
                DescColor("Interior fill colour for terrain, buildings and units in Monochrome mode.", 90));
            ObjectFillStrength = file.Bind("3. Monochrome", "ObjectStrength", 0.18f,
                Desc("Interior fill strength for solid objects in Monochrome mode.", 80,
                    new AcceptableValueRange<float>(0f, 1f)));
            SkyFillColor = file.Bind("3. Monochrome", "SkyColor", new Color(0.05f, 0.16f, 0.52f, 1f),
                DescColor("Sky fill colour in Monochrome mode.", 70));
            SkyFillStrength = file.Bind("3. Monochrome", "SkyStrength", 0.16f,
                Desc("Sky fill strength in Monochrome mode.", 60,
                    new AcceptableValueRange<float>(0f, 1f)));

            // -- 4. Full Color - Environment -------------------------------
            TerrainOutline = file.Bind("4. Full Color - Environment", "TerrainOutline", new Color(0.40f, 1.00f, 0.60f, 1f),
                DescColor("Terrain horizon/ridge outline colour in FullColor mode.", 100));
            TerrainFill = file.Bind("4. Full Color - Environment", "TerrainFill", new Color(0.18f, 0.75f, 0.38f, 1f),
                DescColor("Terrain interior fill colour in FullColor mode.", 90));
            TerrainFillStrength = file.Bind("4. Full Color - Environment", "TerrainFillStrength", 0.12f,
                Desc("Terrain/static fill strength in FullColor mode.", 80,
                    new AcceptableValueRange<float>(0f, 1f)));
            StaticOutline = file.Bind("4. Full Color - Environment", "StaticOutline", new Color(0.65f, 0.90f, 0.65f, 1f),
                DescColor("Static map props outline colour in FullColor mode.", 70));
            StaticFill = file.Bind("4. Full Color - Environment", "StaticFill", new Color(0.18f, 0.55f, 0.35f, 1f),
                DescColor("Static map props fill colour in FullColor mode.", 60));
            CoastOutline = file.Bind("4. Full Color - Environment", "CoastOutline", new Color(0.35f, 0.85f, 1.00f, 1f),
                DescColor("Coastline outline colour in FullColor mode.", 50));
            FullSkyFill = file.Bind("4. Full Color - Environment", "SkyFill", new Color(0.08f, 0.22f, 0.50f, 1f),
                DescColor("Sky fill colour in FullColor mode.", 40));
            FullSkyFillStrength = file.Bind("4. Full Color - Environment", "SkyFillStrength", 0.12f,
                Desc("Sky fill strength in FullColor mode.", 30,
                    new AcceptableValueRange<float>(0f, 1f)));

            // -- 4. Full Color - Units (Friendly / Enemy / Neutral) --------
            FriendlyUnitOutline = file.Bind("4. Full Color - Units", "FriendlyOutline", new Color(0.25f, 0.85f, 1.00f, 1f),
                DescColor("Friendly unit & building outline colour in FullColor mode.", 100));
            FriendlyUnitFill = file.Bind("4. Full Color - Units", "FriendlyFill", new Color(0.08f, 0.30f, 0.50f, 1f),
                DescColor("Friendly unit & building fill colour in FullColor mode.", 90));
            EnemyUnitOutline = file.Bind("4. Full Color - Units", "EnemyOutline", new Color(1.00f, 0.30f, 0.18f, 1f),
                DescColor("Enemy unit & building outline colour in FullColor mode.", 80));
            EnemyUnitFill = file.Bind("4. Full Color - Units", "EnemyFill", new Color(0.45f, 0.10f, 0.05f, 1f),
                DescColor("Enemy unit & building fill colour in FullColor mode.", 70));
            NeutralUnitOutline = file.Bind("4. Full Color - Units", "NeutralOutline", new Color(0.85f, 0.85f, 0.85f, 1f),
                DescColor("Neutral unit & building outline colour in FullColor mode.", 60));
            NeutralUnitFill = file.Bind("4. Full Color - Units", "NeutralFill", new Color(0.30f, 0.30f, 0.30f, 1f),
                DescColor("Neutral unit & building fill colour in FullColor mode.", 50));
            UnitFillStrength = file.Bind("4. Full Color - Units", "FillStrength", 0.14f,
                Desc("Unit & building fill strength in FullColor mode.", 40,
                    new AcceptableValueRange<float>(0f, 1f)));

            // -- 5. Effects ------------------------------------------------
            NoiseEnabled = file.Bind("5. Effects", "NoiseEnabled", false,
                Desc("Add animated night-vision style grain to the VISR overlay.", 100));
            NoiseStrength = file.Bind("5. Effects", "NoiseStrength", 1.0f,
                Desc("Grain strength (0 = invisible, 1 = maximum).", 90,
                    new AcceptableValueRange<float>(0f, 1f)));
            CenterLimitEnabled = file.Bind("5. Effects", "CenterLimitEnabled", true,
                Desc("Limit VISR to a cone around the view centre.", 80));
            CenterLimitAngle = file.Bind("5. Effects", "CenterLimitAngle", 52.3f,
                Desc("Full angular width of the overlay cone in degrees (90 = ±45°, 180 = full screen).", 70,
                    new AcceptableValueRange<float>(10f, 180f)));
            CenterLimitCockpitOverlay = file.Bind("5. Effects", "CenterLimitCockpitOverlay", true,
                Desc("When CenterLimit is active in cockpit view, overlay VISR over all opaque (non-glass) parts of your own aircraft (F-35 see-through effect).", 60));
            CenterLimitCockpitOpacity = file.Bind("5. Effects", "CenterLimitCockpitOpacity", 0.23f,
                Desc("Opacity of the VISR see-through overlay over own-aircraft opaque parts (0.23 = 23% VISR / 77% aircraft).", 50,
                    new AcceptableValueRange<float>(0f, 1f)));

            // -- 6. Performance --------------------------------------------
            HiZOcclusionCulling = file.Bind("6. Performance", "HiZOcclusionCulling", true,
                Desc("Use GPU Hi-Z occlusion culling to skip distant geometry hidden behind terrain and near buildings. " +
                     "Turn this off if distant objects pop or disappear.", 120));
            TerrainMaxDistance = file.Bind("6. Performance", "TerrainMaxDistance", 0f,
                Desc("Maximum distance (metres) for terrain tiles. 0 = unlimited. Terrain is the largest mesh pass; " +
                     "lowering this removes distant terrain and creates a clear CPU/GPU saving, at the cost of hiding " +
                     "the horizon beyond the limit.", 110,
                    new AcceptableValueRange<float>(0f, 50000f)));
            PropMaxDistance = file.Bind("6. Performance", "PropMaxDistance", 30000f,
                Desc("Maximum distance (metres) for non-airbase static props. 0 = unlimited (no distance cull).", 100,
                    new AcceptableValueRange<float>(0f, 50000f)));
            BuildingMaxDistance = file.Bind("6. Performance", "BuildingMaxDistance", 30000f,
                Desc("Maximum distance (metres) for buildings and scenery. Terrain, aircraft, ships and missiles are unaffected. 0 = unlimited (no distance cull).", 90,
                    new AcceptableValueRange<float>(0f, 50000f)));
            MinDetailPixels = file.Bind("6. Performance", "MinDetailPixels", 2.5f,
                Desc("Minimum projected radius (pixels) for static clutter props and scenery (units and buildings are unaffected). 0 = disable pixel culling.", 80,
                    new AcceptableValueRange<float>(0f, 6f)));
            UnitMaxDistance = file.Bind("6. Performance", "UnitMaxDistance", 40000f,
                Desc("Maximum distance (metres) for mobile units (aircraft, vehicles, ships). 0 = unlimited. " +
                     "Lower this for dense battles; raise it if distant units disappear.", 75,
                    new AcceptableValueRange<float>(0f, 100000f)));
            UnitMinDetailPixels = file.Bind("6. Performance", "UnitMinDetailPixels", 2.5f,
                Desc("Minimum projected radius (pixels) for mobile units and buildings. 0 = disable pixel culling. " +
                     "This is the main dense-unit performance knob; lower it to 0 if medium-range units pop.", 70,
                    new AcceptableValueRange<float>(0f, 6f)));
            ExperimentalConeCulling = file.Bind("6. Performance", "ExperimentalConeCulling", false,
                Desc("Experimental: cull geometry outside the CenterLimit cone on CPU. Disabled by default because close, large or animated objects can pop.", 60));

#if NOVISR_DEV
            // -- 99. Debug (development builds only) ------------------------
            MaskDebug = file.Bind("99. Debug", "MaskDebug", false,
                Desc("Overlay a colour-coded view of the VISR mask on the scene. Requires VISR to be active.", 100));
            MaskAll = file.Bind("99. Debug", "MaskAll", false,
                Desc("Diagnostic: ignore frustum, LOD, distance and cone culling.", 90));
            ForceUnits = file.Bind("99. Debug", "ForceUnits", false,
                Desc("Diagnostic: redraw every unit-owned batch into the mask with ZTest Always.", 80));
            ExportUnitsKey = file.Bind("99. Debug", "ExportUnitsKey", new KeyboardShortcut(KeyCode.F8),
                Desc("Write a complete unit dump (nearest first) to the plugin folder.", 70));
            ExportPerfKey = file.Bind("99. Debug", "ExportPerfKey", new KeyboardShortcut(KeyCode.F9),
                Desc("Write a performance report (CSV + summary) from the last ~30 seconds to the plugin folder.", 65));
#endif

            MigratePerformanceDefaults(file);
            file.SettingChanged += (sender, args) => _version++;
        }

        /// <summary>
        /// 1.0.3 shipped with Hi-Z and all unit culling disabled by default. Existing
        /// cfg files keep those values after an upgrade, so the new defaults would
        /// never reach current users. Migrate only when every performance value still
        /// matches the 1.0.3 default; a player who tuned any of them keeps their file.
        /// </summary>
        private void MigratePerformanceDefaults(ConfigFile file)
        {
            const string markerKey = "NOVISR_PerfDefaults_v1";
            try
            {
                if (PlayerPrefs.GetInt(markerKey, 0) != 0)
                    return;

                bool oldDefaults =
                    !HiZOcclusionCulling.Value &&
                    Mathf.Approximately(UnitMaxDistance.Value, 0f) &&
                    Mathf.Approximately(UnitMinDetailPixels.Value, 0f) &&
                    Mathf.Approximately(MinDetailPixels.Value, 1.2f);

                if (oldDefaults)
                {
                    HiZOcclusionCulling.Value = true;
                    UnitMaxDistance.Value = 40000f;
                    UnitMinDetailPixels.Value = 2.5f;
                    MinDetailPixels.Value = 2.5f;
                    file.Save();
                    Log.Always("VISR migrated 1.0.3 performance defaults to 1.0.4 (Hi-Z + unit culling).");
                }

                // Write the marker only after a successful save (or when there is
                // nothing to migrate), so a read-only cfg is retried next launch.
                PlayerPrefs.SetInt(markerKey, 1);
                PlayerPrefs.Save();
            }
            catch (Exception e)
            {
                // A read-only config file must never prevent the plugin from loading.
                Log.Warn("VISR performance-default migration skipped: " + e.Message);
            }
        }
    }
}
