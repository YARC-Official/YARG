using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Audio;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Game;
using YARG.Core.Input;
using YARG.Core.Song;
using YARG.Helpers;
using YARG.Helpers.Extensions;
using YARG.Localization;
using YARG.Menu.Data;
using YARG.Menu.Filters;
using YARG.Menu.History;
using YARG.Menu.ListMenu;
using YARG.Menu.Navigation;
using YARG.Menu.Overshell;
using YARG.Menu.Persistent;
using YARG.Player;
using YARG.Playlists;
using YARG.Scores;
using YARG.Settings;
using YARG.Song;
using Random = UnityEngine.Random;

namespace YARG.Menu.MusicLibrary
{
    internal readonly struct ScoreContext : IEquatable<ScoreContext>
    {
        public readonly Guid ProfileId;
        public readonly Instrument Instrument;
        public readonly Difficulty Difficulty;
        public readonly int HumanPlayerCount;
        public readonly HighScoreHistoryMode HighScoreHistoryMode;

        private ScoreContext(
            Guid profileId,
            Instrument instrument,
            Difficulty difficulty,
            int humanPlayerCount,
            HighScoreHistoryMode highScoreHistoryMode)
        {
            ProfileId = profileId;
            Instrument = instrument;
            Difficulty = difficulty;
            HumanPlayerCount = humanPlayerCount;
            HighScoreHistoryMode = highScoreHistoryMode;
        }

        public static ScoreContext Capture()
        {
            YargProfile profile = PlayerContainer.Players
                .Select(player => player.Profile)
                .FirstOrDefault(profile => !profile.IsBot);

            return new ScoreContext(
                profile?.Id ?? Guid.Empty,
                profile?.CurrentInstrument ?? Instrument.FiveFretGuitar,
                profile?.CurrentDifficulty ?? Difficulty.Expert,
                PlayerContainer.Players.Count(player => !player.Profile.IsBot),
                SettingsManager.Settings.HighScoreHistory);
        }

        public bool Equals(ScoreContext other)
        {
            return ProfileId == other.ProfileId &&
                Instrument == other.Instrument &&
                Difficulty == other.Difficulty &&
                HumanPlayerCount == other.HumanPlayerCount &&
                HighScoreHistoryMode == other.HighScoreHistoryMode;
        }
    }

    public enum MusicLibraryMode
    {
        QuickPlay,
        Practice,
        History
    }

    public enum MusicLibraryReloadState
    {
        None,
        Partial,
        Full
    }

    public enum MenuState
    {
        Library,
        PlaylistSelect,
        Playlist,
        Show
    }

    public partial class MusicLibraryMenu : ListMenu<ViewType, SongView>
    {
        private const int RANDOM_SONG_ID = 0;
        private const int PLAYLIST_ID = 1;
        private const int BACK_ID = 2;
        private const int RECOMMENDED_SONGS_ID = 3;
        private const int CREATE_NEW_PLAYLIST_ID = 4;
        private const int MINIMUM_ALBUM_GROUP_SIZE = 3;

        public static MusicLibraryMode LibraryMode;

        internal static Color ThemeTextColor(Color original)
        {
            if (LibraryMode == MusicLibraryMode.QuickPlay)
            {
                return original;
            }

            var (hueShift, saturationScale) = LibraryMode == MusicLibraryMode.History
                ? (-175f / 360f, 0.65f)
                : (-65f / 360f, 0.85f);
            const float opacity = 0.60f;

            // Use the HSV hue, but adjust chroma at constant HSL lightness.
            Color.RGBToHSV(original, out float hue, out float saturation, out float value);
            float chroma = value * saturation;
            float lightness = value - chroma / 2f;
            float adjustedChroma = chroma * saturationScale;
            var hueColor = Color.HSVToRGB(Mathf.Repeat(hue + hueShift, 1f), 1f, 1f);
            float minimum = lightness - adjustedChroma / 2f;
            var adjusted = new Color(
                minimum + hueColor.r * adjustedChroma,
                minimum + hueColor.g * adjustedChroma,
                minimum + hueColor.b * adjustedChroma,
                original.a);
            return Color.Lerp(original, adjusted, opacity);
        }

        internal static string StyleText(string text, Color color, int fontWeight)
        {
            return TextColorer.StyleString(text, ThemeTextColor(color), fontWeight);
        }

        public static SongEntry CurrentlyPlaying;
        public        MenuState MenuState;
        public        Playlist  SelectedPlaylist;

        private static int                     _savedIndex;
        private static SelectionSnapshot       _savedSelectionSnapshot;
        private static bool                    _hasSavedSelectionSnapshot;
        private static bool                    _forceGoToCurrentlyPlaying;
        private static SongEntry               _forceGoToSong;
        private static int                     _mainLibraryIndex = -1;
        private static MusicLibraryReloadState _reloadState = MusicLibraryReloadState.Full;
        private static Playlist                _savedPlaylist;

        public bool PlaylistMode => SelectedPlaylist != null;

        public static void SetReload(MusicLibraryReloadState state)
        {
            _reloadState = state;
        }

        public static void RequestGoToCurrentlyPlaying(SongEntry song)
        {
            CurrentlyPlaying = song;
            _forceGoToCurrentlyPlaying = song != null;
            _forceGoToSong = song;
        }

        [Space]
        [SerializeField]
        private SongSearchingField _searchField;
        [SerializeField]
        private TextMeshProUGUI _subHeader;
        [SerializeField]
        protected Sidebar _sidebar;
        [SerializeField]
        private HistoryView _historyRowPrefab;
        [SerializeField]
        private MusicLibraryPopupMenu _popupMenu;
        [SerializeField]
        private LayoutElement _helpBarSpacer;

        [Serializable]
        private struct ModeSprites
        {
            public Sprite Quickplay;
            public Sprite Practice;
            public Sprite History;
        }

        [SerializeField]
        private ModeSprites[] _modeSprites = Array.Empty<ModeSprites>();

        protected override int ExtraListViewPadding => 15;
        protected override bool CanScroll => !_popupMenu.gameObject.activeSelf;

        public bool ShouldDisplaySoloHighScores { get; private set; }

        public IReadOnlyList<SongCategory> SortedSongs => _sortedSongs;

        public int CurrentShortcutIndex
        {
            get
            {
                int shortcutIndex = 0;
                for (int i = 1; i < Shortcuts.Count; i++)
                {
                    if (Shortcuts[i].Item2 > SelectedIndex) break;

                    shortcutIndex = i;
                }

                return shortcutIndex;
            }
        }

        private CancellationTokenSource _previewCanceller;
        private PreviewContext _previewContext;
        private double _previewDelay;

        private readonly PreviewPlayer _previewPlayer = new();

        private SongEntry _currentSong;
        public List<(string, int)> Shortcuts { get; private set; } = new();

        // Doesn't go through PlaylistContainer because it is ephemeral

        private static ScoreContext _lastScoreContext;

        private readonly Dictionary<HashWrapper, List<GameRecord>> _historyBySong = new();
        private readonly Dictionary<int, List<PlayerScoreRecord>> _historyPlayersByGame = new();
        private readonly List<HistoryView> _historyRows = new();
        private ScrollRect _historyPanel;
        private bool _wasHistoryMode;
        private HashWrapper? _displayedHistorySong;

        private static bool _needsReload                  = false;
        protected      bool _needsNavigationSchemeRefresh = false;
        private        bool _setlistHadSongs;
        private NavigationScheme _navigationScheme;

        protected virtual bool SearchAllowed => true;

        public static void NeedsReload()
        {
            _needsReload = true;
        }


        protected override void Awake()
        {
            base.Awake();

            // Initialize sidebar
            _sidebar.Initialize(this, _searchField);

            // Fill in sort information
            UpdateSortInformationHeader();

            // Ensure collapsed-header sets exist for each sort attribute
            InitializeCollapsedHeaderSets();
        }

        protected override void OnViewObjectCreated(SongView viewObject)
        {
            ApplyModeArtwork(viewObject.gameObject);
        }

        internal void ApplyModeArtwork(GameObject root)
        {
            foreach (var image in root.GetComponentsInChildren<Image>(true))
            {
                if (image.sprite == null)
                {
                    continue;
                }

                foreach (var sprites in _modeSprites)
                {
                    if (image.sprite == sprites.Quickplay ||
                        image.sprite == sprites.Practice ||
                        image.sprite == sprites.History)
                    {
                        var target = LibraryMode switch
                        {
                            MusicLibraryMode.Practice => sprites.Practice,
                            MusicLibraryMode.History => sprites.History,
                            _ => sprites.Quickplay
                        };
                        image.sprite = target != null ? target : sprites.Quickplay;
                        break;
                    }
                }
            }
        }

