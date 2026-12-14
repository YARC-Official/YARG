using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using YARG.Assets.Script.Helpers;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Chart;
using YARG.Core.Extensions;
using YARG.Core.Game;
using YARG.Helpers.Extensions;
using YARG.Localization;
using YARG.Menu.DifficultySelect;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Persistent;
using YARG.Menu.ProfileList;
using YARG.Player;
using YARG.Settings.Customization;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Builds the profile Settings screen, the Highway screen, and the option lists for input mode and presets.
    /// </summary>
    internal sealed class SettingsScreens
    {
        private const string SETTING_LABEL_PREFIX = "Menu.ProfileList.Tooltip.Profiles.Settings";
        private const int STEP_PRECISION_DIGITS = 3;

        private readonly OvershellSession _session;
        private readonly CardModel _model;
        private readonly CardView _view;
        private readonly CardScreenRows _rows;
        private readonly ICardNavigator _navigator;

        public SettingsScreens(OvershellSession session, CardModel model, CardView view, CardScreenRows rows,
            ICardNavigator navigator)
        {
            _session = session;
            _model = model;
            _view = view;
            _rows = rows;
            _navigator = navigator;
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
                AddMenuControlToggle(profile);
            }

            string positionKey = nameof(CardScreen.Position);
            _view.AddButton(
                body: Localize.Key("Menu.DifficultySelect.Band.Position"),
                picked: () => _navigator.PushScreen(CardScreen.Position, positionKey),
                focusKey: positionKey);

            _rows.AddDoneRow();
        }

        public void BuildHighway()
        {
            var profile = _model.Player.Profile;
            var available = CollectAvailableSettings(profile);

            AddNumberStepper(
                settingKey: "NoteSpeed",
                get: () => profile.NoteSpeed,
                set: value => profile.NoteSpeed = value,
                step: ProfileSettingsCatalog.NOTE_SPEED_STEP,
                min: ProfileSettingsCatalog.NOTE_SPEED_MIN,
                max: ProfileSettingsCatalog.NOTE_SPEED_MAX);
            AddNumberStepper(
                settingKey: "HighwayLength",
                get: () => profile.HighwayLength,
                set: value => profile.HighwayLength = value,
                step: ProfileSettingsCatalog.HIGHWAY_LENGTH_STEP,
                min: ProfileSettingsCatalog.HIGHWAY_LENGTH_STEP_MIN,
                max: ProfileSettingsCatalog.HIGHWAY_LENGTH_MAX);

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
                _view.AddToggle(
                    label: Localize.Key("Menu.DifficultySelect.LeftyFlip"),
                    isOn: () => profile.LeftyFlip,
                    toggled: on => profile.LeftyFlip = on);
            }

            _rows.AddDoneRow();
        }

        private static HashSet<string> CollectAvailableSettings(YargProfile profile)
        {
            var available = new HashSet<string>();
            var modes = new[] { GameMode.Vocals, profile.GameMode };
            foreach (var mode in modes)
            {
                var settings = mode.PossibleProfileSettings(new());
                foreach (var (setting, _) in settings)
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

        private void AddNumberStepper(string settingKey, Func<float> get, Action<float> set, float step, float min,
            float max)
        {
            _view.AddStepper(
                header: GetSettingLabel(settingKey),
                value: () => FormatSettingNumber(get()),
                stepped: direction =>
                {
                    float next = (float) Math.Round(get() + direction * step, STEP_PRECISION_DIGITS);
                    set(Math.Clamp(next, min, max));
                });
        }

        private void AddBorderColorStepper(YargProfile profile)
        {
            _view.AddStepper(
                header: GetSettingLabel("BorderColor"),
                value: () => ProfileBorderColors.GetLabel(ProfileBorderColors.GetChoice(profile.Id)),
                stepped: direction => ProfileBorderColors.StepChoice(
                    profileId: profile.Id,
                    direction: direction));
        }

        private void AddMenuControlToggle(YargProfile profile)
        {
            _view.AddToggle(
                label: GetSettingLabel("MenuControl"),
                isOn: () => profile.CanControlMenus,
                toggled: on => profile.CanControlMenus = on);
        }

        private void AddSettingRow(CardScreen setting)
        {
            string key = setting.ToString();
            var row = _view.AddScreenLinkButton(
                body: GetCurrentSettingLabel(setting),
                picked: () => _navigator.PushScreen(setting, key),
                height: CardView.TWO_LINE_ROW_HEIGHT,
                wrapIfLong: true,
                focusKey: key,
                header: GetSettingLabel(key));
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

        public void BuildSettingOptions(CardScreen setting)
        {
            _view.AddLabel(
                text: GetSettingLabel(setting.ToString()),
                wrapText: true);

            if (setting == CardScreen.InputMode)
            {
                BuildInputModeOptions();
                return;
            }

            var binding = GetPresetBinding(setting, _model.Player.Profile);
            BuildPresetOptions(
                container: binding.Container,
                current: binding.Current,
                pick: binding.Pick,
                isAllowed: binding.IsAllowed);
        }

        private readonly struct PresetBinding
        {
            public readonly CustomContent Container;
            public readonly Guid Current;
            public readonly Action<Guid> Pick;
            public readonly Func<Guid, bool> IsAllowed;

            public PresetBinding(CustomContent container, Guid current, Action<Guid> pick, Func<Guid, bool> isAllowed)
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
                    pick: id => profile.EnginePreset = id,
                    isAllowed: id => ProfileSettingsCatalog.IsEngineAllowed(profile.GameMode, id)),
                CardScreen.NoteTheme => new PresetBinding(
                    container: CustomContentManager.ThemePresets,
                    current: profile.ThemePreset,
                    pick: id => profile.ThemePreset = id,
                    isAllowed: null),
                CardScreen.HighwayPreset => new PresetBinding(
                    container: CustomContentManager.HighwayPresets,
                    current: profile.HighwayPreset,
                    pick: id => profile.HighwayPreset = id,
                    isAllowed: null),
                _ => throw new ArgumentOutOfRangeException(nameof(setting), setting, null),
            };
        }

        private void BuildInputModeOptions()
        {
            var player = _model.Player;
            bool canGetMicrophone = OvershellRules.CanGetMicrophone(_model);
            foreach (var mode in ProfileSettingsCatalog.GAME_MODES)
            {
                bool isCurrent = mode == player.Profile.GameMode;
                if (!player.Profile.IsBot && !isCurrent && !PlayerSelectionRules.IsModePlayable(player, mode, canGetMicrophone))
                {
                    continue;
                }

                var row = _view.AddButton(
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
            _model.Pop();
            if (_model.Player.IsMissingMicrophone)
            {
                _navigator.PushScreen(CardScreen.Microphones, nameof(CardScreen.Microphones));
            }
            else
            {
                _navigator.ShowChangedScreen();
            }
        }

        private void BuildPresetOptions(CustomContent container, Guid current, Action<Guid> pick,
            Func<Guid, bool> isAllowed)
        {
            foreach (var preset in container.DefaultBasePresets.Concat(container.CustomBasePresets))
            {
                if (isAllowed != null && !isAllowed(preset.Id))
                {
                    continue;
                }

                _rows.AddOptionRow(
                    label: preset.Name,
                    isCurrent: preset.Id == current,
                    pick: () => pick(preset.Id));
            }
        }

        private static string GetSettingLabel(string key) => Localize.Key(SETTING_LABEL_PREFIX, key, "Title");
    }
}
