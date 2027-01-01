using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.UI;
using YARG.Helpers.Extensions;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Game;
using YARG.Core.Input;
using YARG.Core.Song;
using YARG.Core.Utility;
using YARG.Helpers;
using YARG.Localization;
using YARG.Menu.Navigation;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Settings;
using YARG.Menu.Settings.Visuals;
using YARG.Menu.Persistent;
using YARG.Menu.Data;
using YARG.Player;
using YARG.Playlists;
using YARG.Song;
using YARG.Settings;
using YARG.Settings.Types;

namespace YARG.Menu.Filters
{
    [DefaultExecutionOrder(-10000)]
    public class FiltersMenu : MonoSingleton<FiltersMenu>
    {
        public static event Action<bool> OpenStateChanged;
        private const float ResetAllFiltersHoldSeconds = 1f;

        private readonly struct FilterHelpBarState
        {
            public readonly string GreenKey;
            public readonly bool ShowRed;

            public FilterHelpBarState(string greenKey, bool showRed)
            {
                GreenKey = greenKey;
                ShowRed = showRed;
            }
        }

        private readonly struct FilterDef
        {
            public readonly FilterKey Key;
            public readonly Func<IReadOnlyList<string>> GetValues;
            public readonly Func<Dictionary<string, int>> GetCounts;
            public readonly Dictionary<string, bool> Enabled;
            public readonly Func<string, string> LabelTransform;
            public readonly Instrument IntensityInstrument;
            public readonly GameMode? IntensityGameMode;

            public FilterGroup Group => Key.Group;

            public FilterDef(
                FilterKey key,
                Func<IReadOnlyList<string>> getValues,
                Func<Dictionary<string, int>> getCounts,
                Dictionary<string, bool> enabled,
                Func<string, string> labelTransform = null,
                Instrument intensityInstrument = default,
                GameMode? intensityGameMode = null)
            {
                Key = key;
                GetValues = getValues;
                GetCounts = getCounts;
                Enabled = enabled;
                LabelTransform = labelTransform;
                IntensityInstrument = intensityInstrument;
                IntensityGameMode = intensityGameMode;
            }
        }

        private readonly struct IntensityFilterContext
        {
            public readonly Guid ProfileId;
            public readonly string ProfileName;
            public readonly Instrument Instrument;
            public readonly GameMode? GameMode;

            public IntensityFilterContext(Guid profileId, string profileName, Instrument instrument,
                GameMode? gameMode = null)
            {
                ProfileId = profileId;
                ProfileName = profileName;
                Instrument = instrument;
                GameMode = gameMode;
            }
        }
        [SerializeField]
        private ScrollRect _leftScrollRect;
        [SerializeField]
        private NavigationGroup _leftNavGroup;
        [SerializeField]
        private RectTransform _leftHeaderPrefab;
        [SerializeField]
        private RectTransform _leftContainer;

        [Space]
        [SerializeField]
        private ScrollRect _rightScrollRect;
        [SerializeField]
        private NavigationGroup _rightNavGroup;
        [SerializeField]
        private RectTransform _rightContainer;
        [SerializeField]
        private GameObject _filterEntryRowPrefab;

        [Space]
        [SerializeField]
        private FilterCategoryRow _filterCategoryRowPrefab;
        [SerializeField]
        private GameObject _sortedByDropdownPrefab;
        [SerializeField]
        private GameObject _showRecommendationsTogglePrefab;

        private readonly Dictionary<FilterKey, FilterCategoryRow> _leftRows = new();
        private Toggle _showRecommendationsToggle;
        private Toggle _onlyShowPlayableToggle;

        private readonly Dictionary<string, bool> _genreEnabled =
            new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, bool> _subgenreEnabled =
            new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, bool> _decadeEnabled =
            new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, bool> _vocalPartsEnabled =
            new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, bool> _vocalistGenderEnabled =
            new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, bool> _sourceEnabled =
            new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, bool> _playlistEnabled =
            new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, bool> _charterEnabled =
            new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, bool> _lengthEnabled =
            new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<Guid, Dictionary<string, bool>> _intensityEnabledByProfile =
            new();

        private static IReadOnlyList<string> _cachedGenres;
        private static IReadOnlyList<string> _cachedSubgenres;
        private static IReadOnlyList<string> _cachedDecades;
        private static IReadOnlyList<string> _cachedVocalParts;
        private static IReadOnlyList<string> _cachedVocalistGenders;
        private static IReadOnlyList<string> _cachedSources;
        private static IReadOnlyList<string> _cachedPlaylists;
        private static Dictionary<string, int> _cachedPlaylistCounts;
        private static IReadOnlyList<string> _cachedCharters;
        private static IReadOnlyList<string> _cachedLengths;
        private static readonly Dictionary<(Instrument, GameMode?), IReadOnlyList<string>> _cachedIntensities = new();

        private static int _cachedGenreRevision = -1;
        private static int _cachedSubgenreRevision = -1;
        private static int _cachedDecadeRevision = -1;
        private static int _cachedVocalPartsRevision = -1;
        private static int _cachedVocalistGenderRevision = -1;
        private static int _cachedSourceRevision = -1;
        private static int _cachedPlaylistSignature = -1;
        private static int _cachedPlaylistCountsSignature = -1;
        private static int _cachedCharterRevision = -1;
        private static int _cachedLengthRevision = -1;
        private static SongLengthLabelMode? _cachedLengthLabelMode;
        private static int _cachedIntensityRevision = -1;


        private static GameObject _settingsButtonPrefab;

        // Workaround to avoid errors when deactivating menu during startup
        private bool _ready;

        private enum FocusSide
        {
            Left,
            Right
        }

        private int? _lastLeftIndex;
        private int? _lastRightIndex;

        private FocusSide _focusSide = FocusSide.Left;
        private FilterKey? _displayedFilterKey;

        public static Func<SongEntry, bool> ActiveFilterPredicate { get; private set; }

        private static bool _hasSavedFilters;
        private static readonly Dictionary<FilterKey, Dictionary<string, bool>> _savedFilters =
            new();

        private FilterSortDropdownSetting _sortDropdownSetting;
        private Button _topBackButton;
        private FilterHelpBarState _lastHelpBarState;
        private bool _pendingHelpBarRefresh;
        private bool _showRecommendationsOnOpen;
        private bool _onlyShowPlayableOnOpen;

        protected override void SingletonAwake()
        {
            LoadRememberedFilters();

            // Consume pointer events in empty areas of this overlay so they cannot
            // reach Music Library controls (notably the search field) behind it.
            var raycastBlocker = gameObject.GetComponent<Image>();
            if (raycastBlocker == null)
            {
                raycastBlocker = gameObject.AddComponent<Image>();
            }

            raycastBlocker.color = Color.clear;
            raycastBlocker.raycastTarget = true;

            // Match SettingsMenu behavior: initialized at startup, then hidden.
            gameObject.SetActive(false);
            _ready = true;
        }

        private static string SerializeFilterKey(FilterKey key)
        {
            return key.ContextId == Guid.Empty
                ? key.Group.ToString()
                : $"{key.Group}:{key.ContextId:D}";
        }

        private static bool TryDeserializeFilterKey(string value, out FilterKey key)
        {
            key = default;
            if (string.IsNullOrWhiteSpace(value))
                return false;

            int separator = value.IndexOf(':');
            string groupValue = separator < 0 ? value : value[..separator];
            if (!Enum.TryParse(groupValue, ignoreCase: true, out FilterGroup group))
                return false;

            Guid contextId = Guid.Empty;
            if (separator >= 0 && !Guid.TryParse(value[(separator + 1)..], out contextId))
                return false;

            key = new FilterKey(group, contextId);
            return true;
        }

        private static void LoadRememberedFilters()
        {
            if (SettingsManager.Settings?.RememberFilters.Value != true)
                return;

            var remembered = SettingsManager.Settings.RememberedFilters;
            if (remembered == null || remembered.Count == 0)
                return;

            _savedFilters.Clear();
            foreach (var entry in remembered)
            {
                if (!TryDeserializeFilterKey(entry.Key, out var key) || entry.Value == null)
                    continue;

                _savedFilters[key] = new Dictionary<string, bool>(
                    entry.Value,
                    StringComparer.OrdinalIgnoreCase);
            }

            _hasSavedFilters = _savedFilters.Count > 0;
        }

        private static void StoreRememberedFilters()
        {
            if (SettingsManager.Settings?.RememberFilters.Value != true)
                return;

            var remembered = SettingsManager.Settings.RememberedFilters ??= new();
            remembered.Clear();
            foreach (var entry in _savedFilters)
            {
                remembered[SerializeFilterKey(entry.Key)] = new Dictionary<string, bool>(
                    entry.Value,
                    StringComparer.OrdinalIgnoreCase);
            }
        }

