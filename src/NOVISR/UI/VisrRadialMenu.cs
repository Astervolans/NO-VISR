using System;
using System.IO;
using System.Reflection;
using HarmonyLib;
using UnityEngine;
using NOVISR.Core;
using NOVISR.Rendering;

namespace NOVISR.UI
{
    /// <summary>
    /// Injects a VISR entry into the game's main radial menu by cloning the
    /// Nightvision ScriptableObject, using the bundled visr-icon.png sprite
    /// (with optional runtime override from visr-icon.png in the plugin folder).
    /// </summary>
    internal static class VisrRadialMenu
    {
        internal const string ActionName = "NOVISR_VISR";
        private const string VisrIconFileName = "visr-icon.png";
        private const string EmbeddedIconResource = "NOVISR.visr-icon.png";

        private static readonly FieldInfo ActionsMainField =
            AccessTools.Field(typeof(RadialMenuMain), "actionsMain");
        private static readonly FieldInfo IconSpriteField =
            AccessTools.Field(typeof(RadialMenuAction), "iconSprite");

        private static RadialMenuAction _visr;
        private static Sprite _templateSprite;
        private static Sprite _customSprite;
        private static Texture2D _customTexture;
        private static DateTime _customIconTimestamp;
        private static bool _usingEmbeddedIcon;

        internal static bool IsVisr(RadialMenuAction action)
        {
            if (action == null)
                return false;

            return ReferenceEquals(action, _visr) || action.name == ActionName;
        }

        internal static void PreloadFromMenu(RadialMenuMain menu)
        {
            if (menu == null || ActionsMainField == null)
                return;

            if (!(ActionsMainField.GetValue(menu) is RadialMenuAction[] actions) || actions.Length == 0)
                return;

            RadialMenuAction template = FindNightvisAction(actions);
            if (template != null && IconSpriteField != null)
            {
                Sprite srcSprite = IconSpriteField.GetValue(template) as Sprite;
                if (srcSprite != null)
                    _templateSprite = srcSprite;
            }
        }

        internal static void Inject(RadialMenuMain menu)
        {
            if (menu == null || ActionsMainField == null)
                return;

            if (!(ActionsMainField.GetValue(menu) is RadialMenuAction[] actions) || actions.Length == 0)
                return;

            RadialMenuAction template = FindNightvisAction(actions);
            if (template != null && IconSpriteField != null)
            {
                Sprite srcSprite = IconSpriteField.GetValue(template) as Sprite;
                if (srcSprite != null)
                    _templateSprite = srcSprite;
            }

            if (_visr == null)
            {
                if (template == null)
                    return;

                _visr = UnityEngine.Object.Instantiate(template);
                _visr.name = ActionName;
                _visr.DisplayName = "VISR";
                _visr.hideFlags = HideFlags.DontSave;
            }

            RefreshCustomIcon();

            for (int i = 0; i < actions.Length; i++)
            {
                if (IsVisr(actions[i]))
                    return;
            }

            var expanded = new RadialMenuAction[actions.Length + 1];
            Array.Copy(actions, expanded, actions.Length);
            expanded[actions.Length] = _visr;
            ActionsMainField.SetValue(menu, expanded);

            Log.Always("VISR radial-menu entry injected.");
        }

        private static RadialMenuAction FindNightvisAction(RadialMenuAction[] actions)
        {
            for (int i = 0; i < actions.Length; i++)
            {
                if (actions[i] != null &&
                    actions[i].GetActionType() == RadialMenuAction.ActionType.Nightvis)
                {
                    return actions[i];
                }
            }

            return null;
        }