        protected override void OnEnable()
        {
            bool showHistory = LibraryMode == MusicLibraryMode.History;
            bool leavingHistory = _wasHistoryMode && !showHistory;
            _wasHistoryMode = showHistory;
            if (showHistory)
            {
                MenuState = MenuState.Library;
                SelectedPlaylist = null;
            }
            _sidebar.SetContentsVisible(!showHistory);
            if (showHistory && _historyPanel == null)
            {
                CreateHistoryPanel();
            }
            if (_historyPanel != null)
            {
                _historyPanel.gameObject.SetActive(showHistory);
            }
            base.OnEnable();
            ApplyModeArtwork(gameObject);

            // Start Set marks the show as playing before opening Difficulty Select, and every way out of that menu
            // short of gameplay pops back here. Anything else that starts a show needs its own way to end it.
            Setlist.EndShow();

            // Playable Songs used to be a sort that also filtered the library. Preserve that
            // preference while migrating it to the independent filter.
            if (SettingsManager.Settings.LibrarySort == SortAttribute.Playable)
            {
                SettingsManager.Settings.OnlyShowPlayableSongs.SetValueWithoutNotify(true);
                var previousSort = SettingsManager.Settings.PreviousLibrarySort;
                SettingsManager.Settings.LibrarySort = previousSort == SortAttribute.Playable ||
                    previousSort == SortAttribute.Unspecified
                    ? SortAttribute.Name
                    : previousSort;
            }
            SetSidebarDifficultiesVisible(true);

            // Hack to ensure that crowd samples are stopped no matter what
            GlobalAudioHandler.StopAllSfxChannels();

            if (MenuState == MenuState.Show)
            {
                SetShowNavigationScheme();
            }
            else
            {
                SetNavigationScheme();
            }

            float helpBarHeight = ((RectTransform) HelpBar.Instance.transform).rect.height;
            _helpBarSpacer.preferredHeight = helpBarHeight + OvershellStrip.JOIN_STRIP_HEIGHT;
            if (_historyPanel != null)
            {
                ((RectTransform) _historyPanel.transform).offsetMin =
                    new Vector2(0, _helpBarSpacer.preferredHeight);
            }

            // Restore search
            if (SearchAllowed)
            {
                _searchField.Restore();
                _searchField.OnSearchQueryUpdated += UpdateSearch;
            }
            else
            {
                _searchField.gameObject.SetActive(false);
            }

            if (CurrentlyPlaying != null)
            {
                _currentSong = CurrentlyPlaying;
            }

            InitializeFilters();

            if (LibraryMode == MusicLibraryMode.History)
            {
                RefreshHistoryRecords();
            }

            StemSettings.ApplySettings = SettingsManager.Settings.ApplyVolumesInMusicLibrary.Value;
            _previewDelay = 0;
            if (showHistory)
            {
                UpdateSearch(true);
            }
            else if (_reloadState == MusicLibraryReloadState.Full)
            {
                Refresh();
            }
            else if (_reloadState == MusicLibraryReloadState.Partial)
            {
                SetRecommendedSongs();

                // Note that the order matters here: SelectedPlaylist must be set before calling UpdateSearch,
                // but SelectedIndex must be set _after_ calling UpdateSearch
                SelectedPlaylist = _savedPlaylist;

                // The saved view can be the setlist after it was emptied (on every menu scene load, for
                // instance), and an empty setlist view has nothing to show
                bool savedSetlistWasCleared = SelectedPlaylist == ShowPlaylist && ShowPlaylist.Count == 0;
                if (savedSetlistWasCleared)
                {
                    SelectedPlaylist = null;
                    MenuState = MenuState.PlaylistSelect;
                    ClearPreview();
                }
                else if (SelectedPlaylist != null)
                {
                    // Preserve the playlist select anchor across menu reloads (e.g., after playing a song)
                    _lastPlaylistSelectPlaylist = SelectedPlaylist;
                    MenuState = MenuState.Playlist;
                }

                UpdateSearch(true);

                if (savedSetlistWasCleared)
                {
                    SetNavigationScheme();
                    SelectedIndex = 0;
                }
                else if (MenuState == MenuState.Library && _mainLibraryIndex != -1)
                {
                    SelectedIndex = _mainLibraryIndex;
                }
                else
                {
                    SelectedIndex = _savedIndex;
                }
            }
            else if (leavingHistory || _currentSong != null)
            {
                if (leavingHistory)
                {
                    SetRecommendedSongs();
                }
                UpdateSearch(true);
            }

            if (MenuState == MenuState.Library && _hasSavedSelectionSnapshot)
            {
                bool returningFromSong = CurrentlyPlaying != null && !_forceGoToCurrentlyPlaying;
                RestoreSelectionSnapshot(_savedSelectionSnapshot, returningFromSong);
                _hasSavedSelectionSnapshot = false;
            }

            if (_forceGoToCurrentlyPlaying && MenuState == MenuState.Library && !PlaylistMode)
            {
                TrySelectCurrentSongPreferNaturalLocation(_forceGoToSong ?? _currentSong);
                _forceGoToCurrentlyPlaying = false;
                _forceGoToSong = null;
            }

            CurrentlyPlaying = null;
            _reloadState = MusicLibraryReloadState.None;

            // Set proper text
            _subHeader.color = ThemeTextColor(MenuData.Colors.PrimaryText);
            _subHeader.text = LibraryMode switch
            {
                MusicLibraryMode.QuickPlay => Localize.Key("Menu.Main.Options.Quickplay"),
                MusicLibraryMode.Practice  => Localize.Key("Menu.GameModes.Options.Practice"),
                MusicLibraryMode.History   => Localize.Key("Menu.History.Name"),
                _                          => throw new Exception("Unreachable.")
            };

            // Set IsPractice as well
            GlobalVariables.State.IsPractice = LibraryMode == MusicLibraryMode.Practice;
            GlobalVariables.State.CurrentReplay = null;
            GlobalVariables.State.PlayingWithReplay = false;

            // Make sure sort is not by play count if there are only bots
            if (PlayerContainer.OnlyHasBotsActive() &&
                IsDynamicScoreSort(SettingsManager.Settings.LibrarySort))
            {
                // Name makes a good fallback?
                ChangeSort(SortAttribute.Name);
            }

            // Fill in sort information
            UpdateSortInformationHeader();

            PlayerContainer.PlayerAdded += OnPlayersChanged;
            PlayerContainer.PlayerRemoved += OnPlayersChanged;

            _setlistHadSongs = ShowPlaylist.Count > 0;
            Setlist.Changed += OnSetlistChanged;

            // Reapply the current mode's palette to reused rows.
            RefreshViewsObjects();

            // Ensure the sidebar is rendered correctly on first entry
            if (showHistory)
            {
                UpdateHistoryPanel();
            }
            else
            {
                _sidebar.UpdateSidebar(true);
            }
        }

        private void RefreshHistoryRecords()
        {
            _displayedHistorySong = null;
            _historyBySong.Clear();
            _historyPlayersByGame.Clear();
            List<GameRecord> records = ScoreContainer.GetAllGameRecords();
            if (records != null)
            {
                foreach (var record in records)
                {
                    var hash = HashWrapper.Create(record.SongChecksum);
                    if (!_historyBySong.TryGetValue(hash, out var songRecords))
                    {
                        songRecords = new List<GameRecord>();
                        _historyBySong.Add(hash, songRecords);
                    }
                    songRecords.Add(record);
                }
            }

            var playerRecords = ScoreContainer.GetAllPlayerScoreRecords();
            if (playerRecords == null)
            {
                return;
            }
            foreach (var record in playerRecords)
            {
                if (!_historyPlayersByGame.TryGetValue(record.GameRecordId, out var gamePlayers))
                {
                    gamePlayers = new List<PlayerScoreRecord>();
                    _historyPlayersByGame.Add(record.GameRecordId, gamePlayers);
                }
                gamePlayers.Add(record);
            }
        }

        internal bool HasHistoryForSong(SongEntry song)
        {
            return LibraryMode != MusicLibraryMode.History ||
                _historyBySong.ContainsKey(song.Hash);
        }

