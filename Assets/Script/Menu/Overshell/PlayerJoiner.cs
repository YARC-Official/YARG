using System.Linq;
using UnityEngine.InputSystem;
using YARG.Core.Game;
using YARG.Input.Serialization;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// The overshell's gateway to <see cref="PlayerContainer"/>: creates joining players, swaps and cancels
    /// them, and flags its own player events so the session can ignore them.
    /// </summary>
    internal sealed class PlayerJoiner
    {
        public bool IsSuppressingPlayerEvents { get; private set; }

        public CardModel JoinWithDevice(InputDevice device)
        {
            var existingProfile = PlayerContainer.GetProfileForDevice(device) ?? PlayerContainer.Profiles
                .Where(p => !p.IsBot && !PlayerContainer.IsProfileTaken(p))
                .OrderByDescending(p => p.LastUsed)
                .FirstOrDefault();
            if (existingProfile == null)
            {
                return null;
            }

            return StartJoin(existingProfile, new PendingJoin(device: device));
        }

        public CardModel JoinWithoutDevice(YargProfile profile)
        {
            return StartJoin(profile, new PendingJoin(device: null));
        }

        public bool TryAttachJoin(CardModel card, YargProfile profile, InputDevice live, InputDevice joinDevice)
        {
            return TryAttachAndBeginJoin(
                card: card,
                profile: profile,
                live: live,
                joinDevice: joinDevice);
        }

        public InputDevice LiveDevice(CardModel card)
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
                joinDevice: joinDevice);
        }

        public void CancelJoin(CardModel card)
        {
            DisposePlayer(card.Player);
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

        private bool TryAttachAndBeginJoin(CardModel card, YargProfile profile, InputDevice live, InputDevice joinDevice)
        {
            var join = new PendingJoin(device: live);
            var player = AttachPlayer(profile, join);
            if (player == null)
            {
                return false;
            }

            if (live == null)
            {
                player.DeviceInfo.RememberDropped(joinDevice);
            }

            card.BeginJoin(player, new PendingJoin(device: joinDevice));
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
                return null;
            }

            if (device == null || PlayerContainer.IsControllerTaken(device))
            {
                return player;
            }

            var deviceInfo = player.DeviceInfo;
            player.DisableInputs();
            if (deviceInfo.MatchesController(device))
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
    }
}
