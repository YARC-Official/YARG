using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Game;
using YARG.Core.Logging;
using YARG.Core.Song;
using YARG.Helpers;
using YARG.Helpers.Extensions;
using YARG.Player;
using YARG.Settings;
using YARG.Settings.Customization;
using YARG.Song;

namespace YARG.Scores
{
    public enum PerformanceCriteria
    {
        Percentage,
        Score,
    }

    public enum PerformanceSearchArea
    {
        AllDifficulties,
        HighestPlayedDifficulty,
        CurrentDifficultyOnly,
    }

    public enum HighScoreHistoryMode
    {
        HighestPercentageOverall = 0,
        HighestPercentageDifficulty = 1,
        HighestPercentageCurrentDifficulty = 2,
        HighestScoreOverall = 3,
        HighestScoreDifficulty = 4,
        HighestScoreCurrentDifficulty = 5,
    }

    public readonly struct InstrumentScoreSlot
    {
        public readonly Instrument Instrument;
        public readonly PlayerScoreRecord Record;

        public InstrumentScoreSlot(Instrument instrument, PlayerScoreRecord record)
        {
            Instrument = instrument;
            Record = record;
        }
    }

    public static class ScoreContainer
    {
        public static string ScoreDirectory { get; private set; }
        public static string ScoreReplayDirectory { get; private set; }
        public static int Revision { get; private set; }
        public static CareerDatabase Careers { get; private set; }

        private static string _scoreDatabaseFile;

        private static ScoreDatabase _db;

        private static readonly Dictionary<(HashWrapper Song, VocalChartSelection? Selection), PlayerScoreRecord> PlayerHighScores = new();
        private static readonly Dictionary<(HashWrapper Song, VocalChartSelection? Selection), PlayerScoreRecord> PlayerHighPercentages = new();
        private static readonly Dictionary<HashWrapper, GameRecord> BandHighScores = new();

        private static Guid       _currentPlayerId;
        private static string     _currentInstrumentSetKey = string.Empty;
        private static Difficulty _currentDifficulty = Difficulty.Easy;
        private static HighScoreHistoryMode _currentHighScoreHistoryMode;
        private static bool       _scoresWereFetched;

        private static bool HighestDifficultyOnly
            => SettingsManager.Settings.HighScoreHistory is
                HighScoreHistoryMode.HighestPercentageDifficulty or
                HighScoreHistoryMode.HighestScoreDifficulty;

        private static bool CurrentDifficultyOnly
            => SettingsManager.Settings.HighScoreHistory is
                HighScoreHistoryMode.HighestPercentageCurrentDifficulty or
                HighScoreHistoryMode.HighestScoreCurrentDifficulty;

        private static bool UseHighestScore
            => SettingsManager.Settings.HighScoreHistory is
                HighScoreHistoryMode.HighestScoreOverall or
                HighScoreHistoryMode.HighestScoreDifficulty or
                HighScoreHistoryMode.HighestScoreCurrentDifficulty;

        private static bool AllowScoresWithBots => SettingsManager.Settings.SaveScoresWithBots.Value;

        public static void Init()
        {
            ScoreDirectory = Path.Combine(PathHelper.PersistentDataPath, "scores");
            ScoreReplayDirectory = Path.Combine(ScoreDirectory, "replays");

            _scoreDatabaseFile = Path.Combine(ScoreDirectory, "scores.db");

            try
            {
                // Ensure the directories exist
                Directory.CreateDirectory(ScoreDirectory);
                Directory.CreateDirectory(ScoreReplayDirectory);

                _db = new ScoreDatabase(_scoreDatabaseFile);
                Careers = _db.Careers;
                FetchBandHighScores();
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to setup ScoreContainer");
            }
        }

        public static void Destroy()
        {
            _db.Dispose();
        }

        private static void FetchBandHighScores()
        {
            try
            {
                BandHighScores.Clear();

                var highScores = _db.QueryBandHighScores();
                foreach (var record in highScores)
                {
                    BandHighScores.Add(HashWrapper.Create(record.SongChecksum), record);
                }
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to load all GameRecords from database.");
            }
        }

        public static bool IsBandScoreValid(float songSpeed, IEnumerable<YargPlayer> players)
        {
            var activePlayers = players.Where(player => !player.SittingOut && player.IsActive).ToList();
            var humanPlayers = activePlayers.Where(player => !player.Profile.IsBot).ToList();

            return humanPlayers.Count > 0 &&
                humanPlayers.All(player => IsSoloScoreValid(songSpeed, player)) &&
                (AllowScoresWithBots || activePlayers.Count == humanPlayers.Count);
        }