        private void CreateHistoryPanel()
        {
            var panel = new GameObject("Song Play History", typeof(RectTransform), typeof(Image),
                typeof(RectMask2D), typeof(ScrollRect));
            var viewport = (RectTransform) panel.transform;
            viewport.SetParent(_sidebar.transform, false);
            viewport.anchorMin = Vector2.zero;
            viewport.anchorMax = Vector2.one;
            viewport.offsetMin = new Vector2(0, 8);
            viewport.offsetMax = new Vector2(-12, -158);
            panel.GetComponent<Image>().color = new Color(0.025f, 0.035f, 0.055f, 1);

            var content = (RectTransform) new GameObject("History Rows", typeof(RectTransform)).transform;
            content.SetParent(viewport, false);
            content.anchorMin = new Vector2(0, 1);
            content.anchorMax = Vector2.one;
            content.pivot = new Vector2(0.5f, 1);
            content.sizeDelta = new Vector2(-8, 0);
            content.anchoredPosition = new Vector2(-4, 0);

            _historyPanel = panel.GetComponent<ScrollRect>();
            _historyPanel.viewport = viewport;
            _historyPanel.content = content;
            _historyPanel.horizontal = false;
            _historyPanel.movementType = ScrollRect.MovementType.Clamped;
            _historyPanel.scrollSensitivity = 65;

            var track = new GameObject("Scrollbar", typeof(RectTransform), typeof(Image), typeof(Scrollbar));
            var trackRect = (RectTransform) track.transform;
            trackRect.SetParent(viewport, false);
            trackRect.anchorMin = Vector2.right;
            trackRect.anchorMax = Vector2.one;
            trackRect.offsetMin = new Vector2(-8, 0);
            trackRect.offsetMax = Vector2.zero;
            track.GetComponent<Image>().color = new Color(0.06f, 0.11f, 0.16f);
            var handle = new GameObject("Handle", typeof(RectTransform), typeof(Image));
            var handleRect = (RectTransform) handle.transform;
            handleRect.SetParent(trackRect, false);
            handleRect.offsetMin = handleRect.offsetMax = Vector2.zero;
            var handleImage = handle.GetComponent<Image>();
            handleImage.color = new Color(0.18f, 0.73f, 0.92f);
            var scrollbar = track.GetComponent<Scrollbar>();
            scrollbar.direction = Scrollbar.Direction.BottomToTop;
            scrollbar.handleRect = handleRect;
            scrollbar.targetGraphic = handleImage;
            _historyPanel.verticalScrollbar = scrollbar;
            _historyPanel.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
        }

        private void UpdateHistoryPanel()
        {
            var hash = (CurrentSelection as SongViewType)?.SongEntry.Hash;
            if (hash.HasValue && hash.Equals(_displayedHistorySong))
            {
                return;
            }
            _displayedHistorySong = hash;
            int rowIndex = 0;
            float height = 0;
            if (hash.HasValue && _historyBySong.TryGetValue(hash.Value, out var records))
            {
                foreach (var entry in HistoryMenu.BuildDailyHistoryRows(records, _historyPlayersByGame))
                {
                    if (rowIndex == _historyRows.Count)
                    {
                        _historyRows.Add(Instantiate(_historyRowPrefab, _historyPanel.content));
                    }
                    var row = _historyRows[rowIndex++];
                    row.gameObject.SetActive(true);
                    row.ShowCompact(entry);
                    var rect = (RectTransform) row.transform;
                    rect.anchorMin = new Vector2(0, 1);
                    rect.anchorMax = Vector2.one;
                    rect.pivot = new Vector2(0.5f, 1);
                    float rowHeight = entry is YARG.Menu.History.CategoryViewType ? 56 : 82;
                    rect.sizeDelta = new Vector2(0, rowHeight);
                    rect.anchoredPosition = new Vector2(0, -height);
                    height += rowHeight;
                }
            }
            for (int i = rowIndex; i < _historyRows.Count; i++)
            {
                _historyRows[i].gameObject.SetActive(false);
            }
            _historyPanel.StopMovement();
            _historyPanel.content.sizeDelta = new Vector2(-8, height);
            _historyPanel.content.anchoredPosition = new Vector2(-4, 0);
        }

        protected virtual void InitializeFilters()
        {
            FiltersMenu.RefreshActiveFilterPredicate();
            SetRefreshIfNeeded();
        }

        protected virtual void Initialize()
        {

        }

        private void SetRefreshIfNeeded()
        {
            var scoreContext = ScoreContext.Capture();
            bool scoreSortContextChanged = !scoreContext.Equals(_lastScoreContext);

            if (_needsReload || scoreSortContextChanged)
            {
                _lastScoreContext = scoreContext;
                _needsReload = false;

                if (scoreSortContextChanged && IsDynamicScoreSort(SettingsManager.Settings.LibrarySort))
                {
                    _searchField.Reset();
                }

                if (_reloadState != MusicLibraryReloadState.Full)
                {
                    _reloadState = MusicLibraryReloadState.Partial;
                }
            }
        }

        // Public because PopupMenu may need to reset the navigation scheme
        public virtual void SetNavigationScheme()
        {
            // Show mode sets its own navigation, don't overwrite
            if (MenuState == MenuState.Show)
            {
                return;
            }

            bool isSelectingPlaylist = MenuState == MenuState.PlaylistSelect;
            _sidebar.UpdatePlayButtonLabel(ShowPlaylist.Count > 0);
            string jumpKey = SettingsManager.Settings.NavigationJumpDistance.Value == NavigationJumpDistance.Pages
                ? "Menu.MusicLibrary.SkipPage"
                : "Menu.MusicLibrary.SkipSection";
            NavigationScheme.Entry leftEntry = MenuState == MenuState.Playlist
                ? new NavigationScheme.Entry(MenuAction.Left, "Menu.MusicLibrary.MoveInPlaylist", MovePlaylistEntryUp)
                : new NavigationScheme.Entry(MenuAction.Left, jumpKey, GoToPreviousSection);

            NavigationScheme.Entry rightEntry = MenuState == MenuState.Playlist
                ? new NavigationScheme.Entry(MenuAction.Right, "Menu.MusicLibrary.MoveInPlaylist", MovePlaylistEntryDown)
                : new NavigationScheme.Entry(MenuAction.Right, jumpKey, GoToNextSection);

            // Give yellow the same behaviour as green: press to add to set, hold to start the set
            NavigationScheme.Entry yellowEntry;

            if (SettingsManager.Settings.EnablePlayAShow.Value)
            {
                yellowEntry = new NavigationScheme.Entry(
                        MenuAction.Yellow,
                        "Menu.MusicLibrary.HoldPlayShow",
                        () => { }, // tap does nothing
                        holdSeconds: GREEN_HOLD_SECONDS,
                        onHoldHandler: EnterShowMode
                    );
            }
            else
            {
                yellowEntry = new NavigationScheme.Entry(
                        MenuAction.Yellow,
                        "Menu.MusicLibrary.AddHoldStartSet",
                        _ => AddToPlaylist(),
                        holdSeconds: GREEN_HOLD_SECONDS,
                        onHoldHandler: OnGreenHold // Use existing function
                    );
            }

            NavigationScheme.Entry blueEntry = isSelectingPlaylist
                ? new NavigationScheme.Entry(MenuAction.Blue, "Menu.MusicLibrary.HoldFilters",
                    () => { }, holdSeconds: MENU_HOLD_SECONDS,
                    onHoldHandler: OpenFilters)
                : new NavigationScheme.Entry(MenuAction.Blue, "Menu.MusicLibrary.SortAndFilter",
                    OpenSortSelect, holdSeconds: MENU_HOLD_SECONDS,
                    onHoldHandler: OpenFilters);

            NavigationScheme.Entry orangeEntry = LibraryMode == MusicLibraryMode.History
                ? new NavigationScheme.Entry(MenuAction.Orange, "Menu.MusicLibrary.HoldGoToSection",
                    () => { }, holdSeconds: MENU_HOLD_SECONDS, onHoldHandler: OpenGoToSection)
                : MenuState == MenuState.Library
                ? new NavigationScheme.Entry(MenuAction.Orange, "Menu.MusicLibrary.MoreOptionsAndGoToSection",
                    () => _popupMenu.gameObject.SetActive(true), holdSeconds: MENU_HOLD_SECONDS,
                    onHoldHandler: OpenGoToSection)
                : new NavigationScheme.Entry(MenuAction.Orange, "Menu.MusicLibrary.MoreOptions",
                    () => _popupMenu.gameObject.SetActive(true));

            var entries = new List<NavigationScheme.Entry>
            {
                new NavigationScheme.Entry(MenuAction.Up, "Menu.Common.Up",
                    ctx =>
                    {
                        if (MenuState == MenuState.Library &&
                            IsButtonHeldByPlayer(ctx.Player, MenuAction.Orange))
                        {
                            Navigator.Instance.CancelHold(ctx.Player, MenuAction.Orange);
                            GoToPreviousSection();
                        }
                        else
                        {
                            SetWrapAroundState(!ctx.IsRepeat);
                            SelectedIndex--;
                        }
                    }),
                new NavigationScheme.Entry(MenuAction.Down, "Menu.Common.Down",
                    ctx =>
                    {
                        if (MenuState == MenuState.Library &&
                            IsButtonHeldByPlayer(ctx.Player, MenuAction.Orange))
                        {
                            Navigator.Instance.CancelHold(ctx.Player, MenuAction.Orange);
                            GoToNextSection();
                        }
                        else
                        {
                            SetWrapAroundState(!ctx.IsRepeat);
                            SelectedIndex++;
                        }
                    }),
                leftEntry,
                rightEntry,
                isSelectingPlaylist ?
                    new NavigationScheme.Entry(
                        MenuAction.Green,
                        "Menu.Common.Confirm",
                        () => CurrentSelection?.PrimaryButtonClick(),
                        hide: true
                    ) :
                    CreateGreenEntry(),
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", Back, hide: true),
                yellowEntry,
                blueEntry,
                orangeEntry,
                new NavigationScheme.Entry(MenuAction.Search, "Menu.MusicLibrary.Search",
                    _searchField.Focus, hide: true),
                new NavigationScheme.Entry(MenuAction.SelectArtist, "Menu.MusicLibrary.SelectArtist",
                    () => CurrentSelection?.SecondaryTextClick(), hide: true),
            };

            if (LibraryMode == MusicLibraryMode.History)
            {
                entries.RemoveAll(entry => entry.Action == MenuAction.Yellow);
            }

            var scheme = new NavigationScheme(entries, false);
            if (MenuState == MenuState.Library)
            {
                scheme.VerticalDirectionsModifier = MenuAction.Orange;
            }

            ReplaceNavigationScheme(scheme);
        }

