using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Rewired;
using Rewired.Data;
using Rewired.Data.Mapping;
using Rewired.UI.ControlMapper;
using UnityEngine;

namespace NOVISR.Core
{
    /// <summary>
    /// Registers a native Rewired "VISR" input action inside Nuclear Option's own
    /// input system so players bind it directly in Options -> Controls -> Edit Bindings
    /// alongside "Night Vis" (keyboard, mouse, or HOTAS/controller), with persistence
    /// handled by Rewired's UserDataStore.
    /// </summary>
    internal static class VisrKeybind
    {
        internal const string ActionName = "VISR";
        internal const string DescriptiveName = "Toggle VISR";

        private const int PreferredActionId = 9100;
        private const string NightVisActionName = "Night Vis";
        // v3: v2 was written before the binding existed, so anyone whose first seeding
        // failed carries a stale "already seeded" marker with no binding. Bumping the key
        // gives those installs exactly one fresh seeding attempt under the fixed logic.
        private const string SeededPrefKey = "NOVISR_RewiredDefaultSeeded_v3";

        private static readonly FieldInfo UserDataField =
            AccessTools.Field(typeof(InputManager_Base), "_userData");
        private static readonly FieldInfo ActionIdCounterField =
            AccessTools.Field(typeof(UserData), "actionIdCounter");
        private static readonly FieldInfo UserDataKeyboardMapsField =
            AccessTools.Field(typeof(UserData), "keyboardMaps");

        private static readonly FieldInfo ActionNameField =
            AccessTools.Field(typeof(InputAction), "_name");
        private static readonly FieldInfo ActionDescNameField =
            AccessTools.Field(typeof(InputAction), "_descriptiveName");
        private static readonly FieldInfo ActionTypeField =
            AccessTools.Field(typeof(InputAction), "_type");
        private static readonly FieldInfo ActionAssignableField =
            AccessTools.Field(typeof(InputAction), "_userAssignable");
        private static readonly FieldInfo ActionBehaviorField =
            AccessTools.Field(typeof(InputAction), "_behaviorId");
        private static readonly FieldInfo ActionCategoryField =
            AccessTools.Field(typeof(InputAction), "_categoryId");

        private static readonly FieldInfo AemActionCategoryIdField =
            AccessTools.Field(typeof(ActionElementMap), "_actionCategoryId");
        private static readonly FieldInfo AemActionIdField =
            AccessTools.Field(typeof(ActionElementMap), "_actionId");
        private static readonly FieldInfo AemElementTypeField =
            AccessTools.Field(typeof(ActionElementMap), "_elementType");
        private static readonly FieldInfo AemAxisRangeField =
            AccessTools.Field(typeof(ActionElementMap), "_axisRange");
        private static readonly FieldInfo AemKeyboardKeyCodeField =
            AccessTools.Field(typeof(ActionElementMap), "_keyboardKeyCode");

        private static readonly FieldInfo ControlMapperMappingSetsField =
            AccessTools.Field(typeof(ControlMapper), "_mappingSets");
        private static readonly FieldInfo MappingSetActionListModeField =
            AccessTools.Field(typeof(ControlMapper).GetNestedType("MappingSet", BindingFlags.NonPublic | BindingFlags.Public), "_actionListMode");
        private static readonly FieldInfo MappingSetActionIdsField =
            AccessTools.Field(typeof(ControlMapper).GetNestedType("MappingSet", BindingFlags.NonPublic | BindingFlags.Public), "_actionIds");
        private static readonly FieldInfo MappingSetActionIdsReadOnlyField =
            AccessTools.Field(typeof(ControlMapper).GetNestedType("MappingSet", BindingFlags.NonPublic | BindingFlags.Public), "_actionIdsReadOnly");

        private static int _visrActionId = -1;
        private static int _nightVisActionId = -1;
        private static bool _savedDefaultChecked;
        private static bool _warnedFallback;
        private static bool _usingKeyCodeFallback;
        private static bool _registrationLookupResolved;

