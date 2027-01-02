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
using YARG.Menu.MusicLibrary;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Player;
using YARG.Scores;
using YARG.Settings;
using YARG.Settings.Customization;
using YARG.Song;

namespace YARG.Menu.Career
{
    public class CareerMenu : ListMenu<ViewType, SongView>
    {
        protected override int ExtraListViewPadding => 16;

        private const float RESET_HOLD_SECONDS = 1f;
        private const double PREVIEW_SCROLL_DELAY_SECONDS = 0.6;
        private const double PREVIEW_FADE_SECONDS = 1.25;

        private static int _lastSelectedIndex;
        private static Guid? _selectedTier;

        private CareerPreset _career;
        private CareerEvaluation _evaluation;
        private int _careerSaveId;

        private static CareerPreset _sessionCareer;
        private static Guid? _sessionBand;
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
        [SerializeField]
        private Sprite _mapCircle;
        [SerializeField]
        private Sprite[] _fanSprites;

        private CareerMap _map;
        private CareerBandPanel _bandPanel;

        private readonly PreviewPlayer _previewPlayer = new();
        private double _previewDelay;

        private VideoPlayer   _videoPlayer;
        private VideoPlayerSampleConsumer _videoPlayerConsumer;
        private RenderTexture _renderTex;

        private bool _videoPlaying;
        private bool _videoPreparePending;

        private UniTaskCompletionSource<bool> _videoStopped;

        protected override void Awake()
        {
            base.Awake();

            PlayerContainer.PlayerAdded += OnPlayersChanged;
            PlayerContainer.PlayerRemoved += OnPlayersChanged;
        }

        private void OnDestroy()
        {
            PlayerContainer.PlayerAdded -= OnPlayersChanged;
            PlayerContainer.PlayerRemoved -= OnPlayersChanged;

            _previewPlayer.Dispose();
            StemSettings.ApplySettings = true;
        }

        protected override void OnEnable()
        {
            base.OnEnable();

            SetMenuNavigation();

            StemSettings.ApplySettings = SettingsManager.Settings.ApplyVolumesInMusicLibrary.Value;
            _previewDelay = 0;

            // TODO: Consider whether _career and _sessionCareer should be static
            if (_career is null)
            {
                if (_sessionCareer != null)
                {
                    Initialize(_sessionCareer, LoadProgress(_sessionCareer));
                }
            }
            else
            {
                ReloadStaleProgress();

                bool backgroundLoadWasInterrupted = _backgroundCts is null && _loadedBackground == null;
                if (backgroundLoadWasInterrupted)
                {
                    StartBackgroundLoad(_career);
                }
            }

            SelectedIndex = _lastSelectedIndex;
            CheckUnlocks();
        }

        protected override void OnDisable()
        {
            base.OnDisable();

            StopVideo();
            _ = _previewPlayer.StopPreview();

            Navigator.Instance.PopScheme();

            _backgroundCts?.Cancel();
            _backgroundCts?.Dispose();
            _backgroundCts = null;
        }

        protected override void OnSelectedIndexChanged()
        {
            base.OnSelectedIndexChanged();
            PreviewSelectedSong();
        }

        private void PreviewSelectedSong()
        {
            _ = _previewPlayer.StopPreview();

            var previewVolume = SettingsManager.Settings.PreviewVolume.Value;
            if (_videoPlaying || previewVolume == 0 || CurrentSelection is not SongViewType { SongEntry: { } song })
            {
                return;
            }

            _ = _previewPlayer.StartPreview(song, previewVolume, GlobalVariables.State.SongSpeed, _previewDelay,
                PREVIEW_FADE_SECONDS, SettingsManager.Settings.CensorMatureContent.Value);
            _previewDelay = PREVIEW_SCROLL_DELAY_SECONDS;
        }

        private void SetMenuNavigation(bool pop = false)
        {
            if (pop)
            {
                Navigator.Instance.PopScheme();
            }

            _ = Navigator.Instance.PushScheme(new NavigationScheme(new ()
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
                new NavigationScheme.Entry(MenuAction.Left, "Menu.Career.ChangeTier", () => SelectAdjacentTier(-1)),
                new NavigationScheme.Entry(MenuAction.Right, "Menu.Career.ChangeTier", () => SelectAdjacentTier(1)),
                new NavigationScheme.Entry(MenuAction.Green, "Menu.Common.Confirm",
                    () => CurrentSelection?.ViewClick()),
                new NavigationScheme.Entry(MenuAction.Yellow, "Menu.Career.Reset",
                    () => { }, // a tap does nothing, only holding resets
                    holdSeconds: RESET_HOLD_SECONDS,
                    onHoldHandler: ResetCareer),
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back",
                    Back, hide: true),
            }, false));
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

            var selected = FindSelectedTier();
            _map ??= CreateMap();
            _map.ShowTour(_career.Tiers, _evaluation.Tiers, selected?.TierIndex ?? -1);

