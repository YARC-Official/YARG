using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.InputSystem;
using YARG.Core;
using YARG.Core.Extensions;
using YARG.Core.Game;
using YARG.Helpers;
using YARG.Input.Bindings;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Creates players for joins in progress and undoes them when a join is cancelled: tracks which device and
    /// profile each joining player borrowed, and keeps the band from reacting to its own player add/remove events.
    /// </summary>
    internal sealed class PlayerJoiner
    {
        private const string NEW_PROFILE_NAME = "New Profile";
        private const float NEW_PROFILE_NOTE_SPEED = 5f;
        private const float NEW_PROFILE_HIGHWAY_LENGTH = 1f;

        private static readonly GameMode[] NEW_PROFILE_MODES =
        {
            GameMode.FiveFretGuitar,
            GameMode.FourLaneDrums,
            GameMode.FiveLaneDrums,
            GameMode.EliteDrums,
            GameMode.SixFretGuitar,
            GameMode.ProKeys,
            GameMode.ProGuitar,
            GameMode.Vocals,
        };

        /// <summary>
        /// What a join borrowed, so cancelling it can give the device back and delete a profile made for it.
        /// </summary>
        internal readonly struct PendingJoin
        {
            public readonly InputDevice Device;
            public readonly bool IsDeviceOwned;
            public readonly YargProfile CreatedProfile;

            public PendingJoin(InputDevice device, bool isDeviceOwned, YargProfile createdProfile)
            {
                Device = device;
                IsDeviceOwned = isDeviceOwned;
                CreatedProfile = createdProfile;
            }
        }

        private readonly Dictionary<YargPlayer, PendingJoin> _joins = new();

        /// <summary>
        /// True while this joiner is adding or removing players, so the band can ignore its own player events.
        /// </summary>
        public bool IsSuppressingPlayerEvents { get; private set; }

        /// <summary>
        /// Creates a player for a device press, using the device's profile, the most recent free profile, or a new one.
        /// </summary>
        public bool TryAttachWithDevice(InputDevice device, out YargPlayer player, out PendingJoin join)
        {
            var profile = FindProfileForDevice(device);
            YargProfile created = null;
            if (profile == null)
            {
                created = CreateProfileFor(device);
                profile = created;
            }

            player = AttachPlayer(profile, device, out bool owned);
            if (player == null)
            {
                if (created != null)
                {
                    PlayerContainer.RemoveProfile(created);
                }

                join = default;
                return false;
            }

            join = new PendingJoin(device, owned, created);
            return true;
        }

        /// <summary>
        /// Creates a temporary player for a vacated slot, holding <paramref name="device"/> (if any) without claiming
        /// a real profile.
        /// </summary>
        public bool TryAttachTemporary(InputDevice device, out YargPlayer player, out PendingJoin join)
        {
            var created = device != null ? CreateProfileFor(device) : CreateBlankTemporaryProfile();
            player = AttachPlayer(created, device, out _);
            if (player == null)
            {
                PlayerContainer.RemoveProfile(created);
                join = default;
                return false;
            }

            bool isDeviceOwned = device == null;
            join = new PendingJoin(device, isDeviceOwned, created);
            return true;
        }

        /// <summary>
        /// Creates a player for <paramref name="profile"/> using the devices already bound to it.
        /// </summary>
        public bool TryAttachWithoutDevice(YargProfile profile, out YargPlayer player, out PendingJoin join)
        {
            player = AttachPlayer(profile, null, out _);
            if (player == null)
            {
                join = default;
                return false;
            }

            join = new PendingJoin(null, isDeviceOwned: true, createdProfile: null);
            return true;
        }

        /// <summary>
        /// Returns the primary input device currently assigned to <paramref name="player"/>, or null.
        /// </summary>
        public static InputDevice GetPrimaryController(YargPlayer player)
        {
            var controllers = player?.DeviceInfo?.Controllers;
            return controllers != null && controllers.Count > 0 ? controllers[0] : null;
        }

        /// <summary>
        /// True when <paramref name="profile"/> is a temporary profile created for an unfinished join.
        /// </summary>
        public bool IsTemporaryProfile(YargProfile profile)
        {
            foreach (var join in _joins.Values)
            {
                if (join.CreatedProfile == profile)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Swaps a joining player to another profile, keeping the device that started the join.
        /// </summary>
        public bool TryReattachProfile(YargPlayer currentPlayer, YargProfile profile, out YargPlayer player)
        {
            var device = _joins[currentPlayer].Device;
            ReleaseJoin(currentPlayer);

            player = AttachPlayer(profile, device, out _);
            return player != null;
        }

        /// <summary>
        /// Replaces an already-joined player with <paramref name="profile"/>, keeping their primary controller.
        /// If that fails, the player is recreated with their previous profile and returned in
        /// <paramref name="player"/> (null if that also fails).
        /// </summary>
        public bool TrySwapProfile(YargPlayer currentPlayer, YargProfile profile, out YargPlayer player)
        {
            var device = GetPrimaryController(currentPlayer);
            var previousProfile = currentPlayer.Profile;
            DisposePlayer(currentPlayer);

            player = AttachPlayer(profile, device, out _);
            if (player != null)
            {
                return true;
            }

            player = AttachPlayer(previousProfile, device, out _);
            return false;
        }

        /// <summary>
        /// Remembers what a join borrowed until it completes or is cancelled.
        /// </summary>
        public void TrackJoin(YargPlayer player, PendingJoin join)
        {
            _joins[player] = join;
        }

        /// <summary>
        /// Keeps the joined player and forgets its pending join.
        /// </summary>
        public void CompleteJoin(YargPlayer player)
        {
            _joins.Remove(player);
        }

        /// <summary>
        /// Forgets a pending join without undoing it, such as when its column was removed.
        /// </summary>
        public void UntrackJoin(YargPlayer player)
        {
            _joins.Remove(player);
        }

        /// <summary>
        /// Undoes a join: returns a borrowed device, disposes the player, and deletes a profile made for it.
        /// </summary>
        public void ReleaseJoin(YargPlayer player)
        {
            var join = _joins[player];
            _joins.Remove(player);

            if (!join.IsDeviceOwned)
            {
                player.DisableInputs();
                player.DeviceInfo.RemoveController(join.Device);
            }

            DisposePlayer(player);

            if (join.CreatedProfile != null)
            {
                PlayerContainer.RemoveProfile(join.CreatedProfile);
            }
        }

        /// <summary>
        /// Disposes the player without the band reacting to the removal.
        /// </summary>
        public void DisposePlayer(YargPlayer player)
        {
            RunWithSuppressedPlayerEvents(() => PlayerContainer.DisposePlayer(player));
        }

        /// <summary>
        /// Returns a copy of every player whose join is still in progress.
        /// </summary>
        public List<YargPlayer> SnapshotJoiningPlayers()
        {
            return new List<YargPlayer>(_joins.Keys);
        }

        /// <summary>
        /// Returns the most recently used free profile, preferring humans over bots, or null.
        /// </summary>
        public static YargProfile FindAvailableProfile()
        {
            return PlayerContainer.Profiles
                .Where(p => !PlayerContainer.IsProfileTaken(p))
                .OrderBy(p => p.IsBot)
                .ThenByDescending(p => p.LastUsed)
                .FirstOrDefault();
        }

        private static YargProfile FindProfileForDevice(InputDevice device)
        {
            return PlayerContainer.GetProfileForDevice(device) ?? PlayerContainer.Profiles
                .Where(p => !p.IsBot && !PlayerContainer.IsProfileTaken(p))
                .OrderByDescending(p => p.LastUsed)
                .FirstOrDefault();
        }

        private YargPlayer AttachPlayer(YargProfile profile, InputDevice device, out bool owned)
        {
            if (device == null)
            {
                owned = true;
                return CreatePlayerSuppressed(profile, resolveDevices: true);
            }

            var deviceInfo = BindingsContainer.GetDeviceInfoForProfile(profile);
            owned = deviceInfo.MatchesController(device) || deviceInfo.ContainsController(device);

            var player = CreatePlayerSuppressed(profile, resolveDevices: false);
            if (player == null)
            {
                return null;
            }

            if (!PlayerContainer.IsControllerTaken(device))
            {
                player.DisableInputs();
                player.DeviceInfo.AddController(device);
                player.DeviceInfo.ResolveMicrophones();
                player.EnableInputs();
            }

            return player;
        }

        private YargPlayer CreatePlayerSuppressed(YargProfile profile, bool resolveDevices)
        {
            YargPlayer player = null;
            RunWithSuppressedPlayerEvents(() =>
                player = PlayerContainer.CreatePlayerFromProfile(profile, resolveDevices));
            return player;
        }

        private void RunWithSuppressedPlayerEvents(Action action)
        {
            IsSuppressingPlayerEvents = true;
            try
            {
                action();
            }
            finally
            {
                IsSuppressingPlayerEvents = false;
            }
        }

        private static YargProfile CreateProfileFor(InputDevice device)
        {
            var family = LayoutHelper.InputDeviceToControllerFamily(device);
            var mode = NEW_PROFILE_MODES.FirstOrDefault(m =>
                BindingsContainer.GetBindingSetsForControllerInMode(family, m).Count > 0);

            var instrument = mode.PossibleInstruments()[0];
            var profile = new YargProfile
            {
                Name = PlayerContainer.GetUniqueProfileName(NEW_PROFILE_NAME),
                NoteSpeed = NEW_PROFILE_NOTE_SPEED,
                HighwayLength = NEW_PROFILE_HIGHWAY_LENGTH,
                GameMode = mode,
                CurrentInstrument = instrument,
                PreferredInstrument = instrument,
            };

            PlayerContainer.AddProfile(profile);
            return profile;
        }

        private static YargProfile CreateBlankTemporaryProfile()
        {
            var profile = new YargProfile
            {
                Name = PlayerContainer.GetUniqueProfileName(NEW_PROFILE_NAME),
                NoteSpeed = NEW_PROFILE_NOTE_SPEED,
                HighwayLength = NEW_PROFILE_HIGHWAY_LENGTH,
                GameMode = GameMode.FiveFretGuitar,
                CurrentInstrument = Instrument.FiveFretGuitar,
                PreferredInstrument = Instrument.FiveFretGuitar,
            };

            PlayerContainer.AddProfile(profile);
            return profile;
        }
    }
}
