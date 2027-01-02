using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SQLite;
using UnityEditor;
using UnityEngine;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Game;
using YARG.Core.Song;
using YARG.Scores;

namespace YARG.Editor
{
    public static partial class VocalsSessionAcceptance
    {
        public static void Run()
        {
            try
            {
                RunScoreCategoryChecks();
                RunReplayCacheChecks();
                VocalBindingAcceptance.RunChecks();
                Debug.Log("Vocals session score and binding checks passed.");
                EditorApplication.Exit(0);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
                EditorApplication.Exit(1);
            }
        }

        public static void RunScoreCategoryChecks()
        {
            string path = Path.Combine(Path.GetTempPath(), $"yarg-vocal-scores-{Guid.NewGuid():N}.db");
            var id = Guid.NewGuid();
            var hash = HashWrapper.Hash(new byte[] { 0x59, 0x41, 0x52, 0x47 });
            var legacyScores = new[]
            {
                new LegacyPlayerScore(Instrument.Vocals, null, 900_000, 0.99f),
                new LegacyPlayerScore(Instrument.Harmony, null, 910_000, 0.99f),
                new LegacyPlayerScore(Instrument.PartyVocals, Instrument.Vocals, 3_500, 0.93f),
                new LegacyPlayerScore(Instrument.PartyVocals, Instrument.Harmony, 5_000, 0.84f),
                new LegacyPlayerScore(Instrument.PartyVocals, null, 920_000, 1f),
                new LegacyPlayerScore(Instrument.PartyVocals, Instrument.FiveFretGuitar, 930_000, 1f),
                new LegacyPlayerScore(Instrument.PartyVocals, Instrument.Harmony, 940_000, 1f) { IsReplay = true },
            };

            try
            {
                using (var legacy = new SQLiteConnection(path))
                {
                    legacy.CreateTable<GameRecord>();
                    legacy.CreateTable<LegacyPlayerScore>();
                    foreach (var score in legacyScores)
                    {
                        score.PlayerId = id;
                        var game = new GameRecord
                        {
                            SongChecksum = hash.HashBytes, SongSpeed = 1, PlayedWithReplay = score.IsReplay,
                        };
                        legacy.Insert(game);
                        score.GameRecordId = game.Id;
                        legacy.Insert(score);
                    }
                }

                using (var database = new ScoreDatabase(path))
                {
                    Check(database._db.GetTableInfo("PlayerScores").Any(column => column.Name == "VocalChartSelection"),
                        "Score migration adds the nullable chart selection column.");
                    var migrated = database.QueryAllPlayerScoreRecords();
                    Check(migrated.Count == legacyScores.Length, "All legacy scores survive schema migration.");
                    foreach (var oldScore in legacyScores)
                    {
                        var row = migrated.Single(record => record.Id == oldScore.Id);
                        bool wasRegularVocals = oldScore.Instrument is Instrument.Vocals or Instrument.Harmony;
                        var source = wasRegularVocals ? oldScore.Instrument : oldScore.VocalChartSource;
                        var selection = source switch
                        {
                            Instrument.Vocals  => VocalChartSelection.Solo,
                            Instrument.Harmony => VocalChartSelection.Harmonies,
                            _                  => (VocalChartSelection?) null,
                        };
                        Check(row.Instrument == Instrument.PartyVocals && row.VocalChartSource == source &&
                            row.VocalChartSelection == selection && row.Score == oldScore.Score &&
                            row.PlayerId == oldScore.PlayerId && row.GameRecordId == oldScore.GameRecordId &&
                            row.IsReplay == oldScore.IsReplay,
                            "The migration files every known vocal score under its chart selection.");
                    }

                    InsertScore(database, hash, id, VocalChartSelection.Harmonies, 4_500, 0.95f);
                    InsertScore(database, hash, id, VocalChartSelection.Solo, 6_000, 0.82f);
                    InsertScore(database, hash, id, VocalChartSelection.Harm1, 7_000, 0.86f);
                    InsertScore(database, hash, id, VocalChartSelection.Harm2, 8_000, 0.87f);
                    InsertScore(database, hash, id, VocalChartSelection.Harm3, 9_000, 0.88f);
                    InsertScore(database, hash, id, (VocalChartSelection) 255, 930_000, 1f);
                    InsertScore(database, hash, id, VocalChartSelection.Harm2, 990_000, 1f, isReplay: true);
                    VerifyRankings(database, hash, id);
                }

                using var reopened = new ScoreDatabase(path);
                VerifyRankings(reopened, hash, id);
                Check(reopened.QueryAllPlayerScoreRecords().Count == legacyScores.Length + 7,
                    "Reopening the database retains original, cooperative and replay rows.");
                VerifyFreeHarmonyClassification(reopened, hash, id, legacyScores[4].Id);
            }
            finally
            {
                File.Delete(path);
            }
        }

