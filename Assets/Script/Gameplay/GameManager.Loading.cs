using System;
using System.Collections.Generic;
using System.IO;
using Cysharp.Threading.Tasks;
using UnityEngine;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Vocals;
using YARG.Core.Logging;
using YARG.Core.Replays;
using YARG.Core.Utility;
using YARG.Input.Bindings;
using YARG.Gameplay.HUD;
using YARG.Gameplay.Player;
using YARG.Menu;
using YARG.Menu.Persistent;
using YARG.Menu.Settings;
using YARG.Playback;
using YARG.Player;
using YARG.Scores;
using YARG.Settings;
using YARG.Settings.Types;
using YARG.Song;

namespace YARG.Gameplay
{
    public partial class GameManager
    {
        private enum LoadFailureState
        {
            None,
            Rescan,
            Error
        }

        [Header("Instrument Prefabs")]
        [SerializeField]
        private GameObject _fiveFretGuitarPrefab;
        [SerializeField]
        private GameObject _sixFretGuitarPrefab;
        [SerializeField]
        private GameObject _fourLaneDrumsPrefab;
        [SerializeField]
        private GameObject _fiveLaneDrumsPrefab;
        [SerializeField]
        private GameObject _proKeysPrefab;
        [SerializeField]
        private GameObject _fiveLaneKeysPrefab;
        [SerializeField]
        private GameObject _proGuitarPrefab;

        private const double NORMALIZED_SAMPLE_VOLUME_MULTIPLIER = 0.5;
        private const double DEFAULT_SAMPLE_VOLUME_MULTIPLIER = 1.0;

        private LoadFailureState _loadState;
        private string _loadFailureMessage;
        // All access to chart data must be done through this event,
        // since things are loaded asynchronously
        // Players are initialized by hand and don't go through this event
        private event Action<SongChart> _chartLoaded;

        public event Action<SongChart> ChartLoaded
        {
            add
            {
                _chartLoaded += value;

                // Invoke now if already loaded, this event is only fired once
                var chart = Chart;
                if (chart != null) value?.Invoke(chart);
            }
            remove => _chartLoaded -= value;
        }

        private event Action _songLoaded;

        public event Action SongLoaded
        {
            add
            {
                _songLoaded += value;

                // Invoke now if already loaded, this event is only fired once
                if (_mixer != null)
                {
                    value?.Invoke();
                }
            }
            remove => _songLoaded -= value;
        }

        private event Action _songStarted;

        public event Action SongStarted
        {
            add
            {
                _songStarted += value;

                // Invoke now if already loaded, this event is only fired once
                if (IsSongStarted) value?.Invoke();
            }
            remove => _songStarted -= value;
        }

        public event Action<double> SongTimeSet;

