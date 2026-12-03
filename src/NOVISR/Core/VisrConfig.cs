using BepInEx.Configuration;
using UnityEngine;

namespace NOVISR.Core
{
    /// <summary>
    /// All user-facing settings. Faction targets (buildings, air, sea, ground)
    /// share Friendly / Enemy / Neutral channels, and every outline category has
    /// independent Width and Intensity/Strength controls.
    /// </summary>
    internal sealed class VisrConfig
    {
        internal ConfigFile File { get; }
        // ------------------------------------------------------------------
        // General
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<bool> Enabled;
        internal readonly ConfigEntry<bool> StartEnabled;
        internal readonly ConfigEntry<KeyboardShortcut> ToggleKey;
        internal readonly ConfigEntry<bool> ShowHud;
        internal readonly ConfigEntry<bool> VerboseLogging;

        // ------------------------------------------------------------------
        // Friendly (buildings, airbase structures & units)
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<Color> FriendlyOutline;
        internal readonly ConfigEntry<float> FriendlyWidth;
        internal readonly ConfigEntry<float> FriendlyIntensity;
        internal readonly ConfigEntry<Color> FriendlyFill;
        internal readonly ConfigEntry<float> FriendlyFillStrength;

        // ------------------------------------------------------------------
        // Enemy (buildings, airbase structures & units)
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<Color> EnemyOutline;
        internal readonly ConfigEntry<float> EnemyWidth;
        internal readonly ConfigEntry<float> EnemyIntensity;
        internal readonly ConfigEntry<Color> EnemyFill;
        internal readonly ConfigEntry<float> EnemyFillStrength;

        // ------------------------------------------------------------------
        // Neutral (buildings, scenery & units)
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<Color> NeutralOutline;
        internal readonly ConfigEntry<float> NeutralWidth;
        internal readonly ConfigEntry<float> NeutralIntensity;
        internal readonly ConfigEntry<Color> NeutralFill;
        internal readonly ConfigEntry<float> NeutralFillStrength;

        // ------------------------------------------------------------------
        // Terrain (terrain + non-faction static facilities/roads/props)
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<Color> TerrainOutline;
        internal readonly ConfigEntry<float> TerrainWidth;
        internal readonly ConfigEntry<float> TerrainIntensity;
        internal readonly ConfigEntry<Color> TerrainFill;
        internal readonly ConfigEntry<float> TerrainFillStrength;
        internal readonly ConfigEntry<bool> TerrainRidgeOutlines;
        internal readonly ConfigEntry<float> TerrainRidgeSensitivity;
        internal readonly ConfigEntry<float> TerrainRidgeIntensity;

        // ------------------------------------------------------------------
        // Sky
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<Color> SkyFill;
        internal readonly ConfigEntry<float> SkyFillStrength;

        // ------------------------------------------------------------------
        // Coastline
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<Color> CoastOutline;
        internal readonly ConfigEntry<float> CoastWidth;
        internal readonly ConfigEntry<float> CoastStrength;

        // ------------------------------------------------------------------
        // Rendering & Targets
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<float> MaxDistance;
        internal readonly ConfigEntry<float> MinAngularSize;
        internal readonly ConfigEntry<bool> IncludeMissiles;
        internal readonly ConfigEntry<bool> IncludeStatics;
        internal readonly ConfigEntry<float> MinPropSize;

