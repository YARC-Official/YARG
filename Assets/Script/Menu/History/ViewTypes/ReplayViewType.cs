using YARG.Core;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using YARG.Core.Chart;
using YARG.Core.Logging;
using YARG.Core.Replays;
using YARG.Core.Replays.Analyzer;
using YARG.Core.Song;
using YARG.Helpers;
using YARG.Localization;
using YARG.Menu.Persistent;
using YARG.Menu.ScoreScreen;
using YARG.Player;
using YARG.Replays;
using YARG.Scores;
using YARG.Settings;
using YARG.Song;

namespace YARG.Menu.History
{
#nullable enable
    public class ReplayViewType : ViewType
    {
        public enum ReplayLoadError
        {
            None,
            NoReplayGenerated,
            ReplayFileNotFound,
            MetadataOnly,
            InvalidVersion,
            DataMismatch,
            FileNotFound,
            NotAReplay,
            Corrupted,
            HashMismatch,
            Unknown
        }
        public override BackgroundType Background => BackgroundType.Normal;
        private const   string         BASE_LOCALIZATION_KEY = "Menu.Dialog.ReplayMenu";


        public override bool UseFullContainer => true;

        // Non-readonly as we may find it later
        private          ReplayInfo? _entry;
        private readonly GameRecord? _record;
        public           int?        ReplayVersion => _entry?.ReplayVersion;
        public           int?        EngineVersion => _entry?.EngineVersion;
        public           ReplayLoadError LoadError { get; private set; }

        private readonly SongEntry? _songEntry;
        private readonly string _songName;
        private readonly string _artistName;

        private readonly GameInfo _gameInfo;
        private readonly Sprite? _sprite;

        public ReplayViewType(GameRecord record, List<PlayerScoreRecord>? playerScoreRecords)
        {
            _record = record;
            if (SongContainer.SongsByHash.TryGetValue(HashWrapper.Create(record.SongChecksum), out var songs))
            {
                _songEntry = songs[0];
                _sprite = SongSources.SourceToIcon(_songEntry.Source);
            }
            _gameInfo.BandScore = _record.BandScore;
            _gameInfo.BandStars = _record.BandStars;
            _gameInfo.PlayerScoreRecords = playerScoreRecords;
            _songName = _record.SongName;
            _artistName = _record.SongArtist;
        }

        public ReplayViewType(ReplayInfo entry)
        {
            _entry = entry;
            if (SongContainer.SongsByHash.TryGetValue(entry.SongChecksum, out var songs))
            {
                _songEntry = songs[0];
                _sprite = SongSources.SourceToIcon(_songEntry.Source);
            }
            _gameInfo.BandScore = _entry.BandScore;
            _gameInfo.BandStars = _entry.BandStars;
            _songName = _entry.SongName;
            _artistName = _entry.ArtistName;
        }


        public override string GetPrimaryText(bool selected)
        {
            return FormatAs(_songName, TextType.Primary, selected);
        }

        public override string GetSecondaryText(bool selected)
        {
            return FormatAs(_artistName, TextType.Secondary, selected);
        }

        public override Sprite? GetIcon()
        {
            // TODO: Show "song missing" icon instead when _songEntry is null
            return _sprite;
        }

        // AKA, the Play Replay Button
        public override async void ViewClick()
        {
            if (_songEntry == null)
            {
                var title = Localize.Key(BASE_LOCALIZATION_KEY, "UnavailableSong.Title");
                var desc = Localize.Key(BASE_LOCALIZATION_KEY, "UnavailableSong.Description");
                DialogManager.Instance.ShowMessage(title, desc);
                return;
            }

            LoadReplay();

            if (_entry == null)
            {
                DialogManager.Instance.ShowMessage("Cannot Play Replay", GetReplayLoadErrorDescription(LoadError));
                return;
            }

            // Show warning
            if (SettingsManager.Settings.ShowEngineInconsistencyDialog)
            {
                var dialog = DialogManager.Instance.ShowOneTimeMessage(
                    "Menu.Dialog.ReplayMenu.EngineInconsistency",
                    () =>
                    {
                        SettingsManager.Settings.ShowEngineInconsistencyDialog = false;
                        SettingsManager.SaveSettings();
                    });

                await dialog.WaitUntilClosed();
            }

            LoadIntoReplay(_entry, _songEntry);
        }

        private static SongChart? LoadReplayChart(SongEntry song, ReplayInfo entry)
        {
            var chart = song.LoadChart();
            if (entry.CensorshipEnabled)
            {
                chart?.ApplyCensorship();
            }

            return chart;
        }