        public static bool IsSoloScoreValid(float songSpeed, YargPlayer player) =>
            songSpeed >= 1.0f && !player.Profile.IsBot && player.IsScoreValid;

        public static void RecordScore(GameRecord gameRecord, List<PlayerScoreRecord> playerEntries)
        {
            try
            {
                // Add the game record
                gameRecord.GameVersion = GlobalVariables.Instance.CurrentVersion;
                _db.InsertBandRecord(gameRecord);

                // Assign the proper score entry IDs and checksums
                foreach (var playerEntry in playerEntries)
                {
                    playerEntry.GameRecordId = gameRecord.Id;
                    // Record the player's info in the "Players" table

                    if (!playerEntry.IsReplay)
                    {
                        string name = PlayerContainer.GetProfileById(playerEntry.PlayerId)?.Name;
                        if (name == null)
                        {
                            name = PlayerContainer.Players.FirstOrDefault(
                                player => player.Profile.Id == playerEntry.PlayerId)?.Profile.Name;
                        }
                        if (name != null)
                        {
                            RecordPlayerInfo(playerEntry.PlayerId, name);
                        }
                    }
                }

                _db.InsertSoloRecords(playerEntries);

                // Update cached high scores
                var songChecksum = HashWrapper.Create(gameRecord.SongChecksum);
                UpdateBandHighScore(songChecksum);

                if (playerEntries.Count == 1)
                {
                    // Player high scores are only relevant if there is a single player
                    UpdatePlayerHighScores(songChecksum, playerEntries.First());
                }
                else
                {
                    InvalidateScoreCache();
                }

                SongContainer.InvalidateStarsCache();
                Revision++;
                YargLogger.LogInfo("Recorded score for song.");

                try
                {
                    CommitCareerCompletion(gameRecord, playerEntries);
                }
                catch (Exception ce)
                {
                    YargLogger.LogException(ce, "Failed to commit career completion.");
                }
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to add score into database.");
            }
        }

        /// <summary>
        /// Link a freshly recorded score to the active career, if any: commit the song completion
        /// (one row per player) and fire the progress sync. A score counts toward career only if it
        /// is linked by this committed completion row.
        /// </summary>
        private static void CommitCareerCompletion(GameRecord gameRecord, List<PlayerScoreRecord> playerEntries)
        {
            var context = GlobalVariables.State.CurrentCareer;
            if (context is null)
            {
                return;
            }

            // Careers cannot be played with replays or bots.
            if (gameRecord.PlayedWithReplay || gameRecord.HasBots || playerEntries.Any(entry => entry.IsReplay))
            {
                YargLogger.LogInfo("Career: skipping completion, replay or bot play is not allowed for careers.");
                return;
            }

            var participants = playerEntries.Select(entry => entry.PlayerId).Distinct().ToList();
            if (participants.Count == 0 ||
                participants.Any(id => PlayerContainer.GetProfileById(id)?.IsBot == true))
            {
                YargLogger.LogInfo("Career: skipping completion, no valid human players.");
                return;
            }

            var career = CustomContentManager.Careers.DefaultPresets
                .Concat(CustomContentManager.Careers.CustomPresets)
                .FirstOrDefault(c => c.Id == context.CareerId);
            if (career is null)
            {
                YargLogger.LogFormatError("Career: cannot find career content for ID {0}, skipping completion.", context.CareerId);
                return;
            }

            // Verify completion is valid for this career context
            var contextTier = career.Tiers.FirstOrDefault(tier => tier.Id == context.TierId);
            if (contextTier is null ||
                context.SongIndex < 0 ||
                context.SongIndex >= contextTier.Songs.Length ||
                contextTier.Songs[context.SongIndex].Id != context.CareerSongId)
            {
                YargLogger.LogFormatError("Career: context does not match career content (tier {0}), skipping completion.",
                    context.TierId);
                return;
            }

            var careerSong = contextTier.Songs[context.SongIndex];
            if (careerSong.SongEntry is null ||
                !careerSong.SongEntry.Hash.HashBytes.SequenceEqual(gameRecord.SongChecksum))
            {
                YargLogger.LogFormatError("Career: played song does not match career song {0}, skipping completion.",
                    context.CareerSongId);
                return;
            }

            // The save belongs to the set of players who actually played this song.
            var saveId = Careers.GetOrCreateSave(career.Id, career.Version, participants);

            var commit = new CareerSongCompletionCommit
            {
                CareerSaveId = saveId,
                CareerId = career.Id,
                TierId = context.TierId,
                TierIndex = context.TierIndex,
                CareerSongId = context.CareerSongId,
                SongIndex = context.SongIndex,
                SongChecksum = gameRecord.SongChecksum,
                GameRecordId = gameRecord.Id,
                BandStars = gameRecord.BandStars.GetStarCount(),
                BandScore = gameRecord.BandScore,
                CompletedAt = DateTime.Now,
                Source = CareerCompletionSource.SingleSong,
            };

            Careers.CommitSongCompletion(commit);
            career.SyncProgress(Careers, saveId);
        }

