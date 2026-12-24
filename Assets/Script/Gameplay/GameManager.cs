using YARG.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using UnityEngine;
using UnityEngine.InputSystem;
using YARG.Core.Audio;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Game;
using YARG.Core.Input;
using YARG.Core.Logging;
using YARG.Core.Replays;
using YARG.Core.Replays.Analyzer;
using YARG.Core.Song;
using YARG.Gameplay.HUD;
using YARG.Gameplay.Player;
using YARG.Gameplay.Visuals;
using YARG.Input;
using YARG.Integration;
using YARG.Localization;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Menu.ScoreScreen;
using YARG.Playback;
using YARG.Player;
using YARG.Playlists;
using YARG.Replays;
using YARG.Scores;
using YARG.Settings;
using YARG.Settings.Types;
using YARG.Venue.Characters;
using YARG.Venue.VenueCamera;

namespace YARG.Gameplay
{
    [DefaultExecutionOrder(-1)]
    public partial class GameManager : MonoBehaviour
    {
        public const double SONG_START_DELAY = SongRunner.SONG_START_DELAY;
        public const double SONG_END_DELAY = SONG_START_DELAY;

        public const double PAUSE_REWIND_LENGTH   = 1;
        public const double MAXIMUM_REWIND_TIME   = 3;
        public const double MAXIMUM_REWIND_WINDOW = 20;

        public const float TRACK_SPACING_X = 100f;


        public bool IsSeekingReplay;

        [Header("References")]
        [SerializeField]
        private TrackViewManager _trackViewManager;
        [SerializeField]
        private ReplayController _replayController;
        [SerializeField]
        private PauseMenuManager _pauseMenu;
        [SerializeField]
        private DraggableHudManager _draggableHud;

        [SerializeField]
        private LyricBar _lyricBar;

        [SerializeField]
        private FailMeter _failMeter;

        [SerializeField]
        private UnisonDisplay _unisonDisplay;

        public UnisonDisplay UnisonDisplay => _unisonDisplay;

        [SerializeField]
        private BREBox _breBox;

        [field: SerializeField]
        public VocalTrack VocalTrack { get; private set; }

        /// <summary>
        /// Equal to either <see cref="PlayerContainer.Players"/> or the players in the replay.
        /// </summary>
        public IReadOnlyList<YargPlayer> YargPlayers { get; private set;}

        private List<BasePlayer> _players;

        public int TotalPlayers      => _players.Count;
        public int ActivePlayerCount => _players.Count(player => player.IsActive);

        public bool IsSongStarted { get; private set; } = false;

        private bool _censorshipEnabled;
        private SongRunner _songRunner;
        private float _appliedSongSpeed = float.NaN;

        /// <remarks>
        /// This is not initialized on awake, but rather, in
        /// <see cref="GameplayBehaviour.OnChartLoaded"/>.
        /// </remarks>
        public BeatEventHandler BeatEventHandler { get;    private set; }
        public CrowdEventHandler CrowdEventHandler  { get; private set; }
        public CameraManager     VenueCameraManager { get; private set; }
        public CharacterManager  VenueCharacterManager { get; private set; }

        public PracticeManager  PracticeManager  { get; private set; }
        public BackgroundManager BackgroundManager { get; private set; }
        public EngineManager EngineManager { get; private set; }

        public SongEntry Song  { get; private set; }
        public SongChart    Chart { get; private set; }

        // For clarity, try to avoid using these properties inside GameManager itself
        // These are just to expose properties from the song runner to the outside
        /// <inheritdoc cref="SongRunner.SongTime"/>
        public double SongTime => _songRunner.SongTime;

        /// <inheritdoc cref="SongRunner.VisualTime"/>
        public double VisualTime => _songRunner.VisualTime;

        /// <inheritdoc cref="SongRunner.InputTime"/>
        public double InputTime => _songRunner.InputTime;

        /// <inheritdoc cref="SongRunner.SongSpeed"/>
        public float SongSpeed => _songRunner.SongSpeed;

        /// <inheritdoc cref="SongRunner.IsAudioSyncCorrectionActive"/>
        public bool IsAudioSyncCorrectionActive => _songRunner.IsAudioSyncCorrectionActive;

        /// <inheritdoc cref="SongRunner.Started"/>
        public bool Started => _songRunner?.Started ?? false;

        /// <inheritdoc cref="SongRunner.Paused"/>
        public bool Paused => _songRunner?.Paused ?? true;

        public bool CanPause => !Paused && !PlayerHasFailed && !IsHudEditing &&
            !DialogManager.Instance.IsDialogShowing &&
            (!IsPractice || PracticeManager.HasSelectedSection);

        /// <summary>
        /// The current song's specific offset (in milliseconds), editable from the pause menu
        /// and by <see cref="Helpers.AutoCalibrator"/>. Backed by <see cref="Song.SongOffsetContainer"/>.
        /// </summary>
        public IntSetting SongOffsetOverride { get; private set; }

        /// <summary>
        /// Set when we are in the middle of resuming, but have not yet fully resumed
        /// </summary>
        public bool Rewinding { get; private set; }

