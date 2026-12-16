using System;
using BepInEx.Configuration;
using HarmonyLib;
using NuclearOption.MissionEditorScripts;
using UnityEngine;
using NOVISR.Core;

namespace NOVISR.UI
{
    /// <summary>
    /// Keyboard toggle + top-left VISR indicator. Input is blocked while the game
    /// is in a text field or has a cursor mode active, mirroring NightVision.Toggle.
    /// </summary>
    internal sealed class VisrController : MonoBehaviour
    {
        private GUIStyle _style;
#if NOVISR_DEV
        private GUIStyle _debugTitleStyle;
        private GUIStyle _legendStyle;
#endif
        private bool _startApplied;

#if NOVISR_DEV
        // Display-space approximations of the linear colours in
        // Composite.shader's DebugColorOf(). Keep the order in sync with
        // VisrCategory (None/sky, no-mask, Terrain, Static, Building F/E/N,
        // Unit Air/Sea/Ground F/E, Unit Neutral, Water).
        private static readonly string[] DebugLabels =
        {
            "None / sky",
            "No mask (depth)",
            "Terrain",
            "Static",
            "Building friendly",
            "Building enemy",
            "Building neutral",
            "Air friendly",
            "Air enemy",
            "Sea friendly",
            "Sea enemy",
            "Ground friendly",
            "Ground enemy",
            "Unit neutral",
            "Water",
        };

        private static readonly Color[] DebugColors =
        {
            new Color(0.00f, 0.10f, 0.25f, 1f),
            new Color(1.00f, 0.00f, 1.00f, 1f),
            new Color(0.00f, 0.62f, 0.00f, 1f),
            new Color(0.77f, 0.66f, 0.00f, 1f),
            new Color(0.00f, 0.53f, 0.95f, 1f),
            new Color(0.95f, 0.00f, 0.00f, 1f),
            new Color(0.70f, 0.70f, 0.70f, 1f),
            new Color(0.35f, 0.95f, 1.00f, 1f),
            new Color(1.00f, 0.45f, 0.25f, 1f),
            new Color(0.00f, 0.95f, 0.62f, 1f),
            new Color(1.00f, 0.55f, 0.00f, 1f),
            new Color(0.45f, 1.00f, 0.45f, 1f),
            new Color(1.00f, 0.72f, 0.15f, 1f),
            new Color(0.95f, 0.95f, 0.85f, 1f),
            new Color(0.00f, 0.32f, 0.90f, 1f),
        };
#endif

        private void Start()
        {
            ConfigMenuPatch.TryInstall(Plugin.HarmonyInstance);
        }

        private void Update()
        {
            VisrConfig config = Plugin.Settings;
            VisrState state = Plugin.State;
            if (config == null || state == null)
                return;

            // Fairness guard: multiplayer sessions are pinned to Limited for everyone.
            MultiplayerGuard.EnsureUpdated();

            bool inMission = IsInMission();

            if (!inMission)
            {
                _startApplied = false;
            }
            else if (config.StartEnabled.Value && !_startApplied)
            {
                _startApplied = true;
                state.Set(true);
            }

            if (VisrKeybind.IsToggleDown() && IsInputAvailable())
            {
                state.Toggle();
                return;
            }

#if NOVISR_DEV
            if (config.ExportUnitsKey.Value.IsDown() && IsInputAvailable())
                VisrUnitDump.Export();
            if (config.ExportPerfKey.Value.IsDown() && IsInputAvailable())
                VisrPerfMonitor.Export();
#endif
        }

        private static bool IsInMission()
        {
            try
            {
                GameState gameState = GameManager.gameState;
                return gameState == GameState.SinglePlayer || gameState == GameState.Multiplayer;
            }
            catch
            {
                return false;
            }
        }

        private static bool IsInputAvailable()
        {
            try
            {
                if (InputFieldChecker.InsideInputField)
                    return false;

                CursorFlags flags = CursorManager.GetFlags();
                if (GameManager.gameState == GameState.Editor)
                    return flags == CursorFlags.NotInGame;

                return flags == CursorFlags.None;
            }
            catch
            {
                return true;
            }
        }

