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
        private const string INPUT_MODE_KEY = "InputMode";
        private const int STEP_PRECISION_DIGITS = 3;
        private static readonly Color WARNING_COLOR = new Color32(0xFB, 0x44, 0x3F, 0xFF);

        private readonly OvershellSession _session;
        private readonly Func<float> _getMaxCardHeight;
        private readonly DifficultyRing _ringTemplate;
        private readonly List<YargProfile> _peopleBuffer = new();
        private readonly List<YargProfile> _botBuffer = new();
        private readonly Action<YargProfile> _chooseProfile;
        private readonly Action _leave;

        private CardScreen _builtScreen;
        private CardRowHandle _editingItem;
        private CardRowHandle _readyItem;
        private CardRowHandle _moveLeftItem;
        private CardRowHandle _moveRightItem;
        private CardRowHandle _focusItem;
        private CardRowHandle _defaultItem;

        public CardModel Model { get; }
        public CardView View { get; }

        public CardController(OvershellSession session, CardModel model, CardView view,
            Func<float> getMaxCardHeight, DifficultyRing ringTemplate = null,
            Action<YargProfile> chooseProfile = null, Action leave = null)
        {
            _session = session;
            _getMaxCardHeight = getMaxCardHeight;
            _ringTemplate = ringTemplate;
            _chooseProfile = chooseProfile ?? ChooseProfile;
            _leave = leave ?? (() => _session.Disconnect(Model));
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
            _readyItem = null;
            _moveLeftItem = null;
            _moveRightItem = null;
            _focusItem = null;
            _defaultItem = null;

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

            View.EndContent(!isSameScreen, isSameScreen ? selectedIndex : null,
                isSameScreen ? null : Model.RestoreFocusKey, _focusItem, _defaultItem);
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
                    _leave();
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
            if (_readyItem != null)
            {
                View.Select(_readyItem);
            }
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
                        _leave();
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

        private void OnSelectionChanged(CardRowHandle selected, bool fromMouse)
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
                        () => _session.OpenInstrumentPicker(Model), !Model.IsLocked);
                    break;
                case CardScreen.Position:
                    _moveLeftItem = View.AddButton(Localize.Key("Menu.DifficultySelect.Band.MoveLeft"),
                        () => MoveCard(-1), _session.CanMoveCard(Model, -1));
                    _moveRightItem = View.AddButton(Localize.Key("Menu.DifficultySelect.Band.MoveRight"),
                        () => MoveCard(1), _session.CanMoveCard(Model, 1));
                    AddDoneRow();
                    break;
                case CardScreen.Settings:
                    BuildSettings();
                    AddDoneRow();
                    break;
                case CardScreen.SettingOptions:
                    View.AddLabel(Model.SettingTitle, wrapText: true);
                    foreach (var option in Model.SettingOptions)
                    {
                        var row = View.AddButton(option.Label, () =>
                        {
                            option.Pick();
                            _session.PopScreen(Model);
                        }, wrapIfLong: true, textColor: option.IsCurrent ? CardView.READY_COLOR : null);
                        if (option.IsCurrent)
                        {
                            _defaultItem = row;
                        }
                    }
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
                if (Model.Player?.Profile.IsBot == true)
                {
                    _defaultItem = botsRow;
                }
            }

            string cancelKey = Model.IsJoining ? "Menu.DifficultySelect.Band.DropOut" : "Menu.Common.Cancel";
            View.AddButton(Localize.Key(cancelKey), () =>
            {
                if (Model.IsJoining)
                {
                    _leave();
                }
                else
                {
                    _session.PopScreen(Model);
                }
            }, style: CardRowStyle.Small);
        }

        private void AddProfileRow(YargProfile profile)
        {
            bool isCurrent = profile == Model.Player?.Profile;
            var row = View.AddButton(profile.Name, () => _chooseProfile(profile),
                style: CardRowStyle.Profile,
                height: CardView.PROFILE_ROW_HEIGHT,
                textColor: isCurrent ? CardView.READY_COLOR : null,
                avatar: profile);
            if (isCurrent)
            {
                _defaultItem = row;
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
            _readyItem = View.AddButton(Localize.Key("Menu.DifficultySelect.Band", readyKey), ToggleReady,
                style: CardRowStyle.Ready);
            if (Model.IsReady)
            {
                _defaultItem = _readyItem;
            }

            AddInstrumentRow(profile);

            bool canPickDifficulty = !Model.IsReady && Model.Difficulties.Count > 0;
            var diffRow = AddScreenRow(Localize.Key("Menu.DifficultySelect.Difficulty"),
                profile.CurrentDifficulty.ToLocalizedName(), CardScreen.Difficulty, canPickDifficulty);
            if (canPickDifficulty)
            {
                _defaultItem = diffRow;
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

            View.AddButton(Localize.Key("Menu.DifficultySelect.Band.DropOut"), _leave, style: CardRowStyle.Small);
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
            View.AddButton(displayName, () => _session.OpenInstrumentPicker(Model), !Model.IsReady,
                height: height,
                header: Localize.Key("Menu.DifficultySelect.Instrument"),
                ringTemplate: showRings ? _ringTemplate : null,
                ringInstruments: showRings ? instruments : null,
                ringCurrent: profile.CurrentInstrument,
                ringSong: _session.CurrentSong);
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
            var sameWay = movedLeft ? _moveLeftItem : _moveRightItem;
            var otherWay = movedLeft ? _moveRightItem : _moveLeftItem;
            View.TrySelect(_session.CanMoveCard(Model, direction) ? sameWay : otherWay);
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

                bool isCurrent = difficulty == current;
                var row = View.AddButton(difficulty.ToLocalizedName(), () =>
                {
                    _session.ConfirmDifficulty(Model, difficulty);
                    View.Select(_readyItem);
                }, textColor: isCurrent ? CardView.READY_COLOR : null);

                if (isCurrent)
                {
                    _defaultItem = row;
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
                    _focusItem = row;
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
                if (!IsAccessibility(modifier))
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
                if (IsAccessibility(modifier) && modifier != Modifier.RangeCompress)
                {
                    AddModifierToggle(profile, modifier);
                }
            }

            AddDoneRow();
        }

        private static bool IsAccessibility(Modifier modifier)
        {
            return (modifier & PlayerSelectionRules.ACCESSIBILITY_MODIFIERS) != 0;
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
                bool isCurrent = displayType == profile.OpenLaneDisplayType;
                var row = View.AddButton(displayType.ToLocalizedName(), () =>
                {
                    profile.OpenLaneDisplayType = displayType;
                    _session.PopScreen(Model);
                }, wrapIfLong: true, textColor: isCurrent ? CardView.READY_COLOR : null);

                if (isCurrent)
                {
                    _defaultItem = row;
                }
            }
        }

        private void BuildSettings()
        {
            var player = Model.Player;
            var profile = player.Profile;

            var modeOptions = new List<SettingOption>();
            foreach (var mode in ProfileSettingsCatalog.GAME_MODES)
            {
                bool isCurrent = mode == profile.GameMode;
                if (profile.IsBot || isCurrent || PlayerSelectionRules.IsModePlayable(player, mode))
                {
                    modeOptions.Add(new SettingOption(mode.ToLocalizedName(), isCurrent,
                        () => _session.ChangeInputMode(Model, mode)));
                }
            }

            AddChoiceRow(INPUT_MODE_KEY, profile.GameMode.ToLocalizedName(), modeOptions);

            if (profile.GameMode != GameMode.Vocals)
            {
                View.AddStepper(GetSettingLabel("NoteSpeed"),
                    () => profile.NoteSpeed.ToString(ProfileSettingsCatalog.NUMBER_FORMAT, CultureInfo.CurrentCulture),
                    d => profile.NoteSpeed = Step(profile.NoteSpeed, d, ProfileSettingsCatalog.NOTE_SPEED_STEP,
                        ProfileSettingsCatalog.NOTE_SPEED_MIN, ProfileSettingsCatalog.NOTE_SPEED_MAX),
                    "NoteSpeed");
                View.AddStepper(GetSettingLabel("HighwayLength"),
                    () => profile.HighwayLength.ToString(ProfileSettingsCatalog.NUMBER_FORMAT, CultureInfo.CurrentCulture),
                    d => profile.HighwayLength = Step(profile.HighwayLength, d, ProfileSettingsCatalog.HIGHWAY_LENGTH_STEP,
                        ProfileSettingsCatalog.HIGHWAY_LENGTH_STEP_MIN, ProfileSettingsCatalog.HIGHWAY_LENGTH_MAX),
                    "HighwayLength");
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
                            View.AddToggle(GetSettingLabel("MenuControl"), () => profile.CanControlMenus,
                                on => profile.CanControlMenus = on);
                            break;
                    }
                }
            }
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
            View.AddButton(value, () => _session.PushScreen(Model, CardScreen.SettingOptions, key, title, options),
                height: CardView.TWO_LINE_ROW_HEIGHT, allowTinyText: true, wrapIfLong: true,
                focusKey: key, header: title);
        }

        private void AddDoneRow()
        {
            View.AddButton(Localize.Key("Menu.DifficultySelect.Done"), () => _session.PopScreen(Model));
        }

        private CardRowHandle AddScreenRow(string header, string body, CardScreen screen, bool enabled = true,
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
