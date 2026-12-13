using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core;
using YARG.Scores;

namespace YARG.Career
{
    /// <summary>
    /// A band's sheet: fans and rank, totals, per-member records and show history. Nothing is stored: it is
    /// derived from the completion rows of the band's active saves of installed tours.
    /// </summary>
    public class CareerBandSheet
    {
        public class Save
        {
            public TourPreset Tour;
            public CareerProgressSnapshot Snapshot;
        }

        public class MemberRecord
        {
            public Guid ProfileId;
            public int Shows;
            // Most played first.
            public List<(Instrument instrument, int shows)> Instruments = new();
            // 0..1; null when none of the member's shows had notes.
            public float? AverageAccuracy;
            public int FullCombos;
        }

        public class PlayedShow
        {
            public CareerSongCompletions Row;
            public TourPreset Tour;
            // Null when the tour no longer has them.
            public TourShow Show;
            public CareerSong Song;
            // Null for a debug grant.
            public GameRecord Record;
            public DateTime Date;
            // A gold result has 5 here and Gold set.
            public int Stars;
            public bool Gold;
            // Counts: this is the result the song's fans come from.
            public bool UsesFans;
            public int Fans;
            public bool Counts;
        }

        public int Fans;
        public CareerRank Rank;
        // Null at the top rank.
        public (CareerRank rank, int fansNeeded)? NextRank;

        public int CareersPlayed;
        // Replays included.
        public int ShowsPlayed;
        // Best stars per song; gold counts as 5.
        public int TotalStars;

        public List<MemberRecord> Members = new();

        // Newest first.
        public List<PlayedShow> History = new();

        /// <summary>Score rows the saves' completions do not link to are ignored.</summary>
        public static CareerBandSheet Build(IEnumerable<Guid> members, IEnumerable<Save> saves,
            IEnumerable<GameRecord> records, IEnumerable<PlayerScoreRecord> playerScores)
        {
            var sheet = new CareerBandSheet();
            var recordsById = new Dictionary<int, GameRecord>();
            foreach (var record in records ?? Enumerable.Empty<GameRecord>())
            {
                recordsById.TryAdd(record.Id, record);
            }

            var scoresByRecord = (playerScores ?? Enumerable.Empty<PlayerScoreRecord>())
                .GroupBy(score => score.GameRecordId)
                .ToDictionary(group => group.Key, group => group.ToList());

            var evaluations = new List<CareerEvaluation>();
            var showRecordIds = new List<int>();

            foreach (var save in saves ?? Enumerable.Empty<Save>())
            {
                if (save?.Tour is null || save.Snapshot is null)
                {
                    continue;
                }

                var evaluation = CareerEvaluation.Evaluate(save.Tour, save.Snapshot);
                evaluations.Add(evaluation);

                var rows = save.Snapshot.Completions;
                if (rows.Count == 0)
                {
                    continue;
                }

                sheet.CareersPlayed++;
                sheet.TotalStars += evaluation.ShowResults.Sum(showResult => showResult.StarSum);

                var counted = new HashSet<int>(evaluation.ShowResults
                    .SelectMany(showResult => showResult.Songs)
                    .Where(song => song.Completed)
                    .Select(song => song.CountedCompletionId));

                foreach (var row in rows)
                {
                    sheet.History.Add(PlayedShowFor(save.Tour, evaluation, row, counted, recordsById));
                    if (row.GameRecordId > 0)
                    {
                        showRecordIds.Add(row.GameRecordId);
                    }
                }
            }

            sheet.ShowsPlayed = sheet.History.Count;

            sheet.History = sheet.History
                .OrderByDescending(playedShow => playedShow.Date)
                .ThenByDescending(playedShow => playedShow.Row.Id)
                .ToList();

            sheet.Fans = CareerFans.BandFans(evaluations);
            sheet.Rank = CareerFans.Rank(sheet.Fans);
            sheet.NextRank = CareerFans.NextRank(sheet.Fans);

            foreach (var member in (members ?? Enumerable.Empty<Guid>()).Distinct())
            {
                sheet.Members.Add(RecordFor(member, showRecordIds, scoresByRecord));
            }

            return sheet;
        }