        private static void UpdateBandHighScore(HashWrapper songChecksum)
        {
            BandHighScores[songChecksum] = _db.QueryBandSongHighScore(songChecksum);
        }

        private static void UpdatePlayerHighScores(HashWrapper songChecksum, PlayerScoreRecord newScore)
        {
            var selection = newScore.GetEffectiveVocalChartSelection();
            var bestScore = _db.QueryPlayerSongHighScoreForSelection(
                songChecksum, newScore.PlayerId, newScore.Instrument, HighestDifficultyOnly, CurrentDifficultyOnly, newScore.Difficulty, selection);
            var bestPercent = _db.QueryPlayerSongHighestPercentageForSelection(
                songChecksum, newScore.PlayerId, newScore.Instrument, HighestDifficultyOnly, CurrentDifficultyOnly, newScore.Difficulty, selection);

            if (_scoresWereFetched &&
                _currentPlayerId == newScore.PlayerId &&
                InstrumentSetContains(_currentInstrumentSetKey, newScore.Instrument) &&
                (!CurrentDifficultyOnly || _currentDifficulty == newScore.Difficulty))
            {
                if (bestScore is not null)
                    UpdateBestScoreCache(songChecksum, bestScore);

                if (bestPercent is not null)
                    UpdateBestPercentCache(songChecksum, bestPercent);
            }
        }

        public static void RecordPlayerInfo(Guid id, string name)
        {
            _db.InsertPlayerRecord(id, name);
        }

        public static List<GameRecord> GetAllGameRecords()
        {
            try
            {
                return _db.QueryAllScoresByDate();
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to load all GameRecords from database.");
            }

            return null;
        }

        public static List<PlayerScoreRecord> GetAllPlayerScoreRecords()
        {
            try
            {
                return _db.QueryAllPlayerScoreRecords();
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to load all PlayerScoreRecords from database.");
            }

            return null;
        }

        public static List<PlayerScoreRecord> GetAllScoresByPlayerId(Guid id)
        {
            try
            {
                return _db.QueryPlayerScores(id);
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to load all PlayerScoreRecords from database");
            }

            return null;
        }

        public static List<PlayerScoreWithChecksum> GetAllScoresWithChecksumsByPlayerId(Guid id)
        {
            try
            {
                return _db.QueryPlayerScoresWithChecksums(id);
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to load all PlayerScoreRecords with song checksums from database");
            }

            return null;
        }

        public static List<PlayerScoreWithChecksum> GetScoresInCurrentLibraryByPlayerId(Guid id)
        {
            try
            {
                return _db.QueryPlayerScoresInCurrentLibrary(
                    id,
                    SongContainer.SongsByHash.Keys,
                    SongContainer.LibraryRevision);
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to load current-library scores from database.");
            }

            return null;
        }

        /// <summary>
        /// Get the highest score (in points) for a specific song, player and instrument.
        /// If `allowCacheUpdate` is true, all high scores for the player and instrument will be fetched from the database and cached, to speed up subsequent player high score requests.
        /// </summary>
        /// <param name="songChecksum">The ID of the song to retrieve a high score for.</param>
        /// <param name="playerId">The ID of the player profile to retrieve a high score for.</param>
        /// <param name="instrument">The instrument to retrieve a high score for.</param>
        /// <param name="allowCacheUpdate">Sets whether all high scores for this player and instrument should be cached. Set this to true when fetching a large number of high scores for the same player and instrument
        /// (such as when displaying high scores on the Music Library). Set this to false when fetching multiple high scores for different players in a row.</param>
        /// <returns>The highest score for the provided song, player and instrument, or null if no high score exists.</returns>
        public static PlayerScoreRecord GetHighScore(HashWrapper songChecksum, Guid playerId, Instrument instrument, bool allowCacheUpdate = true)
            => GetHighScoreForSelection(songChecksum, playerId, instrument,
                ResolveScoreSelection(songChecksum, playerId, instrument), allowCacheUpdate);