        public double SongLength { get; private set; }

        public bool IsPractice      { get; private set; }

        public bool IsReplay => ReplayInfo != null && !GlobalVariables.State.PlayingWithReplay;

        public int BandScore
        {
            get => EngineManager.Score;
            set => EngineManager.Score = value;
        }

        public int BandCombo
        {
            get => EngineManager.Combo;
            set => EngineManager.Combo = value;
        }

        public float BandStars => EngineManager.Stars;

        public int BandMultiplier => EngineManager.BandMultiplier;

        public double FirstNoteTime { get; private set; }
        public double LastNoteTime  { get; private set; }

        public ReplayInfo ReplayInfo { get; private set; }
        public ReplayData ReplayData { get; private set; }

        public bool ReplaySaveInhibited { get; set; }

        public List<PauseInfo> PauseInfo { get; } = new List<PauseInfo>();

        public IReadOnlyList<BasePlayer> Players => _players;

        public bool IsHudEditing => _draggableHud.EditMode;

        private int? _pauseInputHandledFrame;

        public int StarPowerActivations { get; private set; } = 0;

        private bool _isReplaySaved;
        private int _originalSleepTimeout;

        private StemMixer _mixer;
        public  StemMixer  Mixer => _mixer;

        private MetronomeScheduler _metronomeScheduler;
        private CrowdClapScheduler _crowdClapScheduler;

        private List<double> _frameTimes;

        private double _pauseTime;
        private double _rewindLimit = double.MinValue;
        private bool   _resumeInProgress;
        private bool   _autoCalibrateVideoOnPause;
        private double _preFadeOutVolume = DEFAULT_VOLUME;

        public bool PlayingAShow => Setlist.IsPlaying;

        private BandComboType _bandComboType;

        private IEnumerable<BasePlayer> ActivePlayers => _players.Where(player => player.IsActive);
        private        bool HasBots            => ActivePlayers.Any(player => player.IsBot);
        private static bool SaveScoresWithBots => SettingsManager.Settings.SaveScoresWithBots.Value;

        private Action<EngineManager.EngineContainer, double> _updateUnisonParticipant;

        private void Awake()
        {
            // Set references
            PracticeManager = GetComponent<PracticeManager>();
            BackgroundManager = GetComponent<BackgroundManager>();
            EngineManager = new EngineManager();
            _updateUnisonParticipant = UpdateUnisonParticipant;

            YargPlayers = PlayerContainer.Players;

            Song = GlobalVariables.State.CurrentSong;
            ReplayInfo = GlobalVariables.State.CurrentReplay;
            IsPractice = GlobalVariables.State.IsPractice && ReplayInfo == null;
            _bandComboType = SettingsManager.Settings.BandComboTypeSetting.Value;

            Navigator.Instance.PopAllSchemes();
            GameStateFetcher.SetSongEntry(Song);

            if (Song is null)
            {
                YargLogger.LogError("Null song set when loading gameplay!");

                GlobalVariables.Instance.LoadScene(SceneIndex.Menu);
                return;
            }

            // Hide vocals track (will be shown when players are initialized)
            VocalTrack.gameObject.SetActive(false);

            // Prevent screen from sleeping
            _originalSleepTimeout = Screen.sleepTimeout;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;

            // Update countdown display style from global settings
            CountdownDisplay.DisplayStyle = SettingsManager.Settings.CountdownDisplay.Value;

            _frameTimes = new List<double>();
        }

        private void OnDestroy()
        {
            YargLogger.LogInfo("Exiting song");

            // Unsubscribe from other events
            SettingsManager.Settings.NoFail.OnChange -= OnNoFailModeChanged;
            EngineManager.OnSongFailed -= OnSongFailed;
            EngineManager.OnCodaStart -= StartCoda;
            EngineManager.OnCodaEnd -= EndCoda;
            EngineManager.OnUnisonPhraseSuccess -= OnUnisonPhraseSuccess;

            // Stop playback-owned work before teardown callbacks touch the mixer or UI.
            _metronomeScheduler?.Dispose();
            _crowdClapScheduler?.Dispose();
            _songRunner?.Dispose();

            _volumeTween?.Kill();

            // Restore stem volumes and effects to their original state while the mixer is still valid.
            foreach (var (stem, state) in _stemStates)
            {
                GlobalAudioHandler.SetVolumeSetting(stem, state.Volume);
                GlobalAudioHandler.SetReverbSetting(stem, false);
                GlobalAudioHandler.SetWhammyPitchSetting(stem, 0f);
            }

            DisposeDebug();

            // Scene teardown can destroy this object before GameManager.OnDestroy runs.
            if (_pauseMenu != null)
            {
                _pauseMenu.PopAllMenus();
            }

            // Crowd teardown stops SFX through GlobalAudioHandler, so it must happen while audio is initialized.
            CrowdEventHandler?.Dispose();

            _mixer?.Dispose();

            BackgroundManager.Dispose();

            // Reset the time scale back, as it would be 0 at this point (because of pausing)
            Time.timeScale = 1f;

            // Reset sleep timeout setting
            Screen.sleepTimeout = _originalSleepTimeout;
        }

