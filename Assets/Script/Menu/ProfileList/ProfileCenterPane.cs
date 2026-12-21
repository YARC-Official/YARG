using Cysharp.Threading.Tasks;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Assets.Script.Helpers;
using YARG.Core;
using YARG.Core.Game;
using YARG.Helpers.Extensions;
using YARG.Localization;
using YARG.Menu.Data;
using YARG.Menu.Filters;
using YARG.Menu.Persistent;
using YARG.Menu.Tooltips;
using YARG.Player;
using YARG.Scores;
using YARG.Settings.Customization;

namespace YARG.Menu.ProfileList
{
    public class ProfileCenterPane : MonoBehaviour
    {
        [SerializeField]
        private GameObject _contents;
        [SerializeField]
        private RectTransform _profileActionsRow;
        [SerializeField]
        private ColoredButton _profileActionButtonPrefab;
        [SerializeField]
        private Sprite _trashIcon;
        [SerializeField]
        private Sprite _pencilIcon;
        [SerializeField]
        private Sprite _upIcon;
        [SerializeField]
        private Sprite _downIcon;
        [SerializeField]
        private RectTransform _controllersHeaderSlot;
        [SerializeField]
        private RectTransform _settingsHeaderPrefab;

        [Space]
        [SerializeField]
        private GameObject _sidebarContent;
        [SerializeField]
        private TMP_Dropdown _gameModeDropdown;
        [SerializeField]
        private GameObject _controllersList;
        [SerializeField]
        private TextMeshProUGUI _noControllersText;
        [SerializeField]
        private GameObject _microphonesList;
        [SerializeField]
        private TextMeshProUGUI _noMicrophonesText;
        [SerializeField]
        private TMP_InputField _noteSpeedField;
        [SerializeField]
        private TMP_InputField _highwayLengthField;
        [SerializeField]
        private TMP_InputField _inputCalibrationField;
        [SerializeField]
        private Toggle _leftyFlipToggle;
        [SerializeField]
        private Toggle _canControlMenusToggle;
        [SerializeField]
        private Toggle _canControlOvershellToggle;
        [SerializeField]
        private Toggle _rangeDisabledToggle;
        [SerializeField]
        private TMP_Dropdown _openLaneDisplayTypeDropdown;
        [SerializeField]
        private Toggle _useCymbalModelsToggle;
        [SerializeField]
        private Toggle _proKeysChordNamesToggle;
        [SerializeField]
        private TMP_Dropdown _starPowerActivationTypeDropdown;
        [SerializeField]
        private TMP_Dropdown _engineDropdown;
        [SerializeField]
        private TMP_Dropdown _themeDropdown;
        [SerializeField]
        private TMP_Dropdown _colorProfileDropdown;
        [SerializeField]
        private TMP_Dropdown _cameraPresetDropdown;
        [SerializeField]
        private TMP_Dropdown _highwayPresetDropdown;
        [SerializeField]
        private TMP_Dropdown _rockMeterPresetDropdown;
        [SerializeField]
        private TMP_Dropdown _borderColorDropdown;
        [SerializeField]
        private Sprite _borderColorSwatch;

        [Space]
        [SerializeField]
        private ProfilesMenu _profileListMenu;
        public ProfilesMenu ProfileMenu => _profileListMenu;

        [Space]
        [SerializeField]
        private ControllerEntryView _controllerEntryViewPrefab;
        [SerializeField]
        private MicrophoneEntryView _microphoneEntryViewPrefab;

        private GameObject _removePictureButton;
        private GameObject _changePictureButton;

        [Space]
        [SerializeField]
        private GameObject _connectGroup;
        [SerializeField]
        private ColoredButton _connectButton;
        [SerializeField]
        private GameObject _disconnectGroup;
        private Button _moveUpButton;
        private Button _moveDownButton;

        private ProfileView _profileView;
        public YargProfile Profile { get; private set; }
        internal GameObject ConnectActions => _connectGroup;
        internal GameObject DisconnectActions => _disconnectGroup;

        private readonly List<GameMode> _gameModesByIndex = new();
        private readonly List<OpenLaneDisplayType> _openLaneDisplayTypesByIndex = new();
        private readonly List<StarPowerActivationType> _starPowerActivationTypesByIndex = new();

