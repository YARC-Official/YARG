using System;
using System.Collections.Generic;
using System.Linq;

namespace YARG.Career
{
    /// <summary>
    /// Setlist rules of a show: whether it is played as a show (a show with
    /// <see cref="CareerCompletionMode.ShowSetlist"/>), which songs make up its set, how many completions
    /// finish the show (make your own setlist, <see cref="TourShow.SetlistSize"/>), when the encore is earned
    /// (<see cref="TourShow.EncoreMinStars"/>, <see cref="CareerSong.IsEncore"/>) and which songs stay hidden
    /// (<see cref="TourShow.Mystery"/>). Pure (no UnityEngine), covered by Tests/YARG.Career.Tests; the show
    /// itself is run by <c>CareerFullSet</c>.
    /// </summary>
    public static class CareerSetlists
    {
        private const float STARS_EPSILON = 0.0001f;

        /// <summary>
        /// The show is played as one full set through the setlist. <see cref="CareerCompletionMode.TourSetlist"/>
        /// is not supported: such shows are played song by song (CareerValidation warns about it).
        /// </summary>
        public static bool IsFullSet(TourShow show)
        {
            // A show with user picks is played song by song: its picks are chosen as they are played.
            return show?.CompletionMode == CareerCompletionMode.ShowSetlist && !(show.UserPicks > 0);
        }

        public static bool IsEncore(CareerSong song) => song?.IsEncore == true;

        /// <summary>The indexes of the show's set: every song except encores, in list order.</summary>
        public static List<int> SetSongIndexes(TourShow show)
        {
            var songs = show?.Songs ?? Array.Empty<CareerSong>();
            return Enumerable.Range(0, songs.Length).Where(i => songs[i] is not null && !songs[i].IsEncore).ToList();
        }

        /// <summary>The indexes of the show's encore songs, in list order.</summary>
        public static List<int> EncoreSongIndexes(TourShow show)
        {
            var songs = show?.Songs ?? Array.Empty<CareerSong>();
            return Enumerable.Range(0, songs.Length).Where(i => songs[i] is not null && songs[i].IsEncore).ToList();
        }

        /// <summary>
        /// The songs a full show plays, in order: the whole set. (With <see cref="PicksSongs"/>, the players'
        /// picks instead, see <see cref="ShowSongIndexes(TourShow, IReadOnlyCollection{int})"/>.)
        /// </summary>
        public static List<int> ShowSongIndexes(TourShow show)
        {
            return SetSongIndexes(show);
        }

        /// <summary>
        /// The songs a show of the players' picks plays: the picked songs of the set, in list order. Null if
        /// the picks are not a valid choice (<see cref="ValidPicks"/>).
        /// </summary>
        public static List<int> ShowSongIndexes(TourShow show, IReadOnlyCollection<int> picks)
        {
            return ValidPicks(show, picks) ? SetSongIndexes(show).Where(picks.Contains).ToList() : null;
        }

        /// <summary>
        /// How many of the set's songs must be completed for the show to be complete:
        /// <see cref="TourShow.SetlistSize"/> (at most the set), or the whole set.
        /// </summary>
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
        /// The show is complete: at least <see cref="RequiredSongs"/> songs of its set are completed (encores
        /// never count towards it).
        /// </summary>
        public static bool IsComplete(TourShow show, Func<int, bool> songCompleted)
        {
            var required = RequiredSongs(show);
            return required > 0 && SetSongIndexes(show).Count(songCompleted) >= required;
        }

        /// <summary>
        /// The show has an encore that can be earned: it is played as a show, has encore songs and a bar of
        /// at most 5 stars.
        /// </summary>
        public static bool HasEncore(TourShow show)
        {
            return IsFullSet(show) && show.EncoreMinStars is { } bar && bar <= 5f + STARS_EPSILON &&
                EncoreSongIndexes(show).Count > 0;
        }

        /// <summary>
        /// The encore is earned: the average of the stars of the show's set songs (a song left without a
        /// result counts as 0; gold counts as 5) reaches the show's bar.
        /// </summary>
        public static bool EncoreEarned(TourShow show, IReadOnlyCollection<int> setStars)
        {
            if (!HasEncore(show) || setStars is null || setStars.Count == 0)
            {
                return false;
            }

            return setStars.Average(stars => Math.Clamp(stars, 0, 5)) >= show.EncoreMinStars.Value - STARS_EPSILON;
        }

        /// <summary>
        /// Whether this song can ever be played: every set song can; an encore only if its show's encore can
        /// be earned.
        /// </summary>
        public static bool CanBePlayed(TourShow show, CareerSong song)
        {
            return song is not null && (!song.IsEncore || HasEncore(show));
        }

        /// <summary>
        /// The song's title and artist are hidden: a mystery setlist's song, or an encore, not yet completed in
        /// this save.
        /// </summary>
        public static bool IsHidden(TourShow show, CareerSong song, bool completed)
        {
            return !completed && (show?.Mystery == true || song?.IsEncore == true);
        }
    }
}