        public void AwardUnisonBonuses(double inputTime)
        {
            EngineManager.AwardUnisonBonuses(inputTime, _updateUnisonParticipant);
        }

        private void UpdateUnisonParticipant(EngineManager.EngineContainer engineContainer, double decisionInputTime)
        {
            foreach (var player in _players)
            {
                if (player.EngineContainer == engineContainer)
                {
                    player.UpdateEngine(decisionInputTime);
                }
            }
        }

        private void Update()
        {
            var keyboard = Keyboard.current;
            if (keyboard != null)
            {
                // Pause/unpause
                if (keyboard.escapeKey.wasPressedThisFrame)
                {
                    TogglePause();
                }

                // Toggle debug text
                if (keyboard.ctrlKey.isPressed && keyboard.tabKey.wasPressedThisFrame)
                {
                    ToggleDebugEnabled();
                }
            }

            // Skip the rest if paused
            if (_songRunner.Paused)
            {
                if (Rewinding)
                {
                    UpdatePlayerVisualsWhileSeeking();
                }

                return;
            }

            // Update handlers
            _songRunner.Update();

            ApplySongSpeed();
            BeatEventHandler.Update(_songRunner.SongTime, _songRunner.VisualTime);
            CrowdEventHandler?.Update(_songRunner.SongTime);

            // Update players
            if (Started && !Paused && !Rewinding)
            {
                AwardUnisonBonuses(InputTime);
            }

            foreach (var player in _players)
            {
                player.GameplayUpdate();
            }

            int totalScore = 0;
            foreach (var player in _players)
            {
                totalScore += player.Score;
                totalScore += player.BandBonusScore;
            }

            if (GlobalVariables.VerboseReplays)
            {
                _frameTimes.Add(_songRunner.InputTime);
            }

            BandScore = totalScore;
            EngineManager.UpdateStars();

            // End song if needed (required for the [end] event)
            if (_songRunner.SongTime >= SongLength)
            {
                if (EndSong())
                {
                    return;
                }
            }
        }


        public void SetSongTime(double time, double delayTime = SONG_START_DELAY)
        {
            _songRunner.SetSongTime(time, delayTime);
            ApplySongSpeed();

            BackgroundManager.SetTime(GetVideoPlaybackTime());
            ResetTimeFollowers(time);
        }

        private void ResetTimeFollowers(double time)
        {
            BeatEventHandler.Reset();
            VenueCameraManager?.ResetTime(time);
            VenueCharacterManager?.ResetTime(time);
            SongTimeSet?.Invoke(time);
            if (_lyricBar.gameObject.activeSelf)
            {
                _lyricBar.SetSongTime(time);
            }

            if (_unisonDisplay.gameObject.activeSelf)
            {
                _unisonDisplay.SetSongTime(time);
            }
        }

        private void UpdatePlayerVisualsWhileSeeking()
        {
            foreach (var player in _players)
            {
                player.UpdateVisualsWhileSeeking();
            }
        }

        public void SetSongSpeed(float speed)
        {
            _songRunner.SetSongSpeed(speed);
            ApplySongSpeed();
        }

        public int GetMixerFFTData(float[] buffer, int fftSize, bool complex)
        {
            return _mixer.GetFFTData(buffer, fftSize, complex);
        }

        public int GetMixerSampleData(float[] buffer)
        {
            return _mixer.GetSampleData(buffer);
        }

        public void AdjustSongSpeed(float deltaSpeed)
        {
            _songRunner.AdjustSongSpeed(deltaSpeed);

            ApplySongSpeed();
        }

        public void AdjustSongSpeedInPlace(float deltaSpeed)
        {
            _songRunner.AdjustSongSpeedInPlace(deltaSpeed);

            ApplySongSpeed();
        }

        private void ApplySongSpeed()
        {
            float speed = _songRunner.SongSpeed;
            if (Mathf.Approximately(speed, _appliedSongSpeed))
            {
                return;
            }

            _appliedSongSpeed = speed;

            // Only scale the player speed in practice.
            if (IsPractice && _players != null)
            {
                float engineSpeed = speed >= 1 ? speed : 1;
                foreach (var player in _players)
                {
                    player.BaseEngine.SetSpeed(engineSpeed);
                }
            }

            BackgroundManager.SetSpeed(speed);
        }

        public void Pause(bool showMenu = true)
        {
            _songRunner.Pause();
            PauseCore(showMenu);
        }