        private List<Guid> _enginePresetsByIndex;
        private List<Guid> _colorProfilesByIndex;
        private List<Guid> _cameraPresetsByIndex;
        private List<Guid> _themesByIndex;
        private List<Guid> _highwayPresetsByIndex;
        private List<Guid> _rockmeterPresetsByIndex;

        private void Awake()
        {
            var connectionRow = (RectTransform) _disconnectGroup.transform;

            const string listTooltip = "Profiles.List.";
            const string tooltipTitle = "Menu.ProfileList.Tooltip.Profiles.List.";
            _moveUpButton = CreateProfileAction(connectionRow, tooltipTitle + "MoveUp.Title", MoveUp, 24, 160,
                icon: _upIcon, tooltip: listTooltip + "MoveUp").GetComponentInChildren<Button>(true);
            _moveDownButton = CreateProfileAction(connectionRow, tooltipTitle + "MoveDown.Title", MoveDown, 194, 170,
                icon: _downIcon, tooltip: listTooltip + "MoveDown").GetComponentInChildren<Button>(true);
            CreateProfileAction(connectionRow, "Menu.ProfileList.DisconnectProfile", Disconnect, -24, 170,
                destructive: true, tooltip: listTooltip + "Disconnect");

            _changePictureButton = CreateProfileAction(_profileActionsRow, "Menu.ProfileList.ChangeProfilePicture",
                EditProfilePicture, 24, 250, icon: _pencilIcon).gameObject;
            _removePictureButton = CreateProfileAction(_profileActionsRow, "Menu.ProfileList.RemoveProfilePicture",
                DeleteProfilePicture, 284, 250, icon: _trashIcon, destructive: true).gameObject;
            CreateProfileAction(_profileActionsRow, "Menu.ProfileList.RenameProfile", RenameProfile, -24, 210,
                icon: _pencilIcon);
            CreateControllersHeader();

            // Setup dropdown items
            _gameModeDropdown.options.Clear();
            foreach (var gameMode in ProfileSettingsCatalog.GAME_MODES)
            {
                _gameModesByIndex.Add(gameMode);

                // Create the dropdown option
                _gameModeDropdown.options.Add(new(gameMode.ToLocalizedName()));
            }


        }

        private void OnEnable()
        {
            // These things can change, so do it every time it's enabled.

            PopulateDropdownOptions();
        }

        private void PopulateDropdownOptions()
        {
            // Setup preset dropdowns
            _enginePresetsByIndex =
                CustomContentManager.EnginePresets.AddOptionsToDropdown(_engineDropdown)
                    .Select(i => i.Id).ToList();
            _themesByIndex =
                CustomContentManager.ThemePresets.AddOptionsToDropdown(_themeDropdown)
                    .Select(i => i.Id).ToList();
            _colorProfilesByIndex =
                CustomContentManager.ColorProfiles.AddOptionsToDropdown(_colorProfileDropdown)
                    .Select(i => i.Id).ToList();
            _cameraPresetsByIndex =
                CustomContentManager.CameraSettings.AddOptionsToDropdown(_cameraPresetDropdown)
                    .Select(i => i.Id).ToList();
            _highwayPresetsByIndex =
                CustomContentManager.HighwayPresets.AddOptionsToDropdown(_highwayPresetDropdown)
                    .Select(i => i.Id).ToList();
            _rockmeterPresetsByIndex =
                CustomContentManager.RockMeterPresets.AddOptionsToDropdown(_rockMeterPresetDropdown)
                    .Select(i => i.Id).ToList();

            // Set drum star power activation type
            _starPowerActivationTypeDropdown.options.Clear();
            foreach (var starPowerActivationType in ProfileSettingsCatalog.STAR_POWER_ACTIVATION_TYPES)
            {
                _starPowerActivationTypesByIndex.Add(starPowerActivationType);
                _starPowerActivationTypeDropdown.options.Add(new(starPowerActivationType.ToLocalizedName()));
            }

            _openLaneDisplayTypeDropdown.options.Clear();
            foreach (var openLaneDisplayType in ProfileSettingsCatalog.OPEN_LANE_DISPLAY_TYPES)
            {
                _openLaneDisplayTypesByIndex.Add(openLaneDisplayType);
                _openLaneDisplayTypeDropdown.options.Add(new(openLaneDisplayType.ToLocalizedName()));
            }

            _borderColorDropdown.options.Clear();
            for (int choice = 0; choice < ProfileBorderColors.ChoiceCount; choice++)
            {
                _borderColorDropdown.options.Add(new(
                    text: ProfileBorderColors.GetLabel(choice),
                    image: _borderColorSwatch,
                    color: ProfileBorderColors.GetColor(choice)));
            }
        }

