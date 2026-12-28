using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using YARG.Core;
using YARG.Core.Game;
using YARG.Core.Input;
using YARG.Gameplay.Visuals;
using YARG.Helpers;
using YARG.Helpers.Extensions;
using YARG.Input.Bindings;
using YARG.Input.Serialization;
using YARG.Localization;
using YARG.Menu.Data;
using YARG.Menu.HighwayConfiguration;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Menu.ProfileInfo.Overview;
using YARG.Player;
using YARG.Settings.Customization;
using static YARG.Core.Game.ColorProfile;
using static YARG.Menu.HighwayConfiguration.DrumsHighwayConfigurationMenu;

namespace YARG.Menu.ProfileList
{
    public class ProfilesMenu : MonoBehaviour
    {
        private const string PROFILES_TAB = "profiles";
        private const string BINDINGS_TAB = "bindings";
        private const string STATISTICS_TAB = "statistics";
        private const string CHALLENGES_TAB = "challenges";
        private const float BINDINGS_LIST_FRACTION = 0.55f;
        public const string YARGBINDS_EXTENSION = "yargbinds";

        private enum ProfileMenuTab
        {
            Profiles,
            Bindings,
            Statistics,
            Challenges,
        }

        private static ProfileMenuTab _currentTab = ProfileMenuTab.Profiles;

        private YargProfile _selectedProfile;
        private ReusableBindingSet _selectedBindingSet;

        private const ControllerFamily DEFAULT_BINDING_SET_FILTER = ControllerFamily.FiveFretGuitar;
        public ControllerFamily CurrentBindingSetFilter = DEFAULT_BINDING_SET_FILTER;
        private List<ControlItemInfo> _controls;
        public IReadOnlyList<ControlItemInfo> Controls => _controls;

        [SerializeField]
        private NavigationGroup _navigationGroup;

        [Space]
        [SerializeField]
        private Transform _leftPaneList;
        [SerializeField]
        private RectTransform _body;
        [SerializeField]
        private RectTransform _listPane;
        [SerializeField]
        private RectTransform _centerPane;
        [SerializeField]
        private float _profileListWidth = 390f;
        [SerializeField]
        private BindingSetsFilter _bindingSetsFilter;
        [SerializeField]
        private ProfileCenterPane _profileCenterPane;
        [SerializeField]
        private BindingSetsCenterPane _bindingSetsCenterPane;

        [Space]
        [SerializeField]
        private CategorySidebar _sidebar;
        [SerializeField]
        private Sprite _profilesIcon;
        [SerializeField]
        private Sprite _bindingsIcon;
        [SerializeField]
        private Sprite _statisticsIcon;
        [SerializeField]
        private Sprite _challengesIcon;
        [SerializeField]
        private OverviewTab _statistics;
        [SerializeField]
        private GameObject _challengesPane;
        [SerializeField]
        private GameObject _helpPane;
        [SerializeField]
        private RectTransform _addProfileButton;
        [SerializeField]
        private RectTransform _addBotButton;
        [SerializeField]
        private GameObject _profileViewPrefab;
        [SerializeField]
        private GameObject _bindingSetViewPrefab;
        [SerializeField]
        private GameObject _profileListHeaderPrefab;
        [SerializeField]
        private BindingSetListHeaderView _bindingSetListHeaderPrefab;
        [SerializeField]
        private BindingSetListFooterView _bindingSetListFooterPrefab;

        private readonly int _maxConnected = HighwayCameraRendering.MAX_MATRICES;

        private ProfileControlNavigation _controlNavigation;
        private NavigationScheme _navigationScheme;

        public bool CanConnectProfile => PlayerContainer.Players.Count < _maxConnected;

