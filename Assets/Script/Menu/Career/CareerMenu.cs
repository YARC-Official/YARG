using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.Video;
using YARG.Audio;
using YARG.Career;
using YARG.Core.Audio;
using YARG.Core.IO;
using YARG.Core.Input;
using YARG.Core.Logging;
using YARG.Helpers;
using YARG.Helpers.Extensions;
using YARG.Localization;
using YARG.Menu.ListMenu;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Player;
using YARG.Scores;
using YARG.Settings;

namespace YARG.Menu.Career
{
    public partial class CareerMenu : ListMenu<ViewType, SongView>
    {
        protected override int ExtraListViewPadding => 16;

        private static int _lastSelectedIndex;

        private TourPreset _tour;
        private CareerEvaluation _evaluation;
        private int _careerSaveId;

        private static TourPreset _sessionTour;

        public TourPreset Tour => _tour;

        // The one show whose songs are listed, or null when every show is collapsed. Kept for the
        // session so returning from a song keeps the list as it was left.
        private static Guid? _expandedShow;

        private const float SHOW_ANIMATION_SECONDS = 0.2f;

        // While a show animation runs, the songs of both shows are listed: one growing, one shrinking.
        private Guid? _expandingShow;
        private Guid? _collapsingShow;
        private float _animationStart;
        private float _animationProgress;

        private bool IsAnimatingShows => _expandingShow is not null || _collapsingShow is not null;
        private bool _progressDirty;

        private CancellationTokenSource _backgroundCts;

        [SerializeField]
        private TextMeshProUGUI _careerNameText;
        [SerializeField]
        private TextMeshProUGUI _careerDescriptionText;
        [SerializeField]
        private RawImage _bgImage;
        [SerializeField]
        private RawImage _videoTexture;

        // The music library's instrument difficulty ring, for the song details (see CareerSongDetails).
        [SerializeField]
        private GameObject _difficultyRingPrefab;

        // The band's home screen on the left (see CareerMenu.Home.cs).
        [SerializeField]
        private Sprite _bandFallbackSprite;
        [SerializeField]
        private Sprite _starSprite;
        [SerializeField]
        private Sprite _goldStarSprite;
        [SerializeField]
        private CareerFanArt _fanArt;

        private VideoPlayer   _videoPlayer;
        private VideoPlayerSampleConsumer _videoPlayerConsumer;
        private RenderTexture _renderTex;

        private bool _videoPlaying;
        private bool _videoPreparePending;

        private UniTaskCompletionSource<bool> _videoStopped;


        private bool _backButtonWired;

        /// <summary>
        /// The header's back arrow closes the menu outright (MenuObject.CloseMenu); here it does what
        /// Back does, which first closes the song details.
        /// </summary>
        private void WireHeaderBackButton()
        {
            if (_backButtonWired)
            {
                return;
            }

            _backButtonWired = true;
            foreach (var button in GetComponentsInChildren<Button>(true))
            {
                var onClick = button.onClick;
                for (var i = 0; i < onClick.GetPersistentEventCount(); i++)
                {
                    if (onClick.GetPersistentMethodName(i) != nameof(MenuObject.CloseMenu))
                    {
                        continue;
                    }

                    onClick.SetPersistentListenerState(i, UnityEngine.Events.UnityEventCallState.Off);
                    onClick.AddListener(Back);
                }
            }
        }

        protected override void OnEnable()
        {
            WireHeaderBackButton();

            // Before the list measures its viewport.
            EnsureShowMap();

            base.OnEnable();
            UpdateShowMap();

            // A show never runs behind this menu: one still marked as playing was left early. Show rules
            // were for the play only.
            CareerFullSet.EndIfRunning();
            TourShowSession.Restore();

            // No career song is in progress while this menu shows. Backing out of the instrument select used
            // to leave the context set, so a quickplay song from the music library afterwards was committed
            // as this career's song.
            GlobalVariables.State.CurrentCareer = null;

            // The preview of the highlighted song starts at once on entering, as in the music library.
            StemSettings.ApplySettings = SettingsManager.Settings.ApplyVolumesInMusicLibrary.Value;
            _previewSong = null;
            _previewDelay = 0;

            SetMenuNavigation();

            // TODO: Consider whether _career and _sessionCareer should be static
            if (_tour is null)
            {
                if (_sessionTour != null)
                {
                    Initialize(_sessionTour, LoadProgress(_sessionTour));
                }

                SelectedIndex = _lastSelectedIndex;

                return;
            }

            // If everyone sat out, there's no save to load, so keep showing the current progress
            // and reload it once someone is playing again.
            bool shouldReloadProgress = _progressDirty && HasActivePlayers();
            if (shouldReloadProgress)
            {
                _progressDirty = false;

                // A song was started from this list, so whatever it produced is now in the database.
                ApplyProgress(LoadProgress(_tour));
                RequestViewListUpdate();
                CheckUnlocks();
            }

            SelectedIndex = _lastSelectedIndex;
        }