        public static PlayerScoreRecord GetHighScoreForSelection(HashWrapper songChecksum, Guid playerId,
            Instrument instrument, VocalChartSelection? selection, bool allowCacheUpdate = true)
        {
            if (allowCacheUpdate)
                FetchHighScores(playerId, new[] { instrument });

            if (instrument == Instrument.PartyVocals && !selection.HasValue)
                return null;
            if (instrument != Instrument.PartyVocals)
                selection = null;

            if (IsCacheCurrentFor(playerId, BuildInstrumentSetKey(instrument)))
                return PlayerHighScores.GetValueOrDefault((songChecksum, selection));

            return GetHighScoreFromDatabase(songChecksum, playerId, instrument, selection);
        }

        public static GameRecord GetBandHighScore(HashWrapper songChecksum)
        {
            return BandHighScores.GetValueOrDefault(songChecksum);
        }

        public static PlayerScoreRecord GetPreferredHighScore(HashWrapper songChecksum, Guid playerId, Instrument instrument, bool allowCacheUpdate = true)
        {
            return UseHighestScore
                ? GetHighScore(songChecksum, playerId, instrument, allowCacheUpdate)
                : GetBestPercentageScore(songChecksum, playerId, instrument, allowCacheUpdate);
        }

        public static PlayerScoreRecord GetPreferredHighScoreForSelection(HashWrapper songChecksum, Guid playerId,
            Instrument instrument, VocalChartSelection? selection, bool allowCacheUpdate = true)
        {
            return UseHighestScore
                ? GetHighScoreForSelection(songChecksum, playerId, instrument, selection, allowCacheUpdate)
                : GetBestPercentageScoreForSelection(songChecksum, playerId, instrument, selection, allowCacheUpdate);
        }

        public static bool UseBandHighScoresForCurrentPlayers
            => PlayerContainer.Players.Count(player => !player.Profile.IsBot) != 1;

        public static void GetPreferredHighScoresForCurrentPlayers(
            HashWrapper songChecksum,
            out PlayerScoreRecord playerScoreRecord,
            out GameRecord bandScoreRecord)
        {
            playerScoreRecord = null;
            bandScoreRecord = null;

            var player = PlayerContainer.Players.FirstOrDefault(entry => !entry.Profile.IsBot);
            if (player is null || UseBandHighScoresForCurrentPlayers)
            {
                bandScoreRecord = GetBandHighScore(songChecksum);
                return;
            }

            var drumInstruments = MidiDrumkitHelper.GetInstruments(player.Profile.GameMode);
            playerScoreRecord = drumInstruments != null
                ? GetPreferredHighScoreForInstruments(
                    songChecksum, player.Profile.Id, drumInstruments)
                : GetPreferredHighScore(
                    songChecksum, player.Profile.Id, player.Profile.CurrentInstrument);
        }

        public static List<InstrumentScoreSlot> GetPreferredHighScoresForActiveInstruments(HashWrapper songChecksum)
        {
            List<InstrumentScoreSlot> records = new();
            List<Instrument[]> activeInstrumentGroups = new();

            foreach (YargPlayer player in PlayerContainer.Players)
            {
                if (player.Profile.IsBot)
                {
                    continue;
                }

                Instrument[] instruments = MidiDrumkitHelper.GetInstruments(player.Profile.GameMode)
                    ?? new[] { player.Profile.CurrentInstrument };
                if (!ContainsInstrumentGroup(activeInstrumentGroups, instruments))
                {
                    activeInstrumentGroups.Add(instruments);
                }
            }

            foreach (Instrument[] instruments in activeInstrumentGroups)
            {
                PlayerScoreRecord bestRecord = null;
                foreach (YargPlayer player in PlayerContainer.Players)
                {
                    if (player.Profile.IsBot)
                    {
                        continue;
                    }

                    PlayerScoreRecord record = GetPreferredHighScoreForInstruments(
                        songChecksum,
                        player.Profile.Id,
                        instruments,
                        allowCacheUpdate: false);
                    if (record != null && IsPreferredRecord(record, bestRecord))
                    {
                        bestRecord = record;
                    }
                }

                records.Add(new InstrumentScoreSlot(instruments[0], bestRecord));
            }

            return records;
        }

