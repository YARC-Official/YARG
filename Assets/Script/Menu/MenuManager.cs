using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using YARG.Menu.Filters;
using YARG.Menu.Overshell;
using YARG.Menu.Persistent;
using YARG.Menu.Settings;
using YARG.Player;
using YARG.Settings;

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
        };

        /// <summary>
        /// The menu that was last open when the menu scene gets disabled.
        /// </summary>
        private static Menu _lastOpenMenu = Menu.None;

        [SerializeField]
        private OvershellMenu _overshellPrefab;

        private Dictionary<Menu, MenuObject> _menus;
        private OvershellMenu _overshell;
        private MenuObject _overshellHost;
        private bool _isSettingsOpen;
        private bool _isFiltersOpen;

        private readonly Stack<Menu> _openMenus = new();
        private Coroutine _reactivateCoroutine;

        /// <summary>
        /// True when the overshell setting shows the band strip on every menu that supports it.
        /// </summary>
        public static bool IsOvershellEverywhere => SettingsManager.Settings.ShowOvershell.Value == OvershellMode.Everywhere;

        /// <summary>
        /// True when the overshell setting is not off, so players join through the band strip.
        /// </summary>
        public static bool IsOvershellEnabled => SettingsManager.Settings.ShowOvershell.Value != OvershellMode.Off;

        /// <summary>
        /// True when no players are connected and the overshell is off, so the player must add one elsewhere.
        /// </summary>
        public static bool NeedsPlayers => PlayerContainer.Players.Count <= 0 && !IsOvershellEnabled;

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

            if (_lastOpenMenu != Menu.None)
            {
                PushMenu(_lastOpenMenu);
            }
        }

        private void OnEnable()
        {
            SettingsManager.Settings.ShowOvershell.OnChange += OnOvershellSettingChanged;
            SettingsMenu.OpenStateChanged += OnSettingsOpenStateChanged;
            FiltersMenu.OpenStateChanged += OnFiltersOpenStateChanged;
            RefreshOvershell();
        }

        private void OnDisable()
        {
            SettingsManager.Settings.ShowOvershell.OnChange -= OnOvershellSettingChanged;
            SettingsMenu.OpenStateChanged -= OnSettingsOpenStateChanged;
            FiltersMenu.OpenStateChanged -= OnFiltersOpenStateChanged;
            SetOvershellHost(null);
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

            // Show the new one
            if (setActiveImmediate)
            {
                newMenu.gameObject.SetActive(true);
            }

            // ... and push it onto the stack
            _openMenus.Push(menu);
            RefreshOvershell();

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
            }
            else
            {
                throw new InvalidOperationException($"Failed to open menu {newMenuEnum}.");
            }

            RefreshOvershell();
        }

        private void OnOvershellSettingChanged(OvershellMode _)
        {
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

        /// <summary>
        /// Moves the everywhere overshell onto the top menu if it supports one, or closes it, and hides it while an
        /// overlay menu is open.
        /// </summary>
        public void RefreshOvershell()
        {
            var host = FindOvershellHost();
            SetOvershellHost(host);

            if (_overshell != null)
            {
                _overshell.SetHidden(IsOvershellHidden());
            }
        }

        private MenuObject FindOvershellHost()
        {
            if (!IsOvershellEverywhere)
            {
                return null;
            }

            if (!_openMenus.TryPeek(out var top) || !_menus.TryGetValue(top, out var menu))
            {
                return null;
            }

            bool canHost = menu.SupportsOvershell && menu.gameObject.activeInHierarchy;
            return canHost ? menu : null;
        }

        private void SetOvershellHost(MenuObject host)
        {
            if (host == _overshellHost)
            {
                return;
            }

            if (_overshell != null)
            {
                _overshell.Close();
            }

            _overshellHost = host;
            if (host == null)
            {
                return;
            }

            if (!TryAttachOvershell(host.transform))
            {
                return;
            }

            _overshell.transform.SetAsLastSibling();
            _overshell.OpenEverywhere(CanEngageOvershell);
        }

        private bool TryAttachOvershell(Transform parent)
        {
            if (_overshell != null)
            {
                _overshell.transform.SetParent(parent, false);
                return true;
            }

            if (_overshellPrefab == null)
            {
                return false;
            }

            _overshell = Instantiate(_overshellPrefab, parent, false);
            return true;
        }

        private bool CanEngageOvershell()
        {
            return !IsOvershellHidden() && !DialogManager.Instance.IsDialogShowing;
        }

        /// <summary>
        /// True while the settings or filters overlay is open, tracked from their open and close events.
        /// </summary>
        private bool IsOvershellHidden()
        {
            return _isSettingsOpen || _isFiltersOpen;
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