        private async void Start()
        {
            // Displays the loading screen
            using var context = new LoadingContext();
            var global = GlobalVariables.Instance;

            // Disable until everything's loaded
            enabled = false;

            ApplySampleNormalization();

            YargLogger.LogFormatInfo("Loading song {0} - {1}", Song.Name, Song.Artist);

            if (ReplayInfo != null)
            {
                if (!SongContainer.SongsByHash.TryGetValue(GlobalVariables.State.CurrentReplay.SongChecksum, out var songs))
                {
                    ToastManager.ToastWarning("Song not present in library");
                    global.LoadScene(SceneIndex.Menu);
                    return;
                }
                Song = songs[0];

                context.SetLoadingText("Loading replay...");
                if (!LoadReplay())
                {
                    ToastManager.ToastError("Failed to load replay!");
                    global.LoadScene(SceneIndex.Menu);
                    return;
                }

                if (!GlobalVariables.State.PlayingWithReplay)
                {
                    _replayController.gameObject.SetActive(true);
                }
                else
                {
                    _replayController.gameObject.SetActive(false);
                    var players = new List<YargPlayer>();
                    players.AddRange(PlayerContainer.Players);
                    for (int i = 0; i < YargPlayers.Count; i++)
                    {
                         players.Add(YargPlayers[i]);
                    }

                    YargPlayers = players.ToArray();
                }

                var replayIndex = 0;
                foreach (var player in YargPlayers)
                {
                    if (player.IsReplay)
                    {
                        player.ReplayIndex = replayIndex;
                        replayIndex++;
                    }
                }
            }

            _censorshipEnabled = ReplayInfo?.CensorshipEnabled ?? SettingsManager.Settings.CensorMatureContent.Value;
            context.Queue(UniTask.RunOnThreadPool(LoadChart), "Loading chart...");
            context.Queue(UniTask.RunOnThreadPool(LoadAudio), "Loading audio...");
            await context.Wait();

            if (_loadState == LoadFailureState.Rescan)
            {
                ToastManager.ToastWarning("Chart requires a rescan!", () =>
                {
                    MenuManager.Instance.DisableCurrentMenu();
                    SettingsMenu.Instance.gameObject.SetActive(true);
                    SettingsMenu.Instance.SelectTabByName("SongManager");
                });

                global.LoadScene(SceneIndex.Menu);
                return;
            }

            if (_loadState == LoadFailureState.Error)
            {
                YargLogger.LogError(_loadFailureMessage);
                ToastManager.ToastError(_loadFailureMessage);

                global.LoadScene(SceneIndex.Menu);
                return;
            }

            FinalizeChart();

            // Add the offset read from the .json file placed in PathHelper.PersistentDataPath
            double offsetOverrideSeconds = 0;
            if (SettingsManager.Settings.UseSongOffsetCalibration.Value)
            {
                var offsetOverrideMs = SongOffsetContainer.GetOffsetMilliseconds(Song.Hash.ToString());
                offsetOverrideSeconds = offsetOverrideMs / 1000.0;
            }

            // Initialize song runner
            _songRunner = new SongRunner(
                _mixer,
                startTime: 0,
                startDelay: SONG_START_DELAY,
                GlobalVariables.State.SongSpeed,
                chartSongOffset: Song.SongOffsetSeconds,
                songOffsetOverride: offsetOverrideSeconds);

            // Lets the pause menu display/edit this song's specific offset, and persists
            // changes (manual or auto-calibrated) to the song offsets JSON file.
            SongOffsetOverride = new SongOffsetSetting(Song.Hash.ToString(), onChange: offsetMs =>
            {
                _songRunner.SetSongOffsetOverride(offsetMs / 1000.0);

                // Music re-syncs itself via the audio synchronizer, but pre-scheduled one-shot
                // events and the background video don't, so bring them back in line with the
                // new offset here.
                _metronomeScheduler.Reschedule(_songRunner, Chart.SyncTrack, SongLength);
                _crowdClapScheduler.Reschedule(_songRunner, Chart.SyncTrack, Chart.CrowdEvents,
                    FirstNoteTime, LastNoteTime, SongLength);
                BackgroundManager.SetTime(GetVideoPlaybackTime(), waitForSeek: false);
            });

            _metronomeScheduler = new MetronomeScheduler(_mixer);
            _metronomeScheduler.Schedule(_songRunner, Chart.SyncTrack, SongLength);

            _crowdClapScheduler = new CrowdClapScheduler(_mixer);
            _crowdClapScheduler.Schedule(_songRunner, Chart.SyncTrack, Chart.CrowdEvents,
                FirstNoteTime, LastNoteTime, SongLength);
            CrowdEventHandler?.SetClapScheduler(_crowdClapScheduler);

            // Spawn players
            await CreatePlayersAsync();
            YargLogger.LogFormatDebug("Calculating star cutoffs for {0} players", _players.Count);
            EngineManager.StarScoreThresholds = EngineManager.GetStarScoreCutoffs(_players.ConvertAll(p => p.EngineContainer));
            YargLogger.LogFormatDebug("Star score thresholds: {0}", string.Join(", ", EngineManager.StarScoreThresholds));


            // Set up the crowd stem so it can be restored after muting (if it exists)
            if (_stemStates.TryGetValue(SongStem.Crowd, out var state))
            {
                state.Total = 1;
                state.Audible = 1;
            }

            if (_loadState == LoadFailureState.Error)
            {
                ToastManager.ToastError(_loadFailureMessage);

                global.LoadScene(SceneIndex.Menu);
                return;
            }

            // Debug info
            InitializeDebug();
#if UNITY_EDITOR
            SetDebugEnabled(true);
#endif

            // Initialize/destroy practice mode
            if (IsPractice)
            {
                PracticeManager.DisplayPracticeMenu();
            }
            else
            {
                Destroy(PracticeManager);
            }

            _failMeter.Initialize(EngineManager, this);

            if (SettingsManager.Settings.NoFail.Value == NoFailMode.NoMeter || IsPractice)
            {
                _failMeter.SetActive(false);
            }

            // Always reset calibration toggles on load, even for a pure replay, so that stale
            // auto-calibration from a previous song can't apply itself (and so there's nothing
            // for AutoCalibrator to adjust while only observing a replay).
            SettingsManager.Settings.AutoCalibrateAudio.Value = false;
            SettingsManager.Settings.AutoCalibrateVideo.Value = false;
            SettingsManager.Settings.AutoCalibrateOffset.Value = false;

            // This is not an else because we still want to subscribe in case the user disables no fail during the song
            // We check in the callback to determine whether we should actually run the fail routine
            if (ReplayInfo == null || GlobalVariables.State.PlayingWithReplay)
            {
                EngineManager.OnSongFailed += OnSongFailed;

                SettingsManager.Settings.NoFail.OnChange += OnNoFailModeChanged;
            }

            var noFail = ReplayData?.NoFail ?? SettingsManager.Settings.NoFail.Value != NoFailMode.Off;
            EngineManager.InitializeHappiness(noFail);
            CrowdEventHandler?.UpdateCrowdMuteState(force: true);

            EngineManager.OnCodaStart += StartCoda;
            EngineManager.OnCodaEnd += EndCoda;
            EngineManager.OnUnisonPhraseSuccess += OnUnisonPhraseSuccess;

            // Log constant values
            YargLogger.LogFormatDebug("Audio calibration: {0}, video calibration: {1}, song offset: {2}",
                _songRunner.AudioCalibration, _songRunner.VideoCalibration, _songRunner.SongOffset);

            // Wait for venue load to complete
            context.Queue(BackgroundManager.VenueReady.Timeout(TimeSpan.FromSeconds(10))
                    .SuppressCancellationThrow(),
                "Loading venue...",
                RichTextUtils.StripRichTextTags(Song.LoadingPhrase, RichTextTags.BadTags | RichTextTags.Subscript | RichTextTags.Superscript));
            await context.Wait();

            // Loaded, enable updates
            enabled = true;
            IsSongStarted = true;
            _songStarted?.Invoke();
        }

