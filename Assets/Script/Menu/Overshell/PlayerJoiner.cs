using System.Linq;
using UnityEngine.InputSystem;
using YARG.Core;
using YARG.Core.Extensions;
using YARG.Core.Game;
using YARG.Helpers;
using YARG.Input.Bindings;
using YARG.Input.Serialization;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// The overshell's gateway to <see cref="PlayerContainer"/>: creates joining players (and any profile made for
    /// them), swaps and cancels them, and flags its own player events so the session can ignore them.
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

        public bool IsSuppressingPlayerEvents { get; private set; }

        public CardModel JoinWithDevice(InputDevice device)
        {
            var existingProfile = PlayerContainer.GetProfileForDevice(device) ?? PlayerContainer.Profiles
                .Where(p => !p.IsBot && !PlayerContainer.IsProfileTaken(p))
                .OrderByDescending(p => p.LastUsed)
                .FirstOrDefault();
            if (existingProfile != null)
            {
                return StartJoin(existingProfile, new PendingJoin(device: device, createdProfile: null));
            }

            var created = CreateNewProfile(device);
            return StartJoin(created, new PendingJoin(device: device, createdProfile: created));
        }

        public CardModel JoinWithoutDevice(YargProfile profile)
        {
            return StartJoin(profile, new PendingJoin(device: null, createdProfile: null));
        }

        public CardModel JoinWithNewProfile()
        {
            var created = CreateNewProfile(device: null);
            return StartJoin(created, new PendingJoin(device: null, createdProfile: created));
        }

        public bool TryRejoinWithNewProfile(CardModel card, InputDevice live)
        {
            var original = card.Join.Device;
            var joinDevice = live ?? original;
            var created = CreateNewProfile(joinDevice);
            var join = new PendingJoin(device: live, createdProfile: created);
            var player = AttachPlayer(created, join);
            if (player == null)
            {
                return false;
            }

            if (live == null && original != null)
            {
                player.DeviceInfo.RememberDropped(original);
            }

            card.BeginJoin(player, new PendingJoin(device: joinDevice, createdProfile: created));
            return true;
        }

        public InputDevice LiveDevice(CardModel card)
        {
            var device = card.Join.Device;
            if (device == null)
            {
                return null;
            }

            var deviceInfo = card.Player?.DeviceInfo;
            if (deviceInfo == null)
            {
                return device;
            }

            if (deviceInfo.ContainsController(device))
            {
                return device;
            }

            var serialized = device.Serialize();
            foreach (var controller in deviceInfo.Controllers)
            {
                if (serialized.MatchesDevice(controller))
                {
                    return controller;
                }
            }

            return null;
        }

        public bool TrySwapProfile(CardModel card, YargProfile profile)
        {
            var original = card.Join.Device;
            var live = LiveDevice(card);
            var joinDevice = live ?? original;

            var join = new PendingJoin(device: live, createdProfile: null);
            CancelJoin(card);

            var player = AttachPlayer(profile, join);
            if (player == null)
            {
                return false;
            }

            if (live == null && original != null)
            {
                player.DeviceInfo.RememberDropped(original);
            }

            card.BeginJoin(player, new PendingJoin(device: joinDevice, createdProfile: null));
            return true;
        }

        public void CancelJoin(CardModel card)
        {
            DisposePlayer(card.Player);
            if (card.Join.CreatedProfile != null)
            {
                PlayerContainer.RemoveProfile(card.Join.CreatedProfile);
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

        private CardModel StartJoin(YargProfile profile, PendingJoin join)
        {
            var player = AttachPlayer(profile, join);
            return player == null ? null : new CardModel(player, join);
        }

        private YargPlayer AttachPlayer(YargProfile profile, PendingJoin join)
        {
            var device = join.Device;
            var player = CreatePlayer(profile, resolveDevices: device == null);
            if (player == null)
            {
                if (join.CreatedProfile != null)
                {
                    PlayerContainer.RemoveProfile(join.CreatedProfile);
                }

                return null;
            }

            if (device == null || PlayerContainer.IsControllerTaken(device))
            {
                return player;
            }

            var deviceInfo = player.DeviceInfo;
            player.DisableInputs();
            if (join.CreatedProfile == profile || deviceInfo.MatchesController(device))
            {
                deviceInfo.AddController(device);
            }
            else
            {
                deviceInfo.AddSessionController(device);
            }

            deviceInfo.ResolveMicrophones();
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

        private static YargProfile CreateNewProfile(InputDevice device)
        {
            var mode = GameMode.FiveFretGuitar;
            if (device != null)
            {
                var family = LayoutHelper.InputDeviceToControllerFamily(device);
                mode = NEW_PROFILE_MODES.FirstOrDefault(m =>
                    BindingsContainer.GetBindingSetsForControllerInMode(family, m).Count > 0);
            }

            var instrument = mode.PossibleInstruments()[0];
            var profile = new YargProfile
            {
                Name = PlayerContainer.GetUniqueProfileName(NEW_PROFILE_NAME),
                NoteSpeed = NEW_PROFILE_NOTE_SPEED,
                HighwayLength = NEW_PROFILE_HIGHWAY_LENGTH,
            };
            if (mode == GameMode.Vocals)
            {
                VocalProfileMigration.SelectVocals(profile);
            }
            else
            {
                profile.GameMode = mode;
                profile.CurrentInstrument = instrument;
                profile.PreferredInstrument = instrument;
            }

            PlayerContainer.AddProfile(profile);
            return profile;
        }
    }
}
