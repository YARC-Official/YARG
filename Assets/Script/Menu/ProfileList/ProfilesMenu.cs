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
using YARG.Menu.HighwayConfiguration;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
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
        public const string YARGBINDS_EXTENSION = "yargbinds";

        private enum ProfileMenuTab
        {
            Profiles,
            Bindings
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
        private BindingSetsFilter _bindingSetsFilter;
        [SerializeField]
        private ProfileCenterPane _profileCenterPane;
        [SerializeField]
        private BindingSetsCenterPane _bindingSetsCenterPane;

        [Space]
        [SerializeField]
        private HeaderTabs _headerTabs;
        [SerializeField]
        private GameObject _addProfileButtons;
        [SerializeField]
        private GameObject _importBindingSetButton;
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

        public bool CanConnectProfile => PlayerContainer.Players.Count < _maxConnected;

        private void OnEnable()
        {
            _headerTabs.TabChanged += OnTabChanged;
            _currentTab = ProfileMenuTab.Profiles;
            _headerTabs.SelectTabById(PROFILES_TAB);

            RefreshProfileList();

            _controls = LayoutHelper.GetAllControlsForControllerFamily(CurrentBindingSetFilter);

            _ = Navigator.Instance.PushScheme(new NavigationScheme(new()
            {
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", () => MenuManager.Instance.PopMenu(), hide: true),
            }, true));

            PlayerContainer.PlayerAdded += OnPlayerAdded;
        }

        private void OnDisable()
        {
            PlayerContainer.EnsureValidInstruments();
            PlayerContainer.SaveProfiles();

            // Update player icons if a profile has changed its GameMode.
            // Persistent singletons may already be destroyed when Unity exits play mode.
            StatsManager.Instance?.UpdateActivePlayers();

            Navigator.Instance?.PopScheme();

            PlayerContainer.PlayerAdded -= OnPlayerAdded;
            _headerTabs.TabChanged -= OnTabChanged;
        }

        public void RefreshBindingSetList(ReusableBindingSet selected = null)
        {
            if (_currentTab is not ProfileMenuTab.Bindings)
            {
                return;
            }

            // Deselect
            _bindingSetsCenterPane.HideContents();

            // Remove old ones
            foreach (Transform child in _leftPaneList)
            {
                child.gameObject.SetActive(false);
            }
            _leftPaneList.transform.DestroyChildren();
            _navigationGroup.ClearNavigatables();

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

            if (remainingGameModes.Count is not 0)
            {
                var footerGo = Instantiate(_bindingSetListFooterPrefab, _leftPaneList);
                footerGo.Init(CurrentBindingSetFilter, remainingGameModes, this, someExist);
                _navigationGroup.AddNavigatable(footerGo.gameObject);
            }

            if (selected is not null)
            {
                SetSelectedBindingSet(selected);
            }
        }

        public void RefreshProfileList(YargProfile selectedProfile = null)
        {
            if (_currentTab is not ProfileMenuTab.Profiles)
            {
                return;
            }

            // Deselect
            _profileCenterPane.HideContents();

            // Remove old ones
            _leftPaneList.transform.DestroyChildren();
            _navigationGroup.ClearNavigatables();

            var activeProfiles = PlayerContainer.Players
                .Select(e => e.Profile)
                .Where(profile => !PlayerContainer.IsGuestProfile(profile))
                .ToArray();
            var otherProfiles = PlayerContainer.Profiles.Except(activeProfiles).OrderBy(e => e.Name).ToArray();

            AddProfileListGroup("ActiveProfiles", activeProfiles);
            AddProfileListGroup("Players", otherProfiles.Where(e => !e.IsBot));
            AddProfileListGroup("Bots", otherProfiles.Where(e => e.IsBot));
            AddUnloadedGroup("CouldNotLoad");

            if (selectedProfile == null)
            {
                return;
            }

            SetSelectedProfile(selectedProfile);
        }

        private void AddProfileListGroup(string header, IEnumerable<YargProfile> profiles)
        {
            if (!profiles.Any())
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
                go.GetComponent<BindingSetView>().Init(this, bindingSet, _bindingSetsCenterPane);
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
            _navigationGroup.AddNavigatable(headerGo.gameObject);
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
            PlayerContainer.AddProfile(new YargProfile
            {
                Name = PlayerContainer.GetUniqueProfileName("New Profile"),
                NoteSpeed = 5,
                HighwayLength = 1,
                GameMode = GameMode.FiveFretGuitar
            });

            RefreshProfileList();
        }

        public void AddBotProfile()
        {
            PlayerContainer.AddProfile(new YargProfile
            {
                Name = PlayerContainer.GetUniqueProfileName("Bot"),
                NoteSpeed = 5,
                HighwayLength = 1,
                GameMode = GameMode.FiveFretGuitar,
                IsBot = true
            });

            RefreshProfileList();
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
            var scrollRect = _leftPaneList.GetComponentInParent<ScrollRect>();
            var content = scrollRect.content;
            var viewport = scrollRect.viewport;

            Canvas.ForceUpdateCanvases();

            var viewportRect = viewport.rect;
            var itemBounds = RectTransformUtility.CalculateRelativeRectTransformBounds(viewport, item);

            var newPos = content.anchoredPosition.y;
            if (itemBounds.max.y > viewportRect.yMax)
            {
                newPos -= itemBounds.max.y - viewportRect.yMax;
            }
            else if (itemBounds.min.y < viewportRect.yMin)
            {
                newPos += viewportRect.yMin - itemBounds.min.y;
            }
            else
            {
                return;
            }

            scrollRect.StopMovement();
            content.anchoredPosition = content.anchoredPosition.WithY(Mathf.Clamp(newPos, 0f, scrollRect.ScrollableHeight()));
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
            _headerTabs.SelectTabById(BINDINGS_TAB);
            SetCurrentBindingSetFilter(family);
            _bindingSetsFilter.UpdateDropdown();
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
            if (_currentTab is ProfileMenuTab.Profiles)
            {
                _selectedProfile = GetSelectedProfile();
            }
            else
            {
                _selectedBindingSet = GetSelectedBindingSet();
            }

            _profileCenterPane.gameObject.SetActive(tabId == PROFILES_TAB);
            _addProfileButtons.gameObject.SetActive(tabId == PROFILES_TAB);
            _importBindingSetButton.gameObject.SetActive(tabId == BINDINGS_TAB);
            _bindingSetsCenterPane.gameObject.SetActive(tabId == BINDINGS_TAB);
            _bindingSetsFilter.gameObject.SetActive(tabId == BINDINGS_TAB);

            switch (tabId)
            {
                case PROFILES_TAB:
                    _currentTab = ProfileMenuTab.Profiles;
                    RefreshProfileList(_selectedProfile);
                    break;
                case BINDINGS_TAB:
                    _currentTab = ProfileMenuTab.Bindings;
                    RefreshBindingSetList(_selectedBindingSet);
                    break;
                default:
                    throw new ArgumentOutOfRangeException($"Unexpected tabId {tabId}");
            };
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
    }
}