        private void Awake()
        {
            var controlsGroup = new GameObject("Profile Controls Navigation").AddComponent<NavigationGroup>();
            controlsGroup.transform.SetParent(transform, false);
            _controlNavigation = new ProfileControlNavigation(
                group: controlsGroup,
                profileCenterPane: _profileCenterPane,
                bindingSetsCenterPane: _bindingSetsCenterPane);

            _sidebar.SetCategories(new CategorySidebar.CategoryInfo[]
            {
                new(PROFILES_TAB, Localize.Key("Menu.ProfileList.ProfilesTab"), _profilesIcon),
                new(BINDINGS_TAB, Localize.Key("Menu.ProfileList.BindingsTab"), _bindingsIcon),
                new(STATISTICS_TAB, Localize.Key("Menu.ProfileList.StatisticsTab"), _statisticsIcon),
                new(CHALLENGES_TAB, Localize.Key("Menu.ProfileList.ChallengesTab"), _challengesIcon),
            });
        }

        private void OnEnable()
        {
            _sidebar.SelectCategory(PROFILES_TAB);
            OnTabChanged(PROFILES_TAB);
            FocusTabs();
            _sidebar.SetCollapsed(collapsed: false, animate: false);

            _sidebar.CategoryChanged += OnTabChanged;
            _sidebar.CategoryClicked += EnterTab;
            _sidebar.CategoryConfirmed += EnterTab;
            _sidebar.SidebarClicked += FocusTabs;
            NavigationGroup.CurrentChanged += UpdateSidebar;
            _navigationGroup.SelectionChanged += ScrollListSelection;
            _controlNavigation.Subscribe();

            _controls = LayoutHelper.GetAllControlsForControllerFamily(CurrentBindingSetFilter);

            _navigationScheme = new NavigationScheme(new()
            {
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", Back, hide: true),
                new NavigationScheme.Entry(MenuAction.Left, "Menu.Common.Back", FocusPreviousPane, hide: true),
                new NavigationScheme.Entry(MenuAction.Right, "Menu.ProfileList.OpenControls", FocusNextPane, hide: true),
                new NavigationScheme.Entry(MenuAction.Up, "Menu.Common.Up", context => MoveSelection(context, false)),
                new NavigationScheme.Entry(MenuAction.Down, "Menu.Common.Down", context => MoveSelection(context, true)),
                new NavigationScheme.Entry(MenuAction.Green, "Menu.Common.Confirm", ConfirmSelection),
                new NavigationScheme.Entry(MenuAction.Yellow, "Menu.ProfileInfo.SwapSide", SwapStatisticsPane, hide: true),
            }, true);
            _ = Navigator.Instance.PushScheme(_navigationScheme);

            PlayerContainer.PlayerAdded += OnPlayerAdded;
        }

        private void OnDisable()
        {
            NavigationGroup.CurrentChanged -= UpdateSidebar;
            _navigationGroup.SelectionChanged -= ScrollListSelection;
            _controlNavigation.Close();

            PlayerContainer.EnsureValidInstruments();
            PlayerContainer.SaveProfiles();

            // Update player icons if a profile has changed its GameMode.
            // Persistent singletons may already be destroyed when Unity exits play mode.
            StatsManager.Instance?.UpdateActivePlayers();

            Navigator.Instance?.PopScheme();
            _navigationScheme = null;

            PlayerContainer.PlayerAdded -= OnPlayerAdded;
            _sidebar.CategoryChanged -= OnTabChanged;
            _sidebar.CategoryClicked -= EnterTab;
            _sidebar.CategoryConfirmed -= EnterTab;
            _sidebar.SidebarClicked -= FocusTabs;
        }

        private void EnterTab(string _)
        {
            _navigationGroup.PushNavGroupToStack();
            if (_navigationGroup.SelectedBehaviour == null)
            {
                _navigationGroup.SelectFirst(SelectionOrigin.Navigation);
            }
        }

        private void FocusTabs() => _sidebar.SelectCategory(_sidebar.SelectedCategoryId);

