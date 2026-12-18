using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core.Song;
using YARG.Helpers;
using YARG.Helpers.Extensions;
using YARG.Localization;
using YARG.Menu.Data;
using YARG.Menu.Persistent;
using YARG.Playlists;
using YARG.Scores;
using YARG.Settings;
using YARG.Song;

namespace YARG.Menu.MusicLibrary
{
    public partial class MusicLibraryMenu
    {
#nullable enable
        private static SongEntry[]? _recommendedSongs;
#nullable disable

        private static string _currentSearch = string.Empty;

        [Space]
        [SerializeField]
        private TextMeshProUGUI _sortInfoHeaderPrimaryText;
        [SerializeField]
        private TextMeshProUGUI _sortInfoHeaderSongCountText;
        [SerializeField]
        private TextMeshProUGUI _sortInfoHeaderStarCountText;
        [SerializeField]
        private Image _sortInfoHeaderStarIcon;
        [SerializeField]
        private GameObject _sortInfoHeaderFullComboContainer;
        [SerializeField]
        private GameObject _sortInfoHeaderFullComboLaurels;
        [SerializeField]
        private Sprite _starGoldSprite;
        [SerializeField]
        private Sprite _starWhiteSprite;
        private int _totalSongCount = 0;
        private int _totalSongCountUnfiltered = 0;
        private int _totalStarCount = 0;
        private bool _allVisibleSongsGold = false;
        private ViewType.ScoreInfo? _allVisibleSongsFullComboScoreInfo;
        private int _numPlaylists = 0;

        public bool HasSortHeaders { get; private set; }

        public void GetSortHeaderCollapseState(out bool hasCollapsed, out bool hasExpanded)
        {
            hasCollapsed = false;
            hasExpanded = false;

            if (_sortedSongs is null) return;

            var collapsedHeaders = _collapsedHeaders[SettingsManager.Settings.LibrarySort];
            foreach (var section in _sortedSongs)
            {
                if (collapsedHeaders.Contains(section))
                {
                    hasCollapsed = true;
                }
                else
                {
                    hasExpanded = true;
                }

                if (hasCollapsed && hasExpanded) return;
            }
        }

        protected SongCategory[] _sortedSongs;
        protected static readonly Dictionary<SortAttribute, HashSet<SongCategory>> _collapsedHeaders = new();

        private List<int> _sectionHeaderIndices = new();
        private int _primaryHeaderIndex;
        private int _recommendedHeaderIndex = -1;

        private SongCategoryEqualityComparer _comparer = new();

        private void CalculateCategoryHeaderIndices(List<ViewType> list)
        {
            _sectionHeaderIndices.Clear();
            Shortcuts.Clear();

            for (int i = 0; i < list.Count; i++)
            {
                var entry = list[i];
                if (entry is CategoryViewType or ButtonViewType)
                {
                    _sectionHeaderIndices.Add(i);
                }
                else if (entry is SortHeaderViewType header)
                {
                    _sectionHeaderIndices.Add(i);

                    string curShortcut = header.ShortcutName;

                    // Assume that any header with a ShortcutName of null is not meant to be included
                    // Add this shortcut if it does not match the one at end of the list
                    if (curShortcut != null &&
                        (Shortcuts.Count == 0 || curShortcut != Shortcuts[^1].Item1))
                    {
                        Shortcuts.Add((curShortcut, i));
                    }
                }
            }
        }

        private static bool _showAllSongs;
        private static Action<SongEntry> _songPicked;
        public static bool IsPickingSong => _songPicked is not null;
        private static Func<SongEntry, bool> _songPickerFilter;
        private bool _retailFiltered;
        private Func<SongEntry, bool> _pickFiltered;

        private static bool RetailFilterActive => SettingsManager.Settings.RetailMode.Value &&
            LibraryMode == MusicLibraryMode.QuickPlay && !_showAllSongs && !IsPickingSong &&
            ScoreContainer.Careers is not null;

        public static void OpenSongPicker(Action<SongEntry> onPicked, Func<SongEntry, bool> filter)
        {
            _songPicked = onPicked;
            _songPickerFilter = filter;
            LibraryMode = MusicLibraryMode.QuickPlay;
            MenuManager.Instance.PushMenu(MenuManager.Menu.MusicLibrary);
        }

        public bool TryPickSong(SongEntry song)
        {
            var onPicked = _songPicked;
            if (onPicked is null)
            {
                return false;
            }

            ExitLibrary();
            onPicked(song);
            return true;
        }