            for (var tierIndex = 0; tierIndex < _career.Tiers.Count; tierIndex++)
            {
                var tier = _career.Tiers[tierIndex];
                var result = _evaluation.Tiers[tierIndex];

                if (result != selected || !result.Unlocked)
                {
                    continue;
                }

                for (var songIndex = 0; songIndex < tier.Songs.Length; songIndex++)
                {
                    viewList.Add(new SongViewType(
                        tier.Songs[songIndex], _career.Id, tier.Id, tierIndex, songIndex, tier.VenueHint,
                        songIndex < result.Songs.Count ? result.Songs[songIndex] : null,
                        OnSongPlayed));
                }

                if (CareerCustomTours.IsOpen(_career, tier))
                {
                    viewList.Add(new ButtonViewType(Localize.Key("Menu.Career.CreateTour.AddSong"),
                        () => PickSong(tier)));
                    if (tier.IsBonus)
                    {
                        viewList.Add(new ButtonViewType(Localize.Key("Menu.Career.CreateTour.EditTheme"),
                            () => CareerThemeEditor.Open(_career, tier.Theme, theme =>
                            {
                                tier.Theme = theme;
                                SaveTour();
                            })));
                    }
                }

                var shows = _career.Tiers.Count(other => !other.IsBonus);
                if (tier == CareerCustomTours.LastShow(_career) && CareerCustomTours.CanAddShow(_career, result.CompletedSongs, false))
                {
                    var theme = CareerCustomTours.NextShowTheme(_career);
                    viewList.Add(new ButtonViewType(
                        Localize.KeyFormat("Menu.Career.CreateTour.AddRegular", shows + 1, theme.DescribeRules()),
                        () => AddShow(theme, false)));
                }

                if (tier == CareerCustomTours.LastShow(_career) && CareerCustomTours.CanAddShow(_career, result.CompletedSongs, true))
                {
                    viewList.Add(new ButtonViewType(Localize.KeyFormat("Menu.Career.CreateTour.BonusName", shows),
                        () => CareerThemeEditor.Open(_career, null, theme => AddShow(theme, true))));
                }
            }

