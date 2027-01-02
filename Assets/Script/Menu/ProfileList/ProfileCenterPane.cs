using Cysharp.Threading.Tasks;
using System;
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
        private MenuColors _colors;
        [SerializeField]
        private RectTransform _controllersHeaderSlot;

        [Space]
        [SerializeField]
        private ColoredButton _moveUpButton;
        [SerializeField]
        private ColoredButton _moveDownButton;
        [SerializeField]
        private ColoredButton _disconnectButton;
        [SerializeField]
        private ColoredButton _changePictureButton;
        [SerializeField]
        private ColoredButton _removePictureButton;
        [SerializeField]
        private ColoredButton _renameButton;
        [SerializeField]
        private ColoredButton _addControllerButton;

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

        [Space]
        [SerializeField]
        private GameObject _connectGroup;
        [SerializeField]
        private ColoredButton _connectButton;
        [SerializeField]
        private GameObject _disconnectGroup;

        private ProfileView _profileView;
        public YargProfile Profile { get; private set; }
        internal GameObject ConnectActions => _connectGroup;
        internal GameObject DisconnectActions => _disconnectGroup;

        private void Awake()
        {
            _moveUpButton.OnClick.AddListener(MoveUp);
            _moveDownButton.OnClick.AddListener(MoveDown);
            _disconnectButton.OnClick.AddListener(Disconnect);
            _changePictureButton.OnClick.AddListener(EditProfilePicture);
            _removePictureButton.OnClick.AddListener(DeleteProfilePicture);
            _renameButton.OnClick.AddListener(RenameProfile);
            _addControllerButton.OnClick.AddListener(AddController);

            ApplyActionColors();

            // Setup dropdown items
            DropdownOption<GameMode>.Populate(
                dropdown: _gameModeDropdown,
                values: ProfileSettingsCatalog.GAME_MODES,
                label: value => value.ToLocalizedName());
        }

        private void OnDestroy()
        {
            _moveUpButton.OnClick.RemoveListener(MoveUp);
            _moveDownButton.OnClick.RemoveListener(MoveDown);
            _disconnectButton.OnClick.RemoveListener(Disconnect);
            _changePictureButton.OnClick.RemoveListener(EditProfilePicture);
            _removePictureButton.OnClick.RemoveListener(DeleteProfilePicture);
            _renameButton.OnClick.RemoveListener(RenameProfile);
            _addControllerButton.OnClick.RemoveListener(AddController);
        }

        private void OnEnable()
        {
            // These things can change, so do it every time it's enabled.

            PopulateDropdownOptions();
        }

        private void PopulateDropdownOptions(Predicate<Guid> allowedEngine = null)
        {
            PresetDropdownOptions.Populate(
                dropdown: _engineDropdown,
                content: CustomContentManager.EnginePresets,
                allowed: allowedEngine);
            PresetDropdownOptions.Populate(_themeDropdown, CustomContentManager.ThemePresets);
            PresetDropdownOptions.Populate(_colorProfileDropdown, CustomContentManager.ColorProfiles);
            PresetDropdownOptions.Populate(_cameraPresetDropdown, CustomContentManager.CameraSettings);
            PresetDropdownOptions.Populate(_highwayPresetDropdown, CustomContentManager.HighwayPresets);
            PresetDropdownOptions.Populate(_rockMeterPresetDropdown, CustomContentManager.RockMeterPresets);

            // Set drum star power activation type
            DropdownOption<StarPowerActivationType>.Populate(
                dropdown: _starPowerActivationTypeDropdown,
                values: ProfileSettingsCatalog.STAR_POWER_ACTIVATION_TYPES,
                label: value => value.ToLocalizedName());

            DropdownOption<OpenLaneDisplayType>.Populate(
                dropdown: _openLaneDisplayTypeDropdown,
                values: ProfileSettingsCatalog.OPEN_LANE_DISPLAY_TYPES,
                label: value => value.ToLocalizedName());

            _borderColorDropdown.options.Clear();
            for (int choice = 0; choice < ProfileBorderColors.ChoiceCount; choice++)
            {
                _borderColorDropdown.options.Add(new(
                    text: ProfileBorderColors.GetLabel(choice),
                    image: _borderColorSwatch,
                    color: ProfileBorderColors.GetColor(choice)));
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
            PopulateDropdownOptions(allowedEngine: id => ProfileSettingsCatalog.IsEngineAllowed(profile.GameMode, id));

            _contents.SetActive(true);

            // Display the profile's options
            DropdownOption<GameMode>.SelectWithoutNotify(_gameModeDropdown, profile.GameMode);
            _starPowerActivationTypeDropdown.value =
                DropdownOption<StarPowerActivationType>.IndexOf(_starPowerActivationTypeDropdown, profile.StarPowerActivationType);
            _noteSpeedField.text = profile.NoteSpeed.ToString(ProfileSettingsCatalog.NUMBER_FORMAT, CultureInfo.CurrentCulture);
            _highwayLengthField.text = profile.HighwayLength.ToString(ProfileSettingsCatalog.NUMBER_FORMAT, CultureInfo.CurrentCulture);
            _leftyFlipToggle.isOn = profile.LeftyFlip;
            _canControlMenusToggle.isOn = profile.CanControlMenus;
            _canControlOvershellToggle.isOn = profile.CanControlOvershell;
            _rangeDisabledToggle.isOn = profile.RangeEnabled;
            _openLaneDisplayTypeDropdown.value =
                DropdownOption<OpenLaneDisplayType>.IndexOf(_openLaneDisplayTypeDropdown, profile.OpenLaneDisplayType);
            _useCymbalModelsToggle.isOn = profile.UseCymbalModels;
            _proKeysChordNamesToggle.isOn = profile.ProKeysChordNames;
            RefreshControllers();
            RefreshMicrophones();

            // Update preset dropdowns
            PresetDropdownOptions.Select(_engineDropdown, profile.EnginePreset);
            PresetDropdownOptions.Select(_themeDropdown, profile.ThemePreset);
            PresetDropdownOptions.Select(_colorProfileDropdown, profile.ColorProfile);
            PresetDropdownOptions.Select(_cameraPresetDropdown, profile.CameraPreset);
            PresetDropdownOptions.Select(_highwayPresetDropdown, profile.HighwayPreset);
            PresetDropdownOptions.Select(_rockMeterPresetDropdown, profile.RockMeterPreset);
            _borderColorDropdown.SetValueWithoutNotify(ProfileBorderColors.GetChoice(profile.Id));

            // Not all game modes support all engine presets.
            // If the current engine doesn't exist for the selected instrument, the above _engineDropdown
            // will be silently set to index 0, but the engine itself will not have been set, so we need
            // to explicitly set it.
            ChangeEngine();

            _removePictureButton.gameObject.SetActive(!profile.IsBot && profile.Avatar != null);
            _changePictureButton.gameObject.SetActive(!profile.IsBot);
            _controllersList.SetActive(!profile.IsBot);
            _microphonesList.SetActive(!profile.IsBot && Profile.GameMode is (GameMode.Vocals or GameMode.PartyVocals));

            EnableSettingsForGameMode();
        }

        private void EnableSettingsForGameMode()
        {
            var possibleSettings = Profile.GameMode.PossibleProfileSettings();

            foreach (Transform child in _sidebarContent.transform)
            {
                if (child == _disconnectGroup.transform || child == _profileActionsRow || child == _controllersHeaderSlot)
                    continue;

                var setting = possibleSettings.Find(option => option.setting == child.name);
                bool hiddenForBot = Profile.IsBot && ProfileSettingsCatalog.BOT_IRRELEVANT_SETTINGS.Contains(child.name);
                bool visible = setting.setting != null && !hiddenForBot;
                child.gameObject.SetActive(visible);
                if (visible && setting.overrideText != null)
                {
                    child.Find("Option Name").GetComponent<TextMeshProUGUI>().text = setting.overrideText;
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
                _moveUpButton.Interactable = index > 0;
                _moveDownButton.Interactable = index < PlayerContainer.Players.Count - 1;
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

        private void ApplyActionColors()
        {
            ApplyActionColor(_moveUpButton, _colors.BrightButton);
            ApplyActionColor(_moveDownButton, _colors.BrightButton);
            ApplyActionColor(_disconnectButton, _colors.CancelButton);
            ApplyActionColor(_changePictureButton, _colors.BrightButton);
            ApplyActionColor(_removePictureButton, _colors.CancelButton);
            ApplyActionColor(_renameButton, _colors.BrightButton);
            ApplyActionColor(_addControllerButton, _colors.ConfirmButton);
        }

        private void ApplyActionColor(ColoredButton button, Color color)
        {
            button.SetBackgroundAndTextColor(
                background: color,
                brightColor: _colors.BrightText,
                darkColor: _colors.DarkText);
        }

        internal void RefreshRowBackgrounds()
        {
            var content = _connectGroup.activeSelf ? _connectGroup : _sidebarContent;
            SettingRowBackground.Refresh(content.transform, _colors);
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
            ProfileSettingsCatalog.ApplyGameModeDefaults(Profile, DropdownOption<GameMode>.Selected(_gameModeDropdown));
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
            return null;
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

        public void ChangeLeftyFlip() => Profile.LeftyFlip = _leftyFlipToggle.isOn;

        /// <summary>
        /// Saves the menu control toggle to the profile.
        /// </summary>
        public void ChangeCanControlMenus() => Profile.CanControlMenus = _canControlMenusToggle.isOn;

        public void ChangeCanControlOvershell() => Profile.CanControlOvershell = _canControlOvershellToggle.isOn;

        public void ChangeRangeDisabled() => Profile.RangeEnabled = _rangeDisabledToggle.isOn;

        public void ChangeUseCymbalModels() => Profile.UseCymbalModels = _useCymbalModelsToggle.isOn;

        public void ChangeProKeysChordNames() => Profile.ProKeysChordNames = _proKeysChordNamesToggle.isOn;

        public void ChangeEngine() => Profile.EnginePreset = PresetDropdownOptions.Selected(_engineDropdown).Id;

        public void ChangeOpenLaneDisplayType() => Profile.OpenLaneDisplayType = DropdownOption<OpenLaneDisplayType>.Selected(_openLaneDisplayTypeDropdown);

        public void ChangeStarPowerActivationType() => Profile.StarPowerActivationType = DropdownOption<StarPowerActivationType>.Selected(_starPowerActivationTypeDropdown);

        public void ChangeTheme()
        {
            var themeGuid = PresetDropdownOptions.Selected(_themeDropdown).Id;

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

            dialog.AddDialogButton("Menu.Common.DontApply", _colors.CancelButton,
                () => DialogManager.Instance.ClearDialog());

            dialog.AddDialogButton("Menu.Common.Apply", _colors.ConfirmButton, () =>
            {
                Profile.CameraPreset = cameraPreset?.Id ?? CameraPreset.Default.Id;
                Profile.ColorProfile = colorProfile?.Id ?? ColorProfile.Default.Id;

                UpdateCenterPane(Profile, _profileView);

                DialogManager.Instance.SubmitAndClearDialog();
            });
        }

        public void ChangeColorProfile() => Profile.ColorProfile = PresetDropdownOptions.Selected(_colorProfileDropdown).Id;

        public void ChangeBorderColor()
        {
            ProfileBorderColors.SetChoice(
                profileId: Profile.Id,
                choice: _borderColorDropdown.value);
        }

        public void ChangeCameraPreset() => Profile.CameraPreset = PresetDropdownOptions.Selected(_cameraPresetDropdown).Id;

        public void ChangeHighwayPreset() => Profile.HighwayPreset = PresetDropdownOptions.Selected(_highwayPresetDropdown).Id;

        public void ChangeRockMeterPreset() => Profile.RockMeterPreset = PresetDropdownOptions.Selected(_rockMeterPresetDropdown).Id;
    }
}