        private void ReplaceNavigationScheme(NavigationScheme scheme)
        {
            Navigator.Instance.ReplaceScheme(_navigationScheme, scheme);
            _navigationScheme = scheme;
        }

        private NavigationScheme.Entry CreateGreenEntry()
        {
            if (LibraryMode == MusicLibraryMode.History)
            {
                return new NavigationScheme.Entry(MenuAction.Green, "Menu.Common.Confirm",
                    () => CurrentSelection?.PrimaryButtonClick(), hide: true);
            }

            string key = ShowPlaylist.Count > 0
                ? "Menu.MusicLibrary.AddHoldStartSet"
                : "Menu.MusicLibrary.PlayHoldAddToSet";
            return new NavigationScheme.Entry(MenuAction.Green, key, OnGreenTap,
                holdSeconds: GREEN_HOLD_SECONDS, onHoldHandler: OnGreenHold, hide: true);
        }

        protected override void OnSelectedIndexChanged()
        {
            const double PREVIEW_SCROLL_DELAY = .6f;
            base.OnSelectedIndexChanged();

            if (IsFiltersMenuOpen())
            {
                return;
            }

            if (LibraryMode == MusicLibraryMode.History)
            {
                UpdateHistoryPanel();
            }
            else
            {
                _sidebar.UpdateSidebar();
            }
            if (CurrentSelection is SongViewType song)
            {
                if (CurrentlyPlaying == null && song.SongEntry == _currentSong &&
                    _previewCanceller != null && !_previewCanceller.IsCancellationRequested)
                {
                    return;
                }
                _currentSong = song.SongEntry;
            }
            else
            {
                _currentSong = null;
            }

            StopPreview();
            StartPreview(_previewDelay);

            _previewDelay = PREVIEW_SCROLL_DELAY;
        }


        protected override List<ViewType> CreateViewList()
        {
            // Shortcuts will be re-queried every time the list is refreshed
            _primaryHeaderIndex = 0;
            _recommendedHeaderIndex = -1;

            var viewList = MenuState switch
            {
                MenuState.Library        => CreateNormalViewList(),
                MenuState.PlaylistSelect => CreatePlaylistSelectViewList(),
                MenuState.Playlist       => CreatePlaylistViewList(),
                MenuState.Show           => CreateShowViewList(),
                _                        => throw new Exception("Unreachable.")
            };

            // Disable shortcuts if there are less than 2 sort headers in the viewlist
            HasSortHeaders = viewList.Count > 0 && _sortedSongs is not null && _sortedSongs.Length > 1;

            return viewList;
        }