        private void RemoveUnusedDropdownOptions(YargProfile profile)
        {
            for (int i = _enginePresetsByIndex.Count - 1; i >= 0; i--)
            {
                if (!ProfileSettingsCatalog.IsEngineAllowed(profile.GameMode, _enginePresetsByIndex[i]))
                {
                    _engineDropdown.options.RemoveAt(i);
                    _enginePresetsByIndex.RemoveAt(i);
                }
            }
        }

        public void UpdateCenterPane(YargProfile profile, ProfileView profileView)
        {
            Profile = profile;
            _profileView = profileView;

            if (!PlayerContainer.IsProfileTaken(Profile))
            {
                _contents.SetActive(false);
                ShowProfileActions(connected: false, unloaded: false);
                return;
            }

            ShowProfileActions(connected: true, unloaded: false);
            PopulateDropdownOptions();
            RemoveUnusedDropdownOptions(profile);

            _contents.SetActive(true);

            // Display the profile's options
            _profileName.text = Profile.Name;
            _gameModeDropdown.SetValueWithoutNotify(_gameModesByIndex.IndexOf(profile.GameMode));
            _starPowerActivationTypeDropdown.value = _starPowerActivationTypesByIndex
                .IndexOf(profile.StarPowerActivationType);
            _noteSpeedField.text = profile.NoteSpeed.ToString(ProfileSettingsCatalog.NUMBER_FORMAT, CultureInfo.CurrentCulture);
            _highwayLengthField.text = profile.HighwayLength.ToString(ProfileSettingsCatalog.NUMBER_FORMAT, CultureInfo.CurrentCulture);
            _inputCalibrationField.text = Profile.InputCalibrationMilliseconds.ToString();
            _leftyFlipToggle.isOn = profile.LeftyFlip;
            _canControlMenusToggle.isOn = profile.CanControlMenus;
            _canControlOvershellToggle.isOn = profile.CanControlOvershell;
            _rangeDisabledToggle.isOn = profile.RangeEnabled;
            _openLaneDisplayTypeDropdown.value = _openLaneDisplayTypesByIndex.IndexOf(profile.OpenLaneDisplayType);
            _useCymbalModelsToggle.isOn = profile.UseCymbalModels;
            _proKeysChordNamesToggle.isOn = profile.ProKeysChordNames;
            RefreshControllers();
            RefreshMicrophones();

            // Update preset dropdowns
            _engineDropdown.SetValueWithoutNotify(
                _enginePresetsByIndex.IndexOf(profile.EnginePreset));
            _themeDropdown.SetValueWithoutNotify(
                _themesByIndex.IndexOf(profile.ThemePreset));
            _colorProfileDropdown.SetValueWithoutNotify(
                _colorProfilesByIndex.IndexOf(profile.ColorProfile));
            _cameraPresetDropdown.SetValueWithoutNotify(
                _cameraPresetsByIndex.IndexOf(profile.CameraPreset));
            _highwayPresetDropdown.SetValueWithoutNotify(
                _highwayPresetsByIndex.IndexOf(profile.HighwayPreset));
            _openLaneDisplayTypeDropdown.SetValueWithoutNotify(
                _openLaneDisplayTypesByIndex.IndexOf(profile.OpenLaneDisplayType));
            _starPowerActivationTypeDropdown.SetValueWithoutNotify(
                _starPowerActivationTypesByIndex.IndexOf(profile.StarPowerActivationType));
            _rockMeterPresetDropdown.SetValueWithoutNotify(
                _rockmeterPresetsByIndex.IndexOf(profile.RockMeterPreset));
            _borderColorDropdown.SetValueWithoutNotify(ProfileBorderColors.GetChoice(profile.Id));


            // Not all game modes support all engine presets.
            // If the current engine doesn't exist for the selected instrument, the above _engineDropdown
            // will be silently set to index 0, but the engine itself will not have been set, so we need
            // to explicitly set it.
            ChangeEngine();

            _removePictureButton.SetActive(!profile.IsBot && profile.Avatar != null);
            _changePictureButton.SetActive(!profile.IsBot);
            _controllersList.SetActive(!profile.IsBot);
            _microphonesList.SetActive(!profile.IsBot && Profile.GameMode is (GameMode.Vocals or GameMode.PartyVocals));

            EnableSettingsForGameMode();
        }

