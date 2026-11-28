using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using YARG.Assets.Script.Helpers;
using YARG.Core;
using YARG.Core.Game;
using YARG.Helpers.Extensions;
using YARG.Localization;
using YARG.Menu.ProfileList;
using YARG.Settings.Customization;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Builds the profile Settings submenu rows for a band card: decides which profile settings the card can edit,
    /// and turns each into a preset, choice, number, or toggle row bound to the profile.
    /// </summary>
    internal sealed class SettingsRows
    {
        private const string SETTING_LABEL_PREFIX = "Menu.ProfileList.Tooltip.Profiles.Settings";
        private const string INPUT_MODE_KEY = "InputMode";

        private static readonly HashSet<string> SETTINGS_OUTSIDE_CARD = new()
        {
            ProfileSettingStrings.INSTRUMENT_SELECT,
            ProfileSettingStrings.CONTROLLERS,
            ProfileSettingStrings.MICROPHONES,
            ProfileSettingStrings.CONFIGURE_FOUR_LANE_DRUMS_HIGHWAY,
            ProfileSettingStrings.CONFIGURE_PRO_DRUMS_HIGHWAY,
            ProfileSettingStrings.CONFIGURE_FIVE_LANE_DRUMS_HIGHWAY,
        };

        private readonly CardContent _content;
        private readonly Action<string, string, List<SettingOption>> _openOptions;
        private readonly Action<GameMode> _changeInputMode;
        private string _restoreFocusKey;

        public SettingsRows(CardContent content, Action<string, string, List<SettingOption>> openOptions,
            Action<GameMode> changeInputMode)
        {
            _content = content;
            _openOptions = openOptions;
            _changeInputMode = changeInputMode;
        }

        /// <summary>
        /// Adds a row for every profile setting the card can edit, plus the input mode picker when asked.
        /// The row whose key matches <paramref name="restoreFocusKey"/> becomes the default selection.
        /// </summary>
        public void Add(YargProfile profile, string restoreFocusKey, bool includeInputMode)
        {
            _restoreFocusKey = restoreFocusKey;

            if (includeInputMode)
            {
                AddInputModeRow(profile);
            }

            var settings = profile.GameMode.PossibleProfileSettings(new()).Select(s => s.setting).Distinct();
            foreach (var setting in settings)
            {
                if (IsEditableOnCard(profile, setting))
                {
                    AddSetting(profile, setting);
                }
            }
        }

        private static bool IsEditableOnCard(YargProfile profile, string setting)
        {
            if (SETTINGS_OUTSIDE_CARD.Contains(setting))
            {
                return false;
            }

            bool isIrrelevantForBot = ProfileSettingsCatalog.BOT_IRRELEVANT_SETTINGS.Contains(setting);
            return !profile.IsBot || !isIrrelevantForBot;
        }

        private void AddInputModeRow(YargProfile profile)
        {
            string current = profile.GameMode.ToLocalizedName();
            var options = ProfileSettingsCatalog.GAME_MODES.Select(mode => new SettingOption(
                mode.ToLocalizedName(),
                mode == profile.GameMode,
                () => _changeInputMode(mode)));
            AddChoiceRow(INPUT_MODE_KEY, current, options);
        }

        private void AddSetting(YargProfile profile, string setting)
        {
            switch (setting)
            {
                case ProfileSettingStrings.ENGINE_PRESET:
                    AddPresetRow("EnginePreset", CustomContentManager.EnginePresets, profile.EnginePreset,
                        id => profile.EnginePreset = id,
                        id => ProfileSettingsCatalog.IsEngineAllowed(profile.GameMode, id));
                    break;
                case ProfileSettingStrings.THEME_SELECT:
                    AddPresetRow("NoteTheme", CustomContentManager.ThemePresets, profile.ThemePreset,
                        id => profile.ThemePreset = id);
                    break;
                case ProfileSettingStrings.COLOR_PROFILE_SELECT:
                    AddPresetRow("ColorProfile", CustomContentManager.ColorProfiles, profile.ColorProfile,
                        id => profile.ColorProfile = id);
                    break;
                case ProfileSettingStrings.CAMERA_PRESET:
                    AddPresetRow("CameraPreset", CustomContentManager.CameraSettings, profile.CameraPreset,
                        id => profile.CameraPreset = id);
                    break;
                case ProfileSettingStrings.HIGHWAY_PRESET:
                    AddPresetRow("HighwayPreset", CustomContentManager.HighwayPresets, profile.HighwayPreset,
                        id => profile.HighwayPreset = id);
                    break;
                case ProfileSettingStrings.ROCK_METER_PRESET:
                    AddPresetRow("RockMeterPreset", CustomContentManager.RockMeterPresets, profile.RockMeterPreset,
                        id => profile.RockMeterPreset = id);
                    break;
                case ProfileSettingStrings.NOTE_SPEED_AND_HIGHWAY_LENGTH:
                    AddNoteSpeedAndHighwayLengthRows(profile);
                    break;
                case ProfileSettingStrings.INPUT_CALIBRATION:
                    AddNumberRow("InputCalibration", () => $"{profile.InputCalibrationMilliseconds} ms",
                        direction => profile.InputCalibrationMilliseconds += direction);
                    break;
                case ProfileSettingStrings.MENU_CONTROL:
                    _content.Add(CardMenuItem.Toggle(GetSettingLabel("MenuControl"), () => profile.CanControlMenus,
                        on => profile.CanControlMenus = on));
                    break;
                case ProfileSettingStrings.LEFTY_FLIP:
                    _content.Add(CardMenuItem.Toggle(GetSettingLabel("LeftyFlip"), () => profile.LeftyFlip,
                        on => profile.LeftyFlip = on));
                    break;
                case ProfileSettingStrings.RANGE_DISABLE:
                    _content.Add(CardMenuItem.Toggle(GetSettingLabel("RangeDisable"), () => profile.RangeEnabled,
                        on => profile.RangeEnabled = on));
                    break;
                case ProfileSettingStrings.USE_CYMBAL_MODELS:
                    _content.Add(CardMenuItem.Toggle(GetSettingLabel("UseCymbalModels"), () => profile.UseCymbalModels,
                        on => profile.UseCymbalModels = on));
                    break;
                case ProfileSettingStrings.OPEN_LANE_DISPLAY_TYPE:
                    AddOpenLaneRow(profile);
                    break;
                case ProfileSettingStrings.DRUM_STAR_POWER_ACTIVATION_TYPE:
                    AddStarPowerActivationRow(profile);
                    break;
            }
        }

        private void AddNoteSpeedAndHighwayLengthRows(YargProfile profile)
        {
            AddNumberRow("NoteSpeed", () => FormatNumber(profile.NoteSpeed), direction =>
                profile.NoteSpeed = Step(profile.NoteSpeed, direction, ProfileSettingsCatalog.NOTE_SPEED_STEP,
                    ProfileSettingsCatalog.NOTE_SPEED_MIN, ProfileSettingsCatalog.NOTE_SPEED_MAX));
            AddNumberRow("HighwayLength", () => FormatNumber(profile.HighwayLength), direction =>
                profile.HighwayLength = Step(profile.HighwayLength, direction,
                    ProfileSettingsCatalog.HIGHWAY_LENGTH_STEP,
                    ProfileSettingsCatalog.HIGHWAY_LENGTH_STEP_MIN,
                    ProfileSettingsCatalog.HIGHWAY_LENGTH_MAX));
        }

        private void AddOpenLaneRow(YargProfile profile)
        {
            string current = profile.OpenLaneDisplayType.ToLocalizedName();
            var options = ProfileSettingsCatalog.OPEN_LANE_DISPLAY_TYPES.Select(type => new SettingOption(
                type.ToLocalizedName(),
                type == profile.OpenLaneDisplayType,
                () => profile.OpenLaneDisplayType = type));
            AddChoiceRow("DedicatedOpenNoteLane", current, options);
        }

        private void AddStarPowerActivationRow(YargProfile profile)
        {
            string current = profile.StarPowerActivationType.ToLocalizedName();
            var options = ProfileSettingsCatalog.STAR_POWER_ACTIVATION_TYPES.Select(type => new SettingOption(
                type.ToLocalizedName(),
                type == profile.StarPowerActivationType,
                () => profile.StarPowerActivationType = type));
            AddChoiceRow("StarPowerActivationType", current, options);
        }

        private void AddPresetRow(string key, CustomContent container, Guid current, Action<Guid> pick,
            Func<Guid, bool> allowed = null)
        {
            var presets = container.DefaultBasePresets
                .Concat(container.CustomBasePresets)
                .Where(preset => allowed == null || allowed(preset.Id))
                .ToList();

            string currentName = presets.FirstOrDefault(preset => preset.Id == current)?.Name ?? string.Empty;
            var options = presets.Select(preset =>
                new SettingOption(preset.Name, preset.Id == current, () => pick(preset.Id)));
            AddChoiceRow(key, currentName, options);
        }

        private void AddChoiceRow(string key, string value, IEnumerable<SettingOption> options)
        {
            string title = GetSettingLabel(key);
            var choices = options.ToList();
            var row = _content.Add(CardMenuItem.Button(title, value,
                () => _openOptions(key, title, choices)));
            row.Height = OvershellColumn.TWO_LINE_ROW_HEIGHT;
            row.AllowTinyText = true;
            row.WrapIfLong = true;
            MarkDefault(key, row);
        }

        private void AddNumberRow(string key, Func<string> format, Action<int> step)
        {
            var row = _content.Add(CardMenuItem.Stepper(GetSettingLabel(key), format, step));
            row.Height = OvershellColumn.TWO_LINE_ROW_HEIGHT;
            row.AllowTinyText = true;
            MarkDefault(key, row);
        }

        private void MarkDefault(string key, CardMenuItem row)
        {
            if (key == _restoreFocusKey)
            {
                _content.DefaultItem = row;
            }
        }

        private static string GetSettingLabel(string key)
        {
            return Localize.Key(SETTING_LABEL_PREFIX, key, "Title");
        }

        private static string FormatNumber(float value)
        {
            return value.ToString(ProfileSettingsCatalog.NUMBER_FORMAT, CultureInfo.CurrentCulture);
        }

        private static float Step(float value, int direction, float step, float min, float max)
        {
            const int STEP_PRECISION_DIGITS = 3;
            float stepped = (float) Math.Round(value + direction * step, STEP_PRECISION_DIGITS);
            return Math.Clamp(stepped, min, max);
        }
    }
}
