using System;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.Events;
using YARG.Core;
using YARG.Core.Extensions;
using YARG.Core.Song;
using YARG.Helpers;
using YARG.Helpers.Extensions;
using YARG.Localization;
using YARG.Menu.Common;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Player;
using YARG.Playlists;
using YARG.Settings;
using YARG.Song;

namespace YARG.Menu.MusicLibrary
{
    public class MusicLibraryPopupMenu : PopupMenu
    {
        // Keep this synchronized with Menu.MusicLibrary.Popup.Item in en-US.json.
        private static readonly string[] POPUP_ITEM_ORDER =
        {
            "RandomSong", "BackToTop", "ScanSongs", "SortBy", "GoToSection", "StartTheSet", "Filters", "PlayShow",
            "AddToFavorites", "AddToSetlist", "AddToPlaylist", "AddPlaylistToSetlist",
            "SaveSetlistToPlaylist", "RemoveFromFavorites", "RemoveFromSetlist", "RemoveFromPlaylist",
            "CreateNewPlaylist", "RenamePlaylist", "DeleteSetlist", "DeletePlaylist", "CollapseAll", "ExpandAll",
            "ViewSongFolder", "CopySongChecksum"
        };

        private enum State
        {
            Main,
            SortSelect,
            GoToSection,
            AddToPlaylist,
        }

        [SerializeField]
        private MusicLibraryMenu _musicLibrary;

        private State _menuState;
        private Playlist _playlistToAdd;
        private bool _openedDirectly;
        private int _preferredSelectionIndex;
        private List<(string Key, string Body, UnityAction Action)> _pendingMainMenuItems;

        protected override string ItemKeyRoot => "Menu.MusicLibrary.Popup.Item";
        protected override string HeaderKeyRoot => "Menu.MusicLibrary.Popup.Header";

        protected override void OnItemCreated(PopupMenuItem item) =>
            _musicLibrary.ApplyModeArtwork(item.gameObject);

        public void OpenAddToPlaylist(Playlist playlist)
        {
            _playlistToAdd = playlist;
            gameObject.SetActive(true);
            _openedDirectly = true;
            _menuState = State.AddToPlaylist;
            UpdateForState();
        }

        public void OpenSortSelect()
        {
            OpenDirectly(State.SortSelect);
        }

        public void OpenGoToSection()
        {
            OpenDirectly(State.GoToSection);
        }

        private void OpenDirectly(State state)
        {
            gameObject.SetActive(true);
            _openedDirectly = true;
            _menuState = state;
            UpdateForState();
        }

        protected override void OnOpened()
        {
            _menuState = State.Main;
            UpdateForState();
        }

        protected override void OnClosed()
        {
            _musicLibrary.RefreshNavigationSchemeAfterPopup();
            _playlistToAdd = null;
            _openedDirectly = false;
        }

        protected override void Back()
        {
            if (_menuState == State.Main || _openedDirectly)
            {
                Close();
            }
            else
            {
                _menuState = State.Main;
                UpdateForState();
            }
        }

        private void UpdateForState()
        {
            // Reset content
            BeforeItems();
            _preferredSelectionIndex = -1;

            // Create the menu
            switch (_menuState)
            {
                case State.Main:
                    CreateMainMenu();
                    break;
                case State.SortSelect:
                    CreateSortSelect();
                    break;
                case State.GoToSection:
                    CreateGoToSection();
                    break;
                case State.AddToPlaylist:
                    CreateAddToPlayList();
                    break;
            }

            ResetScroll();
            if (_menuState == State.GoToSection)
            {
                NavGroup.SelectAt(_musicLibrary.CurrentShortcutIndex, SelectionOrigin.Navigation);
                CenterSelectedItem();
            }
            else if (_menuState == State.SortSelect && _preferredSelectionIndex >= 0)
            {
                NavGroup.SelectAt(_preferredSelectionIndex, SelectionOrigin.Navigation);
                CenterSelectedItem();
            }
            else
            {
                NavGroup.SelectFirst();
            }
        }