        private static void VerifyFreeHarmonyClassification(ScoreDatabase database, HashWrapper hash, Guid id,
            int freeHarmonyScoreId)
        {
            var unclassified = database.QueryUnclassifiedVocalScores();
            Check(unclassified.Count == 1 && unclassified[0].Id == freeHarmonyScoreId,
                "Only Free Harmonies scores without a recorded chart wait for song classification.");

            database.UpdateVocalChartSelections(new Dictionary<int, VocalChartSelection>
            {
                [freeHarmonyScoreId] = VocalChartSelection.Harmonies,
            });
            Check(database.QueryUnclassifiedVocalScores().Count == 0,
                "A classified Free Harmonies score is not classified again.");
            Check(database.QueryPlayerSongHighScoreForSelection(
                    songChecksum: hash,
                    playerId: id,
                    instrument: Instrument.PartyVocals,
                    highestDifficultyOnly: false,
                    currentDifficultyOnly: false,
                    currentDifficulty: Difficulty.Expert,
                    selection: VocalChartSelection.Harmonies)?.Score == 920_000,
                "A classified Free Harmonies score competes in its chart category.");
        }

        private static void InsertScore(ScoreDatabase database, HashWrapper hash, Guid id,
            VocalChartSelection selection, int score, float percent, bool isReplay = false)
        {
            var game = new GameRecord { SongChecksum = hash.HashBytes, SongSpeed = 1, PlayedWithReplay = isReplay };
            database.InsertBandRecord(game);
            database.InsertSoloRecords(new[]
            {
                new PlayerScoreRecord
                {
                    GameRecordId = game.Id,
                    PlayerId = id,
                    Instrument = Instrument.PartyVocals,
                    Difficulty = Difficulty.Expert,
                    VocalChartSource = selection == VocalChartSelection.Solo ? Instrument.Vocals : Instrument.Harmony,
                    VocalChartSelection = selection,
                    Score = score,
                    Percent = percent,
                    IsReplay = isReplay,
                    Stars = StarAmount.Star5,
                },
            });
        }

