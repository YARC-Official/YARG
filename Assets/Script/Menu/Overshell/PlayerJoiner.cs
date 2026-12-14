using System.Collections.Generic;
using System.Linq;
using UnityEngine.InputSystem;
using YARG.Core.Game;
using YARG.Input;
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
            return existingProfile == null ? null : StartJoin(existingProfile, device);
        }

        public CardModel JoinWithoutDevice(YargProfile profile)
        {
            return StartJoin(profile, device: null);
        }

        public CardModel JoinWithFreeProfile()
        {
            var freeProfile = PlayerContainer.Profiles
                .Where(p => !PlayerContainer.IsProfileTaken(p))
                .OrderBy(p => p.IsBot)
                .ThenByDescending(p => p.LastUsed)
                .FirstOrDefault();

            return freeProfile == null ? null : JoinWithoutDevice(freeProfile);
        }

        public InputDevice LiveDevice(CardModel card)
        {
            var device = card.JoinDevice;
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
            var joinDevice = live ?? card.JoinDevice;

            DisposePlayer(card.Player);

            return TryAttachJoin(
                card: card,
                profile: profile,
                live: live,
                joinDevice: joinDevice);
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

        public bool TryAttachJoin(CardModel card, YargProfile profile, InputDevice live, InputDevice joinDevice)
        {
            var player = AttachPlayer(profile, live);
            if (player == null)
            {
                return false;
            }

            if (live == null)
            {
                player.DeviceInfo.RememberDropped(joinDevice);
            }

            card.BeginJoin(player, joinDevice);
            return true;
        }

        private CardModel StartJoin(YargProfile profile, InputDevice device)
        {
            var player = AttachPlayer(profile, device);
            return player == null ? null : new CardModel(player, device);
        }

        private YargPlayer AttachPlayer(YargProfile profile, InputDevice device)
        {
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