        private static bool ContainsInstrumentGroup(List<Instrument[]> groups, Instrument[] instruments)
        {
            foreach (Instrument[] group in groups)
            {
                if (group.Length != instruments.Length)
                {
                    continue;
                }

                bool matches = true;
                for (int i = 0; i < group.Length; i++)
                {
                    if (group[i] != instruments[i])
                    {
                        matches = false;
                        break;
                    }
                }

                if (matches)
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsPreferredRecord(PlayerScoreRecord candidate, PlayerScoreRecord current)
        {
            return UseHighestScore
                ? IsBetterScore(candidate, current)
                : IsBetterPercentage(candidate, current);
        }

        private static Difficulty CurrentDifficultyOf(Guid playerId) =>
            PlayerContainer.GetProfileById(playerId)?.CurrentDifficulty ?? Difficulty.Expert;

        private static PlayerScoreRecord GetHighScoreFromDatabase(HashWrapper songChecksum, Guid playerId,
            Instrument instrument, VocalChartSelection? selection)
        {
            try
            {
                return _db.QueryPlayerSongHighScoreForSelection(
                    songChecksum, playerId, instrument, HighestDifficultyOnly, CurrentDifficultyOnly,
                    CurrentDifficultyOf(playerId), selection);
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, $"Failed to load high score from database for player with ID {playerId}.");
                return null;
            }
        }

        /// <summary>
        /// Get the highest score percentage (regardless of points) for a specific song, player and instrument.
        /// Note that this can be different from the highest score in points, as it is possible to get a higher percentage with a lower score.
        /// If `allowCacheUpdate` is true, all high scores for the player and instrument will be fetched from the database and cached, to speed up subsequent player high score requests.
        /// </summary>
        /// <param name="songChecksum">The ID of the song to retrieve a high score for.</param>
        /// <param name="playerId">The ID of the player profile to retrieve a high score for.</param>
        /// <param name="instrument">The instrument to retrieve a high score for.</param>
        /// <param name="allowCacheUpdate">Sets whether all high scores for this player and instrument should be cached. Set this to true when fetching a large number of high scores for the same player and instrument
        /// (such as when displaying high scores on the Music Library). Set this to false when fetching multiple high scores for different players in a row.</param>
        /// <returns>The highest score percentage for the provided song, player and instrument, or null if no high score exists.</returns>
        public static PlayerScoreRecord GetBestPercentageScore(HashWrapper songChecksum, Guid playerId, Instrument instrument, bool allowCacheUpdate = true)
            => GetBestPercentageScoreForSelection(songChecksum, playerId, instrument,
                ResolveScoreSelection(songChecksum, playerId, instrument), allowCacheUpdate);

        public static PlayerScoreRecord GetBestPercentageScoreForSelection(HashWrapper songChecksum, Guid playerId,
            Instrument instrument, VocalChartSelection? selection, bool allowCacheUpdate = true)
        {
            if (allowCacheUpdate)
                FetchHighScores(playerId, new[] { instrument });

            if (instrument == Instrument.PartyVocals && !selection.HasValue)
                return null;
            if (instrument != Instrument.PartyVocals)
                selection = null;

            if (IsCacheCurrentFor(playerId, BuildInstrumentSetKey(instrument)))
                return PlayerHighPercentages.GetValueOrDefault((songChecksum, selection));

            return GetHighestPercentageFromDatabase(songChecksum, playerId, instrument, selection);
        }

        private static PlayerScoreRecord GetHighestPercentageFromDatabase(HashWrapper songChecksum, Guid playerId,
            Instrument instrument, VocalChartSelection? selection)
        {
            try
            {
                return _db.QueryPlayerSongHighestPercentageForSelection(
                    songChecksum, playerId, instrument, HighestDifficultyOnly, CurrentDifficultyOnly,
                    CurrentDifficultyOf(playerId), selection);
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, $"Failed to load high score from database for player with ID {playerId}.");
                return null;
            }
        }

        private static bool IsCacheCurrentFor(Guid playerId, string instrumentSetKey)
        {
            return _scoresWereFetched &&
                _currentPlayerId == playerId &&
                _currentInstrumentSetKey == instrumentSetKey &&
                _currentDifficulty == CurrentDifficultyOf(playerId) &&
                _currentHighScoreHistoryMode == SettingsManager.Settings.HighScoreHistory;
        }

