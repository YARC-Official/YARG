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
using YARG.Menu.ProfileInfo;
using YARG.Player;
using YARG.Scores;
using YARG.Settings.Customization;

namespace YARG.Menu.ProfileList
{
    public class ProfileCenterPane : MonoBehaviour
    {
        private static readonly GameMode[] _gameModes =
        {
            GameMode.FiveFretGuitar,
            GameMode.SixFretGuitar,
            GameMode.EliteDrums,
            GameMode.FourLaneDrums,
            GameMode.FiveLaneDrums,
            GameMode.Vocals,
            GameMode.PartyVocals,
            GameMode.ProKeys
        };

        private static readonly StarPowerActivationType[] _starPowerActivationTypes =
        {
            StarPowerActivationType.RightmostNote,
            StarPowerActivationType.AllNotes,
        };

        private static readonly OpenLaneDisplayType[] _openLaneDisplayTypes =
        {
            OpenLaneDisplayType.Never,
            OpenLaneDisplayType.IfChartContainsOpens,
            OpenLaneDisplayType.Always,
        };

        [SerializeField]
        private GameObject _contents;
        [SerializeField]
        private TextMeshProUGUI _profileName;
        [SerializeField]
        private TMP_InputField _nameInput;
        [SerializeField]
        private Image _profilePicture;
        [SerializeField]
        private RawImage _customProfilePicture;
        [SerializeField]
        private GameObject _overviewButton;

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
        private Toggle _rangeDisabledToggle;
        [SerializeField]
        private TMP_Dropdown _openLaneDisplayTypeDropdown;
        [SerializeField]
        private Toggle _useCymbalModelsToggle;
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

        [Space]
        [SerializeField]
        private GameObject _nameContainer;
        [SerializeField]
        private GameObject _editNameContainer;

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
        private Sprite _profileGenericSprite;
        [SerializeField]
        private Sprite _profileBotSprite;

        [Space]
        [SerializeField]
        private GameObject _deleteButton;
        [SerializeField]
        private GameObject _editButton;

        [Space]
        [SerializeField]
        private TextMeshProUGUI _tooltipTitleText;
        [SerializeField]
        private TextMeshProUGUI _tooltipText;

        private ProfileView _profileView;
        public YargProfile Profile { get; private set; }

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
            // Setup dropdown items
            _gameModeDropdown.options.Clear();
            foreach (var gameMode in _gameModes)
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
            foreach (var starPowerActivationType in _starPowerActivationTypes)
            {
                _starPowerActivationTypesByIndex.Add(starPowerActivationType);
                _starPowerActivationTypeDropdown.options.Add(new(starPowerActivationType.ToLocalizedName()));
            }

            _openLaneDisplayTypeDropdown.options.Clear();
            foreach (var openLaneDisplayType in _openLaneDisplayTypes)
            {
                _openLaneDisplayTypesByIndex.Add(openLaneDisplayType);
                _openLaneDisplayTypeDropdown.options.Add(new(openLaneDisplayType.ToLocalizedName()));
            }
        }

        private void RemoveUnusedDropdownOptions(YargProfile profile)
        {
            // TODO: Refactor presets so that this doesn't have to be so tightly coupled to the preset implementation
            //  We could use reflection to figure out what each alternate default changes and only show ones that
            //  change something relevant to the profile's game mode

            // Solo Taps only changes FiveFretGuitar
            if (profile.GameMode is not GameMode.FiveFretGuitar)
            {
                RemoveDropdownOption(_engineDropdown, _enginePresetsByIndex, EnginePreset.SoloTaps.Id);
            }

            // Casual only changes FiveFretGuitar, SixFretGuitar, and Vocals
            if (profile.GameMode is not (GameMode.FiveFretGuitar or GameMode.Vocals or GameMode.PartyVocals or GameMode.SixFretGuitar))
            {
                RemoveDropdownOption(_engineDropdown, _enginePresetsByIndex, EnginePreset.Casual.Id);
            }

            // Pro keys isn't changed by anything, apparently
            if (profile.GameMode is GameMode.ProKeys)
            {
                // We will have necessarily already removed SoloTaps and Casual, so removing Precision removes all but Default
                RemoveDropdownOption(_engineDropdown, _enginePresetsByIndex, EnginePreset.Precision.Id);
            }
        }