        private void UpdateSidebar()
        {
            var current = NavigationGroup.CurrentNavigationGroup;
            if (current != _controlNavigation.Group)
            {
                _controlNavigation.EndNumericEdit();
            }
            if (current != null && current.transform.IsChildOf(transform))
            {
                _sidebar.SetCollapsed(current != _sidebar.NavigationGroup);
            }

            if (_navigationScheme == null)
            {
                return;
            }

            bool hideSwapSide = !_statistics.HasFocus;
            var swapSide = _navigationScheme.Entries.First(entry => entry.Action == MenuAction.Yellow);
            if (swapSide.Hide != hideSwapSide)
            {
                Navigator.Instance.ReplaceSchemeEntry(_navigationScheme,
                    new NavigationScheme.Entry(MenuAction.Yellow, "Menu.ProfileInfo.SwapSide",
                        SwapStatisticsPane, hide: hideSwapSide));
            }
        }

        private void Back()
        {
            if (NavigationGroup.CurrentNavigationGroup == _navigationGroup ||
                NavigationGroup.CurrentNavigationGroup == _controlNavigation.Group || _statistics.HasFocus)
            {
                FocusPreviousPane();
                return;
            }

            MenuManager.Instance.PopMenu();
        }

        public void RefreshBindingSetList(ReusableBindingSet selected = null)
        {
            if (_currentTab is not ProfileMenuTab.Bindings)
            {
                return;
            }

            _controlNavigation.EndNumericEdit();
            bool restoreFilterSelection = _navigationGroup.SelectedBehaviour != null &&
                _navigationGroup.SelectedBehaviour.transform.IsChildOf(_bindingSetsFilter.transform);

            // Deselect
            _bindingSetsCenterPane.HideContents();

            ClearListRows();
            _bindingSetsFilter.gameObject.SetActive(true);
            _bindingSetsFilter.transform.SetAsFirstSibling();
            var filterNavigation = _controlNavigation.GetControlNavigation(_bindingSetsFilter.Dropdown);
            _navigationGroup.AddNavigatable(filterNavigation);

            var someExist = false;

            var relevantBindingSets = BindingsContainer.GetBindingSetsForControllerFamily(CurrentBindingSetFilter);
            var typicalGameModes = BindingsContainer.GetTypicalGameModesForControllerFamily(CurrentBindingSetFilter);

            // Once we've created all the groups, we'll want to know what's leftover for a player to make
            var remainingGameModes = ((GameMode[]) Enum.GetValues(typeof(GameMode)))
                .Where(mode => mode != GameMode.PartyVocals).ToList();


            // Always list menu binding sets first, if any exist
            if (relevantBindingSets.TryGetValue(GameMode.Menu, out var menuBindingSets) && menuBindingSets.Count > 0)
            {
                AddBindingSetListGroup(GameMode.Menu, menuBindingSets);
                remainingGameModes.Remove(GameMode.Menu);
                someExist = true;
            }

            // List the typical gameplay modes for this controller first, and do so even if they're empty
            foreach (var mode in typicalGameModes)
            {
                AddBindingSetListGroup(mode, relevantBindingSets.GetValueOrDefault(mode, new()));
                remainingGameModes.Remove(mode);
                someExist = true;
            }

            // Go through remaining (atypical) modes to display whichever ones are actually populated with oddball binding sets
            foreach (var (mode, bindingSets) in relevantBindingSets)
            {
                if (typicalGameModes.Contains(mode) || mode is GameMode.Menu or GameMode.PartyVocals)
                {
                    // Menu navigation and typical gameplay modes have already been covered
                    continue;
                }

                // Make no assumptions about misc. controllers; the player is welcome to bind whatever they want
                AddBindingSetListGroup(mode, bindingSets, typical: CurrentBindingSetFilter is ControllerFamily.Other);
                remainingGameModes.Remove(mode);
                someExist = true;
            }

            var footerGo = Instantiate(_bindingSetListFooterPrefab, _leftPaneList);
            footerGo.Init(CurrentBindingSetFilter, remainingGameModes, this, someExist);
            RegisterListButtons(footerGo);

            int rowIndex = 0;
            foreach (var background in _leftPaneList.GetComponentsInChildren<SettingRowBackground>())
                background.AssignIndex(rowIndex++);

            if (selected is not null)
            {
                SetSelectedBindingSet(selected);
            }
            else if (restoreFilterSelection)
            {
                filterNavigation.SetSelected(true, SelectionOrigin.Programmatically);
            }
        }

