using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx;
using BepInEx.Configuration;
using HarmonyLib;
using UnityEngine;
using NOVISR.Core;

namespace NOVISR.UI
{
    /// <summary>
    /// Makes NOVISR's hierarchical sections (including the nested Full Color
    /// sub-sections) individually collapsible inside BepInEx ConfigurationManager (F1).
    /// Other plugins and search-filtered views are left untouched.
    /// </summary>
    internal static class ConfigMenuPatch
    {
        private const string FullColorPrefix = "4. Full Color - ";
        private const string FullColorGroupKey = "4. Full Color";
        private const string DebugGroupPrefix = "99. Debug";
        private const string DebugUnlockKey = "UnlockCode";

        private static readonly string[] FullColorOrder =
        {
            "4. Full Color - Environment",
            "4. Full Color - Units",
        };

        private static readonly Dictionary<string, bool> Expanded = new Dictionary<string, bool>(StringComparer.Ordinal)
        {
            { "1. General", true },
        };

        private static bool _installed;
        private static bool _disabled;

        private static FieldInfo _cmShowDebug;
        private static FieldInfo _cmTipsClicked;
        private static PropertyInfo _cmSearchString;
        private static MethodInfo _cmDrawSingleSetting;

        private static FieldInfo _psdInfo;
        private static FieldInfo _psdCategories;
        private static FieldInfo _psdWebsite;
        private static PropertyInfo _psdCollapsed;

        private static FieldInfo _groupName;
        private static FieldInfo _groupSettings;

        private static PropertyInfo _settingProperty;
        private static bool _settingPropertyResolved;

        private static MethodInfo _drawPluginHeader;
        private static MethodInfo _openWebsite;

        private static GUIStyle _sectionStyle;
        private static GUIStyle _subSectionStyle;
        private static Texture2D _sectionBg;
        private static Texture2D _sectionHoverBg;
        private static Texture2D _subSectionBg;
        private static Texture2D _subSectionHoverBg;

        internal static void TryInstall(Harmony harmony)
        {
            if (_installed || _disabled || harmony == null)
                return;

            try
            {
                Type cmType = AccessTools.TypeByName("ConfigurationManager.ConfigurationManager");
                if (cmType == null)
                    return;

                Type psdType = AccessTools.Inner(cmType, "PluginSettingsData");
                Type groupType = psdType != null
                    ? (AccessTools.Inner(psdType, "PluginSettingsGroupData") ?? AccessTools.Inner(cmType, "PluginSettingsGroupData"))
                    : null;
                Type drawerType = AccessTools.TypeByName("ConfigurationManager.SettingFieldDrawer");

                if (psdType == null || groupType == null || drawerType == null)
                {
                    _disabled = true;
                    return;
                }

                const BindingFlags inst = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
                const BindingFlags stat = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;

                MethodInfo drawSinglePlugin = cmType.GetMethod("DrawSinglePlugin", inst);
                _cmDrawSingleSetting = cmType.GetMethod("DrawSingleSetting", inst);
                _cmShowDebug = cmType.GetField("_showDebug", inst);
                _cmTipsClicked = cmType.GetField("_tipsPluginHeaderWasClicked", inst);
                _cmSearchString = cmType.GetProperty("SearchString", inst);

                _psdInfo = psdType.GetField("Info", inst);
                _psdCategories = psdType.GetField("Categories", inst);
                _psdWebsite = psdType.GetField("Website", inst);
                _psdCollapsed = psdType.GetProperty("Collapsed", inst);

                _groupName = groupType.GetField("Name", inst);
                _groupSettings = groupType.GetField("Settings", inst);

                _drawPluginHeader = drawerType.GetMethod("DrawPluginHeader", stat);

                Type utilsType = AccessTools.TypeByName("ConfigurationManager.Utilities.Utils");
                _openWebsite = utilsType != null ? utilsType.GetMethod("OpenWebsite", stat) : null;

                if (drawSinglePlugin == null || _cmDrawSingleSetting == null ||
                    _cmShowDebug == null || _cmTipsClicked == null || _cmSearchString == null ||
                    _psdInfo == null || _psdCategories == null || _psdWebsite == null || _psdCollapsed == null ||
                    _groupName == null || _groupSettings == null || _drawPluginHeader == null)
                {
                    _disabled = true;
                    return;
                }

                harmony.Patch(
                    drawSinglePlugin,
                    prefix: new HarmonyMethod(typeof(ConfigMenuPatch), nameof(DrawSinglePluginPrefix)));

                _installed = true;
                Log.Always("VISR collapsible config menu patch installed.");
            }
            catch (Exception e)
            {
                _disabled = true;
                Log.Warn("VISR collapsible config menu patch skipped: " + e.Message);
            }
        }