        // Analyze Replay Button
        public override void AnalyzeReplayClick()
        {
            if (_songEntry == null)
            {
                var title = Localize.Key(BASE_LOCALIZATION_KEY, "UnavailableSong.Title");
                var desc = Localize.Key(BASE_LOCALIZATION_KEY, "UnavailableSong.Description");
                DialogManager.Instance.ShowMessage(title, desc);
                return;
            }

            LoadReplay();

            if (_entry == null)
            {
                DialogManager.Instance.ShowMessage("Cannot Analyze Replay", GetReplayLoadErrorDescription(LoadError));
                return;
            }

            var chart = LoadReplayChart(_songEntry, _entry);
            if (chart == null)
            {
                YargLogger.LogError("Failed to load chart");
                return;
            }

            var replayOptions = new ReplayReadOptions { KeepFrameTimes = GlobalVariables.VerboseReplays };
            var (result, data) = ReplayIO.TryLoadData(_entry, replayOptions);
            if (result != ReplayReadResult.Valid)
            {
                YargLogger.LogFormatError("Failed to load replay. {0}", result);
                return;
            }

            var results = ReplayAnalyzer.AnalyzeReplay(chart, _entry, data);
            for (int i = 0; i < results.Length; i++)
            {
                var analysisResult = results[i];

                var profile = data.Frames[i].Profile;
                if (analysisResult.Passed)
                {
                    YargLogger.LogFormatInfo("({0}, {1}/{2}) PASSED verification!", profile.Name, profile.CurrentInstrument, profile.CurrentDifficulty);
                }
                else
                {
                    YargLogger.LogFormatWarning("({0}, {1}/{2}) FAILED verification. Stats:\n{3}",
                        profile.Name, profile.CurrentDifficulty, profile.CurrentDifficulty, item4: analysisResult.StatLog);
                }
            }
        }

        public override void ViewScoreCardClick()
        {
            LoadReplay();

            if (_entry == null)
            {
                DialogManager.Instance.ShowMessage("Cannot load replay.", GetReplayLoadErrorDescription(LoadError));
                return;
            }

            if (_songEntry == null)
            {
                var title = Localize.Key(BASE_LOCALIZATION_KEY, "UnavailableSong.Title");
                var desc = Localize.Key(BASE_LOCALIZATION_KEY, "UnavailableSong.Description");
                DialogManager.Instance.ShowMessage(title, desc);
                return;
            }

            GlobalVariables.State.SetPlaybackSong(_songEntry);
            GlobalVariables.State.CurrentReplay = _entry;
            var chart = LoadReplayChart(_songEntry, _entry);
            if (chart == null)
            {
                YargLogger.LogError("Failed to load chart");
                return;
            }

            var replayOptions = new ReplayReadOptions
            {
                KeepFrameTimes = GlobalVariables.VerboseReplays
            };
            var (result, data) = ReplayIO.TryLoadData(_entry, replayOptions);
            if (result != ReplayReadResult.Valid)
            {
                YargLogger.LogFormatError("Failed to load replay data: {0}", result);
                DialogManager.Instance.ShowMessage(Localize.Key(BASE_LOCALIZATION_KEY, "ReplayLoadFail.Title"), Localize.Key(BASE_LOCALIZATION_KEY, "ReplayLoadFail.Description"));
                return;
            }

            var results = ReplayAnalyzer.AnalyzeReplay(chart, _entry, data);
            bool replayConsistent = results.All(r => r.Passed);
            if (!replayConsistent)
            {
                YargLogger.LogInfo("Replay did not pass verification!");
            }

            var playerScoreCards = new PlayerScoreCard[results.Length];
            for (int i = 0; i < _entry.Stats.Length; i++)
            {
                var playerResult = results[i];
                var playerEntry = _entry.Stats[i];
                bool isHighScore = false;
                var records = _gameInfo.PlayerScoreRecords;
                if (!playerEntry.IsReplayPlayer && records?.Count == _entry.Stats.Length && !records[i].IsReplay)
                {
                    var record = records[i];
                    var currentHighScore = ScoreContainer.GetHighScoreForSelection(_entry.SongChecksum,
                        record.PlayerId, record.Instrument, record.GetEffectiveVocalChartSelection(),
                        allowCacheUpdate: false,
                        preferredEnginePresetId: SettingsManager.Settings.PerEngineHighScores.Value
                            ? record.EnginePresetId : null);
                    isHighScore = currentHighScore?.GameRecordId == record.GameRecordId;
                }

                var replayPlayer = new YargPlayer(playerResult.Frame, data);
                if (replayPlayer.Profile.GameMode is GameMode.Vocals or GameMode.PartyVocals)
                {
                    replayPlayer.VocalSession = VocalReplaySessionResolver.Resolve(chart, _entry, playerResult.Frame);
                }

                playerScoreCards[i] = new PlayerScoreCard
                {
                    // If it's null, technically it is a high score but who knows what the hell happened so don't show that
                    // This compares ids, so imported replays should never be the high score.
                    IsHighScore = isHighScore,
                    Player = replayPlayer,
                    Stats = playerResult.ResultStats,
                    IsReplay = playerEntry.IsReplayPlayer
                };
            }

            GlobalVariables.State.ScoreScreenStats = new ScoreScreenStats
            {
                PlayerScores = playerScoreCards,
                BandScore = _entry.BandScore,
                BandStars = (int) _entry.BandStars,
                ReplayInfo = _entry,
                ReplayWasConsistent = results.All(r => r.Passed),
            };
            // Go to the score screen
            GlobalVariables.Instance.LoadScene(SceneIndex.Score);
        }