        internal static bool IsRegistered
        {
            get
            {
                if (_visrActionId >= 0)
                    return true;
                if (!ReInput.isReady || _registrationLookupResolved)
                    return false;

                _registrationLookupResolved = true;
                InputAction action = ReInput.mapping.GetAction(ActionName);
                if (action == null)
                    return false;
                _visrActionId = action.id;
                return true;
            }
        }

        internal static void InjectIntoUserData(InputManager_Base manager)
        {
            if (manager == null || UserDataField == null)
                return;

            if (!(UserDataField.GetValue(manager) is UserData userData))
                return;

            InputAction existing = userData.GetAction(ActionName);
            InputAction nightVis = userData.GetAction(NightVisActionName);
            _nightVisActionId = nightVis != null ? nightVis.id : -1;

            if (existing != null)
            {
                _visrActionId = existing.id;
                return;
            }

            int categoryId = nightVis != null ? nightVis.categoryId : 0;
            int behaviorId = nightVis != null ? nightVis.behaviorId : 0;

            bool overrodeCounter = false;
            int prevCounter = 0;
            if (ActionIdCounterField != null && !userData.ContainsAction(PreferredActionId))
            {
                prevCounter = (int)ActionIdCounterField.GetValue(userData);
                ActionIdCounterField.SetValue(userData, PreferredActionId - 1);
                overrodeCounter = true;
            }

            userData.AddAction(categoryId);

            if (overrodeCounter)
                ActionIdCounterField.SetValue(userData, Math.Max(prevCounter, PreferredActionId + 1));

            List<InputAction> actions = userData.GetActions_Copy();
            if (actions == null || actions.Count == 0)
                return;

            InputAction visr = actions[actions.Count - 1];
            if (visr == null)
                return;

            ActionNameField?.SetValue(visr, ActionName);
            ActionDescNameField?.SetValue(visr, DescriptiveName);
            ActionTypeField?.SetValue(visr, InputActionType.Button);
            ActionAssignableField?.SetValue(visr, true);
            ActionBehaviorField?.SetValue(visr, behaviorId);
            ActionCategoryField?.SetValue(visr, categoryId);

            _visrActionId = visr.id;
            AddDefaultKeyboardBinding(userData, categoryId, _visrActionId, _nightVisActionId);

            Log.Always(string.Format(
                "VISR Rewired action registered: id={0}, category={1}, name='{2}'.",
                _visrActionId, categoryId, DescriptiveName));
        }

        private static void AddDefaultKeyboardBinding(UserData userData, int categoryId, int visrId, int nightVisId)
        {
            if (UserDataKeyboardMapsField == null ||
                !(UserDataKeyboardMapsField.GetValue(userData) is List<ControllerMap_Editor> kbMaps) ||
                kbMaps.Count == 0)
            {
                return;
            }

            ControllerMap_Editor targetMap = null;
            for (int i = 0; i < kbMaps.Count; i++)
            {
                ControllerMap_Editor map = kbMaps[i];
                if (map == null || map.actionElementMaps == null)
                    continue;

                for (int j = 0; j < map.actionElementMaps.Count; j++)
                {
                    if (map.actionElementMaps[j] != null && map.actionElementMaps[j].actionId == nightVisId)
                    {
                        targetMap = map;
                        break;
                    }
                }

                if (targetMap != null)
                    break;
            }

            if (targetMap == null)
                targetMap = kbMaps[0];

            if (targetMap == null)
                return;

            targetMap.AddActionElementMap();
            if (targetMap.actionElementMaps == null || targetMap.actionElementMaps.Count == 0)
                return;

            ActionElementMap aem = targetMap.actionElementMaps[targetMap.actionElementMaps.Count - 1];
            if (aem == null)
                return;

            AemActionCategoryIdField?.SetValue(aem, categoryId);
            AemActionIdField?.SetValue(aem, visrId);
            AemElementTypeField?.SetValue(aem, ControllerElementType.Button);
            AemAxisRangeField?.SetValue(aem, AxisRange.Positive);
            AemKeyboardKeyCodeField?.SetValue(aem, KeyboardKeyCode.K);
        }

