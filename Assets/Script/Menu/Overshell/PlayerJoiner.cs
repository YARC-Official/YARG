using System.Collections.Generic;
using System.Linq;
using UnityEngine.InputSystem;
using YARG.Core;
using YARG.Core.Extensions;
using YARG.Core.Game;
using YARG.Helpers;
using YARG.Input;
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

        private readonly List<InputDevice> _pendingJoins = new();

        public bool IsSuppressingPlayerEvents { get; private set; }

        public void QueuePendingJoin(InputDevice device)
        {
            if (_pendingJoins.Contains(device) || IgnoredDevices.IsIgnored(device))
            {
                return;
            }

            _pendingJoins.Add(device);
        }

        public void ClearPendingJoins() => _pendingJoins.Clear();

        /// <summary>
        /// Joins every queued device that still has room and empties the queue. Returns the new cards in
        /// queue order, or null when none joined; the caller seats them.
        /// </summary>
        public List<CardModel> JoinPendingDevices(bool canClickCards)
        {
            List<CardModel> joined = null;
            foreach (var device in _pendingJoins)
            {
                if (!canClickCards || PlayerContainer.Players.Count >= OvershellSession.MAX_PLAYERS)
                {
                    break;
                }

                if (PlayerContainer.IsControllerTaken(device))
                {
                    continue;
                }

                var card = JoinWithDevice(device);
                if (card != null)
                {
                    (joined ??= new List<CardModel>()).Add(card);
                }
            }

            _pendingJoins.Clear();
            return joined;
        }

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

        public CardModel JoinWithFreeProfile()
        {
            var freeProfile = PlayerContainer.Profiles
                .Where(p => !PlayerContainer.IsProfileTaken(p))
                .OrderBy(p => p.IsBot)
                .ThenByDescending(p => p.LastUsed)
                .FirstOrDefault();

            return freeProfile == null ? JoinWithNewProfile() : JoinWithoutDevice(freeProfile);
        }

        public CardModel JoinWithNewProfile()
        {
            var created = CreateNewProfile(device: null);
            return StartJoin(created, new PendingJoin(device: null, createdProfile: created));
        }

        private bool TryRejoinWithNewProfile(CardModel card, InputDevice live)
        {
            var joinDevice = live ?? card.Join.Device;
            var created = CreateNewProfile(joinDevice);

            return TryAttachAndBeginJoin(
                card: card,
                profile: created,
                live: live,
                join: new PendingJoin(device: joinDevice, createdProfile: created));
        }

        private InputDevice LiveDevice(CardModel card)
        {
            var device = card.Join.Device;
            if (device == null)
            {
                return null;
            }

            var serialized = device.Serialize();
            foreach (var controller in card.Player.DeviceInfo.Controllers)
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
            var live = LiveDevice(card);
            var joinDevice = live ?? card.Join.Device;

            CancelJoin(card);

            return TryAttachAndBeginJoin(
                card: card,
                profile: profile,
                live: live,
                join: new PendingJoin(device: joinDevice, createdProfile: null));
        }

        public bool ReleaseAndRejoin(CardModel card)
        {
            bool wasJoining = card.IsJoining;
            var device = LiveDevice(card);
            Release(card);
            return wasJoining && TryRejoinWithNewProfile(card, device);
        }

        public void Release(CardModel card)
        {
            if (card.IsJoining)
            {
                CancelJoin(card);
            }
            else
            {
                DisposePlayer(card.Player);
            }
        }

        public void CancelJoin(CardModel card)
        {
            DisposePlayer(card.Player);
            if (card.Join.CreatedProfile != null)
            {
                PlayerContainer.RemoveProfile(card.Join.CreatedProfile);
            }
        }

        private void DisposePlayer(YargPlayer player)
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

        /// <summary>
        /// Attaches a player using only the live device, then begins the join with <paramref name="join"/>, whose
        /// device is the one the card joined with (remembered as dropped when it is not live).
        /// </summary>
        private bool TryAttachAndBeginJoin(CardModel card, YargProfile profile, InputDevice live, PendingJoin join)
        {
            var attach = new PendingJoin(device: live, createdProfile: join.CreatedProfile);
            var player = AttachPlayer(profile, attach);
            if (player == null)
            {
                return false;
            }

            if (live == null)
            {
                player.DeviceInfo.RememberDropped(join.Device);
            }

            card.BeginJoin(player, join);
            return true;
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