        public void RefreshProfileList(YargProfile selectedProfile = null)
        {
            _controlNavigation.EndNumericEdit();
            if (_currentTab == ProfileMenuTab.Bindings)
            {
                return;
            }

            // Deselect
            _profileCenterPane.HideContents();
            _statistics.gameObject.SetActive(false);

            ClearListRows();

            var activeProfiles = PlayerContainer.Players
                .Select(e => e.Profile)
                .Where(profile => !PlayerContainer.IsGuestProfile(profile))
                .ToArray();
            var otherProfiles = PlayerContainer.Profiles.Except(activeProfiles).OrderBy(e => e.Name).ToArray();

            AddProfileListGroup("ActiveProfiles", activeProfiles);
            AddUnloadedGroup("CouldNotLoad");
            bool canAddProfiles = _currentTab == ProfileMenuTab.Profiles;
            AddProfileListGroup("Players", otherProfiles.Where(e => !e.IsBot), canAddProfiles ? _addProfileButton : null);
            AddProfileListGroup("Bots", otherProfiles.Where(e => e.IsBot), canAddProfiles ? _addBotButton : null);

            int rowIndex = 0;
            foreach (var background in _leftPaneList.GetComponentsInChildren<SettingRowBackground>())
            {
                background.AssignIndex(rowIndex++);
            }

            if (selectedProfile != null)
            {
                SetSelectedProfile(selectedProfile);
            }

            if ((_currentTab is ProfileMenuTab.Statistics or ProfileMenuTab.Challenges) &&
                _navigationGroup.SelectedBehaviour == null)
            {
                _navigationGroup.SelectFirst();
            }
        }

        private void ClearListRows()
        {
            _navigationGroup.ClearNavigatables();
            _addProfileButton.gameObject.SetActive(false);
            _addBotButton.gameObject.SetActive(false);
            foreach (Transform child in _leftPaneList)
            {
                if (child == _bindingSetsFilter.transform)
                {
                    if (_currentTab != ProfileMenuTab.Bindings)
                        child.gameObject.SetActive(false);
                    continue;
                }

                child.gameObject.SetActive(false);
                if (child != _addProfileButton && child != _addBotButton)
                {
                    Destroy(child.gameObject);
                }
            }
        }

        private void AddProfileListGroup(string header, IEnumerable<YargProfile> profiles, RectTransform addButton = null)
        {
            if (addButton == null && !profiles.Any())
            {
                return;
            }

            AddProfileListHeader(header);

            // Spawn in a profile view for each player
            foreach (var profile in profiles)
            {
                var go = Instantiate(_profileViewPrefab, _leftPaneList);
                go.GetComponent<ProfileView>().Init(this, profile, _profileCenterPane);
                _navigationGroup.AddNavigatable(go);
            }

            if (addButton != null)
            {
                addButton.SetParent(_leftPaneList, false);
                addButton.SetAsLastSibling();
                addButton.gameObject.SetActive(true);
                RegisterListButtons(addButton);
                LayoutRebuilder.MarkLayoutForRebuild((RectTransform) _leftPaneList);
            }
        }

        private void AddBindingSetListGroup(GameMode mode, List<ReusableBindingSet> bindingSets, bool typical = true)
        {
            if (bindingSets.Count is 0)
            {
                return;
            }

            AddBindingSetListHeader(mode, typical);

            foreach (var bindingSet in bindingSets)
            {
                var go = Instantiate(_bindingSetViewPrefab, _leftPaneList);
                go.GetComponent<BindingSetView>().Init(bindingSet, _bindingSetsCenterPane);
                _navigationGroup.AddNavigatable(go);
            }
        }

        private void AddProfileListHeader(string headerKey)
        {
            var headerGo = Instantiate(_profileListHeaderPrefab, _leftPaneList);
            headerGo.GetComponent<ProfileListHeaderView>().Init(headerKey);
            _navigationGroup.AddNavigatable(headerGo.gameObject);
        }