        public static Func<SongEntry, bool> LibraryFilter()
        {
            if (!RetailFilterActive)
            {
                return _songPickerFilter;
            }

            var played = ScoreContainer.Careers.GetPlayedSongs();
            return song => played.Contains(song.Hash);
        }

        public static Func<SongEntry, bool> LibraryAndActiveFilterPredicate()
        {
            var filters = YARG.Menu.Filters.FiltersMenu.ActiveFilterPredicate;
            var allowed = LibraryFilter();
            return allowed is null
                ? filters
                : song => allowed(song) && filters?.Invoke(song) != false;
        }

        private void ToggleShowAllSongs()
        {
            _showAllSongs = !_showAllSongs;
            SetRecommendedSongs();
            UpdateSearch(true);
            SetNavigationScheme(true);
        }

        private void SetRecommendedSongs()
        {
            if (!SettingsManager.Settings.ShowRecommendedSongs.Value)
            {
                _recommendedSongs = null;
                return;
            }

            var recommendationSetting = SettingsManager.Settings.NumberOfRecommendations;
            int maximumRecommendationCount = Mathf.Max(0, SongContainer.Count - 1);
            int recommendationCount = recommendationSetting.Value >= maximumRecommendationCount
                ? maximumRecommendationCount
                : (int) recommendationSetting.Value;
            recommendationSetting.SetValueWithoutNotify(recommendationCount);

            var recommendations = RecommendedSongs.GetRecommendedSongs(LibraryAndActiveFilterPredicate(),
                recommendationCount);
            _recommendedSongs = recommendations.Length > 0 ? recommendations : null;
        }

        private void UpdateSearch(bool force)
        {
            if (!force && _searchField.IsCurrentSearchInField)
            {
                return;
            }

            string previousSearch = _currentSearch;
            SongEntry previousSelectedSong = (CurrentSelection as SongViewType)?.SongEntry;
            int previousSelectedIndex = SelectedIndex;
            if (!PlaylistMode)
            {
                _sortedSongs = _searchField.Search(SettingsManager.Settings.LibrarySort);
                // _sortedSongs = ApplyCollapsedSectionsForCurrentSort(_sortedSongs);
                _searchField.gameObject.SetActive(MenuState == MenuState.Library);
            }
            else
            {
                // Show playlist...

                var songs = new SongEntry[SelectedPlaylist.SongHashes.Count];
                int count = 0;
                foreach (var hash in SelectedPlaylist.SongHashes)
                {
                    // Get the first song with the specified hash
                    if (SongContainer.SongsByHash.TryGetValue(hash, out var song))
                    {
                        songs[count++] = song[0];
                    }
                }

                _sortedSongs = new SongCategory[]
                {
                    new(GetPlaylistDisplayName(SelectedPlaylist), songs[..count], null)
                };

                _searchField.gameObject.SetActive(false);
            }

            string currentSearch = _searchField.FullSearchQuery;
            bool searchChanged = !PlaylistMode &&
                !string.Equals(previousSearch, currentSearch, StringComparison.Ordinal);
            bool searchExpanded = !PlaylistMode && currentSearch.Length > previousSearch.Length;
            _currentSearch = currentSearch;
            _searchField.UpdateSearchText();

            var predicate = YARG.Menu.Filters.FiltersMenu.ActiveFilterPredicate;
            bool inLibrary = !PlaylistMode && MenuState == MenuState.Library;
            bool shouldApplyFilters = inLibrary && predicate != null;
            bool shouldShowFilteredCounts = inLibrary && (_searchField.IsSearching || predicate != null);

            if (shouldApplyFilters)
                _sortedSongs = ApplyFilterPredicate(_sortedSongs, predicate);

            _retailFiltered = RetailFilterActive;
            _pickFiltered = _songPickerFilter;
            if (LibraryFilter() is { } allowed)
            {
                _sortedSongs = ApplyFilterPredicate(_sortedSongs, allowed);
            }

            if (shouldShowFilteredCounts)
            {
                var baseList = SongContainer.GetSortedCategory(SettingsManager.Settings.LibrarySort);
                _totalSongCountUnfiltered = CountSongs(baseList);
            }
            else
            {
                _totalSongCountUnfiltered = 0;
            }

            RequestViewListUpdate();

            if (shouldApplyFilters)
            {
                EnsureValidSelectionAfterFilter();
            }

            if (_reloadState != MusicLibraryReloadState.Partial && !searchChanged &&
                MenuState != MenuState.PlaylistSelect &&
                !_forceGoToCurrentlyPlaying)
            {
                int newPositionStartIndex = _recommendedHeaderIndex != -1 ? _primaryHeaderIndex : 0;

                if (_currentSong == null ||
                    !SetIndexTo(i => i is SongViewType view &&
                        view.SongEntry.SortBasedLocation == _currentSong.SortBasedLocation,
                        newPositionStartIndex))
                {
                    // Note: it may look like this is expensive, but the whole loop should only last for 4-5 iterations
                    var list = ViewList;
                    int index = 0;
                    while (index < list.Count && list[index] is not CategoryViewType)
                    {
                        ++index;
                    }

                    while (index < list.Count && list[index] is not SongViewType)
                    {
                        ++index;
                    }

                    if (index == list.Count)
                    {
                        index = 0;
                    }
                    SelectedIndex = index;
                }
            }

            // Keep selection stable when the search text changes. Only text entered directly into
            // the search field should jump to the top; clickable shortcuts use a forced update and
            // always include the song they were invoked from.
            if (!PlaylistMode && searchChanged)
            {
                // jump to top when tightening search (adding characters)
                if (searchExpanded && !force)
                {
                    _currentSong = null;
                    int targetIndex = 0;
                    for (int i = _primaryHeaderIndex; i < ViewList.Count; i++)
                    {
                        if (ViewList[i] is SongViewType)
                        {
                            targetIndex = i;
                            break;
                        }
                    }

                    if (SelectedIndex != targetIndex)
                    {
                        SelectedIndex = targetIndex;
                    }
                    else
                    {
                        OnSelectedIndexChanged();
                    }
                }
                // Keep the current song selected when widening search or applying a clickable shortcut.
                else if (previousSelectedSong != null)
                {
                    if (!SetIndexTo(i => i is SongViewType view && view.SongEntry == previousSelectedSong, _primaryHeaderIndex))
                    {
                        SelectedIndex = Mathf.Clamp(previousSelectedIndex, 0, ViewList.Count - 1);
                    }
                }
            }

            UpdateSortInformationHeader();
        }