        private List<ViewType> CreateNormalViewList()
        {
            var list = new List<ViewType>();
            _totalSongCount = 0;
            _totalStarCount = 0;
            _allVisibleSongsGold = false;
            _allVisibleSongsFullComboScoreInfo = null;

            // If `_sortedSongs` is null, then this function is being called during very first initialization,
            // which means the song list hasn't been constructed yet.
            if (_sortedSongs is null || SongContainer.Count <= 0)
            {
                return list;
            }

            if (!_sortedSongs.Any(section => section.Songs.Length > 0))
            {
                list.Add(new SortHeaderViewType(Localize.Key("Menu.MusicLibrary.NoSongsMatchCriteria"), 0, null, Array.Empty<SongEntry>()));
                return list;
            }

            bool allowdupes = SettingsManager.Settings.AllowDuplicateSongs.Value;
            int songCount = 0;
            bool hasNonGoldSong = false;
            bool hasNonFullComboSong = false;
            foreach (var section in _sortedSongs)
            {
                if (allowdupes)
                {
                    songCount += section.Songs.Length;
                    continue;
                }

                foreach (var song in section.Songs)
                {
                    if (!song.IsDuplicate)
                    {
                        ++songCount;
                    }
                }
            }

            if (!_searchField.IsSearching && LibraryMode != MusicLibraryMode.History)
            {
                list.Add(new ButtonViewType(
                    Localize.Key("Menu.MusicLibrary.Playlists"),
                    "MusicLibraryIcons[Playlists]",
                    EnterPlaylistSelectFromLibrary,
                    PLAYLIST_ID,
                    Localize.Key("Menu.MusicLibrary.PlaylistsHelp")));

                _primaryHeaderIndex += 1;

                if (SettingsManager.Settings.ShowRecommendedSongs.Value)
                {
                    if (_recommendedSongs != null)
                    {
                        string key = Localize.Key("Menu.MusicLibrary.RecommendedSongs",
                            _recommendedSongs.Length == 1 ? "Singular" : "Plural");

                        list.Add(new ButtonViewType(key, "MusicLibraryIcons[Recommended]",
                            () =>
                            {
                                bool selectTopOfList = CurrentSelection is SongViewType songView &&
                                    _recommendedSongs.Contains(songView.SongEntry);
                                bool preserveSelectedIndex = SelectedIndex != _recommendedHeaderIndex;
                                RefreshAndReselect(selectTopOfList, preserveSelectedIndex);
                            },
                            RECOMMENDED_SONGS_ID,
                            Localize.Key("Menu.MusicLibrary.RecommendedSongsHelp")
                        ));
                        _recommendedHeaderIndex = list.Count - 1;

                        foreach (var song in _recommendedSongs)
                        {
                            list.Add(new SongViewType(this, song, "recommended"));
                        }
                        _primaryHeaderIndex += _recommendedSongs.Length + 1;
                    }
                }
            }

            bool showSortHeaders = _sortedSongs.Length > 1 ||
                YARG.Menu.Filters.FiltersMenu.ActiveFilterPredicate != null;

            foreach (var (section, index) in _sortedSongs.Select((s, i) => (s, i)))
            {
                var displayName = section.Category;
                if (SettingsManager.Settings.LibrarySort == SortAttribute.Source)
                {
                    if (SongSources.TryGetSource(section.Category, out var parsedSource))
                    {
                        displayName = parsedSource.GetDisplayName();
                    }
                    else if (section.Category.Length > 0)
                    {
                        displayName = section.Category;
                    }
                    else
                    {
                        displayName = SongSources.Default.GetDisplayName();
                    }
                }

                var displayedSongs = section.Songs
                    .Where(song => allowdupes || !song.IsDuplicate)
                    .ToArray();

                SortHeaderViewType sortHeader = null;
                // When searching with the generic Search Bar, results come back under a single
                // "Search Results" category sorted by relevance.  We're showing that text in the
                // banner and hiding the redundant category header.
                bool hideSearchResultsHeader = _searchField.IsSearching &&
                    string.Equals(section.Category, "Search Results", StringComparison.OrdinalIgnoreCase);
                if (showSortHeaders && !hideSearchResultsHeader)
                {
                    Action onHeaderClicked = null;
                    if (_sortedSongs.Length > 1)
                    {
                        onHeaderClicked = () =>
                        {
                            var category = _sortedSongs[index];
                            if (_collapsedHeaders[SettingsManager.Settings.LibrarySort].Contains(category))
                            {
                                _collapsedHeaders[SettingsManager.Settings.LibrarySort].Remove(category);
                            }
                            else
                            {
                                _collapsedHeaders[SettingsManager.Settings.LibrarySort].Add(category);
                            }

                            var (headerIndex, offset) = GetClosestHeaderIndexAndOffset();
                            RequestViewListUpdate();
                            var closestHeader = ViewList[_sectionHeaderIndices[headerIndex]];
                            if (closestHeader is SortHeaderViewType closestSortHeader && closestSortHeader.Collapsed)
                            {
                                // If the current section is collapsed, return to its header.
                                offset = 0;
                            }
                            SelectedIndex = _sectionHeaderIndices[headerIndex] + offset;
                        };
                    }

                    string shortcutName = SettingsManager.Settings.LibrarySort == SortAttribute.Source
                        ? displayName
                        : section.CategoryGroup;

                    sortHeader = new SortHeaderViewType(
                        displayName,
                        displayedSongs.Length,
                        shortcutName,
                        displayedSongs,
                        _collapsedHeaders[SettingsManager.Settings.LibrarySort].Contains(section),
                        onHeaderClicked);
                    list.Add(sortHeader);
                }

                int sectionTotalStars = 0;
                bool sectionHasNonGoldSong = false;
                ViewType.ScoreInfo? sectionFullComboScoreInfo = null;
                bool sectionHasNonFullComboSong = false;
                bool includeSongs = _sortedSongs.Length <= 1 || !_collapsedHeaders[SettingsManager.Settings.LibrarySort].Contains(section);

                void AddSong(SongEntry song)
                {
                    StarAmount? starAmount;

                    if (includeSongs)
                    {
                        var songView = new SongViewType(this, song);
                        list.Add(songView);
                        starAmount = songView.GetStarAmount();
                    }
                    else
                    {
                        starAmount = SongViewType.GetStarAmountForSong(song);
                    }

                    if (starAmount is not null)
                    {
                        sectionTotalStars += starAmount.Value.GetStarCount();
                    }

                    bool isNotGold = starAmount != StarAmount.StarGold;
                    sectionHasNonGoldSong |= isNotGold;
                    hasNonGoldSong |= isNotGold;

                    var scoreInfo = SongViewType.GetScoreInfoForSong(song);
                    sectionHasNonFullComboSong |= scoreInfo is not { IsFc: true };
                    sectionFullComboScoreInfo ??= scoreInfo;
                    hasNonFullComboSong |= scoreInfo is not { IsFc: true };
                    _allVisibleSongsFullComboScoreInfo ??= scoreInfo;
                }

                var secondaryAlbumSort = SettingsManager.Settings.SecondaryAlbumSort.Value;
                // Qualified filters preserve the configured sort hierarchy, just like primary
                // headers do. Unrestricted text searches flatten results by relevance instead.
                bool includeSecondaryGroups = includeSongs &&
                    (!_searchField.IsSearching || !_searchField.IsUnspecified);
                if (includeSecondaryGroups && SettingsManager.Settings.LibrarySort == SortAttribute.Source &&
                    SettingsManager.Settings.SecondarySourceSort.Value == SecondarySourceSortMode.Intensity)
                {
                    var players = PlayerContainer.Players
                        .Where(player => !player.Profile.IsBot)
                        .ToArray();
                    Instrument intensityInstrument = players.Length == 1
                        ? players[0].Profile.CurrentInstrument
                        : Instrument.Band;
                    string iconName = intensityInstrument switch
                    {
                        Instrument.Band => "band",
                        Instrument.ProGuitar_22Fret => "realGuitar",
                        Instrument.ProBass_22Fret => "realBass",
                        _ => intensityInstrument.ToResourceName(),
                    };
                    string iconPath = $"InstrumentIcons[{iconName}]";

                    var intensityGroups = displayedSongs
                        .GroupBy(song => song.HasInstrument(intensityInstrument) &&
                            song[intensityInstrument].IsActive()
                                ? (int?) song[intensityInstrument].Intensity
                                : null)
                        .OrderBy(group => group.Key.HasValue ? 0 : 1)
                        .ThenBy(group => group.Key)
                        .ToArray();

                    foreach (var intensityGroup in intensityGroups)
                    {
                        var songs = intensityGroup.OrderBy(song => song.Name).ToArray();
                        string intensityLabel = intensityGroup.Key.HasValue
                            ? FiltersMenu.GetIntensityLabel(intensityGroup.Key.Value)
                            : Localize.Key(IntensityLabels.NoPartKey);
                        var intensityHeader = new SecondaryHeaderViewType(
                            intensityLabel, songs.Length, iconPath);
                        list.Add(intensityHeader);
                        int starsBeforeIntensity = sectionTotalStars;
                        bool intensityHasNonGoldSong = false;
                        ViewType.ScoreInfo? intensityFullComboScoreInfo = null;
                        bool intensityHasNonFullComboSong = false;
                        foreach (var song in songs)
                        {
                            AddSong(song);
                            intensityHasNonGoldSong |=
                                SongViewType.GetStarAmountForSong(song) != StarAmount.StarGold;
                            var scoreInfo = SongViewType.GetScoreInfoForSong(song);
                            intensityHasNonFullComboSong |= scoreInfo is not { IsFc: true };
                            intensityFullComboScoreInfo ??= scoreInfo;
                        }
                        intensityHeader.TotalStarsCount = sectionTotalStars - starsBeforeIntensity;
                        intensityHeader.HasGoldStars = !intensityHasNonGoldSong;
                        intensityHeader.FullComboScoreInfo = intensityHasNonFullComboSong
                            ? null
                            : intensityFullComboScoreInfo;
                    }
                }
                else if (includeSecondaryGroups && SettingsManager.Settings.LibrarySort >= SortAttribute.Instrument &&
                    SettingsManager.Settings.SecondaryIntensitySort.Value == SecondaryIntensitySortMode.Source)
                {
                    var sourceGroups = displayedSongs
                        .GroupBy(song => song.Source)
                        .OrderBy(group => SongSources.SourceToGameName(group.Key),
                            StringComparer.OrdinalIgnoreCase)
                        .ThenBy(group => group.Key, StringComparer.OrdinalIgnoreCase);

                    foreach (var sourceGroup in sourceGroups)
                    {
                        var songs = sourceGroup.OrderBy(song => song.Name).ToArray();
                        string sourceLabel;
                        if (SongSources.TryGetSource(sourceGroup.Key, out var parsedSource))
                        {
                            sourceLabel = parsedSource.GetDisplayName();
                        }
                        else if (sourceGroup.Key.Length > 0)
                        {
                            sourceLabel = sourceGroup.Key;
                        }
                        else
                        {
                            sourceLabel = SongSources.Default.GetDisplayName();
                        }

                        var sourceHeader = new SecondaryHeaderViewType(
                            sourceLabel, songs.Length, SongSources.SourceToIcon(sourceGroup.Key));
                        list.Add(sourceHeader);
                        int starsBeforeSource = sectionTotalStars;
                        bool sourceHasNonGoldSong = false;
                        ViewType.ScoreInfo? sourceFullComboScoreInfo = null;
                        bool sourceHasNonFullComboSong = false;
                        foreach (var song in songs)
                        {
                            AddSong(song);
                            sourceHasNonGoldSong |=
                                SongViewType.GetStarAmountForSong(song) != StarAmount.StarGold;
                            var scoreInfo = SongViewType.GetScoreInfoForSong(song);
                            sourceHasNonFullComboSong |= scoreInfo is not { IsFc: true };
                            sourceFullComboScoreInfo ??= scoreInfo;
                        }
                        sourceHeader.TotalStarsCount = sectionTotalStars - starsBeforeSource;
                        sourceHeader.HasGoldStars = !sourceHasNonGoldSong;
                        sourceHeader.FullComboScoreInfo = sourceHasNonFullComboSong
                            ? null
                            : sourceFullComboScoreInfo;
                    }
                }
                else if (includeSecondaryGroups &&
                    SettingsManager.Settings.LibrarySort == SortAttribute.Artist &&
                    secondaryAlbumSort != SecondaryAlbumSortMode.Off)
                {
                    IEnumerable<IGrouping<SortString, SongEntry>> albumGroups = displayedSongs
                        .GroupBy(song => song.Album)
                        .Where(group => group.Key.Length > 0 && group.Count() >= MINIMUM_ALBUM_GROUP_SIZE);

                    bool sortAlbumsByYear = secondaryAlbumSort is
                        SecondaryAlbumSortMode.AlbumsByYearSongsByTitle or
                        SecondaryAlbumSortMode.AlbumsByYearSongsByTrack;
                    albumGroups = sortAlbumsByYear
                        ? albumGroups.OrderBy(group => group.Min(song => song.YearAsNumber))
                            .ThenBy(group => group.Key)
                        : albumGroups.OrderBy(group => group.Key);

                    var groupedAlbums = albumGroups.ToArray();
                    var groupedSongs = new HashSet<SongEntry>(groupedAlbums.SelectMany(group => group));

                    // Songs without enough same-album companions appear immediately below the artist
                    // header. Year-based modes sort them by year, then retain their existing title order.
                    var ungroupedSongs = displayedSongs.Where(song => !groupedSongs.Contains(song));
                    if (sortAlbumsByYear)
                    {
                        ungroupedSongs = ungroupedSongs.OrderBy(song => song.YearAsNumber);
                    }

                    foreach (var song in ungroupedSongs)
                    {
                        AddSong(song);
                    }

                    foreach (var album in groupedAlbums)
                    {
                        var albumSongs = secondaryAlbumSort is
                            SecondaryAlbumSortMode.AlbumsByTitleSongsByTrack or
                            SecondaryAlbumSortMode.AlbumsByYearSongsByTrack
                            ? album.OrderBy(song => song.AlbumTrack).ThenBy(song => song.Name).ToArray()
                            : album.OrderBy(song => song.Name).ToArray();
                        var albumHeader = new SecondaryHeaderViewType(album.Key, albumSongs.Length);
                        list.Add(albumHeader);
                        int starsBeforeAlbum = sectionTotalStars;
                        bool albumHasNonGoldSong = false;
                        ViewType.ScoreInfo? albumFullComboScoreInfo = null;
                        bool albumHasNonFullComboSong = false;
                        foreach (var song in albumSongs)
                        {
                            AddSong(song);
                            albumHasNonGoldSong |=
                                SongViewType.GetStarAmountForSong(song) != StarAmount.StarGold;
                            var scoreInfo = SongViewType.GetScoreInfoForSong(song);
                            albumHasNonFullComboSong |= scoreInfo is not { IsFc: true };
                            albumFullComboScoreInfo ??= scoreInfo;
                        }
                        albumHeader.TotalStarsCount = sectionTotalStars - starsBeforeAlbum;
                        albumHeader.HasGoldStars = !albumHasNonGoldSong;
                        albumHeader.FullComboScoreInfo = albumHasNonFullComboSong
                            ? null
                            : albumFullComboScoreInfo;
                    }
                }
                else
                {
                    foreach (var song in displayedSongs)
                    {
                        AddSong(song);
                    }
                }
                _totalStarCount += sectionTotalStars;

                if (sortHeader != null)
                {
                    sortHeader.TotalStarsCount = sectionTotalStars;
                    sortHeader.HasGoldStars = !sectionHasNonGoldSong;
                    sortHeader.FullComboScoreInfo = sectionHasNonFullComboSong
                        ? null
                        : sectionFullComboScoreInfo;
                }
            }

            _totalSongCount = songCount;
            _allVisibleSongsGold = songCount > 0 && !hasNonGoldSong;
            if (songCount == 0 || hasNonFullComboSong)
            {
                _allVisibleSongsFullComboScoreInfo = null;
            }
            CalculateCategoryHeaderIndices(list);
            return list;
        }

