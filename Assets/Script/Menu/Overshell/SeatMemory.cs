using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using YARG.Core.Audio;
using YARG.Core.Game;
using YARG.Input.Serialization;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// A profile that dropped out this session and the seat it left, so a player rejoining without a
    /// controller goes back where they sat.
    /// </summary>
    internal sealed class DroppedProfile
    {
        public readonly YargProfile Profile;
        public readonly int Seat;

        public DroppedProfile(YargProfile profile, int seat)
        {
            Profile = profile;
            Seat = seat;
        }
    }

    /// <summary>
    /// Each player's last seat, so reopening the Overshell puts them back where they were, each
    /// profile's latest drop-out, so rejoining can restore the seat, each controller's home seat, so
    /// it comes back to the same place whoever picks it up, and the mics each profile picked up by
    /// tapping in the Overshell, so leaving the profile hands them back. A controller that reconnects
    /// as a new device takes over the home of a matching unplugged one. Seated players have a home too,
    /// so those without a controller keep their place in the order. Static
    /// because the strip view is rebuilt per menu scene; a seat is forgotten when a player leaves the
    /// game externally. Memory-only, never persisted.
    /// </summary>
    internal static class SeatMemory
    {
        private static readonly Dictionary<YargPlayer, int> _savedSeats = new();
        private static readonly List<DroppedProfile> _dropOutsOldestFirst = new();
        private static readonly Dictionary<InputDevice, int> _controllerHomes = new();
        private static readonly Dictionary<YargPlayer, int> _playerHomes = new();
        private static readonly Dictionary<YargProfile, HashSet<MicId>> _tappedMics = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _savedSeats.Clear();
            _dropOutsOldestFirst.Clear();
            _controllerHomes.Clear();
            _playerHomes.Clear();
            HasOutgrownFixedSeats = false;
            _tappedMics.Clear();
        }

        public static bool HasOutgrownFixedSeats { get; private set; }

        public static IReadOnlyCollection<int> ControllerHomes => _controllerHomes.Values;

        public static void OutgrowFixedSeats() => HasOutgrownFixedSeats = true;

        public static int? HomeOf(InputDevice controller) =>
            _controllerHomes.TryGetValue(KnownDeviceFor(controller), out int seat) ? seat : null;

        public static int? HomeOf(YargPlayer player)
        {
            int? controllerHome = player.DeviceInfo.Controllers.Select(HomeOf).FirstOrDefault(home => home.HasValue);
            return controllerHome ?? (_playerHomes.TryGetValue(player, out int seat) ? seat : null);
        }

        public static void SetHome(InputDevice controller, int seat)
        {
            _controllerHomes.Remove(KnownDeviceFor(controller));
            _controllerHomes[controller] = seat;
        }

        public static void SetHome(YargPlayer player, int seat)
        {
            _playerHomes[player] = seat;
            foreach (var controller in player.DeviceInfo.Controllers)
            {
                SetHome(controller, seat);
            }
        }

        public static void GiveHome(YargPlayer player, int home)
        {
            _playerHomes[player] = home;
            foreach (var controller in player.DeviceInfo.Controllers)
            {
                SetHome(controller, HomeOf(controller) ?? home);
            }
        }

        public static int MakeLastHome() =>
            _controllerHomes.Values.Concat(_playerHomes.Values).DefaultIfEmpty(-1).Max() + 1;

        public static int MakeHomeBefore(int nextHome)
        {
            MakeRoomAt(_controllerHomes, nextHome);
            MakeRoomAt(_playerHomes, nextHome);
            for (int i = 0; i < _dropOutsOldestFirst.Count; i++)
            {
                var dropOut = _dropOutsOldestFirst[i];
                if (dropOut.Seat >= nextHome)
                {
                    _dropOutsOldestFirst[i] = new DroppedProfile(dropOut.Profile, dropOut.Seat + 1);
                }
            }

            return nextHome;
        }

        public static void ReorderHomes(IReadOnlyList<YargPlayer> playersInOrder)
        {
            var knownHomes = playersInOrder.Select(HomeOf).OfType<int>().OrderBy(home => home).ToList();
            bool everyoneHasHome = knownHomes.Count == playersInOrder.Count;
            for (int i = 0; i < playersInOrder.Count; i++)
            {
                SetHome(playersInOrder[i], everyoneHasHome ? knownHomes[i] : i);
            }
        }

        public static bool TryRememberedSeat(YargPlayer player, out int seatIndex)
        {
            seatIndex = -1;
            return player != null && _savedSeats.TryGetValue(key: player, value: out seatIndex);
        }

        public static void Remember(YargPlayer player, int seatIndex)
        {
            if (player != null)
            {
                _savedSeats[player] = seatIndex;
            }
        }

        public static void Forget(YargPlayer player)
        {
            if (player != null)
            {
                _savedSeats.Remove(player);
                _playerHomes.Remove(player);
            }
        }

        public static void ClearSeats() => _savedSeats.Clear();

        public static DroppedProfile DropOutOf(YargProfile profile) =>
            _dropOutsOldestFirst.FirstOrDefault(dropOut => dropOut.Profile == profile);

        public static void RememberDropOut(DroppedProfile dropOut)
        {
            _dropOutsOldestFirst.RemoveAll(earlier => earlier.Profile == dropOut.Profile);
            _dropOutsOldestFirst.Add(dropOut);
        }

        public static void RememberTappedMic(YargProfile profile, MicId mic)
        {
            if (!_tappedMics.TryGetValue(key: profile, value: out var mics))
            {
                mics = new HashSet<MicId>();
                _tappedMics[profile] = mics;
            }

            mics.Add(mic);
        }

        public static void ForgetTappedMic(YargProfile profile, MicId mic)
        {
            if (_tappedMics.TryGetValue(key: profile, value: out var mics))
            {
                mics.Remove(mic);
            }
        }

        public static IReadOnlyCollection<MicId> TakeTappedMics(YargProfile profile)
        {
            if (!_tappedMics.Remove(key: profile, value: out var mics))
            {
                return new MicId[0];
            }

            return mics;
        }

        private static void MakeRoomAt<TOwner>(Dictionary<TOwner, int> homes, int home)
        {
            foreach (var owner in homes.Keys.Where(owner => homes[owner] >= home).ToList())
            {
                homes[owner]++;
            }
        }

        private static InputDevice KnownDeviceFor(InputDevice controller)
        {
            if (_controllerHomes.ContainsKey(controller))
            {
                return controller;
            }

            var serialized = controller.Serialize();
            var unplugged = _controllerHomes.Keys.FirstOrDefault(known => !known.added && serialized.MatchesDevice(known));
            return unplugged ?? controller;
        }
    }
}
