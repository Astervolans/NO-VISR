using System;
using System.Collections.Generic;
using BepInEx.Configuration;
using UnityEngine;

namespace NOVISR.UI
{
    /// <summary>
    /// Custom HSL color picker drawer for BepInEx ConfigurationManager (F1).
    /// Stores standard UnityEngine.Color values in the underlying ConfigEntry
    /// while presenting Hue (0-360), Saturation (0-100%), Lightness (0-100%)
    /// sliders, visual gradient bars, and an editable hex field.
    /// </summary>
    internal static class HslColorDrawer
    {
        private sealed class EntryState
        {
            internal float H;
            internal float S;
            internal float L;
            internal float A = 1f;
            internal Color LastRgb;
            internal bool Initialized;
            internal Texture2D SwatchTex;
            internal Texture2D SatTex;
            internal Texture2D LitTex;
            internal Color[] SatPixels;
            internal Color[] LitPixels;
            internal float LastSatH = -1f;
            internal float LastSatL = -1f;
            internal float LastLitH = -1f;
            internal float LastLitS = -1f;
            internal string HexText;
            internal Color LastHexRgb;
        }

        private const int GradientSamples = 32;

        private static readonly Dictionary<ConfigEntryBase, EntryState> States =
            new Dictionary<ConfigEntryBase, EntryState>();
        private static Texture2D _hueBarTex;
        private static GUIStyle _readoutStyle;

        internal static void Draw(ConfigEntryBase entry)
        {
            if (entry == null)
                return;

            Color current = entry.BoxedValue is Color col ? col : Color.white;
            EntryState state = GetOrUpdateState(entry, current);
            EnsureHueBar();
            EnsureStyles();

            GUILayout.BeginVertical();

            // Top row: swatch + editable #RRGGBB hex field + compact HSL text readout.
            GUILayout.BeginHorizontal();
            if (state.SwatchTex != null)
                GUILayout.Label(state.SwatchTex, GUILayout.Width(48f), GUILayout.Height(18f));

            if (!state.Initialized || !ColorsClose(current, state.LastHexRgb))
            {
                state.HexText = "#" + ColorUtility.ToHtmlStringRGB(current);
                state.LastHexRgb = current;
            }

            GUI.changed = false;
            string editedHex = GUILayout.TextField(state.HexText ?? string.Empty, GUILayout.Width(74f));
            if (GUI.changed && editedHex != state.HexText)
            {
                state.HexText = editedHex;
                if (ColorUtility.TryParseHtmlString(editedHex, out Color parsed))
                {
                    parsed.a = state.A;
                    RgbToHsl(parsed, ref state.H, ref state.S, ref state.L);
                    ApplyColor(entry, state, parsed);
                    current = parsed;
                }
            }

            GUILayout.Label(
                string.Format("H:{0:F0}° S:{1:F0}% L:{2:F0}%", state.H, state.S * 100f, state.L * 100f),
                _readoutStyle,
                GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal();

            // Hue (0..360)
            float newH = DrawSliderRow("H", state.H, 0f, 360f, string.Format("{0:F0}°", state.H), _hueBarTex);
            // Saturation (0..100%)
            UpdateSatBar(state);
            float newS = DrawSliderRow("S", state.S * 100f, 0f, 100f, string.Format("{0:F0}%", state.S * 100f), state.SatTex) * 0.01f;
            // Lightness (0..100%)
            UpdateLitBar(state);
            float newL = DrawSliderRow("L", state.L * 100f, 0f, 100f, string.Format("{0:F0}%", state.L * 100f), state.LitTex) * 0.01f;

            if (Mathf.Abs(newH - state.H) > 0.01f ||
                Mathf.Abs(newS - state.S) > 0.0005f ||
                Mathf.Abs(newL - state.L) > 0.0005f)
            {
                state.H = Mathf.Repeat(newH, 360f);
                if (newH >= 359.99f)
                    state.H = 360f;
                state.S = Mathf.Clamp01(newS);
                state.L = Mathf.Clamp01(newL);

                Color updated = HslToRgb(state.H, state.S, state.L, state.A);
                ApplyColor(entry, state, updated);
            }

            GUILayout.EndVertical();
        }

        internal static void Cleanup()
        {
            foreach (EntryState state in States.Values)
            {
                DestroySafe(state.SwatchTex);
                DestroySafe(state.SatTex);
                DestroySafe(state.LitTex);
            }

            States.Clear();
            DestroySafe(_hueBarTex);
            _hueBarTex = null;
            _readoutStyle = null;
        }

        private static float DrawSliderRow(string label, float value, float min, float max, string valueText, Texture2D barTex)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, GUILayout.Width(14f));
            GUILayout.BeginVertical(GUILayout.ExpandWidth(true));
            float result = GUILayout.HorizontalSlider(value, min, max, GUILayout.ExpandWidth(true));
            if (barTex != null)
            {
                Rect strip = GUILayoutUtility.GetRect(1f, 3f, GUILayout.ExpandWidth(true));
                if (Event.current.type == EventType.Repaint)
                    GUI.DrawTexture(strip, barTex, ScaleMode.StretchToFill);
            }
            GUILayout.EndVertical();
            GUILayout.Label(valueText, _readoutStyle, GUILayout.Width(38f));
            GUILayout.EndHorizontal();
            return result;
        }