        private void ExitLibrary()
        {
            ShowPlaylist.Clear();
            _ = _previewPlayer.StopPreview();
            StemSettings.ApplySettings = true;
            MenuManager.Instance.PopMenu();
        }

        private bool TrySelectCurrentSongPreferNaturalLocation(SongEntry targetSong)
        {
            if (targetSong == null)
                return false;

            int newPositionStartIndex = _recommendedHeaderIndex != -1 ? _primaryHeaderIndex : 0;
            bool selected = SetIndexTo(i => i is SongViewType view &&
                view.SongEntry.SortBasedLocation == targetSong.SortBasedLocation,
                newPositionStartIndex);
            return selected;
        }

        public void Refresh(bool refreshNavigationScheme = true)
        {
            FiltersMenu.RefreshActiveFilterPredicate();
            SetRecommendedSongs();
            _searchField.Reset();
            UpdateSearch(true);
            if (!refreshNavigationScheme) return;

            if (IsNavigationSchemeBlocked())
            {
                _needsNavigationSchemeRefresh = true;
                return;
            }

            SetNavigationScheme();
        }

        protected bool IsNavigationSchemeBlocked()
        {
            if (_popupMenu != null && _popupMenu.gameObject.activeSelf)
                return true;

            if (DialogManager.Instance != null && DialogManager.Instance.IsDialogShowing)
                return true;

            return false;
        }

        private void OnSetlistChanged()
        {
            // The green button's action and label depend on whether the setlist is empty
            bool hasSongs = ShowPlaylist.Count > 0;
            if (hasSongs == _setlistHadSongs)
            {
                return;
            }

            _setlistHadSongs = hasSongs;
            if (IsNavigationSchemeBlocked())
            {
                _needsNavigationSchemeRefresh = true;
                return;
            }

            SetNavigationScheme();
        }

        public void RefreshNavigationSchemeAfterPopup()
        {
            if (!_needsNavigationSchemeRefresh) return;

            _needsNavigationSchemeRefresh = false;
            SetNavigationScheme();
        }

        private void ClearPreview()
        {
            StopPreview(clearCurrentSong: true);
        }

        private void StopPreview(bool clearCurrentSong = false)
        {
            if (clearCurrentSong)
            {
                _currentSong = null;
            }

            _ = _previewPlayer.StopPreview();
        }

        private void EnterPlaylistSelectFromLibrary()
        {
            MenuState = MenuState.PlaylistSelect;
            ClearPreview();

            Refresh();

            if (ViewList.Count > 0)
            {
                SelectedIndex = 0;
            }
            else
            {
                _sidebar.UpdateSidebar(true);
            }
        }

        protected void Update()
        {
            if (_needsNavigationSchemeRefresh && !IsNavigationSchemeBlocked())
            {
                _needsNavigationSchemeRefresh = false;
                SetNavigationScheme();
            }

            if (_needsReload && !IsNavigationSchemeBlocked() && !IsFiltersMenuOpen())
            {
                RefreshForChangedPlayers();
            }
        }

        private void RefreshForChangedPlayers()
        {
            _needsReload = false;
            _lastScoreContext = ScoreContext.Capture();
            _reloadState = MusicLibraryReloadState.None;

            if (MenuState == MenuState.Library)
            {
                RefreshAndReselect(refreshNavigationScheme: false);
            }
            else
            {
                RefreshViewsObjects();
            }
        }

