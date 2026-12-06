using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using DG.Tweening;
using Newtonsoft.Json;
using TMPro;
using UnityEngine;
using UnityEngine.Serialization;
using UnityEngine.UI;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Engine.Drums;
using YARG.Core.Engine.Guitar;
using YARG.Core.Engine.Keys;
using YARG.Core.Engine.Vocals;
using YARG.Core.Input;
using YARG.Core.IO.Ini;
using YARG.Core.Logging;
using YARG.Core.Replays;
using YARG.Core.Replays.Analyzer;
using YARG.Core.Song;
using YARG.Localization;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Scores;
using YARG.Song;
using YARG.Playlists;
using YARG.Helpers;
using YARG.Helpers.Extensions;
using YARG.Core.Engine;
using YARG.Settings;


namespace YARG.Menu.ScoreScreen
{
    public class ScoreScreenMenu : MonoBehaviour
    {
        [SerializeField]
        private Transform _cardContainer;
        [SerializeField]
        private Image _sourceIcon;
        [SerializeField]
        private RawImage _albumCover;
        [SerializeField]
        private TextMeshProUGUI _songTitle;
        [SerializeField]
        private TextMeshProUGUI _artistName;
        [SerializeField]
        private StarView _bandStarView;
        [SerializeField]
        private TextMeshProUGUI _bandScore;
        [FormerlySerializedAs("_bandScoreNotSavedPill")]
        [SerializeField]
        private ColoredPillElement _scoreStatusPill;
        [SerializeField]
        private ScrollRect _cardScrollRect;
        [SerializeField]
        private float _horizontalScrollDuration = 0.25f;
        [SerializeField]
        private Ease _horizontalScrollEase = Ease.OutCubic;
        [SerializeField]
        private float _verticalScrollRate = 15f;

        [Space]
        [SerializeField]
        private GuitarScoreCard _guitarCardPrefab;
        [SerializeField]
        private DrumsScoreCard _drumsCardPrefab;
        [SerializeField]
        private VocalsScoreCard _vocalsCardPrefab;
        [SerializeField]
        private ProKeysScoreCard _keysCardPrefab;

        private enum ScrollDirection
        {
            Left,
            Right
        }

        private bool _analyzingReplay;
        private bool _restartingSong;
        private ScoreCardStatsView _statsView = ScoreCardStatsView.Basic;
        private bool _leaderboardAvailable;
        private bool _offsetModified;
        private int _humanPlayerCount;
        private string _songHashKey;
        private Dictionary<string, long> _offsets;

        private float                   _horizontalScrollStep;
        private Tween                   _horizontalScrollTween;
        private CancellationTokenSource _cancellationToken;

        private readonly List<IScoreCard<BaseStats>> _scoreCards = new();


        private void OnEnable()
        {
            var song = GlobalVariables.State.CurrentSong;

            if (GlobalVariables.State.ScoreScreenStats is null)
            {
                YargLogger.LogError("Score screen stats was null!");
                return;
            }

            var scoreScreenStats = GlobalVariables.State.ScoreScreenStats.Value;

            ShowReplayAnalysis(song, scoreScreenStats);

            _humanPlayerCount = scoreScreenStats.PlayerScores.Count(p => !p.Player.Profile.IsBot);
            _songHashKey = song.Hash.ToString();
            _offsets = SongOffsetContainer.LoadOffsets();
            // Play audience chatter, unless we are viewing a replay score
            if (SettingsManager.Settings.UseCrowdCheering.Value &&
                !GlobalVariables.State.CrowdSfxVenueOverride && !GlobalVariables.State.IsReplay)
            {
                GlobalAudioHandler.PlaySoundEffect(SfxSample.Chatter, 1.0);
            }

            // Set text
            _songTitle.text = song.Name;
            _artistName.text = song.Artist;

            var isReplay = GlobalVariables.State.IsReplay;
            var songSpeed = GlobalVariables.State.SongSpeed;
            var players = scoreScreenStats.PlayerScores.Select(static card => card.Player);
            if (!isReplay && !ScoreContainer.IsBandScoreValid(songSpeed, players))
            {
                var text = Localize.Key("Menu.ScoreScreen.BandScoreNotSaved");
                _scoreStatusPill.SetValues(text,
                    ColoredPillElement.ColoredPillPreset.HarshRed);
                _scoreStatusPill.gameObject.SetActive(true);
            }
            else if (isReplay && GlobalVariables.State.ScoreScreenStats is {ReplayWasConsistent: false})
            {
                var text = Localize.Key("Menu.ScoreScreen.InconsistentReplay");
                _scoreStatusPill.SetValues(text,
                    ColoredPillElement.ColoredPillPreset.HarshRed);
                _scoreStatusPill.gameObject.SetActive(true);
            }
            else
            {
                _scoreStatusPill.gameObject.SetActive(false);
            }
            // Set speed text (if not at 100% speed)
            if (!Mathf.Approximately(GlobalVariables.State.SongSpeed, 1f))
            {
                var speed = Localize.Percent(GlobalVariables.State.SongSpeed);

                _songTitle.text += $" ({speed})";
            }

            // Set the band score and stars
            _bandStarView.SetStars(scoreScreenStats.BandStars);
            _bandScore.text = scoreScreenStats.BandScore.ToString("N0");

            // Put the scores in!
            CreateScoreCards(scoreScreenStats);

            SetNavigationScheme();

            _sourceIcon.sprite = SongSources.SourceToIcon(song.Source);

            _cancellationToken = new CancellationTokenSource();
            _albumCover.LoadAlbumCover(song, _cancellationToken.Token, 0.2f);

            //set restarting state
            _restartingSong = false;
        }