        public static void PrepareForSettingsSave()
        {
            if (SettingsManager.Settings?.RememberFilters.Value != true)
                return;

            var menu = GetMenuInstance();
            if (menu != null && menu._ready && menu.gameObject.activeInHierarchy)
                menu.SaveFilters();
            else
                StoreRememberedFilters();
        }

        private void OnEnable()
        {
            if (!_ready) return;

            OpenStateChanged?.Invoke(true);

            _leftNavGroup.SelectionChanged += OnSelectionChanged;
                _rightNavGroup.SelectionChanged += OnRightSelectionChanged;

            var library = FindFirstObjectByType<MusicLibrary.MusicLibraryMenu>();
            library?.SetSidebarDifficultiesVisible(false);

            _ = Navigator.Instance.PushScheme(new NavigationScheme(new()
            {
                new NavigationScheme.Entry(MenuAction.Green, "Menu.Common.Confirm", HandleConfirm),
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", HandleBack, hide: true),
                new NavigationScheme.Entry(MenuAction.Yellow, "Menu.Filters.ResetAllFilters", _ => { },
                    holdSeconds: ResetAllFiltersHoldSeconds, onHoldHandler: _ => ResetAllFilters()),
                NavigationScheme.Entry.NavigateUp,
                NavigationScheme.Entry.NavigateDown
            }, true));

            WireTopBackButton();

            Refresh();
            SaveFilters();
            _showRecommendationsOnOpen = SettingsManager.Settings.ShowRecommendedSongs.Value;
            _onlyShowPlayableOnOpen = SettingsManager.Settings.OnlyShowPlayableSongs.Value;
            RefreshHelpBar();
        }

        private void HandleConfirm()
        {
            if (_focusSide == FocusSide.Left)
            {
                // If we're on an action button, confirm it instead of jumping to the right.
                if (_leftNavGroup?.SelectedBehaviour is SettingsButton buttonRow)
                    buttonRow.Confirm();
                else if (_leftNavGroup?.SelectedBehaviour is BaseSettingNavigatable settingRow)
                    settingRow.Confirm();
                else
                    FocusRight();
            }
            else
            {
                if (_rightNavGroup.SelectedBehaviour is SettingsButton buttonRow)
                    buttonRow.Confirm();
                else
                    ToggleFocusedRight();
            }
        }

        private void HandleBack()
        {
            if (_focusSide == FocusSide.Right)
            {
                FocusLeft();
            }
            else
            {
                gameObject.SetActive(false);
            }
        }

        private void WireTopBackButton()
        {
            _topBackButton = FindHeaderBackButton();

            DisablePersistentSetActive(_topBackButton);
            _topBackButton.onClick.RemoveListener(HandleBack);
            _topBackButton.onClick.AddListener(HandleBack);
        }

        private Button FindHeaderBackButton()
        {
            foreach (var button in GetComponentsInChildren<Button>(true))
            {
                if (button == null)
                    continue;

                var image = button.GetComponent<Image>();
                var sprite = image != null ? image.sprite : null;
                if (sprite != null && sprite.name.Contains("RedBackButton", StringComparison.OrdinalIgnoreCase))
                    return button;
            }

            return null;
        }

        private void DisablePersistentSetActive(Button button)
        {
            var onClick = button.onClick;
            int count = onClick.GetPersistentEventCount();
            for (int i = 0; i < count; i++)
            {
                if (onClick.GetPersistentTarget(i) == gameObject && onClick.GetPersistentMethodName(i) == "SetActive")
                    onClick.SetPersistentListenerState(i, UnityEngine.Events.UnityEventCallState.Off);
            }
        }

        public void Refresh()
        {
            UpdateUI(resetScroll: true);
        }

        private void UpdateUI(bool resetScroll)
        {
            _leftNavGroup.ClearNavigatables();
            _leftContainer.DestroyChildren();
            BuildLeftPanel(_leftContainer, _leftNavGroup);

            CacheLeftRows();

            RestoreSavedFilters();
            EnsureAllDefaults();
            UpdateAllSummaries();

            if (resetScroll)
            {
                _leftNavGroup.SelectFirst();
                if (_leftScrollRect != null)
                    _leftScrollRect.verticalNormalizedPosition = 1f;
            }

            FocusLeft();
        }

        private void OnSelectionChanged(NavigatableBehaviour selected, SelectionOrigin origin)
        {
            if (_rightContainer == null) return;

            if (selected is not FilterCategoryRow row)
            {
                // Only clear the right panel when the left side is actually in focus.
                // Otherwise, selecting the right panel would clear itself.
                if (_focusSide == FocusSide.Left)
                {
                    _rightNavGroup.ClearNavigatables();
                    _rightContainer.DestroyChildren();
                    _displayedFilterKey = null;
                }
                return;
            }

            ShowCategory(row);
        }

        private void OnCategoryClicked(FilterCategoryRow row)
        {
            if (row == null || !row.transform.IsChildOf(transform))
                return;

            ShowCategory(row);
        }

        private void ShowCategory(FilterCategoryRow row)
        {
            if (_rightContainer == null || row == null)
                return;

            if (_displayedFilterKey == row.Key && _rightContainer.childCount > 0)
                return;

            _displayedFilterKey = row.Key;
            _rightNavGroup.ClearNavigatables();
            _rightContainer.DestroyChildren();
            BuildOptionsFor(row.Key);
        }

        private void CacheLeftRows()
        {
            _leftRows.Clear();
            foreach (var row in _leftContainer.GetComponentsInChildren<FilterCategoryRow>(true))
                _leftRows[row.Key] = row;
        }

#region Unity Prefab/Asset Building
        private void BuildLeftPanel(Transform container, NavigationGroup navGroup)
        {
            int rowIndex = 0;

            AddHeader(container, Localize.Key("Menu.Filters.OptionsHeader"));
            rowIndex = 0;
            AddDropdown(container, navGroup, Localize.Key("Menu.Filters.SortedBy"))?.AssignIndex(rowIndex++);
            AddToggle(container, navGroup, Localize.Key("Menu.Filters.ShowRecommendations"),
                "Filters.ShowRecommendations", SettingsManager.Settings.ShowRecommendedSongs,
                toggle => _showRecommendationsToggle = toggle)?.AssignIndex(rowIndex++);
            AddToggle(container, navGroup, Localize.Key("Menu.Filters.OnlyShowPlayableSongs"),
                "Filters.OnlyShowPlayableSongs", SettingsManager.Settings.OnlyShowPlayableSongs,
                toggle => _onlyShowPlayableToggle = toggle)?.AssignIndex(rowIndex++);

            AddHeader(container, Localize.Key("Menu.Filters.FiltersHeader"));
            rowIndex = 0;
            AddGroup(container, navGroup, new FilterKey(FilterGroup.Genre), Localize.Key("Menu.Filters.Genres"))?.AssignIndex(rowIndex++);
            AddGroup(container, navGroup, new FilterKey(FilterGroup.Subgenre), Localize.Key("Menu.Filters.Subgenres"))?.AssignIndex(rowIndex++);
            AddGroup(container, navGroup, new FilterKey(FilterGroup.Decade), Localize.Key("Menu.Filters.Decades"))?.AssignIndex(rowIndex++);
            AddGroup(container, navGroup, new FilterKey(FilterGroup.VocalParts), Localize.Key("Menu.Filters.VocalParts.Name"))?.AssignIndex(rowIndex++);
            AddGroup(container, navGroup, new FilterKey(FilterGroup.Source), Localize.Key("Menu.Filters.Sources"))?.AssignIndex(rowIndex++);
            AddGroup(container, navGroup, new FilterKey(FilterGroup.Charter), Localize.Key("Menu.Filters.Charters"))?.AssignIndex(rowIndex++);

            var intensityContexts = GetIntensityFilterContexts();
            bool showIntensityContext = intensityContexts.Count > 1;
            foreach (var context in intensityContexts)
            {
                var label = BuildIntensityGroupLabel(context, showIntensityContext);
                AddGroup(container, navGroup, new FilterKey(FilterGroup.Intensity, context.ProfileId), label)
                    ?.AssignIndex(rowIndex++);
            }

            AddGroup(container, navGroup, new FilterKey(FilterGroup.Length), Localize.Key("Menu.Filters.Length.Name"))?.AssignIndex(rowIndex++);
            AddGroup(container, navGroup, new FilterKey(FilterGroup.VocalistGender), Localize.Key("Menu.Filters.VocalistGender.Name"))?.AssignIndex(rowIndex++);

            AddHeader(container, Localize.Key("Menu.Filters.ShowAnyOfHeader"));
            rowIndex = 0;
            AddGroup(container, navGroup, new FilterKey(FilterGroup.Playlist), Localize.Key("Menu.Filters.Playlists"))?.AssignIndex(rowIndex++);
        }

        private void AddHeader(Transform container, string text)
        {
            var prefab = _leftHeaderPrefab;
            if (prefab == null) return;

            var header = Instantiate(prefab, container);
            var tmp = header.GetComponentInChildren<TextMeshProUGUI>();
            if (tmp != null)
                tmp.text = text;
        }

