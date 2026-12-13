using System;
using System.Collections.Generic;
using YARG.Scores;

namespace YARG.Career
{
    /// <summary>
    /// What one committed career song changed: fans gained and shows unlocked, from the evaluations before
    /// and after the commit. Nothing is stored.
    /// </summary>
    public class CareerSongOutcome
    {
        public Guid TourId;
        public Guid CareerSongId;
        public bool UsesFans;

        public int FansBefore;
        public int FansAfter;
        public int FansGained => FansAfter - FansBefore;

        public List<int> UnlockedShows = new();
        public List<string> UnlockedShowNames = new();

        /// <summary>
        /// The outcome of the last career commit, for the score screen that follows. Check that
        /// <see cref="CareerSongId"/> matches the song shown.
        /// </summary>
        public static CareerSongOutcome Last { get; set; }

        /// <summary>
        /// Raised after every <see cref="Commit"/>; the outcome is null if the sync produced none.
        /// </summary>
        public static event Action<CareerSongCompletionCommit, CareerSongOutcome> Committed;

        public static CareerSongOutcome Commit(TourPreset tour, CareerDatabase careers,
            CareerSongCompletionCommit commit)
        {
            var before = CareerEvaluation.Evaluate(tour, careers.LoadProgressSnapshot(commit.CareerSaveId));

            careers.CommitSongCompletion(commit);
            YARG.Core.Logging.YargLogger.LogFormatInfo("Career: recorded {0} stars for song {1} of show {2} in save {3}.",
                commit.IsGold ? "gold" : commit.BandStars.ToString(), commit.SongIndex, commit.ShowIndex, commit.CareerSaveId);
            var after = tour.SyncProgress(careers, commit.CareerSaveId);

            // Whatever was just completed is now unlocked for quickplay.
            RetailMode.Invalidate();

            Last = after is null ? null : Compare(tour, commit.CareerSongId, before, after);

            Committed?.Invoke(commit, Last);
            return Last;
        }

        /// <summary>The outcome a result would have, without committing it.</summary>
        public static CareerSongOutcome Preview(TourPreset tour, CareerProgressSnapshot snapshot,
            CareerSongCompletions completion)
        {
            var before = CareerEvaluation.Evaluate(tour, snapshot);

            var withResult = new CareerProgressSnapshot
            {
                CareerSaveId = snapshot.CareerSaveId,
                Completions = new List<CareerSongCompletions>(snapshot.Completions) { completion },
                ShowProgress = snapshot.ShowProgress,
            };

            return Compare(tour, completion.CareerSongId, before, CareerEvaluation.Evaluate(tour, withResult));
        }

        public static CareerSongOutcome Compare(TourPreset tour, Guid careerSongId, CareerEvaluation before,
            CareerEvaluation after)
        {
            var outcome = new CareerSongOutcome
            {
                TourId = tour.Id,
                CareerSongId = careerSongId,
                UsesFans = after.UsesFans,
                FansBefore = before.TotalFans,
                FansAfter = after.TotalFans,
            };

            for (var i = 0; i < after.ShowResults.Count && i < before.ShowResults.Count; i++)
            {
                if (after.ShowResults[i].Unlocked && !before.ShowResults[i].Unlocked)
                {
                    outcome.UnlockedShows.Add(i);
                    outcome.UnlockedShowNames.Add(i < tour.Shows.Count ? tour.Shows[i].Name : null);
                }
            }

            return outcome;
        }
    }
}
