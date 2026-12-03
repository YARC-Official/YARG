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
    /// A failed profile swap recreates the player with their previous profile, or returns no player if that fails too.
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
        private readonly struct PendingJoin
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

        public bool IsSuppressingPlayerEvents { get; private set; }

        public bool TryJoinWithDevice(InputDevice device, out YargPlayer player)
        {
            var profile = FindProfileForDevice(device);
            YargProfile created = null;
            if (profile == null)
            {
                created = CreateProfileFor(device);
                profile = created;
            }

            var deviceInfo = BindingsContainer.GetDeviceInfoForProfile(profile);
            bool isDeviceOwned = deviceInfo.MatchesController(device) || deviceInfo.ContainsController(device);

            player = AttachPlayer(profile, device);
            if (player == null)
            {
                if (created != null)
                {
                    PlayerContainer.RemoveProfile(created);
                }

                return false;
            }

            _joins[player] = new PendingJoin(device, isDeviceOwned, created);
            return true;
        }

        public bool TryJoinTemporary(InputDevice device, out YargPlayer player)
        {
            bool hasDevice = device != null;
            var created = hasDevice
                ? CreateProfileFor(device)
                : CreateProfile(GameMode.FiveFretGuitar, Instrument.FiveFretGuitar);
            player = AttachPlayer(created, device);
            if (player == null)
            {
                PlayerContainer.RemoveProfile(created);
                return false;
            }

            bool isDeviceOwned = !hasDevice;
            _joins[player] = new PendingJoin(device, isDeviceOwned, created);
            return true;
        }

        public bool TryJoinWithoutDevice(YargProfile profile, out YargPlayer player)
        {
            if (!TryAttachWithoutDevice(profile, out player))
            {
                return false;
            }

            _joins[player] = new PendingJoin(device: null, isDeviceOwned: true, createdProfile: null);
            return true;
        }

        public bool TryAttachWithoutDevice(YargProfile profile, out YargPlayer player)
        {
            player = AttachPlayer(profile, device: null);
            return player != null;
        }

        public static InputDevice GetPrimaryController(YargPlayer player)
        {
            var controllers = player.DeviceInfo?.Controllers;
            bool hasController = controllers != null && controllers.Count > 0;
            return hasController ? controllers[0] : null;
        }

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

        public bool TryReattachProfile(YargPlayer currentPlayer, YargProfile profile, out YargPlayer player)
        {
            var device = _joins[currentPlayer].Device;
            ReleaseJoin(currentPlayer);

            player = AttachPlayer(profile, device);
            return player != null;
        }

        public bool TrySwapProfile(YargPlayer currentPlayer, YargProfile profile, out YargPlayer player)
        {
            var device = GetPrimaryController(currentPlayer);
            var previousProfile = currentPlayer.Profile;
            DisposePlayer(currentPlayer);

            player = AttachPlayer(profile, device);
            if (player != null)
            {
                return true;
            }

            player = AttachPlayer(previousProfile, device);
            return false;
        }

        public void ForgetJoin(YargPlayer player)
        {
            _joins.Remove(player);
        }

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

        public void DisposePlayer(YargPlayer player)
        {
            IsSuppressingPlayerEvents = true;
            try
            {
                PlayerContainer.DisposePlayer(player);
            }
            finally
            {
                IsSuppressingPlayerEvents = false;
            }
        }

        public void ReleaseAll()
        {
            var joiningPlayers = new List<YargPlayer>(_joins.Keys);
            foreach (var player in joiningPlayers)
            {
                ReleaseJoin(player);
            }
        }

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

        private YargPlayer AttachPlayer(YargProfile profile, InputDevice device)
        {
            if (device == null)
            {
                return CreatePlayer(profile, resolveDevices: true);
            }

            var player = CreatePlayer(profile, resolveDevices: false);
            if (player == null)
            {
                return null;
            }

            if (PlayerContainer.IsControllerTaken(device))
            {
                return player;
            }

            player.DisableInputs();
            player.DeviceInfo.AddController(device);
            player.DeviceInfo.ResolveMicrophones();
            player.EnableInputs();
            return player;
        }

        private YargPlayer CreatePlayer(YargProfile profile, bool resolveDevices)
        {
            IsSuppressingPlayerEvents = true;
            try
            {
                return PlayerContainer.CreatePlayerFromProfile(profile, resolveDevices);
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
            return CreateProfile(mode, instrument);
        }

        private static YargProfile CreateProfile(GameMode mode, Instrument instrument)
        {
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
    }
}
