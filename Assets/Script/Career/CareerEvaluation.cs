using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Scores;

namespace YARG.Career
{
    // Computed career progress for a single save: best stars per song, show stars, fans, and unlock
    // state. Evaluated above the database layer from raw rows (CareerProgressSnapshot), never from
    // general score records.
    public class CareerEvaluation
    {
        public class SongResult
        {
            public Guid CareerSongId;
            public int SongIndex;
            public bool Completed;
            public int BestStars;
            // BestStars is 5 for a gold result.
            public bool BestIsGold;
            // From the best result: the one worth the most fans.
            public int Fans;
            // Nothing more to gain on this song: in a fan-gated tour its fans are at their top (gold, on
            // Expert), otherwise what its show's unlock type counts is maxed.
            public bool Done;
            // The completion row whose fans count; 0 if not completed.
            public int CountedCompletionId;
            // Set when the song can no longer improve unlock criteria for its show
            // (e.g. finished for CompletionCount, or 5+ stars for StarCount).
            public bool CriteriaSatisfied;
        }

        public class TourShowResult
        {
            public Guid ShowId;
            public int ShowIndex;
            public bool IsBonus;
            public bool Unlocked;
            public bool Completed;
            // Average of the show's songs' best stars (display value, 0..5 scale)
            public float Stars;
            // Sum of the show's songs' best stars (used for StarCount unlocks)
            public int StarSum;
            // Number of the show's songs that have been completed (used for CompletionCount display)
            public int CompletedSongs;
            public int RemainingToUnlock;
            public int Fans;
            public List<SongResult> Songs = new();
        }

        public int CareerSaveId;
        public List<TourShowResult> ShowResults = new();

        public bool UsesFans;
        // The tour has fan-count unlocks: a song is done at its top fans.
        public bool FanGated;
        // Bonus shows included.
        public int TotalFans;