        private void EnableSettingsForGameMode()
        {
            var possibleSettings = Profile.GameMode.PossibleProfileSettings();

            for (var i = 0; i < _sidebarContent.transform.childCount; i++)
            {
                // Disable if the child's gameObject.name is not found in possibleSettings
                var child = _sidebarContent.transform.GetChild(i);
                if (child == _disconnectGroup.transform || child == _profileActionsRow || child == _controllersHeaderSlot)
                {
                    continue;
                }

#nullable enable
                (string setting, string? overrideText)? settingInfo = null;
#nullable disable

                foreach (var possibleSetting in possibleSettings)
                {
                    if (possibleSetting.setting == child.gameObject.name)
                    {
                        settingInfo = possibleSetting;
                        break;
                    }
                }

                if (settingInfo is null)
                {
                    child.gameObject.SetActive(false);
                }
                else if (Profile.IsBot && ProfileSettingsCatalog.BOT_IRRELEVANT_SETTINGS.Contains(settingInfo.Value.setting))
                {
                    child.gameObject.SetActive(false);
                }
                else
                {
                    child.gameObject.SetActive(true);
                    if (settingInfo.Value.overrideText is not null)
                    {
                        child.gameObject.transform.Find("Option Name").GetComponent<TextMeshProUGUI>().text = settingInfo.Value.overrideText;
                    }
                }
            }
            _controllersHeaderSlot.gameObject.SetActive(
                _controllersList.activeSelf && _controllersList.transform.parent.gameObject.activeSelf);
            RefreshRowBackgrounds();
        }

        public void ShowUnloadedProfile(ProfileView profileView)
        {
            Profile = null;
            _profileView = profileView;
            _contents.SetActive(false);
            ShowProfileActions(connected: false, unloaded: true);
        }

        private void ShowProfileActions(bool connected, bool unloaded)
        {
            if (_connectButton.isActiveAndEnabled && (connected || unloaded))
            {
                _connectButton.EnableButton();
            }

            _disconnectGroup.SetActive(connected);
            _connectGroup.SetActive(!connected);
            _connectButton.gameObject.SetActive(!unloaded);

            if (connected)
            {
                var player = PlayerContainer.GetPlayerFromProfile(Profile);
                int index = PlayerContainer.GetPlayerIndex(player);
                _moveUpButton.interactable = index > 0;
                _moveDownButton.interactable = index < PlayerContainer.Players.Count - 1;
            }
            else if (!unloaded)
            {
                if (_profileView.CanConnect)
                    _connectButton.EnableButton();
                else
                    _connectButton.DisableButton();
            }

            if (!connected)
            {
                RefreshRowBackgrounds();
            }
        }

        public void ConnectButtonAction() => _profileView?.ConnectButtonAction();
        public void Disconnect() => _profileView?.Disconnect();
        public void MoveUp() => _profileView?.MoveUp();
        public void MoveDown() => _profileView?.MoveDown();
        public void RemoveProfile() => _profileView?.RemoveProfile();

        public void HideContents()
        {
            _contents.SetActive(false);
            if (_connectButton.isActiveAndEnabled)
            {
                _connectButton.EnableButton();
            }
            _connectGroup.SetActive(false);
            _disconnectGroup.SetActive(false);
        }

        private void CreateControllersHeader()
        {
            var header = Instantiate(_settingsHeaderPrefab, _controllersHeaderSlot);
            header.anchorMin = Vector2.zero;
            header.anchorMax = Vector2.one;
            var padding = _sidebarContent.GetComponent<VerticalLayoutGroup>().padding;
            header.offsetMin = new Vector2(-padding.left, 0);
            header.offsetMax = new Vector2(padding.right, 0);
            header.GetComponentInChildren<TMP_Text>().text = Localize.Key("Menu.ProfileList.ControllersHeading");

            var addButton = CreateProfileAction(header, "Menu.ProfileList.AddNewController", AddController, -24, 240);
            addButton.Text.text = "+  " + addButton.Text.text;
            addButton.SetBackgroundAndTextColor(MenuData.Colors.ConfirmButton);
            var pill = (RectTransform) addButton.GetComponentInChildren<Button>(true).transform;
            pill.sizeDelta = new Vector2(pill.sizeDelta.x, 34);
        }