        internal static void Cleanup()
        {
            if (_sectionBg != null)
            {
                UnityEngine.Object.Destroy(_sectionBg);
                _sectionBg = null;
            }

            if (_sectionHoverBg != null)
            {
                UnityEngine.Object.Destroy(_sectionHoverBg);
                _sectionHoverBg = null;
            }

            if (_subSectionBg != null)
            {
                UnityEngine.Object.Destroy(_subSectionBg);
                _subSectionBg = null;
            }

            if (_subSectionHoverBg != null)
            {
                UnityEngine.Object.Destroy(_subSectionHoverBg);
                _subSectionHoverBg = null;
            }

            _sectionStyle = null;
            _subSectionStyle = null;
        }

        private static bool DrawSinglePluginPrefix(object __instance, object plugin)
        {
            if (_disabled || __instance == null || plugin == null)
                return true;

            try
            {
                if (!(_psdInfo.GetValue(plugin) is BepInPlugin info) || info.GUID != VisrInfo.Guid)
                    return true;

                string search = _cmSearchString.GetValue(__instance, null) as string;
                if (!string.IsNullOrEmpty(search))
                    return true;

                DrawPluginCollapsible(__instance, plugin, info);
                return false;
            }
            catch (Exception e)
            {
                _disabled = true;
                Log.Warn("VISR collapsible config menu disabled after error: " + e.Message);
                return true;
            }
        }

        private static void DrawPluginCollapsible(object cm, object plugin, BepInPlugin info)
        {
            EnsureStyles();

            GUILayout.BeginVertical(GUI.skin.box);
            try
            {
                bool showDebug = (bool)_cmShowDebug.GetValue(cm);
                string title = string.Format("{0} {1}", info.Name.TrimStart('!'), info.Version);
                GUIContent header = showDebug
                    ? new GUIContent(title, null, "GUID: " + info.GUID)
                    : new GUIContent(title);

                string website = _psdWebsite.GetValue(plugin) as string;
                bool hasWebsite = website != null;
                bool isCollapsed = (bool)_psdCollapsed.GetValue(plugin, null);

                if (hasWebsite)
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.Space(29f);
                }

                bool clicked = (bool)_drawPluginHeader.Invoke(null, new object[] { header, isCollapsed });
                if (clicked)
                {
                    _cmTipsClicked.SetValue(cm, true);
                    _psdCollapsed.SetValue(plugin, !isCollapsed, null);
                    isCollapsed = !isCollapsed;
                }

                if (hasWebsite)
                {
                    Color prev = GUI.color;
                    GUI.color = Color.gray;
                    if (GUILayout.Button(new GUIContent("URL", null, website), GUI.skin.label, GUILayout.ExpandWidth(false)))
                    {
                        if (_openWebsite != null)
                            _openWebsite.Invoke(null, new object[] { website });
                        else
                            Application.OpenURL(website);
                    }
                    GUI.color = prev;
                    GUILayout.EndHorizontal();
                }

                if (isCollapsed)
                    return;

                if (MultiplayerGuard.ForcedLimited)
                {
                    GUILayout.Label(
                        "Multiplayer guest: VISR is locked to Limited mode and all debug tools are disabled in this session.",
                        GUI.skin.label);
                }

                if (!(_psdCategories.GetValue(plugin) is IList categories))
                    return;

                List<object> fullColorGroups = null;
                bool drewFullColor = false;

                for (int i = 0; i < categories.Count; i++)
                {
                    object group = categories[i];
                    if (group == null)
                        continue;

                    string name = _groupName.GetValue(group) as string ?? string.Empty;
                    if (name.StartsWith(FullColorPrefix, StringComparison.Ordinal))
                    {
                        if (fullColorGroups == null)
                            fullColorGroups = CollectFullColorGroups(categories);

                        if (!drewFullColor)
                        {
                            drewFullColor = true;
                            DrawFullColorSection(cm, fullColorGroups);
                        }
                        continue;
                    }

                    DrawCollapsibleGroup(cm, group, name, name, _sectionStyle);
                }
            }
            finally
            {
                GUILayout.EndVertical();
            }
        }

