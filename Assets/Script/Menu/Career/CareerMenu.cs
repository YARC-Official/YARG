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

        private CareerPreset _career;
        private CareerEvaluation _evaluation;
        private int _careerSaveId;

        private static CareerPreset _sessionCareer;

        public CareerPreset Career => _career;

        // The one tier whose songs are listed, or null when every tier is collapsed. Kept for the
        // session so returning from a song keeps the list as it was left.
        private static Guid? _expandedTier;

        private const float TIER_ANIMATION_SECONDS = 0.2f;

        // While a tier animation runs, the songs of both tiers are listed: one growing, one shrinking.
        private Guid? _expandingTier;
        private Guid? _collapsingTier;
        private float _animationStart;
        private float _animationProgress;

        private bool IsAnimatingTiers => _expandingTier is not null || _collapsingTier is not null;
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
        private Sprite[] _fanSprites;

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
            EnsureGigMap();

            base.OnEnable();
            UpdateGigMap();

            // A show never runs behind this menu: one still marked as playing was left early. Gig rules
            // were for the play only.
            CareerShow.EndIfRunning();
            CareerGigSession.Restore();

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
            if (_career is null)
            {
                if (_sessionCareer != null)
                {
                    Initialize(_sessionCareer, LoadProgress(_sessionCareer));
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
                ApplyProgress(LoadProgress(_career));
                RequestViewListUpdate();
                CheckUnlocks();
            }

            SelectedIndex = _lastSelectedIndex;
        }

        protected override void OnDisable()
        {
            // Its navigation sits above the menu's.
            CareerThemePage.CancelIn(transform);
            FinishTierAnimation();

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
                new NavigationScheme.Entry(MenuAction.Left, "Menu.Career.ChangeGig", () => StepGig(-1), hide: true),
                new NavigationScheme.Entry(MenuAction.Right, "Menu.Career.ChangeGig", () => StepGig(1), hide: true),
                new NavigationScheme.Entry(MenuAction.Yellow, "Menu.Career.NextGig", () => StepGig(1)),
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back",
                    Back, hide: true),
            };

            // As wide as the wider of its two labels, so the buttons after it stay put when it changes.
            entries.Add(new NavigationScheme.Entry(MenuAction.Blue,
                    _showSongDetails ? "Menu.Career.Details.Back" : "Menu.Career.Details.Show", ToggleSongDetails)
                .WithWidthOf(_showSongDetails ? "Menu.Career.Details.Show" : "Menu.Career.Details.Back"));

#if UNITY_EDITOR || DEVELOPMENT_BUILD
            entries.Add(new NavigationScheme.Entry(MenuAction.Select, "Menu.Career.DebugGrant", DebugGrantStars));
#endif

            // The last step of a built tour's show, so the last button.
            if (_navigationOrange == Orange.AddNextShow)
            {
                entries.RemoveAll(entry => entry.Action == MenuAction.Orange);
                entries.Add(new NavigationScheme.Entry(MenuAction.Orange, "Menu.Career.CreateTour.AddNext", AddNextToSelected));
            }

            _ = Navigator.Instance.PushScheme(new NavigationScheme(entries, false));
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        /// <summary>
        /// Testing aid: records a full-star completion for the selected song, or for every song of the
        /// selected tier, through the same progress sync a real completion runs (see
        /// <see cref="YARG.Dev.CareerSimulator"/>, which the dev remote's <c>simulate</c> shares).
        /// </summary>
        private void DebugGrantStars()
        {
            if (_career is null)
            {
                return;
            }

            var grants = new List<(int tierIndex, int songIndex)>();
            switch (CurrentSelection)
            {
                case SongViewType song:
                    grants.Add((song.TierIndex, song.SongIndex));
                    break;
                case TierViewType header when header.IsClickable:
                    var tierIndex = _career.Tiers.ToList().IndexOf(header.Tier);
                    for (var songIndex = 0; songIndex < header.Tier.Songs.Length; songIndex++)
                    {
                        grants.Add((tierIndex, songIndex));
                    }
                    break;
            }

            if (grants.Count == 0)
            {
                ToastManager.ToastInformation(Localize.Key("Menu.Career.DebugNothingToGrant"));
                return;
            }

            if (YARG.Dev.CareerSimulator.CareerPlayers().Count == 0)
            {
                ToastManager.ToastInformation(Localize.Key("Menu.Career.NoPlayers"));
                return;
            }

            var result = new YARG.Dev.SimulatedResult
            {
                Path = YARG.Dev.SimulationPath.Grant,
                Stars = ViewType.STARS_PER_SONG,
            };

            var granted = 0;
            foreach (var (tierIndex, songIndex) in grants)
            {
                if (!YARG.Dev.CareerSimulator.TryCommit(_career, tierIndex, songIndex, result, out var error))
                {
                    YargLogger.LogFormatError("Career: debug grant failed: {0}", error);
                    break;
                }

                granted++;
            }

            RefreshProgress();

            ToastManager.ToastSuccess(Localize.KeyFormat("Menu.Career.DebugGranted", granted));
        }
