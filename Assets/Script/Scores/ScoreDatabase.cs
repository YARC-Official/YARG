using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using SQLite;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Game;
using YARG.Core.Logging;
using YARG.Core.Song;
using YARG.Helpers;

namespace YARG.Scores
{
    public enum SortOrdering
    {
        Ascending,
        Descending,
    }

    /// <summary>
    /// Record for queries that return only checksum information.
    /// </summary>
    /// <remarks>
    /// Note that this is not an actual database record type, it is only used as the result of queries.
    /// </remarks>
    public struct SongRecord
    {
        /// <summary>
        /// The ID of the original <see cref="GameRecord"/>.
        /// </summary>
        public int RecordId;

        /// <summary>
        /// The checksum of the song this record is for.
        /// </summary>
        public byte[] SongChecksum;

        public SongRecord(int id, byte[] checksum)
        {
            RecordId = id;
            SongChecksum = checksum;
        }

        // For tuple deconstruction
        public readonly void Deconstruct(out int id, out byte[] checksum)
        {
            id = RecordId;
            checksum = SongChecksum;
        }
    }

    /// <summary>
    /// Extended player score record that includes the joined SongChecksum.
    /// </summary>
    public class PlayerScoreWithChecksum : PlayerScoreRecord
    {
        public byte[] SongChecksum { get; set; }
    }

    /// <summary>
    /// The score database.
    /// </summary>
    /// <remarks>
    /// Wrapper around raw SQL queries to help ensure proper type safety and parameter positions.
    /// All queries should be implemented as self-contained methods within this class.
    /// </remarks>
    public class ScoreDatabase : IDisposable
    {
        public SQLiteConnection _db;
        private int _currentLibraryHashRevision = -1;
        public CareerDatabase   Careers { get; }

        public ScoreDatabase(string path)
        {
            _db = new SQLiteConnection(path);

            // Initialize tables
            _db.CreateTable<GameRecord>();
            _db.CreateTable<PlayerScoreRecord>();
            _db.CreateTable<PlayerInfoRecord>();

            // These queries filter player scores by player/instrument/replay status and then join through
            // GameRecordId. The individual column indexes created by sqlite-net cannot cover that access pattern.
            _db.Execute(
                @"CREATE INDEX IF NOT EXISTS IX_PlayerScores_PlayerInstrumentReplayGameRecord
                ON PlayerScores(PlayerId, Instrument, IsReplay, GameRecordId)"
            );
            _db.Execute(
                @"CREATE INDEX IF NOT EXISTS IX_PlayerScores_GameRecordPlayerInstrumentReplayDifficulty
                ON PlayerScores(GameRecordId, PlayerId, Instrument, IsReplay, Difficulty)"
            );

            // This connection-local table lets score queries join against the current library without
            // constructing an IN clause that can exceed SQLite's parameter limit.
            _db.Execute(
                @"CREATE TEMP TABLE IF NOT EXISTS CurrentLibrarySongHashes (
                    SongChecksum BLOB PRIMARY KEY
                ) WITHOUT ROWID"
            );

            // Fill in missing percentage values
            int amountFilled = _db.Execute(
                @"UPDATE PlayerScores
                SET Percent = cast(NotesHit as REAL) / (NotesHit + NotesMissed)
                WHERE Percent IS NULL"
            );
            if (amountFilled > 0)
            {
                YargLogger.LogFormatDebug("Successfully updated the percentage field on {0} rows.", amountFilled);
            }

            // Older vocal scores were saved under their chart family instead of a vocal chart selection
            int amountMigrated = _db.Execute(
                @"UPDATE PlayerScores
                SET VocalChartSource = Instrument, Instrument = ?
                WHERE Instrument IN (?, ?)",
                (int) Instrument.PartyVocals,
                (int) Instrument.Vocals,
                (int) Instrument.Harmony
            );
            amountMigrated += _db.Execute(
                @"UPDATE PlayerScores
                SET VocalChartSelection = CASE VocalChartSource WHEN ? THEN ? ELSE ? END
                WHERE Instrument = ? AND VocalChartSelection IS NULL AND VocalChartSource IN (?, ?)",
                (int) Instrument.Vocals,
                (int) VocalChartSelection.Solo,
                (int) VocalChartSelection.Harmonies,
                (int) Instrument.PartyVocals,
                (int) Instrument.Vocals,
                (int) Instrument.Harmony
            );
            if (amountMigrated > 0)
            {
                YargLogger.LogFormatDebug("Successfully migrated {0} legacy vocal score rows.", amountMigrated);
            }