        private void OnDisable()
        {
            // Only write back if an offset was actually toggled here; otherwise there's nothing
            // to persist and re-saving unmodified data risks clobbering entries that couldn't be
            // recovered from a corrupted file on load.
            if (_offsetModified)
            {
                SongOffsetContainer.SaveOffsets(_offsets);
            }
            MusicLibraryMenu.CurrentlyPlaying = GlobalVariables.State.CurrentSong;
            if (!Setlist.IsPlaying && !_restartingSong)
            {
                GlobalVariables.State = PersistentState.Default;
            }

            GlobalAudioHandler.StopSoundEffect(SfxSample.Chatter, 1.0);

            KillScrollTween();

            _cancellationToken?.Cancel();
            _cancellationToken?.Dispose();
            Navigator.Instance.PopScheme();
        }

        /// <summary>
        /// Bot scores are never saved to the database, so when the user opts into bot scores, this
        /// session's bot results are shown on the leaderboards as display-only entries.
        /// </summary>
        private static List<LeaderboardEntryRecord> CreateSessionBotEntries(ScoreScreenStats scoreScreenStats)
        {
            var entries = new List<LeaderboardEntryRecord>();

            // Negative IDs can't collide with the database's auto-increment IDs.
            int nextEntryId = -1;
            foreach (var botScore in scoreScreenStats.PlayerScores.Where(score => score.Player.Profile.IsBot))
            {
                var profile = botScore.Player.Profile;
                entries.Add(new LeaderboardEntryRecord
                {
                    Id = nextEntryId--,
                    PlayerId = profile.Id,
                    PlayerName = profile.Name,
                    Instrument = profile.CurrentInstrument,
                    Difficulty = profile.CurrentDifficulty,
                    Score = botScore.Stats.TotalScore,
                    NotesHit = botScore.Stats.NotesHit,
                    NotesMissed = botScore.Stats.NotesMissed,
                    IsFc = botScore.Stats.IsFullCombo,
                    Percent = botScore.Stats.Percent,
                });
            }

            return entries;
        }

