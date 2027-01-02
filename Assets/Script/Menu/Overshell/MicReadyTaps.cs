using System.Collections.Generic;
using System.Linq;

namespace YARG.Menu.Overshell
{
    internal sealed class MicReadyTaps
    {
        private const float TAP_ABOVE_NOISE_DB = 20f;
        private const float LOUDER_MIC_WAIT_SECONDS = 0.05f;
        private const float LONGEST_TAP_SECONDS = 0.17f;
        private const float TAP_FADE_DB = 3f;
        private const float NEXT_TAP_WAIT_SECONDS = 0.5f;

        private readonly Band _band;
        private readonly Dictionary<MicLevel, double> _tapHeardAt = new();
        private readonly Dictionary<MicLevel, double> _nextTapAllowedAt = new();
        private double _now;

        public MicReadyTaps(Band band)
        {
            _band = band;
        }

        public void Reset()
        {
            _tapHeardAt.Clear();
            _nextTapAllowedAt.Clear();
        }

        public void Update(IReadOnlyList<MicLevel> levels, float loudest, float deltaSeconds)
        {
            _now += deltaSeconds;
            foreach (var level in levels.ToList())
            {
                if (IsReadyTap(level, loudest) && !IsIgnoringTaps(level))
                {
                    _tapHeardAt.TryAdd(level, _now);
                }

                if (!HasPassedSinceTap(level, LOUDER_MIC_WAIT_SECONDS))
                {
                    continue;
                }

                bool isTap = HasFaded(level);
                bool isTooLongForTap = HasPassedSinceTap(level, LONGEST_TAP_SECONDS);
                if (!isTap && !isTooLongForTap)
                {
                    continue;
                }

                _tapHeardAt.Remove(level);
                if (isTap && IsLoudestOnDevice(level, levels))
                {
                    ToggleReady(level, levels);
                }
            }
        }

        private static bool IsReadyTap(MicLevel level, float loudest) =>
            MicMetering.IsLoudEnough(level, loudest) && level.DecibelsAboveNoise >= TAP_ABOVE_NOISE_DB;

        private bool IsIgnoringTaps(MicLevel level) =>
            _nextTapAllowedAt.TryGetValue(level, out double allowedAt) && _now < allowedAt;

        private bool HasPassedSinceTap(MicLevel level, float seconds) =>
            _tapHeardAt.TryGetValue(level, out double heardAt) && _now >= heardAt + seconds;

        private static bool HasFaded(MicLevel level) =>
            level.RecentPeak - level.Decibels >= TAP_FADE_DB;

        private static bool IsLoudestOnDevice(MicLevel tapped, IReadOnlyList<MicLevel> levels) =>
            levels.All(other => !IsOnSameDevice(other, tapped) || other.RecentPeak <= tapped.RecentPeak);

        private static bool IsOnSameDevice(MicLevel first, MicLevel second) =>
            MicMetering.IsSameDevice(first.Device.Id, second.Device.Id);

        private void ToggleReady(MicLevel tapped, IReadOnlyList<MicLevel> levels)
        {
            var holder = _band.Seating.CardsInSeatOrder
                .FirstOrDefault(card => MicMetering.IsHeldBy(card.Player, tapped.Device));
            bool canToggle = holder != null && _band.CanClickCards && _band.CanToggleReadyWithMic(holder);
            if (!canToggle)
            {
                return;
            }

            foreach (var level in levels)
            {
                bool isSameHolder = MicMetering.IsHeldBy(holder.Player, level.Device);
                if (isSameHolder || IsOnSameDevice(level, tapped))
                {
                    IgnoreTapsForNow(level);
                }
            }

            holder.Pick(RowPick.READY, stepDirection: 0, toggleOn: false);
        }

        private void IgnoreTapsForNow(MicLevel level)
        {
            _tapHeardAt.Remove(level);
            _nextTapAllowedAt[level] = _now + NEXT_TAP_WAIT_SECONDS;
        }
    }
}