        private void StartPreview(double delay)
        {
            if (_currentSong == null)
            {
                return;
            }

            if (IsFiltersMenuOpen())
            {
                return;
            }

            const double FADE_DURATION = 1.25;
            float previewVolume = SettingsManager.Settings.PreviewVolume.Value;
            if (previewVolume == 0)
            {
                return;
            }

            _ = _previewPlayer.StartPreview(
                _currentSong,
                previewVolume,
                GlobalVariables.State.SongSpeed,
                delay,
                FADE_DURATION,
                SettingsManager.Settings.CensorMatureContent.Value);
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            SetSidebarDifficultiesVisible(false);
            Setlist.Changed -= OnSetlistChanged;

            // Unsubscribe before the early-out below, or the static player events keep calling into a
            // destroyed menu when the Navigator is already gone at shutdown.
            _searchField.OnSearchQueryUpdated -= UpdateSearch;
            PlayerContainer.PlayerAdded -= OnPlayersChanged;
            PlayerContainer.PlayerRemoved -= OnPlayersChanged;

            if (Navigator.Instance == null) return;

            // Save state
            _savedIndex = SelectedIndex;
            _savedPlaylist = SelectedPlaylist;
            if (MenuState == MenuState.Library && !PlaylistMode)
            {
                bool preserveIndexOnDynamicSort = IsDynamicScoreSort(SettingsManager.Settings.LibrarySort);
                _savedSelectionSnapshot = CaptureSelectionSnapshot(preserveIndexOnDynamicSort);
                _hasSavedSelectionSnapshot = true;
            }
            else
            {
                _hasSavedSelectionSnapshot = false;
            }

            Navigator.Instance.RemoveScheme(_navigationScheme);
            _navigationScheme = null;

            StopPreview();
        }

        private void OnDestroy()
        {
            _previewPlayer.Dispose();
            _reloadState = MusicLibraryReloadState.Partial;
            StemSettings.ApplySettings = true;
        }

        private void InitializeCollapsedHeaderSets()
        {
            foreach (SortAttribute attribute in Enum.GetValues(typeof(SortAttribute)))
            {
                if (!_collapsedHeaders.ContainsKey(attribute))
                {
                    _collapsedHeaders.Add(attribute, new HashSet<SongCategory>(_comparer));
                }
            }
        }

        public void Back()
        {
            if (_searchField.IsSearching)
            {
                _searchField.ClearFilterQueries();
                return;
            }

            switch(MenuState)
            {
                case MenuState.Playlist:
                    ExitPlaylistView();
                    break;
                case MenuState.PlaylistSelect:
                    ExitPlaylistSelect();
                    break;
                case MenuState.Show:
                    LeaveShowMode();
                    break;
                case MenuState.Library:
                    ExitLibrary();
                    break;
            }
        }

        private bool IsButtonHeldByPlayer(YargPlayer player, MenuAction button)
        {
            return Navigator.Instance.IsActionHeld(player, button);
        }

        private const float GREEN_HOLD_SECONDS = 1f;
        private const float MENU_HOLD_SECONDS = 1f;

        private void OnGreenTap(NavigationContext _)
        {
            ExecuteGreenTapAction();
        }

        public void ExecuteGreenTapAction()
        {
            if (CurrentSelection is not SongViewType)
            {
                CurrentSelection?.PrimaryButtonClick();
                return;
            }

            bool setListNotEmpty = ShowPlaylist.Count > 0;

            if (setListNotEmpty)
            {
                // same as Yellow: Add to Setlist
                AddToPlaylist();
            }
            else
            {
                // same as old Green confirm: Play song
                CurrentSelection?.PrimaryButtonClick();
            }
        }

        private void OnGreenHold(NavigationContext _)
        {
            ExecuteGreenHoldAction();
        }

        public void ExecuteGreenHoldAction()
        {
            bool setListNotEmpty = ShowPlaylist.Count > 0;

            if (setListNotEmpty)
            {
                // same as Yellow: Start Setlist
                // Blue is now used for filters
                StartSetlist();
            }
            else
            {
                // same as Yellow: Add to Setlist
                AddToPlaylist();
            }
        }

        private void OpenSortSelect()
        {
            if (MenuState != MenuState.PlaylistSelect)
                _popupMenu.OpenSortSelect();
        }

        private void OpenGoToSection()
        {
            if (MenuState == MenuState.Library && HasSortHeaders)
                _popupMenu.OpenGoToSection();
        }

        private void GoToNextSection()
        {
            if (SettingsManager.Settings.NavigationJumpDistance.Value == NavigationJumpDistance.Pages)
            {
                SelectedIndex = GetPageJumpIndex(1);
                return;
            }

            var i = _sectionHeaderIndices.BinarySearch(SelectedIndex);
            i = i < 0 ? ~i : i + 1;
            if (i >= _sectionHeaderIndices.Count)
                return;

            SelectedIndex = _sectionHeaderIndices[i];
        }

        private void GoToPreviousSection()
        {
            if (SettingsManager.Settings.NavigationJumpDistance.Value == NavigationJumpDistance.Pages)
            {
                SelectedIndex = GetPageJumpIndex(-1);
                return;
            }

            var i = _sectionHeaderIndices.BinarySearch(SelectedIndex);
            i = i < 0 ? ~i - 1 : i - 1;
            if (i < 0)
                return;

            SelectedIndex = _sectionHeaderIndices[i];
        }

        public void SelectRandomSong()
        {
            var songIndices = new List<int>();
            for (int i = 0; i < ViewList.Count; i++)
            {
                if (ViewList[i] is SongViewType)
                {
                    songIndices.Add(i);
                }
            }

            if (songIndices.Count == 0)
                return;

            SelectedIndex = songIndices[Random.Range(0, songIndices.Count)];
        }

        public void ExpandAll()
        {
            var (headerIndex, offset) = GetClosestHeaderIndexAndOffset();
            _collapsedHeaders[SettingsManager.Settings.LibrarySort].Clear();
            RequestViewListUpdate();
            SelectedIndex = _sectionHeaderIndices[headerIndex] + offset;
        }

        public void CollapseAll()
        {
            var (headerIndex, offset) = GetClosestHeaderIndexAndOffset();
            foreach (var cat in _sortedSongs)
            {
                _collapsedHeaders[SettingsManager.Settings.LibrarySort].Add(cat);
            }

            RequestViewListUpdate();

            var closestHeader = ViewList[_sectionHeaderIndices[headerIndex]];
            if (closestHeader is SortHeaderViewType sortHeader && sortHeader.Collapsed)
            {
                offset = 0;
            }
            SelectedIndex = _sectionHeaderIndices[headerIndex] + offset;
        }

        private (int headerIndex, int offset) GetClosestHeaderIndexAndOffset()
        {
            var closestHeader = _sectionHeaderIndices
                .Where(x => x <= SelectedIndex)
                .OrderByDescending(x => x)
                .First();
            var headerIndex = _sectionHeaderIndices.IndexOf(closestHeader);
            var offset = SelectedIndex - _sectionHeaderIndices[headerIndex];
            return (headerIndex, offset);
        }

        public void RefreshAndReselect(bool selectTopOfList = false, bool preserveSelectedIndex = false,
            bool refreshNavigationScheme = true)
        {
            int preservedIndex = SelectedIndex;
            var snapshot = CaptureSelectionSnapshot();
            Refresh(refreshNavigationScheme);

            if (preserveSelectedIndex)
            {
                SelectedIndex = Mathf.Clamp(preservedIndex, 0, ViewList.Count - 1);
                return;
            }

            if (selectTopOfList)
            {
                if (SetIndexToFirstRecommendedSong()) return;

                if (SetIndexTo(i => i is SongViewType)) return;

                SelectedIndex = 0;
                return;
            }

            RestoreSelectionSnapshot(snapshot);
        }

        public void RestoreAfterFilters(bool refresh)
        {
            SetSidebarDifficultiesVisible(true);
            if (refresh)
            {
                // The existing library scheme is exposed again when Filters pops its scheme.
                // Refresh the list without pushing a duplicate scheme above it.
                RefreshAndReselect(refreshNavigationScheme: false);
            }

            // Opening Filters stops the preview, but the library itself remains active, so
            // OnEnable will not run to restart it when the overlay closes.
            OnSelectedIndexChanged();
        }