            // Default missing IsReplay values to false
            int amountUpdated = _db.Execute(
                @"UPDATE PlayerScores
                SET IsReplay = 0 WHERE IsReplay IS NULL"
            );
            if (amountUpdated > 0)
            {
                YargLogger.LogFormatDebug("Successfully updated the IsReplay field on {0} rows.", amountUpdated);
            }

            // Default missing PlayedWithReplay field to false
            amountUpdated = _db.Execute(
                @"UPDATE GameRecords
                SET PlayedWithReplay = 0 WHERE PlayedWithReplay IS NULL"
            );

            if (amountUpdated > 0)
            {
                YargLogger.LogFormatDebug("Successfully updated the PlayedWithReplay field on {0} rows.", amountUpdated);
            }

            amountUpdated = _db.Execute(
                @"UPDATE GameRecords
                SET HasBots = 0 WHERE HasBots IS NULL"
            );

            if (amountUpdated > 0)
            {
                YargLogger.LogFormatDebug("Successfully updated the HasBots field on {0} rows.", amountUpdated);
            }

            // Initialize Careers
            Careers = new CareerDatabase(_db);
            Careers.Initialize();
        }

        public void Dispose()
        {
            _db.Dispose();
        }

        #region Helpers for tracing database operations

        private void Insert(object record)
        {
            int rows = _db.Insert(record);
            YargLogger.LogFormatTrace("Inserted {0} rows into score database.", rows);
        }

        private void InsertAll(IEnumerable record)
        {
            int rows = _db.InsertAll(record);
            YargLogger.LogFormatTrace("Inserted {0} rows into score database.", rows);
        }

        private void Update(object record)
        {
            int rows = _db.Update(record);
            YargLogger.LogFormatTrace("Updated {0} rows in score database.", rows);
        }

        private List<T> Query<T>(string query, params object[] args)
            where T : new()
        {
            YargLogger.LogFormatTrace("Query text:\n{0}", query);
            return _db.Query<T>(query, args);
        }

        private IEnumerable<T> DeferredQuery<T>(string query, params object[] args)
            where T : new()
        {
            YargLogger.LogFormatTrace("Query text:\n{0}", query);
            return _db.DeferredQuery<T>(query, args);
        }

        private T FindWithQuery<T>(string query, params object[] args)
            where T : new()
        {
            YargLogger.LogFormatTrace("Query text:\n{0}", query);
            return _db.FindWithQuery<T>(query, args);
        }

        #endregion

        #region Explicitly-typed insertions for clarity and type safety

        public void InsertPlayerRecord(Guid playerId, string name)
        {
            var current = FindWithQuery<PlayerInfoRecord>(
                @"SELECT * FROM Players
                WHERE Id = ?",
                playerId
            );

            if (current is null)
            {
                Insert(new PlayerInfoRecord
                {
                    Id = playerId,
                    Name = name,
                });
            }
            else
            {
                current.Name = name;
                Update(current);
            }
        }

        public void InsertBandRecord(GameRecord record)
        {
            Insert(record);
        }

        public void InsertSoloRecords(IEnumerable<PlayerScoreRecord> records)
        {
            InsertAll(records);
        }

        #endregion

        #region Query helper methods

        // Keep the SQL category identical to PlayerScoreRecord.GetEffectiveVocalChartSelection.
        private static string GetVocalSelectionSql(string table) => $@"CASE
            WHEN {table}.Instrument = {(int) Instrument.PartyVocals}
                AND {table}.VocalChartSelection BETWEEN {(int) VocalChartSelection.Harmonies} AND {(int) VocalChartSelection.Harm3}
                THEN {table}.VocalChartSelection
            END";

        private static string BuildInstrumentInClause(IReadOnlyList<Instrument> instruments)
        {
            if (instruments == null || instruments.Count == 0)
            {
                throw new ArgumentException("Instrument list cannot be null or empty.", nameof(instruments));
            }

            return $"IN ({string.Join(", ", Enumerable.Repeat("?", instruments.Count))})";
        }

        private static object[] BuildInstrumentParams(IReadOnlyList<Instrument> instruments)
        {
            var result = new object[instruments.Count];
            for (int i = 0; i < instruments.Count; i++)
            {
                result[i] = (int) instruments[i];
            }
            return result;
        }

