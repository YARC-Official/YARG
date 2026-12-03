using System;
using System.Collections.Generic;
using UnityEngine;
using YARG.Core;
using YARG.Core.Extensions;
using YARG.Core.Game;
using YARG.Localization;
using YARG.Menu.DifficultySelect;
using YARG.Menu.MusicLibrary;
using YARG.Menu.ProfileList;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Runs one band card: decides what each submenu shows, hands that to the card view, and reacts when the
    /// player uses it. Rules that involve other players go through <see cref="OvershellSession"/>. A card that
    /// is not seated, such as the in-use profile picker, passes its own handlers for choosing a profile and
    /// for leaving instead of using the session's.
    /// </summary>
    internal sealed class CardController
    {
        private const float MODIFIER_LINE_HEIGHT = 34f;

        // Instruments that share one difficulty ring get the same negative key, so they never clash with the
        // non-negative keys of instruments that keep their own ring.
        private const int DRUMS_RING_GROUP = -1;
        private const int VOCALS_RING_GROUP = -2;
        private const int PRO_GUITAR_RING_GROUP = -3;
        private const int PRO_BASS_RING_GROUP = -4;
        private static readonly Color WARNING_COLOR = new Color32(0xFB, 0x44, 0x3F, 0xFF);

        private readonly OvershellSession _session;
        private readonly Func<float> _getMaxCardHeight;
        private readonly DifficultyRing _ringTemplate;
        private readonly CardContent _content = new();
        private readonly SettingsRows _settingsRows;
        private readonly List<YargProfile> _peopleBuffer = new();
        private readonly List<YargProfile> _botBuffer = new();
        private readonly Action<YargProfile> _chooseProfile;
        private readonly Action _leave;

        private ColumnState _builtState;
        private CardMenuItem _editingItem;
        private CardMenuItem _readyItem;
        private CardMenuItem _moveLeftItem;
        private CardMenuItem _moveRightItem;

        public OvershellColumnModel Model { get; }
        public OvershellColumn View { get; }

        public CardController(OvershellSession session, OvershellColumnModel model, OvershellColumn view,
            Func<float> getMaxCardHeight, DifficultyRing ringTemplate = null,
            Action<YargProfile> chooseProfile = null, Action leave = null)
        {
            _session = session;
            _getMaxCardHeight = getMaxCardHeight;
            _ringTemplate = ringTemplate;
            _chooseProfile = chooseProfile ?? ChooseProfile;
            _leave = leave ?? Leave;
            _settingsRows = new SettingsRows(_content, session, model);
            Model = model;
            View = view;

            view.Clicked += OnClicked;
            view.SelectionChanged += OnSelectionChanged;
            model.RebuildRequested += Rebuild;
        }

        public void Rebuild()
        {
            var state = Model.State;
            bool isSameScreen = _builtState == state;
            int? rowIndexToRestore = isSameScreen ? View.SelectedIndex : null;
            string restoreFocusKey = isSameScreen ? null : Model.RestoreFocusKey;

            _editingItem = null;
            BuildContent(state, restoreFocusKey);
            _builtState = state;

            bool resetScroll = !isSameScreen;
            View.Show(_content, rowIndexToRestore, resetScroll);
            FitRows();
        }

        public void FitRows()
        {
            float maxCardHeight = _getMaxCardHeight();
            View.Fit(Model.IsCollapsed, maxCardHeight);
        }

        public bool Expand()
        {
            if (!Model.TryExpand())
            {
                return false;
            }

            RebuildFromCurrentTop();
            return true;
        }

        public void Confirm()
        {
            var selected = View.SelectedItem;
            bool isStepper = selected?.Kind == CardMenuItemKind.Stepper;
            if (!isStepper)
            {
                View.ConfirmSelection();
                return;
            }

            if (!StopEditing())
            {
                _editingItem = selected;
                View.SetEditing(selected, true);
            }
        }

        public void NavigateVertical(int direction, bool isRepeat)
        {
            if (_editingItem != null)
            {
                int stepDirection = -direction;
                View.Step(_editingItem, stepDirection);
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
            var selected = View.SelectedItem;
            bool isStepper = selected?.Kind == CardMenuItemKind.Stepper;
            if (!isStepper)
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

            switch (Model.State)
            {
                case ColumnState.ProfilePicker:
                case ColumnState.Instrument when Model.Depth == 0:
                    _leave();
                    break;
                case ColumnState.Main:
                    BackFromMain();
                    break;
                case ColumnState.SittingOut:
                    OpenInstrumentPicker();
                    break;
                default:
                    PopView();
                    break;
            }
        }

        private void BackFromMain()
        {
            if (Model.IsReady)
            {
                ToggleReady();
            }
            else if (Model.TryCollapse())
            {
                View.SlideDownAndCollapse(Rebuild);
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

        private void Leave()
        {
            _session.Disconnect(Model);
        }

        private void PopView()
        {
            _session.PopView(Model);
        }

        private void OpenInstrumentPicker()
        {
            _session.OpenInstrumentPicker(Model, canCancel: true);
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
            float riseStart = top - View.Card.rect.height;
            View.RiseFrom(riseStart);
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

            if (Model.State != ColumnState.Main)
            {
                if (onHeader)
                {
                    CloseFromHeader();
                }

                return;
            }

            if (Model.IsReady)
            {
                ToggleReady();
                return;
            }

            if (Expand())
            {
                return;
            }

            if (_session.IsEverywhere && onHeader)
            {
                Back();
            }
        }

        private void CloseFromHeader()
        {
            if (Model.State == ColumnState.ProfilePicker)
            {
                CancelProfilePicker();
                return;
            }

            if (!_session.CloseToCollapsed(Model))
            {
                return;
            }

            StopEditing();
            View.SlideDownAndCollapse(Rebuild);
        }

        private void OnSelectionChanged(CardMenuItem selected, bool fromMouse)
        {
            if (selected != _editingItem)
            {
                StopEditing();
            }

            if (fromMouse)
            {
                _session.FocusColumn(Model);
            }
        }

        private void BuildContent(ColumnState state, string restoreFocusKey)
        {
            _content.Clear();
            _readyItem = null;
            _moveLeftItem = null;
            _moveRightItem = null;

            bool isChoosingProfile = state is ColumnState.ProfilePicker or ColumnState.BotPicker;
            if (!isChoosingProfile)
            {
                _content.HeaderProfile = Model.Player.Profile;
                _content.IsHeaderReady = Model.IsReady;
            }

            switch (state)
            {
                case ColumnState.ProfilePicker:
                    BuildProfilePicker();
                    break;
                case ColumnState.BotPicker:
                    BuildBotPicker();
                    break;
                case ColumnState.Main:
                    BuildMain();
                    break;
                case ColumnState.Difficulty:
                    BuildDifficultyPicker();
                    break;
                case ColumnState.Instrument:
                    BuildInstrumentPicker();
                    break;
                case ColumnState.Adjustments:
                    BuildAdjustments();
                    break;
                case ColumnState.Modifiers:
                    BuildModifiers();
                    break;
                case ColumnState.Accessibility:
                    BuildAccessibility();
                    break;
                case ColumnState.OpenLane:
                    BuildOpenLane();
                    break;
                case ColumnState.SittingOut:
                    BuildSittingOut();
                    break;
                case ColumnState.Position:
                    BuildPosition();
                    break;
                case ColumnState.Settings:
                    BuildSettings();
                    break;
                case ColumnState.SettingOptions:
                    BuildSettingOptions();
                    break;
            }

            if (restoreFocusKey == null)
            {
                return;
            }

            foreach (var item in _content.Items)
            {
                if (item.FocusKey == restoreFocusKey)
                {
                    _content.DefaultItem = item;
                }
            }
        }

        private void BuildProfilePicker()
        {
            _content.HeaderText = Localize.Key("Menu.DifficultySelect.Band.ChooseProfile");

            _session.CollectChoosableProfiles(_peopleBuffer, _botBuffer);
            foreach (var profile in _peopleBuffer)
            {
                AddProfileRow(profile);
            }

            if (_botBuffer.Count > 0)
            {
                string key = nameof(ColumnState.BotPicker);
                var botsRow = _content.Add(CardMenuItem.Button(Localize.Key("Menu.ProfileList.Bots"),
                    () => _session.PushView(Model, ColumnState.BotPicker, key)));
                botsRow.FocusKey = key;

                bool isCurrentBot = Model.Player?.Profile.IsBot == true;
                bool isPersonFocused = _content.DefaultItem != null;
                if (isCurrentBot && !isPersonFocused)
                {
                    _content.DefaultItem = botsRow;
                }
            }

            string cancelKey = Model.IsJoining ? "Menu.DifficultySelect.Band.DropOut" : "Menu.Common.Cancel";
            var cancel = _content.Add(CardMenuItem.Button(Localize.Key(cancelKey), CancelProfilePicker));
            cancel.Style = CardRowStyle.Small;
        }

        private void BuildBotPicker()
        {
            _content.HeaderText = Localize.Key("Menu.ProfileList.Bots");

            _session.CollectChoosableProfiles(_peopleBuffer, _botBuffer);
            foreach (var profile in _botBuffer)
            {
                AddProfileRow(profile);
            }

            var cancel = _content.Add(CardMenuItem.Button(Localize.Key("Menu.Common.Cancel"), PopView));
            cancel.Style = CardRowStyle.Small;
        }

        private void CancelProfilePicker()
        {
            if (Model.IsJoining)
            {
                _leave();
                return;
            }

            PopView();
        }

        private void AddProfileRow(YargProfile profile)
        {
            var row = _content.Add(CardMenuItem.Button(profile.Name, () => _chooseProfile(profile)));
            row.Style = CardRowStyle.Profile;
            row.Height = OvershellColumn.PROFILE_ROW_HEIGHT;
            row.Avatar = profile;

            bool isCurrent = profile == Model.Player?.Profile;
            if (isCurrent)
            {
                row.TextColor = OvershellColumn.READY_COLOR;
                _content.DefaultItem = row;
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

        private void AddSongRows()
        {
            var profile = Model.Player.Profile;

            if (Model.MissingDevice != MissingDevice.None)
            {
                string warningKey = Model.MissingDevice == MissingDevice.Microphone ? "NoMicrophone" : "NoController";
                string warningText = Localize.Key("Menu.DifficultySelect.Band", warningKey);
                var warning = _content.Add(CardMenuItem.Label(warningText));
                warning.TextColor = WARNING_COLOR;
            }

            AddReadyRow();
            AddInstrumentRow(profile);
            AddDifficultyRow(profile);

            bool hasHarmonyParts = profile.CurrentInstrument == Instrument.Harmony && _session.MaxHarmonyPartCount > 1;
            if (hasHarmonyParts)
            {
                AddHarmonyPartRow(profile);
            }

            AddAdjustmentsRow(profile);
        }

        private void AddBandRows()
        {
            AddSettingsEntryRow();
            AddPositionRow();
            AddDropOutRow();
        }

        private void AddReadyRow()
        {
            string readyKey = Model.IsReady ? "Unready" : "Ready";
            string label = Localize.Key("Menu.DifficultySelect.Band", readyKey);
            _readyItem = _content.Add(CardMenuItem.Button(label, ToggleReady));
            _readyItem.Style = CardRowStyle.Ready;

            if (Model.IsReady)
            {
                _content.DefaultItem = _readyItem;
            }
        }

        private void AddInstrumentRow(YargProfile profile)
        {
            var instruments = CollectRingInstruments(profile.CurrentInstrument);
            bool showRings = _ringTemplate != null && instruments.Count > 0;

            float height = OvershellColumn.TWO_LINE_ROW_HEIGHT;
            if (showRings)
            {
                height += DifficultyItemRings.RingRowHeight(DifficultyItemRings.INSTRUMENT_RING_SIZE, instruments.Count);
            }

            string header = Localize.Key("Menu.DifficultySelect.Instrument");
            string displayName = PlayerSelectionRules.GetInstrumentDisplayName(
                profile.CurrentInstrument, profile.GameMode);
            bool canChangeInstrument = !Model.IsReady;
            var row = _content.Add(CardMenuItem.Button(header, displayName, OpenInstrumentPicker,
                canChangeInstrument));
            row.Height = height;

            if (showRings)
            {
                row.RingTemplate = _ringTemplate;
                row.RingInstruments = instruments;
                row.RingCurrent = profile.CurrentInstrument;
                row.RingSong = _session.CurrentSong;
            }
        }

        private List<Instrument> CollectRingInstruments(Instrument currentInstrument)
        {
            var ringInstruments = new List<Instrument>();
            var ringIndexByGroup = new Dictionary<int, int>();

            foreach (var instrument in _session.Instruments)
            {
                if (_session.GetInstrumentBlocker(Model, instrument, out _) != null)
                {
                    continue;
                }

                int groupKey = GetRingGroupKey(instrument);
                if (!ringIndexByGroup.TryGetValue(groupKey, out int ringIndex))
                {
                    ringIndexByGroup.Add(groupKey, ringInstruments.Count);
                    ringInstruments.Add(instrument);
                    continue;
                }

                // The player's own instrument represents its group, replacing whichever member came first.
                if (instrument == currentInstrument)
                {
                    ringInstruments[ringIndex] = instrument;
                }
            }

            return ringInstruments;
        }

        private static int GetRingGroupKey(Instrument instrument)
        {
            return instrument switch
            {
                Instrument.FourLaneDrums or
                Instrument.ProDrums or
                Instrument.FiveLaneDrums or
                Instrument.EliteDrums => DRUMS_RING_GROUP,

                Instrument.Vocals or
                Instrument.Harmony or
                Instrument.PartyVocals => VOCALS_RING_GROUP,

                Instrument.ProGuitar_17Fret or
                Instrument.ProGuitar_22Fret => PRO_GUITAR_RING_GROUP,

                Instrument.ProBass_17Fret or
                Instrument.ProBass_22Fret => PRO_BASS_RING_GROUP,

                _ => (int) instrument,
            };
        }

        private void AddDifficultyRow(YargProfile profile)
        {
            bool canPickDifficulty = !Model.IsReady && Model.Difficulties.Count > 0;
            string header = Localize.Key("Menu.DifficultySelect.Difficulty");
            string body = profile.CurrentDifficulty.ToLocalizedName();
            var row = AddStateRow(header, body, ColumnState.Difficulty, canPickDifficulty);

            if (canPickDifficulty)
            {
                _content.DefaultItem = row;
            }
        }

        private void AddHarmonyPartRow(YargProfile profile)
        {
            int partNumber = profile.HarmonyIndex + 1;
            string label = Localize.KeyFormat("Menu.DifficultySelect.Band.Part", partNumber);
            bool canChangePart = !Model.IsReady;
            _content.Add(CardMenuItem.Button(label, () => _session.CycleHarmonyPart(Model), canChangePart));
        }

        private void AddAdjustmentsRow(YargProfile profile)
        {
            string header = Localize.Key("Menu.DifficultySelect.Adjustments");
            string adjustments = PlayerSelectionRules.BuildAdjustmentsSummary(profile, Model.Modifiers,
                Model.ExcusableModifiers, out int optionCount);
            bool canAdjust = !Model.IsReady;
            float height = OvershellColumn.TWO_LINE_ROW_HEIGHT + Mathf.Max(0, optionCount - 1) * MODIFIER_LINE_HEIGHT;
            AddStateRow(header, adjustments, ColumnState.Adjustments, canAdjust, height);
        }

        private void AddSettingsEntryRow()
        {
            string key = nameof(ColumnState.Settings);
            bool canOpenSettings = !Model.IsReady;
            var row = _content.Add(CardMenuItem.Button(Localize.Key("Menu.DifficultySelect.Band.Settings"),
                () => _session.PushView(Model, ColumnState.Settings, key), canOpenSettings));
            row.FocusKey = key;
        }

        private void AddPositionRow()
        {
            string key = nameof(ColumnState.Position);
            var row = _content.Add(CardMenuItem.Button(Localize.Key("Menu.DifficultySelect.Band.Position"),
                () => _session.PushView(Model, ColumnState.Position, key)));
            row.FocusKey = key;
        }

        private void AddDropOutRow()
        {
            var dropOut = _content.Add(CardMenuItem.Button(Localize.Key("Menu.DifficultySelect.Band.DropOut"),
                _leave));
            dropOut.Style = CardRowStyle.Small;
        }

        private void BuildPosition()
        {
            bool canMoveLeft = _session.CanMoveColumn(Model, -1);
            bool canMoveRight = _session.CanMoveColumn(Model, 1);
            _moveLeftItem = _content.Add(CardMenuItem.Button(Localize.Key("Menu.DifficultySelect.Band.MoveLeft"),
                () => MoveColumn(-1), canMoveLeft));
            _moveRightItem = _content.Add(CardMenuItem.Button(Localize.Key("Menu.DifficultySelect.Band.MoveRight"),
                () => MoveColumn(1), canMoveRight));

            AddDoneRow();
        }

        private void MoveColumn(int direction)
        {
            if (!_session.MoveColumn(Model, direction))
            {
                return;
            }

            Rebuild();

            bool movedLeft = direction < 0;
            var sameWay = movedLeft ? _moveLeftItem : _moveRightItem;
            var otherWay = movedLeft ? _moveRightItem : _moveLeftItem;
            bool canMoveSameWayAgain = _session.CanMoveColumn(Model, direction);
            var next = canMoveSameWayAgain ? sameWay : otherWay;
            View.TrySelect(next);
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

                var row = _content.Add(CardMenuItem.Button(difficulty.ToLocalizedName(),
                    () => ConfirmDifficulty(difficulty)));
                if (difficulty == current)
                {
                    row.TextColor = OvershellColumn.READY_COLOR;
                    _content.DefaultItem = row;
                }
            }
        }

        private void ConfirmDifficulty(Difficulty difficulty)
        {
            _session.ConfirmDifficulty(Model, difficulty);
            View.Select(_readyItem);
        }

        private void BuildInstrumentPicker()
        {
            var profile = Model.Player.Profile;
            var song = _session.CurrentSong;
            bool isFirstScreen = Model.Depth == 0;

            bool anyPlayable = false;
            foreach (var instrument in _session.Instruments)
            {
                if (_session.GetInstrumentBlocker(Model, instrument, out var mode) != null)
                {
                    continue;
                }

                anyPlayable = true;
                string label = PlayerSelectionRules.GetInstrumentLabelWithTier(song, instrument, mode);
                var row = _content.Add(CardMenuItem.Button(label,
                    () => _session.PickInstrument(Model, instrument)));
                row.Height = OvershellColumn.TWO_LINE_ROW_HEIGHT;

                bool isCurrent = instrument == profile.CurrentInstrument;
                if (isCurrent && !isFirstScreen)
                {
                    _content.FocusItem = row;
                }
            }

            if (anyPlayable)
            {
                return;
            }

            var noInstruments = _content.Add(CardMenuItem.Label(
                Localize.Key("Menu.DifficultySelect.Band.NoPlayableInstruments")));
            noInstruments.WrapText = true;
            noInstruments.Height = OvershellColumn.TWO_LINE_ROW_HEIGHT;

            if (isFirstScreen)
            {
                AddBandRows();
            }
        }

        private void BuildAdjustments()
        {
            var profile = Model.Player.Profile;

            AddStateRow(Localize.Key("Menu.DifficultySelect.Modifiers"),
                PlayerSelectionRules.BuildModifierSummary(profile, Model.Modifiers, Model.ExcusableModifiers),
                ColumnState.Modifiers);

            if (PlayerSelectionRules.HasAccessibilityOptions(profile, Model.Modifiers))
            {
                AddStateRow(Localize.Key("Menu.DifficultySelect.Accessibility"),
                    PlayerSelectionRules.BuildAccessibilitySummary(profile, Model.Modifiers),
                    ColumnState.Accessibility);
            }

            AddDoneRow();
        }

        private void BuildModifiers()
        {
            var profile = Model.Player.Profile;

            foreach (var modifier in Model.Modifiers)
            {
                bool isAccessibility = (modifier & PlayerSelectionRules.ACCESSIBILITY_MODIFIERS) != 0;
                if (!isAccessibility)
                {
                    AddModifierToggle(profile, modifier);
                }
            }

            if (profile.GameMode == GameMode.ProKeys)
            {
                AddStateRow(Localize.Key("Menu.DifficultySelect.DedicatedOpenLane"),
                    profile.OpenLaneDisplayType.ToLocalizedName(), ColumnState.OpenLane);
            }

            AddDoneRow();
        }

        private void BuildAccessibility()
        {
            var profile = Model.Player.Profile;

            if (PlayerSelectionRules.SupportsLeftyFlip(profile.GameMode))
            {
                _content.Add(CardMenuItem.Toggle(Localize.Key("Menu.DifficultySelect.LeftyFlip"),
                    () => profile.LeftyFlip, on => profile.LeftyFlip = on));
            }

            if (PlayerSelectionRules.SupportsRangeShifts(profile.GameMode))
            {
                _content.Add(CardMenuItem.Toggle(Localize.Key("Menu.DifficultySelect.NoRangeShifts"),
                    () => PlayerSelectionRules.HasNoRangeShifts(profile, Model.Modifiers),
                    on => PlayerSelectionRules.SetNoRangeShifts(profile, Model.Modifiers, on)));
            }

            foreach (var modifier in Model.Modifiers)
            {
                bool isAccessibility = (modifier & PlayerSelectionRules.ACCESSIBILITY_MODIFIERS) != 0;
                bool isRangeCompress = modifier == Modifier.RangeCompress;
                if (isAccessibility && !isRangeCompress)
                {
                    AddModifierToggle(profile, modifier);
                }
            }

            AddDoneRow();
        }

        private void AddModifierToggle(YargProfile profile, Modifier modifier)
        {
            _content.Add(CardMenuItem.Toggle(modifier.ToLocalizedName(), () => profile.IsModifierActive(modifier),
                on =>
                {
                    if (on)
                    {
                        profile.AddSingleModifier(modifier);
                    }
                    else
                    {
                        profile.RemoveModifiers(modifier);
                    }
                }));
        }

        private void BuildOpenLane()
        {
            var profile = Model.Player.Profile;

            foreach (var displayType in ProfileSettingsCatalog.OPEN_LANE_DISPLAY_TYPES)
            {
                var row = _content.Add(CardMenuItem.Button(displayType.ToLocalizedName(), () =>
                {
                    profile.OpenLaneDisplayType = displayType;
                    PopView();
                }));
                row.WrapIfLong = true;

                if (displayType == profile.OpenLaneDisplayType)
                {
                    row.TextColor = OvershellColumn.READY_COLOR;
                    _content.DefaultItem = row;
                }
            }
        }

        private void BuildSittingOut()
        {
            bool canChooseInstrument = !Model.IsLocked;
            _content.Add(CardMenuItem.Button(Localize.Key("Menu.DifficultySelect.Band.SittingOut"),
                OpenInstrumentPicker, canChooseInstrument));
        }

        private void BuildSettings()
        {
            _settingsRows.AddAll();
            AddDoneRow();
        }

        private void BuildSettingOptions()
        {
            var title = _content.Add(CardMenuItem.Label(Model.SettingTitle));
            title.WrapIfLong = true;

            foreach (var option in Model.SettingOptions)
            {
                var row = _content.Add(CardMenuItem.Button(option.Label, () =>
                {
                    option.Pick();
                    PopView();
                }));
                row.WrapIfLong = true;

                if (option.IsCurrent)
                {
                    row.TextColor = OvershellColumn.READY_COLOR;
                    _content.DefaultItem = row;
                }
            }
        }

        private void AddDoneRow()
        {
            _content.Add(CardMenuItem.Button(Localize.Key("Menu.DifficultySelect.Done"), PopView));
        }

        private CardMenuItem AddStateRow(string header, string body, ColumnState state, bool enabled = true,
            float height = OvershellColumn.TWO_LINE_ROW_HEIGHT)
        {
            string key = state.ToString();
            var row = _content.Add(CardMenuItem.Button(header, body,
                () => _session.PushView(Model, state, key), enabled));
            row.Height = height;
            if (enabled)
            {
                row.FocusKey = key;
            }

            return row;
        }
    }
}
