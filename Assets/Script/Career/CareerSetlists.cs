using System;
using System.Collections.Generic;
using System.Linq;

namespace YARG.Career
{
    /// <summary>
    /// The setlist rules of a show: its set, its picks, its encore and its hidden songs. The show itself is
    /// run by <c>CareerFullSet</c>.
    /// </summary>
    public static class CareerSetlists
    {
        private const float STARS_EPSILON = 0.0001f;

        /// <summary>
        /// <see cref="CareerCompletionMode.TourSetlist"/> is not supported: such shows are played song by song.
        /// </summary>
        public static bool IsFullSet(TourShow show)
        {
            // A show with user picks is played song by song: its picks are chosen as they are played.
            return show?.CompletionMode == CareerCompletionMode.ShowSetlist && !(show.UserPicks > 0);
        }

        public static bool IsEncore(CareerSong song) => song?.IsEncore == true;

        /// <summary>Every song except encores.</summary>
        public static List<int> SetSongIndexes(TourShow show)
        {
            var songs = show?.Songs ?? Array.Empty<CareerSong>();
            return Enumerable.Range(0, songs.Length).Where(i => songs[i] is not null && !songs[i].IsEncore).ToList();
        }

        public static List<int> EncoreSongIndexes(TourShow show)
        {
            var songs = show?.Songs ?? Array.Empty<CareerSong>();
            return Enumerable.Range(0, songs.Length).Where(i => songs[i] is not null && songs[i].IsEncore).ToList();
        }

        public static List<int> ShowSongIndexes(TourShow show)
        {
            return SetSongIndexes(show);
        }

        /// <summary>Null if the picks are not valid (<see cref="ValidPicks"/>).</summary>
        public static List<int> ShowSongIndexes(TourShow show, IReadOnlyCollection<int> picks)
        {
            return ValidPicks(show, picks) ? SetSongIndexes(show).Where(picks.Contains).ToList() : null;
        }

        /// <summary><see cref="TourShow.SetlistSize"/> (at most the set), or the whole set.</summary>
        public static int RequiredSongs(TourShow show)
        {
            var set = SetSongIndexes(show).Count;
            return show?.SetlistSize is { } size && size >= 1 ? Math.Min(size, set) : set;
        }

        /// <summary>Make your own setlist: the players pick fewer songs than the set has.</summary>
        public static bool PicksSongs(TourShow show)
        {
            return RequiredSongs(show) < SetSongIndexes(show).Count;
        }

        /// <summary>Exactly <see cref="RequiredSongs"/> different songs of the set.</summary>
        public static bool ValidPicks(TourShow show, IReadOnlyCollection<int> picks)
        {
            if (picks is null)
            {
                return false;
            }

            var set = SetSongIndexes(show);
            return picks.Count == RequiredSongs(show) && picks.Distinct().Count() == picks.Count &&
                picks.All(set.Contains);
        }

        /// <summary>
        /// At least <see cref="RequiredSongs"/> songs of the set are completed; encores never count.
        /// </summary>
        public static bool IsComplete(TourShow show, Func<int, bool> songCompleted)
        {
            var required = RequiredSongs(show);
            return required > 0 && SetSongIndexes(show).Count(songCompleted) >= required;
        }

        /// <summary>A full set with encore songs and a bar of at most 5 stars.</summary>
        public static bool HasEncore(TourShow show)
        {
            return IsFullSet(show) && show.EncoreMinStars is { } bar && bar <= 5f + STARS_EPSILON &&
                EncoreSongIndexes(show).Count > 0;
        }

        /// <summary>
        /// The average stars of the set's songs reach the show's bar. A song without a result counts as 0,
        /// gold as 5.
        /// </summary>
        public static bool EncoreEarned(TourShow show, IReadOnlyCollection<int> setStars)
        {
            if (!HasEncore(show) || setStars is null || setStars.Count == 0)
            {
                return false;
            }

            return setStars.Average(stars => Math.Clamp(stars, 0, 5)) >= show.EncoreMinStars.Value - STARS_EPSILON;
        }

        /// <summary>An encore can only be played if its show's encore can be earned.</summary>
        public static bool CanBePlayed(TourShow show, CareerSong song)
        {
            return song is not null && (!song.IsEncore || HasEncore(show));
        }

        /// <summary>A mystery setlist's song or an encore, not yet completed in this save.</summary>
        public static bool IsHidden(TourShow show, CareerSong song, bool completed)
        {
            return !completed && (show?.Mystery == true || song?.IsEncore == true);
        }
    }
}