        private void EnsureValidSelectionAfterFilter()
        {
            if (ViewList.Count == 0)
            {
                _currentSong = null;
                return;
            }

            // Playlists and Recommended entries are not subject to song filters, so a selection
            // sitting on one of them is never invalidated by a filter change.
            if (CurrentSelection is ButtonViewType)
            {
                return;
            }

            if (SelectedIndex < 0 || SelectedIndex >= ViewList.Count ||
                CurrentSelection is not SongViewType)
            {
                if (SetIndexTo(i => i is SongViewType, _primaryHeaderIndex))
                {
                    return;
                }

                SelectedIndex = Mathf.Clamp(SelectedIndex, 0, ViewList.Count - 1);
            }
        }

        private static int CountSongs(SongCategory[] categories)
        {
            int count = 0;
            foreach (var c in categories)
            {
                foreach (var s in c.Songs)
                {
                    if (!s.IsDuplicate || SettingsManager.Settings.AllowDuplicateSongs.Value)
                        count++;
                }
            }
            return count;
        }

        public void NextSort()
        {
            if (MenuState != MenuState.Library)
            {
                return;
            }

            SortAttribute nextSort;
            if (SettingsManager.Settings.LibrarySort >= SortAttribute.Random)
            {
                nextSort = SortAttribute.Name;
            }
            else
            {
                nextSort = (SortAttribute) ((int) SettingsManager.Settings.LibrarySort + 1);
                if (nextSort == SortAttribute.Playable)
                    nextSort = SortAttribute.Random;
            }

            ChangeSort(nextSort);
        }

        private bool SetIndexToFirstRecommendedSong()
        {
            if (_recommendedSongs == null || _recommendedSongs.Length == 0)
                return false;

            var recommendedSet = new HashSet<SongEntry>(_recommendedSongs);
            return SetIndexTo(i => i is SongViewType view && recommendedSet.Contains(view.SongEntry));
        }

        public void ChangeSort(SortAttribute sort)
        {
            var snapshot = CaptureSelectionSnapshot();

            // Keep the previous sort attribute, too, so it can be used to
            // sort the list of unplayed songs and possibly for other things
            if (!IsDynamicScoreSort(sort))
            {
                SettingsManager.Settings.PreviousLibrarySort = sort;
            }
            SettingsManager.Settings.LibrarySort = sort;
            UpdateSearch(true);
            RestoreSelectionSnapshot(snapshot);
        }

