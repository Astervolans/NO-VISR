using BepInEx.Configuration;
using UnityEngine;

namespace NOVISR.Core
{
    /// <summary>
    /// All user-facing settings. The layout mirrors docs/04-configuration.md and
    /// the eight independent faction/category colour pairs required by the spec.
    /// </summary>
    internal sealed class VisrConfig
    {
        // ------------------------------------------------------------------
        // General
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<bool> Enabled;
        internal readonly ConfigEntry<bool> StartEnabled;
        internal readonly ConfigEntry<KeyboardShortcut> ToggleKey;
        internal readonly ConfigEntry<bool> ShowHud;
        internal readonly ConfigEntry<bool> VerboseLogging;

        // ------------------------------------------------------------------
        // Simple mode
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<bool> SimpleMode;
        internal readonly ConfigEntry<Color> SimpleFriendlyOutline;
        internal readonly ConfigEntry<Color> SimpleFriendlyFill;
        internal readonly ConfigEntry<Color> SimpleEnemyOutline;
        internal readonly ConfigEntry<Color> SimpleEnemyFill;

        // ------------------------------------------------------------------
        // Buildings (friendly / enemy / neutral)
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<Color> BuildingFriendlyOutline;
        internal readonly ConfigEntry<Color> BuildingFriendlyFill;
        internal readonly ConfigEntry<Color> BuildingEnemyOutline;
        internal readonly ConfigEntry<Color> BuildingEnemyFill;
        internal readonly ConfigEntry<Color> BuildingNeutralOutline;
        internal readonly ConfigEntry<Color> BuildingNeutralFill;
        internal readonly ConfigEntry<float> BuildingFillStrength;

        // ------------------------------------------------------------------
        // Air units
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<Color> AirFriendlyOutline;
        internal readonly ConfigEntry<Color> AirFriendlyFill;
        internal readonly ConfigEntry<Color> AirEnemyOutline;
        internal readonly ConfigEntry<Color> AirEnemyFill;

        // ------------------------------------------------------------------
        // Sea units
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<Color> SeaFriendlyOutline;
        internal readonly ConfigEntry<Color> SeaFriendlyFill;
        internal readonly ConfigEntry<Color> SeaEnemyOutline;
        internal readonly ConfigEntry<Color> SeaEnemyFill;

        // ------------------------------------------------------------------
        // Ground units
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<Color> GroundFriendlyOutline;
        internal readonly ConfigEntry<Color> GroundFriendlyFill;
        internal readonly ConfigEntry<Color> GroundEnemyOutline;
        internal readonly ConfigEntry<Color> GroundEnemyFill;

        // ------------------------------------------------------------------
        // Neutral units
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<Color> NeutralUnitOutline;
        internal readonly ConfigEntry<Color> NeutralUnitFill;
        internal readonly ConfigEntry<float> UnitFillStrength;

        // ------------------------------------------------------------------
        // Terrain
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<Color> TerrainOutline;
        internal readonly ConfigEntry<Color> TerrainFill;
        internal readonly ConfigEntry<float> TerrainFillStrength;

        // ------------------------------------------------------------------
        // Static facilities (map props: hangars, revetments, city blocks...)
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<Color> StaticOutline;
        internal readonly ConfigEntry<Color> StaticFill;
        internal readonly ConfigEntry<float> StaticFillStrength;

        // ------------------------------------------------------------------
        // Sky
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<Color> SkyFill;
        internal readonly ConfigEntry<float> SkyFillStrength;

        // ------------------------------------------------------------------
        // Coastline
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<Color> CoastOutline;
        internal readonly ConfigEntry<float> CoastStrength;

        // ------------------------------------------------------------------
        // Rendering
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<float> Width;
        internal readonly ConfigEntry<float> Intensity;
        internal readonly ConfigEntry<float> MaxDistance;
        internal readonly ConfigEntry<float> MinAngularSize;

        // ------------------------------------------------------------------
        // Targets
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<bool> IncludeMissiles;
        internal readonly ConfigEntry<bool> IncludeStatics;
        internal readonly ConfigEntry<float> MinPropSize;

