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
            // Whether the best result was gold (BestStars is 5 then)
            public bool BestIsGold;
            // Fans from the best result (see CareerFans); 0 if not completed. The best result is the
            // one worth the most fans, its contract bonus included.
            public int Fans;
            // The song is played under a contract (its own or its show's).
            public bool HasContract;
            // The result counted for fans met the contract (so its fans include the bonus).
            public bool ContractMet;
            // Any result met the contract.
            public bool ContractEverMet;
            // Nothing more to gain on this song for this save: the row is shown struck through. Fan
            // careers: its fans are at the most it can earn (gold, and the contract met if it has a
            // bonus). Other careers: what its show's unlock type counts is maxed (completed, or 5 stars).
            public bool Done;
            // Id of the completion row whose fans count (the first of equal ones); 0 if not completed.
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
            // Sum of the show's songs' fans
            public int Fans;
            public List<SongResult> Songs = new();
        }

        public int CareerSaveId;
        public List<TourShowResult> ShowResults = new();

        // Fans are earned and shown in every career (CareerFans.UsesFans).
        public bool UsesFans;
        // The career has fan-count unlocks (CareerFans.FanGated): a song is done at its top fans.
        public bool FanGated;
        // The save's fans: every song's best result, bonus shows included (at their reduced rate).
        public int TotalFans;

        public static CareerEvaluation Evaluate(TourPreset tour, CareerProgressSnapshot snapshot)
        {
            var evaluation = new CareerEvaluation
            {
                CareerSaveId = snapshot.CareerSaveId,
                UsesFans = CareerFans.UsesFans(tour),
                FanGated = CareerFans.FanGated(tour),
            };

            // The rows of each career song. Only those of the song last played in its place count (see
            // CurrentSongRows): best stars are the max BandStars among them, gold is tracked beside it (a
            // gold row stores 5 in BandStars), for fans only.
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

                    var contract = CareerContracts.For(show);
                    songResult.HasContract = contract is not null;
                    if (songResult.Completed)
                    {
                        ApplyBestFans(songResult, show, song, contract, rowsBySong[song.Id]);
                    }

                    songResult.Done = evaluation.FanGated
                        ? songResult.Completed && songResult.Fans >=
                            CareerFans.SongFans(show, song, CareerFans.GOLD_STARS, contract?.BonusPercent ?? 0)
                        : show.UnlockType == UnlockType.CompletionCount && songResult.Completed
                            || show.UnlockType == UnlockType.StarCount && songResult.BestStars >= 5;

                    result.Songs.Add(songResult);
                }

                // Every song of the set, or as many as the players pick (encores never count towards it).
                result.Completed = CareerSetlists.IsComplete(show, songIndex => result.Songs[songIndex].Completed);
                result.StarSum = result.Songs.Sum(song => song.BestStars);
                result.Fans = result.Songs.Sum(song => song.Fans);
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
            evaluation.TotalFans = evaluation.ShowResults.Sum(showResult => showResult.Fans);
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
        /// The rows that count for a career song: those of the song last played in its place. A song
        /// played in place of another (a swap, or a user pick) trades the slot over to it, stars and fans,
        /// even if the earlier song had done better; playing the earlier song again trades it back. Replays
        /// of the same song still only raise what counts. Rows are told apart by their song checksum (rows
        /// without one are all the same song).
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

        /// <summary>
        /// The song's fans: of all its results, the one worth the most, where a result that met the
        /// song's contract (as the content declares it now) earns the contract bonus. So a lower-star
        /// result that met the contract counts instead of a better one that missed it whenever it is worth
        /// more fans; on a tie, the one that met the contract counts.
        /// </summary>
        private static void ApplyBestFans(SongResult songResult, TourShow show, CareerSong song,
            CareerContract contract, List<CareerSongCompletions> rows)
        {
            songResult.Fans = -1;
            foreach (var row in rows)
            {
                var met = CareerContracts.RowMet(contract, row);
                var fans = CareerFans.SongFans(show, song, row.IsGold ? CareerFans.GOLD_STARS : row.BandStars,
                    met ? contract.BonusPercent : 0, row.SongChecksum);

                songResult.ContractEverMet |= met;
                if (fans > songResult.Fans || fans == songResult.Fans && met && !songResult.ContractMet)
                {
                    songResult.Fans = fans;
                    songResult.ContractMet = met;
                    songResult.CountedCompletionId = row.Id;
                }
            }

            songResult.Fans = Math.Max(0, songResult.Fans);
        }
    }
}
