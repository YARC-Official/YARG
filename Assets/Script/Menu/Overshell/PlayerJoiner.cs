using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using YARG.Core.Game;
using YARG.Input;
using YARG.Input.Serialization;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// The overshell's gateway to <see cref="PlayerContainer"/>: creates joining players, swaps and cancels
    /// them, and flags its own player events (however deeply nested) so the session can ignore them. A card's
    /// live device is the controller currently assigned to its player; its join device is the device that pressed
    /// to join. The two differ after a profile swap when the original device could not be re-attached.
    /// </summary>
    internal sealed class PlayerJoiner
    {
        private readonly List<InputDevice> _pendingJoins = new();
        private readonly OvershellSeats _seats;

        private int _ownPlayerChanges;

        public PlayerJoiner(OvershellSeats seats)
        {
            _seats = seats;
        }

        public bool IsSuppressingPlayerEvents => _ownPlayerChanges > 0;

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
                bool bandHasRoomForJoin = PlayerContainer.Players.Count < OvershellSession.MAX_PLAYERS;
                if (!canClickCards || !bandHasRoomForJoin)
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

        public static bool CanTakeProfile(YargProfile profile, YargPlayer holder)
        {
            bool isFree = !PlayerContainer.IsProfileTaken(profile) || (holder != null && holder.Profile == profile);
            return PlayerContainer.Profiles.Contains(profile) && isFree;
        }

        public void SwapProfile(CardModel card, YargProfile profile)
        {
            var live = LiveDevice(card);
            var joinDevice = EffectiveJoinDevice(card, live);

            DisposePlayer(card.Player);
            AttachJoin(
                card: card,
                profile: profile,
                live: live,
                joinDevice: joinDevice);
        }

        public bool TrySwapProfile(CardModel card, YargProfile profile, out CardModel displacedHolder)
        {
            displacedHolder = null;

            if (profile == card.Player.Profile)
            {
                return true;
            }

            var holder = _seats.Find(seat => seat != null && seat != card && seat.Player.Profile == profile);
            if (!CanTakeProfile(profile, holder?.Player))
            {
                return false;
            }

            if (holder == null)
            {
                SwapProfile(card, profile);
            }
            else
            {
                displacedHolder = StealProfile(card, holder, profile);
            }

            return true;
        }

        private CardModel StealProfile(CardModel card, CardModel holder, YargProfile profile)
        {
            var cardPreviousProfile = card.Player.Profile;
            var cardLiveDevice = LiveDevice(card);
            var holderLiveDevice = LiveDevice(holder);
            bool holderStaysSeated = !holder.Player.Profile.IsBot && !holder.Player.IsReplay;

            DisposePlayer(holder.Player);
            DisposePlayer(card.Player);
            AttachJoin(
                card: card,
                profile: profile,
                live: cardLiveDevice,
                joinDevice: EffectiveJoinDevice(card, cardLiveDevice));

            if (!holderStaysSeated)
            {
                _seats.Remove(holder);
                return null;
            }

            AttachJoin(
                card: holder,
                profile: cardPreviousProfile,
                live: holderLiveDevice,
                joinDevice: EffectiveJoinDevice(holder, holderLiveDevice));
            return holder;
        }

        public void DisposePlayer(YargPlayer player)
        {
            SuppressOwnPlayerChanges(() => PlayerContainer.DisposePlayer(player));
        }

        private void SuppressOwnPlayerChanges(Action action)
        {
            _ownPlayerChanges++;
            try
            {
                action();
            }
            finally
            {
                _ownPlayerChanges--;
            }
        }

        public void AttachJoin(CardModel card, YargProfile profile, InputDevice live, InputDevice joinDevice)
        {
            var player = AttachPlayer(profile, live);
            Debug.Assert(player != null, "A profile checked with CanTakeProfile must be free once its holder left.");
            if (live == null)
            {
                player.DeviceInfo.RememberDropped(joinDevice);
            }

            card.BeginJoin(player, joinDevice);
        }

        private CardModel StartJoin(YargProfile profile, InputDevice device)
        {
            var player = AttachPlayer(profile, device);
            return player == null ? null : new CardModel(player, device);
        }

        private YargPlayer AttachPlayer(YargProfile profile, InputDevice joinDevice)
        {
            var player = CreatePlayer(profile, resolveDevices: joinDevice == null);
            if (player == null)
            {
                return null;
            }

            if (joinDevice == null || PlayerContainer.IsControllerTaken(joinDevice))
            {
                return player;
            }

            var deviceInfo = player.DeviceInfo;
            player.DisableInputs();
            if (deviceInfo.MatchesController(joinDevice))
            {
                deviceInfo.AddController(joinDevice);
            }
            else
            {
                deviceInfo.AddSessionController(joinDevice);
            }

            deviceInfo.ResolveMicrophones();
            player.EnableInputs();
            return player;
        }

        private YargPlayer CreatePlayer(YargProfile profile, bool resolveDevices)
        {
            YargPlayer player = null;
            SuppressOwnPlayerChanges(() =>
                player = PlayerContainer.CreatePlayerFromProfile(profile, resolveDevices));
            return player;
        }

        private static InputDevice EffectiveJoinDevice(CardModel card, InputDevice live) =>
            live ?? card.JoinDevice;
    }
}