        private void OnGUI()
        {
            VisrConfig config = Plugin.Settings;
            VisrState state = Plugin.State;
            if (config == null || state == null || !state.Active)
                return;

            bool showHud = config.ShowHud.Value;
#if NOVISR_DEV
            bool maskDebug = Diag.MaskDebug;
            if (!showHud && !maskDebug)
                return;
#else
            if (!showHud)
                return;
            if (Event.current.type != EventType.Repaint)
                return;
#endif

            EnsureStyles();

            float y = 16f;
            if (showHud)
            {
                GUI.Label(new Rect(16f, y, 260f, 24f), HudLabel(), _style);
                y += 26f;
            }

#if NOVISR_DEV
            if (maskDebug)
            {
                GUI.Label(new Rect(16f, y, 320f, 22f),
                    config.MaskAll.Value
                        ? "MASK DEBUG [ALL]"
                        : config.ForceUnits.Value ? "MASK DEBUG [FORCE]" : "MASK DEBUG",
                    _debugTitleStyle);
                y += 24f;

                if (GUI.Button(new Rect(16f, y, 210f, 22f), "Export unit list (near->far)"))
                    VisrUnitDump.Export();
                y += 26f;

                if (GUI.Button(new Rect(16f, y, 210f, 22f), "Export perf report (CSV + summary)"))
                    VisrPerfMonitor.Export();
                y += 26f;

                bool maskAll = GUI.Toggle(new Rect(16f, y, 200f, 22f), config.MaskAll.Value, " MaskAll");
                if (maskAll != config.MaskAll.Value)
                    config.MaskAll.Value = maskAll;
                y += 24f;

                bool forceUnits = GUI.Toggle(new Rect(16f, y, 200f, 22f), config.ForceUnits.Value, " ForceUnits");
                if (forceUnits != config.ForceUnits.Value)
                    config.ForceUnits.Value = forceUnits;
                y += 24f;

                if (config.CenterLimitEnabled.Value)
                {
                    GUI.Label(new Rect(16f, y, 470f, 20f),
                        "CenterLimit view: yellow=outer cone, orange=inner feather (dimmed outside)",
                        _legendStyle);
                    y += 18f;

                    string cullText = "Cull scissor (white): full screen";
                    NOVISR.Rendering.VisrRenderer renderer = Plugin.Renderer;
                    if (renderer != null && renderer.DebugCullRectValid && renderer.DebugCullRect.width > 0f)
                    {
                        Rect r = renderer.DebugCullRect;
                        int targetWidth = renderer.Targets.Width > 0 ? renderer.Targets.Width : Mathf.Max(1, Screen.width);
                        cullText = string.Format(
                            "Cull scissor (white): {0:F0}x{1:F0} px at ({2:F0},{3:F0}) ({4:F0}% of width)",
                            r.width, r.height, r.x, r.y, 100f * r.width / targetWidth);
                    }
                    GUI.Label(new Rect(16f, y, 470f, 20f), cullText, _legendStyle);
                    y += 18f;
                }

                DrawMaskLegend(new Rect(16f, y, 190f, DebugLabels.Length * 16f + 12f));
            }
#endif
        }

        private static string HudLabel()
        {
            // Limited is the product default, so it keeps the plain VISR badge; Boost is
            // the single-player extra that has to be called out.
            return MultiplayerGuard.LimitedActive ? "VISR" : "VISR-Boost";
        }

#if NOVISR_DEV
        private void DrawMaskLegend(Rect panel)
        {
            Color previous = GUI.color;

            GUI.color = new Color(0f, 0f, 0f, 0.55f);
            GUI.DrawTexture(panel, Texture2D.whiteTexture);

            for (int i = 0; i < DebugLabels.Length; i++)
            {
                float rowY = panel.y + 6f + i * 16f;

                GUI.color = DebugColors[i];
                GUI.DrawTexture(new Rect(panel.x + 8f, rowY + 2f, 10f, 10f), Texture2D.whiteTexture);

                GUI.color = Color.white;
                GUI.Label(new Rect(panel.x + 24f, rowY - 1f, panel.width - 28f, 16f),
                    DebugLabels[i], _legendStyle);
            }

            GUI.color = previous;
        }
#endif

        private void EnsureStyles()
        {
            if (_style == null)
            {
                _style = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 15,
                    fontStyle = FontStyle.Bold,
                    normal =
                    {
                        textColor = new Color(0.55f, 0.95f, 1f, 0.95f),
                    },
                };
            }

#if NOVISR_DEV
            if (_debugTitleStyle == null)
            {
                _debugTitleStyle = new GUIStyle(_style)
                {
                    fontSize = 13,
                    normal =
                    {
                        textColor = new Color(1f, 0.85f, 0.25f, 0.98f),
                    },
                };
            }

            if (_legendStyle == null)
            {
                _legendStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 12,
                    normal =
                    {
                        textColor = new Color(1f, 1f, 1f, 0.95f),
                    },
                };
            }
#endif
        }
    }
}