            return viewList;
        }

        private void PickSong(CareerTier tier)
        {
            _lastSelectedIndex = SelectedIndex;
            var fits = CareerCustomTours.SongFilter(_career, tier.Theme);
            if (!SongContainer.Songs.Any(fits))
            {
                ToastManager.ToastWarning(Localize.Key("Menu.Career.Theme.NoSongs"));
                return;
            }

            MusicLibraryMenu.OpenSongPicker(song =>
            {
                CareerCustomTours.AddSong(tier, song);
                SaveTour();
            }, fits);
        }

        private void AddShow(CareerTheme theme, bool bonus)
        {
            CareerCustomTours.AddShow(_career, theme, bonus);
            SaveTour();
        }

        private void SaveTour()
        {
            CustomContentManager.Careers.SavePresetFile(_career);
            _career.SyncProgress(ScoreContainer.Careers, _careerSaveId);
            ApplyProgress(Evaluate(_career, _careerSaveId));
            RequestViewListUpdate();
            PreviewSelectedSong();
            CheckUnlocks();
        }

        private CareerMap CreateMap()
        {
            var map = CreatePanelArea<CareerMap>("Map", 0.5f, 1f);
            var viewport = CreatePanelArea<RectMask2D>("Song List Viewport", 0f, 0.5f).transform;
            viewport.SetAsFirstSibling();
            ViewObjectParent.SetParent(viewport, false);
            map.Initialize(_careerNameText, _mapCircle, SelectTier);
            return map;
        }

        private T CreatePanelArea<T>(string name, float bottom, float top) where T : Component
        {
            var area = new GameObject(name, typeof(RectTransform), typeof(T)).GetComponent<RectTransform>();
            area.SetParent(ViewObjectParent.parent, false);
            area.anchorMin = new Vector2(0f, bottom);
            area.anchorMax = new Vector2(1f, top);
            area.sizeDelta = Vector2.zero;
            return area.GetComponent<T>();
        }

        private CareerEvaluation.TierResult FindSelectedTier()
        {
            var selected = _evaluation.Tiers.FirstOrDefault(result => result.TierId == _selectedTier)
                ?? _evaluation.Tiers.FirstOrDefault(result => result.Unlocked && !result.Completed)
                ?? _evaluation.Tiers.LastOrDefault(result => result.Unlocked);
            _selectedTier = selected?.TierId;
            return selected;
        }

        private void SelectTier(int index)
        {
            _selectedTier = _evaluation.Tiers[index].TierId;
            RequestViewListUpdate();
            SelectedIndex = 0;
        }

        private void SelectAdjacentTier(int direction)
        {
            var index = (FindSelectedTier()?.TierIndex ?? 0) + direction;
            if (index >= 0 && index < _evaluation.Tiers.Count)
            {
                SelectTier(index);
            }
        }

        public void Initialize(CareerPreset career, CareerEvaluation evaluation)
        {
            if (_sessionCareer?.Id != career.Id || _sessionBand != CareerBands.Active?.Id)
            {
                // Row order is per-career (it depends on which tiers are unlocked), so the previous
                // career's index would select an unrelated song. The remembered position only needs to
                // survive within one career, to return to the song that was just played.
                _lastSelectedIndex = 0;
                _selectedTier = null;
            }

            _career = career;
            _sessionCareer = career;
            _sessionBand = CareerBands.Active?.Id;
            ApplyProgress(evaluation);

            SetText(_careerNameText, career.Name);
            SetText(_careerDescriptionText, career.Description);

            _progressDirty = false;

            RequestViewListUpdate();
            StartBackgroundLoad(career);
        }

        public static CareerEvaluation LoadProgress(CareerPreset career)
        {
            if (career.CreateYourOwn)
            {
                CareerCustomTours.UpdateUnlocks(career);
            }

            return Evaluate(career, FindSaveId(career));
        }

        public static int FindSaveId(CareerPreset career)
        {
            if (ScoreContainer.Careers is null)
            {
                YargLogger.LogError("Career: score database is not initialized, cannot resolve career save.");
                return 0;
            }

            var save = ScoreContainer.Careers.FindActiveSaveForBand(career.Id, CareerBands.Active?.Id ?? Guid.Empty);
            return save?.Id ?? 0;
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
            _bandPanel ??= CareerBandPanel.Create(_careerNameText, _careerDescriptionText, _fanSprites);
            _bandPanel.ShowBandOrHidePanel(CareerBands.Active, _career.Name);
        }

        private void OnSongPlayed()
        {
            _lastSelectedIndex = SelectedIndex;
            _progressDirty = true;
        }

        private void OnPlayersChanged(YargPlayer player)
        {
            _progressDirty = true;

            if (isActiveAndEnabled)
            {
                ReloadStaleProgress();
            }
        }

        private void ReloadStaleProgress()
        {
            if (_career is null || !_progressDirty)
            {
                return;
            }

            _progressDirty = false;
            ApplyProgress(LoadProgress(_career));
            RequestViewListUpdate();
        }

        private void ResetCareer()
        {
            if (_career is null)
            {
                return;
            }

            if (_careerSaveId <= 0)
            {
                ToastManager.ToastInformation(Localize.Key("Menu.Career.NothingToReset"));
                return;
            }

            ScoreContainer.Careers?.SoftDeleteSave(_careerSaveId);

            ApplyProgress(Evaluate(_career, 0));
            _lastSelectedIndex = 0;
            _selectedTier = null;
            RequestViewListUpdate();
            SelectedIndex = 0;

            ToastManager.ToastSuccess(Localize.Key("Menu.Career.ResetDone"));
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

            var tiers = fresh.Select(progress => _career.Tiers.FirstOrDefault(t => t.Id == progress.TierId)).ToList();

            foreach (var progress in fresh)
            {
                careers.MarkUnlockSeen(_careerSaveId, progress.TierId);
            }

            _map.Pulse(fresh.Select(progress => progress.TierIndex));
            _ = HandleUnlockDisplay(tiers);
        }

        private static string GetUnlockText(CareerTier tier)
        {
            if (!string.IsNullOrWhiteSpace(tier?.CustomUnlockText))
            {
                return tier.CustomUnlockText;
            }

            var tierName = tier?.Name ?? Localize.Key("Menu.Career.UnknownTier");
            return Localize.KeyFormat("Menu.Career.UnlockMessage", tierName);
        }

        private async UniTaskVoid HandleUnlockDisplay(List<CareerTier> tiers)
        {
            foreach (var tier in tiers)
            {
                await ShowUnlockDisplay(tier);
            }
        }

        private async UniTask ShowUnlockDisplay(CareerTier tier)
        {
            var folder = GetCareerContentFolder(_career);
            var mediaFilename = tier?.MediaFilename?.Name;
            var text = GetUnlockText(tier);

            if (tier?.CompletionBonus == CompletionBonusType.Image)
            {
                if (!string.IsNullOrEmpty(folder) && !string.IsNullOrEmpty(mediaFilename))
                {
                    var path = Path.Combine(folder, mediaFilename);
                    if (File.Exists(path))
                    {
                        await DialogManager.Instance.ShowImageDialog(Localize.Key("Menu.Career.UnlockTitle"), text, path).WaitUntilClosed();
                        return;
                    }
                }
            }

            if (tier?.CompletionBonus == CompletionBonusType.Video)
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
            _bgImage.enabled = texture != null;

            if (texture != null)
            {
                // Decoded textures come out flipped.
                _bgImage.uvRect = new Rect(0, 0, 1, -1);
            }

            _bgImage.gameObject.SetActive(texture != null);
        }

        private UniTask<bool> PlayVideo(string path)
        {
            // TODO: This also needs to reset the navigation scheme such that the only button is green, labeled skip

            if (_videoPlayer == null)
            {
                _videoPlayer = gameObject.AddComponent<VideoPlayer>();
                _videoPlayer.playOnAwake = false;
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
                _ = _previewPlayer.StopPreview();
            }

            _videoStopped = new UniTaskCompletionSource<bool>();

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
                PreviewSelectedSong();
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

            MenuManager.Instance.PopMenu();
        }
    }
}