        protected override void OnDisable()
        {
            // Its navigation sits above the menu's.
            CareerThemePage.CancelIn(transform);
            FinishShowAnimation();

            base.OnDisable();

            StopPreview();
            StemSettings.ApplySettings = true;

            StopVideo();

            Navigator.Instance.PopScheme();
            _navigationSet = false;

            _backgroundCts?.Cancel();
            _backgroundCts?.Dispose();
            _backgroundCts = null;
        }

        private void SetMenuNavigation(bool pop = false)
        {
            if (pop)
            {
                Navigator.Instance.PopScheme();
            }

            _navigationSet = true;
            _navigationOrange = OrangeUse();

            var entries = new List<NavigationScheme.Entry>
            {
                new NavigationScheme.Entry(MenuAction.Up, "Menu.Common.Up",
                    ctx => {
                        SetWrapAroundState(!ctx.IsRepeat);
                        SelectedIndex--;
                    }),
                new NavigationScheme.Entry(MenuAction.Down, "Menu.Common.Down",
                    ctx => {
                        SetWrapAroundState(!ctx.IsRepeat);
                        SelectedIndex++;
                    }),
                new NavigationScheme.Entry(MenuAction.Green, "Menu.Common.Confirm", Confirm),
                _navigationOrange == Orange.EditTheme
                    ? new NavigationScheme.Entry(MenuAction.Orange, "Menu.Career.CreateTour.EditTheme", EditSelectedTheme)
                    : new NavigationScheme.Entry(MenuAction.Orange, "Menu.Retail.Substitute", PickSubstitute,
                        hide: _navigationOrange != Orange.Substitute),
                // Still work, unlisted: Yellow is the button shown for moving through the shows.
                new NavigationScheme.Entry(MenuAction.Left, "Menu.Career.ChangeShow", () => StepShow(-1), hide: true),
                new NavigationScheme.Entry(MenuAction.Right, "Menu.Career.ChangeShow", () => StepShow(1), hide: true),
                new NavigationScheme.Entry(MenuAction.Yellow, "Menu.Career.NextShow", () => StepShow(1)),
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back",
                    Back, hide: true),
            };

            // As wide as the wider of its two labels, so the buttons after it stay put when it changes.
            entries.Add(new NavigationScheme.Entry(MenuAction.Blue,
                    _showSongDetails ? "Menu.Career.Details.Back" : "Menu.Career.Details.Show", ToggleSongDetails)
                .WithWidthOf(_showSongDetails ? "Menu.Career.Details.Show" : "Menu.Career.Details.Back"));

            // The last step of a built tour's show, so the last button.
            if (_navigationOrange == Orange.AddNextShow)
            {
                entries.RemoveAll(entry => entry.Action == MenuAction.Orange);
                entries.Add(new NavigationScheme.Entry(MenuAction.Orange, "Menu.Career.CreateTour.AddNext", AddNextToSelected));
            }

            _ = Navigator.Instance.PushScheme(new NavigationScheme(entries, false));
        }

        private void SetVideoNavigation()
        {
            Navigator.Instance.PopScheme();
            _ = Navigator.Instance.PushScheme(new NavigationScheme(new()
            {
                new NavigationScheme.Entry(MenuAction.Green, "Menu.Common.Skip", StopVideo)
            }, false));
        }