        public void ApplySortFromPopup(SortAttribute sort, bool ascending = true)
        {
            var playlist = MenuState == MenuState.Show ? ShowPlaylist : SelectedPlaylist;
            if ((MenuState == MenuState.Playlist || MenuState == MenuState.Show) && playlist != null)
            {
                switch (sort)
                {
                    case SortAttribute.Name:
                        playlist.SortByName(ascending);
                        break;
                    case SortAttribute.Artist:
                        playlist.SortByArtist(ascending);
                        break;
                    default:
                        ToastManager.ToastWarning("Sort not supported in playlists");
                        return;
                }

                RefreshAndReselect();
                return;
            }

            ChangeSort(sort);
        }

        private void UpdateSortInformationHeader()
        {
            bool showFullCombo = MenuState != MenuState.PlaylistSelect &&
                _allVisibleSongsFullComboScoreInfo is { IsFc: true };
            _sortInfoHeaderFullComboContainer.SetActive(showFullCombo);
            _sortInfoHeaderFullComboLaurels.SetActive(showFullCombo);
            if (showFullCombo)
            {
                var fullComboView = _sortInfoHeaderFullComboContainer
                    .GetComponentInChildren<InstrumentDifficultyView>(true);
                fullComboView.gameObject.SetActive(true);
                fullComboView.SetInfo(_allVisibleSongsFullComboScoreInfo.Value);
                fullComboView.SetHeaderMode(true);
            }

            if (MenuState == MenuState.Library)
            {
                if (_searchField.IsSearching)
                {
                    _sortInfoHeaderPrimaryText.text = TextColorer.StyleString(
                        Localize.Key("Menu.MusicLibrary.SearchResults"),
                        MenuData.Colors.HeaderSecondary,
                        700);
                }
                else
                {
                    var sortingBy = TextColorer.StyleString("SORTED BY ",
                        MenuData.Colors.HeaderTertiary,
                        600);

                    var sortKey = TextColorer.StyleString(SettingsManager.Settings.LibrarySort.ToLocalizedName(),
                        MenuData.Colors.HeaderSecondary,
                        700);

                    _sortInfoHeaderPrimaryText.text = ZString.Concat(sortingBy, sortKey);
                }

                string countText;
                if (_totalSongCountUnfiltered > 0 && _totalSongCount != _totalSongCountUnfiltered)
                {
                    var filtered = TextColorer.StyleString(ZString.Format("{0:N0}", _totalSongCount),
                        MenuData.Colors.HeaderSecondary, 500);
                    var total = TextColorer.StyleString(ZString.Format("{0:N0}", _totalSongCountUnfiltered),
                        MenuData.Colors.HeaderTertiary, 600);

                    countText = ZString.Concat(filtered, " / ", total);
                }
                else
                {
                    countText = TextColorer.StyleString(ZString.Format("{0:N0}", _totalSongCount),
                        MenuData.Colors.HeaderSecondary, 500);
                }

                var songs = TextColorer.StyleString(
                    _totalSongCount == 1 ? "SONG" : "SONGS",
                    MenuData.Colors.HeaderTertiary, 600);

                _sortInfoHeaderSongCountText.text = ZString.Concat(countText, " ", songs);

                var obtainedStars = TextColorer.StyleString(
                    ZString.Format("{0}", _totalStarCount),
                    MenuData.Colors.HeaderSecondary,
                    700);

                var totalStars = TextColorer.StyleString(
                    ZString.Format(" / {0}", _totalSongCount * 5),
                    MenuData.Colors.HeaderTertiary,
                    600);

                _sortInfoHeaderStarCountText.text = ZString.Concat(obtainedStars, totalStars);
                _sortInfoHeaderStarIcon.sprite = _allVisibleSongsGold && _totalSongCount > 0
                    ? _starGoldSprite
                    : _starWhiteSprite;
                _sortInfoHeaderStarIcon.color = _sortInfoHeaderStarIcon.color.WithAlpha(1);
            }
            else if (MenuState == MenuState.PlaylistSelect)
            {
                _numPlaylists = GetPlaylistCountForHeader();

                _sortInfoHeaderPrimaryText.text = ZString.Concat(
                    TextColorer.StyleString("SHOWING ", MenuData.Colors.HeaderTertiary, 600),
                    TextColorer.StyleString("ALL PLAYLISTS", MenuData.Colors.HeaderSecondary, 700));

                var count = TextColorer.StyleString(
                    ZString.Format("{0:N0}", _numPlaylists),
                    MenuData.Colors.HeaderSecondary,
                    500);

                var playlists = TextColorer.StyleString(
                    _numPlaylists == 1 ? "PLAYLIST" : "PLAYLISTS",
                    MenuData.Colors.HeaderTertiary,
                    600);

                _sortInfoHeaderSongCountText.text = ZString.Concat(count, " ", playlists);
                _sortInfoHeaderStarCountText.text = "";
                _sortInfoHeaderStarIcon.color = _sortInfoHeaderStarIcon.color.WithAlpha(0);
            }
            else if (MenuState == MenuState.Playlist || MenuState == MenuState.Show)
            {
                string playlistName = MenuState == MenuState.Show
                    ? Localize.Key("Menu.MusicLibrary.PlayShow")
                    : GetPlaylistDisplayName(SelectedPlaylist);
                _sortInfoHeaderPrimaryText.text = ZString.Concat(
                    TextColorer.StyleString("PLAYLIST ", MenuData.Colors.HeaderTertiary, 600),
                    TextColorer.StyleString(playlistName, MenuData.Colors.HeaderSecondary, 700));

                var countText = TextColorer.StyleString(ZString.Format("{0:N0}", _totalSongCount),
                    MenuData.Colors.HeaderSecondary, 500);
                var songs = TextColorer.StyleString(
                    _totalSongCount == 1 ? "SONG" : "SONGS",
                    MenuData.Colors.HeaderTertiary, 600);
                _sortInfoHeaderSongCountText.text = ZString.Concat(countText, " ", songs);

                var obtainedStars = TextColorer.StyleString(
                    ZString.Format("{0}", _totalStarCount),
                    MenuData.Colors.HeaderSecondary,
                    700);
                var totalStars = TextColorer.StyleString(
                    ZString.Format(" / {0}", _totalSongCount * 5),
                    MenuData.Colors.HeaderTertiary,
                    600);
                _sortInfoHeaderStarCountText.text = ZString.Concat(obtainedStars, totalStars);
                _sortInfoHeaderStarIcon.sprite = _allVisibleSongsGold && _totalSongCount > 0
                    ? _starGoldSprite
                    : _starWhiteSprite;
                _sortInfoHeaderStarIcon.color = _sortInfoHeaderStarIcon.color.WithAlpha(1);
            }
        }

