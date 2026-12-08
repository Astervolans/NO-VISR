using System;
using Mirage;
using NuclearOption.Networking;
using UnityEngine;

namespace NOVISR.Core
{
    /// <summary>
    /// Multiplayer fairness guard.
    ///
    /// VISR is a client-side overlay that can classify every unit in the scene. That
    /// is fine in single player but it is a wallhack in multiplayer, so the guard
    /// answers three questions every frame:
    ///
    ///   1. Is the local player in a multiplayer mission? (<see cref="GameState.Multiplayer"/>)
    ///   2. Is the local player the host of that session? (<see cref="NetworkManagerMode.Host"/>)
    ///   3. If not, the player is a guest and is pinned to <see cref="VisrMode.Limited"/>.
    ///
    /// The host keeps whatever mode is configured because the host owns the session
    /// and can install whatever they like. A guest, however, has no way to verify the
    /// host's plugin list, so "the host also runs NO-VISR with Boost" can never be
    /// proven from the client. The safe default therefore wins: every guest is forced
    /// to Limited and the configured mode is restored as soon as the player leaves the
    /// session.
    /// </summary>
    internal static class MultiplayerGuard
    {
        private static VisrConfig _config;
        private static int _lastFrame = -1;

        private static VisrMode _savedGuestMode;
        private static bool _hasSavedGuestMode;
        private static bool _loggedForce;

        /// <summary>True while the local player is inside a multiplayer mission.</summary>
        internal static bool InMultiplayer { get; private set; }

        /// <summary>True when the local player hosts the multiplayer session.</summary>
        internal static bool IsHost { get; private set; }

        /// <summary>True when the guard has pinned this client to <see cref="VisrMode.Limited"/>.</summary>
        internal static bool ForcedLimited { get; private set; }

        /// <summary>Mode the renderer and target registry must use right now.</summary>
        internal static VisrMode EffectiveMode { get; private set; } = VisrMode.Boost;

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
            _hasSavedGuestMode = false;
            _loggedForce = false;
            InMultiplayer = false;
            IsHost = false;
            ForcedLimited = false;
            EffectiveMode = VisrMode.Boost;
        }

        /// <summary>
        /// Refreshes the guard state. Safe to call from several places per frame; the
        /// frame counter keeps the game-API probes (which touch Mirage) to one per frame.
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
                IsHost = InMultiplayer && ReadIsHost();

                if (InMultiplayer && !IsHost)
                {
                    if (!_hasSavedGuestMode)
                    {
                        _savedGuestMode = config.Mode.Value;
                        _hasSavedGuestMode = true;
                    }

                    ForcedLimited = true;
                    EffectiveMode = VisrMode.Limited;

                    if (!_loggedForce)
                    {
                        _loggedForce = true;
                        Log.Always("Multiplayer guest detected: VISR pinned to Limited mode (configured mode " +
                                   _savedGuestMode + " is restored when the session ends).");
                    }

                    return;
                }

                if (_hasSavedGuestMode)
                {
                    _hasSavedGuestMode = false;
                    ForcedLimited = false;
                    _loggedForce = false;

                    // Requirement: leaving the session restores the configuration the
                    // player had before the guard took over.
                    if (config.Mode.Value != _savedGuestMode)
                        config.Mode.Value = _savedGuestMode;

                    Log.Always("Multiplayer guard released: VISR mode restored to " + _savedGuestMode + ".");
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

        private static bool ReadIsHost()
        {
            try
            {
                NetworkManagerNuclearOption manager = NetworkManagerNuclearOption.i;
                if (manager == null)
                    return false;

                return manager.NetworkMode == NetworkManagerMode.Host;
            }
            catch
            {
                // Not networked (or the manager is tearing down): treat as guest only
                // when the game actually reports a multiplayer mission.
                return false;
            }
        }
    }
}