        protected override List<ViewType> CreateViewList()
        {
            var viewList = new List<ViewType>();

            if (_tour == null)
            {
                // Not initialized yet, so return an empty list
                return viewList;
            }

            _evaluation ??= Evaluate(_tour, _careerSaveId);

            // The shows are on the map; the list is the selected show's songs.
            var selectedShow = SelectedShowId();
            UpdateShowMap();

            for (var showIndex = 0; showIndex < _tour.Shows.Count; showIndex++)
            {
                var show = _tour.Shows[showIndex];
                var result = _evaluation.ShowResults[showIndex];

                if (show.Id != selectedShow)
                {
                    continue;
                }

                const bool collapsed = false;

                if (result.Unlocked)
                {
                    // No header row: the map names the show and shows its progress, fans and rules.
                }
                else
                {
                    // Shows the band has not unlocked are not listed at all: a new career shows only
                    // its first show, and each unlock (announced when it happens) adds its show.
                    continue;
                }

                if (collapsed)
                {
                    continue;
                }

                var reveal = RevealFor(show.Id);

                // A show played as a full set starts as a whole, from its first row or any of its songs.
                Action startFullSet = null;
                if (CareerSetlists.IsFullSet(show))
                {
                    var fullSetShowIndex = showIndex;
                    startFullSet = () => StartFullSet(fullSetShowIndex);
                    viewList.Add(FullSetRow(show, reveal, startFullSet));
                }

                // The show ends with its finale; a show the players build ends with
                // the rows that finish it or add the next one instead.
                var buildRows = BuildRows(show, showIndex, result);
                var finaleRow = BuildsShows ? null : FinaleRow(show, showIndex, result);
                var lastSong = show.Songs.Length - 1;
                while (lastSong > 0 && HidesPick(show, lastSong, result))
                {
                    lastSong--;
                }

                for (var songIndex = 0; songIndex < show.Songs.Length; songIndex++)
                {
                    if (HidesPick(show, songIndex, result))
                    {
                        continue;
                    }

                    var songResult = songIndex < result.Songs.Count ? result.Songs[songIndex] : null;
                    var hidden = CareerSetlists.IsHidden(show, show.Songs[songIndex], songResult?.Completed ?? false);
                    viewList.Add(new SongViewType(
                        show.Songs[songIndex], _tour.Id, show.Id, showIndex, songIndex, show.VenueHint,
                        finaleRow is null && buildRows.Count == 0 && songIndex == lastSong, songResult,
                        OnSongPlayed) { Reveal = reveal, ShowFans = _evaluation.UsesFans, StartFullSet = startFullSet, HiddenBy = hidden ? show : null, BandScores = ScoresFor(songResult) });

                    // A swapped song: what its best result was played on.
                    if (!show.Songs[songIndex].IsUserPick && viewList[^1] is SongViewType swapped &&
                        PlayedSong(songResult) is { } played && !ReferenceEquals(played, show.Songs[songIndex].SongEntry) &&
                        !(show.Songs[songIndex].SongEntry is { } own && own.Hash.Equals(played.Hash)))
                    {
                        swapped.PlayedInstead = played;
                    }

                    // A user pick: the song of its best result, and picking one to play.
                    if (show.Songs[songIndex].IsUserPick && viewList[^1] is SongViewType pick)
                    {
                        pick.PickedSong = PlayedSong(songResult);
                        var pickShow = show;
                        var pickShowIndex = showIndex;
                        var pickIndex = songIndex;
                        pick.PickSong = () => PickUserSong(pickShow, pickShowIndex, pickIndex);
                        pick.PickDetail = PickDetail(show);
                    }
                }

                if (finaleRow is not null)
                {
                    viewList.Add(finaleRow);
                }

                viewList.AddRange(buildRows);
            }

            // The first row closes the top of the box the show's rows are drawn in.
            if (viewList.Count > 0)
            {
                viewList[0].FirstInGroup = true;
            }

            return viewList;
        }

        /// <summary>
        /// Expands the show and collapses whichever one was open, or collapses it if it was the open one.
        /// </summary>
        private void ToggleShow(TourShow show)
        {
            FinishShowAnimation();

            if (_expandedShow == show.Id)
            {
                _collapsingShow = show.Id;
                _expandedShow = null;
            }
            else
            {
                _collapsingShow = _expandedShow;
                _expandingShow = show.Id;
                _expandedShow = show.Id;
            }

            _animationStart = Time.unscaledTime;
            _animationProgress = 0f;

            // The collapsing show's songs stay listed until they have shrunk away; the expanding show's
            // are listed now at zero height. A mouse click may come from anywhere, so the selection
            // goes to the clicked header.
            RequestViewListUpdate();
            SelectShowRow(show.Id);
        }