        internal VisrConfig(ConfigFile file)
        {
            // -- General ---------------------------------------------------
            Enabled = file.Bind("1. General", "Enabled", true,
                "Master switch for the whole VISR renderer. Turning this off costs nothing.");
            StartEnabled = file.Bind("1. General", "StartEnabled", false,
                "Start with VISR already active when a mission loads.");
            ToggleKey = file.Bind("1. General", "ToggleKey", new KeyboardShortcut(KeyCode.V),
                "Keyboard shortcut that toggles VISR. The radial menu also has a VISR entry.");
            ShowHud = file.Bind("1. General", "ShowHud", true,
                "Show the small VISR indicator in the top-left corner while VISR is active.");
            VerboseLogging = file.Bind("99. Debug", "VerboseLogging", false,
                "Log target counts, batches and per-map scan details.");

            // -- Simple mode ----------------------------------------------
            SimpleMode = file.Bind("2. Simple mode", "Enabled", false,
                "Collapse the eight independent friendly/enemy colour pairs into two pairs. Neutral, terrain, static, sky and coast are not affected.");
            SimpleFriendlyOutline = file.Bind("2. Simple mode", "FriendlyOutline", new Color(0.30f, 0.90f, 1.00f, 1f),
                "Outline colour for every friendly category when simple mode is on.");
            SimpleFriendlyFill = file.Bind("2. Simple mode", "FriendlyFill", new Color(0.06f, 0.28f, 0.45f, 1f),
                "Fill colour for every friendly category when simple mode is on.");
            SimpleEnemyOutline = file.Bind("2. Simple mode", "EnemyOutline", new Color(1.00f, 0.35f, 0.18f, 1f),
                "Outline colour for every enemy category when simple mode is on.");
            SimpleEnemyFill = file.Bind("2. Simple mode", "EnemyFill", new Color(0.42f, 0.08f, 0.03f, 1f),
                "Fill colour for every enemy category when simple mode is on.");

            // -- Buildings ------------------------------------------------
            BuildingFriendlyOutline = file.Bind("3. Buildings", "FriendlyOutline", new Color(0.30f, 0.90f, 1.00f, 1f),
                "Friendly building outline (independent mode).");
            BuildingFriendlyFill = file.Bind("3. Buildings", "FriendlyFill", new Color(0.06f, 0.28f, 0.45f, 1f),
                "Friendly building fill (independent mode).");
            BuildingEnemyOutline = file.Bind("3. Buildings", "EnemyOutline", new Color(1.00f, 0.35f, 0.18f, 1f),
                "Enemy building outline (independent mode).");
            BuildingEnemyFill = file.Bind("3. Buildings", "EnemyFill", new Color(0.42f, 0.08f, 0.03f, 1f),
                "Enemy building fill (independent mode).");
            BuildingNeutralOutline = file.Bind("3. Buildings", "NeutralOutline", new Color(0.80f, 0.85f, 0.90f, 1f),
                "Neutral building outline.");
            BuildingNeutralFill = file.Bind("3. Buildings", "NeutralFill", new Color(0.22f, 0.25f, 0.28f, 1f),
                "Neutral building fill.");
            BuildingFillStrength = file.Bind("3. Buildings", "FillStrength", 0.12f,
                new ConfigDescription("Global fill strength for every building category.",
                    new AcceptableValueRange<float>(0f, 1f)));

            // -- Air units ------------------------------------------------
            AirFriendlyOutline = file.Bind("4. Air units", "FriendlyOutline", new Color(0.45f, 0.95f, 1.00f, 1f),
                "Friendly air unit outline (independent mode).");
            AirFriendlyFill = file.Bind("4. Air units", "FriendlyFill", new Color(0.06f, 0.30f, 0.48f, 1f),
                "Friendly air unit fill (independent mode).");
            AirEnemyOutline = file.Bind("4. Air units", "EnemyOutline", new Color(1.00f, 0.45f, 0.20f, 1f),
                "Enemy air unit outline (independent mode).");
            AirEnemyFill = file.Bind("4. Air units", "EnemyFill", new Color(0.48f, 0.12f, 0.04f, 1f),
                "Enemy air unit fill (independent mode).");

            // -- Sea units ------------------------------------------------
            SeaFriendlyOutline = file.Bind("5. Sea units", "FriendlyOutline", new Color(0.20f, 0.80f, 1.00f, 1f),
                "Friendly sea unit outline (independent mode).");
            SeaFriendlyFill = file.Bind("5. Sea units", "FriendlyFill", new Color(0.04f, 0.24f, 0.47f, 1f),
                "Friendly sea unit fill (independent mode).");
            SeaEnemyOutline = file.Bind("5. Sea units", "EnemyOutline", new Color(1.00f, 0.50f, 0.20f, 1f),
                "Enemy sea unit outline (independent mode).");
            SeaEnemyFill = file.Bind("5. Sea units", "EnemyFill", new Color(0.50f, 0.14f, 0.03f, 1f),
                "Enemy sea unit fill (independent mode).");

            // -- Ground units ---------------------------------------------
            GroundFriendlyOutline = file.Bind("6. Ground units", "FriendlyOutline", new Color(0.50f, 1.00f, 0.45f, 1f),
                "Friendly ground unit outline (independent mode).");
            GroundFriendlyFill = file.Bind("6. Ground units", "FriendlyFill", new Color(0.08f, 0.36f, 0.10f, 1f),
                "Friendly ground unit fill (independent mode).");
            GroundEnemyOutline = file.Bind("6. Ground units", "EnemyOutline", new Color(1.00f, 0.55f, 0.18f, 1f),
                "Enemy ground unit outline (independent mode).");
            GroundEnemyFill = file.Bind("6. Ground units", "EnemyFill", new Color(0.50f, 0.20f, 0.02f, 1f),
                "Enemy ground unit fill (independent mode).");

            // -- Neutral units --------------------------------------------
            NeutralUnitOutline = file.Bind("7. Neutral units", "Outline", new Color(0.80f, 0.85f, 0.90f, 1f),
                "Neutral unit outline (air, sea and ground units without a faction).");
            NeutralUnitFill = file.Bind("7. Neutral units", "Fill", new Color(0.22f, 0.25f, 0.28f, 1f),
                "Neutral unit fill.");
            UnitFillStrength = file.Bind("7. Neutral units", "FillStrength", 0.14f,
                new ConfigDescription("Global fill strength for every unit category (including neutral units).",
                    new AcceptableValueRange<float>(0f, 1f)));

            // -- Terrain --------------------------------------------------
            TerrainOutline = file.Bind("8. Terrain", "Outline", new Color(0.35f, 1.00f, 0.65f, 1f),
                "Terrain silhouette colour. Drawn where visible terrain meets the sky.");
            TerrainFill = file.Bind("8. Terrain", "Fill", new Color(0.10f, 0.45f, 0.25f, 1f),
                "Low-intensity terrain fill colour.");
            TerrainFillStrength = file.Bind("8. Terrain", "FillStrength", 0.10f,
                new ConfigDescription("Terrain fill strength. Keep this low; the silhouette carries the effect.",
                    new AcceptableValueRange<float>(0f, 1f)));

            // -- Static facilities ---------------------------------------
            StaticOutline = file.Bind("9. Static facilities", "Outline", new Color(0.35f, 0.85f, 1.00f, 1f),
                "Static map facility outline (hangars, revetments, city blocks, props).");
            StaticFill = file.Bind("9. Static facilities", "Fill", new Color(0.08f, 0.25f, 0.40f, 1f),
                "Static map facility fill.");
            StaticFillStrength = file.Bind("9. Static facilities", "FillStrength", 0.08f,
                new ConfigDescription("Static facility fill strength.",
                    new AcceptableValueRange<float>(0f, 1f)));

            // -- Sky ------------------------------------------------------
            SkyFill = file.Bind("10. Sky", "Fill", new Color(0.05f, 0.16f, 0.52f, 1f),
                "Sky fill colour. The sky is any pixel with no opaque geometry.");
            SkyFillStrength = file.Bind("10. Sky", "FillStrength", 0.12f,
                new ConfigDescription("Sky fill strength.",
                    new AcceptableValueRange<float>(0f, 1f)));

            // -- Coastline ------------------------------------------------
            CoastOutline = file.Bind("11. Coastline", "Color", new Color(0.30f, 0.95f, 1.00f, 1f),
                "Coastline colour. Drawn only where land meets visible water; the sea itself is never filled.");
            CoastStrength = file.Bind("11. Coastline", "Strength", 1.0f,
                new ConfigDescription("Coastline strength multiplier.",
                    new AcceptableValueRange<float>(0f, 4f)));

            // -- Rendering ------------------------------------------------
            Width = file.Bind("12. Rendering", "Width", 1.2f,
                new ConfigDescription("Outline radius in screen pixels. The visible line is roughly twice this.",
                    new AcceptableValueRange<float>(0.5f, 6f)));
            Intensity = file.Bind("12. Rendering", "Intensity", 1.0f,
                new ConfigDescription("Global multiplier for every outline colour.",
                    new AcceptableValueRange<float>(0.1f, 5f)));
            MaxDistance = file.Bind("12. Rendering", "MaxDistance", 20000f,
                new ConfigDescription("Buildings, units and static props farther than this are not drawn into the VISR mask (metres). Terrain is always included.",
                    new AcceptableValueRange<float>(500f, 60000f)));
            MinAngularSize = file.Bind("12. Rendering", "MinAngularSize", 0.0012f,
                new ConfigDescription("Targets whose radius/distance is below this are skipped. Raises FPS in dense cities.",
                    new AcceptableValueRange<float>(0f, 0.02f)));

            // -- Targets --------------------------------------------------
            IncludeMissiles = file.Bind("13. Targets", "IncludeMissiles", true,
                "Classify missiles as air units.");
            IncludeStatics = file.Bind("13. Targets", "IncludeStatics", true,
                "Draw static map props (layer Statics) into the VISR mask.");
            MinPropSize = file.Bind("13. Targets", "MinPropSize", 1.5f,
                new ConfigDescription("Static props smaller than this (metres) are ignored to keep cities fast.",
                    new AcceptableValueRange<float>(0f, 30f)));
        }
    }
}