        private FilterCategoryRow AddGroup(Transform container, NavigationGroup navGroup, FilterKey key, string label)
        {
            var prefab = _filterCategoryRowPrefab;
            if (prefab == null) return null;

            var row = Instantiate(prefab, container);

            string secondary = key.Group == FilterGroup.Genre ? Localize.Key("Menu.Filters.All") : string.Empty;

            row.Init(key, label, secondary);
            row.Clicked += OnCategoryClicked;
            navGroup.AddNavigatable(row);
            return row;
        }

        private static Instrument GetIntensityInstrumentForProfile(YargProfile profile)
        {
            if (profile == null)
                return Instrument.FiveFretGuitar;

            profile.EnsureValidInstrument();

            if (profile.CurrentInstrument == Instrument.PartyVocals &&
                PlayerContainer.GetPartyVocalsChartPreference() == PartyVocalsChartPreference.Solo)
            {
                return Instrument.Vocals;
            }

            return profile.GameMode == GameMode.EliteDrums
                ? Instrument.EliteDrums
                : profile.CurrentInstrument;
        }

        private static List<IntensityFilterContext> GetIntensityFilterContexts()
        {
            var players = PlayerContainer.Players.Where(player => !player.Profile.IsBot).ToList();
            if (players.Count == 0)
            {
                return new List<IntensityFilterContext>
                {
                    new(Guid.Empty, string.Empty, Instrument.FiveFretGuitar)
                };
            }

            var contexts = new List<IntensityFilterContext>(players.Count);
            var seenInstruments = new HashSet<Instrument>();
            foreach (var player in players)
            {
                var profile = player.Profile;
                var instrument = GetIntensityInstrumentForProfile(profile);
                if (!seenInstruments.Add(instrument)) continue;

                contexts.Add(new IntensityFilterContext(
                    profile.Id,
                    profile.Name,
                    instrument,
                    profile.GameMode));
            }

            return contexts;
        }

        private static string BuildIntensityGroupLabel(IntensityFilterContext context, bool showContext)
        {
            string baseLabel = Localize.Key("Menu.Filters.Intensities.Name");
            if (!showContext)
                return baseLabel;

            string profileName = string.IsNullOrWhiteSpace(context.ProfileName)
                ? Localize.Key(IntensityLabels.UnknownKey)
                : context.ProfileName;
            string instrumentName = context.GameMode switch
            {
                GameMode.EliteDrums => SortAttribute.AggregateDrums.ToLocalizedName(),
                GameMode.FourLaneDrums => Localize.Key("Menu.Filters.Intensities.FourLaneProDrums"),
                _ => context.Instrument.ToLocalizedName()
            };
            string contextLabel = $"({profileName} on {instrumentName})";

            return $"{baseLabel} {TextColorer.StyleString(contextLabel, MenuData.Colors.TrackDefaultSecondary, 400)}";
        }

        private static FiltersMenu GetMenuInstance()
        {
            var menu = Instance;
            if (menu == null)
            {
                var menus = Resources.FindObjectsOfTypeAll<FiltersMenu>();
                if (menus != null && menus.Length > 0)
                    menu = menus[0];
            }

            return menu;
        }

        public static void ResetIntensityFiltersForProfile(YargProfile profile)
        {
            if (profile == null) return;

            var menu = GetMenuInstance();
            if (menu == null) return;

            menu.ResetIntensityFilters(profile);
        }

        public static void RefreshActiveFilterPredicate()
        {
            var menu = GetMenuInstance();
            if (menu == null) return;

            menu.RestoreSavedFilters();
            menu.EnsureAllDefaults();
            ActiveFilterPredicate = menu.BuildFilterPredicate();
        }

        private void ResetIntensityFilters(YargProfile profile)
        {
            var instrument = GetIntensityInstrumentForProfile(profile);
            ResetIntensityFilters(profile.Id, instrument, profile.GameMode);
        }

        private void ResetIntensityFilters(Guid profileId, Instrument instrument, GameMode? gameMode = null)
        {
            var enabled = GetIntensityEnabled(profileId);
            enabled.Clear();
            foreach (var value in GetAllIntensitiesCached(instrument, gameMode))
                enabled[value] = true;

            var key = new FilterKey(FilterGroup.Intensity, profileId);
            _savedFilters[key] = new Dictionary<string, bool>(enabled, StringComparer.OrdinalIgnoreCase);

            ActiveFilterPredicate = BuildFilterPredicate();

            var library = FindFirstObjectByType<MusicLibraryMenu>();
            library?.RefreshAndReselect();
        }

        private Dictionary<string, bool> GetIntensityEnabled(Guid profileId)
        {
            if (!_intensityEnabledByProfile.TryGetValue(profileId, out var enabled))
            {
                enabled = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                _intensityEnabledByProfile[profileId] = enabled;
            }

            return enabled;
        }

        private BaseSettingVisual AddDropdown(Transform container, NavigationGroup navGroup, string label)
        {
            var prefab = _sortedByDropdownPrefab;
            if (prefab == null) return null;

            var row = Instantiate(prefab, container);
            SetupSortedByDropdown(row, label);

            var navigatable = row.GetComponent<BaseSettingNavigatable>();
            if (navigatable != null)
                navGroup.AddNavigatable(navigatable);

            return row.GetComponent<BaseSettingVisual>();
        }

        private BaseSettingVisual AddToggle(Transform container, NavigationGroup navGroup, string label,
            string settingName, ToggleSetting setting, Action<Toggle> assignToggle)
        {
            var prefab = _showRecommendationsTogglePrefab;
            if (prefab == null) return null;

            var row = Instantiate(prefab, container);
            SetupToggle(row, label, settingName, setting, assignToggle);

            var navigatable = row.GetComponent<BaseSettingNavigatable>();
            if (navigatable != null)
                navGroup.AddNavigatable(navigatable);

            return row.GetComponent<BaseSettingVisual>();
        }

        private void AddSelectDeselectButtons(Action selectAll, Action deselectAll)
        {
            if (_rightContainer == null) return;

            var prefab = GetSettingsButtonPrefab();
            if (prefab == null) return;

            var go = Instantiate(prefab, _rightContainer);
            var buttonRow = go.GetComponent<SettingsButton>();
            if (buttonRow == null) return;

            buttonRow.SetCustomButtons(new[]
            {
                new SettingsButton.CustomButton(Localize.Key("Menu.Filters.SelectAll"), selectAll),
                new SettingsButton.CustomButton(Localize.Key("Menu.Filters.DeselectAll"), deselectAll)
            });

            _rightNavGroup.AddNavigatable(buttonRow);
        }

        private void BuildOptions(
            FilterKey key,
            IReadOnlyList<string> values,
            Dictionary<string, bool> enabled,
            Dictionary<string, int> counts,
            Action updateSummary,
            Func<string, string> labelTransform = null,
            bool useDefaults = true)
        {
            if (_rightContainer == null || _filterEntryRowPrefab == null) return;

            if (useDefaults)
                EnsureDefaults(enabled, values);

            if (values.Count > 0)
                AddSelectDeselectButtons(
                    () => ApplyRightToggleState(key, enabled, true, updateSummary),
                    () => ApplyRightToggleState(key, enabled, false, updateSummary));

            int rowIndex = 0;
            foreach (string value in values)
            {
                var rowObject = Instantiate(_filterEntryRowPrefab, _rightContainer);
                var row = rowObject.GetComponent<FilterEntryRow>();
                if (row == null)
                {
                    Destroy(rowObject);
                    continue;
                }
                _rightNavGroup.AddNavigatable(row.gameObject);

                row.AssignIndex(rowIndex++);

                bool isOn = enabled[value];
                counts.TryGetValue(value, out int count);
                var labelText = labelTransform != null ? labelTransform(value) : value;

                row.Bind(
                    labelText: labelText,
                    numberText: Localize.KeyFormat("Menu.Filters.SongCount", count),
                    isOn: isOn
                );

                row.ToggleChanged += toggleValue =>
                {
                    enabled[value] = toggleValue;
                    SyncInstrumentalFilters(key, value, toggleValue);
                    updateSummary?.Invoke();
                    UpdateSyncedInstrumentalSummary(key);
                };
            }
        }

        private static GameObject GetSettingsButtonPrefab()
        {
            if (_settingsButtonPrefab == null)
            {
                _settingsButtonPrefab = Addressables
                    .LoadAssetAsync<GameObject>("SettingTab/Button")
                    .WaitForCompletion();
            }

            return _settingsButtonPrefab;
        }