        private void Update()
        {
            if (!IsAnimatingShows)
            {
                return;
            }

            var t = Mathf.Clamp01((Time.unscaledTime - _animationStart) / SHOW_ANIMATION_SECONDS);
            if (t >= 1f)
            {
                FinishShowAnimation();
                return;
            }

            _animationProgress = Mathf.SmoothStep(0f, 1f, t);
            foreach (var song in ViewList.OfType<SongViewType>())
            {
                song.Reveal = RevealFor(song.ShowId);
            }

            foreach (var show in ViewList.OfType<TourShowPlayViewType>())
            {
                show.Reveal = RevealFor(show.ShowId);
            }

            RefreshViewsObjects();
        }

        private void FinishShowAnimation()
        {
            if (!IsAnimatingShows)
            {
                return;
            }

            _expandingShow = null;
            _collapsingShow = null;

            // Dropping the collapsed show's songs shifts every row below them, so the selection is
            // found again by what it was rather than where it was.
            var selected = CurrentSelection;
            RequestViewListUpdate();

            switch (selected)
            {
                case TourShowViewType header:
                    SelectShowRow(header.Show.Id);
                    break;
                case SongViewType song:
                    if (!SetIndexTo(view => view is SongViewType other && other.Song.Id == song.Song.Id))
                    {
                        SelectShowRow(song.ShowId);
                    }
                    break;
                case TourShowPlayViewType show:
                    if (!SetIndexTo(view => view is TourShowPlayViewType other && other.ShowId == show.ShowId))
                    {
                        SelectShowRow(show.ShowId);
                    }
                    break;
            }
        }

        private float RevealFor(Guid showId)
        {
            if (showId == _expandingShow)
            {
                return _animationProgress;
            }

            if (showId == _collapsingShow)
            {
                return 1f - _animationProgress;
            }

            return 1f;
        }

        private void SelectShowRow(Guid showId)
        {
            SetIndexTo(view => view is TourShowViewType header && header.Show.Id == showId);
        }

        /// <summary>
        /// The show the players are working on: the first unlocked one not yet completed, else the last
        /// unlocked one.
        /// </summary>
        private static Guid? CurrentShowId(CareerEvaluation evaluation)
        {
            var unlocked = evaluation?.ShowResults.Where(showResult => showResult.Unlocked).ToList();
            if (unlocked is null || unlocked.Count == 0)
            {
                return null;
            }

            return (unlocked.FirstOrDefault(showResult => !showResult.Completed) ?? unlocked[^1]).ShowId;
        }

        public void Initialize(TourPreset tour, CareerEvaluation evaluation)
        {
            // Compared with the session's career, not this instance's: the menu is rebuilt when the
            // menu scene reloads after a song, and must come back as it was left.
            if (_sessionTour?.Id != tour.Id)
            {
                _expandedShow = CurrentShowId(evaluation);

                // Row order is per-career (it depends on which shows are unlocked), so the previous
                // career's index would select an unrelated song. The remembered position only needs to
                // survive within one career, to return to the song that was just played.
                _lastSelectedIndex = 0;
            }

            _tour = tour;
            _sessionTour = tour;
            ApplyProgress(evaluation);

            UpdateHeader();

            _progressDirty = false;

            RequestViewListUpdate();
            StartBackgroundLoad(tour);
            LoadShowPictures(tour);
            CheckUnlocks();
        }

        private static bool HasActivePlayers()
        {
            return PlayerContainer.Players.Any(player => !player.SittingOut && !player.Profile.IsBot);
        }

        public static CareerEvaluation LoadProgress(TourPreset tour)
        {
            return Evaluate(tour, FindSaveId(tour));
        }

        public static int FindSaveId(TourPreset tour)
        {
            if (ScoreContainer.Careers is null)
            {
                YargLogger.LogError("Career: score database is not initialized, cannot resolve career save.");
                return 0;
            }

            // The active band's save, or (no band) the save of exactly the current players.
            var credit = CareerBands.CurrentCredit(ScoreContainer.Careers);
            if (credit.Block == CareerCreditBlock.NoPlayers)
            {
                YargLogger.LogFormatError("Career: No active players for career '{0}'.",
                    tour?.Name);
                return 0;
            }

            return CareerBands.FindSaveId(ScoreContainer.Careers, tour, credit);
        }

        public static CareerEvaluation Evaluate(TourPreset tour, int careerSaveId)
        {
            var snapshot = careerSaveId > 0 && ScoreContainer.Careers is not null
                ? ScoreContainer.Careers.LoadProgressSnapshot(careerSaveId)
                : new CareerProgressSnapshot { CareerSaveId = careerSaveId };

            snapshot.CareerSaveId = careerSaveId;
            return CareerEvaluation.Evaluate(tour, snapshot);
        }

