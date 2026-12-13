using System;
using TMPro;
using UnityEngine;
using YARG.Core.Input;
using YARG.Menu.Career;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;

namespace YARG.Menu
{
    public class GameModesMenu : MonoBehaviour
    {
        [SerializeField]
        private TextMeshProUGUI _versionText;

        [Space]
        [SerializeField]
        private NavigationGroup _entries;
        [SerializeField]
        private GameObject _quickPlayEntry;

        private void Awake()
        {
            // The group would leave out the Quickplay entry while it is hidden, so it is filled here.
            Array.ForEach(_entries.GetComponentsInChildren<NavigatableBehaviour>(true), _entries.AddNavigatable);
            _entries.SelectFirst();
        }

        private void Start()
        {
            _versionText.text = GlobalVariables.Instance.CurrentVersion;
        }

        /// <summary>
        /// Retail mode moves Quickplay here, under Careers (see YARG.Career.RetailMode).
        /// </summary>
        private void ApplyRetailMode()
        {
            var retail = YARG.Career.RetailMode.Enabled;
            if (_quickPlayEntry.activeSelf != retail)
            {
                _quickPlayEntry.SetActive(retail);
                _entries.SelectFirst();
            }
        }

        public void QuickPlay()
        {
            var menu = MenuManager.Instance.PushMenu(MenuManager.Menu.MusicLibrary, false);

            MusicLibraryMenu.LibraryMode = MusicLibraryMode.QuickPlay;

            menu.gameObject.SetActive(true);
        }

        private void OnEnable()
        {
            ApplyRetailMode();

            // Set navigation scheme
            _ = Navigator.Instance.PushScheme(new NavigationScheme(new()
            {
                NavigationScheme.Entry.NavigateSelect,
                NavigationScheme.Entry.NavigateUp,
                NavigationScheme.Entry.NavigateDown,
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", () => MenuManager.Instance.PopMenu())
            }, true));
        }

        public void CareerList()
        {
            var menu = MenuManager.Instance.PushMenu(MenuManager.Menu.CareerList, false);
            menu.gameObject.SetActive(true);
        }

        public void Practice()
        {
            var menu = MenuManager.Instance.PushMenu(MenuManager.Menu.MusicLibrary, false);

            MusicLibraryMenu.LibraryMode = MusicLibraryMode.Practice;

            menu.gameObject.SetActive(true);
        }

        public void Replays()
        {
            MenuManager.Instance.PushMenu(MenuManager.Menu.History);
        }

        public void Back()
        {
            MenuManager.Instance.PopMenu();
        }

        private void OnDisable()
        {
            Navigator.Instance?.PopScheme();
        }
    }
}