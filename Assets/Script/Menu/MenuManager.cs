using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using YARG.Menu.Filters;
using YARG.Menu.Overshell;
using YARG.Menu.Persistent;
using YARG.Menu.Settings;
using YARG.Playlists;

namespace YARG.Menu
{
    public class MenuManager : MonoSingleton<MenuManager>
    {
        public enum Menu
        {
            None,
            MainMenu,
            MusicLibrary,
            DifficultySelect,
            Credits,
            ProfileList,
            ProfileInfo,
            History,
            Content,
            CareerList,
            Career,
            GameModes,
            VenueSelect,
            InstrumentSelect,
        }

        /// <summary>
        /// The values that <see cref="_lastOpenMenu"/> is allowed to be set to
        /// (not including <see cref="Menu.None"/>.
        /// </summary>
        private static readonly HashSet<Menu> _allowedLastOpenMenus = new()
        {
            Menu.MusicLibrary,
            Menu.History,
            Menu.Content,
            Menu.Career,
            Menu.VenueSelect,
            Menu.InstrumentSelect,
        };

        /// <summary>
        /// The menu that was last open when the menu scene gets disabled.
        /// </summary>
        private static Menu _lastOpenMenu = Menu.None;

        [SerializeField]
        private OvershellStrip _overshell;

        private Dictionary<Menu, MenuObject> _menus;
        private bool _isSettingsOpen;
        private bool _isFiltersOpen;

        private readonly Stack<Menu> _openMenus = new();
        private Coroutine _reactivateCoroutine;

        public OvershellStrip Overshell => _overshell;

        protected override void SingletonAwake()
        {
            // Convert to dictionary with "Menu" as key
            var children = GetComponentsInChildren<MenuObject>(true);
            _menus = children.ToDictionary(i => i.Menu, i => i);
        }

        private void Start()
        {
            // Always push the main menu
            PushMenu(Menu.MainMenu);

            if (Setlist.IsPlaying)
            {
                OpenNextSetlistSong();
            }
            else if (_lastOpenMenu != Menu.None)
            {
                PushMenu(_lastOpenMenu);
            }
        }

        private void OpenNextSetlistSong()
        {
            PushMenu(Menu.MusicLibrary, setActiveImmediate: false);
            PushMenu(Menu.DifficultySelect);
        }

        private void OnEnable()
        {
            SettingsMenu.OpenStateChanged += OnSettingsOpenStateChanged;
            FiltersMenu.OpenStateChanged += OnFiltersOpenStateChanged;
            if (_openMenus.Count > 0)
            {
                RefreshOvershell();
            }
        }

        private void OnDisable()
        {
            Setlist.SetLibraryOpen(false);

            SettingsMenu.OpenStateChanged -= OnSettingsOpenStateChanged;
            FiltersMenu.OpenStateChanged -= OnFiltersOpenStateChanged;
            if (_overshell != null)
            {
                SetOvershellHost(null);
            }
            _lastOpenMenu = Menu.None;

            // Set the last open menu to the first instance of the allowed menu
            // Loops from top to bottom
            foreach (var menu in _openMenus)
            {
                if (_allowedLastOpenMenus.Contains(menu))
                {
                    _lastOpenMenu = menu;
                    break;
                }
            }
        }

        public MenuObject PushMenu(Menu menu, bool setActiveImmediate = true)
        {
            bool hideOther;

            // Get the new one
            if (_menus.TryGetValue(menu, out var newMenu))
            {
                hideOther = newMenu.HideBelow;
            }
            else
            {
                throw new InvalidOperationException($"Failed to open menu {menu}.");
            }

            // Close the currently open one
            if (hideOther && _openMenus.TryPeek(out var currentMenuEnum) &&
                _menus.TryGetValue(currentMenuEnum, out var currentMenu))
            {
                currentMenu.gameObject.SetActive(false);
            }

            // Push it onto the stack before showing it
            _openMenus.Push(menu);

            // Show the new one
            if (setActiveImmediate)
            {
                newMenu.gameObject.SetActive(true);
                RefreshOvershell();
            }

            Setlist.SetLibraryOpen(menu == Menu.MusicLibrary);

            return newMenu;
        }