        private void ApplyProgress(CareerEvaluation evaluation)
        {
            _evaluation = evaluation;
            _careerSaveId = evaluation?.CareerSaveId ?? 0;
            LoadBandScores();
            UpdateHeader();
        }

        private void OnSongPlayed()
        {
            _lastSelectedIndex = SelectedIndex;
            _progressDirty = true;
        }

        private void CheckUnlocks()
        {
            if (_tour is null || _careerSaveId <= 0)
            {
                return;
            }

            var careers = ScoreContainer.Careers;
            if (careers is null)
            {
                return;
            }

            // Show 0 is unlocked from the start, so it never has an unlock to present.
            var fresh = careers.GetShowProgress(_careerSaveId)
                .Where(progress => progress.IsUnlocked && !progress.UnlockSeen && progress.ShowIndex > 0)
                .OrderBy(progress => progress.ShowIndex)
                .ToList();

            if (fresh.Count == 0)
            {
                return;
            }

            foreach (var progress in fresh)
            {
                careers.MarkUnlockSeen(_careerSaveId, progress.ShowId);
            }

            // No dialog: the shows open up on the map, once the new stars and fans are in (see
            // CareerMenu.Map.cs). HandleUnlockDisplay below is what used to announce them.
            _freshUnlocks.AddRange(fresh.Select(progress => progress.ShowId));
            UpdateShowMap();
        }

        private string ShowName(Guid showId)
        {
            var show = _tour.Shows.FirstOrDefault(t => t.Id == showId);
            return show?.Name ?? Localize.Key("Menu.Career.UnknownShow");
        }

        private async UniTaskVoid HandleUnlockDisplay(List<string> names, TourShow show)
        {
            var folder = GetCareerContentFolder(_tour);
            var mediaFilename = show.MediaFilename?.Name;
            var text = show?.CustomUnlockText ?? Localize.KeyFormat("Menu.Career.UnlockMessage", Localize.List(names));

            if (show.CompletionBonus == CompletionBonusType.Image)
            {
                if (!string.IsNullOrEmpty(folder) && !string.IsNullOrEmpty(mediaFilename))
                {
                    var path = Path.Combine(folder, mediaFilename);
                    if (!string.IsNullOrEmpty(path) && File.Exists(path))
                    {
                        await DialogManager.Instance.ShowImageDialog(Localize.Key("Menu.Career.UnlockTitle"), text, path).WaitUntilClosed();
                        return;
                    }
                }
            }

            if (show.CompletionBonus == CompletionBonusType.Video)
            {
                if (!string.IsNullOrEmpty(folder) && !string.IsNullOrEmpty(mediaFilename))
                {
                    var file = Path.Combine(folder, mediaFilename);
                    if (File.Exists(file))
                    {
                        await PlayVideo(file);
                    }
                }
            }

            DialogManager.Instance.ShowMessage(Localize.Key("Menu.Career.UnlockTitle"), text);
        }

        private void StartBackgroundLoad(TourPreset tour)
        {
            _backgroundCts?.Cancel();
            _backgroundCts?.Dispose();
            _backgroundCts = null;

            SetBackground(null);

            var folder = GetCareerContentFolder(tour);
            var backgroundImageName = tour.BackgroundImageName?.Name;

            if (string.IsNullOrEmpty(folder) || string.IsNullOrWhiteSpace(backgroundImageName))
            {
                // TODO: fall back to default career art once a default exists; until then no art is
                //  better than a blank stretched placeholder.
                return;
            }

            _backgroundCts = new CancellationTokenSource();

            var file = Path.Combine(folder, backgroundImageName);
            if (!File.Exists(file))
            {
                YargLogger.LogFormatWarning<string, string, string>(
                    "Career: background image `{0}` for career '{1}' was not found in `{2}`.",
                    backgroundImageName, tour.Name, folder);
                return;
            }

            LoadBackground(tour.Id, file, _backgroundCts.Token).Forget();
        }

        private static string GetCareerContentFolder(TourPreset tour)
        {
            if (tour == null)
            {
                return null;
            }

            return tour.DefaultPreset
                ? Path.Combine(PathHelper.StreamingAssetsPath, "career", tour.Id.ToString())
                : tour.GetExtraContentFolder();
        }