        private int GetPlaylistCountForHeader()
        {
            int count = 1; // Favorites
            if (ShowPlaylist.Count > 0)
                count++;

            count += PlaylistContainer.Playlists.Count;
            return count;
        }

        private static string GetPlaylistDisplayName(Playlist playlist)
        {
            if (playlist == null)
                return string.Empty;

            if (playlist.Ephemeral)
                return Localize.Key("Menu.MusicLibrary.CurrentSetlist");

            return playlist.Name;
        }

        public void SetSearchInput(SortAttribute songAttribute, string input)
        {
            _searchField.SetSearchInput(songAttribute, input);
            UpdateSearch(true);
        }

        public void OpenFilters()
        {
            // Stop any library preview audio so the Filters menu doesn't inherit it
            StopPreview();

            var menu = Filters.FiltersMenu.Instance;
            if (menu == null)
                return;

            menu.gameObject.SetActive(true);
            _sidebar.SetDifficultiesVisible(false);
        }

        private static bool IsFiltersMenuOpen()
        {
            var menu = Filters.FiltersMenu.Instance;
            return menu != null && menu.gameObject.activeInHierarchy;
        }

        private static SongCategory[] ApplyFilterPredicate(SongCategory[] categories, Func<SongEntry, bool> predicate)
        {
            var result = new SongCategory[categories.Length];
            int count = 0;

            for (int i = 0; i < categories.Length; i++)
            {
                var category = categories[i];
                var songs = category.Songs.Where(predicate).ToArray();
                if (songs.Length > 0)
                {
                    result[count++] = new SongCategory(
                        category.Category,
                        songs,
                        category.CategoryGroup,
                        category.Collapsed);
                }
            }

            return result[..count];
        }

        private class SongCategoryEqualityComparer : EqualityComparer<SongCategory>
        {
            public override bool Equals(SongCategory x, SongCategory y)
            {
                return x.Category == y.Category &&
                    x.CategoryGroup == y.CategoryGroup;
            }

            public override int GetHashCode(SongCategory obj)
            {
                return HashCode.Combine(obj.Category, obj.CategoryGroup);
            }
        }
    }
}
