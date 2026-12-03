using System;
using System.Reflection;
using BepInEx.Configuration;
using NuclearOption.MissionEditorScripts;
using HarmonyLib;
using UnityEngine;

namespace NOBNV
{
    internal static class VisrMode
    {
        internal static bool Active;

        internal static void Toggle()
        {
            Active = !Active;
            LogEx.Always($"VISR {(Active ? "enabled" : "disabled")}.");
        }
    }

    internal sealed class VisrController : MonoBehaviour
    {
        private GUIStyle _style;

        private void Awake()
        {
            VisrMode.Active = Plugin.StartEnabled.Value;
        }

        private void Update()
        {
            if (Plugin.ToggleKey == null || !Plugin.ToggleKey.Value.IsDown())
                return;
            if (InputFieldChecker.InsideInputField)
                return;
            VisrMode.Toggle();
        }

        private void OnGUI()
        {
            if (!Plugin.ShowHud.Value || !VisrMode.Active) return;

            if (_style == null)
            {
                _style = new GUIStyle(GUI.skin.label)
                {
                    fontSize = 15,
                    fontStyle = FontStyle.Bold,
                    normal = { textColor = new Color(0.55f, 0.95f, 1f, 0.95f) },
                };
            }

            GUI.Label(new Rect(16f, 16f, 140f, 24f), "VISR", _style);
        }
    }

    internal static class VisrRadialMenu
    {
        private static RadialMenuAction _visr;
        private static readonly FieldInfo ActionsMainField =
            AccessTools.Field(typeof(RadialMenuMain), "actionsMain");

        internal static bool IsVisr(RadialMenuAction action)
        {
            return action != null && (ReferenceEquals(action, _visr) || action.name == "NOBNV_VISR");
        }

        internal static void Inject(RadialMenuMain menu)
        {
            if (menu == null || ActionsMainField == null) return;

            var actions = (RadialMenuAction[])ActionsMainField.GetValue(menu);
            if (actions == null || actions.Length == 0) return;

            for (int i = 0; i < actions.Length; i++)
            {
                if (IsVisr(actions[i])) return;
            }

            if (_visr == null)
            {
                RadialMenuAction template = null;
                for (int i = 0; i < actions.Length; i++)
                {
                    if (actions[i] != null && actions[i].GetActionType() == RadialMenuAction.ActionType.Nightvis)
                    {
                        template = actions[i];
                        break;
                    }
                }
                if (template == null) return;

                _visr = UnityEngine.Object.Instantiate(template);
                _visr.name = "NOBNV_VISR";
                _visr.DisplayName = "VISR";
                _visr.hideFlags = HideFlags.DontSave;
            }

            var expanded = new RadialMenuAction[actions.Length + 1];
            Array.Copy(actions, expanded, actions.Length);
            expanded[actions.Length] = _visr;
            ActionsMainField.SetValue(menu, expanded);
            LogEx.Always("VISR radial-menu entry injected.");
        }
    }

    [HarmonyPatch(typeof(RadialMenuMain), "SetupMain")]
    internal static class VisrRadialSetupPatch
    {
        private static void Prefix(RadialMenuMain __instance)
        {
            try { VisrRadialMenu.Inject(__instance); }
            catch (Exception e) { LogEx.Warn("VISR radial-menu injection failed: " + e.Message); }
        }
    }

    [HarmonyPatch(typeof(RadialMenuAction), "TriggerAction")]
    internal static class VisrRadialTriggerPatch
    {
        private static bool Prefix(RadialMenuAction __instance)
        {
            if (!VisrRadialMenu.IsVisr(__instance)) return true;
            VisrMode.Toggle();
            return false;
        }
    }
}