        private void CreateScoreCards(ScoreScreenStats scoreScreenStats)
        {
            int fcCount = 0;
            int highScoreCount = 0;

            // Replays aren't recorded to the score database, so there's nothing to show a leaderboard for
            _leaderboardAvailable = !GlobalVariables.State.IsReplay;
            var songHash = GlobalVariables.State.CurrentSong.Hash;

            Dictionary<Instrument, HashSet<Guid>> highlightedPlayersByInstrument = null;
            List<LeaderboardEntryRecord> sessionBotEntries = null;
            if (_leaderboardAvailable)
            {
                bool showBotScores = SettingsManager.Settings.SaveScoresWithBots.Value;

                // Highlight only players whose run was actually saved (e.g. not when slowed down or
                // with bots disabled); otherwise their newest saved entry is from an earlier play.
                var songSpeed = GlobalVariables.State.SongSpeed;
                bool bandScoreSaved = ScoreContainer.IsBandScoreValid(songSpeed,
                    scoreScreenStats.PlayerScores.Select(score => score.Player));

                highlightedPlayersByInstrument = scoreScreenStats.PlayerScores
                    .Where(score => score.Player.Profile.IsBot
                        ? showBotScores
                        : bandScoreSaved && ScoreContainer.IsSoloScoreValid(songSpeed, score.Player))
                    .GroupBy(score => score.Player.Profile.CurrentInstrument)
                    .ToDictionary(group => group.Key, group => group.Select(score => score.Player.Profile.Id).ToHashSet());

                sessionBotEntries = showBotScores
                    ? CreateSessionBotEntries(scoreScreenStats)
                    : new List<LeaderboardEntryRecord>();
            }

            foreach (var score in scoreScreenStats.PlayerScores)
            {
                // Bots don't get vox
                if (!score.Player.Profile.IsBot)
                {
                    // We intentionally don't count both high score and full combo
                    if (score.Stats.IsFullCombo)
                    {
                        fcCount++;
                    }
                    else if (score.IsHighScore)
                    {
                        highScoreCount++;
                    }
                }

                IScoreCard<BaseStats> card = null;

                switch (score.Player.Profile.GameMode)
                {
                    case GameMode.FiveFretGuitar:
                    case GameMode.SixFretGuitar:
                    {
                        card = Instantiate(_guitarCardPrefab, _cardContainer);
                        ((ScoreCard<GuitarStats>)card).Initialize(score.IsHighScore, score.Player, score.Stats as GuitarStats, score.IsReplay);
                        break;
                    }
                    case GameMode.FourLaneDrums:
                    case GameMode.FiveLaneDrums:
                    case GameMode.EliteDrums:
                    {
                        card = Instantiate(_drumsCardPrefab, _cardContainer);
                        ((ScoreCard<DrumsStats>)card).Initialize(score.IsHighScore, score.Player, score.Stats as DrumsStats, score.IsReplay);
                        break;
                    }
                    case GameMode.Vocals:
                    case GameMode.PartyVocals:
                    {
                        card = Instantiate(_vocalsCardPrefab, _cardContainer);
                        ((ScoreCard<VocalsStats>)card).Initialize(score.IsHighScore, score.Player, score.Stats as VocalsStats, score.IsReplay);
                        break;
                    }
                    case GameMode.ProKeys:
                    {
                        card = Instantiate(_keysCardPrefab, _cardContainer);
                        ((ScoreCard<KeysStats>) card).Initialize(score.IsHighScore, score.Player, score.Stats as KeysStats, score.IsReplay);
                        break;
                    }
                }

                Debug.Assert(card != null, $"ScoreCard not initialized for GameMode: {score.Player.Profile.GameMode}");
                card.SetCardContents();

                if (_leaderboardAvailable)
                {
                    var highlightedPlayerIds = highlightedPlayersByInstrument.TryGetValue(
                        score.Player.Profile.CurrentInstrument, out var ids) ? ids : new HashSet<Guid>();
                    card.SetLeaderboardData(songHash, highlightedPlayerIds, sessionBotEntries);
                }

                _scoreCards.Add(card);
            }

            // Mark that the music library should refresh when next opened
            if (GlobalVariables.State.ScoreScreenStats.Value.PlayerScores.Any(e => !e.Player.Profile.IsBot))
            {
                MusicLibraryMenu.NeedsReload();
            }

            // Make sure to update the canvases since we *just* added the score cards
            Canvas.ForceUpdateCanvases();

            // If the scroll bar is active, make it all the way to the left
            InitializeScrollRect();

            // As a final bonus, play the appropriate full combo/high score vox samples, if we are not in a replay
            if (!GlobalVariables.State.IsReplay)
            {
                PlayScoreVox(fcCount, highScoreCount);
            }
        }

        private void KillScrollTween()
        {
            _horizontalScrollTween?.Kill();
            _horizontalScrollTween = null;
        }

        private void InitializeScrollRect()
        {
            KillScrollTween();
            _cardScrollRect.horizontalNormalizedPosition = 0f;
            SetupScrollStep();
        }