        private void PauseCore(bool showMenu, bool overridePause = false)
        {
            if (showMenu)
            {
                CloseAllPlayerMenus();

                if (!GlobalVariables.State.PlayingWithReplay && ReplayInfo != null)
                {
                    _pauseMenu.PushMenu(PauseMenuManager.Menu.ReplayPause);
                }
                else if (PlayerHasFailed)
                {
                    _pauseMenu.PushMenu(PauseMenuManager.Menu.FailPause);
                }
                else if (IsPractice)
                {
                    _pauseMenu.PushMenu(PauseMenuManager.Menu.PracticePause);
                }
                else if (PlayingAShow)
                {
                    _pauseMenu.PushMenu(PauseMenuManager.Menu.SetlistPause);
                }
                else
                {
                    _pauseMenu.PushMenu(PauseMenuManager.Menu.QuickPlayPause);
                }
            }

            // Pause the background/venue
            Time.timeScale = 0f;
            GameStateFetcher.SetPaused(true);

            // This uses the raw input update time because it keeps running during the pause
            // allowing us to accurately calculate the length of the pause later
            bool recordsPause = !Rewinding && !IsReplay && !overridePause;
            if (recordsPause)
            {
                // Save state about the pause
                _pauseTime = InputManager.InputUpdateTime;
                var pauseInfo = new PauseInfo
                {
                    PauseTime = SongTime,
                    PauseLength = 0
                };
                PauseInfo.Add(pauseInfo);

                // Calculate the rewind limit now so it can't be overwritten if the user pauses again before completion
                var rewindTime = Math.Max(SongTime - PAUSE_REWIND_LENGTH, _rewindLimit);
                _rewindLimit = rewindTime;
            }

            // Where the resume's rewind will put the video. Practice and replays resume without
            // rewinding.
            double? videoParkTime = recordsPause && !IsPractice
                ? GetVideoPlaybackTime(_songRunner.GetVisualTime(_rewindLimit))
                : null;
            BackgroundManager.SetPaused(true, videoParkTime);

            _autoCalibrateVideoOnPause = SettingsManager.Settings.AutoCalibrateVideo.Value;

            // Pause any audio samples that are currently playing
            GlobalAudioHandler.PauseAllSfx();

            // Allow sleeping
            Screen.sleepTimeout = _originalSleepTimeout;
        }

        public bool PlayerHasFailed { get; set; } = false;

        public async void Resume(double? rewindDuration = null)
        {
            // We don't rewind in practice mode or in replay, so we can skip all the BS
            if (IsPractice || IsReplay)
            {
                ResumeWithoutRewind();
                return;
            }

            if (_resumeInProgress)
            {
                return;
            }

            _resumeInProgress = true;
            Rewinding = true;

            // If AutoCalibrateVideo changed while paused, fade the mixer accordingly
            bool autoCalibrateVideoEnabled = SettingsManager.Settings.AutoCalibrateVideo.Value;
            bool didChangeWhilePaused = autoCalibrateVideoEnabled != _autoCalibrateVideoOnPause;
            if (didChangeWhilePaused)
            {
                if (autoCalibrateVideoEnabled)
                {
                    _preFadeOutVolume = _mixer.GetVolume();
                    _mixer.FadeOut(SONG_START_DELAY);
                }
                else
                {
                    _mixer.FadeIn(_preFadeOutVolume, SONG_START_DELAY);
                }
            }

            // try block is here so we can ensure that _resumeInProgress always gets reset
            try
            {
                _pauseMenu.PopAllMenus();
                CloseAllPlayerMenus();
                Time.timeScale = 1f;

                RecordPauseLength();

                // Don't allow rewinding past the rewind limit, unless a duration was explicitly passed to the resume function
                var rewindSeconds = Math.Max(0, rewindDuration ?? SongTime - _rewindLimit);
                if (rewindSeconds == PAUSE_REWIND_LENGTH)
                {
                    GlobalAudioHandler.PlaySoundEffect(SfxSample.Rewind);
                }

                var canceled = await RewindAndResume(rewindSeconds);

                if (canceled)
                {
                    return;
                }

                ResumeCore();
            }
            finally
            {
                _resumeInProgress = false;
            }
        }

        public bool CanSkipToPlaytime => IsPlaytimeSkipAllowed && PlaytimeSkipTarget.HasValue;

        private bool IsPlaytimeSkipAllowed =>
            IsSongStarted && !IsPractice && !IsReplay && !PlayerHasFailed && !_resumeInProgress;

        private double? PlaytimeSkipTarget => PlaytimeSkip.FindTarget(Chart.SyncTrack, _players, SongTime);

        public async void SkipToPlaytime()
        {
            var target = PlaytimeSkipTarget;
            if (!IsPlaytimeSkipAllowed || !target.HasValue)
            {
                return;
            }

            YargLogger.LogFormatDebug("Fast-forwarding to playtime at {0} from {1}", target.Value, SongTime);

            if (!_songRunner.Paused)
            {
                Pause(showMenu: false);
            }

            _resumeInProgress = true;
            Rewinding = true;

            try
            {
                _pauseMenu.PopAllMenus();
                CloseAllPlayerMenus();
                Time.timeScale = 1f;
                RecordPauseLength();

                GlobalAudioHandler.PlaySoundEffect(SfxSample.FastForward);
                StartFastForwardVisuals(target.Value);

                var canceled = await _songRunner.FastForwardAndResume(target.Value);
                if (canceled)
                {
                    return;
                }

                ResumeCore();
            }
            finally
            {
                _resumeInProgress = false;
            }
        }

