using System;
using YARG.Career;
using YARG.Core.Input;
using YARG.Core.Song;
using YARG.Menu.Filters;
using YARG.Menu.Navigation;

namespace YARG.Menu.MusicLibrary
{
    // Retail mode in the library (see YARG.Career.RetailMode): quickplay lists only the songs career
    // play has unlocked, with a way to see all songs for now; and the library can be opened to pick one
    // song for someone else (a show's finale, a song to play in place of a bonus show's).
    public partial class MusicLibraryMenu
    {
        /// <summary>
        /// Set while the library is open to pick a song: confirming a song hands it here instead of
        /// starting it. Every song is listed. Cleared when a song is picked or the library is left.
        /// </summary>
        private static Action<SongEntry> _songPicker;
        private static string _songPickerTitle;
        // Only these songs can be picked (a themed show's theme). Null: any song.
        private static Func<SongEntry, bool> _songPickerFilter;

        public static bool PickMode => _songPicker is not null;

        /// <summary>
        /// Only unlocked songs are listed right now: retail mode, in quickplay, not picking a song,
        /// and "show all songs" is off.
        /// </summary>
        public static bool RetailFilterActive =>
            RetailMode.FilterActive && LibraryMode == MusicLibraryMode.QuickPlay && !PickMode;

        /// <summary>
        /// What decides whether a song is listed: the filters menu's choice, and in retail mode whether
        /// the song is unlocked. Null: every song.
        /// </summary>
        public static Func<SongEntry, bool> EffectiveFilter
        {
            get
            {
                var filters = FiltersMenu.ActiveFilterPredicate;
                if (PickMode && _songPickerFilter is { } allowed)
                {
                    return filters is null ? allowed : song => allowed(song) && filters(song);
                }

                if (!RetailFilterActive)
                {
                    return filters;
                }

                return filters is null
                    ? RetailMode.IsUnlocked
                    : song => RetailMode.IsUnlocked(song) && filters(song);
            }
        }

        /// <summary>
        /// Opens the library over the current menu to pick one song. <paramref name="onPicked"/> gets
        /// the song with the library still open; it is expected to close it (MenuManager.PopMenu).
        /// </summary>
        public static void OpenSongPicker(string title, Action<SongEntry> onPicked, Func<SongEntry, bool> allowed = null)
        {
            _songPicker = onPicked;
            _songPickerTitle = title;
            _songPickerFilter = allowed;
            LibraryMode = MusicLibraryMode.QuickPlay;

            var menu = MenuManager.Instance.PushMenu(MenuManager.Menu.MusicLibrary, false);
            menu.gameObject.SetActive(true);
        }

        /// <summary>
        /// A song was confirmed while picking: hand it over. False when not picking.
        /// </summary>
        public static bool TryPick(SongEntry song)
        {
            if (_songPicker is not { } picker || song is null)
            {
                return false;
            }

            if (_songPickerFilter is { } allowed && !allowed(song))
            {
                return true;
            }

            ClearSongPicker();
            picker(song);
            return true;
        }

        private static void ClearSongPicker()
        {
            _songPicker = null;
            _songPickerTitle = null;
            _songPickerFilter = null;
        }

        // What the list was last built for. Entering the library again with something else in force
        // (the filter toggled, a song unlocked, a pick started or ended) rebuilds it.
        private static string _retailListState;

        private static string RetailListState()
        {
            return $"{RetailFilterActive}/{PickMode}/{_songPickerFilter?.GetHashCode()}/" +
                $"{(RetailFilterActive ? RetailMode.UnlockedSongs.Count : 0)}";
        }

        private void EnsureRetailListCurrent()
        {
            var state = RetailListState();
            if (state != _retailListState && _reloadState == MusicLibraryReloadState.None)
            {
                _reloadState = MusicLibraryReloadState.Full;
            }

            _retailListState = state;
        }

        /// <summary>
        /// In retail mode quickplay gets a button to list every song, or only the unlocked ones again.
        /// </summary>
        private NavigationScheme.Entry? RetailToggleEntry()
        {
            if (!RetailMode.Enabled || LibraryMode != MusicLibraryMode.QuickPlay || PickMode ||
                MenuState != MenuState.Library)
            {
                return null;
            }

            return new NavigationScheme.Entry(MenuAction.Select,
                    RetailMode.ShowAllSongs ? "Menu.Retail.ShowUnlocked" : "Menu.Retail.ShowAll", ToggleRetailFilter)
                .WithWidthOf(RetailMode.ShowAllSongs ? "Menu.Retail.ShowAll" : "Menu.Retail.ShowUnlocked");
        }

        private void ToggleRetailFilter()
        {
            RetailMode.ShowAllSongs = !RetailMode.ShowAllSongs;
            _retailListState = RetailListState();

            // The list again, keeping what is typed in the search.
            SetRecommendedSongs();
            UpdateSearch(true);

            if (_searchField.IsTyping)
            {
                UpdateRetailTypingEntry();
                _searchField.RefreshTypingBar();
            }
            else
            {
                // Also gives the button its new label.
                SetNavigationScheme(true);
            }
        }

        // While typing a search the button bar is the search field's own; it gets the same toggle.
        private void UpdateRetailTypingEntry()
        {
            var show = RetailToggleEntry() is not null;

            // Select keeps working while typing a search, on a controller. On a keyboard Select is
            // Backspace, which is deleting a letter there, so a press while Backspace is down is left
            // to the text.
            _searchField.TypingEntry = show
                ? new NavigationScheme.Entry(MenuAction.Select,
                    RetailMode.ShowAllSongs ? "Menu.Retail.ShowUnlocked" : "Menu.Retail.ShowAll", () =>
                    {
                        if (UnityEngine.InputSystem.Keyboard.current is { backspaceKey: { isPressed: true } })
                        {
                            return;
                        }

                        ToggleRetailFilter();
                    }).WithWidthOf(RetailMode.ShowAllSongs ? "Menu.Retail.ShowAll" : "Menu.Retail.ShowUnlocked")
                : null;
        }
    }
}
