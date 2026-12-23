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
    /// A profile that dropped out this session: the home it had, so a player who rejoins without a
    /// controller goes back to their place, and the controllers it used, so whoever picks one up is
    /// offered that profile first.
    /// </summary>
    internal sealed class DroppedProfile
    {
        public readonly YargProfile Profile;
        public readonly int Home;
        private readonly IReadOnlyList<SerializedInputDevice> _controllers;

        public DroppedProfile(YargProfile profile, int home, IReadOnlyList<SerializedInputDevice> controllers)
        {
            Profile = profile;
            Home = home;
            _controllers = controllers;
        }

        public bool UsedController(InputDevice device) =>
            _controllers.Any(controller => controller.MatchesDevice(device));

        public DroppedProfile MovedTo(int home) => new(Profile, home, _controllers);
    }

    /// <summary>
    /// What the overshell remembers until the game closes. It is static because the overshell is
    /// rebuilt for every menu scene. Nothing here is saved to disk.
    /// <list type="bullet">
    /// <item>Where each player last sat, so reopening the overshell puts them back.</item>
    /// <item>The home of each controller, so it returns to the same place whoever picks it up. A
    /// controller that is unplugged and plugged back in keeps its home.</item>
    /// <item>The home of each seated player, for those without a controller.</item>
    /// <item>The home and controllers each profile had when it dropped out.</item>
    /// <item>The mics each profile picked up by tapping, so they can be handed back.</item>
    /// </list>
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
            _controllerHomes.TryGetValue(KnownDeviceFor(controller), out int home) ? home : null;

        public static int? HomeOf(YargPlayer player)
        {
            int? controllerHome = player.DeviceInfo.Controllers.Select(HomeOf).FirstOrDefault(home => home.HasValue);
            if (controllerHome.HasValue)
            {
                return controllerHome;
            }

            return _playerHomes.TryGetValue(player, out int playerHome) ? playerHome : null;
        }

        public static void SetHome(InputDevice controller, int home)
        {
            _controllerHomes.Remove(KnownDeviceFor(controller));
            _controllerHomes[controller] = home;
        }

        public static void SetHome(YargPlayer player, int home)
        {
            _playerHomes[player] = home;
            foreach (var controller in player.DeviceInfo.Controllers)
            {
                SetHome(controller, home);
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
            MakeRoomInDropOutsAt(nextHome);
            return nextHome;
        }

        public static void ReorderHomes(IReadOnlyList<YargPlayer> playersInOrder)
        {
            var knownHomes = playersInOrder.Select(HomeOf).OfType<int>().OrderBy(home => home).ToList();
            bool everyoneHasHome = knownHomes.Count == playersInOrder.Count;
            var homes = everyoneHasHome ? knownHomes : Enumerable.Range(0, playersInOrder.Count).ToList();
            for (int i = 0; i < playersInOrder.Count; i++)
            {
                SetHome(playersInOrder[i], homes[i]);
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

        public static IEnumerable<DroppedProfile> DropOutsNewestFirst => Enumerable.Reverse(_dropOutsOldestFirst);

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
            var ownersToShift = homes.Keys.Where(owner => homes[owner] >= home).ToList();
            foreach (var owner in ownersToShift)
            {
                homes[owner]++;
            }
        }

        private static void MakeRoomInDropOutsAt(int home)
        {
            for (int i = 0; i < _dropOutsOldestFirst.Count; i++)
            {
                var dropOut = _dropOutsOldestFirst[i];
                if (dropOut.Home >= home)
                {
                    _dropOutsOldestFirst[i] = dropOut.MovedTo(dropOut.Home + 1);
                }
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
