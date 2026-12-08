using System;

#if NOVISR_DEV

namespace NOVISR.Core
{
    /// <summary>
    /// Gate for every diagnostic tool in the plugin (<c>99. Debug</c>).
    ///
    /// The published build ships with mask debug, force-unit redraw and the unit dump
    /// disabled. They can only be switched on after the developer unlock code is typed
    /// into <c>99. Debug / UnlockCode</c>, and they are never available in multiplayer
    /// even when unlocked — a diagnostic overlay that ignores occlusion is a wallhack
    /// in a live session. Their hotkeys are ignored for the same reason.
    /// </summary>
    internal static class DebugGate
    {
        /// <summary>Developer unlock code for the diagnostic tools.</summary>
        internal const string UnlockCode = "Latios114";

        private static bool _unlocked;
        private static bool _loggedLockedWarning;

        /// <summary>True once the unlock code has been entered in this session.</summary>
        internal static bool Unlocked => _unlocked;

        /// <summary>True when diagnostic tools may run at all.</summary>
        internal static bool Allowed => _unlocked && !MultiplayerGuard.InMultiplayer;

        internal static void Lock()
        {
            _unlocked = false;
            _loggedLockedWarning = false;
        }

        /// <summary>
        /// Evaluates the unlock code and force-disables the diagnostic toggles while the
        /// tools are not allowed. Called once per frame from the controller.
        /// </summary>
        internal static void EnsureUpdated(VisrConfig config)
        {
            if (config == null)
                return;

            if (!_unlocked)
            {
                try
                {
                    string code = config.DebugUnlockCode.Value;
                    if (!string.IsNullOrEmpty(code) &&
                        string.Equals(code.Trim(), UnlockCode, StringComparison.Ordinal))
                    {
                        _unlocked = true;

                        // Never leave the code sitting in the config file: unlocking lasts
                        // for this session only, and the plaintext must not survive a restart.
                        try
                        {
                            config.DebugUnlockCode.Value = string.Empty;
                        }
                        catch
                        {
                            // Cosmetic only.
                        }

                        Log.Always("VISR diagnostic tools unlocked for this session.");
                    }
                }
                catch (Exception e)
                {
                    Log.Warn("VISR debug unlock check failed: " + e.Message);
                }
            }

            if (Allowed)
                return;

            // A config file edited by hand (or a session that previously had the tools
            // on) must never smuggle a diagnostic overlay into the render path.
            try
            {
                if (config.MaskDebug.Value)
                    config.MaskDebug.Value = false;
                if (config.MaskAll.Value)
                    config.MaskAll.Value = false;
                if (config.ForceUnits.Value)
                    config.ForceUnits.Value = false;
            }
            catch (Exception e)
            {
                if (!_loggedLockedWarning)
                {
                    _loggedLockedWarning = true;
                    Log.Warn("VISR could not force diagnostic options off: " + e.Message);
                }
            }
        }
    }
}
#endif