        private void SetupScrollStep()
        {
            var cardRect = _cardContainer.GetChild(0) as RectTransform;
            var layoutGroup = _cardContainer.GetComponent<HorizontalLayoutGroup>();
            _horizontalScrollStep = cardRect.rect.width + layoutGroup.spacing;
        }

        private static void PlayScoreVox(int fcCount, int highScoreCount)
        {
            if (fcCount > 0)
            {
                GlobalAudioHandler.PlayVoxSample(VoxSample.FullCombo);
                YargLogger.LogInfo("Playing full combo vox sample");
            }

            if (fcCount > 1)
            {
                YargLogger.LogDebug($"Playing full combo vox sample for {fcCount} times");
                switch (fcCount)
                {
                    case 2:
                        GlobalAudioHandler.PlayVoxSample(VoxSample.Times2);
                        break;
                    case 3:
                        GlobalAudioHandler.PlayVoxSample(VoxSample.Times3);
                        break;
                    case 4:
                        GlobalAudioHandler.PlayVoxSample(VoxSample.Times4);
                        break;
                    case 5:
                        GlobalAudioHandler.PlayVoxSample(VoxSample.Times5);
                        break;
                    case 6:
                        GlobalAudioHandler.PlayVoxSample(VoxSample.Times6);
                        break;
                    case > 6:
                        GlobalAudioHandler.PlayVoxSample(VoxSample.TimesMany);
                        break;
                }
            }

            if (highScoreCount > 0)
            {
                GlobalAudioHandler.PlayVoxSample(VoxSample.HighScore);
                YargLogger.LogInfo("Playing high score vox sample");
            }

            if (highScoreCount > 1)
            {
                switch (highScoreCount)
                {
                    case 2:
                        GlobalAudioHandler.PlayVoxSample(VoxSample.Times2);
                        break;
                    case 3:
                        GlobalAudioHandler.PlayVoxSample(VoxSample.Times3);
                        break;
                    case 4:
                        GlobalAudioHandler.PlayVoxSample(VoxSample.Times4);
                        break;
                    case 5:
                        GlobalAudioHandler.PlayVoxSample(VoxSample.Times5);
                        break;
                    case 6:
                        GlobalAudioHandler.PlayVoxSample(VoxSample.Times6);
                        break;
                    case > 6:
                        GlobalAudioHandler.PlayVoxSample(VoxSample.TimesMany);
                        break;
                }
            }
        }

#nullable enable
        private bool AnalyzeReplay(SongEntry songEntry, ReplayInfo? replayEntry)
#nullable disable
        {
            _analyzingReplay = true;

            var chart = songEntry.LoadChart();
            if (chart == null)
            {
                YargLogger.LogError("Chart did not load");
                _analyzingReplay = false;
                return true;
            }

            if (GlobalVariables.State.ScoreScreenStats.Value.PlayerScores.All(e => e.Player.Profile.IsBot))
            {
                YargLogger.LogInfo("No human players in ReplayEntry.");
                _analyzingReplay = false;
                return true;
            }

            if (replayEntry == null)
            {
                YargLogger.LogError("ReplayEntry is null");
                _analyzingReplay = false;
                return true;
            }

            if (replayEntry.CensorshipEnabled)
            {
                chart.ApplyCensorship();
            }

            var replayOptions = new ReplayReadOptions
            {
                KeepFrameTimes = GlobalVariables.VerboseReplays
            };
            var (result, data) = ReplayIO.TryLoadData(replayEntry, replayOptions);
            if (result != ReplayReadResult.Valid)
            {
                YargLogger.LogFormatError("Replay did not load. {0}", result);
                _analyzingReplay = false;
                return true;
            }

            var results = ReplayAnalyzer.AnalyzeReplay(chart, replayEntry, data);
            bool allPass = true;

            for (int i = 0; i < results.Length; i++)
            {
                var analysisResult = results[i];

                // Always print the stats in debug mode
#if UNITY_EDITOR || YARG_DEV_BUILD
                YargLogger.LogFormatInfo("({0}, {1}/{2}) Verification Result: {3}. Stats:\n{4}",
                    data.Frames[i].Profile.Name, data.Frames[i].Profile.CurrentInstrument,
                    data.Frames[i].Profile.CurrentDifficulty, item4: analysisResult.Passed ? "Passed" : "Failed",
                    item5: analysisResult.StatLog);
#endif

                if (!analysisResult.Passed)
                {
#if !(UNITY_EDITOR || YARG_DEV_BUILD)
                    YargLogger.LogFormatWarning("({0}, {1}/{2}) FAILED verification. Stats:\n{3}",
                        data.Frames[i].Profile.Name, data.Frames[i].Profile.CurrentInstrument,
                        data.Frames[i].Profile.CurrentDifficulty, item4: analysisResult.StatLog);
#endif
                    _analyzingReplay = false;
                    allPass = false;
                }
            }

            _analyzingReplay = false;
            return allPass;
        }

