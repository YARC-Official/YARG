using System;
using System.Collections.Generic;
using System.Linq;

namespace YARG.Career
{
    // Computed career progress for a single save: best stars per song, tier stars, and unlock state.
    // Evaluated above the database layer from raw rows (CareerProgressSnapshot), never from general
    // score records.
    public class CareerEvaluation
    {
        public class SongResult
        {
            public Guid CareerSongId;
            public int SongIndex;
            public bool Completed;
            public int BestStars;
            public bool IsGold;
            public int Fans;
            // Set when the song can no longer improve unlock criteria for its tier
            // (e.g. finished for CompletionCount, or 5+ stars for StarCount).
            public bool CriteriaSatisfied;
        }

        public class TierResult
        {
            public Guid TierId;
            public int TierIndex;
            public bool IsBonus;
            public bool Unlocked;
            public bool Completed;
            // Average of the tier's songs' best stars (display value, 0..5 scale)
            public float Stars;
            // Sum of the tier's songs' best stars (used for StarCount unlocks)
            public int StarSum;
            // Number of the tier's songs that have been completed (used for CompletionCount display)
            public int CompletedSongs;
            public int RemainingToUnlock;
            public List<SongResult> Songs = new();
        }

        public int CareerSaveId;
        public List<TierResult> Tiers = new();
        public int TotalFans;

        public static CareerEvaluation Evaluate(CareerPreset career, CareerProgressSnapshot snapshot)
        {
            var evaluation = new CareerEvaluation
            {
                CareerSaveId = snapshot.CareerSaveId,
            };

            // Best stars per song: max BandStars across all committed completions for that song.
            var bestStarsBySong = new Dictionary<Guid, int>();
            foreach (var completion in snapshot.Completions)
            {
                if (!bestStarsBySong.TryGetValue(completion.CareerSongId, out var currentBest) ||
                    completion.BandStars > currentBest)
                {
                    bestStarsBySong[completion.CareerSongId] = completion.BandStars;
                }
            }

            var rowsBySong = snapshot.Completions.ToLookup(completion => completion.CareerSongId);

            TierResult previousRegularTier = null;
            var completedCount = 0;
            var starSum = 0;

            for (var tierIndex = 0; tierIndex < career.Tiers.Count; tierIndex++)
            {
                var tier = career.Tiers[tierIndex];
                var result = new TierResult
                {
                    TierId = tier.Id,
                    TierIndex = tierIndex,
                    IsBonus = tier.IsBonus,
                };

                for (var songIndex = 0; songIndex < tier.Songs.Length; songIndex++)
                {
                    var song = tier.Songs[songIndex];
                    var completed = bestStarsBySong.ContainsKey(song.Id);
                    var bestStars = bestStarsBySong.GetValueOrDefault(song.Id);
                    var songResult = new SongResult
                    {
                        CareerSongId = song.Id,
                        SongIndex = songIndex,
                        Completed = completed,
                        BestStars = bestStars,
                        IsGold = rowsBySong[song.Id].Any(row => row.IsGold),
                        Fans = rowsBySong[song.Id].Select(row => CareerFans.SongFans(tier, song, row))
                            .DefaultIfEmpty().Max(),
                        CriteriaSatisfied =
                            tier.UnlockType == UnlockType.CompletionCount && completed ||
                            tier.UnlockType == UnlockType.StarCount && bestStars >= 5,
                    };

                    result.Songs.Add(songResult);
                }

                result.Completed = result.Songs.Count > 0 && result.Songs.All(song => song.Completed);
                result.StarSum = result.Songs.Sum(song => song.BestStars);
                result.CompletedSongs = result.Songs.Count(song => song.Completed);
                result.Stars = result.Songs.Count == 0 ? 0 : (float) result.StarSum / result.Songs.Count;

                // The first tier is always unlocked. Otherwise, the previous *regular* tier must meet
                // this tier's unlock criteria: bonus tiers are excluded from unlocking other tiers.
                if (tierIndex == 0)
                {
                    result.Unlocked = true;
                }
                else if (previousRegularTier is not null)
                {
                    switch (tier.UnlockType)
                    {
                        case UnlockType.CompletionCount:
                        {
                            result.Unlocked = completedCount >= tier.UnlockCriteria;

                            result.RemainingToUnlock = Math.Max(0, tier.UnlockCriteria - completedCount);
                            break;
                        }
                        case UnlockType.StarCount:
                        {
                            result.Unlocked = starSum >= tier.UnlockCriteria;
                            result.RemainingToUnlock = Math.Max(0, tier.UnlockCriteria - starSum);
                            break;
                        }
                    }
                }
                else
                {
                    // Only bonus tiers precede this one, and bonus tiers do not count towards
                    // unlocks, so no progress can reach it. Left locked; the menu reports the full
                    // criteria as still required. Content should not be authored this way.
                    result.RemainingToUnlock = Math.Max(0, tier.UnlockCriteria);
                }

                if (!tier.IsBonus)
                {
                    completedCount += result.Songs.Count(song => song.Completed);
                    starSum += result.StarSum;
                    previousRegularTier = result;
                }

                evaluation.Tiers.Add(result);
            }

            evaluation.TotalFans = CareerFans.Total(evaluation.Tiers.SelectMany(tier => tier.Songs)
                .Select(song => song.Fans));
            return evaluation;
        }
    }
}