        internal void RefreshRowBackgrounds()
        {
            int index = 0;
            var content = _connectGroup.activeSelf ? _connectGroup : _sidebarContent;
            foreach (var background in content.GetComponentsInChildren<SettingRowBackground>())
            {
                background.AssignIndex(index++);
            }
        }

        private ColoredButton CreateProfileAction(RectTransform row, string key, UnityEngine.Events.UnityAction action,
            float x, float width, Sprite icon = null, bool destructive = false, string tooltip = null)
        {
            var button = Instantiate(_profileActionButtonPrefab, row);
            button.name = key;
            button.Text.text = Localize.Key(key);
            button.Text.fontSize = 20;
            var colors = MenuData.Colors;
            button.SetBackgroundAndTextColor(destructive ? colors.CancelButton : colors.BrightButton);
            button.Text.color = destructive ? colors.BrightText : colors.DarkText;
            button.OnClick.AddListener(action);

            var rect = (RectTransform) button.transform;
            float side = x < 0 ? 1 : 0;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(side, 0.5f);
            rect.anchoredPosition = new Vector2(x, 0);
            rect.sizeDelta = new Vector2(width, 50);

            if (tooltip != null)
            {
                button.GetComponentInChildren<Button>(true).gameObject.AddComponent<TooltipTrigger>()
                    .SetLocalizationKey(tooltip);
            }

            if (icon != null)
            {
                var label = button.Text.rectTransform;
                label.offsetMin += new Vector2(26, 0);
                var image = new GameObject("Icon", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
                image.transform.SetParent(label.parent, false);
                image.sprite = icon;
                image.color = button.Text.color;
                image.raycastTarget = false;
                image.preserveAspect = true;
                image.rectTransform.anchorMin = image.rectTransform.anchorMax = new Vector2(0, 0.5f);
                image.rectTransform.anchoredPosition = new Vector2(24, 0);
                image.rectTransform.sizeDelta = new Vector2(20, 20);
            }

            return button;
        }

        private void RenameProfile()
        {
            var profile = Profile;
            var view = _profileView;
            DialogManager.Instance.ShowRenameDialog(Localize.Key("Menu.ProfileList.RenameProfile"), value =>
            {
                profile.Name = value.Replace("\r", "").Replace("\n", "");
                ScoreContainer.RecordPlayerInfo(profile.Id, profile.Name);
                if (view != null)
                {
                    view.UpdateDisplay(profile);
                }
            }, profile.Name, characterLimit: 32);
        }

        public void EditProfilePicture()
        {
            PlayerContainer.SelectAvatar(Profile, () =>
            {
                _profileView.UpdateDisplay(Profile);
                UpdateCenterPane(Profile, _profileView);
            });
        }

        public void DeleteProfilePicture()
        {
            PlayerContainer.RemoveAvatar(Profile);

            _profileView.UpdateDisplay(Profile);
            UpdateCenterPane(Profile, _profileView);
        }

        public async void AddController()
        {
            await _profileView.PromptAddController();
            UpdateCenterPane(Profile, _profileView);

            var player = PlayerContainer.GetPlayerFromProfile(Profile);
            player.EnableInputs();
        }

        public async void AddMicrophone()
        {
            await _profileView.PromptAddMicrophone();
            UpdateCenterPane(Profile, _profileView);
        }

        public void RefreshControllers()
        {
            var player = PlayerContainer.GetPlayerFromProfile(Profile);
            if (player is null)
            {
                return;
            }

            var openControllers = _controllersList.GetComponentsInChildren<ControllerEntryView>()
                .Where(e => e.DrawerOpen)
                .Select(e => e.Controller)
                .ToHashSet();

            ClearDeviceRows(_controllersList.transform);
            foreach (var controller in player.DeviceInfo.Controllers)
            {
                var entry = Instantiate(_controllerEntryViewPrefab, _controllersList.transform);
                entry.Init(Profile, _profileView, this, controller, drawerOpen: openControllers.Contains(controller));
            }

            _noControllersText.gameObject.SetActive(player.DeviceInfo.Controllers.Count is 0);
            RefreshRowBackgrounds();
        }

        public void RefreshMicrophones()
        {
            var player = PlayerContainer.GetPlayerFromProfile(Profile);
            ClearDeviceRows(_microphonesList.transform);
            foreach (var microphone in player.DeviceInfo.Microphones)
            {
                var entry = Instantiate(_microphoneEntryViewPrefab, _microphonesList.transform);
                entry.Initialize(Profile, _profileView, this, microphone);
            }

            foreach (var microphone in player.DeviceInfo.UnresolvedMicrophones)
            {
                var entry = Instantiate(_microphoneEntryViewPrefab, _microphonesList.transform);
                entry.Initialize(Profile, _profileView, this, microphone);
            }

            _noMicrophonesText.gameObject.SetActive(player.DeviceInfo.Microphones.Count +
                player.DeviceInfo.UnresolvedMicrophones.Count is 0);
            RefreshRowBackgrounds();
        }

        private static void ClearDeviceRows(Transform list)
        {
            foreach (Transform child in list)
            {
                child.gameObject.SetActive(false);
                Destroy(child.gameObject);
            }
        }

        public void ChangeGameMode()
        {
            ProfileSettingsCatalog.ApplyGameModeDefaults(Profile, _gameModesByIndex[_gameModeDropdown.value]);
            var player = PlayerContainer.GetPlayerFromProfile(Profile);
            player.DeviceInfo.RefreshGameMode();

            _profileView.UpdateDisplay(Profile);
            FiltersMenu.ResetIntensityFiltersForProfile(Profile);
            PlayerContainer.NotifyProfileChanged(Profile);
            // Update sidebar when game mode changes so the correct settings are displayed
            UpdateCenterPane(Profile, _profileView);
        }

        internal Action<int> GetNumericAdjustment(TMP_InputField input)
        {
            if (input == _noteSpeedField)
                return direction => SetNoteSpeed(Profile.NoteSpeed + direction * ProfileSettingsCatalog.NOTE_SPEED_STEP);
            if (input == _highwayLengthField)
                return direction => SetHighwayLength(Profile.HighwayLength + direction * ProfileSettingsCatalog.HIGHWAY_LENGTH_STEP);
            if (input == _inputCalibrationField)
                return AdjustInputCalibration;

            return null;
        }

        private void AdjustInputCalibration(int direction)
        {
            long value = Profile.InputCalibrationMilliseconds;
            if ((direction > 0 && value < long.MaxValue) || (direction < 0 && value > long.MinValue))
                Profile.InputCalibrationMilliseconds = value + direction;

            _inputCalibrationField.SetTextWithoutNotify(Profile.InputCalibrationMilliseconds.ToString());
        }

        private void SetNoteSpeed(float value)
        {
            Profile.NoteSpeed = ProfileSettingsCatalog.ClampNoteSpeed(value);
            _noteSpeedField.SetTextWithoutNotify(Profile.NoteSpeed.ToString(ProfileSettingsCatalog.NUMBER_FORMAT, CultureInfo.CurrentCulture));
        }

        private void SetHighwayLength(float value)
        {
            Profile.HighwayLength = ProfileSettingsCatalog.ClampHighwayLength(value);
            _highwayLengthField.SetTextWithoutNotify(Profile.HighwayLength.ToString(ProfileSettingsCatalog.NUMBER_FORMAT, CultureInfo.CurrentCulture));
        }

        public void ChangeNoteSpeed()
        {
            SetNoteSpeed(float.TryParse(_noteSpeedField.text, out var speed) && !float.IsNaN(speed)
                ? speed : Profile.NoteSpeed);
        }

        public void ChangeHighwayLength()
        {
            SetHighwayLength(float.TryParse(_highwayLengthField.text, out var length) && !float.IsNaN(length)
                ? length : Profile.HighwayLength);
        }

        public void ChangeInputCalibration()
        {
            if (long.TryParse(_inputCalibrationField.text, out long calibration))
            {
                Profile.InputCalibrationMilliseconds = calibration;
            }

            // Always format it after
            _inputCalibrationField.text = Profile.InputCalibrationMilliseconds.ToString();
        }

        public void ChangeLeftyFlip()
        {
            Profile.LeftyFlip = _leftyFlipToggle.isOn;
        }

        /// <summary>
        /// Saves the menu control toggle to the profile.
        /// </summary>
        public void ChangeCanControlMenus()
        {
            Profile.CanControlMenus = _canControlMenusToggle.isOn;
        }

        public void ChangeCanControlOvershell()
        {
            Profile.CanControlOvershell = _canControlOvershellToggle.isOn;
        }

        public void ChangeRangeDisabled()
        {
            Profile.RangeEnabled = _rangeDisabledToggle.isOn;
        }

        public void ChangeUseCymbalModels()
        {
            Profile.UseCymbalModels = _useCymbalModelsToggle.isOn;
        }

        public void ChangeProKeysChordNames()
        {
            Profile.ProKeysChordNames = _proKeysChordNamesToggle.isOn;
        }

        public void ChangeEngine()
        {
            Profile.EnginePreset = _enginePresetsByIndex[_engineDropdown.value];
        }

        public void ChangeOpenLaneDisplayType()
        {
            Profile.OpenLaneDisplayType = _openLaneDisplayTypesByIndex[_openLaneDisplayTypeDropdown.value];
        }

        public void ChangeStarPowerActivationType()
        {
            Profile.StarPowerActivationType = _starPowerActivationTypesByIndex[_starPowerActivationTypeDropdown.value];
        }

        public void ChangeTheme()
        {
            var themeGuid = _themesByIndex[_themeDropdown.value];

            // Skip if there are no changes
            if (themeGuid == Profile.ThemePreset) return;

            Profile.ThemePreset = themeGuid;

            var themePreset = CustomContentManager.ThemePresets.GetPresetById(themeGuid);

            bool hasPresets = false;
            var presets = string.Empty;

            // Check camera presets
            if (CustomContentManager.CameraSettings
                .TryGetPresetById(themePreset.PreferredCameraPreset, out var cameraPreset))
            {
                hasPresets = true;
                presets += $"<color=yellow>Camera Preset: {cameraPreset.Name}</color>\n";
            }

            // Check color profiles
            if (CustomContentManager.ColorProfiles
                .TryGetPresetById(themePreset.PreferredColorProfile, out var colorProfile))
            {
                hasPresets = true;
                presets += $"<color=yellow>Color Profile: {colorProfile.Name}</color>\n";
            }

            // Skip if there are no preferred presets
            if (!hasPresets) return;

            // Ask user if they'd like to apply the preferred presets
            var dialog = DialogManager.Instance.ShowMessage("Apply Recommended Presets?",
                "This theme has recommended presets. These presets will make the theme look as intended. " +
                "Would you like to apply them?\n\n" + presets.Trim());
            dialog.ClearButtons();

            // Add buttons

            dialog.AddDialogButton("Menu.Common.DontApply", MenuData.Colors.CancelButton,
                () => DialogManager.Instance.ClearDialog());

            dialog.AddDialogButton("Menu.Common.Apply", MenuData.Colors.ConfirmButton, () =>
            {
                Profile.CameraPreset = cameraPreset?.Id ?? CameraPreset.Default.Id;
                Profile.ColorProfile = colorProfile?.Id ?? ColorProfile.Default.Id;

                UpdateCenterPane(Profile, _profileView);

                DialogManager.Instance.SubmitAndClearDialog();
            });
        }

        public void ChangeColorProfile()
        {
            Profile.ColorProfile = _colorProfilesByIndex[_colorProfileDropdown.value];
        }

        public void ChangeBorderColor()
        {
            ProfileBorderColors.SetChoice(
                profileId: Profile.Id,
                choice: _borderColorDropdown.value);
        }

        public void ChangeCameraPreset()
        {
            Profile.CameraPreset = _cameraPresetsByIndex[_cameraPresetDropdown.value];
        }

        public void ChangeHighwayPreset()
        {
            Profile.HighwayPreset = _highwayPresetsByIndex[_highwayPresetDropdown.value];
        }

        public void ChangeRockMeterPreset()
        {
            Profile.RockMeterPreset = _rockmeterPresetsByIndex[_rockMeterPresetDropdown.value];
        }
    }
}