        private void ApplySampleNormalization()
        {
            double multiplier = SettingsManager.Settings.EnableNormalization.Value
                ? NORMALIZED_SAMPLE_VOLUME_MULTIPLIER
                : DEFAULT_SAMPLE_VOLUME_MULTIPLIER;

            GlobalAudioHandler.SetVolumeMultiplier(SongStem.Sfx, multiplier);
            GlobalAudioHandler.SetVolumeMultiplier(SongStem.DrumSfx, multiplier);
            GlobalAudioHandler.SetVolumeMultiplier(SongStem.VoxSample, multiplier);
            GlobalAudioHandler.SetVolumeMultiplier(SongStem.Metronome, multiplier);
        }

        private bool LoadReplay()
        {
            var readOptions = new ReplayReadOptions { KeepFrameTimes = GlobalVariables.VerboseReplays };
            var (result, data) = ReplayIO.TryLoadData(ReplayInfo, readOptions);
            if (result != ReplayReadResult.Valid)
            {
                YargLogger.LogFormatError("Failed to load replay! Result: {0}", result);
                return false;
            }

            // Create YargPlayers from the replay frames
            var players = new YargPlayer[data.Frames.Length];
            for (int i = 0; i < data.Frames.Length; ++i)
            {
                players[i] = new YargPlayer(data.Frames[i], data);
            }

            ReplayData = data;
            YargPlayers = players;
            return true;
        }

        private void LoadChart()
        {
            try
            {
                Chart = Song.LoadChart();
                if (Chart != null)
                {
                    if (_censorshipEnabled)
                    {
                        Chart.ApplyCensorship();
                    }
                    GenerateVenueTrack();
                    GenerateLipsyncTrack();
                }
                else
                {
                    _loadState = LoadFailureState.Rescan;
                }
            }
            catch (Exception ex)
            {
                _loadState = LoadFailureState.Error;
                _loadFailureMessage = "Failed to load chart!";
                YargLogger.LogException(ex, "Failed to load chart!");
            }
        }

        private void GenerateVenueTrack()
        {
            // If we have no venue events, attempt to load from milo
            if (Chart.VenueTrack.IsEmpty)
            {
                    SongChart.LoadVenueFromMilo(Chart, Song);

                    YargLogger.LogFormatDebug("Loaded {0} lighting events from milo", Chart.VenueTrack.Lighting.Count);
            }

            if (File.Exists(VenueAutoGenerationPreset.DefaultPath))
            {
                var preset = new VenueAutoGenerationPreset(VenueAutoGenerationPreset.DefaultPath);
                if (!preset.ChartHasFog(Chart)) // This is separate because we may want to add fog even if venue is authored
                {
                    Chart = preset.GenerateFogEvents(Chart);
                }

                if (Chart.VenueTrack.Lighting.Count == 0)
                {
                    Chart = preset.GenerateLightingEvents(Chart);
                }
            }
        }