        private static List<object> CollectFullColorGroups(IList categories)
        {
            List<object> ordered = new List<object>(4);
            for (int k = 0; k < FullColorOrder.Length; k++)
            {
                string target = FullColorOrder[k];
                for (int i = 0; i < categories.Count; i++)
                {
                    object g = categories[i];
                    if (g != null && string.Equals(_groupName.GetValue(g) as string, target, StringComparison.Ordinal))
                    {
                        ordered.Add(g);
                        break;
                    }
                }
            }

            for (int i = 0; i < categories.Count; i++)
            {
                object g = categories[i];
                if (g == null)
                    continue;
                string name = _groupName.GetValue(g) as string ?? string.Empty;
                if (name.StartsWith(FullColorPrefix, StringComparison.Ordinal) && !ordered.Contains(g))
                    ordered.Add(g);
            }

            return ordered;
        }

        private static void DrawFullColorSection(object cm, List<object> groups)
        {
            if (groups == null || groups.Count == 0)
                return;

            int totalSettings = 0;
            for (int i = 0; i < groups.Count; i++)
            {
                if (_groupSettings.GetValue(groups[i]) is IList list)
                    totalSettings += list.Count;
            }

            bool expanded = IsExpanded(FullColorGroupKey);
            string label = (expanded ? "\u25BC " : "\u25B6 ") + FullColorGroupKey + " (" + totalSettings + ")";
            if (GUILayout.Button(label, _sectionStyle, GUILayout.ExpandWidth(true)))
            {
                expanded = !expanded;
                Expanded[FullColorGroupKey] = expanded;
            }

            if (!expanded)
                return;

            for (int i = 0; i < groups.Count; i++)
            {
                object g = groups[i];
                string fullName = _groupName.GetValue(g) as string ?? string.Empty;
                string shortName = fullName.StartsWith(FullColorPrefix, StringComparison.Ordinal)
                    ? fullName.Substring(FullColorPrefix.Length)
                    : fullName;

                DrawCollapsibleGroup(cm, g, fullName, shortName, _subSectionStyle);
            }

            GUILayout.Space(2f);
        }

        private static void DrawCollapsibleGroup(
            object cm,
            object group,
            string key,
            string displayName,
            GUIStyle buttonStyle)
        {
            if (!(_groupSettings.GetValue(group) is IList settings) || settings.Count == 0)
                return;

            List<object> visible = FilterGroupSettings(key, settings);
            if (visible.Count == 0)
                return;

            if (string.IsNullOrEmpty(key))
            {
                DrawSettingsList(cm, visible);
                return;
            }

            bool expanded = IsExpanded(key);
            string label = (expanded ? "\u25BC " : "\u25B6 ") + displayName + " (" + visible.Count + ")";
            if (GUILayout.Button(label, buttonStyle, GUILayout.ExpandWidth(true)))
            {
                expanded = !expanded;
                Expanded[key] = expanded;
            }

            if (!expanded)
                return;

            DrawSettingsList(cm, visible);
            GUILayout.Space(3f);
        }

        /// <summary>
        /// Hides every diagnostic entry behind the unlock code: while the gate is locked
        /// the "99. Debug" section only shows the code field itself.
        /// </summary>
        private static List<object> FilterGroupSettings(string groupKey, IList settings)
        {
            bool hideDebug = groupKey != null &&
                             groupKey.StartsWith(DebugGroupPrefix, StringComparison.Ordinal) &&
                             !DebugGate.Unlocked;

            if (!hideDebug)
            {
                List<object> all = new List<object>(settings.Count);
                for (int i = 0; i < settings.Count; i++)
                {
                    if (settings[i] != null)
                        all.Add(settings[i]);
                }
                return all;
            }

            List<object> visible = new List<object>(1);
            for (int i = 0; i < settings.Count; i++)
            {
                object entry = settings[i];
                if (entry == null)
                    continue;

                ConfigEntryBase configEntry = GetConfigEntry(entry);
                if (configEntry == null ||
                    !string.Equals(configEntry.Definition.Key, DebugUnlockKey, StringComparison.Ordinal))
                {
                    continue;
                }

                visible.Add(entry);
            }

            // If the entry wrapper cannot be inspected at all (ConfigurationManager layout
            // changed), fall back to showing everything instead of hiding the section.
            if (visible.Count == 0)
            {
                for (int i = 0; i < settings.Count; i++)
                {
                    if (settings[i] != null)
                        visible.Add(settings[i]);
                }
            }

            return visible;
        }