        private void StartFastForwardVisuals(double targetSongTime)
        {
            double targetVisualTime = _songRunner.GetVisualTime(targetSongTime);
            BackgroundManager.SetPaused(true, GetVideoPlaybackTime(targetVisualTime));
            BackgroundManager.ResyncVideoWhenSongResumes();

            ResetTimeFollowers(targetSongTime);

            double sweepStartVisualTime = _songRunner.GetFastForwardSweepStartVisualTime(targetSongTime);
            foreach (var player in _players)
            {
                player.JumpVisualsTo(sweepStartVisualTime);
            }
        }

        private void ResumeWithoutRewind()
        {
            _pauseInputHandledFrame = Time.frameCount;
            _pauseMenu.PopAllMenus();
            _songRunner.Resume();
            CloseAllPlayerMenus();
            ResumeCore();
        }

        private void RecordPauseLength()
        {
            var currentPause = PauseInfo[^1];
            currentPause.PauseLength = InputManager.InputUpdateTime - _pauseTime;
            PauseInfo[^1] = currentPause;
        }

        public void UpdateCalibration()
        {
            _songRunner.UpdateCalibration();
        }

        public void ResumeCore()
        {
            if (_draggableHud.EditMode)
            {
                SetEditHUD(false);
            }

            if (!Rewinding)
            {
                _pauseMenu.PopAllMenus();
            }

            if (_songRunner.SongTime >= SongLength + SONG_END_DELAY)
            {
                return;
            }

            // Unpause the background/venue
            Time.timeScale = 1f;
            BackgroundManager.SetPaused(false);
            GameStateFetcher.SetPaused(false);

            // Unpause any audio samples that are currently playing
            GlobalAudioHandler.ResumeAllSfx();

            // Disallow sleeping
            Screen.sleepTimeout = SleepTimeout.NeverSleep;

            _isReplaySaved = false;

            Rewinding = false;

            foreach (var player in _players)
            {
                player.SendInputsOnResume();
            }

        }

        public void SetPaused(bool paused)
        {
            // Does not delegate out to _songRunner.SetPaused since we need extra logic
            if (paused)
            {
                Pause();
            }
            else
            {
                Resume();
            }
        }

        public void OverridePause()
        {
            _songRunner.OverridePause();
            PauseCore(showMenu: false, overridePause: true);
        }

        public bool OverrideResume()
        {
            bool resumed = _songRunner.OverrideResume();
            if (resumed)
            {
                ResumeCore();
            }

            return resumed;
        }

        public double GetInputTime(double inputSystemTime)
            => _songRunner.GetInputTime(inputSystemTime);

        /// <inheritdoc cref="SongRunner.GetAudioPlaybackTime"/>
        public double GetAudioPlaybackTime(double songTime)
            => _songRunner.GetAudioPlaybackTime(songTime);

        /// <summary>
        /// Converts a gameplay visual time to a position in the background video file.
        /// </summary>
        /// <remarks>
        /// VisualTime, not SongTime: the video is watched, so it shares the highway's clock.
        /// SongTime carries AudioCalibration (and with it device output latency), which would
        /// offset the video from the rest of the screen and leave VideoCalibration no effect.
        /// </remarks>
        public double GetVideoPlaybackTime(double visualTime)
            => _songRunner.GetAudioPlaybackTime(visualTime);

        /// <inheritdoc cref="GetVideoPlaybackTime(double)"/>
        public double GetVideoPlaybackTime()
            => GetVideoPlaybackTime(_songRunner.VisualTime);

        private bool EndSong()
        {
            _crowdClapScheduler?.Dispose();
            // Dispose the crowd handler
            CrowdEventHandler?.Dispose();

            if (IsPractice)
            {
                PracticeManager.ResetPractice();
                return false;
            }

            if (_songRunner.SongTime < SongLength + SONG_END_DELAY)
            {
                return false;
            }

            if (!GlobalVariables.State.PlayingWithReplay && ReplayInfo != null)
            {
                Pause(false);
                return true;
            }
#nullable enable
            ReplayInfo? replayInfo = null;
#nullable disable
            try
            {
                _isReplaySaved = false;
                replayInfo = SaveReplay(_songRunner.InputTime, ScoreContainer.ScoreReplayDirectory);
            }
            catch (Exception e)
            {
                YargLogger.LogException(e, "Failed to save replay!");
            }

            // Pass the score info to the stats screen
            GlobalVariables.State.ScoreScreenStats = new ScoreScreenStats
            {
                PlayerScores = _players.Select(player => new PlayerScoreCard
                {
                    IsHighScore = !player.Player.IsReplay && player.IsActive && player.Score > player.LastHighScore,
                    Player = player.Player,
                    Stats = player.BaseStats,
                    IsReplay = player.Player.IsReplay
                }).ToArray(),
                BandScore = BandScore,
                BandStars = (int) BandStars,

                // TODO: When online comes out, change
                // .Where(player => !player.Player.Profile.IsBot)
                // to:
                // .Where(player => !(player.Player.Profile.IsBot || player.Player.IsRemote))
                MeanAverageOffset = ActivePlayers
                    .Where(player => !player.IsBot)
                    .Select(player => player.BaseStats.GetAverageOffset())
                    .DefaultIfEmpty(0)
                    .Average(),

                ReplayInfo = replayInfo,
            };

            RecordScores(replayInfo);

            // Go to the score screen
            GlobalVariables.Instance.LoadScene(SceneIndex.Score);
            return true;
        }