        private void CreateMainMenu()
        {
            SetHeader(null);
            _pendingMainMenuItems = new();

            if (MusicLibraryMenu.LibraryMode == MusicLibraryMode.History)
            {
                CreateHistoryMenu();
                FlushMainMenuItems();
                return;
            }

            if (_musicLibrary.MenuState != MenuState.PlaylistSelect)
            {
                CreateItem("RandomSong", () =>
                {
                    _musicLibrary.SelectRandomSong();
                    Close();
                });
            }

            CreateItem("BackToTop", () =>
            {
                _musicLibrary.SelectedIndex = 0;
                Close();
            });

            CreateItem("ScanSongs", () =>
            {
                _musicLibrary.RefreshSongs();
                Close();
            });

            if (_musicLibrary.MenuState != MenuState.Playlist &&
                _musicLibrary.MenuState != MenuState.Show &&
                _musicLibrary.MenuState != MenuState.PlaylistSelect &&
                _musicLibrary.HasSortHeaders)
            {
                CreateItem("GoToSection", () =>
                {
                    _menuState = State.GoToSection;
                    UpdateForState();
                });
            }

            if ((_musicLibrary.MenuState == MenuState.Library && !_musicLibrary.PlaylistMode) ||
                _musicLibrary.MenuState is MenuState.Playlist or MenuState.Show)
            {
                CreateHoldActionItems();
            }

            if (_musicLibrary.MenuState == MenuState.Library && !_musicLibrary.PlaylistMode)
            {
                _musicLibrary.GetSortHeaderCollapseState(out bool hasCollapsed, out bool hasExpanded);

                if (hasCollapsed)
                {
                    CreateItem("ExpandAll", () =>
                    {
                        _musicLibrary.ExpandAll();
                        Close();
                    });
                }

                if (hasExpanded)
                {
                    CreateItem("CollapseAll", () =>
                    {
                        _musicLibrary.CollapseAll();
                        Close();
                    });
                }
            }

            var viewType = _musicLibrary.CurrentSelection;
            bool createdPlaylistSelectHoldActions = false;

            // Add/remove to favorites
            var favoriteInfo = viewType?.GetFavoriteInfo() ?? default;
            if (favoriteInfo.ShowFavoriteButton)
            {
                if (!favoriteInfo.IsFavorited)
                {
                    CreateItem("AddToFavorites", () =>
                    {
                        viewType.FavoriteClick();
                        _musicLibrary.RefreshViewsObjects();

                        Close();
                    });
                }
                else
                {
                    CreateItem("RemoveFromFavorites", () =>
                    {
                        viewType.FavoriteClick();
                        _musicLibrary.RefreshViewsObjects();

                        Close();
                    });
                }

                if (viewType is SongViewType)
                {
                    void ExecuteGreenHoldAction()
                    {
                        _musicLibrary.ExecuteGreenHoldAction();
                        Close();
                    }

                    if (_musicLibrary.ShowPlaylist.Count == 0)
                        CreateItem("AddToSetlist", ExecuteGreenHoldAction);
                    else
                        CreateItem("StartTheSet", ExecuteGreenHoldAction);

                    bool isInPlaylist = _musicLibrary.MenuState == MenuState.Playlist &&
                        _musicLibrary.SelectedPlaylist != null &&
                        _musicLibrary.SelectedPlaylist != PlaylistContainer.FavoritesPlaylist;
                    bool isInShow = _musicLibrary.MenuState == MenuState.Show;
                    var removalPlaylist = isInShow
                        ? _musicLibrary.ShowPlaylist
                        : _musicLibrary.SelectedPlaylist;
                    bool isSetlist = (isInPlaylist || isInShow) && removalPlaylist.Ephemeral;

                    void AddRemoveFromPlaylistItem()
                    {
                        var removeKey = removalPlaylist.Ephemeral
                            ? "RemoveFromSetlist"
                            : "RemoveFromPlaylist";
                        CreateItem(removeKey, () =>
                        {
                            var songView = viewType as SongViewType;
                            removalPlaylist.RemoveSong(songView.SongEntry);
                            _musicLibrary.RefreshAndReselect();
                            Close();
                            ToastManager.ToastSuccess("Removed from playlist");
                        });
                    }

                    if (isSetlist)
                        AddRemoveFromPlaylistItem();

                    // Show "Add to Playlist" even when editing a playlist.
                    CreateItem("AddToPlaylist", () =>
                    {
                        _menuState = State.AddToPlaylist;
                        UpdateForState();
                    });

                    // Show "Remove from Playlist" if we're editing a playlist
                    if (isInPlaylist && !isSetlist)
                        AddRemoveFromPlaylistItem();
                }
            }

            if (viewType is PlaylistViewType addablePlaylistView &&
                !addablePlaylistView.Playlist.Ephemeral)
            {
                CreateItem("AddPlaylistToSetlist", () =>
                {
                    _musicLibrary.AddPlaylistToSetlist(addablePlaylistView.Playlist);
                    Close();
                });

                if (_musicLibrary.MenuState == MenuState.PlaylistSelect)
                {
                    CreateHoldActionItems();
                    createdPlaylistSelectHoldActions = true;
                }
            }

            if (viewType is PlaylistViewType playlistView &&
                playlistView.Playlist != PlaylistContainer.FavoritesPlaylist)
            {
                if (!playlistView.Playlist.Ephemeral)
                {
                    CreateItem("RenamePlaylist", () =>
                    {
                        DialogManager.Instance.ShowRenameDialog(playlistView.Playlist.Name, input =>
                        {
                            if (!MusicLibraryMenu.TryGetPlaylistName(input, playlistView.Playlist, out string newName))
                            {
                                return;
                            }

                            PlaylistContainer.RenamePlaylist(playlistView.Playlist, newName);
                            ToastManager.ToastSuccess($"Renamed to '{newName}'");
                            _musicLibrary.RefreshAndSelectPlaylist(playlistView.Playlist);
                        });

                        CloseAfterDialog().Forget();
                    });
                }

                var deleteKey = playlistView.Playlist.Ephemeral
                    ? "DeleteSetlist"
                    : "DeletePlaylist";
                CreateItem(deleteKey, () =>
                {
                    // Special handling for the ad hoc setlist
                    if (playlistView.Playlist.Ephemeral)
                    {
                        playlistView.Playlist.Clear();
                    }
                    else
                    {
                        PlaylistContainer.DeletePlaylist(playlistView.Playlist);
                    }

                    ToastManager.ToastSuccess($"Deleted '{playlistView.Playlist.Name}'");

                    _musicLibrary.RefreshAndReselect();
                    Close();
                });
            }

            if (_musicLibrary.MenuState == MenuState.PlaylistSelect &&
                !createdPlaylistSelectHoldActions)
            {
                CreateHoldActionItems();
            }

            // Only show these options if we are selecting a song
            if (viewType is SongViewType songViewType &&
                SettingsManager.Settings.ShowAdvancedMusicLibraryOptions.Value)
            {
                var song = songViewType.SongEntry;

                CreateItem("ViewSongFolder", () =>
                {
                    switch (song.SubType)
                    {
                        case EntryType.Ini:
                        case EntryType.ExCON:
                            FileExplorerHelper.OpenFolder(song.ActualLocation);
                            break;
                        case EntryType.Sng:
                        case EntryType.CON:
                            FileExplorerHelper.OpenToFile(song.ActualLocation);
                            break;
                    }
                    Close();
                });

                CreateItem("CopySongChecksum", () =>
                {
                    GUIUtility.systemCopyBuffer = song.Hash.ToString();

                    Close();
                });
            }

            FlushMainMenuItems();
        }