#endif

        /// <summary>
        /// Reloads progress from the database and redraws the list, presenting any new unlocks. For
        /// progress committed while this menu is open (debug grants, the dev remote).
        /// </summary>
        public void RefreshProgress()
        {
            if (_career is null)
            {
                return;
            }

            ApplyProgress(LoadProgress(_career));
            RequestViewListUpdate();

            // Only one dialog can be open. Unlocks stay unseen until the next refresh or visit.
            if (!DialogManager.Instance.IsDialogShowing)
            {
                CheckUnlocks();
            }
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

            if (_career == null)
            {
                // Not initialized yet, so return an empty list
                return viewList;
            }

            _evaluation ??= Evaluate(_career, _careerSaveId);

            // The gigs are on the map; the list is the selected gig's songs.
            var selectedGig = SelectedGig();
            UpdateGigMap();

            for (var tierIndex = 0; tierIndex < _career.Tiers.Count; tierIndex++)
            {
                var tier = _career.Tiers[tierIndex];
                var result = _evaluation.Tiers[tierIndex];

                if (tier.Id != selectedGig)
                {
                    continue;
                }

                const bool collapsed = false;

                if (result.Unlocked)
                {
                    // No header row: the map names the gig and shows its progress, fans and rules.
                }
                else
                {
                    // Gigs the band has not unlocked are not listed at all: a new career shows only
                    // its first gig, and each unlock (announced when it happens) adds its gig.
                    continue;
                }

                if (collapsed)
                {
                    continue;
                }

                var reveal = RevealFor(tier.Id);

                // A gig played as a show starts as a whole, from its first row or any of its songs.
                Action startShow = null;
                if (CareerSetlists.IsShow(tier))
                {
                    var showTierIndex = tierIndex;
                    startShow = () => StartShow(showTierIndex);
                    viewList.Add(ShowRow(tier, reveal, startShow));
                }

                // The gig ends with its closer ("finale" on screen); a show the players build ends with
                // the rows that finish it or add the next one instead.
                var buildRows = BuildRows(tier, tierIndex, result);
                var closerRow = BuildsShows ? null : CloserRow(tier, tierIndex, result);
                var lastSong = tier.Songs.Length - 1;
                while (lastSong > 0 && HidesPick(tier, lastSong, result))
                {
                    lastSong--;
                }

                for (var songIndex = 0; songIndex < tier.Songs.Length; songIndex++)
                {
                    if (HidesPick(tier, songIndex, result))
                    {
                        continue;
                    }

                    var songResult = songIndex < result.Songs.Count ? result.Songs[songIndex] : null;
                    var hidden = CareerSetlists.IsHidden(tier, tier.Songs[songIndex], songResult?.Completed ?? false);
                    viewList.Add(new SongViewType(
                        tier.Songs[songIndex], _career.Id, tier.Id, tierIndex, songIndex, tier.VenueHint,
                        closerRow is null && buildRows.Count == 0 && songIndex == lastSong, songResult,
                        OnSongPlayed) { Reveal = reveal, ShowFans = _evaluation.UsesFans, StartShow = startShow, HiddenBy = hidden ? tier : null, BandScores = ScoresFor(songResult) });

                    // A swapped song: what its best result was played on.
                    if (!tier.Songs[songIndex].IsUserPick && viewList[^1] is SongViewType swapped &&
                        PlayedSong(songResult) is { } played && !ReferenceEquals(played, tier.Songs[songIndex].SongEntry) &&
                        !(tier.Songs[songIndex].SongEntry is { } own && own.Hash.Equals(played.Hash)))
                    {
                        swapped.PlayedInstead = played;
                    }

                    // A user pick: the song of its best result, and picking one to play.
                    if (tier.Songs[songIndex].IsUserPick && viewList[^1] is SongViewType pick)
                    {
                        pick.PickedSong = PlayedSong(songResult);
                        var pickTier = tier;
                        var pickTierIndex = tierIndex;
                        var pickIndex = songIndex;
                        pick.PickSong = () => PickUserSong(pickTier, pickTierIndex, pickIndex);
                        pick.PickDetail = PickDetail(tier);
                    }
                }

                if (closerRow is not null)
                {
                    viewList.Add(closerRow);
                }

                viewList.AddRange(buildRows);
            }

            // The first row closes the top of the box the gig's rows are drawn in.
            if (viewList.Count > 0)
            {
                viewList[0].FirstInGroup = true;
            }

            return viewList;
        }

        /// <summary>
        /// Expands the tier and collapses whichever one was open, or collapses it if it was the open one.
        /// </summary>
        private void ToggleTier(CareerTier tier)
        {
            FinishTierAnimation();

            if (_expandedTier == tier.Id)
            {
                _collapsingTier = tier.Id;
                _expandedTier = null;
            }
            else
            {
                _collapsingTier = _expandedTier;
                _expandingTier = tier.Id;
                _expandedTier = tier.Id;
            }

            _animationStart = Time.unscaledTime;
            _animationProgress = 0f;

            // The collapsing tier's songs stay listed until they have shrunk away; the expanding tier's
            // are listed now at zero height. A mouse click may come from anywhere, so the selection
            // goes to the clicked header.
            RequestViewListUpdate();
            SelectTier(tier.Id);
        }

        private void Update()
        {
            if (!IsAnimatingTiers)
            {
                return;
            }

            var t = Mathf.Clamp01((Time.unscaledTime - _animationStart) / TIER_ANIMATION_SECONDS);
            if (t >= 1f)
            {
                FinishTierAnimation();
                return;
            }

            _animationProgress = Mathf.SmoothStep(0f, 1f, t);
            foreach (var song in ViewList.OfType<SongViewType>())
            {
                song.Reveal = RevealFor(song.TierId);
            }

            foreach (var show in ViewList.OfType<ShowViewType>())
            {
                show.Reveal = RevealFor(show.TierId);
            }

            RefreshViewsObjects();
        }

        private void FinishTierAnimation()
        {
            if (!IsAnimatingTiers)
            {
                return;
            }

            _expandingTier = null;
            _collapsingTier = null;

            // Dropping the collapsed tier's songs shifts every row below them, so the selection is
            // found again by what it was rather than where it was.
            var selected = CurrentSelection;
            RequestViewListUpdate();

            switch (selected)
            {
                case TierViewType header:
                    SelectTier(header.Tier.Id);
                    break;
                case SongViewType song:
                    if (!SetIndexTo(view => view is SongViewType other && other.Song.Id == song.Song.Id))
                    {
                        SelectTier(song.TierId);
                    }
                    break;
                case ShowViewType show:
                    if (!SetIndexTo(view => view is ShowViewType other && other.TierId == show.TierId))
                    {
                        SelectTier(show.TierId);
                    }
                    break;
            }
        }

        private float RevealFor(Guid tierId)
        {
            if (tierId == _expandingTier)
            {
                return _animationProgress;
            }

            if (tierId == _collapsingTier)
            {
                return 1f - _animationProgress;
            }

            return 1f;
        }

        private void SelectTier(Guid tierId)
        {
            SetIndexTo(view => view is TierViewType header && header.Tier.Id == tierId);
        }

        /// <summary>
        /// The tier the players are working on: the first unlocked one not yet completed, else the last
        /// unlocked one.
        /// </summary>
        private static Guid? CurrentTierId(CareerEvaluation evaluation)
        {
            var unlocked = evaluation?.Tiers.Where(tier => tier.Unlocked).ToList();
            if (unlocked is null || unlocked.Count == 0)
            {
                return null;
            }

            return (unlocked.FirstOrDefault(tier => !tier.Completed) ?? unlocked[^1]).TierId;
        }

        public void Initialize(CareerPreset career, CareerEvaluation evaluation)
        {
            // Compared with the session's career, not this instance's: the menu is rebuilt when the
            // menu scene reloads after a song, and must come back as it was left.
            if (_sessionCareer?.Id != career.Id)
            {
                _expandedTier = CurrentTierId(evaluation);

                // Row order is per-career (it depends on which tiers are unlocked), so the previous
                // career's index would select an unrelated song. The remembered position only needs to
                // survive within one career, to return to the song that was just played.
                _lastSelectedIndex = 0;
            }

            _career = career;
            _sessionCareer = career;
            ApplyProgress(evaluation);

            UpdateHeader();

            _progressDirty = false;

            RequestViewListUpdate();
            StartBackgroundLoad(career);
            LoadGigPictures(career);
            CheckUnlocks();
        }

        private static bool HasActivePlayers()
        {
            return PlayerContainer.Players.Any(player => !player.SittingOut && !player.Profile.IsBot);
        }

        public static CareerEvaluation LoadProgress(CareerPreset career)
        {
            return Evaluate(career, FindSaveId(career));
        }

        public static int FindSaveId(CareerPreset career)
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
                    career?.Name);
                return 0;
            }

            return CareerBands.FindSaveId(ScoreContainer.Careers, career, credit);
        }

        public static CareerEvaluation Evaluate(CareerPreset career, int careerSaveId)
        {
            var snapshot = careerSaveId > 0 && ScoreContainer.Careers is not null
                ? ScoreContainer.Careers.LoadProgressSnapshot(careerSaveId)
                : new CareerProgressSnapshot { CareerSaveId = careerSaveId };

            snapshot.CareerSaveId = careerSaveId;
            return CareerEvaluation.Evaluate(career, snapshot);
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
            if (_career is null || _careerSaveId <= 0)
            {
                return;
            }

            var careers = ScoreContainer.Careers;
            if (careers is null)
            {
                return;
            }

            // Tier 0 is unlocked from the start, so it never has an unlock to present.
            var fresh = careers.GetTierProgress(_careerSaveId)
                .Where(progress => progress.IsUnlocked && !progress.UnlockSeen && progress.TierIndex > 0)
                .OrderBy(progress => progress.TierIndex)
                .ToList();

            if (fresh.Count == 0)
            {
                return;
            }

            foreach (var progress in fresh)
            {
                careers.MarkUnlockSeen(_careerSaveId, progress.TierId);
            }

            // No dialog: the gigs open up on the map, once the new stars and fans are in (see
            // CareerMenu.Map.cs). HandleUnlockDisplay below is what used to announce them.
            _freshUnlocks.AddRange(fresh.Select(progress => progress.TierId));
            UpdateGigMap();
        }

        private string TierName(Guid tierId)
        {
            var tier = _career.Tiers.FirstOrDefault(t => t.Id == tierId);
            return tier?.Name ?? Localize.Key("Menu.Career.UnknownTier");
        }

        private async UniTaskVoid HandleUnlockDisplay(List<string> names, CareerTier tier)
        {
            var folder = GetCareerContentFolder(_career);
            var mediaFilename = tier.MediaFilename?.Name;
            var text = tier?.CustomUnlockText ?? Localize.KeyFormat("Menu.Career.UnlockMessage", Localize.List(names));

            if (tier.CompletionBonus == CompletionBonusType.Image)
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

            if (tier.CompletionBonus == CompletionBonusType.Video)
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

        private void StartBackgroundLoad(CareerPreset career)
        {
            _backgroundCts?.Cancel();
            _backgroundCts?.Dispose();
            _backgroundCts = null;

            SetBackground(null);

            var folder = GetCareerContentFolder(career);
            var backgroundImageName = career.BackgroundImageName?.Name;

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
                    backgroundImageName, career.Name, folder);
                return;
            }

            LoadBackground(career.Id, file, _backgroundCts.Token).Forget();
        }

        private static string GetCareerContentFolder(CareerPreset career)
        {
            if (career == null)
            {
                return null;
            }

            return career.DefaultPreset
                ? Path.Combine(PathHelper.StreamingAssetsPath, "career", career.Id.ToString())
                : career.GetExtraContentFolder();
        }

        private async UniTask LoadBackground(Guid careerId, string file, CancellationToken token)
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
            if (token.IsCancellationRequested || _career == null || _career.Id != careerId)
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

            // Song details are open: Back closes them (as Blue does) before leaving the gigs.
            if (_showSongDetails)
            {
                ToggleSongDetails();
                return;
            }

            MenuManager.Instance.PopMenu();
        }
    }
}