        private void RecordScores(ReplayInfo replayInfo)
        {
            if (!ScoreContainer.IsBandScoreValid(SongSpeed, ActivePlayers.Select(player => player.Player)))
            {
                return;
            }

            // Get all of the individual player score entries
            var playerEntries = new List<PlayerScoreRecord>();
            var realPlayerEngineContainers = new List<EngineManager.EngineContainer>();
            foreach (var player in ActivePlayers)
            {
                var profile = player.Player.Profile;

                // Skip bots and anyone that's obviously cheating.
                if (!ScoreContainer.IsSoloScoreValid(SongSpeed, player.Player))
                {
                    continue;
                }

                var vocalSession = player.Player.VocalSession;
                var scoreInstrument = vocalSession?.ScoreInstrument ?? profile.CurrentInstrument;
                playerEntries.Add(new PlayerScoreRecord
                {
                    PlayerId = player.Player.IsReplay ? Guid.Empty : profile.Id,

                    Instrument = scoreInstrument,
                    VocalChartSource = scoreInstrument == Instrument.PartyVocals ? vocalSession?.SourceInstrument : null,
                    VocalChartSelection = scoreInstrument == Instrument.PartyVocals ? vocalSession?.EffectiveSelection : null,
                    Difficulty = profile.CurrentDifficulty,

                    EnginePresetId = profile.EnginePreset,

                    Score = player.Score,
                    Stars = StarAmountHelper.GetStarsFromInt((int) player.Stars),

                    NotesHit = player.BaseStats.NotesHit,
                    NotesMissed = player.BaseStats.NotesMissed,
                    IsFc = player.IsFc,
                    IsReplay = player.Player.IsReplay,

                    Percent = player.BaseStats.Percent
                });

                realPlayerEngineContainers.Add(player.EngineContainer);
            }

            var validScoreCount = playerEntries.Count(entry => !entry.IsReplay);
            if (validScoreCount == 0)
            {
                return;
            }

            int humanBandScore = 0;
            float humanBandStars = 0;
            int humanCount = playerEntries.Count;
            if (HasBots && SaveScoresWithBots)
            {
                // Simulate the replay with only human players to calculate the correct score.
                // This will remove band multiplier and Star Power contribution from bots
                if (replayInfo == null || ReplayData == null)
                {
                    return;
                }
                var results = ReplayAnalyzer.AnalyzeReplay(Chart, replayInfo, ReplayData);
                foreach (var result in results)
                {
                    humanBandScore += result.ResultStats.TotalScore + result.ResultStats.BandBonusScore;
                }
                var humanStarScoreCutoffs = EngineManager.GetStarScoreCutoffs(realPlayerEngineContainers);
                // Determine where in the cutoffs humanBandScore is
                // Iterating backwards is slightly faster assuming people are good at the game
                for (int i = humanStarScoreCutoffs.Length - 1; i >= 0; i--)
                {
                    if (humanBandScore >= humanStarScoreCutoffs[i])
                    {
                        // This gives humanBandStars as an int, which is not exactly correct but should make no difference
                        // since it is converted into StarAmount by int anyway
                        humanBandStars = i + 1;
                        YargLogger.LogFormatDebug("Star count: {0}", humanBandStars);
                        break;
                    }
                }
            }
            else
            {
                // No bots, use live scores directly
                foreach (var player in ActivePlayers)
                {
                    humanBandScore += player.Score + player.BaseStats.BandBonusScore;
                }
                humanBandStars = EngineManager.Stars;
            }

            var bandStars = humanCount > 0
                ? StarAmountHelper.GetStarsFromInt(Mathf.FloorToInt(humanBandStars))
                : StarAmount.None;

            ScoreContainer.RecordScore(new GameRecord
            {
                Date = DateTime.Now,

                SongChecksum = Song.Hash.HashBytes,
                SongName = Song.Name,
                SongArtist = Song.Artist,
                SongCharter = Song.Charter,

                ReplayFileName = replayInfo?.ReplayName,
                ReplayChecksum = replayInfo?.ReplayChecksum.HashBytes,

                BandScore = humanBandScore,
                BandStars = bandStars,

                SongSpeed = SongSpeed,
                PlayedWithReplay = GlobalVariables.State.PlayingWithReplay,
                HasBots = HasBots,
            }, playerEntries);
        }

        public void ForceQuitSong()
        {
            GlobalVariables.State = PersistentState.Default;
            GlobalVariables.Instance.LoadScene(SceneIndex.Menu);
        }

        public void SetVenueCameraManager(CameraManager cameraManager)
        {
            VenueCameraManager = cameraManager;
            InitializeCameraDebug();
        }

        public void SetVenueCharacterManager(CharacterManager characterManager)
        {
            VenueCharacterManager = characterManager;
            InitializeCharacterDebug();
        }