        private void CreateHistoryMenu()
        {
            CreateItem(
                localizeKey: "RandomSong",
                action: () =>
                {
                    _musicLibrary.SelectRandomSong();
                    Close();
                });
            CreateItem(
                localizeKey: "BackToTop",
                action: () =>
                {
                    _musicLibrary.SelectedIndex = 0;
                    Close();
                });
            CreateItem(
                localizeKey: "ScanSongs",
                action: () =>
                {
                    _musicLibrary.RefreshSongs();
                    Close();
                });
            CreateItem(
                localizeKey: "GoToSection",
                action: () =>
                {
                    _menuState = State.GoToSection;
                    UpdateForState();
                });
            CreateItem(
                localizeKey: "Filters",
                action: () =>
                {
                    Close();
                    _musicLibrary.OpenFilters();
                });
            _musicLibrary.GetSortHeaderCollapseState(out bool hasCollapsed, out bool hasExpanded);
            if (hasExpanded)
            {
                CreateItem(
                    localizeKey: "CollapseAll",
                    action: CollapseHistorySections);
            }

            if (hasCollapsed)
            {
                CreateItem(
                    localizeKey: "ExpandAll",
                    action: ExpandHistorySections);
            }
        }

        private void CollapseHistorySections()
        {
            if (_musicLibrary.HasSortHeaders)
            {
                _musicLibrary.CollapseAll();
            }

            Close();
        }