        private void SetCurrentLibrarySongHashes(IEnumerable<HashWrapper> songHashes, int libraryRevision)
        {
            if (_currentLibraryHashRevision == libraryRevision)
            {
                return;
            }

            _db.RunInTransaction(() =>
            {
                _db.Execute("DELETE FROM CurrentLibrarySongHashes");
                foreach (var hash in songHashes)
                {
                    _db.Execute(
                        "INSERT OR IGNORE INTO CurrentLibrarySongHashes (SongChecksum) VALUES (?)",
                        hash.HashBytes);
                }
            });
            _currentLibraryHashRevision = libraryRevision;
        }

        private static (string OrderBy, object[] Arguments) GetEnginePreferenceOrderBy(
            string tableAlias,
            Guid? preferredEnginePresetId)
        {
            if (!preferredEnginePresetId.HasValue)
            {
                return (string.Empty, Array.Empty<object>());
            }

            if (preferredEnginePresetId.Value == Guid.Empty ||
                preferredEnginePresetId.Value == EnginePreset.Default.Id)
            {
                return (
                    $"CASE WHEN {tableAlias}.EnginePresetId = ? OR {tableAlias}.EnginePresetId = ? " +
                        $"OR {tableAlias}.EnginePresetId IS NULL THEN 0 ELSE 1 END, ",
                    new object[] { EnginePreset.Default.Id, Guid.Empty });
            }

            return (
                $"CASE WHEN {tableAlias}.EnginePresetId = ? THEN 0 ELSE 1 END, ",
                new object[] { preferredEnginePresetId.Value });
        }

        public List<GameRecord> QueryAllScores()
        {
            return Query<GameRecord>("SELECT * FROM GameRecords");
        }

        public List<SongRecord> QuerySongChecksums()
        {
            return DeferredQuery<GameRecord>("SELECT Id, SongChecksum FROM GameRecords")
                .Select((record) => new SongRecord(record.Id, record.SongChecksum))
                .ToList();
        }

        public List<GameRecord> QueryAllScoresByDate()
        {
            // We don't check for WasPlayedWithReplay here because this is only used by the history menu
            return Query<GameRecord>(
                @"SELECT * FROM GameRecords
                ORDER BY Date DESC"
            );
        }

        public List<PlayerScoreRecord> QueryAllPlayerScoreRecords()
        {
            return Query<PlayerScoreRecord>(
                @"SELECT * FROM PlayerScores
                ORDER BY Id;"
            );
        }


        public List<GameRecord> QueryBandHighScores()
        {
            return Query<GameRecord>(
                @"SELECT gr.* FROM GameRecords gr
                WHERE gr.PlayedWithReplay = 0
                    AND gr.Id = (
                        SELECT gr2.Id FROM GameRecords gr2
                        WHERE gr2.PlayedWithReplay = 0
                            AND gr2.SongChecksum = gr.SongChecksum
                        ORDER BY gr2.BandScore DESC
                        LIMIT 1
                    )"
            );
        }

        public GameRecord QueryBandSongHighScore(HashWrapper songChecksum)
        {
            return FindWithQuery<GameRecord>(
                @"SELECT * FROM GameRecords
                WHERE SongChecksum = ?
                    AND PlayedWithReplay = 0
                ORDER BY BandScore DESC
                LIMIT 1",
                songChecksum.HashBytes
            );
        }

        public List<PlayerScoreRecord> QueryPlayerScores(Guid playerId)
        {
            return Query<PlayerScoreRecord>(
                @"SELECT * FROM PlayerScores
                WHERE PlayerId = ?
                AND IsReplay = 0",
                playerId
            );
        }

        public List<PlayerScoreWithChecksum> QueryPlayerScoresWithChecksums(Guid playerId)
        {
            return Query<PlayerScoreWithChecksum>(
                @"SELECT ps.*, gr.SongChecksum
                FROM PlayerScores ps
                INNER JOIN GameRecords gr
                    ON ps.GameRecordId = gr.Id
                WHERE ps.PlayerId = ?
                    AND ps.IsReplay = 0
                ORDER BY ps.Id;",
                playerId
            );
        }

        public List<PlayerScoreWithChecksum> QueryUnclassifiedVocalScores()
        {
            return Query<PlayerScoreWithChecksum>(
                @"SELECT ps.*, gr.SongChecksum
                FROM PlayerScores ps
                INNER JOIN GameRecords gr
                    ON ps.GameRecordId = gr.Id
                WHERE ps.Instrument = ?
                    AND ps.VocalChartSelection IS NULL
                    AND ps.VocalChartSource IS NULL",
                (int) Instrument.PartyVocals
            );
        }

