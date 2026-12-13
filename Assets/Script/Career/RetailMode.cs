using System;
using System.Collections.Generic;
using YARG.Core.Logging;
using YARG.Core.Song;
using YARG.Scores;
using YARG.Settings;

namespace YARG.Career
{
    /// <summary>
    /// Retail mode (Settings > Experimental): songs start locked for quickplay and are unlocked by completing
    /// them in a career: a setlist's songs, a song played in place of a bonus show's song, or the "finale"
    /// the players pick once every song of a show has 3 stars.
    ///
    /// Unlocks are not stored: a song is unlocked when the career database holds a completion of it.
    /// </summary>
    public static class RetailMode
    {
        public const int FINALE_MIN_STARS = 3;

        public static bool Enabled => SettingsManager.Settings?.RetailMode.Value ?? false;

        /// <summary>Turns the unlock filter off without leaving retail mode. Not saved.</summary>
        public static bool ShowAllSongs { get; set; }

        public static bool FilterActive => Enabled && !ShowAllSongs;

        public static event Action Changed;

        public static void NotifyChanged()
        {
            ShowAllSongs = false;
            Changed?.Invoke();
        }

        /// <summary>
        /// The finale the score path just recorded, for the score screen. Null if it did not count.
        /// </summary>
        public static CareerFinale LastFinale { get; set; }

        private static HashSet<HashWrapper> _unlocked;

        /// <summary>Read from the database once and kept until <see cref="Invalidate"/>.</summary>
        public static IReadOnlyCollection<HashWrapper> UnlockedSongs => Unlocked();

        public static bool IsUnlocked(SongEntry song)
        {
            return song is not null && Unlocked().Contains(song.Hash);
        }

        public static bool IsVisible(SongEntry song)
        {
            return !FilterActive || IsUnlocked(song);
        }

        public static void Invalidate()
        {
            _unlocked = null;
        }

        private static HashSet<HashWrapper> Unlocked()
        {
            if (_unlocked is not null)
            {
                return _unlocked;
            }

            var unlocked = new HashSet<HashWrapper>();
            try
            {
                var careers = ScoreContainer.Careers;
                if (careers is null)
                {
                    // Not cached: the database is not open yet.
                    return unlocked;
                }

                foreach (var checksum in careers.GetCareerSongChecksums())
                {
                    unlocked.Add(HashWrapper.Create(checksum));
                }
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Retail mode: failed to read the unlocked songs.");
            }

            _unlocked = unlocked;
            return unlocked;
        }
    }
}