        public void SetupSortedByDropdown(GameObject row, string label)
        {
            if (row == null)
                return;

            var visual = row.GetComponent<DropdownSettingVisual>();
            if (visual == null)
                return;

            if (_sortDropdownSetting == null)
            {
                _sortDropdownSetting = new FilterSortDropdownSetting(sort =>
                {
                    var library = FindFirstObjectByType<MusicLibrary.MusicLibraryMenu>();
                    if (library != null)
                    {
                        library.ChangeSort(sort);
                    }
                    else
                    {
                        if (sort == SortAttribute.LastPlayed)
                        {
                            return;
                        }

                        if (sort != SortAttribute.Playcount && sort != SortAttribute.Stars &&
                            sort != SortAttribute.Percentage && sort != SortAttribute.Score)
                            SettingsManager.Settings.PreviousLibrarySort = sort;

                        SettingsManager.Settings.LibrarySort = sort;
                    }
                });
            }

            _sortDropdownSetting.UpdateValues();

            var activeLibrary = FindFirstObjectByType<MusicLibrary.MusicLibraryMenu>();
            var currentSort = activeLibrary != null ? activeLibrary.CurrentSort : SettingsManager.Settings.LibrarySort;
            int index = FindSortIndex(_sortDropdownSetting.PossibleValues, currentSort);
            if (index >= 0)
                _sortDropdownSetting.SetValueWithoutNotify(_sortDropdownSetting.PossibleValues[index]);

            visual.AssignPresetSetting("Filters.SortBy", false, _sortDropdownSetting);
            SetSortedByLabel(row, label);
        }

        private static void SetupToggle(GameObject row, string label, string settingName,
            ToggleSetting setting, Action<Toggle> assignToggle)
        {
            if (row == null)
                return;

            var visual = row.GetComponent<ToggleSettingVisual>();
            if (visual == null)
                return;

            visual.AssignPresetSetting(settingName, false, setting);
            SetToggleLabel(row, label);
            assignToggle?.Invoke(row.GetComponentInChildren<Toggle>(true));
        }

        private static void SetSortedByLabel(GameObject row, string label)
        {
            if (string.IsNullOrEmpty(label))
                return;

            var dropdown = row.GetComponentInChildren<TMP_Dropdown>(true);
            var caption = dropdown != null ? dropdown.captionText : null;
            var item = dropdown != null ? dropdown.itemText : null;

            foreach (var tmp in row.GetComponentsInChildren<TextMeshProUGUI>(true))
            {
                if (tmp == null || tmp == caption || tmp == item)
                    continue;

                tmp.text = label;
                NormalizeSettingLabelIndent(tmp);
                break;
            }
        }

        private static void SetToggleLabel(GameObject row, string label)
        {
            if (string.IsNullOrEmpty(label))
                return;

            var tmp = row.GetComponentInChildren<TextMeshProUGUI>(true);
            if (tmp != null)
            {
                tmp.text = label;
                NormalizeSettingLabelIndent(tmp);
            }
        }

        private static void NormalizeSettingLabelIndent(TMP_Text label)
        {
            // Use the same inset mechanism as FilterCategoryRow so dropdown,
            // toggle, and category labels share an exact left edge.
            var margin = label.margin;
            margin.x = 25f;
            label.margin = margin;

            var position = label.rectTransform.anchoredPosition;
            position.x = 0f;
            label.rectTransform.anchoredPosition = position;
        }

        private static int FindSortIndex(IReadOnlyList<SortAttribute> values, SortAttribute sort)
        {
            for (int i = 0; i < values.Count; i++)
            {
                if (values[i] == sort)
                    return i;
            }

            return -1;
        }
#endregion

#region Navigation/Focus
        private void FocusLeft()
        {
            _focusSide = FocusSide.Left;
            _pendingHelpBarRefresh = true;

            // Remember right selection before clearing
            _lastRightIndex = _rightNavGroup.SelectedIndex;

            _rightNavGroup.ClearSelection();

            if (_leftNavGroup == null || _leftNavGroup.Count == 0) return;

            if (_lastLeftIndex.HasValue)
            {
                int index = Math.Min(_lastLeftIndex.Value, _leftNavGroup.Count - 1);
                _leftNavGroup.SelectAt(index, SelectionOrigin.Navigation);
            }
            else
            {
                _leftNavGroup.SelectFirst();
            }

            _leftNavGroup.PushNavGroupToStack();
            RefreshHelpBar();
        }

        private void FocusRight()
        {
            if (_rightNavGroup.Count == 0) return;

            _focusSide = FocusSide.Right;
            _pendingHelpBarRefresh = true;

            // Remember left selection before clearing
            _lastLeftIndex = _leftNavGroup?.SelectedIndex;

            _leftNavGroup?.ClearSelection();

            if (_rightNavGroup.SelectedIndex == null)
                _rightNavGroup.SelectFirst();

            _rightNavGroup.PushNavGroupToStack();

            if (_rightScrollRect != null)
                _rightScrollRect.verticalNormalizedPosition = 1f;

            RefreshHelpBar();
        }

        private void ToggleFocusedRight()
        {
            var selected = _rightNavGroup.SelectedBehaviour;
            if (selected == null) return;

            var row = selected.GetComponent<FilterEntryRow>();
            if (row?.Toggle != null)
                row.Toggle.isOn = !row.Toggle.isOn;
        }

        private void OnRightSelectionChanged(NavigatableBehaviour selected, SelectionOrigin origin)
        {
            _pendingHelpBarRefresh = true;
            RefreshHelpBar();
        }

        private void RefreshHelpBar()
        {
            if (_leftNavGroup?.SelectedBehaviour is BaseSettingNavigatable settingRow &&
                settingRow.IsFocused)
            {
                _pendingHelpBarRefresh = true;
                return;
            }

            var state = GetHelpBarState();
            if (state.Equals(_lastHelpBarState) && !_pendingHelpBarRefresh) return;

            _pendingHelpBarRefresh = false;
            _lastHelpBarState = state;

            var entries = new List<NavigationScheme.Entry>
            {
                new(MenuAction.Green, state.GreenKey, HandleConfirm),
                new(MenuAction.Red, "Menu.Common.Back", HandleBack, hide: !state.ShowRed),
                new(MenuAction.Yellow, "Menu.Filters.ResetAllFilters", _ => { },
                    holdSeconds: ResetAllFiltersHoldSeconds, onHoldHandler: _ => ResetAllFilters()),
                NavigationScheme.Entry.NavigateUp,
                NavigationScheme.Entry.NavigateDown
            };

            HelpBar.Instance.SetInfoFromScheme(new NavigationScheme(entries, true));
        }

        private FilterHelpBarState GetHelpBarState()
        {
            if (_focusSide == FocusSide.Right)
            {
                if (_rightNavGroup.SelectedBehaviour is SettingsButton)
                    return new FilterHelpBarState("Menu.Common.Confirm", true);

                return new FilterHelpBarState("Menu.Common.Toggle", true);
            }

            return new FilterHelpBarState("Menu.Common.Confirm", false);
        }
#endregion

#region Filter Application
        private static string NormalizeFilterKey(string text)
        {
            return StringTransformations.RemoveUnwantedWhitespace(
                StringTransformations.RemoveDiacritics(
                    RichTextUtils.StripRichTextTags(text)));
        }
        
        private const int FilterLabelWrapLimit = 40;

        private static string WrapFilterLabel(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return text;

            string plain = RichTextUtils.StripRichTextTags(text);
            if (plain.Length <= FilterLabelWrapLimit) return text;

            int breakVisibleIndex = FindBalancedWhitespaceIndex(plain, FilterLabelWrapLimit);
            if (breakVisibleIndex < 0)
                breakVisibleIndex = FilterLabelWrapLimit;

            return InsertLineBreakAtVisibleIndex(text, breakVisibleIndex);
        }

        private static int FindBalancedWhitespaceIndex(string text, int lineLimit)
        {
            int minimum = Math.Max(1, text.Length - lineLimit);
            int maximum = Math.Min(text.Length - 1, lineLimit);
            int target = text.Length / 2;
            int closest = -1;
            int closestDistance = int.MaxValue;

            for (int i = minimum; i <= maximum; i++)
            {
                if (char.IsWhiteSpace(text[i]))
                {
                    int distance = Math.Abs(i - target);
                    if (distance < closestDistance)
                    {
                        closest = i;
                        closestDistance = distance;
                    }
                }
            }

            return closest;
        }

        private static string InsertLineBreakAtVisibleIndex(string text, int visibleIndex)
        {
            int visibleCount = 0;
            bool inTag = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '<')
                    inTag = true;
                else if (c == '>' && inTag)
                {
                    inTag = false;
                    continue;
                }

                if (inTag)
                    continue;

                if (visibleCount == visibleIndex)
                {
                    if (char.IsWhiteSpace(c)) return text.Remove(i, 1).Insert(i, "\n");

                    return text.Insert(i, "\n");
                }

                visibleCount++;
            }