        public void ExportReplay()
        {
            LoadReplay();

            if (_entry == null)
            {
                DialogManager.Instance.ShowMessage("Cannot Export Replay", GetReplayLoadErrorDescription(LoadError));
                return;
            }

            // Ask the user for an ending location
            FileExplorerHelper.OpenSaveFile(null, _entry!.ReplayName, "replay", path => File.Copy(_entry.FilePath, path, true));
        }

        public override void PlayWithReplayClick()
        {
            LoadReplay();

            if (_songEntry == null)
            {
                DialogManager.Instance.ShowMessage("Unavailable Song", "A song compatible with the selected play is not present in your library! Most likely deleted!");
                return;
            }

            if (_entry == null)
            {
                DialogManager.Instance.ShowMessage("Cannot Play Replay", GetReplayLoadErrorDescription(LoadError));
                return;
            }

            PlayWithReplay(_entry, _songEntry);
        }

        public override GameInfo? GetGameInfo()
        {
            return _gameInfo;
        }

        public void LoadReplay()
        {
            if (_entry is not null)
            {
                return;
            }

            if (_record is null)
            {
                YargLogger.LogDebug("Do not use this function with a non-gamerecord view");
                return;
            }

            if (_record.ReplayFileName is null)
            {
                LoadError = ReplayLoadError.NoReplayGenerated; // This playthrough did not generate an accompanying replay!
                return;
            }

            // Get the replay path, mirroring the serialization code
            var path = Path.Combine(ScoreContainer.ScoreReplayDirectory, _record.ReplayFileName + ".replay");

            if (!File.Exists(path))
            {
                LoadError = ReplayLoadError.ReplayFileNotFound; //The replay for this song does not exist! It has probably been deleted!
                return;
            }

            // Read
            var (result, entry) = ReplayIO.TryReadMetadata(path);
            if (result != ReplayReadResult.Valid)
            {
                LoadError = result switch
                {
                    ReplayReadResult.MetadataOnly =>
                        ReplayLoadError.MetadataOnly, // The replay for this song cannot be played with this version of YARG
                    ReplayReadResult.InvalidVersion =>
                        ReplayLoadError.InvalidVersion, // The replay for this song has an invalid version and is most likely corrupted or *very* out of date
                    ReplayReadResult.DataMismatch =>
                        ReplayLoadError.DataMismatch, // The replay data for this song does not match the expected data.
                    ReplayReadResult.FileNotFound =>
                        ReplayLoadError.FileNotFound, // The replay for this song does not exist! It has probably been deleted!
                    ReplayReadResult.NotAReplay =>
                        ReplayLoadError.NotAReplay, // A file was found, but it is not a replay.
                    ReplayReadResult.Corrupted =>
                        ReplayLoadError.Corrupted, // The replay for this song is corrupted (checksum does not match)
                    _ => ReplayLoadError.Unknown, // The replay for this song is most likely corrupted, or out of date!
                };
                return;
            }

            // Compare hashes
            var databaseHash = HashWrapper.Create(_record.ReplayChecksum);
            if (!entry.ReplayChecksum.Equals(databaseHash))
            {
                LoadError = ReplayLoadError.HashMismatch; // The replay's hash does not match the hash present in the database! Was the database modified?
                return;
            }

            ReplayContainer.AddEntry(entry);
            _entry = entry;
        }
        private static string GetReplayLoadErrorDescription(ReplayLoadError error)
        {
            return error switch
            {
                ReplayLoadError.NoReplayGenerated => Localize.Key(BASE_LOCALIZATION_KEY, "ReplayLoadError", "NoReplayGenerated"),
                ReplayLoadError.ReplayFileNotFound => Localize.Key(BASE_LOCALIZATION_KEY, "ReplayLoadError", "ReplayFileNotFound"),
                ReplayLoadError.MetadataOnly => Localize.Key(BASE_LOCALIZATION_KEY, "ReplayLoadError", "MetadataOnly"),
                ReplayLoadError.InvalidVersion => Localize.Key(BASE_LOCALIZATION_KEY, "ReplayLoadError", "InvalidVersion"),
                ReplayLoadError.DataMismatch => Localize.Key(BASE_LOCALIZATION_KEY, "ReplayLoadError", "DataMismatch"),
                ReplayLoadError.FileNotFound => Localize.Key(BASE_LOCALIZATION_KEY, "ReplayLoadError", "FileNotFound"),
                ReplayLoadError.NotAReplay => Localize.Key(BASE_LOCALIZATION_KEY, "ReplayLoadError", "NotAReplay"),
                ReplayLoadError.Corrupted => Localize.Key(BASE_LOCALIZATION_KEY, "ReplayLoadError", "Corrupted"),
                ReplayLoadError.HashMismatch => Localize.Key(BASE_LOCALIZATION_KEY, "ReplayLoadError", "HashMismatch"),
                ReplayLoadError.None => string.Empty,
                _ => Localize.Key(BASE_LOCALIZATION_KEY, "ReplayLoadError", "Unknown")
            };
        }
    }
}
