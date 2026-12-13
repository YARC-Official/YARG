using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using YARG.Core;
using YARG.Core.Logging;

namespace YARG.Career
{
    public enum CareerIssueType
    {
        // Its fan, star or completion requirement is more than the shows that can open before it can ever
        // give.
        UnreachableShow,

        // A fan-count show needs fans, but no show that can open before it has a song that earns any.
        NoFanSongs,

        // The two songs share progress.
        DuplicateSongId,

        DuplicateShowId,

        // Gameplay does not support it: the show is played song by song.
        TourSetlistUnsupported,

        // Below 100 (scores below 100% speed are never saved) or above 5000. Value: the speed.
        SongSpeedOutOfRange,

        // Below 1 or above the number of set songs. Value: the size; Available: the set songs.
        SetlistSizeOutOfRange,

        // The show is not a full set, or has no EncoreMinStars of at most 5.
        EncoreNeverPlayed,

        // Set on a show without encore songs, or outside 0..5. Value: the bar.
        EncoreBarInvalid,
    }

    /// <summary>
    /// The numbers are raw, so the log and the preset editor can word the issue their own way.
    /// </summary>
    public sealed class CareerIssue
    {
        public CareerIssueType Type;
        public int ShowIndex;
        // -1 for issues of the show itself.
        public int SongIndex = -1;

        // UnreachableShow: what the show needs and the most it can get. NoFanSongs: Required only.
        public UnlockType UnlockType;
        public int Required;
        public int Available;

        public float Value;

        /// <summary>English, for the log.</summary>
        public string Describe(TourPreset tour)
        {
            var show = tour?.Shows != null && ShowIndex >= 0 && ShowIndex < tour.Shows.Count
                ? tour.Shows[ShowIndex]
                : null;
            var where = $"show {ShowIndex + 1} '{show?.Name}'" + (SongIndex >= 0 ? $", song {SongIndex + 1}" : "");

            return Type switch
            {
                CareerIssueType.UnreachableShow => UnlockType switch
                {
                    UnlockType.FanCount => $"{where} needs {Required:N0} fans, but the shows that can open before it " +
                        $"give at most {Available:N0} (gold stars on Expert). It can never open.",
                    UnlockType.StarCount => $"{where} needs {Required:N0} stars, but the regular shows before it " +
                        $"that can open hold at most {Available:N0}. It can never open.",
                    _ => $"{where} needs {Required:N0} completed songs, but the regular shows before it that can " +
                        $"open hold only {Available:N0}. It can never open.",
                },
                CareerIssueType.NoFanSongs => $"{where} needs {Required:N0} fans, but no show that can open before " +
                    "it has a song that earns fans. It can never open.",
                CareerIssueType.DuplicateSongId => $"{where} uses a career song Id that an earlier song already " +
                    "uses, so the two share their progress.",
                CareerIssueType.DuplicateShowId => $"{where} uses a show Id that an earlier show already uses.",
                CareerIssueType.TourSetlistUnsupported => $"{where}: CompletionMode TourSetlist is not " +
                    "supported yet; its songs are played one by one.",
                CareerIssueType.SongSpeedOutOfRange => $"{where}: MinSongSpeed {Value.ToString(CultureInfo.InvariantCulture)} " +
                    "is outside 100..5000 (below 100% no score is saved, so no song could count).",
                CareerIssueType.SetlistSizeOutOfRange => $"{where}: SetlistSize {Value.ToString(CultureInfo.InvariantCulture)} " +
                    $"is outside 1..{Available} (the songs of its set, encores not counted).",
                CareerIssueType.EncoreNeverPlayed => $"{where} is an encore that can never be played: its show needs " +
                    "CompletionMode ShowSetlist and an EncoreMinStars from 0 to 5.",
                CareerIssueType.EncoreBarInvalid => $"{where}: EncoreMinStars {Value.ToString(CultureInfo.InvariantCulture)} " +
                    "needs encore songs (IsEncore) and a value from 0 to 5.",
                _ => $"{where}: {Type}",
            };
        }
    }

    /// <summary>
    /// Cheap checks for tour content mistakes. Warnings only: nothing here stops a tour from loading or
    /// being played.
    /// </summary>
    public static class CareerValidation
    {
        public static List<CareerIssue> Validate(TourPreset tour)
        {
            var issues = new List<CareerIssue>();
            if (tour?.Shows is null || tour.Shows.Count == 0)
            {
                return issues;
            }

            CheckReachability(tour, issues);
            CheckContent(tour, issues);

            return issues
                .OrderBy(issue => issue.ShowIndex)
                .ThenBy(issue => issue.SongIndex)
                .ToList();
        }

        /// <summary>
        /// Opens shows the way <see cref="CareerEvaluation"/> does, with every song of every open show at
        /// its best possible result, until nothing more opens. Shows still closed then can never open.
        /// </summary>
        private static void CheckReachability(TourPreset tour, List<CareerIssue> issues)
        {
            var shows = tour.Shows;
            var open = new bool[shows.Count];
            open[0] = true;

            int OpenFans() => CareerFans.Total(
                Enumerable.Range(0, shows.Count).Where(i => open[i]).Select(i => MaxShowFans(shows[i])));

            bool changed;
            do
            {
                changed = false;
                var fans = OpenFans();
                for (var i = 1; i < shows.Count; i++)
                {
                    if (!open[i] && Requirement(shows, open, i, fans).met)
                    {
                        open[i] = true;
                        changed = true;
                    }
                }
            } while (changed);

            var finalFans = OpenFans();
            for (var i = 1; i < shows.Count; i++)
            {
                if (open[i])
                {
                    continue;
                }

                var (_, available) = Requirement(shows, open, i, finalFans);
                var type = shows[i].UnlockType == UnlockType.FanCount && available == 0
                    ? CareerIssueType.NoFanSongs
                    : CareerIssueType.UnreachableShow;
                issues.Add(new CareerIssue
                {
                    Type = type,
                    ShowIndex = i,
                    UnlockType = shows[i].UnlockType,
                    Required = shows[i].UnlockCriteria,
                    Available = available,
                });
            }
        }