            return text;
        }

        private IEnumerable<FilterDef> GetFilterDefs()
        {
            yield return new FilterDef(
                new FilterKey(FilterGroup.Genre),
                GetAllGenresCached,
                () => GetCountsFromCollections(SongContainer.Genres, key => key.ToString()),
                _genreEnabled);

            yield return new FilterDef(
                new FilterKey(FilterGroup.Subgenre),
                GetAllSubgenresCached,
                () => GetCountsFromCollections(SongContainer.Subgenres, key => key.ToString()),
                _subgenreEnabled);

            yield return new FilterDef(
                new FilterKey(FilterGroup.Decade),
                GetAllDecadesCached,
                GetDecadeCounts,
                _decadeEnabled);

            yield return new FilterDef(
                new FilterKey(FilterGroup.VocalParts),
                GetAllVocalPartsCached,
                GetVocalPartsCounts,
                _vocalPartsEnabled);

            yield return new FilterDef(
                new FilterKey(FilterGroup.VocalistGender),
                GetAllVocalistGendersCached,
                GetVocalistGenderCounts,
                _vocalistGenderEnabled);

            yield return new FilterDef(
                new FilterKey(FilterGroup.Source),
                GetAllSourcesCached,
                () => GetCountsFromCollections(
                    SongContainer.Sources,
                    key => SongSources.SourceToGameName(key.ToString())),
                _sourceEnabled,
                WrapFilterLabel);

            yield return new FilterDef(
                new FilterKey(FilterGroup.Playlist),
                GetAllPlaylistsCached,
                GetPlaylistCounts,
                _playlistEnabled,
                WrapFilterLabel);

            yield return new FilterDef(
                new FilterKey(FilterGroup.Charter),
                GetAllChartersCached,
                () => GetCountsFromCollections(SongContainer.Charters, key => key.ToString()),
                _charterEnabled,
                WrapFilterLabel);

            foreach (var context in GetIntensityFilterContexts())
            {
                var instrument = context.Instrument;
                var gameMode = context.GameMode;
                yield return new FilterDef(
                    new FilterKey(FilterGroup.Intensity, context.ProfileId),
                    () => GetAllIntensitiesCached(instrument, gameMode),
                    () => GetIntensityCounts(instrument, gameMode),
                    GetIntensityEnabled(context.ProfileId),
                    intensityInstrument: instrument,
                    intensityGameMode: gameMode);
            }

            yield return new FilterDef(
                new FilterKey(FilterGroup.Length),
                GetAllLengthsCached,
                GetLengthCounts,
                _lengthEnabled);
        }

        private bool TryGetFilterDef(FilterKey key, out FilterDef def)
        {
            foreach (var candidate in GetFilterDefs())
            {
                if (candidate.Key == key)
                {
                    def = candidate;
                    return true;
                }
            }

            def = default;
            return false;
        }

        private void EnsureAllDefaults()
        {
            foreach (var def in GetFilterDefs())
            {
                if (def.Group == FilterGroup.Playlist)
                    EnsureDefaults(def.Enabled, def.GetValues(), defaultValue: false);
                else
                    EnsureDefaults(def.Enabled, def.GetValues());
            }
        }

        private void RestoreSavedFilters()
        {
            if (!_hasSavedFilters)
                LoadRememberedFilters();

            if (!_hasSavedFilters)
                return;

            foreach (var def in GetFilterDefs())
            {
                if (!_savedFilters.TryGetValue(def.Key, out var saved))
                    continue;

                def.Enabled.Clear();
                foreach (var kvp in saved)
                    def.Enabled[kvp.Key] = kvp.Value;
            }

            // Vocal Parts predates Vocalist Gender, so it is authoritative when
            // migrating remembered filters that may not contain the new group.
            var instrumental = GetInstrumentalLabel();
            if (_vocalPartsEnabled.TryGetValue(instrumental, out bool instrumentalEnabled))
                _vocalistGenderEnabled[instrumental] = instrumentalEnabled;
        }

        private void SaveFilters()
        {
            _savedFilters.Clear();
            foreach (var def in GetFilterDefs())
            {
                _savedFilters[def.Key] = new Dictionary<string, bool>(
                    def.Enabled,
                    StringComparer.OrdinalIgnoreCase);
            }

            _hasSavedFilters = true;
            StoreRememberedFilters();
        }

        private void UpdateAllSummaries()
        {
            foreach (var def in GetFilterDefs())
                UpdateSummary(def.Key, def.Enabled, def.GetValues());
        }

        private void BuildOptionsFor(FilterKey key)
        {
            if (!TryGetFilterDef(key, out var def)) return;

            var values = def.GetValues();
            var counts = def.GetCounts();
            bool useDefaults = def.Group != FilterGroup.Playlist;
            if (!useDefaults)
                EnsureDefaults(def.Enabled, values, defaultValue: false);
            BuildOptions(
                def.Key,
                values,
                def.Enabled,
                counts,
                () => UpdateSummary(def.Key, def.Enabled, def.GetValues()),
                def.LabelTransform);
        }

        private static bool TryGetSelectedSet(
            Dictionary<string, bool> enabled,
            IReadOnlyList<string> all,
            Func<string, string> normalize,
            out HashSet<string> selected,
            bool defaultValue = true,
            bool treatNoneAsNoFilter = false,
            bool treatAllAsNoFilter = true)
        {
            selected = null;

            if (all.Count == 0) return false;

            EnsureDefaults(enabled, all, defaultValue);

            if (enabled.Count == 0) return false;

            int selectedCount = enabled.Count(kvp => kvp.Value);
            if (treatNoneAsNoFilter && selectedCount == 0) return false;
            if (treatAllAsNoFilter && selectedCount == enabled.Count) return false; // no filter for this category

            selected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kvp in enabled)
            {
                if (kvp.Value)
                    selected.Add(normalize(kvp.Key));
            }
            return true;
        }

        private static IReadOnlyList<string> GetAllCached(
            ref IReadOnlyList<string> cache,
            ref int cacheRevision,
            Func<IReadOnlyList<string>> build)
        {
            if (cache != null && cacheRevision == SongContainer.LibraryRevision) return cache;

            cacheRevision = SongContainer.LibraryRevision;
            cache = build();
            return cache;
        }

        private static Dictionary<string, int> GetCountsFromCollections<TKey, TValue>(
            IEnumerable<KeyValuePair<TKey, TValue>> collection,
            Func<TKey, string> keySelector)
        {
            var dict = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (var kvp in collection)
            {
                string key = keySelector(kvp.Key);
                if (string.IsNullOrWhiteSpace(key))
                    continue;

                int count = 0;
                if (kvp.Value is System.Collections.ICollection c)
                    count = c.Count;

                dict.TryGetValue(key, out int existing);
                dict[key] = existing + count;
            }

            return dict;
        }

        private static void EnsureDefaults(Dictionary<string, bool> enabled, IReadOnlyList<string> values)
        {
            EnsureDefaults(enabled, values, defaultValue: true);
        }

        private static void EnsureDefaults(Dictionary<string, bool> enabled, IReadOnlyList<string> values, bool defaultValue)
        {
            foreach (var value in values)
            {
                if (!enabled.ContainsKey(value))
                    enabled[value] = defaultValue;
            }

            var set = new HashSet<string>(values, StringComparer.OrdinalIgnoreCase);
            foreach (var key in enabled.Keys.Where(k => !set.Contains(k)).ToList())
                enabled.Remove(key);
        }

        private void UpdateSummary(
            FilterKey key,
            Dictionary<string, bool> enabled,
            IReadOnlyList<string> values)
        {
            if (!_leftRows.TryGetValue(key, out var row)) return;

            int total = values.Count;
            int selected = enabled.Count(kvp => kvp.Value);

            string text;
            if (key.Group == FilterGroup.Playlist)
            {
                text = selected == 0
                    ? Localize.Key("Menu.Filters.None")
                    : Localize.KeyFormat("Menu.Filters.AnyOf", selected);
            }
            else
            {
                text =
                    selected == 0 ? Localize.Key("Menu.Filters.None") :
                    selected == total ? Localize.Key("Menu.Filters.All") :
                    Localize.KeyFormat("Menu.Filters.Selected", selected);
            }

            row.SetSecondaryText(text);
        }

        private Func<SongEntry, bool> BuildFilterPredicate()
        {
            var predicates = new List<Func<SongEntry, bool>>();

            if (SettingsManager.Settings.OnlyShowPlayableSongs.Value)
            {
                var playableSongs = SongContainer.GetSortedCategory(SortAttribute.Playable)
                    .SelectMany(category => category.Songs)
                    .ToHashSet();
                predicates.Add(playableSongs.Contains);
            }

            if (TryGetSelectedSet(_genreEnabled, GetAllGenresCached(), NormalizeFilterKey, out var genres))
                predicates.Add(entry => genres.Contains(entry.Genre.SearchStr));

            if (TryGetSelectedSet(_subgenreEnabled, GetAllSubgenresCached(), NormalizeFilterKey, out var subgenres))
                predicates.Add(entry => subgenres.Contains(MusicLibrary.SongSorting.GetSubgenreOrGenre(entry).SearchStr));

            if (TryGetSelectedSet(_decadeEnabled, GetAllDecadesCached(), NormalizeDecade, out var decades))
                predicates.Add(entry =>
                {
                    var decade = GetDecadeLabel(entry.YearAsNumber);
                    return decade != null && decades.Contains(decade.ToLowerInvariant());
                });

            if (TryGetSelectedSet(_sourceEnabled, GetAllSourcesCached(), NormalizeFilterKey, out var sources))
                predicates.Add(entry =>
                {
                    var display = SongSources.SourceToGameName(entry.Source);
                    var normalized = NormalizeFilterKey(display);
                    return sources.Contains(normalized);
                });

            if (TryGetSelectedSet(
                    _playlistEnabled,
                    GetAllPlaylistsCached(),
                    NormalizeFilterKey,
                    out var playlists,
                    defaultValue: false,
                    treatNoneAsNoFilter: true,
                    treatAllAsNoFilter: false))
            {
                var playlistHashes = BuildPlaylistHashSets();

                var selectedHashes = new HashSet<HashWrapper>();
                foreach (var selected in playlists)
                {
                    if (playlistHashes.TryGetValue(selected, out var set))
                        selectedHashes.UnionWith(set);
                }

                predicates.Add(entry =>
                    selectedHashes.Contains(entry.Hash));
            }

            if (TryGetSelectedSet(_charterEnabled, GetAllChartersCached(), NormalizeFilterKey, out var charters))
                predicates.Add(entry => charters.Contains(entry.Charter.SearchStr));

            if (TryGetSelectedSet(_vocalPartsEnabled, GetAllVocalPartsCached(), NormalizeFilterKey, out var vocalParts))
                predicates.Add(entry =>
                {
                    var label = GetVocalPartsLabel(entry.VocalsCount);
                    return label != null && vocalParts.Contains(NormalizeFilterKey(label));
                });

            if (TryGetSelectedSet(_vocalistGenderEnabled, GetAllVocalistGendersCached(), NormalizeFilterKey, out var vocalistGenders))
                predicates.Add(entry =>
                {
                    var label = GetVocalistGenderLabel(entry);
                    return label != null && vocalistGenders.Contains(NormalizeFilterKey(label));
                });

            if (TryGetSelectedSet(_lengthEnabled, GetAllLengthsCached(), NormalizeFilterKey, out var lengths))
                predicates.Add(entry =>
                {
                    var label = GetSongLengthLabel(entry.SongLengthMilliseconds);
                    return label != null && lengths.Contains(NormalizeFilterKey(label));
                });

            foreach (var def in GetFilterDefs())
            {
                if (def.Group != FilterGroup.Intensity) continue;

                var instrument = def.IntensityInstrument;
                var gameMode = def.IntensityGameMode;
                if (TryGetSelectedSet(def.Enabled, def.GetValues(), NormalizeFilterKey, out var intensities))
                    predicates.Add(entry =>
                    {
                        var label = GetIntensityLabel(entry, instrument, gameMode);
                        return label != null && intensities.Contains(NormalizeFilterKey(label));
                    });
            }

            if (predicates.Count == 0) return null;

            return entry => predicates.All(predicate => predicate(entry));
        }

        public void ResetAllFilters()
        {
            EnsureAllDefaults();
            SetAllFilters(true);
            SetShowAnyOfFilters(false);
            SettingsManager.Settings.OnlyShowPlayableSongs.Value = false;
            _onlyShowPlayableToggle?.SetIsOnWithoutNotify(false);
            UpdateAllSummaries();

            // If right panel is visible, update toggles there too
            if (_rightContainer != null)
            {
                bool? rightPanelDefault = null;
                if (_leftNavGroup?.SelectedBehaviour is FilterCategoryRow row)
                    rightPanelDefault = IsShowAnyOfGroup(row.Group) ? false : true;

                if (rightPanelDefault.HasValue)
                {
                    foreach (var rowEntry in _rightContainer.GetComponentsInChildren<FilterEntryRow>(true))
                        rowEntry.SetToggleIsOn(rightPanelDefault.Value);
                }
            }
        }

        private static void SetAll(Dictionary<string, bool> dict, bool value)
        {
            var keys = dict.Keys.ToList();
            foreach (var key in keys)
                dict[key] = value;
        }

        private void SetAllFilters(bool value)
        {
            foreach (var def in GetFilterDefs())
                SetAll(def.Enabled, value);
        }

        private void SetShowAnyOfFilters(bool value)
        {
            foreach (var def in GetFilterDefs())
            {
                if (IsShowAnyOfGroup(def.Group))
                    SetAll(def.Enabled, value);
            }
        }

        private static bool IsShowAnyOfGroup(FilterGroup group)
        {
            return group == FilterGroup.Playlist;
        }

        private void ApplyRightToggleState(FilterKey key, Dictionary<string, bool> dict, bool value, Action updateSummary)
        {
            SetAll(dict, value);
            SyncInstrumentalFilters(key, GetInstrumentalLabel(), value);
            updateSummary?.Invoke();
            UpdateSyncedInstrumentalSummary(key);

            if (_rightContainer == null) return;

            foreach (var row in _rightContainer.GetComponentsInChildren<FilterEntryRow>(true))
                row.SetToggleIsOn(value);
        }

        private static string GetInstrumentalLabel() =>
            Localize.Key("Menu.Filters.VocalParts.Instrumental");

        private void SyncInstrumentalFilters(FilterKey sourceKey, string value, bool enabled)
        {
            if (!string.Equals(value, GetInstrumentalLabel(), StringComparison.OrdinalIgnoreCase))
                return;

            var target = sourceKey.Group switch
            {
                FilterGroup.VocalParts => _vocalistGenderEnabled,
                FilterGroup.VocalistGender => _vocalPartsEnabled,
                _ => null
            };

            if (target != null)
                target[GetInstrumentalLabel()] = enabled;
        }

        private void UpdateSyncedInstrumentalSummary(FilterKey sourceKey)
        {
            if (sourceKey.Group == FilterGroup.VocalParts)
                UpdateSummary(new FilterKey(FilterGroup.VocalistGender), _vocalistGenderEnabled, GetAllVocalistGendersCached());
            else if (sourceKey.Group == FilterGroup.VocalistGender)
                UpdateSummary(new FilterKey(FilterGroup.VocalParts), _vocalPartsEnabled, GetAllVocalPartsCached());
        }