        private static void VerifyRankings(ScoreDatabase database, HashWrapper hash, Guid id)
        {
            var expected = new Dictionary<VocalChartSelection, (int Score, int PercentScore, int PlayCount)>
            {
                [VocalChartSelection.Harmonies] = (910_000, 910_000, 3),
                [VocalChartSelection.Solo] = (900_000, 900_000, 3),
                [VocalChartSelection.Harm1] = (7_000, 7_000, 1),
                [VocalChartSelection.Harm2] = (8_000, 8_000, 1),
                [VocalChartSelection.Harm3] = (9_000, 9_000, 1),
            };
            const Instrument cooperative = Instrument.PartyVocals;
            const Difficulty difficulty = Difficulty.Expert;
            var hashes = new[] { hash };
            var profile = new YargProfile { Id = id, CurrentInstrument = cooperative, CurrentDifficulty = difficulty };

            foreach (var pair in expected)
            {
                var bestScore = database.QueryPlayerSongHighScoreForSelection(hash, id, cooperative, false, false,
                    difficulty, pair.Key);
                var bestPercent = database.QueryPlayerSongHighestPercentageForSelection(hash, id, cooperative, false,
                    false, difficulty, pair.Key);
                Check(bestScore?.GetEffectiveVocalChartSelection() == pair.Key && bestScore.Score == pair.Value.Score,
                    $"{pair.Key} has its own high score.");
                Check(bestPercent?.GetEffectiveVocalChartSelection() == pair.Key &&
                    bestPercent.Score == pair.Value.PercentScore, $"{pair.Key} has its own highest percentage.");
            }

            var scores = database.QueryPlayerHighScores(id, cooperative, false, false, difficulty, hashes, 1);
            var percentages = database.QueryPlayerHighestPercentages(id, cooperative, false, false, difficulty, hashes, 1);
            Check(scores.Count == expected.Count && scores.All(score =>
                score.Score == expected[score.GetEffectiveVocalChartSelection().Value].Score),
                "The library score cache gets a single winner for each known category.");
            Check(percentages.Count == expected.Count && percentages.All(score =>
                score.Score == expected[score.GetEffectiveVocalChartSelection().Value].PercentScore),
                "The library percentage cache gets a single winner for each known category.");

            foreach (HighScoreHistoryMode mode in Enum.GetValues(typeof(HighScoreHistoryMode)))
            {
                var stars = database.QueryPlayerBestStars(profile, mode, hashes, 1);
                bool rankByScore = mode is HighScoreHistoryMode.HighestScoreOverall or
                    HighScoreHistoryMode.HighestScoreDifficulty or HighScoreHistoryMode.HighestScoreCurrentDifficulty;
                Check(stars.Count == expected.Count && stars.All(score =>
                {
                    var best = expected[score.GetEffectiveVocalChartSelection().Value];
                    return score.Score == (rankByScore ? best.Score : best.PercentScore);
                }), $"Star ranking follows chart categories in {mode}.");
            }

            foreach (var pair in expected)
            {
                var plays = database.QueryPlayersMostPlayedSongs(new[] { profile }, SortOrdering.Descending, pair.Key);
                Check(plays.Count == 1 && plays[0].Count == pair.Value.PlayCount,
                    $"Library play counts group known sources and current scores for {pair.Key}.");
            }

            Check(database.QueryPlayerSongHighScoreForSelection(hash, id, cooperative, false, false, difficulty, null)
                == null, "Unknown score history cannot claim a cooperative personal best.");
            Check(database.QueryPlayerSongHighScoreForSelection(hash, id, Instrument.Vocals, false, false, difficulty, null)
                == null, "Regular Solo scores no longer sit under the old Vocals instrument.");
            Check(database.QueryPlayerSongHighScoreForSelection(hash, id, Instrument.Harmony, false, false, difficulty, null)
                == null, "Regular Harmony scores no longer sit under the old Harmony instrument.");
            Check(database.QueryAllPlayerScoreRecords().Count(score =>
                score.Instrument == cooperative && score.GetEffectiveVocalChartSelection() == null) == 3,
                "Unknown score rows remain in history.");
            Check(!database.QueryPlayerScores(id).Any(score => score.IsReplay),
                "A replay participant's score does not become a personal score.");
        }

        private static void Check(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        [Table("PlayerScores")]
        private sealed class LegacyPlayerScore
        {
            [PrimaryKey, AutoIncrement]
            public int Id { get; set; }
            [Indexed]
            public int GameRecordId { get; set; }
            [Indexed]
            public Guid PlayerId { get; set; }
            [Indexed]
            public Instrument Instrument { get; set; }
            public Difficulty Difficulty { get; set; } = Difficulty.Expert;
            public Instrument? VocalChartSource { get; set; }
            public Guid EnginePresetId { get; set; }
            public int Score { get; set; }
            public StarAmount Stars { get; set; } = StarAmount.Star4;
            public int NotesHit { get; set; }
            public int NotesMissed { get; set; }
            public bool IsFc { get; set; }
            public bool IsReplay { get; set; }
            public float? Percent { get; set; }

            public LegacyPlayerScore(Instrument instrument, Instrument? source, int score, float percent)
            {
                Instrument = instrument;
                VocalChartSource = source;
                Score = score;
                Percent = percent;
            }
        }
    }
}