        private void AddBindingSetListHeader(GameMode mode, bool typical)
        {
            var headerGo = Instantiate(_bindingSetListHeaderPrefab, _leftPaneList);
            headerGo.Init(CurrentBindingSetFilter, mode, this, typical);
            RegisterListButtons(headerGo);
        }

        private void AddUnloadedGroup(string header)
        {
            if (PlayerContainer.UnloadedProfiles.Count == 0)
            {
                return;
            }

            var headerGo = Instantiate(_profileListHeaderPrefab, _leftPaneList);
            headerGo.GetComponent<ProfileListHeaderView>().Init(header);
            _navigationGroup.AddNavigatable(headerGo.gameObject);

            foreach (var record in PlayerContainer.UnloadedProfiles)
            {
                var go = Instantiate(_profileViewPrefab, _leftPaneList);
                go.GetComponent<ProfileView>().InitUnloaded(this, record, _profileCenterPane);
                _navigationGroup.AddNavigatable(go);
            }
        }

        public void AddProfile()
        {
            AddProfileToList(new YargProfile
            {
                Name = PlayerContainer.GetUniqueProfileName("New Profile"),
                NoteSpeed = 5,
                HighwayLength = 1,
                GameMode = GameMode.FiveFretGuitar
            });

        }

        public void AddBotProfile()
        {
            AddProfileToList(new YargProfile
            {
                Name = PlayerContainer.GetUniqueProfileName("Bot"),
                NoteSpeed = 5,
                HighwayLength = 1,
                GameMode = GameMode.FiveFretGuitar,
                IsBot = true
            });

        }

        private void AddProfileToList(YargProfile profile)
        {
            if (PlayerContainer.AddProfile(profile))
            {
                RefreshProfileList(profile);
                var selected = _navigationGroup.SelectedBehaviour;
                if (selected != null)
                {
                    ScrollLeftPaneTo(selected.transform);
                }
            }
        }

        public void MoveProfileUp(YargProfile profile)
        {
            PlayerContainer.MoveUp(PlayerContainer.GetPlayerFromProfile(profile));
            RefreshProfileList(profile);
        }

        public void MoveProfileDown(YargProfile profile)
        {
            PlayerContainer.MoveDown(PlayerContainer.GetPlayerFromProfile(profile));
            RefreshProfileList(profile);
        }

        #nullable enable
        private YargProfile? GetSelectedProfile()
        #nullable disable
        {
            var profileView = _leftPaneList.GetComponentsInChildren<ProfileView>()
                .FirstOrDefault(e => e.Selected);
            if (profileView != null)
            {
                return profileView.Profile;
            }

            return null;
        }

        public void SetSelectedProfile(YargProfile profile)
        {
            // Have to use LastOrDefault() here as this GetComponentsInChildren() call may include recently Destroyed objects.
            var profileView = _leftPaneList.GetComponentsInChildren<ProfileView>()
                .LastOrDefault(e => e.Profile == profile);
            if (profileView is not null)
            {
                _selectedProfile = profile;
                profileView.SetSelected(true, SelectionOrigin.Programmatically);
            }
        }

        #nullable enable
        public ReusableBindingSet? GetSelectedBindingSet()
        #nullable disable
        {
            var bindingSetView = _leftPaneList.GetComponentsInChildren<BindingSetView>()
                .FirstOrDefault(e => e.Selected);
            if (bindingSetView != null)
            {
                return bindingSetView.BindingSet;
            }

            return null;
        }

        public void SetSelectedBindingSet(ReusableBindingSet bindingSet)
        {
            var bindingSetView = _leftPaneList.GetComponentsInChildren<BindingSetView>()
                .LastOrDefault(e => e.BindingSet == bindingSet);
            if (bindingSetView is not null)
            {
                _selectedBindingSet = bindingSet;
                bindingSetView.SetSelected(true, SelectionOrigin.Programmatically);
            }
        }