        private void RemoveDropdownOption(TMP_Dropdown dropdown, List<Guid> presetsByIndex, Guid guid)
        {
            for (int i = presetsByIndex.Count - 1; i >= 0; i--)
            {
                if (presetsByIndex[i] == guid)
                {
                    dropdown.options.RemoveAt(i);
                    presetsByIndex.RemoveAt(i);
                    break;
                }
            }
        }

        public void UpdateCenterPane(YargProfile profile, ProfileView profileView)
        {
            Profile = profile;
            _profileView = profileView;

            if (!PlayerContainer.IsProfileTaken(Profile))
            {
                HideContents();
                return;
            }

            PopulateDropdownOptions();
            RemoveUnusedDropdownOptions(profile);

            _contents.SetActive(true);

            // Display the profile's options
            _profileName.text = Profile.Name;
            _gameModeDropdown.value = _gameModesByIndex.IndexOf(profile.GameMode);
            _starPowerActivationTypeDropdown.value = _starPowerActivationTypesByIndex
                .IndexOf(profile.StarPowerActivationType);
            _noteSpeedField.text = profile.NoteSpeed.ToString(ProfilesMenu.NUMBER_FORMAT, CultureInfo.CurrentCulture);
            _highwayLengthField.text = profile.HighwayLength.ToString(ProfilesMenu.NUMBER_FORMAT, CultureInfo.CurrentCulture);
            _inputCalibrationField.text = Profile.InputCalibrationMilliseconds.ToString();
            _leftyFlipToggle.isOn = profile.LeftyFlip;
            _rangeDisabledToggle.isOn = profile.RangeEnabled;
            _openLaneDisplayTypeDropdown.value = _openLaneDisplayTypesByIndex.IndexOf(profile.OpenLaneDisplayType);
            _useCymbalModelsToggle.isOn = profile.UseCymbalModels;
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


            // Not all game modes support all engine presets.
            // If the current engine doesn't exist for the selected instrument, the above _engineDropdown
            // will be silently set to index 0, but the engine itself will not have been set, so we need
            // to explicitly set it.
            ChangeEngine();

            // Show the proper name container (hide the editing version)
            _nameContainer.SetActive(true);
            _editNameContainer.SetActive(false);

            // Display the proper generic profile picture
            _profilePicture.sprite = profile.IsBot ? _profileBotSprite : _profileGenericSprite;

            // Show/hide the custom picture rawimage depending on bot/custom pic availability
            if (!profile.IsBot && Profile.Avatar != null && Profile.Avatar.IsValid)
            {
                Destroy(_customProfilePicture.texture);
                _customProfilePicture.texture = Profile.Avatar.LoadTexture(false);
                _customProfilePicture.gameObject.SetActive(true);
            }
            else
            {
                _customProfilePicture.gameObject.SetActive(false);
            }

            // Enable/disable the overview button
            _overviewButton.SetActive(!Profile.IsBot && PlayerContainer.IsProfileTaken(Profile));


            // Enable/disable the avatar delete/edit buttons
            _deleteButton.SetActive(!profile.IsBot && Profile.Avatar != null);
            _editButton.SetActive(!profile.IsBot);
            _controllersList.SetActive(!profile.IsBot);
            _microphonesList.SetActive(!profile.IsBot && Profile.GameMode is (GameMode.Vocals or GameMode.PartyVocals));

            EnableSettingsForGameMode();
        }