        private void GenerateLipsyncTrack()
        {
            SongChart.LoadLipsync(Chart, Song);
        }

        private void FinalizeChart()
        {
            double audioLength = _mixer.Length;
            double chartLength = Chart.GetEndTime();
            double endTime = Chart.GetEndEvent()?.Time ?? -1;

            // - Chart < Audio < [end] -> Audio
            // - Chart < [end] < Audio -> [end]
            // - [end] < Chart < Audio -> Audio
            // - Audio < Chart         -> Chart
            if (audioLength <= chartLength)
            {
                SongLength = chartLength;
            }
            else if (endTime <= chartLength || audioLength <= endTime)
            {
                SongLength = audioLength;
            }
            else
            {
                SongLength = endTime;
            }

            // Get the first and last note times for the chart
            FirstNoteTime = Chart.GetFirstNoteStartTime();
            LastNoteTime = Chart.GetLastNoteEndTime();

            // Make sure enough beatlines have been generated to cover the song end delay
            Chart.SyncTrack.GenerateBeatlines(SongLength + SONG_END_DELAY, true);

            BeatEventHandler = new BeatEventHandler(Chart.SyncTrack);

            if (!IsPractice)
            {
                CrowdEventHandler = new CrowdEventHandler(Chart, this);
            }

            _chartLoaded?.Invoke(Chart);

            _songLoaded?.Invoke();
        }