#endregion

#region Genres
        private static IReadOnlyList<string> GetAllGenresCached()
        {
            return GetAllCached(ref _cachedGenres, ref _cachedGenreRevision, () =>
                SongContainer.Genres.Keys
                    .Select(k => k.ToString()) // SortString -> string
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
                    .ToArray());
        }
        #endregion

#region Subgenres
        private static IReadOnlyList<string> GetAllSubgenresCached()
        {
            return GetAllCached(ref _cachedSubgenres, ref _cachedSubgenreRevision, () =>
                SongContainer.Subgenres.Keys
                    .Select(k => k.ToString()) // SortString -> string
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
                    .ToArray());
        }
#endregion

        #region Decades
        private static IReadOnlyList<string> GetAllDecadesCached()
        {
            return GetAllCached(ref _cachedDecades, ref _cachedDecadeRevision, () =>
                SongContainer.Songs
                    .Select(s => GetDecadeLabel(s.YearAsNumber))
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
                    .ToArray());
        }

        private static string NormalizeDecade(string text) =>
            string.IsNullOrEmpty(text) ? string.Empty : text.ToLowerInvariant();

        private static Dictionary<string, int> GetDecadeCounts()
        {
            var dict = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (var song in SongContainer.Songs)
            {
                var decade = GetDecadeLabel(song.YearAsNumber);
                if (string.IsNullOrWhiteSpace(decade))
                    continue;

                dict.TryGetValue(decade, out int count);
                dict[decade] = count + 1;
            }

            return dict;
        }
        private static string GetDecadeLabel(int year)
        {
            if (year < 1000 || year == int.MaxValue) return null; // invalid/unknown

            int decade = (year / 10) * 10;
            return $"The {decade}s";
        }
#endregion