        private static EntryState GetOrUpdateState(ConfigEntryBase entry, Color current)
        {
            if (!States.TryGetValue(entry, out EntryState state))
            {
                state = new EntryState
                {
                    SwatchTex = CreateSolidTexture(current),
                    SatTex = CreateGradientTexture("NOVISR Sat Bar"),
                    LitTex = CreateGradientTexture("NOVISR Lit Bar"),
                    SatPixels = new Color[GradientSamples],
                    LitPixels = new Color[GradientSamples],
                };
                States[entry] = state;
            }

            if (!state.Initialized || !ColorsClose(current, state.LastRgb))
            {
                state.A = current.a > 0f ? current.a : 1f;
                RgbToHsl(current, ref state.H, ref state.S, ref state.L);
                state.LastRgb = current;
                state.Initialized = true;
                FillSolidTexture(state.SwatchTex, current);
            }

            return state;
        }

        private static void ApplyColor(ConfigEntryBase entry, EntryState state, Color updated)
        {
            state.LastRgb = updated;
            state.LastHexRgb = updated;
            state.HexText = "#" + ColorUtility.ToHtmlStringRGB(updated);
            FillSolidTexture(state.SwatchTex, updated);
            entry.BoxedValue = updated;
        }

        private static void EnsureHueBar()
        {
            if (_hueBarTex != null)
                return;

            const int width = 180;
            _hueBarTex = CreateGradientTexture("NOVISR Hue Bar", width);
            Color[] pixels = new Color[width];
            for (int i = 0; i < width; i++)
            {
                float h = (i / (float)(width - 1)) * 360f;
                pixels[i] = HslToRgb(h, 1f, 0.5f, 1f);
            }
            _hueBarTex.SetPixels(pixels);
            _hueBarTex.Apply(false, false);
        }

        private static void EnsureStyles()
        {
            if (_readoutStyle != null)
                return;

            _readoutStyle = new GUIStyle(GUI.skin.label)
            {
                alignment = TextAnchor.MiddleRight,
                fontSize = 11,
            };
        }

        private static void UpdateSatBar(EntryState state)
        {
            if (state.SatTex == null)
                return;
            if (Mathf.Abs(state.H - state.LastSatH) <= 0.1f && Mathf.Abs(state.L - state.LastSatL) <= 0.002f)
                return;

            state.LastSatH = state.H;
            state.LastSatL = state.L;
            float l = Mathf.Clamp(state.L, 0.1f, 0.9f);
            for (int i = 0; i < GradientSamples; i++)
                state.SatPixels[i] = HslToRgb(state.H, i / (float)(GradientSamples - 1), l, 1f);

            state.SatTex.SetPixels(state.SatPixels);
            state.SatTex.Apply(false, false);
        }