        private NavigationScheme.Entry _continueButtonEntry;
        private NavigationScheme.Entry _endEarlyButtonEntry;
        private NavigationScheme.Entry _restartButtonEntry;
        private NavigationScheme.Entry _viewReplayButtonEntry;
        private NavigationScheme.Entry _showAdvancedButtonEntry;
        private NavigationScheme.Entry _removeFavoriteButtonEntry;
        private NavigationScheme.Entry _addFavoriteButtonEntry;
        private NavigationScheme.Entry _toggleOffsetEntry;
        private NavigationScheme.Entry _scrollLeftEntry;
        private NavigationScheme.Entry _scrollRightEntry;
        private NavigationScheme.Entry _scrollUpEntry;
        private NavigationScheme.Entry _scrollDownEntry;

        private void SetNavigationScheme()
        {
            var song = GlobalVariables.State.CurrentSong;
            _continueButtonEntry = new NavigationScheme.Entry(MenuAction.Green, "Menu.Common.Continue", () =>
                {
                    if (!_analyzingReplay)
                    {
                        if (Setlist.TryAdvance(out var nextSong))
                        {
                            // Reset CurrentSong and launch back into the Gameplay scene
                            GlobalVariables.State.SetPlaybackSong(nextSong);
                            GlobalVariables.Instance.LoadScene(SceneIndex.Gameplay);
                        }
                        else
                        {
                            if (GlobalVariables.State.IsReplay)
                            {
                                GlobalVariables.State.CurrentReplay = null;
                            }

                            Setlist.EndShow();
                            GlobalVariables.Instance.LoadScene(SceneIndex.Menu);
                        }
                    }
                });

            _endEarlyButtonEntry = new NavigationScheme.Entry(MenuAction.Red, "Menu.ScoreScreen.EndSetlistEarly", () =>
            {
                Setlist.EndShow();
                GlobalVariables.Instance.LoadScene(SceneIndex.Menu);
            });

            _viewReplayButtonEntry = new NavigationScheme.Entry(MenuAction.Yellow, "Menu.ScoreScreen.ViewReplay", () =>
            {
                        _restartingSong = true;
                        // Not null, isReplay is only true if CurrentReplay is defined.
                        GlobalVariables.State.SongSpeed = GlobalVariables.State.CurrentReplay!.SongSpeed;
                        GlobalVariables.Instance.LoadScene(SceneIndex.Gameplay);
            });

            _restartButtonEntry = new NavigationScheme.Entry(MenuAction.Yellow, "Menu.ScoreScreen.RestartSong", () =>
            {
                _restartingSong = true;
                GlobalVariables.Instance.LoadScene(SceneIndex.Gameplay);
            });

            _addFavoriteButtonEntry = new NavigationScheme.Entry(MenuAction.Blue, "Menu.MusicLibrary.Popup.Item.AddToFavorites", () =>
                {
                    YargLogger.LogInfo("added favorite");
                    PlaylistContainer.FavoritesPlaylist.AddSong(song);
                    UpdateNavigationScheme(true);
                });

            _removeFavoriteButtonEntry = new NavigationScheme.Entry(MenuAction.Blue, "Menu.MusicLibrary.Popup.Item.RemoveFromFavorites", () =>
                {
                    YargLogger.LogInfo("removed favorite");
                    PlaylistContainer.FavoritesPlaylist.RemoveSong(song);
                    UpdateNavigationScheme(true);
                });

            UpdateShowAdvancedButton();

            UpdateAddOffsetButton();

            _scrollLeftEntry = new NavigationScheme.Entry(MenuAction.Left, "Menu.Common.Scroll", context =>
                {
                    ScrollScoresHorizontal(ScrollDirection.Left, context.IsRepeat);
                });

            _scrollRightEntry = new NavigationScheme.Entry(MenuAction.Right, "Menu.Common.Scroll", context =>
                {
                    ScrollScoresHorizontal(ScrollDirection.Right, context.IsRepeat);
                });

            _scrollUpEntry = new NavigationScheme.Entry(MenuAction.Up, "Menu.Common.Scroll", context =>
                {
                    ScrollScoreCard(context.Player, _verticalScrollRate);
                });

            _scrollDownEntry = new NavigationScheme.Entry(MenuAction.Down, "Menu.Common.Scroll", context =>
                {
                    ScrollScoreCard(context.Player, -1 * _verticalScrollRate);
                });

            UpdateNavigationScheme();
        }
        private void ScrollScoresHorizontal(ScrollDirection direction, bool isHeld)
        {
            float scrollableWidth = _cardScrollRect.ScrollableWidth();
            bool canScroll = scrollableWidth > 0f;
            if (!canScroll)
            {
                return;
            }

            // If dpad is held, ignore repeated inputs while tween is active
            bool isTweenActive = _horizontalScrollTween != null;
            if (isHeld && isTweenActive)
            {
                return;
            }

            float startPos = _cardScrollRect.horizontalNormalizedPosition;
            float directionMultiplier = direction == ScrollDirection.Right ? 1f : -1f;
            float targetPos = Mathf.Clamp(startPos + directionMultiplier * _horizontalScrollStep / scrollableWidth, 0f, 1f);

            if (targetPos == startPos)
            {
                return;
            }

            SmoothScrollTo(targetPos);
        }