        private static void RefreshCustomIcon()
        {
            if (_visr == null || IconSpriteField == null)
                return;

            try
            {
                string dir = ShaderBundle.PluginDirectory();
                string customPath = !string.IsNullOrEmpty(dir)
                    ? Path.Combine(dir, VisrIconFileName)
                    : string.Empty;

                if (!string.IsNullOrEmpty(customPath) && File.Exists(customPath))
                {
                    DateTime writeTime = File.GetLastWriteTimeUtc(customPath);
                    if (_customSprite != null && !_usingEmbeddedIcon && writeTime == _customIconTimestamp)
                        return;

                    byte[] fileBytes = File.ReadAllBytes(customPath);
                    if (LoadIconFromBytes(fileBytes, writeTime, isEmbedded: false, customPath))
                        return;
                }

                if (_customSprite != null && _usingEmbeddedIcon)
                    return;

                byte[] embeddedBytes = ReadEmbeddedIconBytes();
                if (embeddedBytes != null &&
                    LoadIconFromBytes(embeddedBytes, default, isEmbedded: true, "embedded " + EmbeddedIconResource))
                {
                    return;
                }

                if (_customSprite != null && _templateSprite != null)
                {
                    IconSpriteField.SetValue(_visr, _templateSprite);
                    ReleaseCustomIcon();
                }
            }
            catch (Exception e)
            {
                Log.Warn("VISR custom icon load failed: " + e.Message);
            }
        }

        private static byte[] ReadEmbeddedIconBytes()
        {
            using (Stream stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(EmbeddedIconResource))
            {
                if (stream == null)
                    return null;

                byte[] buffer = new byte[stream.Length];
                int read = 0;
                while (read < buffer.Length)
                {
                    int n = stream.Read(buffer, read, buffer.Length - read);
                    if (n <= 0)
                        break;
                    read += n;
                }

                return read == buffer.Length ? buffer : null;
            }
        }

        private static bool LoadIconFromBytes(byte[] bytes, DateTime timestamp, bool isEmbedded, string sourceDesc)
        {
            if (bytes == null || bytes.Length == 0)
                return false;

            Texture2D tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, linear: false)
            {
                name = "NOVISR Custom Icon",
                hideFlags = HideFlags.DontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };

            if (!tex.LoadImage(bytes, markNonReadable: false))
            {
                UnityEngine.Object.Destroy(tex);
                Log.Warn("VISR failed to decode icon '" + sourceDesc + "'.");
                return false;
            }

            float ppu = _templateSprite != null ? _templateSprite.pixelsPerUnit : 100f;
            Sprite sprite = Sprite.Create(
                tex,
                new Rect(0f, 0f, tex.width, tex.height),
                new Vector2(0.5f, 0.5f),
                ppu);
            sprite.name = "NOVISR Custom Icon Sprite";
            sprite.hideFlags = HideFlags.DontSave;

            ReleaseCustomIcon();
            _customTexture = tex;
            _customSprite = sprite;
            _customIconTimestamp = timestamp;
            _usingEmbeddedIcon = isEmbedded;

            IconSpriteField.SetValue(_visr, _customSprite);
            Log.Always(string.Format(
                "VISR loaded radial icon ({0}x{1}) from {2}.",
                tex.width, tex.height, sourceDesc));
            return true;
        }

        private static void ReleaseCustomIcon()
        {
            if (_customSprite != null)
            {
                UnityEngine.Object.Destroy(_customSprite);
                _customSprite = null;
            }

            if (_customTexture != null)
            {
                UnityEngine.Object.Destroy(_customTexture);
                _customTexture = null;
            }

            _customIconTimestamp = default;
            _usingEmbeddedIcon = false;
        }

        internal static void Cleanup()
        {
            ReleaseCustomIcon();
            _templateSprite = null;

            if (_visr != null)
            {
                UnityEngine.Object.Destroy(_visr);
                _visr = null;
            }
        }
    }

    [HarmonyPatch(typeof(RadialMenuMain), "OnEnable")]
    internal static class VisrRadialEnablePatch
    {
        private static void Prefix(RadialMenuMain __instance)
        {
            try
            {
                VisrRadialMenu.PreloadFromMenu(__instance);
            }
            catch (Exception e)
            {
                Log.Warn("VISR radial-menu icon preload failed: " + e.Message);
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