        private void ScrollLeftPaneTo(Transform item)
        {
            ProfileControlNavigation.ScrollToControl(
                scrollRect: _leftPaneList.GetComponentInParent<ScrollRect>(),
                item: item);
        }

#nullable enable
        public BindingSetView? GetSelectedBindingSetView()
#nullable disable
        {
            return _leftPaneList.GetComponentsInChildren<BindingSetView>().FirstOrDefault(e => e.Selected);
        }

        public void JumpToBindingSet(ReusableBindingSet bindingSet, InputDevice dummyController, bool lefty)
        {
            JumpToBindingSetCategory(bindingSet.ControllerFamily);
            _bindingSetsCenterPane.JumpTo(bindingSet, dummyController, lefty);
            SetSelectedBindingSet(bindingSet);

            var selectedView = GetSelectedBindingSetView();
            if (selectedView != null)
            {
                ScrollLeftPaneTo(selectedView.transform);
            }
        }

        public void JumpToBindingSetCategory(ControllerFamily family)
        {
            _sidebar.SelectCategory(BINDINGS_TAB);
            SetCurrentBindingSetFilter(family);
            _bindingSetsFilter.UpdateDropdown();
            _navigationGroup.PushNavGroupToStack();
        }

        public void OnPlayerAdded(YargPlayer player)
        {
            RefreshProfileList(GetSelectedProfile());
        }

        private DrumsHighwayConfigurationMenu WakeDrumsHighwayConfigurationMenu()
        {
            var menu = DrumsHighwayConfigurationMenu.Instance;
            if (menu != null)
            {
                return menu;
            }

            menu = GetComponentInChildren<DrumsHighwayConfigurationMenu>(includeInactive: true);
            if (menu != null)
            {
                menu.gameObject.SetActive(true);
            }

            return menu;
        }

        private void OpenDrumsHighwayConfigurationMenu(
            Dictionary<DrumsHighwayItem, HighwayOrderingItemSpec> specs,
            IFretColorProvider colorProvider,
            List<DrumsHighwayItem> defaultList,
            string header,
            SetOrdering setOrderingInProfile,
            Instrument instrument,
            YargProfile profile
        )
        {
            var menu = WakeDrumsHighwayConfigurationMenu();
            if (menu == null)
                return;


            menu.Initialize(
                specs,
                colorProvider,
                defaultList,
                Localize.Key("Menu.HighwayOrdering", header),
                setOrderingInProfile,
                instrument,
                profile
            );

            menu.gameObject.SetActive(true);
        }
        public void CloseDrumsHighwayConfigurationMenu()
        {
            var menu = DrumsHighwayConfigurationMenu.Instance;
            if (menu == null)
                return;

            menu.gameObject.SetActive(false);
        }

        private static ColorProfile GetColorProfile(YargProfile profile)
        {
            return CustomContentManager.ColorProfiles.GetPresetById(profile.ColorProfile) ?? ColorProfile.Default;
        }

        public void OpenFourLaneDrumsHighwayConfigurationMenu()
        {
            var profile = GetSelectedProfile();
            var colorProvider = GetColorProfile(profile).FourLaneDrums;
            OpenDrumsHighwayConfigurationMenu(
                DrumsHighwaySpecs.FOUR_LANE_SPECS,
                colorProvider,
                profile.FourLaneDrumsHighwayOrdering.ToList(),
                "4LaneHeader",
                (newOrdering) => { profile.FourLaneDrumsHighwayOrdering = newOrdering.ToArray(); },
                Instrument.FourLaneDrums,
                profile
            );
        }


        public void OpenProDrumsHighwayConfigurationMenu()
        {
            var profile = GetSelectedProfile();
            var colorProvider = GetColorProfile(profile).FourLaneDrums;
            OpenDrumsHighwayConfigurationMenu(
                DrumsHighwaySpecs.PRO_DRUMS_SPECS,
                colorProvider,
                profile.ProDrumsHighwayOrdering.ToList(),
                "ProHeader",
                (newOrdering) => { profile.ProDrumsHighwayOrdering = newOrdering.ToArray(); },
                Instrument.ProDrums,
                profile
            );
        }