        private static void UpdateLitBar(EntryState state)
        {
            if (state.LitTex == null)
                return;
            if (Mathf.Abs(state.H - state.LastLitH) <= 0.1f && Mathf.Abs(state.S - state.LastLitS) <= 0.002f)
                return;

            state.LastLitH = state.H;
            state.LastLitS = state.S;
            for (int i = 0; i < GradientSamples; i++)
                state.LitPixels[i] = HslToRgb(state.H, state.S, i / (float)(GradientSamples - 1), 1f);

            state.LitTex.SetPixels(state.LitPixels);
            state.LitTex.Apply(false, false);
        }

        private static Texture2D CreateSolidTexture(Color color)
        {
            Texture2D tex = new Texture2D(1, 1, TextureFormat.RGBA32, false, linear: false)
            {
                name = "NOVISR Swatch",
                hideFlags = HideFlags.DontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Point,
            };
            FillSolidTexture(tex, color);
            return tex;
        }

        private static void FillSolidTexture(Texture2D tex, Color color)
        {
            if (tex == null)
                return;
            tex.SetPixel(0, 0, new Color(color.r, color.g, color.b, 1f));
            tex.Apply(false, false);
        }

        private static Texture2D CreateGradientTexture(string name, int width = GradientSamples)
        {
            return new Texture2D(width, 1, TextureFormat.RGBA32, false, linear: false)
            {
                name = name,
                hideFlags = HideFlags.DontSave,
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
        }

        private static bool ColorsClose(Color a, Color b)
        {
            return Mathf.Abs(a.r - b.r) <= 0.003f &&
                   Mathf.Abs(a.g - b.g) <= 0.003f &&
                   Mathf.Abs(a.b - b.b) <= 0.003f;
        }

        internal static void RgbToHsl(Color c, ref float h, ref float s, ref float l)
        {
            float r = Mathf.Clamp01(c.r);
            float g = Mathf.Clamp01(c.g);
            float b = Mathf.Clamp01(c.b);

            float max = Mathf.Max(r, Mathf.Max(g, b));
            float min = Mathf.Min(r, Mathf.Min(g, b));
            l = 0.5f * (max + min);

            float d = max - min;
            if (d <= 1e-5f)
            {
                s = 0f;
                return;
            }

            s = l > 0.5f ? d / (2f - max - min) : d / (max + min);

            if (max == r)
                h = ((g - b) / d + (g < b ? 6f : 0f)) * 60f;
            else if (max == g)
                h = ((b - r) / d + 2f) * 60f;
            else
                h = ((r - g) / d + 4f) * 60f;

            if (h < 0f)
                h += 360f;
        }

        internal static Color HslToRgb(float h, float s, float l, float a = 1f)
        {
            s = Mathf.Clamp01(s);
            l = Mathf.Clamp01(l);
            if (s <= 1e-5f)
                return new Color(l, l, l, a);

            float q = l < 0.5f ? l * (1f + s) : l + s - l * s;
            float p = 2f * l - q;
            float hNorm = Mathf.Repeat(h / 360f, 1f);

            return new Color(
                HueToChannel(p, q, hNorm + 1f / 3f),
                HueToChannel(p, q, hNorm),
                HueToChannel(p, q, hNorm - 1f / 3f),
                a);
        }

        private static float HueToChannel(float p, float q, float t)
        {
            if (t < 0f)
                t += 1f;
            if (t > 1f)
                t -= 1f;
            if (t < 1f / 6f)
                return p + (q - p) * 6f * t;
            if (t < 0.5f)
                return q;
            if (t < 2f / 3f)
                return p + (q - p) * (2f / 3f - t) * 6f;
            return p;
        }

        private static void DestroySafe(UnityEngine.Object obj)
        {
            if (obj != null)
                UnityEngine.Object.Destroy(obj);
        }
    }
}
