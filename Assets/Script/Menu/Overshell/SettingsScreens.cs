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
    /// Builds the profile Settings screen, the Highway screen, and the option lists for input mode and presets.
    /// Setting availability is collected across the card's current mode and Vocals (see CollectAvailableSettings).
    /// </summary>
    internal sealed class SettingsScreens
    {
        private const string SETTING_LABEL_PREFIX = "Menu.ProfileList.Tooltip.Profiles.Settings";
        private const string INPUT_MODE_LABEL = "InputMode";
        private const string NOTE_SPEED_LABEL = "NoteSpeed";
        private const string HIGHWAY_LENGTH_LABEL = "HighwayLength";
        private const string BORDER_COLOR_LABEL = "BorderColor";
        private const string MENU_CONTROL_LABEL = "MenuControl";
        private const string LEFTY_FLIP_LABEL = "LeftyFlip";
        private const string ENGINE_PRESET_LABEL = "EnginePreset";
        private const string NOTE_THEME_LABEL = "NoteTheme";
        private const string HIGHWAY_PRESET_LABEL = "HighwayPreset";
        private const int STEP_PRECISION_DIGITS = 3;

        private readonly OvershellSession _session;
        private readonly CardModel _model;
        private readonly CardView _view;
        private readonly CardRowFactory _rowFactory;
        private readonly CardScreenRows _rows;
        private readonly CardActions _actions;

        public SettingsScreens(OvershellSession session, CardModel model, CardView view,
            CardRowFactory rowFactory, CardScreenRows rows, CardActions actions)
        {
            _session = session;
            _model = model;
            _view = view;
            _rowFactory = rowFactory;
            _rows = rows;
            _actions = actions;
        }

        public void BuildSettings()
        {
            var profile = _model.Player.Profile;
            var available = CollectAvailableSettings(profile);

            AddSettingRow(CardScreen.InputMode);
            bool hasHighway = profile.GameMode != GameMode.Vocals;
            if (hasHighway)
            {
                string summary = SummarizeHighway(profile, available);
                _rows.AddScreenRow(
                    header: Localize.Key("Menu.DifficultySelect.Band.Highway"),
                    body: RowBody.Wrapped(summary),
                    screen: CardScreen.Highway);
            }

            if (available.Contains(ProfileSettingStrings.ENGINE_PRESET))
            {
                AddSettingRow(CardScreen.EnginePreset);
            }

            AddBorderColorStepper(profile);
            if (available.Contains(ProfileSettingStrings.MENU_CONTROL))
            {
                AddProfileToggle(
                    labelKey: MENU_CONTROL_LABEL,
                    label: GetSettingLabel(MENU_CONTROL_LABEL),
                    isOn: () => profile.CanControlMenus,
                    set: (target, on) => target.CanControlMenus = on);
            }

            var positionKey = RowKey.LinkTo(CardScreen.Position);
            _rowFactory.AddButton(
                key: positionKey,
                body: Localize.Key("Menu.DifficultySelect.Band.Position"),
                picked: () => _actions.PushScreen(CardScreen.Position, positionKey));

            _rows.AddDoneRow();
        }

        public void BuildHighway()
        {
            var profile = _model.Player.Profile;
            var available = CollectAvailableSettings(profile);

            AddNumberStepper(
                labelKey: NOTE_SPEED_LABEL,
                get: () => profile.NoteSpeed,
                set: (target, value) => target.NoteSpeed = value,
                range: new StepRange(
                    step: ProfileSettingsCatalog.NOTE_SPEED_STEP,
                    min: ProfileSettingsCatalog.NOTE_SPEED_MIN,
                    max: ProfileSettingsCatalog.NOTE_SPEED_MAX));
            AddNumberStepper(
                labelKey: HIGHWAY_LENGTH_LABEL,
                get: () => profile.HighwayLength,
                set: (target, value) => target.HighwayLength = value,
                range: new StepRange(
                    step: ProfileSettingsCatalog.HIGHWAY_LENGTH_STEP,
                    min: ProfileSettingsCatalog.HIGHWAY_LENGTH_STEP_MIN,
                    max: ProfileSettingsCatalog.HIGHWAY_LENGTH_MAX));

            if (available.Contains(ProfileSettingStrings.HIGHWAY_PRESET))
            {
                AddSettingRow(CardScreen.HighwayPreset);
            }

            if (available.Contains(ProfileSettingStrings.THEME_SELECT))
            {
                AddSettingRow(CardScreen.NoteTheme);
            }

            if (PlayerSelectionRules.SupportsLeftyFlip(profile.GameMode))
            {
                AddProfileToggle(
                    labelKey: LEFTY_FLIP_LABEL,
                    label: Localize.Key("Menu.DifficultySelect.LeftyFlip"),
                    isOn: () => profile.LeftyFlip,
                    set: (target, on) => target.LeftyFlip = on);
            }

            _rows.AddDoneRow();
        }

        private static HashSet<string> CollectAvailableSettings(YargProfile profile)
        {
            var available = new HashSet<string>();
            var modesToConsider = new[] { GameMode.Vocals, profile.GameMode };
            foreach (var mode in modesToConsider)
            {
                var modeSettings = mode.PossibleProfileSettings(new());
                foreach (var (setting, _) in modeSettings)
                {
                    available.Add(setting);
                }
            }

            if (profile.IsBot)
            {
                available.ExceptWith(ProfileSettingsCatalog.BOT_IRRELEVANT_SETTINGS);
            }

            return available;
        }

        private string SummarizeHighway(YargProfile profile, HashSet<string> available)
        {
            string speed = FormatSettingNumber(profile.NoteSpeed);
            string speedSummary = Localize.KeyFormat("Menu.DifficultySelect.Band.NoteSpeedSummary", speed);
            if (!available.Contains(ProfileSettingStrings.THEME_SELECT))
            {
                return speedSummary;
            }

            string theme = GetCurrentSettingLabel(CardScreen.NoteTheme);
            return Localize.KeyFormat("Menu.DifficultySelect.Band.HighwaySummary", speedSummary, theme);
        }

        private static string FormatSettingNumber(float value) =>
            value.ToString(ProfileSettingsCatalog.NUMBER_FORMAT, CultureInfo.CurrentCulture);

        private void AddNumberStepper(string labelKey, Func<float> get, Action<YargProfile, float> set,
            StepRange range)
        {
            _rowFactory.AddStepper(
                key: new RowKey(RowId.Stepper, labelKey),
                header: GetSettingLabel(labelKey),
                value: () => FormatSettingNumber(get()),
                stepped: direction =>
                {
                    float next = (float) Math.Round(get() + direction * range.Step, STEP_PRECISION_DIGITS);
                    float clamped = Math.Clamp(next, range.Min, range.Max);
                    _session.EditProfile(_model, profile => set(profile, clamped));
                });
        }

        private void AddBorderColorStepper(YargProfile profile)
        {
            _rowFactory.AddStepper(
                key: new RowKey(RowId.Stepper, BORDER_COLOR_LABEL),
                header: GetSettingLabel(BORDER_COLOR_LABEL),
                value: () => ProfileBorderColors.GetLabel(ProfileBorderColors.GetChoice(profile.Id)),
                stepped: direction => ProfileBorderColors.StepChoice(
                    profileId: profile.Id,
                    direction: direction));
        }

        private void AddProfileToggle(string labelKey, string label, Func<bool> isOn, Action<YargProfile, bool> set)
        {
            _rowFactory.AddToggle(
                key: new RowKey(RowId.Toggle, labelKey),
                label: label,
                isOn: isOn,
                toggled: on => _session.EditProfile(_model, profile => set(profile, on)));
        }

        private void AddSettingRow(CardScreen setting)
        {
            var key = RowKey.LinkTo(setting);
            var row = _rowFactory.AddScreenLinkButton(
                key: key,
                body: GetCurrentSettingLabel(setting),
                picked: () => _actions.PushScreen(setting, key),
                height: CardView.TWO_LINE_ROW_HEIGHT,
                wrapIfLong: true,
                header: GetSettingLabel(LabelKeyOf(setting)));
            row.Item.AllowTinyText();
        }

        private string GetCurrentSettingLabel(CardScreen setting)
        {
            var profile = _model.Player.Profile;
            if (setting == CardScreen.InputMode)
            {
                return profile.GameMode.ToLocalizedName();
            }

            var binding = GetPresetBinding(setting, profile);
            return binding.Container.GetBasePresetById(binding.Current)?.Name ?? string.Empty;
        }

        private static string LabelKeyOf(CardScreen setting) => setting switch
        {
            CardScreen.InputMode     => INPUT_MODE_LABEL,
            CardScreen.EnginePreset  => ENGINE_PRESET_LABEL,
            CardScreen.NoteTheme     => NOTE_THEME_LABEL,
            CardScreen.HighwayPreset => HIGHWAY_PRESET_LABEL,
            _                        => throw new ArgumentOutOfRangeException(nameof(setting), setting, null),
        };

        private readonly struct PresetBinding
        {
            public readonly CustomContent Container;
            public readonly Guid Current;
            public readonly Action<YargProfile, Guid> Pick;
            public readonly Func<Guid, bool> IsAllowed;

            public PresetBinding(CustomContent container, Guid current, Action<YargProfile, Guid> pick,
                Func<Guid, bool> isAllowed)
            {
                Container = container;
                Current = current;
                Pick = pick;
                IsAllowed = isAllowed;
            }
        }

        private static PresetBinding GetPresetBinding(CardScreen setting, YargProfile profile)
        {
            return setting switch
            {
                CardScreen.EnginePreset => new PresetBinding(
                    container: CustomContentManager.EnginePresets,
                    current: profile.EnginePreset,
                    pick: (target, id) => target.EnginePreset = id,
                    isAllowed: id => ProfileSettingsCatalog.IsEngineAllowed(profile.GameMode, id)),
                CardScreen.NoteTheme => new PresetBinding(
                    container: CustomContentManager.ThemePresets,
                    current: profile.ThemePreset,
                    pick: (target, id) => target.ThemePreset = id,
                    isAllowed: id => true),
                CardScreen.HighwayPreset => new PresetBinding(
                    container: CustomContentManager.HighwayPresets,
                    current: profile.HighwayPreset,
                    pick: (target, id) => target.HighwayPreset = id,
                    isAllowed: id => true),
                _ => throw new ArgumentOutOfRangeException(nameof(setting), setting, null),
            };
        }

        public void BuildInputModeOptions()
        {
            AddOptionsTitle(INPUT_MODE_LABEL);
            var player = _model.Player;
            bool canGetMicrophone = OvershellRules.CanGetMicrophone(_model);
            foreach (var mode in ProfileSettingsCatalog.GAME_MODES)
            {
                bool isCurrent = mode == player.Profile.GameMode;
                if (!player.Profile.IsBot && !isCurrent && !PlayerSelectionRules.IsModePlayable(player, mode, canGetMicrophone))
                {
                    continue;
                }

                var row = _rowFactory.AddButton(
                    key: new RowKey(RowId.Option, mode),
                    body: mode.ToLocalizedName(),
                    picked: () => PickInputMode(mode));
                if (isCurrent)
                {
                    _view.MarkCurrent(row);
                }
            }
        }

        private void PickInputMode(GameMode mode)
        {
            _session.ChangeInputMode(_model, mode);
            _actions.CloseScreen();
        }

        public void BuildPresetOptions(CardScreen setting)
        {
            var binding = GetPresetBinding(setting, _model.Player.Profile);
            AddOptionsTitle(LabelKeyOf(setting));
            var container = binding.Container;
            foreach (var preset in container.DefaultBasePresets.Concat(container.CustomBasePresets))
            {
                if (!binding.IsAllowed(preset.Id))
                {
                    continue;
                }

                var id = preset.Id;
                _rows.AddOptionRow(
                    option: id,
                    label: preset.Name,
                    isCurrent: id == binding.Current,
                    pick: () => _session.EditProfile(_model, profile => binding.Pick(profile, id)));
            }
        }

        private void AddOptionsTitle(string labelKey)
        {
            _rowFactory.AddLabel(
                text: GetSettingLabel(labelKey),
                wrapText: true);
        }

        private static string GetSettingLabel(string key) => Localize.Key(SETTING_LABEL_PREFIX, key, "Title");

        private readonly struct StepRange
        {
            public readonly float Step;
            public readonly float Min;
            public readonly float Max;

            public StepRange(float step, float min, float max)
            {
                Step = step;
                Min = min;
                Max = max;
            }
        }
    }
}
