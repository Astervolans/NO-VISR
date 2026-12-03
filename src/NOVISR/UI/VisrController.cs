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
        private bool _startApplied;

        private void Update()
        {
            VisrConfig config = Plugin.Settings;
            VisrState state = Plugin.State;
            if (config == null || state == null)
                return;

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

            KeyboardShortcut shortcut = config.ToggleKey.Value;
            if (!shortcut.IsDown())
                return;

            if (!IsInputAvailable())
                return;

            state.Toggle();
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
            if (Plugin.Settings == null || Plugin.State == null)
                return;

            if (!Plugin.Settings.ShowHud.Value || !Plugin.State.Active)
                return;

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

            GUI.Label(new Rect(16f, 16f, 160f, 24f), "VISR", _style);
        }
    }
}