#region Vocal Parts
        private static IReadOnlyList<string> GetAllVocalPartsCached()
        {
            return GetAllCached(ref _cachedVocalParts, ref _cachedVocalPartsRevision, () =>
            {
                var counts = new HashSet<int>();
                foreach (var song in SongContainer.Songs)
                {
                    int count = Math.Clamp(song.VocalsCount, 0, 3);
                    counts.Add(count);
                }

                var ordered = new List<string>(counts.Count);
                for (int i = 1; i <= 3; i++)
                {
                    if (counts.Contains(i))
                        ordered.Add(GetVocalPartsLabel(i));
                }

                if (counts.Contains(0))
                    ordered.Add(GetVocalPartsLabel(0));

                return ordered;
            });
        }

        private static Dictionary<string, int> GetVocalPartsCounts()
        {
            var dict = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (var song in SongContainer.Songs)
            {
                var label = GetVocalPartsLabel(song.VocalsCount);
                if (string.IsNullOrWhiteSpace(label))
                    continue;

                dict.TryGetValue(label, out int count);
                dict[label] = count + 1;
            }

            return dict;
        }
        private static string GetVocalPartsLabel(int vocalsCount)
        {
            return vocalsCount switch
            {
                >= 3 => Localize.Key("Menu.Filters.VocalParts.Trio"),
                2 => Localize.Key("Menu.Filters.VocalParts.Duet"),
                1 => Localize.Key("Menu.Filters.VocalParts.Solo"),
                0 => Localize.Key("Menu.Filters.VocalParts.Instrumental"),
                _ => null
            };
        }
#endregion

#region Vocalist Gender
        private static IReadOnlyList<string> GetAllVocalistGendersCached()
        {
            return GetAllCached(ref _cachedVocalistGenders, ref _cachedVocalistGenderRevision, () =>
            {
                var counts = GetVocalistGenderCounts();
                return VocalistGenderLabels
                    .Where(label => counts.TryGetValue(label, out int count) && count > 0)
                    .ToArray();
            });
        }

        private static Dictionary<string, int> GetVocalistGenderCounts()
        {
            var dict = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var song in SongContainer.Songs)
            {
                var label = GetVocalistGenderLabel(song);
                if (label == null)
                    continue;

                dict.TryGetValue(label, out int count);
                dict[label] = count + 1;
            }

            return dict;
        }

        private static IReadOnlyList<string> VocalistGenderLabels => new[]
        {
            Localize.Key("Menu.Filters.VocalistGender.Woman"),
            Localize.Key("Menu.Filters.VocalistGender.Man"),
            Localize.Key("Menu.Filters.VocalistGender.NonBinary"),
            Localize.Key("Menu.Filters.VocalistGender.Other"),
            Localize.Key("Menu.Filters.VocalistGender.Unspecified"),
            GetInstrumentalLabel(),
        };

        private static string GetVocalistGenderLabel(SongEntry song)
        {
            if (song.VocalsCount == 0)
                return GetInstrumentalLabel();

            return song.VocalGender switch
            {
                VocalGender.Female => Localize.Key("Menu.Filters.VocalistGender.Woman"),
                VocalGender.Male => Localize.Key("Menu.Filters.VocalistGender.Man"),
                VocalGender.Nonbinary => Localize.Key("Menu.Filters.VocalistGender.NonBinary"),
                VocalGender.Other => Localize.Key("Menu.Filters.VocalistGender.Other"),
                VocalGender.Unspecified => Localize.Key("Menu.Filters.VocalistGender.Unspecified"),
                _ => null
            };
        }
#endregion

#region Source
        private static IReadOnlyList<string> GetAllSourcesCached()
        {
            return GetAllCached(ref _cachedSources, ref _cachedSourceRevision, () =>
                SongContainer.Sources.Keys
                    .Select(k => SongSources.SourceToGameName(k.ToString()))
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(s => s, StringComparer.OrdinalIgnoreCase)
                    .ToArray());
        }
#endregion

#region Charter
        private static IReadOnlyList<string> GetAllChartersCached()
        {
            return GetAllCached(ref _cachedCharters, ref _cachedCharterRevision, () =>
                SongContainer.Charters.Keys
                    .Select(k => k.ToString()) // keep raw text (includes <color> tags)
                    .Where(s => !string.IsNullOrWhiteSpace(s))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(s => RichTextUtils.StripRichTextTags(s), StringComparer.OrdinalIgnoreCase)
                    .ThenBy(s => s, StringComparer.OrdinalIgnoreCase)
                    .ToArray());
        }
#endregion

#region Song Lengths
        private static IReadOnlyList<string> GetAllLengthsCached()
        {
            var labelMode = SettingsManager.Settings.SongLengthLabels.Value;
            if (_cachedLengths != null &&
                _cachedLengthRevision == SongContainer.LibraryRevision &&
                _cachedLengthLabelMode == labelMode)
            {
                return _cachedLengths;
            }

            _cachedLengthRevision = SongContainer.LibraryRevision;
            _cachedLengthLabelMode = labelMode;

            var counts = GetLengthCounts();
            var ordered = new List<string>(LengthLabels.Count);
            foreach (var label in LengthLabels)
            {
                if (counts.TryGetValue(label, out int count) && count > 0)
                    ordered.Add(label);
            }

            return _cachedLengths = ordered;
        }

        private static Dictionary<string, int> GetLengthCounts()
        {
            var dict = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            foreach (var song in SongContainer.Songs)
            {
                var label = GetSongLengthLabel(song.SongLengthMilliseconds);
                if (string.IsNullOrWhiteSpace(label))
                    continue;

                dict.TryGetValue(label, out int count);
                dict[label] = count + 1;
            }

            return dict;
        }

        private static readonly string[] LegacyLengthLabelKeys =
        {
            "Menu.Filters.Length.Short",
            "Menu.Filters.Length.Medium",
            "Menu.Filters.Length.Long",
            "Menu.Filters.Length.Epic",
        };

        private static readonly string[] RangeLengthLabels =
        {
            "00:00 - 02:00",
            "02:00 - 05:00",
            "05:00 - 10:00",
            "10:00 - 15:00",
            "15:00 - 20:00",
            "20:00+",
        };

        private static bool UseLegacyLengthLabels =>
            SettingsManager.Settings.SongLengthLabels.Value == SongLengthLabelMode.LegacyLabels;

        private static IReadOnlyList<string> LengthLabels =>
            UseLegacyLengthLabels ? GetLegacyLengthLabels() : RangeLengthLabels;

        private static IReadOnlyList<string> GetLegacyLengthLabels()
        {
            var labels = new string[LegacyLengthLabelKeys.Length];
            for (int i = 0; i < LegacyLengthLabelKeys.Length; i++)
            {
                labels[i] = Localize.Key(LegacyLengthLabelKeys[i]);
            }
            return labels;
        }

        private static string GetLegacyLengthLabel(int index)
        {
            return Localize.Key(LegacyLengthLabelKeys[index]);
        }

        private static string GetSongLengthLabel(long lengthMilliseconds)
        {
            if (UseLegacyLengthLabels)
            {
                return lengthMilliseconds switch
                {
                    < 180000 => GetLegacyLengthLabel(0),
                    < 300000 => GetLegacyLengthLabel(1),
                    < 420000 => GetLegacyLengthLabel(2),
                    _ => GetLegacyLengthLabel(3),
                };
            }

            return lengthMilliseconds switch
            {
                < 120000  => RangeLengthLabels[0],
                < 300000  => RangeLengthLabels[1],
                < 600000  => RangeLengthLabels[2],
                < 900000  => RangeLengthLabels[3],
                < 1200000 => RangeLengthLabels[4],
                _         => RangeLengthLabels[5],
            };
        }
#endregion