        private static void FetchHighScores(Guid playerId, IReadOnlyList<Instrument> instruments)
        {
            if (instruments == null || instruments.Count == 0) return;

            var currentDifficulty = CurrentDifficultyOf(playerId);
            var currentHighScoreHistoryMode = SettingsManager.Settings.HighScoreHistory;
            string instrumentKey = BuildInstrumentSetKey(instruments);

            if (IsCacheCurrentFor(playerId, instrumentKey))
            {
                // Already cached. No need to fetch again from the database.
                return;
            }

            try
            {
                PlayerHighScores.Clear();
                PlayerHighPercentages.Clear();

                var checksums = _db.QuerySongChecksums();
                var checksumByRecordId = new Dictionary<int, byte[]>(checksums.Count);
                foreach (var record in checksums)
                {
                    checksumByRecordId[record.RecordId] = record.SongChecksum;
                }

                foreach (var instrument in instruments)
                {
                     var highScores = _db.QueryPlayerHighScores(
                          playerId, instrument, HighestDifficultyOnly, CurrentDifficultyOnly, currentDifficulty,
                          SongContainer.SongsByHash.Keys, SongContainer.LibraryRevision);
                    foreach (var score in highScores)
                    {
                        if (!checksumByRecordId.TryGetValue(score.GameRecordId, out var checksum))
                            continue;

                        var hash = HashWrapper.Create(checksum);
                        UpdateBestScoreCache(hash, score);
                    }
                }

                foreach (var instrument in instruments)
                {
                     var highPercentages = _db.QueryPlayerHighestPercentages(
                          playerId, instrument, HighestDifficultyOnly, CurrentDifficultyOnly, currentDifficulty,
                          SongContainer.SongsByHash.Keys, SongContainer.LibraryRevision);
                    foreach (var score in highPercentages)
                    {
                        if (!checksumByRecordId.TryGetValue(score.GameRecordId, out var checksum))
                            continue;

                        var hash = HashWrapper.Create(checksum);
                        UpdateBestPercentCache(hash, score);
                    }
                }

                _currentPlayerId = playerId;
                _currentDifficulty = currentDifficulty;
                _currentHighScoreHistoryMode = currentHighScoreHistoryMode;
                _currentInstrumentSetKey = instrumentKey;
                _scoresWereFetched = true;
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to load high score from database.");
            }
        }

        private static void UpdateBestScoreCache(HashWrapper songChecksum, PlayerScoreRecord candidate)
        {
            var key = (songChecksum, candidate.GetEffectiveVocalChartSelection());
            if (!PlayerHighScores.TryGetValue(key, out var current) || IsBetterScore(candidate, current))
            {
                PlayerHighScores[key] = candidate;
            }
        }

        private static void UpdateBestPercentCache(HashWrapper songChecksum, PlayerScoreRecord candidate)
        {
            var key = (songChecksum, candidate.GetEffectiveVocalChartSelection());
            if (!PlayerHighPercentages.TryGetValue(key, out var current) || IsBetterPercentage(candidate, current))
            {
                PlayerHighPercentages[key] = candidate;
            }
        }

        private static bool IsBetterScore(PlayerScoreRecord candidate, PlayerScoreRecord current)
        {
            if (current == null)
                return true;

            if (HighestDifficultyOnly && candidate.Difficulty != current.Difficulty)
                return candidate.Difficulty > current.Difficulty;

            return candidate.Score > current.Score;
        }

        private static bool IsBetterPercentage(PlayerScoreRecord candidate, PlayerScoreRecord current)
        {
            if (current == null)
                return true;

            if (HighestDifficultyOnly && candidate.Difficulty != current.Difficulty)
                return candidate.Difficulty > current.Difficulty;

            float candidatePercent = candidate.GetPercent();
            float currentPercent = current.GetPercent();
            if (candidatePercent != currentPercent)
                return candidatePercent > currentPercent;

            if (candidate.Score != current.Score)
                return candidate.Score > current.Score;

            return candidate.IsFc && !current.IsFc;
        }

        internal static VocalChartSelection GetRequestedVocalChartSelection()
            => PlayerContainer.GetPartyVocalsChartPreference() == PartyVocalsChartPreference.Solo
                ? VocalChartSelection.Solo : VocalChartSelection.Harmonies;

        private static VocalChartSelection? ResolveScoreSelection(HashWrapper song, Guid playerId, Instrument instrument)
        {
            if (instrument != Instrument.PartyVocals)
                return null;
            if (PlayerContainer.GetProfileById(playerId) == null)
                return null;

            return ResolveAvailableVocalSelection(song, GetRequestedVocalChartSelection());
        }

        private static VocalChartSelection? ResolveAvailableVocalSelection(HashWrapper song, VocalChartSelection requested)
        {
            return SongContainer.SongsByHash.TryGetValue(song, out var entries) &&
                entries.FirstOrDefault() is { } entry &&
                VocalChartSelector.TryResolve(entry, requested, out var selected) ? selected : null;
        }