        public void OpenFiveLaneDrumsHighwayConfigurationMenu()
        {
            var profile = GetSelectedProfile();
            var colorProvider = GetColorProfile(profile).FiveLaneDrums;
            OpenDrumsHighwayConfigurationMenu(
                DrumsHighwaySpecs.FIVE_LANE_SPECS,
                colorProvider,
                profile.FiveLaneDrumsHighwayOrdering.ToList(),
                "5LaneHeader",
                (newOrdering) => { profile.FiveLaneDrumsHighwayOrdering = newOrdering.ToArray(); },
                Instrument.FiveLaneDrums,
                profile
            );
        }

        private void OnTabChanged(string tabId)
        {
            _controlNavigation.EndNumericEdit();
            if (_currentTab != ProfileMenuTab.Bindings)
            {
                _selectedProfile = GetSelectedProfile();
            }
            else
            {
                _selectedBindingSet = GetSelectedBindingSet();
            }

            _profileCenterPane.gameObject.SetActive(tabId == PROFILES_TAB);
            _bindingSetsCenterPane.gameObject.SetActive(tabId == BINDINGS_TAB);
            _bindingSetsFilter.gameObject.SetActive(tabId == BINDINGS_TAB);
            _helpPane.SetActive(tabId is PROFILES_TAB or BINDINGS_TAB);
            _statistics.gameObject.SetActive(false);
            _challengesPane.SetActive(tabId == CHALLENGES_TAB);
            UpdatePaneWidths(tabId);

            _currentTab = tabId switch
            {
                PROFILES_TAB => ProfileMenuTab.Profiles,
                BINDINGS_TAB => ProfileMenuTab.Bindings,
                STATISTICS_TAB => ProfileMenuTab.Statistics,
                CHALLENGES_TAB => ProfileMenuTab.Challenges,
                _ => throw new ArgumentOutOfRangeException($"Unexpected tabId {tabId}"),
            };

            if (_currentTab == ProfileMenuTab.Bindings)
            {
                RefreshBindingSetList(_selectedBindingSet);
            }
            else
            {
                RefreshProfileList(_selectedProfile);
            }

            _sidebar.NavigationGroup.PushNavGroupToStack();
        }

        private void UpdatePaneWidths(string tabId)
        {
            var helpPaneRect = (RectTransform) _helpPane.transform;
            float rightInset = tabId == CHALLENGES_TAB ? 0f : helpPaneRect.rect.width;
            _body.offsetMax = new Vector2(-rightInset, _body.offsetMax.y);

            bool isBindingsTab = tabId == BINDINGS_TAB;
            float dividerAnchor = isBindingsTab ? BINDINGS_LIST_FRACTION : 0f;
            float dividerOffset = isBindingsTab ? 0f : _profileListWidth;

            _listPane.anchorMax = new Vector2(dividerAnchor, _listPane.anchorMax.y);
            _listPane.offsetMax = new Vector2(dividerOffset, _listPane.offsetMax.y);
            _centerPane.anchorMin = new Vector2(dividerAnchor, _centerPane.anchorMin.y);
            _centerPane.offsetMin = new Vector2(dividerOffset, _centerPane.offsetMin.y);
        }

        public void SetCurrentBindingSetFilter(ControllerFamily family)
        {
            CurrentBindingSetFilter = family;
            _controls = LayoutHelper.GetAllControlsForControllerFamily(family);
            RefreshBindingSetList();
            _bindingSetsCenterPane.RefreshDummyControllers();
            _bindingSetsCenterPane.HideContents();
        }

        public void ImportBindingSet()
        {
            FileExplorerHelper.OpenChooseFile(null, YARGBINDS_EXTENSION, path =>
            {
                var import = BindingSerialization.DeserializeImport(path);

                if (import is not null)
                {
                    var bindingSet = new ReusableBindingSet(import);
                    BindingsContainer.AddBindingSet(bindingSet);
                    SetCurrentBindingSetFilter(bindingSet.ControllerFamily);
                    _bindingSetsFilter.UpdateDropdown();
                    RefreshBindingSetList(bindingSet);
                }
            });
        }

