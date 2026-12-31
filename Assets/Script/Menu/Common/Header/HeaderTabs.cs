using System;
using System.Collections.Generic;
using UnityEngine;
using YARG.Helpers.Extensions;
using YARG.Localization;
using YARG.Menu.Navigation;

namespace YARG.Menu
{
    [RequireComponent(typeof(NavigationGroup))]
    public class HeaderTabs : MonoBehaviour
    {
        [Serializable]
        public struct TabInfo
        {
            public Sprite Icon;
            public string Id;

            public string LocalizationKey;
            public string DisplayName => Localize.Key(LocalizationKey);
        }

        [SerializeField]
        private GameObject _tabPrefab;
        [SerializeField]
        private List<TabInfo> _tabs;
        public List<TabInfo> Tabs
        {
            get => _tabs;
            set
            {
                _tabs = value;
                RefreshTabs();
            }
        }

        public string SelectedTabId { get; private set; }

        public event Action<string> TabChanged;

        private NavigationGroup _navigationGroup;

        private void Awake()
        {
            _navigationGroup = GetComponent<NavigationGroup>();
            _navigationGroup.SelectionChanged += OnSelectionChanged;
        }

        private void Start()
        {
            RefreshTabs();
        }

        private void OnSelectionChanged(NavigatableBehaviour selected, SelectionOrigin selectionOrigin)
        {
            if (selected == null || selected is not HeaderTab tab)
            {
                SelectedTabId = null;
                return;
            }

            SelectedTabId = tab.Id;
            TabChanged?.Invoke(SelectedTabId);
        }

        public void RefreshTabs()
        {
            // Skip if not initialized yet
            if (_navigationGroup == null) return;

            var previousSelectedTabId = SelectedTabId;

            transform.DestroyChildren();
            _navigationGroup.ClearNavigatables();

            foreach (var tabInfo in _tabs)
            {
                var tab = Instantiate(_tabPrefab, transform);

                var tabComponent = tab.GetComponent<HeaderTab>();
                tabComponent.Init(tabInfo.Id, tabInfo.DisplayName, tabInfo.Icon);

                _navigationGroup.AddNavigatable(tabComponent);
            }

            if (!string.IsNullOrEmpty(previousSelectedTabId))
                SelectTabById(previousSelectedTabId);

            if (string.IsNullOrEmpty(SelectedTabId))
                _navigationGroup.SelectFirst();
        }

        public void SelectFirstTab()
        {
            if (_navigationGroup == null) return;

            _navigationGroup.SelectFirst();
        }

        public void SelectTabById(string id)
        {
            if (_navigationGroup == null) return;

            var index = _tabs.FindIndex(i => i.Id == id);

            if (index == -1)
            {
                _navigationGroup.SelectAt(null);
                SelectedTabId = null;
            }
            else
            {
                _navigationGroup.SelectAt(index);
                SelectedTabId = id;
            }
        }

        private void OnDestroy()
        {
            _navigationGroup.SelectionChanged -= OnSelectionChanged;
        }
    }
}