        public void UpdateVocalChartSelections(IReadOnlyDictionary<int, VocalChartSelection> selectionsByScoreId)
        {
            _db.RunInTransaction(() =>
            {
                foreach (var pair in selectionsByScoreId)
                {
                    _db.Execute(
                        "UPDATE PlayerScores SET VocalChartSelection = ? WHERE Id = ?",
                        (int) pair.Value,
                        pair.Key
                    );
                }
            });
        }

        public List<PlayerScoreWithChecksum> QueryPlayerScoresInCurrentLibrary(
            Guid playerId,
            IEnumerable<HashWrapper> currentLibrarySongHashes,
            int libraryRevision)
        {
            SetCurrentLibrarySongHashes(currentLibrarySongHashes, libraryRevision);
            return Query<PlayerScoreWithChecksum>(
                @"SELECT ps.*, gr.SongChecksum
                FROM CurrentLibrarySongHashes library
                INNER JOIN GameRecords gr
                    ON gr.SongChecksum = library.SongChecksum
                INNER JOIN PlayerScores ps
                    ON ps.GameRecordId = gr.Id
                WHERE ps.PlayerId = ?
                    AND ps.IsReplay = 0",
                playerId
            );
        }

        public List<PlayerScoreRecord> QueryPlayerHighScores(
            Guid playerId,
            Instrument instrument,
            bool highestDifficultyOnly,
            bool currentDifficultyOnly,
            Difficulty currentDifficulty,
            IEnumerable<HashWrapper> currentLibrarySongHashes,
            int libraryRevision,
            Guid? preferredEnginePresetId = null
        )
        {
            SetCurrentLibrarySongHashes(currentLibrarySongHashes, libraryRevision);
            var enginePreference = GetEnginePreferenceOrderBy("ps", preferredEnginePresetId);
            string orderBy = highestDifficultyOnly
                ? "ps.Difficulty DESC, ps.Score DESC"
                : "ps.Score DESC";
            string difficultyFilter = currentDifficultyOnly ? " AND ps.Difficulty = ?" : "";

            bool needsVocalCategory = instrument == Instrument.PartyVocals;
            string selectionKey = needsVocalCategory ? GetVocalSelectionSql("ps") : "NULL";
            string selectionFilter = needsVocalCategory ? $" AND ({selectionKey}) IS NOT NULL" : string.Empty;

            orderBy = enginePreference.OrderBy + orderBy;

            string query = $@"WITH RankedScores AS (
                    SELECT ps.*,
                        ROW_NUMBER() OVER (
                            PARTITION BY gr.SongChecksum, {selectionKey}
                            ORDER BY {orderBy}
                        ) AS ScoreRank
                    FROM CurrentLibrarySongHashes library
                    INNER JOIN GameRecords gr
                        ON gr.SongChecksum = library.SongChecksum
                    INNER JOIN PlayerScores ps
                        ON ps.GameRecordId = gr.Id
                    WHERE ps.PlayerId = ?
                        AND ps.Instrument = ?{difficultyFilter}
                        AND ps.IsReplay = 0{selectionFilter}
                )
                SELECT * FROM RankedScores WHERE ScoreRank = 1";

            var parameters = new List<object>(enginePreference.Arguments)
            {
                playerId,
                (int) instrument
            };
            if (currentDifficultyOnly)
            {
                parameters.Add((int) currentDifficulty);
            }