        public static CareerEvaluation Evaluate(TourPreset tour, CareerProgressSnapshot snapshot)
        {
            var evaluation = new CareerEvaluation
            {
                CareerSaveId = snapshot.CareerSaveId,
                UsesFans = CareerFans.UsesFans(tour),
                FanGated = CareerFans.FanGated(tour),
            };

            // Only the rows of the song last played in a slot count (see CurrentSongRows).
            var rowsBySong = new Dictionary<Guid, List<CareerSongCompletions>>();
            foreach (var completion in snapshot.Completions)
            {
                if (!rowsBySong.TryGetValue(completion.CareerSongId, out var rows))
                {
                    rowsBySong[completion.CareerSongId] = rows = new List<CareerSongCompletions>();
                }

                rows.Add(completion);
            }

            var bestStarsBySong = new Dictionary<Guid, int>();
            var goldSongs = new HashSet<Guid>();
            foreach (var songId in rowsBySong.Keys.ToList())
            {
                var rows = CurrentSongRows(rowsBySong[songId]);
                rowsBySong[songId] = rows;
                bestStarsBySong[songId] = rows.Max(row => row.BandStars);
                if (rows.Any(row => row.IsGold))
                {
                    goldSongs.Add(songId);
                }
            }

            TourShowResult previousRegularShowResult = null;
            var completedCount = 0;
            var starSum = 0;

            for (var showIndex = 0; showIndex < tour.Shows.Count; showIndex++)
            {
                var show = tour.Shows[showIndex];
                var result = new TourShowResult
                {
                    ShowId = show.Id,
                    ShowIndex = showIndex,
                    IsBonus = show.IsBonus,
                };

                for (var songIndex = 0; songIndex < show.Songs.Length; songIndex++)
                {
                    var song = show.Songs[songIndex];
                    var completed = bestStarsBySong.ContainsKey(song.Id);
                    var bestStars = bestStarsBySong.GetValueOrDefault(song.Id);
                    var songResult = new SongResult
                    {
                        CareerSongId = song.Id,
                        SongIndex = songIndex,
                        Completed = completed,
                        BestStars = bestStars,
                        BestIsGold = goldSongs.Contains(song.Id),
                        CriteriaSatisfied =
                            show.UnlockType == UnlockType.CompletionCount && completed ||
                            show.UnlockType == UnlockType.StarCount && bestStars >= 5,
                    };

                    if (songResult.Completed)
                    {
                        ApplyBestFans(songResult, show, song, rowsBySong[song.Id]);
                    }

                    songResult.Done = evaluation.FanGated
                        ? songResult.Completed && songResult.Fans >= CareerFans.TopSongFans(show, song)
                        : show.UnlockType == UnlockType.CompletionCount && songResult.Completed
                            || show.UnlockType == UnlockType.StarCount && songResult.BestStars >= 5;

                    result.Songs.Add(songResult);
                }

                result.Completed = CareerSetlists.IsComplete(show, songIndex => result.Songs[songIndex].Completed);
                result.StarSum = result.Songs.Sum(song => song.BestStars);
                result.Fans = CareerFans.Total(result.Songs.Select(song => song.Fans));
                result.CompletedSongs = result.Songs.Count(song => song.Completed);
                result.Stars = result.Songs.Count == 0 ? 0 : (float) result.StarSum / result.Songs.Count;

                // The first show is always unlocked. Otherwise, the previous *regular* show must meet
                // this show's unlock criteria: bonus shows are excluded from unlocking other shows.
                if (showIndex == 0)
                {
                    result.Unlocked = true;
                }
                else if (show.UnlockType == UnlockType.FanCount)
                {
                    // Needs the save's total fans, so it is decided below, after every show.
                }
                else if (previousRegularShowResult is not null)
                {
                    switch (show.UnlockType)
                    {
                        case UnlockType.CompletionCount:
                        {
                            result.Unlocked = completedCount >= show.UnlockCriteria;

                            result.RemainingToUnlock = Math.Max(0, show.UnlockCriteria - completedCount);
                            break;
                        }
                        case UnlockType.StarCount:
                        {
                            result.Unlocked = starSum >= show.UnlockCriteria;
                            result.RemainingToUnlock = Math.Max(0, show.UnlockCriteria - starSum);
                            break;
                        }
                    }
                }
                else
                {
                    // Only bonus shows precede this one, and bonus shows do not count towards
                    // unlocks, so no progress can reach it. Left locked; the menu reports the full
                    // criteria as still required. Content should not be authored this way.
                    result.RemainingToUnlock = Math.Max(0, show.UnlockCriteria);
                }

                if (!show.IsBonus)
                {
                    completedCount += result.Songs.Count(song => song.Completed);
                    starSum += result.StarSum;
                    previousRegularShowResult = result;
                }

                evaluation.ShowResults.Add(result);
            }

            // Fan-count shows unlock against the save's total fans rather than the shows before them,
            // so several can be open at once and the players pick their path.
            evaluation.TotalFans = CareerFans.Total(evaluation.ShowResults.Select(showResult => showResult.Fans));
            for (var showIndex = 1; showIndex < tour.Shows.Count; showIndex++)
            {
                var show = tour.Shows[showIndex];
                if (show.UnlockType == UnlockType.FanCount)
                {
                    var result = evaluation.ShowResults[showIndex];
                    result.Unlocked = evaluation.TotalFans >= show.UnlockCriteria;
                    result.RemainingToUnlock = Math.Max(0, show.UnlockCriteria - evaluation.TotalFans);
                }
            }

            return evaluation;
        }

        /// <summary>
        /// The rows that count for a career song: those of the song last played in its slot, told apart by
        /// song checksum. A slot normally holds one song; where it holds several (an older save, or a
        /// changed chart), the song last played takes the slot over.
        /// </summary>
        public static List<CareerSongCompletions> CurrentSongRows(List<CareerSongCompletions> rows)
        {
            if (rows.Count <= 1)
            {
                return rows;
            }

            var latest = rows
                .OrderByDescending(row => row.CompletedAt)
                .ThenByDescending(row => row.Id)
                .First();
            var song = ChecksumKey(latest.SongChecksum);
            return rows.Where(row => ChecksumKey(row.SongChecksum) == song).ToList();
        }

        private static string ChecksumKey(byte[] checksum)
        {
            return checksum is { Length: > 0 } ? Convert.ToBase64String(checksum) : string.Empty;
        }

        /// <summary>The result worth the most fans counts (the first of equal ones).</summary>
        private static void ApplyBestFans(SongResult songResult, TourShow show, CareerSong song,
            List<CareerSongCompletions> rows)
        {
            songResult.Fans = -1;
            foreach (var row in rows)
            {
                var fans = CareerFans.SongFans(show, song, row);
                if (fans > songResult.Fans)
                {
                    songResult.Fans = fans;
                    songResult.CountedCompletionId = row.Id;
                }
            }

            songResult.Fans = Math.Max(0, songResult.Fans);
        }
    }
}