        private void ExpandHistorySections()
        {
            if (_musicLibrary.HasSortHeaders)
            {
                _musicLibrary.ExpandAll();
            }

            Close();
        }

        private void CreateHoldActionItems()
        {
            CreateItem("Filters", () =>
            {
                Close();
                _musicLibrary.OpenFilters();
            });

            if (SettingsManager.Settings.EnablePlayAShow.Value)
            {
                CreateItem("PlayShow", () =>
                {
                    Close();
                    if (_musicLibrary.MenuState == MenuState.Show)
                        _musicLibrary.OpenShowPicker();
                    else
                        _musicLibrary.EnterShowMode();
                });
            }
        }

        private void CreateSortSelect()
        {
            SetLocalizedHeader("SortBy");

            if (_musicLibrary.MenuState == MenuState.Playlist ||
                _musicLibrary.MenuState == MenuState.Show)
            {
                CreateItemUnlocalized($"{SortAttribute.Name.ToLocalizedName()} (A-Z)", () =>
                {
                    _musicLibrary.ApplySortFromPopup(SortAttribute.Name, ascending: true);
                    Close();
                });

                CreateItemUnlocalized($"{SortAttribute.Name.ToLocalizedName()} (Z-A)", () =>
                {
                    _musicLibrary.ApplySortFromPopup(SortAttribute.Name, ascending: false);
                    Close();
                });

                CreateItemUnlocalized($"{SortAttribute.Artist.ToLocalizedName()} (A-Z)", () =>
                {
                    _musicLibrary.ApplySortFromPopup(SortAttribute.Artist, ascending: true);
                    Close();
                });

                CreateItemUnlocalized($"{SortAttribute.Artist.ToLocalizedName()} (Z-A)", () =>
                {
                    _musicLibrary.ApplySortFromPopup(SortAttribute.Artist, ascending: false);
                    Close();
                });

                return;
            }

            if (LibrarySortSelection.IsAvailable(mode: MusicLibraryMenu.LibraryMode, sort: SortAttribute.LastPlayed))
            {
                RecordCurrentSortIndex(SortAttribute.LastPlayed);
                CreateItemUnlocalized(
                    body: SortAttribute.LastPlayed.ToLocalizedName(),
                    action: () =>
                    {
                        _musicLibrary.ApplySortFromPopup(SortAttribute.LastPlayed);
                        Close();
                    });
            }

            foreach (var sort in EnumExtensions<SortAttribute>.Values)
            {
                // Skip theses because they don't make sense
                if (sort == SortAttribute.Unspecified)
                    continue;

                if (sort == SortAttribute.Playable)
                    continue;

                // Skip Play count if there are no real players
                if (sort == SortAttribute.Playcount && PlayerContainer.OnlyHasBotsActive())
                    continue;

                if (sort >= SortAttribute.Instrument)
                    break;

                RecordCurrentSortIndex(sort);
                CreateItemUnlocalized(sort.ToLocalizedName(), () =>
                {
                    _musicLibrary.ApplySortFromPopup(sort);
                    Close();
                });
            }

            foreach (var instrument in EnumExtensions<Instrument>.Values)
            {
                if (SongContainer.HasInstrument(instrument))
                {
                    var attribute = instrument.ToSortAttribute();
                    RecordCurrentSortIndex(attribute);
                    CreateItemUnlocalized(attribute.ToLocalizedName(), () =>
                    {
                        _musicLibrary.ChangeSort(attribute);
                        Close();
                    });
                }

                if (instrument == Instrument.EliteDrums && MidiDrumkitHelper.Instruments.Any(SongContainer.HasInstrument))
                {
                    RecordCurrentSortIndex(SortAttribute.AggregateDrums);
                    CreateItemUnlocalized(SortAttribute.AggregateDrums.ToLocalizedName(), () =>
                    {
                        _musicLibrary.ChangeSort(SortAttribute.AggregateDrums);
                        Close();
                    });
                }
            }
        }

