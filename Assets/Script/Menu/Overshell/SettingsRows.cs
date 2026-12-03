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
    /// Builds the profile Settings submenu rows for a band card: the input mode, note speed and highway length,
    /// then every preset or toggle the player's game mode offers that the card can edit. Choice rows open the
    /// setting options submenu, and every choice or number row is tagged with its key so it is re-selected on
    /// return.
    /// </summary>
    internal sealed class SettingsRows
    {
        private const string SETTING_LABEL_PREFIX = "Menu.ProfileList.Tooltip.Profiles.Settings";
        private const string INPUT_MODE_KEY = "InputMode";
        private const int STEP_PRECISION_DIGITS = 3;

        private readonly CardContent _content;
        private readonly OvershellSession _session;
        private readonly OvershellColumnModel _model;

        public SettingsRows(CardContent content, OvershellSession session, OvershellColumnModel model)
        {
            _content = content;
            _session = session;
            _model = model;
        }

        public void AddAll()
        {
            var player = _model.Player;
            var profile = player.Profile;

            AddInputModeRow(player);
            if (profile.GameMode != GameMode.Vocals)
            {
                AddNoteSpeedAndHighwayLengthRows(profile);
            }

            var seen = new HashSet<string>();
            var modes = new[] { GameMode.Vocals, profile.GameMode };
            foreach (var mode in modes)
            {
                foreach (var (setting, _) in mode.PossibleProfileSettings(new()))
                {
                    if (!seen.Add(setting))
                    {
                        continue;
                    }

                    bool isHiddenForBot = profile.IsBot &&
                        ProfileSettingsCatalog.BOT_IRRELEVANT_SETTINGS.Contains(setting);
                    if (!isHiddenForBot)
                    {
                        AddSetting(profile, setting);
                    }
                }
            }
        }

        private void AddInputModeRow(YargPlayer player)
        {
            var profile = player.Profile;
            var options = new List<SettingOption>();
            foreach (var mode in ProfileSettingsCatalog.GAME_MODES)
            {
                bool isCurrent = mode == profile.GameMode;
                bool isOffered = profile.IsBot || isCurrent || PlayerSelectionRules.IsModePlayable(player, mode);
                if (isOffered)
                {
                    string label = mode.ToLocalizedName();
                    options.Add(new SettingOption(label, isCurrent, () => _session.ChangeInputMode(_model, mode)));
                }
            }

            string current = profile.GameMode.ToLocalizedName();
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
                        id => profile.ThemePreset = id, _ => true);
                    break;
                case ProfileSettingStrings.HIGHWAY_PRESET:
                    AddPresetRow("HighwayPreset", CustomContentManager.HighwayPresets, profile.HighwayPreset,
                        id => profile.HighwayPreset = id, _ => true);
                    break;
                case ProfileSettingStrings.MENU_CONTROL:
                    _content.Add(CardMenuItem.Toggle(GetSettingLabel("MenuControl"), () => profile.CanControlMenus,
                        on => profile.CanControlMenus = on));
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

        private void AddPresetRow(string key, CustomContent container, Guid current, Action<Guid> pick,
            Func<Guid, bool> isAllowed)
        {
            var presets = container.DefaultBasePresets
                .Concat(container.CustomBasePresets)
                .Where(preset => isAllowed(preset.Id))
                .ToList();

            string currentName = presets.FirstOrDefault(preset => preset.Id == current)?.Name ?? string.Empty;
            var options = presets
                .Select(preset => new SettingOption(preset.Name, preset.Id == current, () => pick(preset.Id)))
                .ToList();
            AddChoiceRow(key, currentName, options);
        }

        private void AddChoiceRow(string key, string value, List<SettingOption> options)
        {
            string title = GetSettingLabel(key);
            var row = _content.Add(CardMenuItem.Button(title, value,
                () => _session.PushView(_model, ColumnState.SettingOptions, key, title, options)));
            row.Height = OvershellColumn.TWO_LINE_ROW_HEIGHT;
            row.AllowTinyText = true;
            row.WrapIfLong = true;
            row.FocusKey = key;
        }

        private void AddNumberRow(string key, Func<string> format, Action<int> step)
        {
            var row = _content.Add(CardMenuItem.Stepper(GetSettingLabel(key), format, step));
            row.Height = OvershellColumn.TWO_LINE_ROW_HEIGHT;
            row.AllowTinyText = true;
            row.FocusKey = key;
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
            float stepped = (float) Math.Round(value + direction * step, STEP_PRECISION_DIGITS);
            return Math.Clamp(stepped, min, max);
        }
    }
}