        public void PopMenu()
        {
            //Don't pop the only remaining menu
            if (_openMenus.Count == 1)
            {
                return;
            }

            // Close the currently open one
            if (_openMenus.TryPop(out var currentMenuEnum) &&
                _menus.TryGetValue(currentMenuEnum, out var currentMenu))
            {
                currentMenu.gameObject.SetActive(false);
            }

            if (_openMenus.TryPeek(out var newMenuEnum) &&
                _menus.TryGetValue(newMenuEnum, out var newMenu))
            {
                newMenu.gameObject.SetActive(true);
                Setlist.SetLibraryOpen(newMenuEnum == Menu.MusicLibrary);
            }
            else
            {
                throw new InvalidOperationException($"Failed to open menu {newMenuEnum}.");
            }

            RefreshOvershell();
        }

        private void OnSettingsOpenStateChanged(bool isOpen)
        {
            _isSettingsOpen = isOpen;
            RefreshOvershell();
        }

        private void OnFiltersOpenStateChanged(bool isOpen)
        {
            _isFiltersOpen = isOpen;
            RefreshOvershell();
        }

        public void RefreshOvershell()
        {
            SetOvershellHost(FindOvershellHost());
            if (_isSettingsOpen || _isFiltersOpen)
            {
                _overshell.Hide();
            }
            else
            {
                _overshell.Unhide();
            }
        }

        private MenuObject FindOvershellHost()
        {
            if (!_openMenus.TryPeek(out var top))
            {
                return null;
            }

            if (!_menus.TryGetValue(top, out var menu))
            {
                return null;
            }

            bool canHost = menu.SupportsOvershell && menu.gameObject.activeInHierarchy;
            return canHost ? menu : null;
        }

        private void SetOvershellHost(MenuObject host)
        {
            bool showStrip = host != null;
            if (showStrip == _overshell.IsEverywhere)
            {
                return;
            }

            if (showStrip)
            {
                _overshell.OpenMenuStrip();
            }
            else
            {
                _overshell.CloseStrip();
            }
        }

        // Disables the current menu without popping it from the stack
        public void DisableCurrentMenu()
        {
            if (_openMenus.TryPeek(out var currentMenuEnum) && _menus.TryGetValue(currentMenuEnum, out var currentMenu))
            {
                currentMenu.gameObject.SetActive(false);
            }

            RefreshOvershell();
        }

        public void ReactivateCurrentMenu(bool forceRefreshIfActive = true)
        {
            // Show the under one
            if (_openMenus.TryPeek(out var menu) && _menus.TryGetValue(menu, out var newMenu))
            {
                if (!forceRefreshIfActive && newMenu.gameObject.activeSelf)
                {
                    return;
                }

                if (_reactivateCoroutine != null)
                {
                    StopCoroutine(_reactivateCoroutine);
                    _reactivateCoroutine = null;
                }

                _reactivateCoroutine = StartCoroutine(ReactivateMenuCoroutine(newMenu.gameObject));
            }
            else
            {
                throw new InvalidOperationException($"Failed to activate menu {menu}.");
            }
        }

        private System.Collections.IEnumerator ReactivateMenuCoroutine(GameObject menuObject)
        {
            if (menuObject == null)
            {
                _reactivateCoroutine = null;
                yield break;
            }

            // Defer activation toggles to avoid SetActive during another object's OnEnable/OnDisable.
            yield return null;

            if (menuObject.activeSelf)
            {
                menuObject.SetActive(false);
                yield return null;
            }

            menuObject.SetActive(true);
            RefreshOvershell();
            _reactivateCoroutine = null;
        }
    }
}