        private void SmoothScrollTo(float targetPos)
        {
            KillScrollTween();
            _horizontalScrollTween = _cardScrollRect
                .DOHorizontalNormalizedPos(targetPos, _horizontalScrollDuration)
                .SetEase(_horizontalScrollEase)
                .SetUpdate(true)
                .OnComplete(() => _horizontalScrollTween = null);
        }

        private void ScrollScoreCard(Player.YargPlayer player, float delta)
        {
            var card = _scoreCards.FirstOrDefault(card => card.Player == player);
            card?.ScrollStats(delta);
        }

        private void CycleStatsView()
        {
            _statsView = GetNextStatsView(_statsView);
            UpdateShowAdvancedButton();

            foreach (var scoreCard in _scoreCards)
            {
                scoreCard.SetStatsView(_statsView);
            }

            UpdateNavigationScheme(true);
        }

        private ScoreCardStatsView GetNextStatsView(ScoreCardStatsView current)
        {
            bool hasAdvancedStats = HasAdvancedStatsCard();

            if (current == ScoreCardStatsView.Basic && _leaderboardAvailable)
            {
                return ScoreCardStatsView.Leaderboard;
            }

            if (current != ScoreCardStatsView.Advanced && hasAdvancedStats)
            {
                return ScoreCardStatsView.Advanced;
            }

            return ScoreCardStatsView.Basic;
        }

        private bool HasAdvancedStatsCard()
        {
            return _scoreCards.Any(card => card is not ScoreCard<VocalsStats>);
        }

        private void UpdateShowAdvancedButton()
        {
            // Always label the button after the tab it's about to switch to, so the
            // Basic -> Leaderboard -> Advanced -> Basic cycle reads consistently.
            var key = GetNextStatsView(_statsView) switch
            {
                ScoreCardStatsView.Basic       => "Menu.ScoreScreen.ShowBasic",
                ScoreCardStatsView.Leaderboard => "Menu.ScoreScreen.ShowLeaderboard",
                _                               => "Menu.ScoreScreen.ShowAdvanced",
            };
            _showAdvancedButtonEntry = new NavigationScheme.Entry(MenuAction.Orange, key, CycleStatsView);
        }