        public void SetEditHUD(bool on)
        {
            if (on)
            {
                _pauseMenu.gameObject.SetActive(false);
                _draggableHud.SetEditHUD(true);
            }
            else
            {
                _draggableHud.SetEditHUD(false);
                _pauseInputHandledFrame = Time.frameCount;
                _pauseMenu.gameObject.SetActive(true);
            }
        }

#nullable enable
        public ReplayInfo? SaveReplay(double length, string directory)
#nullable disable
        {
            if (_isReplaySaved || ReplaySaveInhibited)
            {
                return null;
            }

            var frames = new List<ReplayFrame>(_players.Count);
            var replayStats = new List<ReplayStats>(_players.Count);
            var colorProfiles = new Dictionary<Guid, ColorProfile>();
            var cameraPresets = new Dictionary<Guid, CameraPreset>();
            var rockMeterPresets = new Dictionary<Guid, RockMeterPreset>();

            int bandScore = 0;
            float bandStars = EngineManager.Stars;
            foreach (var player in ActivePlayers)
            {
                if (player.IsBot)
                {
                    continue;
                }

                var (frame, stats) = player.ConstructReplayData();
                frames.Add(frame);
                replayStats.Add(stats);
                bandScore += player.Score + player.BandBonusScore;

                if (!player.Player.ColorProfile.DefaultPreset)
                {
                    colorProfiles.TryAdd(player.Player.ColorProfile.Id, player.Player.ColorProfile);
                }

                if (!player.Player.CameraPreset.DefaultPreset)
                {
                    cameraPresets.TryAdd(player.Player.CameraPreset.Id, player.Player.CameraPreset);
                }

                if (!player.Player.RockMeterPreset.DefaultPreset)
                {
                    rockMeterPresets.TryAdd(player.Player.RockMeterPreset.Id, player.Player.RockMeterPreset);
                }
            }

            if (frames.Count == 0)
            {
                return null;
            }

            var noFail = SettingsManager.Settings.NoFail.Value != NoFailMode.Off;
            var stars = StarAmountHelper.GetStarsFromInt(Mathf.FloorToInt(bandStars));
            ReplayData = new ReplayData(colorProfiles, cameraPresets, rockMeterPresets, noFail, frames.ToArray(), _frameTimes.ToArray());

            (bool success, var replayInfo) = ReplayIO.TrySerialize(directory, Song, SongSpeed, length, bandScore, stars, PauseInfo.ToArray(), _censorshipEnabled, replayStats.ToArray(), ReplayData);
            if (!success)
            {
                return null;
            }

            ReplayContainer.AddEntry(replayInfo);
            _isReplaySaved = true;
            return replayInfo;
        }

        private void CloseAllPlayerMenus()
        {
            foreach (var player in _players.OfType<TrackPlayer>())
            {
                player.ClosePlayerMenu();
            }
        }

        public void RefreshAllPlayerMenus()
        {
            foreach (var player in _players.OfType<TrackPlayer>())
            {
                player.RefreshPlayerMenu();
            }
        }

        public void TogglePause()
        {
            if (IsHudEditing && !DialogManager.Instance.IsDialogShowing)
            {
                SetEditHUD(on: false);
            }

            bool wasPressAlreadyHandled = _pauseInputHandledFrame == Time.frameCount;
            if (wasPressAlreadyHandled)
            {
                return;
            }

            bool canTogglePause = (!IsPractice || PracticeManager.HasSelectedSection) &&
                !DialogManager.Instance.IsDialogShowing &&
                !PlayerHasFailed;
            if (!canTogglePause)
            {
                return;
            }

            bool shouldOpenPauseMenuAtReplayEnd = IsReplay && _songRunner.Paused && _songRunner.SongTime >= SongLength && !_pauseMenu.IsOpen;
            if (shouldOpenPauseMenuAtReplayEnd)
            {
                Pause();
            }
            else
            {
                SetPaused(!_songRunner.Paused);
            }
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            if (!hasFocus && !Paused && SettingsManager.Settings.PauseOnFocusLoss.Value)
            {
                SetPaused(true);
            }
        }

        public void ResetBandCombo()
        {
            switch (_bandComboType)
            {
                case BandComboType.Strict:
                    BandCombo = 0;
                break;
                case BandComboType.Lenient:
                    BandCombo = ActivePlayers.Sum(e => e.Combo * e.BaseStats.BandComboUnits);
                break;
            }
        }

        public void AddBandCombo(int amount)
        {
            BandCombo += amount;
        }

        private async void OnSongFailed()
        {
            if (SettingsManager.Settings.NoFail.Value != NoFailMode.Off || IsPractice)
            {
                return;
            }

            if (!PlayerHasFailed)
            {
                PlayerHasFailed = true;

                if (_players.Count > 1)
                {
                    // For some reason you seem to need this many frames to pass before pause for every highway to lower?
                    await UniTask.DelayFrame(_players.Count - 1);
                }

                // Pause gameplay immediately, but don't show the menu until the highways have lowered
                _songRunner.Pause();
                _mixer.FadeOut(SONG_END_DELAY);
                await UniTask.Delay(TimeSpan.FromSeconds(SONG_END_DELAY));
                GlobalAudioHandler.PlayVoxSample(VoxSample.FailSound);
                Pause();
            }
        }