        private async UniTask CreatePlayersAsync()
        {
            try
            {
                BindingsContainer.RefreshMicrophones();
                _players = new List<BasePlayer>();

                bool vocalTrackInitialized = false;
                VocalChartSelection? liveVocalRequest = null;
                VocalChartSelection liveVocalSelection = default;

                int index = -1;
                int highwayIndex = -1;
                int vocalIndex = -1;
                foreach (var player in YargPlayers)
                {
                    player.IsScoreValid = true;
                    player.ResetParticipation();

                    if (!player.IsReplay)
                    {
                        // Reset microphones (resets channel buffers)
                        // We probably wanna do this no matter what, so put it up here
                        foreach (var mic in player.DeviceInfo.Microphones)
                        {
                            mic.Reset();
                        }
                    }

                    // Skip if the player is sitting out
                    if (player.SittingOut)
                    {
                        continue;
                    }
                    index++;

                    if (!player.IsReplay)
                    {
                        // Don't do this if it's a replay, because the replay
                        // would've already set its own presets at this point
                        player.RefreshPresets();
                    }

                    bool isVocalist = player.Profile.GameMode is GameMode.Vocals or GameMode.PartyVocals;
                    player.VocalSession = null;
                    if (isVocalist)
                    {
                        if (player.IsReplay)
                        {
                            player.VocalSession = VocalReplaySessionResolver.Resolve(Chart, ReplayInfo, player.RecordedFrame);
                        }
                        else
                        {
                            if (!liveVocalRequest.HasValue)
                            {
                                liveVocalRequest = VocalChartSelector.ForPreference(player.Profile.PartyVocalsChartPreference);
                                if (!VocalChartSelector.TryResolve(Chart, liveVocalRequest.Value, out liveVocalSelection))
                                {
                                    throw new InvalidDataException("The selected vocal chart is unavailable.");
                                }
                            }
                            int micCount = VocalsPlayer.GetLiveMicrophoneCount(player, Chart, liveVocalSelection);
                            player.VocalSession = new VocalSessionDefinition(liveVocalRequest.Value, liveVocalSelection, micCount);
                        }
                    }

                    int? lastHighScore = player.IsReplay ? null : isVocalist
                        ? ScoreContainer.GetHighScoreForSelection(Song.Hash, player.Profile.Id,
                            player.VocalSession.ScoreInstrument, player.VocalSession.EffectiveSelection, false)?.Score
                        : ScoreContainer.GetHighScore(Song.Hash, player.Profile.Id, player.Profile.CurrentInstrument, false)?.Score;
                    YargLogger.LogFormatInfo("Current high score for player {0} on {1}: {2}",
                        player.Profile.Name, player.Profile.CurrentInstrument, lastHighScore ?? 0);

                    if (!isVocalist)
                    {
                        highwayIndex++;
                        var prefab = player.Profile.GameMode switch
                        {
                            GameMode.FiveFretGuitar => _fiveFretGuitarPrefab,
                            GameMode.SixFretGuitar  => _sixFretGuitarPrefab,
                            GameMode.FourLaneDrums  => _fourLaneDrumsPrefab,
                            GameMode.FiveLaneDrums  => _fiveLaneDrumsPrefab,
                            GameMode.EliteDrums     => Song.HasInstrument(Instrument.FiveLaneDrums) ? _fiveLaneDrumsPrefab : _fourLaneDrumsPrefab,
                            GameMode.ProKeys        => player.Profile.CurrentInstrument is Instrument.ProKeys ? _proKeysPrefab : _fiveLaneKeysPrefab,
                            GameMode.ProGuitar      => _proGuitarPrefab,
                            _                       => null
                        };

                        // Skip if there's no prefab for the game mode
                        if (prefab == null) continue;

                        var playerObject = Instantiate(prefab,
                            new Vector3(highwayIndex * TRACK_SPACING_X, 100f, 0f), prefab.transform.rotation);

                        // Setup player
                        var trackPlayer = playerObject.GetComponent<TrackPlayer>();
                        var trackView = _trackViewManager.CreateTrackView();
                        trackPlayer.Initialize(highwayIndex, player, Chart, trackView, _mixer, lastHighScore);

                        _players.Add(trackPlayer);
                        _trackViewManager.AddTrackPlayer(trackPlayer);
                    }
                    else
                    {
                        // Initialize the vocal track if it hasn't been already, and hide lyric bar
                        if (!vocalTrackInitialized)
                        {
                            highwayIndex++;
                            VocalTrack.gameObject.SetActive(true);
                            // Position the vocal track at its highway slot so the shader's WorldPosToIndex maps it correctly
                            VocalTrack.transform.position = new Vector3(highwayIndex * TRACK_SPACING_X, 100, 0);
                            _trackViewManager.CreateVocalTrackView(highwayIndex);

                            // Visual modifiers must not mutate the chart used for scoring or fallback selection.
                            var chart = Chart.GetVocalsTrack(player.VocalSession.SourceInstrument).Clone();
                            VocalTrack.Initialize(chart, player, Song.VocalScrollSpeedScalingFactor);

                            if (SettingsManager.Settings.KeepLyricBar.Value &&
                                SettingsManager.Settings.LyricDisplay.Value != LyricDisplayMode.Disabled)
                            {
                                _lyricBar.SetVocalPlayerLayout();
                            }
                            else
                            {
                                _lyricBar.gameObject.SetActive(false);
                            }
                            vocalTrackInitialized = true;
                        }

                        // Create the player on the vocal track

                        var vocalsPlayer = VocalTrack.CreatePlayer();
                        vocalIndex++;
                        var playerHud = _trackViewManager.CreateVocalsPlayerHUD();

                        var percussionTrack = VocalTrack.CreatePercussionTrack();
                        percussionTrack.TrackSpeed = VocalTrack.TrackSpeed;
                        vocalsPlayer.Initialize(index, vocalIndex, player, Chart, playerHud, percussionTrack, lastHighScore, VocalTrack.TrackSpeed);

                        _players.Add(vocalsPlayer);
                    }

                    // A shared stem needs reverb warmup if any of its players has Star Power phrases.
                    bool hasStarPower = _players[^1].BaseStats.TotalStarPowerPhrases > 0;
                    var hasStem = false;
                    foreach (var stem in player.Profile.CurrentInstrument.ToSongStems())
                    {
                        var transformedStem = stem;
                        if (stem == SongStem.Bass && !_stemStates.ContainsKey(SongStem.Bass))
                        {
                            transformedStem = SongStem.Rhythm;
                        }
                        if (transformedStem != _backgroundStem && _stemStates.TryGetValue(transformedStem, out var state))
                        {
                            hasStem = true;
                            state.HasStarPowerPhrases |= hasStarPower;
                            ++state.Total;
                            ++state.Audible;
                        }
                    }

                    if (!hasStem && _stemStates.TryGetValue(_backgroundStem, out var bgState))
                    {
                        bgState.HasStarPowerPhrases |= hasStarPower;
                        // Ensures the stem will still play at a minimum of 50%, even if all players mute
                        bgState.Total += 2;
                        bgState.Audible += 2;
                    }
                }

                PrepareStarPowerReverb();

                // All tracks started warming together. Return their effects and notes to the
                // pools before practice mode can seek or playback can begin.
                foreach (var player in _players)
                {
                    if (player is TrackPlayer track)
                    {
                        await track.EffectWarmup;
                        await track.NoteWarmup;
                    }
                    else if (player is VocalsPlayer vocals)
                    {
                        await vocals.HitWarmup;
                    }
                }
            }
            catch (Exception ex)
            {
                _loadState = LoadFailureState.Error;
                _loadFailureMessage = "Failed to load song!";
                YargLogger.LogException(ex, "Failed to load song!");
            }
        }
    }
}
