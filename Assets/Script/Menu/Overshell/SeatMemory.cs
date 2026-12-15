using System.Collections.Generic;
using UnityEngine;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Each player's last seat, kept in process memory so reopening the Overshell puts them back
    /// where they were. Static because the strip view is rebuilt per menu scene; forgotten when a
    /// player leaves the game externally. Memory-only, never persisted.
    /// </summary>
    internal static class SeatMemory
    {
        private static readonly Dictionary<YargPlayer, int> _savedSeats = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            _savedSeats.Clear();
        }

        public static bool TryRememberedSeat(YargPlayer player, out int seatIndex)
        {
            seatIndex = -1;
            return player != null && _savedSeats.TryGetValue(
                key: player,
                value: out seatIndex);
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

        public static void Clear() => _savedSeats.Clear();
    }
}
