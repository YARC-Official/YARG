using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using YARG.Assets.Script.Helpers;
using YARG.Core;
using YARG.Core.Extensions;
using YARG.Core.Game;
using YARG.Helpers.Extensions;
using YARG.Localization;
using YARG.Menu.DifficultySelect;
using YARG.Menu.MusicLibrary;
using YARG.Menu.ProfileList;
using YARG.Player;
using YARG.Settings.Customization;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Runs one band card: populates <see cref="CardView"/> for the active screen and handles player actions.
    /// </summary>
    internal sealed class CardController
    {
        private const float MODIFIER_LINE_HEIGHT = 34f;
        private const string SETTING_LABEL_PREFIX = "Menu.ProfileList.Tooltip.Profiles.Settings";
        private const string READY_KEY = "Ready";
        private const string MOVE_LEFT_KEY = "MoveLeft";
        private const string MOVE_RIGHT_KEY = "MoveRight";
        private const int STEP_PRECISION_DIGITS = 3;
        private static readonly Color WARNING_COLOR = new Color32(0xFB, 0x44, 0x3F, 0xFF);

        private readonly struct SettingOption
        {
            public readonly string Label;
            public readonly bool IsCurrent;
            public readonly Action Pick;

            public SettingOption(string label, bool isCurrent, Action pick)
            {
                Label = label;
                IsCurrent = isCurrent;
                Pick = pick;
            }
        }

        private readonly OvershellSession _session;
        private readonly DifficultyRing _ringTemplate;

        private CardScreen _builtScreen;
        private CardRow _editingItem;

        public CardModel Model { get; }
        public CardView View { get; }

        public CardController(OvershellSession session, CardModel model, CardView view,
            DifficultyRing ringTemplate)
        {
            _session = session;
            _ringTemplate = ringTemplate;
            Model = model;
            View = view;

            view.Clicked += OnClicked;
            view.SelectionChanged += OnSelectionChanged;
            model.RebuildRequested += Rebuild;
        }

        public void Rebuild()
        {
            var screen = Model.Screen;
            bool isSameScreen = _builtScreen == screen;
            int? selectedIndex = View.SelectedIndex;

            _editingItem = null;

            bool isChoosingProfile = screen is CardScreen.ProfilePicker or CardScreen.BotPicker;
            string headerText = screen switch
            {
                CardScreen.ProfilePicker => Localize.Key("Menu.DifficultySelect.Band.ChooseProfile"),
                CardScreen.BotPicker     => Localize.Key("Menu.ProfileList.Bots"),
                _                        => null,
            };

            var headerProfile = isChoosingProfile ? null : Model.Player.Profile;
            View.BeginContent(
                headerText: headerText,
                headerProfile: headerProfile,
                isHeaderReady: headerProfile != null && Model.IsReady);
            BuildScreen(screen);
            _builtScreen = screen;

            if (isSameScreen)
            {
                View.EndSameScreen(selectedIndex);
            }
            else
            {
                View.EndNewScreen(Model.RestoreFocusKey);
            }

            FitRows();
        }

        public void FitRows() => View.Fit(Model.IsCollapsed);

        public bool Expand()
        {
            if (!_session.TryExpand(Model))
            {
                return false;
            }

            RebuildFromCurrentTop();
            return true;
        }

        public void ToggleExpanded()
        {
            if (Model.IsJoining)
            {
                return;
            }

            if (Model.IsExpanded)
            {
                Back();
            }
            else
            {
                Expand();
            }
        }

        public void Confirm()
        {
            if (Expand())
            {
                return;
            }

            var selected = View.SelectedRow;
            if (selected == null || !selected.IsStepper)
            {
                View.ConfirmSelection();
                return;
            }

            if (_editingItem != null)
            {
                StopEditing();
            }
            else
            {
                _editingItem = selected;
                View.SetEditing(selected, true);
            }
        }

        public void NavigateVertical(int direction, bool isRepeat)
        {
            if (_editingItem != null)
            {
                View.Step(_editingItem, -direction);
                return;
            }

            if (direction < 0)
            {
                View.SelectPrevious(isRepeat);
            }
            else
            {
                View.SelectNext(isRepeat);
            }
        }

        public bool AdjustSelection(int direction)
        {
            var selected = View.SelectedRow;
            if (selected == null || !selected.IsStepper)
            {
                return false;
            }

            View.Step(selected, direction);
            return true;
        }

        public void Back()
        {
            if (StopEditing())
            {
                return;
            }

            switch (Model.Screen)
            {
                case CardScreen.ProfilePicker:
                case CardScreen.Instrument when Model.IsAtHome:
                    _session.Disconnect(Model);
                    break;
                case CardScreen.Main:
                    BackFromMain();
                    break;
                case CardScreen.SittingOut:
                    _session.OpenInstrumentPicker(Model);
                    break;
                default:
                    _session.PopScreen(Model);
                    break;
            }
        }

        private void BackFromMain()
        {
            if (Model.IsReady)
            {
                ToggleReady();
            }
            else
            {
                Collapse();
            }
        }

        private void Collapse()
        {
            if (!_session.TryCollapse(Model))
            {
                return;
            }

            StopEditing();
            View.SlideDownAndCollapse(Rebuild);
        }

        private void ChooseProfile(YargProfile profile)
        {
            if (!_session.ChooseProfile(Model, profile))
            {
                return;
            }

            if (_session.IsEverywhere)
            {
                RebuildFromCurrentTop();
            }
            else
            {
                Rebuild();
            }
        }

        private void ToggleReady()
        {
            if (!_session.ToggleReady(Model))
            {
                return;
            }

            if (Model.IsReady)
            {
                View.SlideDownAndCollapse(Rebuild);
                return;
            }

            RebuildFromCurrentTop();
            View.Select(READY_KEY);
        }

        private void RebuildFromCurrentTop()
        {
            float topEdge = View.TopEdge;
            Rebuild();
            View.RiseFromTopEdge(topEdge);
        }

        private bool StopEditing()
        {
            if (_editingItem == null)
            {
                return false;
            }

            View.SetEditing(_editingItem, false);
            _editingItem = null;
            return true;
        }

        private void OnClicked(bool onHeader)
        {
            if (!_session.CanClickCards)
            {
                return;
            }

            if (Model.Screen != CardScreen.Main)
            {
                if (!onHeader)
                {
                    return;
                }

                if (Model.Screen == CardScreen.ProfilePicker)
                {
                    _session.Disconnect(Model);
                }
                else
                {
                    Collapse();
                }

                return;
            }

            if (Model.IsReady)
            {
                ToggleReady();
                return;
            }

            if (!Expand() && _session.IsEverywhere && onHeader)
            {
                Back();
            }
        }

        private void OnSelectionChanged(CardRow selected, bool fromMouse)
        {
            if (selected != _editingItem)
            {
                StopEditing();
            }

            if (fromMouse)
            {
                _session.FocusCard(Model);
            }
        }

        private void BuildScreen(CardScreen screen)
        {
            switch (screen)
            {
                case CardScreen.ProfilePicker:
                    BuildProfilePicker();
                    break;
                case CardScreen.BotPicker:
                    BuildBotPicker();
                    break;
                case CardScreen.Main:
                    BuildMain();
                    break;
                case CardScreen.Difficulty:
                    BuildDifficultyPicker();
                    break;
                case CardScreen.Instrument:
                    BuildInstrumentPicker();
                    break;
                case CardScreen.Adjustments:
                    BuildAdjustments();
                    break;
                case CardScreen.Modifiers:
                    BuildModifiers();
                    break;
                case CardScreen.Accessibility:
                    BuildAccessibility();
                    break;
                case CardScreen.OpenLane:
                    BuildOpenLane();
                    break;
                case CardScreen.SittingOut:
                    BuildSittingOut();
                    break;
                case CardScreen.Position:
                    BuildPosition();
                    break;
                case CardScreen.Settings:
                    BuildSettings();
                    break;
                case CardScreen.InputMode:
                case CardScreen.EnginePreset:
                case CardScreen.NoteTheme:
                case CardScreen.HighwayPreset:
                    BuildSettingOptions(screen);
                    break;
            }
        }

        private void BuildMain()
        {
            if (Model.IsCollapsed)
            {
                return;
            }

            if (!_session.IsEverywhere)
            {
                AddSongRows();
            }

            AddBandRows();
        }

        private void BuildSittingOut()
        {
            View.AddButton(
                body: Localize.Key("Menu.DifficultySelect.Band.SittingOut"),
                picked: () => _session.OpenInstrumentPicker(Model),
                enabled: !_session.IsLocked(Model));
        }

        private void BuildProfilePicker()
        {
            foreach (var profile in _session.ChoosableProfiles.Where(profile => !profile.IsBot))
            {
                AddProfileRow(profile);
            }

            if (_session.ChoosableProfiles.Any(profile => profile.IsBot))
            {
                string key = nameof(CardScreen.BotPicker);
                var botsRow = View.AddButton(
                    body: Localize.Key("Menu.ProfileList.Bots"),
                    picked: () => _session.PushScreen(Model, CardScreen.BotPicker, key),
                    focusKey: key);
                if (Model.Player.Profile.IsBot)
                {
                    View.MarkDefault(botsRow);
                }
            }

            AddDropOutRow();
        }

        private void BuildBotPicker()
        {
            foreach (var profile in _session.ChoosableProfiles.Where(profile => profile.IsBot))
            {
                AddProfileRow(profile);
            }

            View.AddButton(
                body: Localize.Key("Menu.Common.Cancel"),
                picked: () => _session.PopScreen(Model),
                style: CardRowStyle.Small);
        }

        private void AddProfileRow(YargProfile profile)
        {
            var row = View.AddProfileButton(profile, () => ChooseProfile(profile));
            if (profile == Model.Player.Profile)
            {
                MarkCurrent(row);
            }
        }

        private void AddSongRows()
        {
            var profile = Model.Player.Profile;
            if (Model.MissingDevice != MissingDevice.None)
            {
                string warningKey = Model.MissingDevice == MissingDevice.Microphone ? "NoMicrophone" : "NoController";
                View.AddLabel(Localize.Key("Menu.DifficultySelect.Band", warningKey), textColor: WARNING_COLOR);
            }

            string readyKey = Model.IsReady ? "Unready" : "Ready";
            var readyRow = View.AddButton(
                body: Localize.Key("Menu.DifficultySelect.Band", readyKey),
                picked: ToggleReady,
                style: CardRowStyle.Ready,
                focusKey: READY_KEY);
            if (Model.IsReady)
            {
                View.MarkDefault(readyRow);
            }

            AddInstrumentRow(profile);

            bool canPickDifficulty = !Model.IsReady && Model.Difficulties.Count > 0;
            var diffRow = AddScreenRow(
                header: Localize.Key("Menu.DifficultySelect.Difficulty"),
                body: profile.CurrentDifficulty.ToLocalizedName(),
                screen: CardScreen.Difficulty,
                enabled: canPickDifficulty);
            if (canPickDifficulty)
            {
                View.MarkDefault(diffRow);
            }

            if (profile.CurrentInstrument == Instrument.Harmony && _session.MaxHarmonyPartCount > 1)
            {
                string label = Localize.KeyFormat("Menu.DifficultySelect.Band.Part", profile.HarmonyIndex + 1);
                View.AddButton(
                    body: label,
                    picked: () => _session.CycleHarmonyPart(Model),
                    enabled: !Model.IsReady);
            }

            string adjustments = PlayerSelectionRules.BuildAdjustmentsSummary(
                profile: profile,
                possibleModifiers: Model.Modifiers,
                excusableModifiers: Model.ExcusableModifiers,
                optionCount: out int optionCount);
            int extraLines = Mathf.Max(0, optionCount - 1);
            AddScreenRow(
                header: Localize.Key("Menu.DifficultySelect.Adjustments"),
                body: adjustments,
                screen: CardScreen.Adjustments,
                enabled: !Model.IsReady,
                height: CardView.TWO_LINE_ROW_HEIGHT + extraLines * MODIFIER_LINE_HEIGHT);
        }

        private void AddBandRows()
        {
            string settingsKey = nameof(CardScreen.Settings);
            View.AddButton(
                body: Localize.Key("Menu.DifficultySelect.Band.Settings"),
                picked: () => _session.PushScreen(Model, CardScreen.Settings, settingsKey),
                enabled: !Model.IsReady,
                focusKey: settingsKey);

            string positionKey = nameof(CardScreen.Position);
            View.AddButton(
                body: Localize.Key("Menu.DifficultySelect.Band.Position"),
                picked: () => _session.PushScreen(Model, CardScreen.Position, positionKey),
                focusKey: positionKey);

            AddDropOutRow();
        }

        private void AddDropOutRow()
        {
            View.AddButton(
                body: Localize.Key("Menu.DifficultySelect.Band.DropOut"),
                picked: () => _session.Disconnect(Model),
                style: CardRowStyle.Small);
        }

        private void AddInstrumentRow(YargProfile profile)
        {
            var instruments = new List<Instrument>();
            foreach (var instrument in _session.Instruments)
            {
                if (!_session.CanPickInstrument(Model, instrument, out _))
                {
                    continue;
                }

                var group = GetRingGroup(instrument);
                int index = instruments.FindIndex(ring => GetRingGroup(ring) == group);
                if (index < 0)
                {
                    instruments.Add(instrument);
                }
                else if (instrument == profile.CurrentInstrument)
                {
                    instruments[index] = instrument;
                }
            }

            bool showRings = _ringTemplate != null && instruments.Count > 0;
            float height = CardView.TWO_LINE_ROW_HEIGHT;
            if (showRings)
            {
                height += DifficultyItemRings.RingRowHeight(DifficultyItemRings.INSTRUMENT_RING_SIZE, instruments.Count);
            }

            string displayName = PlayerSelectionRules.GetInstrumentDisplayName(profile.CurrentInstrument, profile.GameMode);
            var row = View.AddButton(
                body: displayName,
                picked: () => _session.OpenInstrumentPicker(Model),
                enabled: !Model.IsReady,
                style: CardRowStyle.Instrument,
                height: height,
                header: Localize.Key("Menu.DifficultySelect.Instrument"));
            if (showRings)
            {
                row.Item.GetComponent<DifficultyItemRings>()
                    .ShowInstrumentTiers(_ringTemplate, instruments, profile.CurrentInstrument, _session.CurrentSong);
            }
        }

        private static Instrument GetRingGroup(Instrument instrument)
        {
            return instrument switch
            {
                Instrument.ProDrums or Instrument.FiveLaneDrums or Instrument.EliteDrums => Instrument.FourLaneDrums,
                Instrument.Harmony or Instrument.PartyVocals                           => Instrument.Vocals,
                Instrument.ProGuitar_22Fret                                            => Instrument.ProGuitar_17Fret,
                Instrument.ProBass_22Fret                                              => Instrument.ProBass_17Fret,
                _                                                                      => instrument,
            };
        }

        private void BuildPosition()
        {
            View.AddButton(
                body: Localize.Key("Menu.DifficultySelect.Band.MoveLeft"),
                picked: () => MoveCard(-1),
                enabled: _session.CanMoveCard(Model, -1),
                focusKey: MOVE_LEFT_KEY);
            View.AddButton(
                body: Localize.Key("Menu.DifficultySelect.Band.MoveRight"),
                picked: () => MoveCard(1),
                enabled: _session.CanMoveCard(Model, 1),
                focusKey: MOVE_RIGHT_KEY);
            AddDoneRow();
        }

        private void MoveCard(int direction)
        {
            if (!_session.MoveCard(Model, direction))
            {
                return;
            }

            bool movedLeft = direction < 0;
            string sameWay = movedLeft ? MOVE_LEFT_KEY : MOVE_RIGHT_KEY;
            string otherWay = movedLeft ? MOVE_RIGHT_KEY : MOVE_LEFT_KEY;
            View.Select(_session.CanMoveCard(Model, direction) ? sameWay : otherWay);
        }

        private void BuildDifficultyPicker()
        {
            var current = Model.Player.Profile.CurrentDifficulty;
            foreach (var difficulty in EnumExtensions<Difficulty>.Values)
            {
                if (!Model.Difficulties.Contains(difficulty))
                {
                    continue;
                }

                var row = View.AddButton(
                    body: difficulty.ToLocalizedName(),
                    picked: () =>
                    {
                        _session.ConfirmDifficulty(Model, difficulty);
                        View.Select(READY_KEY);
                    });

                if (difficulty == current)
                {
                    MarkCurrent(row);
                }
            }
        }

        private void BuildInstrumentPicker()
        {
            var profile = Model.Player.Profile;
            bool isFirstScreen = Model.IsAtHome;
            bool anyPlayable = false;

            foreach (var instrument in _session.Instruments)
            {
                if (!_session.CanPickInstrument(Model, instrument, out var mode))
                {
                    continue;
                }

                anyPlayable = true;
                var row = View.AddButton(
                    body: PlayerSelectionRules.GetInstrumentLabelWithTier(_session.CurrentSong, instrument, mode),
                    picked: () => _session.PickInstrument(Model, instrument),
                    height: CardView.TWO_LINE_ROW_HEIGHT);
                if (instrument == profile.CurrentInstrument && !isFirstScreen)
                {
                    View.MarkDefault(row);
                }
            }

            if (anyPlayable)
            {
                return;
            }

            View.AddLabel(
                text: Localize.Key("Menu.DifficultySelect.Band.NoPlayableInstruments"),
                wrapText: true,
                height: CardView.TWO_LINE_ROW_HEIGHT);
            if (isFirstScreen)
            {
                AddBandRows();
            }
        }

        private void BuildAdjustments()
        {
            var profile = Model.Player.Profile;
            AddScreenRow(
                header: Localize.Key("Menu.DifficultySelect.Modifiers"),
                body: PlayerSelectionRules.BuildModifierSummary(profile, Model.Modifiers, Model.ExcusableModifiers),
                screen: CardScreen.Modifiers);

            if (PlayerSelectionRules.HasAccessibilityOptions(profile, Model.Modifiers))
            {
                AddScreenRow(
                    header: Localize.Key("Menu.DifficultySelect.Accessibility"),
                    body: PlayerSelectionRules.BuildAccessibilitySummary(profile, Model.Modifiers),
                    screen: CardScreen.Accessibility);
            }

            AddDoneRow();
        }

        private void BuildModifiers()
        {
            var profile = Model.Player.Profile;
            foreach (var modifier in Model.Modifiers)
            {
                if (!PlayerSelectionRules.IsAccessibilityModifier(modifier))
                {
                    AddModifierToggle(profile, modifier);
                }
            }

            if (profile.GameMode == GameMode.ProKeys)
            {
                AddScreenRow(
                    header: Localize.Key("Menu.DifficultySelect.DedicatedOpenLane"),
                    body: profile.OpenLaneDisplayType.ToLocalizedName(),
                    screen: CardScreen.OpenLane);
            }

            AddDoneRow();
        }

        private void BuildAccessibility()
        {
            var profile = Model.Player.Profile;
            if (PlayerSelectionRules.SupportsLeftyFlip(profile.GameMode))
            {
                View.AddToggle(
                    label: Localize.Key("Menu.DifficultySelect.LeftyFlip"),
                    isOn: () => profile.LeftyFlip,
                    toggled: on => profile.LeftyFlip = on);
            }

            if (PlayerSelectionRules.SupportsRangeShifts(profile.GameMode))
            {
                View.AddToggle(
                    label: Localize.Key("Menu.DifficultySelect.NoRangeShifts"),
                    isOn: () => PlayerSelectionRules.HasNoRangeShifts(profile, Model.Modifiers),
                    toggled: on => PlayerSelectionRules.SetNoRangeShifts(profile, Model.Modifiers, on));
            }

            foreach (var modifier in Model.Modifiers)
            {
                if (PlayerSelectionRules.IsAccessibilityModifier(modifier) && modifier != Modifier.RangeCompress)
                {
                    AddModifierToggle(profile, modifier);
                }
            }

            AddDoneRow();
        }

        private void AddModifierToggle(YargProfile profile, Modifier modifier)
        {
            View.AddToggle(
                label: modifier.ToLocalizedName(),
                isOn: () => profile.IsModifierActive(modifier),
                toggled: on =>
                {
                    if (on)
                    {
                        profile.AddSingleModifier(modifier);
                    }
                    else
                    {
                        profile.RemoveModifiers(modifier);
                    }
                });
        }

        private void BuildOpenLane()
        {
            var profile = Model.Player.Profile;
            foreach (var displayType in ProfileSettingsCatalog.OPEN_LANE_DISPLAY_TYPES)
            {
                var row = View.AddButton(
                    body: displayType.ToLocalizedName(),
                    picked: () =>
                    {
                        profile.OpenLaneDisplayType = displayType;
                        _session.PopScreen(Model);
                    },
                    wrapIfLong: true);

                if (displayType == profile.OpenLaneDisplayType)
                {
                    MarkCurrent(row);
                }
            }
        }

        private void BuildSettings()
        {
            var profile = Model.Player.Profile;
            AddSettingRow(CardScreen.InputMode);

            if (profile.GameMode != GameMode.Vocals)
            {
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
            }

            var seen = new HashSet<string>();
            foreach (var mode in new[] { GameMode.Vocals, profile.GameMode })
            {
                foreach (var (setting, _) in mode.PossibleProfileSettings(new()))
                {
                    bool irrelevantForBot = profile.IsBot && ProfileSettingsCatalog.BOT_IRRELEVANT_SETTINGS.Contains(setting);
                    if (!seen.Add(setting) || irrelevantForBot)
                    {
                        continue;
                    }

                    switch (setting)
                    {
                        case ProfileSettingStrings.ENGINE_PRESET:
                            AddSettingRow(CardScreen.EnginePreset);
                            break;
                        case ProfileSettingStrings.THEME_SELECT:
                            AddSettingRow(CardScreen.NoteTheme);
                            break;
                        case ProfileSettingStrings.HIGHWAY_PRESET:
                            AddSettingRow(CardScreen.HighwayPreset);
                            break;
                        case ProfileSettingStrings.MENU_CONTROL:
                            AddMenuControlToggle(profile);
                            break;
                    }
                }
            }

            AddDoneRow();
        }

        private void AddNumberStepper(string settingKey, Func<float> get, Action<float> set, float step, float min,
            float max)
        {
            View.AddStepper(
                header: GetSettingLabel(settingKey),
                value: () => get().ToString(ProfileSettingsCatalog.NUMBER_FORMAT, CultureInfo.CurrentCulture),
                stepped: direction =>
                {
                    float next = (float) Math.Round(get() + direction * step, STEP_PRECISION_DIGITS);
                    set(Math.Clamp(next, min, max));
                });
        }

        private void AddMenuControlToggle(YargProfile profile)
        {
            View.AddToggle(
                label: GetSettingLabel("MenuControl"),
                isOn: () => profile.CanControlMenus,
                toggled: on => profile.CanControlMenus = on);
        }

        private void AddSettingRow(CardScreen setting)
        {
            string key = setting.ToString();
            string value = GetSettingOptions(setting).Find(option => option.IsCurrent).Label ?? string.Empty;
            var row = View.AddButton(
                body: value,
                picked: () => _session.PushScreen(Model, setting, key),
                height: CardView.TWO_LINE_ROW_HEIGHT,
                wrapIfLong: true,
                focusKey: key,
                header: GetSettingLabel(key));
            row.Item.AllowTinyText();
        }

        private void BuildSettingOptions(CardScreen setting)
        {
            View.AddLabel(
                text: GetSettingLabel(setting.ToString()),
                wrapText: true);
            foreach (var option in GetSettingOptions(setting))
            {
                var row = View.AddButton(
                    body: option.Label,
                    picked: () =>
                    {
                        option.Pick();
                        _session.PopScreen(Model);
                    },
                    wrapIfLong: true);
                if (option.IsCurrent)
                {
                    MarkCurrent(row);
                }
            }
        }

        private List<SettingOption> GetSettingOptions(CardScreen setting)
        {
            var profile = Model.Player.Profile;
            return setting switch
            {
                CardScreen.InputMode => GetInputModeOptions(),
                CardScreen.EnginePreset => GetPresetOptions(
                    container: CustomContentManager.EnginePresets,
                    current: profile.EnginePreset,
                    pick: id => profile.EnginePreset = id,
                    isAllowed: id => ProfileSettingsCatalog.IsEngineAllowed(profile.GameMode, id)),
                CardScreen.NoteTheme => GetPresetOptions(
                    container: CustomContentManager.ThemePresets,
                    current: profile.ThemePreset,
                    pick: id => profile.ThemePreset = id,
                    isAllowed: _ => true),
                CardScreen.HighwayPreset => GetPresetOptions(
                    container: CustomContentManager.HighwayPresets,
                    current: profile.HighwayPreset,
                    pick: id => profile.HighwayPreset = id,
                    isAllowed: _ => true),
                _ => throw new ArgumentOutOfRangeException(nameof(setting), setting, null),
            };
        }

        private List<SettingOption> GetInputModeOptions()
        {
            var player = Model.Player;
            var options = new List<SettingOption>();
            foreach (var mode in ProfileSettingsCatalog.GAME_MODES)
            {
                bool isCurrent = mode == player.Profile.GameMode;
                if (player.Profile.IsBot || isCurrent || PlayerSelectionRules.IsModePlayable(player, mode))
                {
                    options.Add(new SettingOption(
                        label: mode.ToLocalizedName(),
                        isCurrent: isCurrent,
                        pick: () => _session.ChangeInputMode(Model, mode)));
                }
            }

            return options;
        }

        private static List<SettingOption> GetPresetOptions(CustomContent container, Guid current, Action<Guid> pick,
            Func<Guid, bool> isAllowed)
        {
            return container.DefaultBasePresets
                .Concat(container.CustomBasePresets)
                .Where(preset => isAllowed(preset.Id))
                .Select(preset => new SettingOption(
                    label: preset.Name,
                    isCurrent: preset.Id == current,
                    pick: () => pick(preset.Id)))
                .ToList();
        }

        private void MarkCurrent(CardRow row)
        {
            row.Item.SetTextColor(CardView.READY_COLOR);
            View.MarkDefault(row);
        }

        private void AddDoneRow()
        {
            View.AddButton(
                body: Localize.Key("Menu.DifficultySelect.Done"),
                picked: () => _session.PopScreen(Model));
        }

        private CardRow AddScreenRow(string header, string body, CardScreen screen, bool enabled = true,
            float height = CardView.TWO_LINE_ROW_HEIGHT)
        {
            string key = screen.ToString();
            return View.AddButton(
                body: body,
                picked: () => _session.PushScreen(Model, screen, key),
                enabled: enabled,
                height: height,
                focusKey: enabled ? key : null,
                header: header);
        }

        private static string GetSettingLabel(string key) => Localize.Key(SETTING_LABEL_PREFIX, key, "Title");
    }
}
