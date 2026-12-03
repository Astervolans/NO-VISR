using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using NOVISR.Core;

namespace NOVISR.UI
{
    /// <summary>
    /// Injects a VISR entry into the game's main radial menu by cloning the
    /// Nightvision ScriptableObject. The clone is recognised by reference (and by
    /// name as a fallback after a domain reload) and intercepted before the
    /// original TriggerAction can run.
    /// </summary>
    internal static class VisrRadialMenu
    {
        internal const string ActionName = "NOVISR_VISR";

        private static readonly FieldInfo ActionsMainField =
            AccessTools.Field(typeof(RadialMenuMain), "actionsMain");

        private static RadialMenuAction _visr;

        internal static bool IsVisr(RadialMenuAction action)
        {
            if (action == null)
                return false;

            return ReferenceEquals(action, _visr) || action.name == ActionName;
        }

        internal static void Inject(RadialMenuMain menu)
        {
            if (menu == null || ActionsMainField == null)
                return;

            if (!(ActionsMainField.GetValue(menu) is RadialMenuAction[] actions) || actions.Length == 0)
                return;

            for (int i = 0; i < actions.Length; i++)
            {
                if (IsVisr(actions[i]))
                    return;
            }

            if (_visr == null)
            {
                RadialMenuAction template = null;
                for (int i = 0; i < actions.Length; i++)
                {
                    if (actions[i] != null &&
                        actions[i].GetActionType() == RadialMenuAction.ActionType.Nightvis)
                    {
                        template = actions[i];
                        break;
                    }
                }

                if (template == null)
                    return;

                _visr = UnityEngine.Object.Instantiate(template);
                _visr.name = ActionName;
                _visr.DisplayName = "VISR";
                _visr.hideFlags = HideFlags.DontSave;
            }

            var expanded = new RadialMenuAction[actions.Length + 1];
            Array.Copy(actions, expanded, actions.Length);
            expanded[actions.Length] = _visr;
            ActionsMainField.SetValue(menu, expanded);

            Log.Always("VISR radial-menu entry injected.");
        }

        internal static void Cleanup()
        {
            if (_visr != null)
            {
                UnityEngine.Object.Destroy(_visr);
                _visr = null;
            }
        }
    }

    [HarmonyPatch(typeof(RadialMenuMain), "SetupMain")]
    internal static class VisrRadialSetupPatch
    {
        private static void Prefix(RadialMenuMain __instance)
        {
            try
            {
                VisrRadialMenu.Inject(__instance);
            }
            catch (Exception e)
            {
                Log.Warn("VISR radial-menu injection failed: " + e.Message);
            }
        }
    }

    [HarmonyPatch(typeof(RadialMenuAction), nameof(RadialMenuAction.TriggerAction))]
    internal static class VisrRadialTriggerPatch
    {
        private static bool Prefix(RadialMenuAction __instance)
        {
            if (!VisrRadialMenu.IsVisr(__instance))
                return true;

            try
            {
                Plugin.State.Toggle();
            }
            catch (Exception e)
            {
                Log.Warn("VISR radial-menu toggle failed: " + e.Message);
            }

            return false;
        }
    }
}