        private static string BuildInstrumentSetKey(IReadOnlyList<Instrument> instruments)
        {
            return string.Join(",", instruments.Select(instrument => ((int) instrument).ToString()));
        }

        private static string BuildInstrumentSetKey(Instrument instrument)
        {
            return ((int) instrument).ToString();
        }

        private static bool InstrumentSetContains(string instrumentKey, Instrument instrument)
        {
            if (string.IsNullOrEmpty(instrumentKey))
                return false;

            string needle = ((int) instrument).ToString();
            return ("," + instrumentKey + ",").Contains("," + needle + ",");
        }

        public static void ClassifyFreeHarmonyScores()
        {
            try
            {
                var selectionsByScoreId = new Dictionary<int, VocalChartSelection>();
                foreach (var score in _db.QueryUnclassifiedVocalScores())
                {
                    var selection = ResolveAvailableVocalSelection(HashWrapper.Create(score.SongChecksum),
                        VocalChartSelection.Harmonies);
                    if (selection.HasValue)
                    {
                        selectionsByScoreId[score.Id] = selection.Value;
                    }
                }

                if (selectionsByScoreId.Count == 0)
                {
                    return;
                }

                _db.UpdateVocalChartSelections(selectionsByScoreId);
                InvalidateScoreCache();
                YargLogger.LogFormatDebug("Classified {0} Free Harmonies scores by their song's vocal charts.",
                    selectionsByScoreId.Count);
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to classify Free Harmonies scores.");
            }
        }

        public static void InvalidateScoreCache()
        {
            _currentPlayerId = Guid.Empty;
            _currentDifficulty = Difficulty.Easy;
            _currentHighScoreHistoryMode = default;
            _scoresWereFetched = false;
            _currentInstrumentSetKey = string.Empty;
            PlayerHighScores.Clear();
            PlayerHighPercentages.Clear();
        }

        public static List<SongEntry> GetMostPlayedSongs(int maxCount)
        {
            try
            {
                var results = new List<SongEntry>();

                var mostPlayed = _db.QueryMostPlayedSongs(maxCount);
                foreach (var record in mostPlayed)
                {
                    var hash = HashWrapper.Create(record.SongChecksum);
                    if (SongContainer.SongsByHash.TryGetValue(hash, out var list))
                    {
                        results.Add(list.Pick());
                    }
                }

                return results;
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to load most played songs from database.");
                return new List<SongEntry>();
            }
        }

        public static List<SongEntry> GetMostPlayedSongs(int maxCount, Func<SongEntry, bool> predicate)
        {
            try
            {
                var results = new List<SongEntry>();

                // Filtering after a limited query could exclude eligible songs ranked below the limit.
                // Query the full play-count ordering and stop once enough eligible songs are found.
                var mostPlayed = _db.QueryMostPlayedSongs(int.MaxValue);
                foreach (var record in mostPlayed)
                {
                    var hash = HashWrapper.Create(record.SongChecksum);
                    if (!SongContainer.SongsByHash.TryGetValue(hash, out var songs))
                    {
                        continue;
                    }

                    var eligibleSongs = songs.Where(predicate).ToList();
                    if (eligibleSongs.Count == 0)
                    {
                        continue;
                    }

                    results.Add(eligibleSongs.Pick());
                    if (results.Count >= maxCount)
                    {
                        break;
                    }
                }

                return results;
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to load most played songs from database.");
                return new List<SongEntry>();
            }
        }

        // this is the same as GetMostPlayedSongs, but is limited to the one profile and returns the entire list
        public static Dictionary<SongEntry,int> GetPlayedSongsForUserByPlaycount(YargProfile profile, SortOrdering ordering)
        {
            try
            {
                var songPlays = new Dictionary<SongEntry, int>();

                var mostPlayed = _db.QueryPlayerMostPlayedSongs(profile, ordering);
                bool isCooperativeVocal = profile.CurrentInstrument == Instrument.PartyVocals;
                var vocalPreference = GetRequestedVocalChartSelection();
                foreach (var record in mostPlayed)
                {
                    var hash = HashWrapper.Create(record.SongChecksum);
                    if (SongContainer.SongsByHash.TryGetValue(hash, out var list))
                    {
                        var plays = record.Count;
                        foreach (var song in list)
                        {
                            if (isCooperativeVocal &&
                                (!VocalChartSelector.TryResolve(song, vocalPreference, out var selected) ||
                                 record.VocalChartSelection != selected))
                                continue;

                            songPlays[song] = plays;
                        }
                    }
                }

                return songPlays;
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to load most played songs from database.");
                return new Dictionary<SongEntry, int>();
            }
        }