#region Intensities
        private static IReadOnlyList<string> GetAllIntensitiesCached(Instrument instrument, GameMode? gameMode = null)
        {
            if (_cachedIntensityRevision != SongContainer.LibraryRevision)
            {
                _cachedIntensityRevision = SongContainer.LibraryRevision;
                _cachedIntensities.Clear();
            }

            var cacheKey = (instrument, gameMode);
            if (_cachedIntensities.TryGetValue(cacheKey, out var cached))
                return cached;

            var built = BuildIntensityList(instrument, gameMode);
            _cachedIntensities[cacheKey] = built;
            return built;
        }

        private static IReadOnlyList<string> BuildIntensityList(Instrument instrument, GameMode? gameMode)
        {
            var counts = GetIntensityCounts(instrument, gameMode);
            var ordered = new List<string>(IntensityLabels.LabelCount + 2);
            var nonstandardIntensities = new SortedSet<int>();

            for (int i = 0; i < IntensityLabels.LabelCount; i++)
            {
                var label = IntensityLabels.GetLabelByIndex(i);
                if (counts.TryGetValue(label, out int count) && count > 0)
                    ordered.Add(label);
            }

            foreach (var song in SongContainer.Songs)
            {
                if (TryGetIntensity(song, instrument, gameMode, out int intensity) &&
                    (intensity < 0 || intensity >= IntensityLabels.LabelCount))
                {
                    nonstandardIntensities.Add(intensity);
                }
            }

            foreach (int intensity in nonstandardIntensities)
                ordered.Add(GetIntensityLabel(intensity));

            var noPartLabel = Localize.Key(IntensityLabels.NoPartKey);
            if (counts.TryGetValue(noPartLabel, out int noPartCount) && noPartCount > 0)
                ordered.Add(noPartLabel);

            return ordered;
        }

        private static Dictionary<string, int> GetIntensityCounts(Instrument instrument, GameMode? gameMode = null)
        {
            var dict = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            foreach (var song in SongContainer.Songs)
            {
                var label = GetIntensityLabel(song, instrument, gameMode);
                if (string.IsNullOrWhiteSpace(label))
                    continue;

                dict.TryGetValue(label, out int count);
                dict[label] = count + 1;
            }

            return dict;
        }

        private static string GetIntensityLabel(SongEntry entry, Instrument instrument, GameMode? gameMode = null)
        {
            return TryGetIntensity(entry, instrument, gameMode, out int intensity)
                ? GetIntensityLabel(intensity)
                : Localize.Key(IntensityLabels.NoPartKey);
        }

        private static bool TryGetIntensity(SongEntry entry, Instrument instrument, out int intensity)
        {
            return TryGetIntensity(entry, instrument, null, out intensity);
        }

        private static bool TryGetIntensity(SongEntry entry, Instrument instrument, GameMode? gameMode,
            out int intensity)
        {
            var drumInstruments = gameMode.HasValue
                ? MidiDrumkitHelper.GetInstruments(gameMode.Value)
                : null;
            if (drumInstruments != null)
            {
                var preferredInstrument = MidiDrumkitHelper.GetPreferredInstrumentForSong(entry, drumInstruments);
                if (!preferredInstrument.HasValue)
                {
                    intensity = default;
                    return false;
                }

                instrument = preferredInstrument.Value;
            }
            else if (instrument == Instrument.EliteDrums)
            {
                var preferredInstrument = MidiDrumkitHelper.GetPreferredInstrumentForSong(entry);
                if (!preferredInstrument.HasValue)
                {
                    intensity = default;
                    return false;
                }

                instrument = preferredInstrument.Value;
            }

            if (instrument == Instrument.PartyVocals)
            {
                if (!VocalChartSelector.TryResolve(entry, VocalChartSelection.Harmonies, out var selection))
                {
                    intensity = default;
                    return false;
                }

                instrument = selection.ToSourceInstrument();
            }

            if (!entry.HasInstrument(instrument))
            {
                intensity = default;
                return false;
            }

            var part = entry[instrument];
            intensity = part.Intensity;
            return part.IsActive();
        }

        private static string GetIntensityLabelByIndex(int index)
        {
            return IntensityLabels.GetLabelByIndex(index);
        }

        public static string GetStandardIntensityLabel(int intensity)
        {
            return intensity >= 0 && intensity < IntensityLabels.LabelCount
                ? GetIntensityLabelByIndex(intensity)
                : null;
        }

        public static string GetIntensityLabel(int intensity)
        {
            if (intensity < 0)
                return Localize.Key(IntensityLabels.UnknownKey);

            return GetStandardIntensityLabel(intensity) ??
                Localize.KeyFormat("Menu.MusicLibrary.Sort.Intensity", intensity);
        }
#endregion

#region Playlists
        private static IReadOnlyList<string> GetAllPlaylistsCached()
        {
            int signature = BuildPlaylistSignature();
            if (_cachedPlaylists != null && _cachedPlaylistSignature == signature)
                return _cachedPlaylists;

            _cachedPlaylistSignature = signature;
            _cachedPlaylists = BuildPlaylistList();
            return _cachedPlaylists;
        }

        private static IReadOnlyList<string> BuildPlaylistList()
        {
            var counts = GetPlaylistCounts();
            var list = new List<string>();
            var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            void TryAdd(string name)
            {
                if (string.IsNullOrWhiteSpace(name))
                    return;

                if (!counts.TryGetValue(name, out int count) || count <= 0)
                    return;

                if (added.Add(name))
                    list.Add(name);
            }

            var favorites = PlaylistContainer.FavoritesPlaylist;
            if (favorites != null)
                TryAdd(favorites.Name);

            foreach (var playlist in PlaylistContainer.Playlists)
            {
                if (playlist == null) continue;
                TryAdd(playlist.Name);
            }

            return list;
        }

        private static Dictionary<string, int> GetPlaylistCounts()
        {
            int signature = BuildPlaylistSignature();
            if (_cachedPlaylistCounts != null && _cachedPlaylistCountsSignature == signature)
                return _cachedPlaylistCounts;

            _cachedPlaylistCountsSignature = signature;

            var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

            void AddPlaylistCounts(Playlist playlist)
            {
                if (playlist == null || string.IsNullOrWhiteSpace(playlist.Name))
                    return;

                int count = 0;
                foreach (var hash in playlist.SongHashes)
                {
                    if (SongContainer.SongsByHash.TryGetValue(hash, out _))
                        count++;
                }

                if (count > 0)
                {
                    counts.TryGetValue(playlist.Name, out int existing);
                    counts[playlist.Name] = existing + count;
                }
            }

            AddPlaylistCounts(PlaylistContainer.FavoritesPlaylist);
            foreach (var playlist in PlaylistContainer.Playlists)
                AddPlaylistCounts(playlist);

            _cachedPlaylistCounts = counts;
            return counts;
        }

        private static Dictionary<string, HashSet<HashWrapper>> BuildPlaylistHashSets()
        {
            var playlistHashesLocal = new Dictionary<string, HashSet<HashWrapper>>(StringComparer.OrdinalIgnoreCase);

            void AddPlaylist(Playlist playlist)
            {
                if (playlist == null || string.IsNullOrWhiteSpace(playlist.Name))
                    return;

                var key = NormalizeFilterKey(playlist.Name);
                if (!playlistHashesLocal.TryGetValue(key, out var set))
                {
                    set = new HashSet<HashWrapper>();
                    playlistHashesLocal[key] = set;
                }

                foreach (var hash in playlist.SongHashes)
                {
                    set.Add(hash);
                }
            }

            AddPlaylist(PlaylistContainer.FavoritesPlaylist);
            foreach (var playlist in PlaylistContainer.Playlists)
                AddPlaylist(playlist);

            return playlistHashesLocal;
        }

        private static int BuildPlaylistSignature()
        {
            unchecked
            {
                int hash = 17;
                hash = (hash * 31) + SongContainer.LibraryRevision;

                void MixString(string value)
                {
                    hash = (hash * 31) + StringComparer.OrdinalIgnoreCase.GetHashCode(value ?? string.Empty);
                }

                void MixPlaylist(Playlist playlist)
                {
                    if (playlist == null) return;

                    MixString(playlist.Name);
                    hash = (hash * 31) + playlist.SongHashes.Count;

                    foreach (var songHash in playlist.SongHashes)
                        hash = (hash * 31) + songHash.GetHashCode();
                }

                MixPlaylist(PlaylistContainer.FavoritesPlaylist);
                foreach (var playlist in PlaylistContainer.Playlists)
                    MixPlaylist(playlist);

                return hash;
            }
        }
#endregion

        private void OnDisable()
        {
            if (!_ready) return;

            OpenStateChanged?.Invoke(false);

            bool showRecommendationsChanged = _showRecommendationsOnOpen !=
                SettingsManager.Settings.ShowRecommendedSongs.Value;
            bool onlyShowPlayableChanged = _onlyShowPlayableOnOpen !=
                SettingsManager.Settings.OnlyShowPlayableSongs.Value;
            // Must check before SaveFilters() so we don't overwrite the previous state
            // otherwise filter changes won't trigger a library refresh
            bool filtersChanged = HaveFiltersChanged();
            SaveFilters();
            ActiveFilterPredicate = BuildFilterPredicate();

            // Remove the Filters scheme before refreshing the library. Refreshing first can
            // push a library scheme above this one, causing this pop to remove the wrong scheme
            // and leave controller input bound to the now-hidden Filters menu.
            Navigator.Instance.PopScheme();

            var library = FindFirstObjectByType<MusicLibrary.MusicLibraryMenu>();
            if (library != null)
            {
                bool refreshLibrary = filtersChanged || showRecommendationsChanged || onlyShowPlayableChanged;
                library.RestoreAfterFilters(refreshLibrary);
            }

            _leftNavGroup.SelectionChanged -= OnSelectionChanged;
            _rightNavGroup.SelectionChanged -= OnRightSelectionChanged;

            // Filters is an overlay, so the underlying menu normally remains active.
            // Avoid toggling it off and back on, which exposes the shared background
            // for a frame while this overlay is closing.
            MenuManager.Instance.ReactivateCurrentMenu(false);
        }

        private bool HaveFiltersChanged()
        {
            if (!_hasSavedFilters)
                return false;

            foreach (var def in GetFilterDefs())
            {
                EnsureDefaults(def.Enabled, def.GetValues());
                if (!_savedFilters.TryGetValue(def.Key, out var saved))
                    return true;

                if (def.Enabled.Count != saved.Count)
                    return true;

                foreach (var kvp in def.Enabled)
                {
                    if (!saved.TryGetValue(kvp.Key, out bool savedValue) || savedValue != kvp.Value)
                        return true;
                }
            }

            return false;
        }
    }
}