        /// <summary>Whether the show opens, and the most its unlock type can count.</summary>
        private static (bool met, int available) Requirement(IReadOnlyList<TourShow> shows, bool[] open, int index,
            int fans)
        {
            var show = shows[index];
            if (show.UnlockType == UnlockType.FanCount)
            {
                return (fans >= show.UnlockCriteria, fans);
            }

            // Star and completion shows count the regular shows before them (bonus shows do not count), and
            // stay locked if there is none (see CareerEvaluation).
            var anyRegularBefore = false;
            var available = 0;
            for (var i = 0; i < index; i++)
            {
                if (shows[i].IsBonus)
                {
                    continue;
                }

                anyRegularBefore = true;
                if (open[i])
                {
                    var songs = shows[i].Songs?.Count(song => CareerSetlists.CanBePlayed(shows[i], song)) ?? 0;
                    available += show.UnlockType == UnlockType.StarCount ? songs * 5 : songs;
                }
            }

            return (anyRegularBefore && available >= show.UnlockCriteria, available);
        }

        /// <summary>
        /// Gold on every song, on Expert. A song without a known rating counts as the hardest, so a show is
        /// only reported as out of reach when no library could open it.
        /// </summary>
        public static int MaxShowFans(TourShow show)
        {
            if (show.Songs is null)
            {
                return 0;
            }

            // An encore that can never be played earns nothing.
            return CareerFans.Total(show.Songs.Where(song => CareerSetlists.CanBePlayed(show, song)).Select(song =>
                Math.Max(0, CareerFans.TopSongFans(show, song, unratedAsHardest: true))));
        }

        private static void CheckContent(TourPreset tour, List<CareerIssue> issues)
        {
            var showIds = new HashSet<Guid>();
            var songIds = new HashSet<Guid>();

            for (var showIndex = 0; showIndex < tour.Shows.Count; showIndex++)
            {
                var show = tour.Shows[showIndex];

                if (show.Id != Guid.Empty && !showIds.Add(show.Id))
                {
                    issues.Add(new CareerIssue { Type = CareerIssueType.DuplicateShowId, ShowIndex = showIndex });
                }

                if (show.CompletionMode == CareerCompletionMode.TourSetlist)
                {
                    issues.Add(new CareerIssue { Type = CareerIssueType.TourSetlistUnsupported, ShowIndex = showIndex });
                }

                CheckSetlist(show, showIndex, issues);

                if (show.Songs is null)
                {
                    continue;
                }

                for (var songIndex = 0; songIndex < show.Songs.Length; songIndex++)
                {
                    var song = show.Songs[songIndex];
                    if (song is null)
                    {
                        continue;
                    }

                    if (song.Id != Guid.Empty && !songIds.Add(song.Id))
                    {
                        issues.Add(new CareerIssue
                        {
                            Type = CareerIssueType.DuplicateSongId,
                            ShowIndex = showIndex,
                            SongIndex = songIndex,
                        });
                    }
                }
            }
        }

        /// <summary>Show rules, make-your-own-setlist size and encores.</summary>
        private static void CheckSetlist(TourShow show, int showIndex, List<CareerIssue> issues)
        {
            if (show.MinSongSpeed is { } speed && speed is < 100 or > 5000)
            {
                issues.Add(new CareerIssue { Type = CareerIssueType.SongSpeedOutOfRange, ShowIndex = showIndex, Value = speed });
            }

            var setSongs = CareerSetlists.SetSongIndexes(show).Count;
            if (show.SetlistSize is { } size && (size < 1 || size > setSongs))
            {
                issues.Add(new CareerIssue
                {
                    Type = CareerIssueType.SetlistSizeOutOfRange,
                    ShowIndex = showIndex,
                    Value = size,
                    Available = setSongs,
                });
            }

            var encores = CareerSetlists.EncoreSongIndexes(show);
            if (show.EncoreMinStars is { } bar && (encores.Count == 0 || bar < 0f || bar > 5f))
            {
                issues.Add(new CareerIssue { Type = CareerIssueType.EncoreBarInvalid, ShowIndex = showIndex, Value = bar });
            }

            if (!CareerSetlists.HasEncore(show))
            {
                foreach (var songIndex in encores)
                {
                    issues.Add(new CareerIssue { Type = CareerIssueType.EncoreNeverPlayed, ShowIndex = showIndex, SongIndex = songIndex });
                }
            }
        }
    }

    /// <summary>Writes the warnings to the log, where a tour's author sees them.</summary>
    public static class CareerValidationLog
    {
        public static void LogAll(IEnumerable<TourPreset> tours)
        {
            foreach (var tour in tours)
            {
                Log(tour);
            }
        }

        public static int Log(TourPreset tour)
        {
            List<CareerIssue> issues;
            try
            {
                issues = CareerValidation.Validate(tour);
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, $"Career validation failed for '{tour?.Name}'.");
                return 0;
            }

            foreach (var issue in issues)
            {
                YargLogger.LogFormatWarning<string, string>("Career '{0}': {1}", tour.Name, issue.Describe(tour));
            }

            return issues.Count;
        }
    }
}