        private async UniTask LoadBackground(Guid tourId, string file, CancellationToken token)
        {
            Texture2D texture;
            try
            {
                // Decoding goes through the native image library, so keep it off the main thread.
                using var image = await UniTask.RunOnThreadPool(() => YARGImage.Load(file));
                if (image is null)
                {
                    YargLogger.LogFormatWarning("Career: failed to load background image `{0}`.", file);
                    return;
                }

                texture = image.LoadTexture(true);
            }
            catch (Exception e)
            {
                YargLogger.LogFormatWarning<string, string>(
                    "Career: could not decode background image `{0}`: {1}", file, e.Message);
                return;
            }

            // The rows, the career, or the whole menu may have changed while this was decoding.
            if (token.IsCancellationRequested || _tour == null || _tour.Id != tourId)
            {
                Destroy(texture);
                return;
            }

            SetBackground(texture);
        }

        private Texture2D _loadedBackground;

        private void SetBackground(Texture2D texture)
        {
            if (_bgImage == null)
            {
                return;
            }

            // Only textures this menu created are destroyed - the prefab's own reference is not ours
            // to free.
            if (_loadedBackground != null && _loadedBackground != texture)
            {
                Destroy(_loadedBackground);
            }

            _loadedBackground = texture;
            _bgImage.texture = texture;

            // Decoded textures come out flipped.
            _bgImage.uvRect = texture != null ? new Rect(0, 0, 1, -1) : new Rect(0, 0, 1, 1);

            // Without art of its own the career keeps the panel's plain tinted backdrop, the same one
            // the band's home screen sits on in the career list.
            _bgImage.enabled = true;
            _bgImage.gameObject.SetActive(true);
        }

        private UniTask<bool> PlayVideo(string path)
        {
            // TODO: This also needs to reset the navigation scheme such that the only button is green, labeled skip

            if (_videoPlayer == null)
            {
                _videoPlayer = gameObject.AddComponent<VideoPlayer>();
                _videoPlayer.renderMode = VideoRenderMode.RenderTexture;
                _videoPlayer.targetTexture = _videoTexture.texture as RenderTexture;
                _videoPlayer.audioOutputMode = VideoAudioOutputMode.APIOnly;
                _videoPlayer.prepareCompleted += OnVideoPrepared;
                _videoPlayer.loopPointReached += OnVideoEnd;
            }

            if (!_videoPlaying)
            {
                _videoPlayer.url = path;
                _videoPreparePending = true;
                _videoPlayer.Prepare();
                _videoPlaying = true;
            }

            _videoStopped = new UniTaskCompletionSource<bool>();

            _videoPlayer.loopPointReached += (VideoPlayer vp) => _videoStopped.TrySetResult(true);

            SetVideoNavigation();

            return _videoStopped.Task;
        }

        private void OnVideoPrepared(VideoPlayer player)
        {
            if (!_videoPreparePending)
            {
                return;
            }

            _videoPreparePending = false;

            if (_renderTex == null)
            {
                _renderTex = new RenderTexture((int) player.width, (int) player.height, 0, RenderTextureFormat.ARGB32);
                _videoPlayer.targetTexture = _renderTex;
                _videoTexture.texture = _renderTex;
            }

            _videoPlayerConsumer?.Dispose();
            _videoPlayerConsumer = new VideoPlayerSampleConsumer(player);
            _videoPlayerConsumer.Initialize();

            _videoPlayer.Play();
            _videoTexture.gameObject.SetActive(true);
        }

        private void OnVideoEnd(VideoPlayer player)
        {
            StopVideo();
        }

        private void StopVideo()
        {
            _videoPreparePending = false;
            _videoPlayerConsumer?.Dispose();
            _videoPlayerConsumer = null;

            if (_videoPlayer != null)
            {
                _videoPlayer.Stop();
                _videoTexture.gameObject.SetActive(false);
                _videoPlaying = false;
            }

            if (_renderTex != null)
            {
                _renderTex.Release();
                _renderTex = null;
                _videoTexture.texture = null;
            }

            SetMenuNavigation(true);
            _videoStopped?.TrySetResult(false);
        }

        private static void SetText(TextMeshProUGUI target, string text)
        {
            if (target != null)
            {
                target.text = text ?? string.Empty;
            }
        }

        private void Back()
        {
            if (_videoPlaying)
            {
                StopVideo();
                return;
            }

            // Song details are open: Back closes them (as Blue does) before leaving the shows.
            if (_showSongDetails)
            {
                ToggleSongDetails();
                return;
            }

            MenuManager.Instance.PopMenu();
        }
    }
}