        public void UnfailSong()
        {
            YargLogger.LogFormatDebug("Unfailing song at SongTime {0}", SongTime);
            PlayerHasFailed = false;
            EngineManager.RevivePlayer();
            EngineManager.NoFailChanged(true);
            _mixer.FadeIn(DEFAULT_VOLUME, SONG_START_DELAY);
            InvalidateScores("Menu.Toast.ResumeAfterFailInvalidate");
            // This is an arbitrary value, just want to give players enough time to adjust
            Resume(SONG_START_DELAY + 1);
        }
        // If we go from no fail to fail, we need to reinitialize the happiness state so we avoid
        // the possibility of an instant fail. Yes, this is cheeseable since toggling no fail resets happiness.
        private void OnNoFailModeChanged(NoFailMode mode)
        {
            // If we're going from no fail to fail and happiness would result in a player being in the red, reset happiness
            if (mode == NoFailMode.Off && EngineManager.GetLowestHappiness()?.Happiness <= 0.333f)
            {
                EngineManager.InitializeHappiness(false);
            }

            InvalidateScores("Menu.Toast.NoFailScore");

            EngineManager.NoFailChanged(mode != NoFailMode.Off);
            _failMeter.SetActive(mode != NoFailMode.NoMeter && !IsPractice);
        }

        internal void InvalidateScores(string toastKey)
        {
            bool invalidated = false;

            foreach (var player in _players)
            {
                if (player.Player.IsScoreValid)
                {
                    invalidated = true;
                }

                player.Player.IsScoreValid = false;
            }

            if (invalidated && !string.IsNullOrEmpty(toastKey))
            {
                ToastManager.ToastWarning(Localize.Key(toastKey));
            }
        }

        private void CheckForRewindInvalidation()
        {
            if (PauseInfo.Count == 0)
            {
                return;
            }

            // If there is more than MAXIMUM_REWIND_TIME seconds of rewind in MAXIMUM_REWIND_WINDOW of song time, invalidate scores
            var start = 0;

            for (var end = 0; end < PauseInfo.Count; end++)
            {
                var endTime = PauseInfo[end].PauseTime;

                while (PauseInfo[start].PauseTime < endTime - MAXIMUM_REWIND_WINDOW)
                {
                    start++;
                }

                var pauses = end - start + 1;

                if (pauses * PAUSE_REWIND_LENGTH > MAXIMUM_REWIND_TIME)
                {
                    InvalidateScores("Menu.Toast.TooManyPauses");
                    return;
                }
            }
        }

        private async UniTask<bool> RewindAndResume(double seconds)
        {
            YargLogger.LogFormatDebug("Rewinding {0} seconds at VisualTime {1}", seconds, VisualTime);

            if (_lyricBar.gameObject.activeSelf)
            {
                _lyricBar.Rewind(VisualTime - seconds, SongRunner.SEEK_ANIMATION_SECONDS);
            }

            // Rewind players
            foreach (var player in _players)
            {
                player.Rewind(VisualTime - seconds);
            }

            double? targetTime = null;
            if (PauseInfo.Count > 0)
            {
                targetTime = PauseInfo[^1].PauseTime;
            }

            // The awaited call below keeps the song paused through the visual tween, then resumes it
            // at the rewound position and plays forward before returning. Re-align the video at the
            // moment the song resumes, not when this returns: the parked frame is the rewound
            // position, and by the time this returns the song is a second past it.
            BackgroundManager.ResyncVideoWhenSongResumes();

            var canceled = await _songRunner.RewindAndResume(seconds, targetTime);

            if (canceled)
            {
                return true;
            }

            foreach (var player in _players)
            {
                player.PostRewind(VisualTime - seconds);
            }

            CheckForRewindInvalidation();

            return false;
        }

        private void OnUnisonPhraseSuccess()
        {
            if (_unisonDisplay.gameObject.activeSelf)
            {
                _unisonDisplay.OnUnisonPhraseSuccess();
            }
        }

        public void StartCoda(CodaSection _)
        {
            ShowCodaBox();
        }

        public void ShowCodaBox()
        {
            _breBox.StartCoda(EngineManager);
        }

        public void EndCoda(CodaSection coda)
        {
            var songEnding = SongTime >= LastNoteTime;
            _breBox.EndCoda(EngineManager.TotalCodaBonus, songEnding, null);
        }

        public void ResetCoda()
        {
            _breBox.ForceReset();
        }

        public void DifficultyChanged(BasePlayer player)
        {
            EngineManager.StarScoreThresholds = EngineManager.GetStarScoreCutoffs(_players.ConvertAll(p => p.EngineContainer));
            EngineManager.ResetStars();
            if (_unisonDisplay.enabled)
            {
                _unisonDisplay.OnDifficultyChanged(player.EngineContainer.EngineId);
            }
        }
    }
}