        private static ConfigEntryBase GetConfigEntry(object settingEntry)
        {
            if (settingEntry == null)
                return null;

            try
            {
                if (_settingProperty == null && !_settingPropertyResolved)
                {
                    _settingPropertyResolved = true;
                    Type type = settingEntry.GetType();
                    while (type != null && _settingProperty == null)
                    {
                        _settingProperty = type.GetProperty(
                            "Setting",
                            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                        type = type.BaseType;
                    }
                }

                return _settingProperty?.GetValue(settingEntry) as ConfigEntryBase;
            }
            catch
            {
                _settingPropertyResolved = true;
                _settingProperty = null;
                return null;
            }
        }

        private static void DrawSettingsList(object cm, IList settings)
        {
            VisrConfig config = Plugin.Settings;
            object[] args = new object[1];
            for (int i = 0; i < settings.Count; i++)
            {
                args[0] = settings[i];

                // Requirement: a guest cannot change the mode while the guard pins it.
                bool locked = config != null &&
                              MultiplayerGuard.ForcedLimited &&
                              ReferenceEquals(GetConfigEntry(settings[i]), config.Mode);

                if (locked)
                    GUI.enabled = false;

                try
                {
                    _cmDrawSingleSetting.Invoke(cm, args);
                }
                finally
                {
                    if (locked)
                        GUI.enabled = true;
                }

                GUILayout.Space(2f);
            }
        }

        private static bool IsExpanded(string key)
        {
            return Expanded.TryGetValue(key, out bool open) && open;
        }

        private static void EnsureStyles()
        {
            if (_sectionBg == null)
                _sectionBg = MakeSolidTex(new Color(0.15f, 0.20f, 0.26f, 0.78f));

            if (_sectionHoverBg == null)
                _sectionHoverBg = MakeSolidTex(new Color(0.22f, 0.30f, 0.38f, 0.88f));

            if (_subSectionBg == null)
                _subSectionBg = MakeSolidTex(new Color(0.11f, 0.16f, 0.21f, 0.70f));

            if (_subSectionHoverBg == null)
                _subSectionHoverBg = MakeSolidTex(new Color(0.17f, 0.24f, 0.32f, 0.82f));

            if (_sectionStyle == null)
            {
                _sectionStyle = new GUIStyle(GUI.skin.button)
                {
                    alignment = TextAnchor.MiddleLeft,
                    fontStyle = FontStyle.Bold,
                    fontSize = 13,
                    fixedHeight = 24f,
                    padding = new RectOffset(8, 8, 2, 2),
                    margin = new RectOffset(2, 2, 4, 2),
                };
                _sectionStyle.normal.background = _sectionBg;
                _sectionStyle.hover.background = _sectionHoverBg;
                _sectionStyle.active.background = _sectionHoverBg;
                _sectionStyle.normal.textColor = new Color(0.86f, 0.94f, 1.00f, 1f);
                _sectionStyle.hover.textColor = Color.white;
                _sectionStyle.active.textColor = Color.white;
            }

            if (_subSectionStyle == null)
            {
                _subSectionStyle = new GUIStyle(_sectionStyle)
                {
                    fontSize = 12,
                    fixedHeight = 22f,
                    padding = new RectOffset(10, 8, 2, 2),
                    margin = new RectOffset(16, 2, 2, 2),
                };
                _subSectionStyle.normal.background = _subSectionBg;
                _subSectionStyle.hover.background = _subSectionHoverBg;
                _subSectionStyle.active.background = _subSectionHoverBg;
                _subSectionStyle.normal.textColor = new Color(0.75f, 0.90f, 0.96f, 1f);
            }
        }

        private static Texture2D MakeSolidTex(Color color)
        {
            Texture2D tex = new Texture2D(1, 1, TextureFormat.RGBA32, false)
            {
                hideFlags = HideFlags.DontSave,
            };
            tex.SetPixel(0, 0, color);
            tex.Apply(false, true);
            return tex;
        }
    }
}