        private void EnableSettingsForGameMode()
        {
            // The passed dictionary is empty because we don't currently have any conditionalized profile settings (we used to, but they've all been
            // superseded by the highway ordering interface). You can still populate this dictionary to conditionalize certain settings behind certain
            // values of other settings ("hide setting X if setting Y has value Z", etc.).
            var possibleSettings = Profile.GameMode.PossibleProfileSettings(new());

            for (var i = 0; i < _sidebarContent.transform.childCount; i++)
            {
                // Disable if the child's gameObject.name is not found in possibleSettings
                var child = _sidebarContent.transform.GetChild(i);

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
                else if (Profile.IsBot && ProfileSettingsIrrelevantToBots.Contains(settingInfo.Value.setting))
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
        }

        public void HideContents()
        {
            _contents.SetActive(false);
        }

        public void SetNameEditMode(bool editing)
        {
            _nameContainer.SetActive(!editing);
            _editNameContainer.SetActive(editing);

            if (editing)
            {
                _nameInput.text = Profile.Name;
                _nameInput.Select();
            }
            else
            {
                // Set the name. Make sure to record the name change in the scores.
                Profile.Name = _nameInput.text.Replace("\r", "").Replace("\n", "");
                ScoreContainer.RecordPlayerInfo(Profile.Id, Profile.Name);

                // Update the UI
                _profileName.text = Profile.Name;
                _profileView.UpdateDisplay(Profile);
            }
        }

        public void OpenOverview()
        {
            // Only allow profile editing if it's taken
            if (!PlayerContainer.IsProfileTaken(Profile))
            {
                return;
            }

            var menu = MenuManager.Instance.PushMenu(MenuManager.Menu.ProfileInfo, false);

            menu.GetComponent<ProfileInfoMenu>().CurrentProfile = Profile;
            menu.gameObject.SetActive(true);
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

            _controllersList.transform.DestroyChildren();
            foreach (var controller in player.DeviceInfo.Controllers)
            {
                var entry = Instantiate(_controllerEntryViewPrefab, _controllersList.transform);
                entry.Init(Profile, _profileView, this, controller, drawerOpen: openControllers.Contains(controller));
            }

            _noControllersText.gameObject.SetActive(player.DeviceInfo.Controllers.Count is 0);
        }

        public void RefreshMicrophones()
        {
            var player = PlayerContainer.GetPlayerFromProfile(Profile);
            _microphonesList.transform.DestroyChildren();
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
        }

        public void ChangeGameMode()
        {
            Profile.GameMode = _gameModesByIndex[_gameModeDropdown.value];
            var player = PlayerContainer.GetPlayerFromProfile(Profile);
            player.DeviceInfo.RefreshGameMode();

            // Set the player's instrument to the foremost of their new game mode's possible instruments. This prevents scenarios like
            // a brand new Keys profile defaulting to 5L Lead Guitar instead of Pro Keys
            Profile.CurrentInstrument = Profile.GameMode.PossibleInstruments()[0];

            _profileView.UpdateDisplay(Profile);
            FiltersMenu.ResetIntensityFiltersForProfile(Profile);
            PlayerContainer.NotifyProfileChanged(Profile);
            // Update sidebar when game mode changes so the correct settings are displayed
            UpdateCenterPane(Profile, _profileView);
        }

        public void ChangeNoteSpeed()
        {
            if (float.TryParse(_noteSpeedField.text, out var speed))
            {
                Profile.NoteSpeed = Mathf.Clamp(speed, 0f, 100f);
            }

            // Always format it after
            _noteSpeedField.text = Profile.NoteSpeed.ToString(ProfilesMenu.NUMBER_FORMAT, CultureInfo.CurrentCulture);
        }

        public void ChangeHighwayLength()
        {
            if (float.TryParse(_highwayLengthField.text, out var speed))
            {
                Profile.HighwayLength = Mathf.Clamp(speed, 0.001f, 10f);
            }

            // Always format it after
            _highwayLengthField.text = Profile.HighwayLength.ToString(ProfilesMenu.NUMBER_FORMAT, CultureInfo.CurrentCulture);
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

        public void ChangeRangeDisabled()
        {
            Profile.RangeEnabled = _rangeDisabledToggle.isOn;
        }

        public void ChangeUseCymbalModels()
        {
            Profile.UseCymbalModels = _useCymbalModelsToggle.isOn;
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

        private static HashSet<string> ProfileSettingsIrrelevantToBots = new()
        {
            ProfileSettingStrings.CONTROLLERS,
            ProfileSettingStrings.MICROPHONES,
            ProfileSettingStrings.INPUT_CALIBRATION
        };
    }
}