        public static Dictionary<HashWrapper, StarAmount> GetBestStarsForSong(YargProfile profile)
        {
            try
            {
                var drumInstruments = MidiDrumkitHelper.GetInstruments(profile.GameMode);
                List<PlayerScoreWithChecksum> records = drumInstruments != null
                    ? _db.QueryPlayerBestStarsForInstruments(
                        profile, drumInstruments, SettingsManager.Settings.HighScoreHistory,
                        SongContainer.SongsByHash.Keys, SongContainer.LibraryRevision)
                    : _db.QueryPlayerBestStars(
                        profile, SettingsManager.Settings.HighScoreHistory, SongContainer.SongsByHash.Keys,
                        SongContainer.LibraryRevision);
                Dictionary<HashWrapper, StarAmount> result = new Dictionary<HashWrapper, StarAmount>();
                var vocalPreference = GetRequestedVocalChartSelection();

                foreach (PlayerScoreWithChecksum record in records)
                {
                    HashWrapper hash = HashWrapper.Create(record.SongChecksum);
                    if (profile.CurrentInstrument == Instrument.PartyVocals &&
                        record.GetEffectiveVocalChartSelection() != ResolveAvailableVocalSelection(hash, vocalPreference))
                        continue;
                    result[hash] = record.Stars;
                }

                return result;
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to fetch best star value from database.");
            }
            return new Dictionary<HashWrapper, StarAmount>();
        }

        public static Dictionary<HashWrapper, StarAmount> GetBestStarsForCurrentPlayers(YargProfile profile)
        {
            if (!UseBandHighScoresForCurrentPlayers)
            {
                return GetBestStarsForSong(profile);
            }

            return BandHighScores.ToDictionary(
                record => record.Key,
                record => record.Value.BandStars);
        }

        public static PlayerScoreRecord GetPreferredHighScoreForInstruments(
            HashWrapper songChecksum,
            Guid playerId,
            IReadOnlyList<Instrument> instruments,
            bool allowCacheUpdate = true)
        {
            return UseHighestScore
                ? GetHighScoreForInstruments(songChecksum, playerId, instruments, allowCacheUpdate)
                : GetBestPercentageScoreForInstruments(songChecksum, playerId, instruments, allowCacheUpdate);
        }

        public static PlayerScoreRecord GetHighScoreForInstruments(
            HashWrapper songChecksum,
            Guid playerId,
            IReadOnlyList<Instrument> instruments,
            bool allowCacheUpdate = true)
        {
            if (instruments == null || instruments.Count == 0)
            {
                return null;
            }

            if (instruments.Count == 1)
            {
                return GetHighScore(
                    songChecksum,
                    playerId,
                    instruments[0],
                    allowCacheUpdate);
            }

            if (allowCacheUpdate)
                FetchHighScores(playerId, instruments);

            string instrumentKey = BuildInstrumentSetKey(instruments);
            if (IsCacheCurrentFor(playerId, instrumentKey))
            {
                return PlayerHighScores.GetValueOrDefault((songChecksum, null));
            }

            try
            {
                return _db.QueryPlayerSongHighScoreForInstruments(songChecksum, playerId, instruments, HighestDifficultyOnly);
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, $"Failed to load high score from database for player with ID {playerId}.");
                return null;
            }
        }

        public static PlayerScoreRecord GetBestPercentageScoreForInstruments(
            HashWrapper songChecksum,
            Guid playerId,
            IReadOnlyList<Instrument> instruments,
            bool allowCacheUpdate = true)
        {
            if (instruments == null || instruments.Count == 0)
            {
                return null;
            }

            if (instruments.Count == 1)
            {
                return GetBestPercentageScore(
                    songChecksum,
                    playerId,
                    instruments[0],
                    allowCacheUpdate);
            }

            if (allowCacheUpdate)
                FetchHighScores(playerId, instruments);

            string instrumentKey = BuildInstrumentSetKey(instruments);
            if (IsCacheCurrentFor(playerId, instrumentKey))
            {
                return PlayerHighPercentages.GetValueOrDefault((songChecksum, null));
            }

            try
            {
                return _db.QueryPlayerSongHighestPercentageForInstruments(songChecksum, playerId, instruments, HighestDifficultyOnly);
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, $"Failed to load high score from database for player with ID {playerId}.");
                return null;
        }
        }
    }
}