        internal VisrConfig(ConfigFile file)
        {
            File = file;
            // -- General ---------------------------------------------------
            Enabled = file.Bind("1. General", "Enabled", true,
                "Master switch for the whole VISR renderer. Turning this off costs nothing.");
            StartEnabled = file.Bind("1. General", "StartEnabled", false,
                "Start with VISR already active when a mission loads.");
            ToggleKey = file.Bind("1. General", "ToggleKey", new KeyboardShortcut(KeyCode.V),
                "Keyboard shortcut that toggles VISR. The radial menu also has a VISR entry.");
            ShowHud = file.Bind("1. General", "ShowHud", true,
                "Show the small VISR indicator in the top-left corner while VISR is active.");

            // -- Friendly --------------------------------------------------
            FriendlyOutline = file.Bind("2. Friendly", "Outline", new Color(0.30f, 0.90f, 1.00f, 1f),
                "Outline colour for all friendly units, buildings and airbase structures.");
            FriendlyWidth = file.Bind("2. Friendly", "OutlineWidth", 1.5f,
                new ConfigDescription("Outline radius (pixels) for friendly targets.",
                    new AcceptableValueRange<float>(0.5f, 6f)));
            FriendlyIntensity = file.Bind("2. Friendly", "OutlineIntensity", 1.2f,
                new ConfigDescription("Outline intensity multiplier for friendly targets.",
                    new AcceptableValueRange<float>(0f, 5f)));
            FriendlyFill = file.Bind("2. Friendly", "Fill", new Color(0.06f, 0.28f, 0.45f, 1f),
                "Fill colour for all friendly targets.");
            FriendlyFillStrength = file.Bind("2. Friendly", "FillStrength", 0.20f,
                new ConfigDescription("Fill strength for all friendly targets.",
                    new AcceptableValueRange<float>(0f, 1f)));

            // -- Enemy -----------------------------------------------------
            EnemyOutline = file.Bind("3. Enemy", "Outline", new Color(1.00f, 0.35f, 0.18f, 1f),
                "Outline colour for all enemy units, buildings and airbase structures.");
            EnemyWidth = file.Bind("3. Enemy", "OutlineWidth", 1.5f,
                new ConfigDescription("Outline radius (pixels) for enemy targets.",
                    new AcceptableValueRange<float>(0.5f, 6f)));
            EnemyIntensity = file.Bind("3. Enemy", "OutlineIntensity", 1.2f,
                new ConfigDescription("Outline intensity multiplier for enemy targets.",
                    new AcceptableValueRange<float>(0f, 5f)));
            EnemyFill = file.Bind("3. Enemy", "Fill", new Color(0.42f, 0.08f, 0.03f, 1f),
                "Fill colour for all enemy targets.");
            EnemyFillStrength = file.Bind("3. Enemy", "FillStrength", 0.20f,
                new ConfigDescription("Fill strength for all enemy targets.",
                    new AcceptableValueRange<float>(0f, 1f)));

            // -- Neutral ---------------------------------------------------
            NeutralOutline = file.Bind("4. Neutral", "Outline", new Color(0.80f, 0.85f, 0.90f, 1f),
                "Outline colour for neutral buildings, scenery and units.");
            NeutralWidth = file.Bind("4. Neutral", "OutlineWidth", 1.2f,
                new ConfigDescription("Outline radius (pixels) for neutral targets.",
                    new AcceptableValueRange<float>(0.5f, 6f)));
            NeutralIntensity = file.Bind("4. Neutral", "OutlineIntensity", 1.0f,
                new ConfigDescription("Outline intensity multiplier for neutral targets.",
                    new AcceptableValueRange<float>(0f, 5f)));
            NeutralFill = file.Bind("4. Neutral", "Fill", new Color(0.22f, 0.25f, 0.28f, 1f),
                "Fill colour for neutral targets.");
            NeutralFillStrength = file.Bind("4. Neutral", "FillStrength", 0.15f,
                new ConfigDescription("Fill strength for neutral targets.",
                    new AcceptableValueRange<float>(0f, 1f)));

            // -- Terrain ---------------------------------------------------
            TerrainOutline = file.Bind("5. Terrain", "Outline", new Color(0.35f, 1.00f, 0.65f, 1f),
                "Outline colour for terrain ridges and static facilities.");
            TerrainWidth = file.Bind("5. Terrain", "OutlineWidth", 1.2f,
                new ConfigDescription("Outline radius (pixels) for terrain silhouettes and ridges.",
                    new AcceptableValueRange<float>(0.5f, 6f)));
            TerrainIntensity = file.Bind("5. Terrain", "OutlineIntensity", 1.0f,
                new ConfigDescription("Outline intensity multiplier for terrain silhouettes.",
                    new AcceptableValueRange<float>(0f, 5f)));
            TerrainFill = file.Bind("5. Terrain", "Fill", new Color(0.10f, 0.45f, 0.25f, 1f),
                "Low-intensity terrain and static facility fill colour.");
            TerrainFillStrength = file.Bind("5. Terrain", "FillStrength", 0.12f,
                new ConfigDescription("Terrain fill strength.",
                    new AcceptableValueRange<float>(0f, 1f)));
            TerrainRidgeOutlines = file.Bind("5. Terrain", "InternalRidgeOutlines", true,
                "Draw outlines along internal mountain ridges, cliffs and static buildings in front of deeper terrain.");
            TerrainRidgeSensitivity = file.Bind("5. Terrain", "RidgeSensitivity", 0.025f,
                new ConfigDescription("Relative depth jump required for internal terrain ridges. Lower values outline gentler hills.",
                    new AcceptableValueRange<float>(0.005f, 0.15f)));
            TerrainRidgeIntensity = file.Bind("5. Terrain", "RidgeIntensity", 0.85f,
                new ConfigDescription("Intensity multiplier for internal terrain ridges relative to OutlineIntensity.",
                    new AcceptableValueRange<float>(0f, 3f)));

            // -- Sky -------------------------------------------------------
            SkyFill = file.Bind("6. Sky", "Fill", new Color(0.05f, 0.16f, 0.52f, 1f),
                "Sky fill colour. The sky is any pixel with no opaque geometry.");
            SkyFillStrength = file.Bind("6. Sky", "FillStrength", 0.16f,
                new ConfigDescription("Sky fill strength.",
                    new AcceptableValueRange<float>(0f, 1f)));

            // -- Coastline -------------------------------------------------
            CoastOutline = file.Bind("7. Coastline", "Color", new Color(0.30f, 0.95f, 1.00f, 1f),
                "Coastline colour where land physically meets water.");
            CoastWidth = file.Bind("7. Coastline", "OutlineWidth", 1.2f,
                new ConfigDescription("Outline radius (pixels) for coastlines.",
                    new AcceptableValueRange<float>(0.5f, 6f)));
            CoastStrength = file.Bind("7. Coastline", "OutlineIntensity", 1.0f,
                new ConfigDescription("Coastline intensity multiplier.",
                    new AcceptableValueRange<float>(0f, 5f)));

            // -- Rendering & Targets ---------------------------------------
            MaxDistance = file.Bind("8. Rendering", "MaxDistance", 20000f,
                new ConfigDescription("Buildings, units and static props farther than this are not drawn into the VISR mask (metres). Terrain is always included.",
                    new AcceptableValueRange<float>(500f, 60000f)));
            MinAngularSize = file.Bind("8. Rendering", "MinAngularSize", 0.0012f,
                new ConfigDescription("Targets whose radius/distance is below this are skipped. Raises FPS in dense cities.",
                    new AcceptableValueRange<float>(0f, 0.02f)));
            IncludeMissiles = file.Bind("9. Targets", "IncludeMissiles", true,
                "Classify missiles as air targets.");
            IncludeStatics = file.Bind("9. Targets", "IncludeStatics", true,
                "Include non-faction static map props and city buildings as terrain geometry.");
            MinPropSize = file.Bind("9. Targets", "MinPropSize", 1.5f,
                new ConfigDescription("Static props smaller than this (metres) are ignored to keep cities fast.",
                    new AcceptableValueRange<float>(0f, 30f)));

            VerboseLogging = file.Bind("99. Debug", "VerboseLogging", false,
                "Log target counts, batches and per-map scan details.");
        }
    }
}