        internal static void InjectIntoControlMapper(ControlMapper mapper)
        {
            if (mapper == null || ControlMapperMappingSetsField == null || MappingSetActionListModeField == null ||
                MappingSetActionIdsField == null)
            {
                return;
            }

            if (_visrActionId < 0 && ReInput.isReady)
            {
                InputAction action = ReInput.mapping.GetAction(ActionName);
                if (action != null)
                    _visrActionId = action.id;
                InputAction nv = ReInput.mapping.GetAction(NightVisActionName);
                if (nv != null)
                    _nightVisActionId = nv.id;
            }

            if (_visrActionId < 0)
                return;

            if (!(ControlMapperMappingSetsField.GetValue(mapper) is Array sets) || sets.Length == 0)
                return;

            for (int i = 0; i < sets.Length; i++)
            {
                object set = sets.GetValue(i);
                if (set == null)
                    continue;

                // ActionListMode: 0 = ActionCategory, 1 = Action.
                int mode = Convert.ToInt32(MappingSetActionListModeField.GetValue(set));
                if (mode != 1)
                    continue;

                int[] ids = MappingSetActionIdsField.GetValue(set) as int[];
                if (ids == null || Array.IndexOf(ids, _visrActionId) >= 0)
                    continue;

                int nightIdx = _nightVisActionId >= 0 ? Array.IndexOf(ids, _nightVisActionId) : -1;
                if (nightIdx < 0 && sets.Length > 1)
                    continue;

                var updated = new int[ids.Length + 1];
                int insertAt = nightIdx >= 0 ? nightIdx + 1 : ids.Length;
                if (insertAt > 0)
                    Array.Copy(ids, 0, updated, 0, insertAt);
                updated[insertAt] = _visrActionId;
                if (insertAt < ids.Length)
                    Array.Copy(ids, insertAt, updated, insertAt + 1, ids.Length - insertAt);

                MappingSetActionIdsField.SetValue(set, updated);
                MappingSetActionIdsReadOnlyField?.SetValue(set, null);
            }

            EnsureSavedDefaultBinding();
        }

        internal static void EnsureSavedDefaultBinding()
        {
            if (_savedDefaultChecked || !ReInput.isReady)
                return;

            Player player = null;
            try
            {
                player = GameManager.playerInput ?? ReInput.players.GetPlayer(0);
            }
            catch
            {
                return;
            }

            if (player == null)
                return;

            _savedDefaultChecked = true;

            if (_visrActionId < 0)
            {
                InputAction action = ReInput.mapping.GetAction(ActionName);
                if (action != null)
                    _visrActionId = action.id;
            }

            if (_visrActionId < 0)
                return;

            bool seededBefore = PlayerPrefs.GetInt(SeededPrefKey, 0) != 0;

            ActionElementMap existingMap = player.controllers.maps.GetFirstElementMapWithAction(
                ControllerType.Keyboard, ActionName, skipDisabledMaps: false);
            if (existingMap != null)
            {
                // The action already has a keyboard binding: migrate the old automatic 'V'
                // default once, then leave the player's controls alone for good.
                if (!seededBefore &&
                    existingMap.keyCode == KeyCode.V &&
                    existingMap.modifierKeyFlags == ModifierKeyFlags.None &&
                    existingMap.controllerMap != null &&
                    existingMap.controllerMap.ReplaceElementMap(
                        existingMap.id, _visrActionId, Pole.Positive, KeyCode.K, ModifierKeyFlags.None, out _))
                {
                    ReInput.userDataStore?.SavePlayerData(player.id);
                    Log.Always("VISR migrated default 'V' keybind to 'K' in Nuclear Option Controls.");
                }

                MarkSeeded();
                return;
            }

            // No binding at all. If an earlier run already seeded one, the player removed
            // it on purpose: respect that instead of binding behind their back.
            if (seededBefore)
                return;

            ControllerMap targetMap =
                player.controllers.maps.GetFirstElementMapWithAction(ControllerType.Keyboard, NightVisActionName, skipDisabledMaps: false)?.controllerMap;

            if (targetMap == null)
            {
                foreach (ControllerMap map in player.controllers.maps.GetAllMaps(ControllerType.Keyboard))
                {
                    targetMap = map;
                    break;
                }
            }

            if (targetMap != null &&
                targetMap.CreateElementMap(_visrActionId, Pole.Positive, KeyCode.K, ModifierKeyFlags.None, out _))
            {
                MarkSeeded();
                ReInput.userDataStore?.SavePlayerData(player.id);
                Log.Always("VISR seeded default 'K' keybind into Nuclear Option Controls.");
                return;
            }

            // Seeding failed (for example no keyboard map existed yet). KeyCode.K stays
            // usable for this session, and seeding is retried on the next launch because
            // the "already seeded" marker is only written after success.
            _usingKeyCodeFallback = true;
            PlayerPrefs.DeleteKey(SeededPrefKey);
            Log.Warn("VISR could not seed a Rewired keybind; using KeyCode.K for this session.");
        }

