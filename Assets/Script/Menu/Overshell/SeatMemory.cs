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
    /// A profile that dropped out this session: the seat it left and the controllers it was using,
    /// so a rejoin can guess who picked a controller up and put them back where they sat.
    /// </summary>
    internal sealed class DroppedProfile
    {
        public readonly YargProfile Profile;
        public readonly int Seat;
        private readonly IReadOnlyList<SerializedInputDevice> _controllers;

        public DroppedProfile(YargProfile profile, int seat, IReadOnlyList<SerializedInputDevice> controllers)
        {
            Profile = profile;
            Seat = seat;
            _controllers = controllers;
        }

        public bool UsedController(InputDevice device) =>
            _controllers.Any(controller => controller.MatchesDevice(device));
    }

    /// <summary>
    /// Each player's last seat, so reopening the Overshell puts them back where they were, each
    /// profile's latest drop-out, so rejoining can guess the profile and seat, and the mics each
    /// profile picked up by tapping in the Overshell, so leaving the profile hands them back. Static
    /// because the strip view is rebuilt per menu scene; a seat is forgotten when a player leaves the
    /// game externally. Memory-only, never persisted.
    /// </summary>
    internal static class SeatMemory
    {
        private static readonly Dictionary<YargPlayer, int> _savedSeats = new();
        private static readonly List<DroppedProfile> _dropOutsOldestFirst = new();
        private static readonly Dictionary<YargProfile, HashSet<MicId>> _tappedMics = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _savedSeats.Clear();
            _dropOutsOldestFirst.Clear();
            _tappedMics.Clear();
        }

        public static IEnumerable<DroppedProfile> DropOutsNewestFirst => Enumerable.Reverse(_dropOutsOldestFirst);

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
    }
}
