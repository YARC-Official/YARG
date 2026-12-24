using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core.Chart;
using YARG.Gameplay.Player;

namespace YARG.Gameplay
{
    /// <summary>
    /// Finds where "Skip to Playtime" jumps to: a few measures before the earliest first note
    /// of any active player. Every active player's part starts after that point, so no engine
    /// has a note in the skipped span. Returns null when there is no such point or too little
    /// intro is left to be worth skipping.
    /// </summary>
    public static class PlaytimeSkip
    {
        private const int    LEAD_IN_MEASURES = 2;
        private const double MIN_SKIP_SECONDS = 5.0;

        public static double? FindTarget(SyncTrack syncTrack, IEnumerable<BasePlayer> players, double songTime)
        {
            var firstNoteTimes = players
                .Where(player => player.IsActive && player.FirstNoteTime.HasValue)
                .Select(player => player.FirstNoteTime.Value)
                .ToList();

            if (firstNoteTimes.Count == 0)
            {
                return null;
            }

            double target = LeadInStart(syncTrack, firstNoteTimes.Min());
            return target - songTime >= MIN_SKIP_SECONDS ? target : (double?) null;
        }

        private static double LeadInStart(SyncTrack syncTrack, double firstNoteTime)
        {
            var measures = syncTrack.Beatlines
                .Where(beatline => beatline.Type == BeatlineType.Measure)
                .ToList();

            int downbeatIndex = measures.FindLastIndex(measure => measure.Time <= firstNoteTime);
            if (downbeatIndex < 0)
            {
                return 0;
            }

            int startIndex = Math.Max(0, downbeatIndex - LEAD_IN_MEASURES);
            return measures[startIndex].Time;
        }
    }
}