        private void RecordCurrentSortIndex(SortAttribute sort)
        {
            if (sort == _musicLibrary.CurrentSort)
                _preferredSelectionIndex = NavGroup.Count;
        }

        private void CreateGoToSection()
        {
            SetLocalizedHeader("GoToSection");

            foreach (var (name, index) in _musicLibrary.Shortcuts)
            {
                CreateItemUnlocalized(name, () =>
                {
                    _musicLibrary.SelectedIndex = index;
                    Close();
                });
            }
        }

        private void CreateAddToPlayList()
        {
            SetLocalizedHeader("AddToPlaylist");

            // Get the list of playlists from PlaylistContainer and create items for each
            foreach (var playlist in PlaylistContainer.Playlists)
            {
                var sourcePlaylist = _playlistToAdd ??
                    (_musicLibrary.CurrentSelection as PlaylistViewType)?.Playlist;
                if (ReferenceEquals(playlist, sourcePlaylist))
                {
                    continue;
                }

                CreateItemUnlocalized(playlist.Name, () =>
                {
                    if (_musicLibrary.CurrentSelection is SongViewType songView)
                    {
                        var song = songView.SongEntry;
                        var artist = song.Artist;
                        var title = song.Name;
                        // Add the song to the playlist
                        _musicLibrary.CurrentSelection.AddToPlaylist(playlist);
                        Close();
                        ToastManager.ToastSuccess($"Added {artist} - {title} to {playlist.Name}");
                    }
                    else if (sourcePlaylist != null)
                    {
                        var songs = sourcePlaylist.ToList();
                        foreach (var song in songs)
                        {
                            playlist.AddSong(song);
                        }

                        Close();
                        ToastManager.ToastSuccess($"Added {songs.Count} songs to {playlist.Name}");
                        _musicLibrary.RefreshAndReselect();
                    }
                });
            }

            // Add option to create new playlist
            CreateItem("CreateNewPlaylist", () =>
            {
                // TODO: Localize all these strings

                // Show text entry dialog
                DialogManager.Instance.ShowRenameDialog("New Playlist Name", value =>
                {
                    if (!MusicLibraryMenu.TryGetPlaylistName(value, renamedPlaylist: null, out string playlistName))
                    {
                        CloseAfterDialog().Forget();
                        return;
                    }

                    // Create the playlist
                    var playlist = PlaylistContainer.CreatePlaylist(playlistName);
                    // Add selected song to new playlist
                    if (_musicLibrary.CurrentSelection is SongViewType songView)
                    {
                        songView.AddToPlaylist(playlist);
                    }
                    else
                    {
                        var sourcePlaylist = _playlistToAdd ??
                            (_musicLibrary.CurrentSelection as PlaylistViewType)?.Playlist;
                        if (sourcePlaylist == null)
                        {
                            ToastManager.ToastError("You can't add that to a playlist");
                            PlaylistContainer.DeletePlaylist(playlist);
                            CloseAfterDialog().Forget();
                            return;
                        }

                        foreach (var song in sourcePlaylist.ToList())
                        {
                            playlist.AddSong(song);
                        }
                    }

                    // Close the popup after the rename dialog is fully closed
                    CloseAfterDialog().Forget();
                    _musicLibrary.RefreshAndReselect();
                    ToastManager.ToastSuccess("Playlist Created");
                });
            });
        }

        private async UniTaskVoid CloseAfterDialog()
        {
            await DialogManager.Instance.WaitUntilCurrentClosed();
            if (this == null) return;
            Close();
            _musicLibrary.SetNavigationScheme();
        }

        protected override void AddItem(string key, string body, UnityAction action, bool inUse = false)
        {
            if (_pendingMainMenuItems != null)
            {
                _pendingMainMenuItems.Add((key, body, action));
                return;
            }

            InstantiateItem(body, action, inUse);
        }

        private void FlushMainMenuItems()
        {
            var items = _pendingMainMenuItems;
            _pendingMainMenuItems = null;

            foreach (var item in items.OrderBy(item => GetPopupItemOrder(item.Key)))
                InstantiateItem(item.Body, item.Action);
        }

        private static int GetPopupItemOrder(string key)
        {
            int index = Array.IndexOf(POPUP_ITEM_ORDER, key);
            return index >= 0 ? index : int.MaxValue;
        }
    }
}