        private static void MarkSeeded()
        {
            PlayerPrefs.SetInt(SeededPrefKey, 1);
            PlayerPrefs.Save();
        }

        internal static bool IsToggleDown()
        {
            if (!ReInput.isReady)
                return false;

            EnsureSavedDefaultBinding();

            if (IsRegistered)
            {
                try
                {
                    Player player = GameManager.playerInput ?? ReInput.players.GetPlayer(0);
                    if (player != null)
                    {
                        if (_visrActionId >= 0)
                        {
                            if (player.GetButtonDown(_visrActionId))
                                return true;
                        }
                        else if (player.GetButtonDown(ActionName))
                        {
                            return true;
                        }
                    }

                    // The action is registered but this session has no binding for it, so
                    // the Rewired path can never fire. Honour the default K until the next
                    // successful seeding instead of leaving the toggle dead.
                    return _usingKeyCodeFallback && Input.GetKeyDown(KeyCode.K);
                }
                catch
                {
                    return false;
                }
            }

            if (!_warnedFallback)
            {
                _warnedFallback = true;
                Log.Warn("VISR Rewired action was not injected before InputManager initialization; falling back to KeyCode.K.");
            }

            return Input.GetKeyDown(KeyCode.K);
        }
    }

    [HarmonyPatch(typeof(InputManager_Base), "Awake")]
    internal static class VisrRewiredInitPatch
    {
        private static void Prefix(InputManager_Base __instance)
        {
            try
            {
                VisrKeybind.InjectIntoUserData(__instance);
            }
            catch (Exception e)
            {
                Log.Warn("VISR Rewired action injection failed: " + e.Message);
            }
        }
    }

    [HarmonyPatch(typeof(ControlMapper), "Initialize")]
    internal static class VisrControlMapperInitPatch
    {
        private static void Prefix(ControlMapper __instance)
        {
            try
            {
                VisrKeybind.InjectIntoControlMapper(__instance);
            }
            catch (Exception e)
            {
                Log.Warn("VISR ControlMapper init injection failed: " + e.Message);
            }
        }
    }

    [HarmonyPatch(typeof(ControlMapper), "Open", typeof(bool))]
    internal static class VisrControlMapperOpenPatch
    {
        private static void Prefix(ControlMapper __instance)
        {
            try
            {
                VisrKeybind.InjectIntoControlMapper(__instance);
            }
            catch (Exception e)
            {
                Log.Warn("VISR ControlMapper open injection failed: " + e.Message);
            }
        }
    }
}
