using System;
using UnityEngine;

namespace NOVISR.Core
{
    /// <summary>
    /// Multiplayer fairness guard.
    ///
    /// VISR is a client-side overlay that can classify every unit in the scene. That is
    /// fine in single player but it is unfair in multiplayer, so the guard answers one
    /// question every frame: is the local player inside a multiplayer mission
    /// (<see cref="GameState.Multiplayer"/>)? If so, VISR is pinned to
    /// <see cref="VisrMode.Limited"/> for everyone — host, guest and dedicated server
    /// alike. There is no host exemption: the moment a session is networked, no player
    /// may render targets their own faction has not detected.
    ///
    /// The configured mode is not written to: it is snapshotted when the session starts
    /// and restored when the player leaves, so a multiplayer session never changes the
    /// single-player configuration.
    /// </summary>
    internal static class MultiplayerGuard
    {
        private static VisrConfig _config;
        private static int _lastFrame = -1;

        private static VisrMode _savedMode;
        private static bool _hasSavedMode;
        private static bool _loggedForce;

        /// <summary>True while the local player is inside a multiplayer mission.</summary>
        internal static bool InMultiplayer { get; private set; }

        /// <summary>True when the guard has pinned VISR to <see cref="VisrMode.Limited"/>.</summary>
        internal static bool ForcedLimited { get; private set; }

        /// <summary>Mode the renderer and target registry must use right now.</summary>
        internal static VisrMode EffectiveMode { get; private set; } = VisrMode.Limited;

        /// <summary>Convenience flag for the target registry.</summary>
        internal static bool LimitedActive => EffectiveMode == VisrMode.Limited;

        internal static void Bind(VisrConfig config)
        {
            _config = config;
            _lastFrame = -1;
            EnsureUpdated();
        }

        internal static void Unbind()
        {
            _config = null;
            _lastFrame = -1;
            _hasSavedMode = false;
            _loggedForce = false;
            InMultiplayer = false;
            ForcedLimited = false;
            EffectiveMode = VisrMode.Limited;
        }

        /// <summary>
        /// Refreshes the guard state. Safe to call from several places per frame; the
        /// frame counter keeps the game-API probe to one call per frame.
        /// </summary>
        internal static void EnsureUpdated()
        {
            VisrConfig config = _config;
            if (config == null)
                return;

            try
            {
                int frame = Time.frameCount;
                if (frame == _lastFrame)
                    return;
                _lastFrame = frame;
            }
            catch
            {
                // Time is unavailable during shutdown; fall through and evaluate once.
            }

            try
            {
                InMultiplayer = ReadInMultiplayer();

                if (InMultiplayer)
                {
                    if (!_hasSavedMode)
                    {
                        _savedMode = config.Mode.Value;
                        _hasSavedMode = true;
                    }

                    ForcedLimited = true;
                    EffectiveMode = VisrMode.Limited;

                    if (!_loggedForce)
                    {
                        _loggedForce = true;
                        Log.Always("Multiplayer session detected: VISR pinned to Limited mode (configured mode " +
                                   _savedMode + " is restored when the session ends).");
                    }

                    return;
                }

                if (_hasSavedMode)
                {
                    _hasSavedMode = false;
                    ForcedLimited = false;
                    _loggedForce = false;

                    // Requirement: leaving the session restores the configuration the
                    // player had before the guard took over.
                    if (config.Mode.Value != _savedMode)
                        config.Mode.Value = _savedMode;

                    Log.Always("Multiplayer guard released: VISR mode restored to " + _savedMode + ".");
                }

                ForcedLimited = false;
                EffectiveMode = config.Mode.Value;
            }
            catch (Exception e)
            {
                Log.Warn("VISR multiplayer guard failed: " + e.Message);
                ForcedLimited = false;
                EffectiveMode = config.Mode.Value;
            }
        }

        private static bool ReadInMultiplayer()
        {
            try
            {
                return GameManager.gameState == GameState.Multiplayer;
            }
            catch
            {
                return false;
            }
        }
    }
}