        public void RefreshAndSelectPlaylist(Playlist playlist)
        {
            Refresh();

            if (playlist == null) return;

            SetIndexTo(i => i is PlaylistViewType view && ReferenceEquals(view.Playlist, playlist));
        }
        private readonly struct SelectionSnapshot
        {
            public readonly int SelectedIndex;
            public readonly string SelectedStableId;
            public readonly string SelectedSongContentStableId;
            public readonly string HeaderStableId;
            public readonly string HeaderFirstSongContentStableId;
            public readonly string HeaderPreviousSongContentStableId;
            public readonly bool SelectionWasRecommended;
            public readonly bool PreserveIndexOnDynamicSort; // Sorted by Playcount or Stars
            public readonly ScoreContext ScoreContext;

            public SelectionSnapshot(
                int selectedIndex,
                string selectedStableId,
                string selectedSongContentStableId,
                string headerStableId,
                string headerFirstSongContentStableId,
                string headerPreviousSongContentStableId,
                bool selectionWasRecommended,
                bool preserveIndexOnDynamicSort,
                ScoreContext scoreContext)
            {
                SelectedIndex = selectedIndex;
                SelectedStableId = selectedStableId;
                SelectedSongContentStableId = selectedSongContentStableId;
                HeaderStableId = headerStableId;
                HeaderFirstSongContentStableId = headerFirstSongContentStableId;
                HeaderPreviousSongContentStableId = headerPreviousSongContentStableId;
                SelectionWasRecommended = selectionWasRecommended;
                PreserveIndexOnDynamicSort = preserveIndexOnDynamicSort;
                ScoreContext = scoreContext;
            }
        }

        private SelectionSnapshot CaptureSelectionSnapshot(bool preserveIndexOnDynamicSort = false)
        {
            // Selection
            int selectedIndex = SelectedIndex;
            string selectedSongContentStableId = (CurrentSelection as SongViewType)?.ContentStableId;
            bool selectedIsHeader = CurrentSelection is SortHeaderViewType or CategoryViewType;
            string selectedStableId = selectedIsHeader ? null : CurrentSelection?.StableId;
            bool selectionWasRecommended = _recommendedHeaderIndex >= 0 &&
                selectedIndex >= _recommendedHeaderIndex &&
                selectedIndex <= _recommendedHeaderIndex + (_recommendedSongs?.Length ?? 0);

            // Header context
            string headerStableId = null;
            string headerFirstSongContentStableId = null;
            string headerPreviousSongContentStableId = null;
            int headerIndex = -1;

            if (MenuState == MenuState.Library && !PlaylistMode)
            {
                var list = ViewList;
                for (int i = Math.Min(selectedIndex, list.Count - 1); i >= 0; i--)
                {
                    switch (list[i])
                    {
                        case SortHeaderViewType:
                        case CategoryViewType:
                            headerStableId = list[i].StableId;
                            headerIndex = i;
                            i = -1;
                            break;
                    }
                }

                if (headerIndex != -1)
                {
                    for (int i = headerIndex + 1; i < list.Count; i++)
                    {
                        if (list[i] is SortHeaderViewType || list[i] is CategoryViewType)
                            break;

                        if (list[i] is SongViewType songView)
                        {
                            headerFirstSongContentStableId = songView.ContentStableId;
                            break;
                        }
                    }

                    for (int i = headerIndex - 1; i >= 0; i--)
                    {
                        if (list[i] is SongViewType songView)
                        {
                            headerPreviousSongContentStableId = songView.ContentStableId;
                            break;
                        }
                    }
                }
            }

            return new SelectionSnapshot(
                selectedIndex,
                selectedStableId,
                selectedSongContentStableId,
                headerStableId,
                headerFirstSongContentStableId,
                headerPreviousSongContentStableId,
                selectionWasRecommended,
                preserveIndexOnDynamicSort,
                ScoreContext.Capture());
        }

        private void RestoreSelectionSnapshot(SelectionSnapshot snapshot, bool returningFromSong = false)
        {
            if (snapshot.SelectionWasRecommended && _recommendedHeaderIndex >= 0)
            {
                int lastRecommendedIndex = _recommendedHeaderIndex + (_recommendedSongs?.Length ?? 0);
                SelectedIndex = Mathf.Clamp(snapshot.SelectedIndex, _recommendedHeaderIndex, lastRecommendedIndex);
                return;
            }

            bool shouldKeepIndex = returningFromSong || snapshot.ScoreContext.Equals(ScoreContext.Capture());

            if (snapshot.PreserveIndexOnDynamicSort &&
                shouldKeepIndex &&
                IsDynamicScoreSort(SettingsManager.Settings.LibrarySort))
            {
                if (ViewList.Count == 0) return;

                // keep the same index when using dynamic sort and something moved
                SelectedIndex = Mathf.Clamp(snapshot.SelectedIndex, 0, ViewList.Count - 1);
                return;
            }

            bool selectionWasHeader = snapshot.SelectedStableId == null && snapshot.HeaderStableId != null;

            if (!selectionWasHeader && SetIndexToStableId(snapshot.SelectedStableId))
                // recommended song (or button) was selected and still exists
                return;

            if (SetIndexToSongContentStableId(snapshot.SelectedSongContentStableId, _primaryHeaderIndex))
                // song was selected and still exists
                return;

            if (selectionWasHeader && SetIndexToStableId(snapshot.HeaderStableId))
                // header was selected and still exists
                return;

            if (selectionWasHeader &&
                SetIndexToSongContentStableId(snapshot.HeaderFirstSongContentStableId, _primaryHeaderIndex))
                // header was selected but hidden because new sort, move selection to first song under old header
                return;

            if (SetIndexToFirstSongUnderHeader(snapshot.HeaderStableId))
                // song was selected but hidden because new filter, move selection to next song under same header
                return;

            if (SetIndexToSongContentStableId(snapshot.HeaderPreviousSongContentStableId, _primaryHeaderIndex))
                // song/header was selected but hidden because new filter that removed everything within header
                // and the header itself, move selection to previous song before header
                return;

            if (ViewList.Count > 0)
            {
                // fallback, many filters applied and sort changed, try to keep closest index
                SelectedIndex = Mathf.Clamp(snapshot.SelectedIndex, 0, ViewList.Count - 1);
                return;
            }

            SelectedIndex = snapshot.SelectedIndex;
        }

        private static bool IsDynamicScoreSort(SortAttribute sort)
        {
            return sort is SortAttribute.Playcount or SortAttribute.Stars or
                SortAttribute.Percentage or SortAttribute.Score;
        }

        private bool SetIndexToStableId(string stableId, int searchStartIndex = 0)
        {
            if (string.IsNullOrEmpty(stableId))
                return false;

            return SetIndexTo(view => view.StableId == stableId, searchStartIndex);
        }

        private bool SetIndexToSongContentStableId(string contentStableId, int searchStartIndex = 0)
        {
            if (string.IsNullOrEmpty(contentStableId))
                return false;

            return SetIndexTo(view => view is SongViewType song && song.ContentStableId == contentStableId,
                searchStartIndex);
        }

        private bool SetIndexToFirstSongUnderHeader(string headerStableId)
        {
            if (string.IsNullOrEmpty(headerStableId))
                return false;

            var list = ViewList;
            bool foundHeader = false;
            for (int i = 0; i < list.Count; i++)
            {
                if (!foundHeader)
                {
                    if (list[i].StableId == headerStableId)
                    {
                        foundHeader = true;
                    }
                }
                else
                {
                    if (list[i] is SortHeaderViewType || list[i] is CategoryViewType)
                        break;

                    if (list[i] is SongViewType)
                    {
                        SelectedIndex = i;
                        return true;
                    }
                }
            }

            return false;
        }

        public void RefreshSidebar()
        {
            _sidebar.RefreshFavoriteState();
        }

        public void SetSidebarDifficultiesVisible(bool visible)
        {
            _sidebar?.SetDifficultiesVisible(visible);
        }

        public async void RefreshSongs()
        {
            // Block all menu and pointer input before awaiting preview shutdown. Otherwise,
            // repeated input can start another scan before the loading screen is active.
            using var context = new LoadingContext();

            // Stop any library preview audio so the loading screen doesn't inherit it
            await _previewPlayer.StopPreview();

            SetSidebarDifficultiesVisible(false);
            _sidebar.gameObject.SetActive(false);
            try
            {
                await SongContainer.RunRefresh(false, context);
                RefreshAndReselect();
            }
            finally
            {
                // Ensure difficulty rings are restored even if the scan fails or is canceled
                _sidebar.gameObject.SetActive(true);
                SetSidebarDifficultiesVisible(true);
                _sidebar.UpdateSidebar(true);
            }
        }

        private void OnPlayersChanged(YargPlayer player)
        {
            _needsReload = true;
        }

        public static void ResetMainLibraryIndex()
        {
            _mainLibraryIndex = -1;
        }
    }
}