        private void FocusNextPane()
        {
            var current = NavigationGroup.CurrentNavigationGroup;
            if (current == _sidebar.NavigationGroup)
            {
                EnterTab(_sidebar.SelectedCategoryId);
            }
            else if (current == _navigationGroup)
            {
                FocusSelectedPane();
            }
            else if (_statistics.HasFocus)
            {
                _statistics.SwapSide();
            }
        }

        private void FocusPreviousPane()
        {
            var current = NavigationGroup.CurrentNavigationGroup;
            if (_statistics.HasFocus)
            {
                current.SelectLastNavGroup();
                EnterTab(STATISTICS_TAB);
            }
            else if (current == _controlNavigation.Group)
            {
                _controlNavigation.Group.SelectLastNavGroup();
                EnterTab(_sidebar.SelectedCategoryId);
            }
            else if (current == _navigationGroup)
            {
                FocusTabs();
            }
        }

        private void FocusSelectedPane()
        {
            if (_currentTab == ProfileMenuTab.Challenges)
            {
                return;
            }

            if (_currentTab == ProfileMenuTab.Statistics)
            {
                if (_statistics.isActiveAndEnabled)
                {
                    _statistics.Focus();
                }
                return;
            }

            FocusControls();
        }

        private void SwapStatisticsPane()
        {
            if (_statistics.HasFocus)
            {
                _statistics.SwapSide();
            }
        }

        internal bool TryShowReadOnlyTab(YargProfile profile)
        {
            if (_currentTab == ProfileMenuTab.Challenges)
            {
                return true;
            }

            if (_currentTab != ProfileMenuTab.Statistics)
            {
                return false;
            }

            _statistics.gameObject.SetActive(profile != null);
            if (profile != null)
            {
                _statistics.ShowProfile(profile);
            }
            return true;
        }

        private void FocusControls()
        {
            _controlNavigation.Refresh(showProfileControls: _currentTab == ProfileMenuTab.Profiles);
            if (_controlNavigation.Group.Count == 0)
            {
                return;
            }

            _controlNavigation.Group.PushNavGroupToStack();
            if (_controlNavigation.Group.SelectedBehaviour == null)
            {
                _controlNavigation.Group.SelectFirst(SelectionOrigin.Navigation);
            }
        }

        private void MoveSelection(NavigationContext context, bool forward)
        {
            var current = NavigationGroup.CurrentNavigationGroup;
            if (current == _controlNavigation.Group)
            {
                _controlNavigation.Refresh(showProfileControls: _currentTab == ProfileMenuTab.Profiles);
            }

            if (forward)
                current?.SelectNext(context.IsRepeat);
            else
                current?.SelectPrevious(context.IsRepeat);
        }

        private void ConfirmSelection()
        {
            var current = NavigationGroup.CurrentNavigationGroup;
            if (current == _navigationGroup && current.SelectedBehaviour is not RuntimeNavigatable)
            {
                FocusSelectedPane();
                return;
            }

            if (current == _controlNavigation.Group)
            {
                var selected = current.SelectedBehaviour;
                _controlNavigation.Refresh(showProfileControls: _currentTab == ProfileMenuTab.Profiles);
                var selectionWasReplaced = selected == null || !selected.Selected || selected != current.SelectedBehaviour;
                if (selectionWasReplaced)
                {
                    current.SelectFirst(SelectionOrigin.Navigation);
                    return;
                }
            }

            current?.ConfirmSelection();
        }

        private void RegisterListButtons(Component row)
        {
            foreach (var button in row.GetComponentsInChildren<Button>())
            {
                if (button.IsInteractable())
                    _navigationGroup.AddNavigatable(_controlNavigation.GetControlNavigation(button));
            }
        }

        private void ScrollListSelection(NavigatableBehaviour selected, SelectionOrigin origin)
        {
            _controlNavigation.EndNumericEdit();
            if (selected != null && origin == SelectionOrigin.Navigation)
            {
                ScrollLeftPaneTo(selected.transform);
            }
        }
    }
}