        private void ToggleOffsetToJson()
        {
            var offset = GlobalVariables.State.ScoreScreenStats.Value.MeanAverageOffset;

            var offsetMs = (long)Math.Round(offset * 1000);

            if (_offsetModified)
            {
                ToastManager.ToastSuccess($"{offsetMs}ms offset removed");
                AddSongOffsetJson(_songHashKey, -offsetMs);
            }
            else
            {
                ToastManager.ToastSuccess($"{offsetMs}ms offset added");
                AddSongOffsetJson(_songHashKey, offsetMs);
            }
            _offsetModified = !_offsetModified;
            UpdateAddOffsetButton();
            UpdateNavigationScheme(true);
        }

        private void AddSongOffsetJson(string hashKey, long offsetMilliseconds)
        {
            _offsets.TryGetValue(hashKey, out var existing);
            var newValue = existing + offsetMilliseconds;

            if (newValue == 0)
            {
                _offsets.Remove(hashKey);
            }
            else
            {
                _offsets[hashKey] = newValue;
            }
        }


        private void UpdateAddOffsetButton()
        {
            var key = _offsetModified ? "Menu.ScoreScreen.RemoveSongOffset" : "Menu.ScoreScreen.AddSongOffset";
            // Make offset button holdable, 1 second
            _toggleOffsetEntry = new NavigationScheme.Entry(
                MenuAction.Select,
                key,
                () => { }, // tap does nothing
                holdSeconds: 1f,
                onHoldHandler: ToggleOffsetToJson
            );
        }

        private void UpdateNavigationScheme(bool reset = false)
        {
            if (reset)
            {
                Navigator.Instance.PopScheme();
            }

            List<NavigationScheme.Entry> buttons = new()
            {
                _continueButtonEntry,
            };

            var isReplay = GlobalVariables.State.IsReplay;
            var song = GlobalVariables.State.CurrentSong;
            var isFavorited = PlaylistContainer.FavoritesPlaylist.ContainsSong(song);

            if (isReplay)
            {
                buttons.Add(_viewReplayButtonEntry);
            }
            else
            {
                buttons.Add(_restartButtonEntry);
            }

            if (isFavorited)
            {
                buttons.Add(_removeFavoriteButtonEntry);
            }
            else
            {
                buttons.Add(_addFavoriteButtonEntry);
            }

            if (_leaderboardAvailable || HasAdvancedStatsCard())
            {
                buttons.Add(_showAdvancedButtonEntry);
            }

            if (Setlist.HasNext)
            {
                buttons.Insert(1, _endEarlyButtonEntry);
            }

            // Now doesn't look so great when changing quickly quickly between advanced stats
            var showMeanOffset = SettingsManager.Settings.ShowMeanSongOffsetCalibration.Value switch
            {
                ShowMeanSongOffsetCalibrationMode.Always        => true,
                ShowMeanSongOffsetCalibrationMode.OnlyOnePlayer => _humanPlayerCount == 1,
                _                                                => false,
            };

            if (showMeanOffset && _statsView == ScoreCardStatsView.Advanced)
            {
                buttons.Add(_toggleOffsetEntry);
            }

            buttons.Add(_scrollLeftEntry);
            buttons.Add(_scrollRightEntry);
            buttons.Add(_scrollUpEntry);
            buttons.Add(_scrollDownEntry);
            _ = Navigator.Instance.PushScheme(new(buttons, true));
        }

        private void ShowReplayAnalysis(SongEntry song, ScoreScreenStats scoreScreenStats)
        {
#if UNITY_EDITOR || YARG_NIGHTLY_BUILD || YARG_TEST_BUILD
            if (GlobalVariables.State.IsReplay)
            {
                return;
            }
            try
            {
                if (!AnalyzeReplay(song, scoreScreenStats.ReplayInfo))
                {
                    var dialog = DialogManager.Instance.ShowMessage("Inconsistent Replay Results!",
                        "The replay analysis for this run produced inconsistent results to the actual gameplay.\n" +
                        "Please report this issue to the YARG developers on GitHub or Discord.\n\n" +
                        $"Chart Hash: {song.Hash}");
                }
            }
            catch (Exception ex)
            {
                YargLogger.LogException(ex, $"Failed to analyze replay! Song hash: {song.Hash}");
                DialogManager.Instance.ShowMessage("Failed To Analyze Replay!",
                    "The replay analysis for this run resulted in an unexpected error.\n" +
                    "Please report this issue to the YARG developers on GitHub or Discord.\n\n" +
                    $"Chart Hash: {song.Hash}");
            }
#endif
        }
    }
}