            return Query<PlayerScoreRecord>(query, parameters.ToArray());
        }

        public List<PlayerScoreRecord> QueryPlayerHighestPercentages(
            Guid playerId,
            Instrument instrument,
            bool highestDifficultyOnly,
            bool currentDifficultyOnly,
            Difficulty currentDifficulty,
            IEnumerable<HashWrapper> currentLibrarySongHashes,
            int libraryRevision,
            Guid? preferredEnginePresetId = null
        )
        {
            SetCurrentLibrarySongHashes(currentLibrarySongHashes, libraryRevision);
            var enginePreference = GetEnginePreferenceOrderBy("ps", preferredEnginePresetId);
            string orderBy = highestDifficultyOnly
                ? "ps.Difficulty DESC, ps.Percent DESC, ps.Score DESC, ps.IsFc DESC"
                : "ps.Percent DESC, ps.Score DESC, ps.IsFc DESC";
            string difficultyFilter = currentDifficultyOnly ? " AND ps.Difficulty = ?" : "";

            bool needsVocalCategory = instrument == Instrument.PartyVocals;
            string selectionKey = needsVocalCategory ? GetVocalSelectionSql("ps") : "NULL";
            string selectionFilter = needsVocalCategory ? $" AND ({selectionKey}) IS NOT NULL" : string.Empty;

            orderBy = enginePreference.OrderBy + orderBy;

            string query = $@"WITH RankedScores AS (
                    SELECT ps.*,
                        ROW_NUMBER() OVER (
                            PARTITION BY gr.SongChecksum, {selectionKey}
                            ORDER BY {orderBy}
                        ) AS ScoreRank
                    FROM CurrentLibrarySongHashes library
                    INNER JOIN GameRecords gr
                        ON gr.SongChecksum = library.SongChecksum
                    INNER JOIN PlayerScores ps
                        ON ps.GameRecordId = gr.Id
                    WHERE ps.PlayerId = ?
                        AND ps.Instrument = ?{difficultyFilter}
                        AND ps.IsReplay = 0{selectionFilter}
                )
                SELECT * FROM RankedScores WHERE ScoreRank = 1";

            var parameters = new List<object>(enginePreference.Arguments)
            {
                playerId,
                (int) instrument
            };
            if (currentDifficultyOnly)
            {
                parameters.Add((int) currentDifficulty);
            }

            return Query<PlayerScoreRecord>(query, parameters.ToArray());
        }

        public PlayerScoreRecord QueryPlayerSongHighScoreForSelection(
            HashWrapper songChecksum,
            Guid playerId,
            Instrument instrument,
            bool highestDifficultyOnly,
            bool currentDifficultyOnly,
            Difficulty currentDifficulty,
            VocalChartSelection? selection,
            Guid? preferredEnginePresetId = null
        )
        {
            if (instrument == Instrument.PartyVocals && !selection.HasValue)
                return null;

            string query =
                @"SELECT PlayerScores.* FROM PlayerScores
                INNER JOIN GameRecords
                    ON PlayerScores.GameRecordId = GameRecords.Id
                WHERE GameRecords.SongChecksum = ?
                    AND PlayerScores.PlayerId = ?
                    AND PlayerScores.Instrument = ?
                    AND PlayerScores.IsReplay = 0";

            var args = new List<object> { songChecksum.HashBytes, playerId, (int) instrument };
            if (instrument == Instrument.PartyVocals)
            {
                query += $" AND ({GetVocalSelectionSql("PlayerScores")}) = ?";
                args.Add((int) selection.Value);
            }

            if (currentDifficultyOnly)
            {
                query += " AND PlayerScores.Difficulty = ?";
                args.Add((int) currentDifficulty);
            }

            var enginePreference = GetEnginePreferenceOrderBy("PlayerScores", preferredEnginePresetId);
            if (highestDifficultyOnly)
            {
                query += $" ORDER BY {enginePreference.OrderBy}PlayerScores.Difficulty DESC, PlayerScores.Score DESC";
            }
            else
            {
                query += $" ORDER BY {enginePreference.OrderBy}PlayerScores.Score DESC";
            }

            query += " LIMIT 1";

            args.AddRange(enginePreference.Arguments);
            return FindWithQuery<PlayerScoreRecord>(query, args.ToArray());
        }

        public PlayerScoreRecord QueryPlayerSongHighestPercentageForSelection(
            HashWrapper songChecksum,
            Guid playerId,
            Instrument instrument,
            bool highestDifficultyOnly,
            bool currentDifficultyOnly,
            Difficulty currentDifficulty,
            VocalChartSelection? selection,
            Guid? preferredEnginePresetId = null
        )
        {
            if (instrument == Instrument.PartyVocals && !selection.HasValue)
                return null;

            string query =
                @"SELECT PlayerScores.* FROM PlayerScores
                INNER JOIN GameRecords
                    ON PlayerScores.GameRecordId = GameRecords.Id
                WHERE GameRecords.SongChecksum = ?
                    AND PlayerScores.PlayerId = ?
                    AND PlayerScores.Instrument = ?
                    AND PlayerScores.IsReplay = 0";

            var args = new List<object> { songChecksum.HashBytes, playerId, (int) instrument };
            if (instrument == Instrument.PartyVocals)
            {
                query += $" AND ({GetVocalSelectionSql("PlayerScores")}) = ?";
                args.Add((int) selection.Value);
            }

            if (currentDifficultyOnly)
            {
                query += " AND PlayerScores.Difficulty = ?";
                args.Add((int) currentDifficulty);
            }

            var enginePreference = GetEnginePreferenceOrderBy("PlayerScores", preferredEnginePresetId);
            if (highestDifficultyOnly)
            {
                query += $" ORDER BY {enginePreference.OrderBy}PlayerScores.Difficulty DESC, PlayerScores.Percent DESC, PlayerScores.Score DESC, IsFc DESC";
            }
            else
            {
                query += $" ORDER BY {enginePreference.OrderBy}PlayerScores.Percent DESC, PlayerScores.Score DESC, IsFc DESC";
            }

            query += " LIMIT 1";

            args.AddRange(enginePreference.Arguments);
            return FindWithQuery<PlayerScoreRecord>(query, args.ToArray());
        }

        public List<SongRecord> QueryMostPlayedSongs(int maxCount)
        {
            return
                DeferredQuery<GameRecord>(
                    $@"SELECT Id, SongChecksum, COUNT(SongChecksum) AS `Count` FROM GameRecords
                    WHERE PlayedWithReplay = 0
                    GROUP BY SongChecksum
                    ORDER BY `Count` DESC
                    LIMIT {maxCount}"
                )
                .Select((record) => new SongRecord(record.Id, record.SongChecksum))
                .ToList();
        }

        public List<PlayCountRecord> QueryPlayerMostPlayedSongs(YargProfile profile, SortOrdering ordering)
        {
            if (profile.CurrentInstrument == Instrument.PartyVocals)
            {
                string selectionKey = GetVocalSelectionSql("ps");
                return Query<PlayCountRecord>(
                    $@"SELECT gr.SongChecksum, COUNT(gr.Id) AS Count, ({selectionKey}) AS VocalChartSelection
                    FROM PlayerScores ps
                    INNER JOIN GameRecords gr ON ps.GameRecordId = gr.Id
                    WHERE ps.PlayerId = ? AND ps.Instrument = ? AND ps.IsReplay = 0
                        AND ({selectionKey}) IS NOT NULL
                    GROUP BY gr.SongChecksum, {selectionKey}
                    ORDER BY Count {ordering.ToQueryString()}",
                    profile.Id, (int) Instrument.PartyVocals);
            }

            var query =
                @"SELECT GameRecords.SongChecksum, COUNT(GameRecords.Id) AS Count from GameRecords, PlayerScores
                WHERE PlayerScores.GameRecordId = GameRecords.Id
                    AND PlayerScores.PlayerId = ?
                    AND PlayerScores.IsReplay = 0";

            var drumInstruments = MidiDrumkitHelper.GetInstruments(profile.GameMode);
            bool useAggregateDrums = drumInstruments != null;

            if (useAggregateDrums)
            {
                query += $" AND PlayerScores.Instrument {BuildInstrumentInClause(drumInstruments)} ";
            }
            // If the profile instrument is bad, we can still return all scores for the profile
            else if (profile.HasValidInstrument)
            {
                query += " AND PlayerScores.Instrument = ? ";
            }

            query +=
                $@"GROUP BY GameRecords.SongChecksum
                ORDER BY Count {ordering.ToQueryString()}";

            if (useAggregateDrums)
            {
                var parameters = new List<object> { profile.Id };
                parameters.AddRange(BuildInstrumentParams(drumInstruments));
                return _db.Query<PlayCountRecord>(query, parameters.ToArray());
            }

            if (profile.HasValidInstrument)
            {
                return _db.Query<PlayCountRecord>(
                    query,
                    profile.Id,
                    (int) profile.CurrentInstrument
                );
            }

            return _db.Query<PlayCountRecord>(
                query,
                profile.Id
            );
        }

        public List<PlayerScoreWithChecksum> QueryPlayerBestStars(
            YargProfile profile,
            HighScoreHistoryMode mode,
            IEnumerable<HashWrapper> currentLibrarySongHashes,
            int libraryRevision,
            Guid? preferredEnginePresetId = null)
        {
            SetCurrentLibrarySongHashes(currentLibrarySongHashes, libraryRevision);

            bool currentDifficultyOnly = mode is
                HighScoreHistoryMode.HighestPercentageCurrentDifficulty or
                HighScoreHistoryMode.HighestScoreCurrentDifficulty;

            string difficultyFilter = currentDifficultyOnly ? " AND ps.Difficulty = ?" : "";
            var enginePreference = GetEnginePreferenceOrderBy("ps", preferredEnginePresetId);
            string orderBy = mode switch
            {
                HighScoreHistoryMode.HighestPercentageOverall =>
                    "ps.Percent DESC, ps.Score DESC, ps.IsFc DESC",
                HighScoreHistoryMode.HighestPercentageDifficulty =>
                    "ps.Difficulty DESC, ps.Percent DESC, ps.Score DESC, ps.IsFc DESC",
                HighScoreHistoryMode.HighestScoreOverall =>
                    "ps.Score DESC",
                HighScoreHistoryMode.HighestScoreDifficulty =>
                    "ps.Difficulty DESC, ps.Score DESC",
                HighScoreHistoryMode.HighestPercentageCurrentDifficulty =>
                    "ps.Percent DESC, ps.Score DESC, ps.IsFc DESC",
                HighScoreHistoryMode.HighestScoreCurrentDifficulty =>
                    "ps.Score DESC",
                _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null)
            };

            bool needsVocalCategory = profile.CurrentInstrument == Instrument.PartyVocals;
            string selectionKey = needsVocalCategory ? GetVocalSelectionSql("ps") : "NULL";
            string selectionFilter = needsVocalCategory ? $" AND ({selectionKey}) IS NOT NULL" : string.Empty;

            orderBy = enginePreference.OrderBy + orderBy;

            string query = $@"WITH RankedScores AS (
                    SELECT ps.*, gr.SongChecksum,
                        ROW_NUMBER() OVER (
                            PARTITION BY gr.SongChecksum, {selectionKey}
                            ORDER BY {orderBy}
                        ) AS ScoreRank
                    FROM CurrentLibrarySongHashes library
                    INNER JOIN GameRecords gr
                        ON gr.SongChecksum = library.SongChecksum
                    INNER JOIN PlayerScores ps
                        ON ps.GameRecordId = gr.Id
                    WHERE ps.PlayerId = ?
                        AND ps.Instrument = ?{difficultyFilter}
                        AND ps.IsReplay = 0{selectionFilter}
                )
                SELECT * FROM RankedScores WHERE ScoreRank = 1";

            var parameters = new List<object>(enginePreference.Arguments)
            {
                profile.Id,
                (int) profile.CurrentInstrument
            };
            if (currentDifficultyOnly)
            {
                parameters.Add((int) profile.CurrentDifficulty);
            }

            return Query<PlayerScoreWithChecksum>(query, parameters.ToArray());
        }

        public List<PlayerScoreWithChecksum> QueryPlayerBestStarsForInstruments(
            YargProfile profile,
            IReadOnlyList<Instrument> instruments,
            HighScoreHistoryMode mode,
            IEnumerable<HashWrapper> currentLibrarySongHashes,
            int libraryRevision,
            Guid? preferredEnginePresetId = null)
        {
            SetCurrentLibrarySongHashes(currentLibrarySongHashes, libraryRevision);

            bool currentDifficultyOnly = mode is
                HighScoreHistoryMode.HighestPercentageCurrentDifficulty or
                HighScoreHistoryMode.HighestScoreCurrentDifficulty;

            string inClause = BuildInstrumentInClause(instruments);
            string difficultyFilter = currentDifficultyOnly ? " AND ps.Difficulty = ?" : "";
            var enginePreference = GetEnginePreferenceOrderBy("ps", preferredEnginePresetId);
            string orderBy = mode switch
            {
                HighScoreHistoryMode.HighestPercentageOverall =>
                    "ps.Percent DESC, ps.IsFc DESC",
                HighScoreHistoryMode.HighestPercentageDifficulty =>
                    "ps.Difficulty DESC, ps.Percent DESC, ps.IsFc DESC",
                HighScoreHistoryMode.HighestScoreOverall =>
                    "ps.Score DESC",
                HighScoreHistoryMode.HighestScoreDifficulty =>
                    "ps.Difficulty DESC, ps.Score DESC",
                HighScoreHistoryMode.HighestPercentageCurrentDifficulty =>
                    "ps.Percent DESC, ps.IsFc DESC",
                HighScoreHistoryMode.HighestScoreCurrentDifficulty =>
                    "ps.Score DESC",
                _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, null)
            };

            bool needsVocalCategory = instruments.Contains(Instrument.PartyVocals);
            string selectionKey = needsVocalCategory ? GetVocalSelectionSql("ps") : "NULL";
            string selectionFilter = needsVocalCategory ? $" AND (ps.Instrument <> {(int) Instrument.PartyVocals} OR ({selectionKey}) IS NOT NULL)" : string.Empty;

            orderBy = enginePreference.OrderBy + orderBy;

            string query = $@"WITH RankedScores AS (
                    SELECT ps.*, gr.SongChecksum,
                        ROW_NUMBER() OVER (
                            PARTITION BY gr.SongChecksum, {selectionKey}
                            ORDER BY {orderBy}
                        ) AS ScoreRank
                    FROM CurrentLibrarySongHashes library
                    INNER JOIN GameRecords gr
                        ON gr.SongChecksum = library.SongChecksum
                    INNER JOIN PlayerScores ps
                        ON ps.GameRecordId = gr.Id
                    WHERE ps.PlayerId = ?
                        AND ps.Instrument {inClause}{difficultyFilter}
                        AND ps.IsReplay = 0{selectionFilter}
                )
                SELECT * FROM RankedScores WHERE ScoreRank = 1";

            var parameters = new List<object>(enginePreference.Arguments) { profile.Id };
            parameters.AddRange(BuildInstrumentParams(instruments));
            if (currentDifficultyOnly)
            {
                parameters.Add((int) profile.CurrentDifficulty);
            }
            return Query<PlayerScoreWithChecksum>(query, parameters.ToArray());
        }

        public PlayerScoreRecord QueryPlayerSongHighScoreForInstruments(
            HashWrapper songChecksum,
            Guid playerId,
            IReadOnlyList<Instrument> instruments,
            bool highestDifficultyOnly,
            Guid? preferredEnginePresetId = null)
        {
            string inClause = BuildInstrumentInClause(instruments);
            string query =
                $@"SELECT * FROM PlayerScores
                INNER JOIN GameRecords
                    ON PlayerScores.GameRecordId = GameRecords.Id
                WHERE GameRecords.SongChecksum = ?
                    AND PlayerScores.PlayerId = ?
                    AND PlayerScores.Instrument {inClause}
                    AND PlayerScores.IsReplay = 0";

            var enginePreference = GetEnginePreferenceOrderBy("PlayerScores", preferredEnginePresetId);
            if (highestDifficultyOnly)
            {
                query += $" ORDER BY {enginePreference.OrderBy}PlayerScores.Difficulty DESC, PlayerScores.Score DESC";
            }
            else
            {
                query += $" ORDER BY {enginePreference.OrderBy}PlayerScores.Score DESC";
            }

            query += " LIMIT 1";

            var parameters = new List<object> { songChecksum.HashBytes, playerId };
            parameters.AddRange(BuildInstrumentParams(instruments));
            parameters.AddRange(enginePreference.Arguments);

            return FindWithQuery<PlayerScoreRecord>(query, parameters.ToArray());
        }

        public PlayerScoreRecord QueryPlayerSongHighestPercentageForInstruments(
            HashWrapper songChecksum,
            Guid playerId,
            IReadOnlyList<Instrument> instruments,
            bool highestDifficultyOnly,
            Guid? preferredEnginePresetId = null)
        {
            string inClause = BuildInstrumentInClause(instruments);
            string query =
                $@"SELECT * FROM PlayerScores
                INNER JOIN GameRecords
                    ON PlayerScores.GameRecordId = GameRecords.Id
                WHERE GameRecords.SongChecksum = ?
                    AND PlayerScores.PlayerId = ?
                    AND PlayerScores.Instrument {inClause}
                    AND PlayerScores.IsReplay = 0";

            var enginePreference = GetEnginePreferenceOrderBy("PlayerScores", preferredEnginePresetId);
            if (highestDifficultyOnly)
            {
                query += $" ORDER BY {enginePreference.OrderBy}PlayerScores.Difficulty DESC, PlayerScores.Percent DESC, IsFc DESC";
            }
            else
            {
                query += $" ORDER BY {enginePreference.OrderBy}PlayerScores.Percent DESC, IsFc DESC";
            }

            query += " LIMIT 1";

            var parameters = new List<object> { songChecksum.HashBytes, playerId };
            parameters.AddRange(BuildInstrumentParams(instruments));
            parameters.AddRange(enginePreference.Arguments);

            return FindWithQuery<PlayerScoreRecord>(query, parameters.ToArray());
        }

        #endregion
    }

    public static class SortOrderingExtensions
    {
        public static string ToQueryString(this SortOrdering ordering)
        {
            return ordering switch
            {
                SortOrdering.Ascending => "ASC",
                SortOrdering.Descending => "DESC",
                _ => throw new Exception("Invalid ordering"),
            };
        }
    }
}
