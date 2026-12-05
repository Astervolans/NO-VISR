using BepInEx.Configuration;
using UnityEngine;

namespace NOVISR.Core
{
    /// <summary>
    /// Minimal user-facing settings.
    ///
    /// The renderer itself uses one unified outline style (terrain edges,
    /// coastlines and unit/building silhouettes all share it) and exactly two
    /// fills: object fill and sky fill. Everything else is fixed in code.
    ///
    /// The two optional extras on top of the basic overlay are:
    ///  - a night-vision style animated grain;
    ///  - a view-centre angular limit for the whole overlay.
    /// </summary>
    internal sealed class VisrConfig
    {
        // ------------------------------------------------------------------
        // 1. General
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<bool> Enabled;
        internal readonly ConfigEntry<bool> StartEnabled;
        internal readonly ConfigEntry<KeyboardShortcut> ToggleKey;
        internal readonly ConfigEntry<bool> ShowHud;

        // ------------------------------------------------------------------
        // 2. Outline (unified: terrain edges, coastlines, units, buildings)
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<Color> OutlineColor;
        internal readonly ConfigEntry<float> OutlineWidth;
        internal readonly ConfigEntry<float> OutlineIntensity;

        // ------------------------------------------------------------------
        // 3. Fill (only two fills exist: solid objects and sky)
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<Color> ObjectFillColor;
        internal readonly ConfigEntry<float> ObjectFillStrength;
        internal readonly ConfigEntry<Color> SkyFillColor;
        internal readonly ConfigEntry<float> SkyFillStrength;

        // ------------------------------------------------------------------
        // 4. Noise (night-vision style grain)
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<bool> NoiseEnabled;
        internal readonly ConfigEntry<float> NoiseStrength;

        // ------------------------------------------------------------------
        // 5. Center limit (view-centre cone for the whole overlay)
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<bool> CenterLimitEnabled;
        internal readonly ConfigEntry<float> CenterLimitAngle;

        // ------------------------------------------------------------------
        // 99. Debug
        // ------------------------------------------------------------------
        internal readonly ConfigEntry<bool> MaskDebug;
        internal readonly ConfigEntry<bool> MaskAll;
        internal readonly ConfigEntry<bool> ForceUnits;
        internal readonly ConfigEntry<KeyboardShortcut> ExportUnitsKey;

        internal VisrConfig(ConfigFile file)
        {
            // -- 1. General ------------------------------------------------
            Enabled = file.Bind("1. General", "Enabled", true,
                "Master switch for the whole VISR overlay. Turning this off costs nothing.");
            StartEnabled = file.Bind("1. General", "StartEnabled", false,
                "Start with VISR already active when a mission loads.");
            ToggleKey = file.Bind("1. General", "ToggleKey", new KeyboardShortcut(KeyCode.V),
                "Keyboard shortcut that toggles VISR. The radial menu also has a VISR entry.");
            ShowHud = file.Bind("1. General", "ShowHud", true,
                "Show the small VISR indicator in the top-left corner while VISR is active.");

            // -- 2. Outline ------------------------------------------------
            OutlineColor = file.Bind("2. Outline", "Color", new Color(0.30f, 0.90f, 1.00f, 1f),
                "One colour for every outline: terrain edges, coastlines and unit/building silhouettes.");
            OutlineWidth = file.Bind("2. Outline", "Width", 1.5f,
                new ConfigDescription("Outline radius in screen pixels. The drawn line is roughly twice this wide.",
                    new AcceptableValueRange<float>(0.5f, 6f)));
            OutlineIntensity = file.Bind("2. Outline", "Intensity", 1.1f,
                new ConfigDescription("Brightness multiplier for every outline.",
                    new AcceptableValueRange<float>(0f, 5f)));

            // -- 3. Fill ---------------------------------------------------
            ObjectFillColor = file.Bind("3. Fill", "ObjectColor", new Color(0.06f, 0.28f, 0.45f, 1f),
                "Interior fill colour for every solid object (terrain, buildings and units).");
            ObjectFillStrength = file.Bind("3. Fill", "ObjectStrength", 0.18f,
                new ConfigDescription("Interior fill strength for solid objects.",
                    new AcceptableValueRange<float>(0f, 1f)));
            SkyFillColor = file.Bind("3. Fill", "SkyColor", new Color(0.05f, 0.16f, 0.52f, 1f),
                "Fill colour for pixels where there is no opaque geometry.");
            SkyFillStrength = file.Bind("3. Fill", "SkyStrength", 0.16f,
                new ConfigDescription("Sky fill strength.",
                    new AcceptableValueRange<float>(0f, 1f)));

            // -- 4. Noise --------------------------------------------------
            NoiseEnabled = file.Bind("4. Noise", "Enabled", false,
                "Add animated night-vision style grain to the VISR overlay.");
            NoiseStrength = file.Bind("4. Noise", "Strength", 0.35f,
                new ConfigDescription("Grain strength (0 = invisible, 1 = maximum).",
                    new AcceptableValueRange<float>(0f, 1f)));

            // -- 5. Center limit ------------------------------------------
            CenterLimitEnabled = file.Bind("5. Center limit", "Enabled", false,
                "Limit the whole VISR overlay to a cone around the centre of the view.");
            CenterLimitAngle = file.Bind("5. Center limit", "Angle", 90f,
                new ConfigDescription("Full angular width of the overlay cone in degrees: 90 keeps the centre ±45°. 180 = the whole view.",
                    new AcceptableValueRange<float>(10f, 180f)));

            // -- 99. Debug ------------------------------------------------
            MaskDebug = file.Bind("99. Debug", "MaskDebug", false,
                "Overlay a colour-coded view of the VISR mask on the scene. Requires VISR to be active; noise and the centre limit are ignored while debugging.");
            MaskAll = file.Bind("99. Debug", "MaskAll", false,
                "Diagnostic: draw every registered target into the mask, ignoring the camera frustum and LOD selection. Requires MaskDebug. If an object appears only with this on, it is registered but outside the tested view volume.");
            ExportUnitsKey = file.Bind("99. Debug", "ExportUnitsKey", new KeyboardShortcut(KeyCode.F8),
                "Write a complete unit dump (nearest first) to the plugin folder. Also available as a button in the mask-debug overlay.");
            ForceUnits = file.Bind("99. Debug", "ForceUnits", false,
                "Diagnostic: redraw every unit-owned batch into the mask with ZTest Always. If the ship appears only with this on, the depth test is rejecting it; if it appears at the wrong place, the cached transform/mesh is stale.");
        }
    }
}
