using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using YARG.Assets.Script.Helpers;
using YARG.Core;
using YARG.Core.Game;
using YARG.Helpers.Extensions;
using YARG.Localization;
using YARG.Menu.DifficultySelect;
using YARG.Menu.ProfileList;
using YARG.Player;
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
            ProfileSettingStrings.INPUT_CALIBRATION,
            ProfileSettingStrings.LEFTY_FLIP,
            ProfileSettingStrings.RANGE_DISABLE,
            ProfileSettingStrings.OPEN_LANE_DISPLAY_TYPE,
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
        /// Returns true if any mode in <paramref name="modes"/> uses a note highway.
        /// </summary>
        public static bool HasHighwayMode(IReadOnlyList<GameMode> modes)
        {
            foreach (var mode in modes)
            {
                if (mode != GameMode.Vocals)
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Adds all editable overshell settings for <paramref name="player"/> and <paramref name="activeModes"/>
        /// onto a single flat settings screen. The row whose key matches <paramref name="restoreFocusKey"/> becomes
        /// the default selection.
        /// </summary>
        public void AddAll(YargPlayer player, IReadOnlyList<GameMode> activeModes, string restoreFocusKey)
        {
            var profile = player.Profile;
            _restoreFocusKey = restoreFocusKey;
            if (HasHighwayMode(activeModes))
            {
                AddNoteSpeedAndHighwayLengthRows(profile);
            }

            var settings = new HashSet<string>();
            var orderedSettings = new List<string>();
            CollectSettingsForMode(GameMode.Vocals, settings, orderedSettings);
            foreach (var mode in activeModes)
            {
                CollectSettingsForMode(mode, settings, orderedSettings);
            }

            foreach (var setting in orderedSettings)
            {
                if (setting != ProfileSettingStrings.NOTE_SPEED_AND_HIGHWAY_LENGTH && IsEditableOnCard(profile, setting))
                {
                    AddSetting(profile, setting, activeModes);
                }
            }
        }

        private static void CollectSettingsForMode(GameMode mode, HashSet<string> seen, List<string> ordered)
        {
            foreach (var entry in mode.PossibleProfileSettings(new()))
            {
                if (seen.Add(entry.setting))
                {
                    ordered.Add(entry.setting);
                }
            }
        }

        private static bool IsEngineAllowedForModes(IReadOnlyList<GameMode> activeModes, Guid enginePresetId)
        {
            if (activeModes.Count == 0)
            {
                return true;
            }

            foreach (var mode in activeModes)
            {
                if (ProfileSettingsCatalog.IsEngineAllowed(mode, enginePresetId))
                {
                    return true;
                }
            }

            return false;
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

        /// <summary>
        /// Adds the Input Mode selector row for <paramref name="player"/>, restoring focus when
        /// <paramref name="restoreFocusKey"/> matches.
        /// </summary>
        public void AddInputModeRow(YargPlayer player, string restoreFocusKey = null, bool enabled = true)
        {
            _restoreFocusKey = restoreFocusKey;
            var profile = player.Profile;
            string current = profile.GameMode.ToLocalizedName();
            var options = ProfileSettingsCatalog.GAME_MODES
                .Where(mode => profile.IsBot || mode == profile.GameMode || PlayerSelectionRules.IsModePlayable(player, mode))
                .Select(mode => new SettingOption(
                    mode.ToLocalizedName(),
                    mode == profile.GameMode,
                    () => _changeInputMode(mode)));
            AddChoiceRow(INPUT_MODE_KEY, current, options, enabled);
        }

        private void AddSetting(YargProfile profile, string setting, IReadOnlyList<GameMode> activeModes)
        {
            switch (setting)
            {
                case ProfileSettingStrings.ENGINE_PRESET:
                    AddPresetRow("EnginePreset", CustomContentManager.EnginePresets, profile.EnginePreset,
                        id => profile.EnginePreset = id,
                        id => IsEngineAllowedForModes(activeModes, id));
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

        private void AddChoiceRow(string key, string value, IEnumerable<SettingOption> options, bool enabled = true)
        {
            string title = GetSettingLabel(key);
            var choices = options.ToList();
            var row = _content.Add(CardMenuItem.Button(title, value,
                () => _openOptions(key, title, choices), enabled));
            row.Height = OvershellColumn.TWO_LINE_ROW_HEIGHT;
            row.AllowTinyText = true;
            row.WrapIfLong = true;
            if (enabled)
            {
                MarkDefault(key, row);
            }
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
