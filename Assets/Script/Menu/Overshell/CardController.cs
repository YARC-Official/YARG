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
        private readonly Func<float> _getMaxCardHeight;
        private readonly DifficultyRing _ringTemplate;
        private readonly List<YargProfile> _peopleBuffer = new();
        private readonly List<YargProfile> _botBuffer = new();

        private CardScreen _builtScreen;
        private CardRow _editingItem;

        public CardModel Model { get; }
        public CardView View { get; }

        public CardController(OvershellSession session, CardModel model, CardView view,
            Func<float> getMaxCardHeight, DifficultyRing ringTemplate)
        {
            _session = session;
            _getMaxCardHeight = getMaxCardHeight;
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

            View.BeginContent(headerText, isChoosingProfile ? null : Model.Player.Profile, !isChoosingProfile && Model.IsReady);
            BuildScreen(screen);
            _builtScreen = screen;

            View.EndContent(
                resetScroll: !isSameScreen,
                restoreIndex: isSameScreen ? selectedIndex : null,
                restoreFocusKey: isSameScreen ? null : Model.RestoreFocusKey);
            FitRows();
        }

        public void FitRows() => View.Fit(Model.IsCollapsed, _getMaxCardHeight());

        public bool Expand()
        {
            if (Model.Screen != CardScreen.Main || Model.Readiness != CardReadiness.Collapsed)
            {
                return false;
            }

            Model.Readiness = CardReadiness.Open;
            RebuildFromCurrentTop();
            return true;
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
                case CardScreen.Instrument when Model.Depth == 0:
                    _session.Disconnect(Model);
                    break;
                case CardScreen.Main:
                    if (Model.IsReady)
                    {
                        ToggleReady();
                    }
                    else if (Model.Readiness == CardReadiness.Open)
                    {
                        Model.Readiness = CardReadiness.Collapsed;
                        View.SlideDownAndCollapse(Rebuild);
                    }
                    break;
                case CardScreen.SittingOut:
                    _session.OpenInstrumentPicker(Model);
                    break;
                default:
                    _session.PopScreen(Model);
                    break;
            }
        }

        private void ChooseProfile(YargProfile profile)
        {
            if (!_session.ChooseJoinProfile(Model, profile))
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
            View.TrySelect(View.FindRow(READY_KEY));
        }

        private void RebuildFromCurrentTop()
        {
            float top = View.TopEdge;
            Rebuild();
            View.RiseFrom(top - View.Card.rect.height);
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
                    if (Model.IsJoining)
                    {
                        _session.Disconnect(Model);
                    }
                    else
                    {
                        _session.PopScreen(Model);
                    }
                }
                else if (_session.CloseToCollapsed(Model))
                {
                    StopEditing();
                    View.SlideDownAndCollapse(Rebuild);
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
                    _session.CollectChoosableProfiles(_peopleBuffer, _botBuffer);
                    foreach (var profile in _botBuffer)
                    {
                        AddProfileRow(profile);
                    }

                    View.AddButton(Localize.Key("Menu.Common.Cancel"), () => _session.PopScreen(Model),
                        style: CardRowStyle.Small);
                    break;
                case CardScreen.Main:
                    if (!Model.IsCollapsed)
                    {
                        if (!_session.IsEverywhere)
                        {
                            AddSongRows();
                        }

                        AddBandRows();
                    }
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
                    View.AddButton(Localize.Key("Menu.DifficultySelect.Band.SittingOut"),
                        () => _session.OpenInstrumentPicker(Model), !_session.IsLocked(Model));
                    break;
                case CardScreen.Position:
                    View.AddButton(Localize.Key("Menu.DifficultySelect.Band.MoveLeft"),
                        () => MoveCard(-1), _session.CanMoveCard(Model, -1), focusKey: MOVE_LEFT_KEY);
                    View.AddButton(Localize.Key("Menu.DifficultySelect.Band.MoveRight"),
                        () => MoveCard(1), _session.CanMoveCard(Model, 1), focusKey: MOVE_RIGHT_KEY);
                    AddDoneRow();
                    break;
                case CardScreen.Settings:
                    BuildSettings();
                    AddDoneRow();
                    break;
                case CardScreen.InputMode:
                case CardScreen.EnginePreset:
                case CardScreen.NoteTheme:
                case CardScreen.HighwayPreset:
                    BuildSettingOptions(screen);
                    break;
            }
        }

        private void BuildProfilePicker()
        {
            _session.CollectChoosableProfiles(_peopleBuffer, _botBuffer);
            foreach (var profile in _peopleBuffer)
            {
                AddProfileRow(profile);
            }

            if (_botBuffer.Count > 0)
            {
                string key = nameof(CardScreen.BotPicker);
                var botsRow = View.AddButton(Localize.Key("Menu.ProfileList.Bots"),
                    () => _session.PushScreen(Model, CardScreen.BotPicker, key), focusKey: key);
                if (Model.Player.Profile.IsBot)
                {
                    View.MarkDefault(botsRow);
                }
            }

            string cancelKey = Model.IsJoining ? "Menu.DifficultySelect.Band.DropOut" : "Menu.Common.Cancel";
            View.AddButton(Localize.Key(cancelKey), () =>
            {
                if (Model.IsJoining)
                {
                    _session.Disconnect(Model);
                }
                else
                {
                    _session.PopScreen(Model);
                }
            }, style: CardRowStyle.Small);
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
            var readyRow = View.AddButton(Localize.Key("Menu.DifficultySelect.Band", readyKey), ToggleReady,
                style: CardRowStyle.Ready, focusKey: READY_KEY);
            if (Model.IsReady)
            {
                View.MarkDefault(readyRow);
            }

            AddInstrumentRow(profile);

            bool canPickDifficulty = !Model.IsReady && Model.Difficulties.Count > 0;
            var diffRow = AddScreenRow(Localize.Key("Menu.DifficultySelect.Difficulty"),
                profile.CurrentDifficulty.ToLocalizedName(), CardScreen.Difficulty, canPickDifficulty);
            if (canPickDifficulty)
            {
                View.MarkDefault(diffRow);
            }

            if (profile.CurrentInstrument == Instrument.Harmony && _session.MaxHarmonyPartCount > 1)
            {
                string label = Localize.KeyFormat("Menu.DifficultySelect.Band.Part", profile.HarmonyIndex + 1);
                View.AddButton(label, () => _session.CycleHarmonyPart(Model), !Model.IsReady);
            }

            string adjustments = PlayerSelectionRules.BuildAdjustmentsSummary(profile, Model.Modifiers,
                Model.ExcusableModifiers, out int optionCount);
            float adjHeight = CardView.TWO_LINE_ROW_HEIGHT + Mathf.Max(0, optionCount - 1) * MODIFIER_LINE_HEIGHT;
            AddScreenRow(Localize.Key("Menu.DifficultySelect.Adjustments"), adjustments,
                CardScreen.Adjustments, !Model.IsReady, adjHeight);
        }

        private void AddBandRows()
        {
            string settingsKey = nameof(CardScreen.Settings);
            View.AddButton(Localize.Key("Menu.DifficultySelect.Band.Settings"),
                () => _session.PushScreen(Model, CardScreen.Settings, settingsKey), !Model.IsReady, focusKey: settingsKey);

            string posKey = nameof(CardScreen.Position);
            View.AddButton(Localize.Key("Menu.DifficultySelect.Band.Position"),
                () => _session.PushScreen(Model, CardScreen.Position, posKey), focusKey: posKey);

            View.AddButton(Localize.Key("Menu.DifficultySelect.Band.DropOut"), () => _session.Disconnect(Model),
                style: CardRowStyle.Small);
        }

        private void AddInstrumentRow(YargProfile profile)
        {
            var instruments = new List<Instrument>();
            foreach (var instrument in _session.Instruments)
            {
                if (_session.GetInstrumentBlocker(Model, instrument, out _) != null)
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
            var row = View.AddButton(displayName, () => _session.OpenInstrumentPicker(Model), !Model.IsReady,
                CardRowStyle.Instrument, height, header: Localize.Key("Menu.DifficultySelect.Instrument"));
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

        private void MoveCard(int direction)
        {
            if (!_session.MoveCard(Model, direction))
            {
                return;
            }

            Rebuild();
            bool movedLeft = direction < 0;
            string sameWay = movedLeft ? MOVE_LEFT_KEY : MOVE_RIGHT_KEY;
            string otherWay = movedLeft ? MOVE_RIGHT_KEY : MOVE_LEFT_KEY;
            View.TrySelect(View.FindRow(_session.CanMoveCard(Model, direction) ? sameWay : otherWay));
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

                var row = View.AddButton(difficulty.ToLocalizedName(), () =>
                {
                    _session.ConfirmDifficulty(Model, difficulty);
                    View.Select(View.FindRow(READY_KEY));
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
            bool isFirstScreen = Model.Depth == 0;
            bool anyPlayable = false;

            foreach (var instrument in _session.Instruments)
            {
                if (_session.GetInstrumentBlocker(Model, instrument, out var mode) != null)
                {
                    continue;
                }

                anyPlayable = true;
                string label = PlayerSelectionRules.GetInstrumentLabelWithTier(_session.CurrentSong, instrument, mode);
                var row = View.AddButton(label, () => _session.PickInstrument(Model, instrument),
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

            View.AddLabel(Localize.Key("Menu.DifficultySelect.Band.NoPlayableInstruments"),
                wrapText: true, height: CardView.TWO_LINE_ROW_HEIGHT);
            if (isFirstScreen)
            {
                AddBandRows();
            }
        }

        private void BuildAdjustments()
        {
            var profile = Model.Player.Profile;
            AddScreenRow(Localize.Key("Menu.DifficultySelect.Modifiers"),
                PlayerSelectionRules.BuildModifierSummary(profile, Model.Modifiers, Model.ExcusableModifiers),
                CardScreen.Modifiers);

            if (PlayerSelectionRules.HasAccessibilityOptions(profile, Model.Modifiers))
            {
                AddScreenRow(Localize.Key("Menu.DifficultySelect.Accessibility"),
                    PlayerSelectionRules.BuildAccessibilitySummary(profile, Model.Modifiers),
                    CardScreen.Accessibility);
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
                AddScreenRow(Localize.Key("Menu.DifficultySelect.DedicatedOpenLane"),
                    profile.OpenLaneDisplayType.ToLocalizedName(), CardScreen.OpenLane);
            }

            AddDoneRow();
        }

        private void BuildAccessibility()
        {
            var profile = Model.Player.Profile;
            if (PlayerSelectionRules.SupportsLeftyFlip(profile.GameMode))
            {
                View.AddToggle(Localize.Key("Menu.DifficultySelect.LeftyFlip"),
                    () => profile.LeftyFlip, on => profile.LeftyFlip = on);
            }

            if (PlayerSelectionRules.SupportsRangeShifts(profile.GameMode))
            {
                View.AddToggle(Localize.Key("Menu.DifficultySelect.NoRangeShifts"),
                    () => PlayerSelectionRules.HasNoRangeShifts(profile, Model.Modifiers),
                    on => PlayerSelectionRules.SetNoRangeShifts(profile, Model.Modifiers, on));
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
            View.AddToggle(modifier.ToLocalizedName(), () => profile.IsModifierActive(modifier), on =>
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
                var row = View.AddButton(displayType.ToLocalizedName(), () =>
                {
                    profile.OpenLaneDisplayType = displayType;
                    _session.PopScreen(Model);
                }, wrapIfLong: true);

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
                View.AddStepper(GetSettingLabel("NoteSpeed"),
                    () => profile.NoteSpeed.ToString(ProfileSettingsCatalog.NUMBER_FORMAT, CultureInfo.CurrentCulture),
                    d => profile.NoteSpeed = Step(profile.NoteSpeed, d, ProfileSettingsCatalog.NOTE_SPEED_STEP,
                        ProfileSettingsCatalog.NOTE_SPEED_MIN, ProfileSettingsCatalog.NOTE_SPEED_MAX));
                View.AddStepper(GetSettingLabel("HighwayLength"),
                    () => profile.HighwayLength.ToString(ProfileSettingsCatalog.NUMBER_FORMAT, CultureInfo.CurrentCulture),
                    d => profile.HighwayLength = Step(profile.HighwayLength, d, ProfileSettingsCatalog.HIGHWAY_LENGTH_STEP,
                        ProfileSettingsCatalog.HIGHWAY_LENGTH_STEP_MIN, ProfileSettingsCatalog.HIGHWAY_LENGTH_MAX));
            }

            var seen = new HashSet<string>();
            foreach (var mode in new[] { GameMode.Vocals, profile.GameMode })
            {
                foreach (var (setting, _) in mode.PossibleProfileSettings(new()))
                {
                    if (!seen.Add(setting) || (profile.IsBot && ProfileSettingsCatalog.BOT_IRRELEVANT_SETTINGS.Contains(setting)))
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
                            View.AddToggle(GetSettingLabel("MenuControl"), () => profile.CanControlMenus,
                                on => profile.CanControlMenus = on);
                            break;
                    }
                }
            }
        }

        private void AddSettingRow(CardScreen setting)
        {
            string key = setting.ToString();
            string title = GetSettingLabel(key);
            string value = GetSettingOptions(setting).Find(option => option.IsCurrent).Label ?? string.Empty;
            var row = View.AddButton(value, () => _session.PushScreen(Model, setting, key),
                height: CardView.TWO_LINE_ROW_HEIGHT, wrapIfLong: true, focusKey: key, header: title);
            row.Item.AllowTinyText();
        }

        private void BuildSettingOptions(CardScreen setting)
        {
            View.AddLabel(GetSettingLabel(setting.ToString()), wrapText: true);
            foreach (var option in GetSettingOptions(setting))
            {
                var row = View.AddButton(option.Label, () =>
                {
                    option.Pick();
                    _session.PopScreen(Model);
                }, wrapIfLong: true);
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
                CardScreen.EnginePreset => GetPresetOptions(CustomContentManager.EnginePresets, profile.EnginePreset,
                    id => profile.EnginePreset = id,
                    id => ProfileSettingsCatalog.IsEngineAllowed(profile.GameMode, id)),
                CardScreen.NoteTheme => GetPresetOptions(CustomContentManager.ThemePresets, profile.ThemePreset,
                    id => profile.ThemePreset = id,
                    _ => true),
                CardScreen.HighwayPreset => GetPresetOptions(CustomContentManager.HighwayPresets, profile.HighwayPreset,
                    id => profile.HighwayPreset = id,
                    _ => true),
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
                    options.Add(new SettingOption(mode.ToLocalizedName(), isCurrent,
                        () => _session.ChangeInputMode(Model, mode)));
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
                .Select(preset => new SettingOption(preset.Name, preset.Id == current, () => pick(preset.Id)))
                .ToList();
        }

        private void MarkCurrent(CardRow row)
        {
            row.Item.SetTextColor(CardView.READY_COLOR);
            View.MarkDefault(row);
        }

        private void AddDoneRow()
        {
            View.AddButton(Localize.Key("Menu.DifficultySelect.Done"), () => _session.PopScreen(Model));
        }

        private CardRow AddScreenRow(string header, string body, CardScreen screen, bool enabled = true,
            float height = CardView.TWO_LINE_ROW_HEIGHT)
        {
            string key = screen.ToString();
            return View.AddButton(body, () => _session.PushScreen(Model, screen, key), enabled,
                height: height, focusKey: enabled ? key : null, header: header);
        }

        private static string GetSettingLabel(string key) => Localize.Key(SETTING_LABEL_PREFIX, key, "Title");

        private static float Step(float value, int direction, float step, float min, float max)
        {
            return Math.Clamp((float) Math.Round(value + direction * step, STEP_PRECISION_DIGITS), min, max);
        }
    }
}
