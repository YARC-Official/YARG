using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Scores;

namespace YARG.Career
{
    /// <summary>
    /// What one committed career song changed: fans gained and shows unlocked, from the evaluations
    /// before and after the commit, and whether the play met the song's contract. Nothing is stored; the score path keeps the latest one in
    /// <see cref="Last"/> for the score screen.
    /// </summary>
    public class CareerSongOutcome
    {
        public Guid TourId;
        public Guid CareerSongId;
        public bool UsesFans;

        // The contract the song was played under (null: none) and whether this play met it.
        public CareerContract Contract;
        public bool ContractMet;

        public int FansBefore;
        public int FansAfter;
        public int FansGained => FansAfter - FansBefore;

        // The shows this result unlocked, in career order.
        public List<int> UnlockedShows = new();
        public List<string> UnlockedShowNames = new();

        /// <summary>
        /// The outcome of the career song committed last by the score path, for the score screen that
        /// follows. Cleared whenever a score is recorded without a career commit; check that
        /// <see cref="CareerSongId"/> matches the song shown.
        /// </summary>
        public static CareerSongOutcome Last { get; set; }

        /// <summary>
        /// Raised after every completion <see cref="Commit"/> commits (with the outcome, null if the sync
        /// produced none). A career show listens to follow its songs' results.
        /// </summary>
        public static event Action<CareerSongCompletionCommit, CareerSongOutcome> Committed;

        /// <summary>
        /// Commit a song completion, sync show progress, and remember the outcome in <see cref="Last"/>.
        /// </summary>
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
            if (Last is not null)
            {
                Last.Contract = ContractFor(tour, commit.ShowId, commit.ShowIndex, commit.CareerSongId);
                Last.ContractMet = commit.ContractMet;
            }

            Committed?.Invoke(commit, Last);
            return Last;
        }

        /// <summary>
        /// The outcome a result would have, without committing it: the snapshot plus one more row.
        /// </summary>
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

            var outcome = Compare(tour, completion.CareerSongId, before, CareerEvaluation.Evaluate(tour, withResult));
            outcome.Contract = ContractFor(tour, completion.ShowId, completion.ShowIndex, completion.CareerSongId);
            outcome.ContractMet = CareerContracts.RowMet(outcome.Contract, completion);
            return outcome;
        }

        private static CareerContract ContractFor(TourPreset tour, Guid showId, int showIndex, Guid careerSongId)
        {
            if (tour.Shows.Any(show => show.Id == showId))
            {
                return CareerContracts.For(tour, showId, showIndex);
            }

            foreach (var show in tour.Shows)
            {
                foreach (var song in show.Songs ?? Array.Empty<CareerSong>())
                {
                    if (song.Id == careerSongId)
                    {
                        return CareerContracts.For(show);
                    }
                }
            }

            return null;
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