        private static PlayedShow PlayedShowFor(TourPreset tour, CareerEvaluation evaluation, CareerSongCompletions row,
            HashSet<int> counted, Dictionary<int, GameRecord> recordsById)
        {
            var show = tour.Shows.FirstOrDefault(t => t.Id == row.ShowId);
            var song = show?.Songs?.FirstOrDefault(s => s.Id == row.CareerSongId);
            recordsById.TryGetValue(row.GameRecordId, out var record);

            var playedShow = new PlayedShow
            {
                Row = row,
                Tour = tour,
                Show = show,
                Song = song,
                Record = record,
                Date = row.CompletedAt,
                Stars = row.BandStars,
                Gold = row.IsGold,
                UsesFans = evaluation.UsesFans,
            };

            // Valued the way the evaluation values every row (see CareerEvaluation.ApplyBestFans).
            if (show is not null && song is not null)
            {
                playedShow.Fans = CareerFans.SongFans(show, song, row);
                playedShow.Counts = counted.Contains(row.Id);
            }

            return playedShow;
        }

        private static MemberRecord RecordFor(Guid member, List<int> showRecordIds,
            Dictionary<int, List<PlayerScoreRecord>> scoresByRecord)
        {
            var record = new MemberRecord { ProfileId = member };
            var instruments = new Dictionary<Instrument, int>();
            var accuracies = new List<float>();

            foreach (var recordId in showRecordIds.Distinct())
            {
                if (!scoresByRecord.TryGetValue(recordId, out var scores))
                {
                    continue;
                }

                var own = scores.Where(score => score.PlayerId == member).ToList();
                if (own.Count == 0)
                {
                    continue;
                }

                record.Shows++;
                foreach (var score in own)
                {
                    instruments[score.Instrument] = instruments.GetValueOrDefault(score.Instrument) + 1;

                    if (score.NotesHit + score.NotesMissed <= 0)
                    {
                        continue;
                    }

                    var percent = score.GetPercent();
                    if (!float.IsNaN(percent))
                    {
                        accuracies.Add(percent);
                    }

                    if (score.IsFc)
                    {
                        record.FullCombos++;
                    }
                }
            }

            record.Instruments = instruments
                .OrderByDescending(pair => pair.Value)
                .ThenBy(pair => pair.Key)
                .Select(pair => (pair.Key, pair.Value))
                .ToList();
            record.AverageAccuracy = accuracies.Count == 0 ? null : accuracies.Average();
            return record;
        }

        /// <summary>Both set and equal, ignoring case and surrounding spaces.</summary>
        public static bool IsHometown(string city, string hometown)
        {
            return !string.IsNullOrWhiteSpace(city) && !string.IsNullOrWhiteSpace(hometown) &&
                string.Equals(city.Trim(), hometown.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Saves of tours that are not installed are skipped.</summary>
        public static CareerBandSheet Load(CareerDatabase careers, Guid bandId, IEnumerable<TourPreset> allTours)
        {
            var byId = new Dictionary<Guid, TourPreset>();
            foreach (var tour in allTours ?? Enumerable.Empty<TourPreset>())
            {
                byId.TryAdd(tour.Id, tour);
            }

            var saves = new List<Save>();
            foreach (var save in careers.GetActiveSavesForBand(bandId))
            {
                if (byId.TryGetValue(save.TourId, out var tour))
                {
                    saves.Add(new Save { Tour = tour, Snapshot = careers.LoadProgressSnapshot(save.Id) });
                }
            }

            return Build(careers.GetBandMembers(bandId), saves, careers.GetBandGameRecords(bandId),
                careers.GetBandPlayerScores(bandId));
        }
    }
}
