using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using YARG.Core;
using YARG.Core.Extensions;
using YARG.Core.Game;
using YARG.Localization;
using YARG.Menu.DifficultySelect;
using YARG.Menu.MusicLibrary;
using YARG.Menu.ProfileList;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Runs one band card: decides what each submenu shows, hands that to the card view, and reacts when the
    /// player uses it. Rules that involve other players go through <see cref="OvershellSession"/>.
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
        private static readonly Color CAPTION_COLOR = new Color32(0xAA, 0xB8, 0xCC, 0xFF);

        private readonly OvershellSession _session;
        private readonly Func<float> _getMaxCardHeight;
        private readonly DifficultyRing _ringTemplate;
        private readonly CardContent _content = new();
        private readonly SettingsRows _settingsRows;
        private readonly List<GameMode> _activeModesBuffer = new();
        private readonly Action<YargProfile> _chooseProfile;
        private readonly Action _leave;

        private ColumnState _builtState;
        private CardMenuItem _editingItem;
        private CardMenuItem _readyItem;
        private CardMenuItem _difficultyItem;
        private CardMenuItem _moveLeftItem;
        private CardMenuItem _moveRightItem;

        public OvershellColumnModel Model { get; }
        public OvershellColumn View { get; }
        public ColumnState State => Model.State;
        public bool IsJoining => Model.IsJoining;
        public bool IsExpanded => Model.IsExpanded;
        public bool IsAtTopLevel => Model.IsAtTopLevel;

        private YargPlayer Player => Model.Player;
        private bool IsReady => Model.IsReady;

        /// <summary>
        /// Creates the card for a seated column. A card that is not seated, such as the in-use profile picker,
        /// passes <paramref name="chooseProfile"/> and <paramref name="leave"/> to handle its profile rows and
        /// cancel instead of the session.
        /// </summary>
        public CardController(OvershellSession session, OvershellColumnModel model, OvershellColumn view,
            Func<float> getMaxCardHeight, DifficultyRing ringTemplate = null,
            Action<YargProfile> chooseProfile = null, Action leave = null)
        {
            _session = session;
            _getMaxCardHeight = getMaxCardHeight;
            _ringTemplate = ringTemplate;
            _chooseProfile = chooseProfile ?? ChooseProfile;
            _leave = leave ?? Leave;
            Model = model;
            View = view;

            view.Clicked += OnClicked;
            view.SelectionChanged += OnSelectionChanged;
            model.RebuildRequested += Rebuild;

            _settingsRows = new SettingsRows(_content,
                (key, title, choices) => _session.PushView(Model, ColumnState.SettingOptions, key, title, choices),
                mode => _session.ChangeInputMode(Model, mode));
        }

        /// <summary>
        /// Builds the current screen again and shows it, keeping the selection if the screen did not change.
        /// </summary>
        public void Rebuild()
        {
            int? previousRowIndex = View.SelectedIndex;
            bool sameState = _builtState == State;

            _editingItem = null;
            BuildContent();

            _builtState = State;
            Model.ViewStack.RestoreFocusKey = null;

            int? rowIndexToRestore = sameState ? previousRowIndex : null;
            bool resetScroll = !sameState;
            View.Show(_content, rowIndexToRestore, resetScroll);
            FitRows();
        }

        /// <summary>
        /// Sizes the card to its rows, up to the height of the band area.
        /// </summary>
        public void FitRows()
        {
            View.Fit(Model.IsCollapsed, _getMaxCardHeight());
        }

        private void ChooseProfile(YargProfile profile)
        {
            if (_session.ChooseJoinProfile(Model, profile))
            {
                CompleteJoin();
            }
        }

        private void Leave()
        {
            _session.Disconnect(Model);
        }

        /// <summary>
        /// Shows the card once the player has a profile.
        /// </summary>
        private void CompleteJoin()
        {
            if (_session.IsEverywhere)
            {
                RebuildFromCurrentTop();
            }
            else
            {
                Rebuild();
            }
        }

        /// <summary>
        /// Turns this card into the profile picker shown when every free profile is in use.
        /// </summary>
        public void ShowProfilesInUse()
        {
            Model.ViewStack.SetRoot(ColumnState.ProfilePicker);
            Rebuild();
        }

        /// <summary>
        /// Opens a collapsed overshell card. Returns false if the card was already open.
        /// </summary>
        public bool Expand()
        {
            if (!_session.ExpandColumn(Model))
            {
                return false;
            }

            RebuildFromCurrentTop();
            return true;
        }

        /// <summary>
        /// Uses the selected row, or starts and stops editing it if it is a number.
        /// </summary>
        public void Confirm()
        {
            var selected = View.SelectedItem;
            if (selected is { Kind: CardMenuItemKind.Stepper })
            {
                if (!StopEditing())
                {
                    _editingItem = selected;
                    View.SetEditing(selected, true);
                }

                return;
            }

            View.ConfirmSelection();
        }

        /// <summary>
        /// Moves the selection up or down, or changes the number being edited.
        /// </summary>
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

        /// <summary>
        /// Changes the selected number with left and right. Returns false if the selected row is not a number.
        /// </summary>
        public bool AdjustSelection(int direction)
        {
            var selected = View.SelectedItem;
            if (selected is not { Kind: CardMenuItemKind.Stepper })
            {
                return false;
            }

            View.Step(selected, direction);
            return true;
        }

        /// <summary>
        /// Goes back one step: stops editing, closes a submenu, unreadies, collapses, or leaves the band.
        /// </summary>
        public void Back()
        {
            if (StopEditing())
            {
                return;
            }

            bool isFirstScreen = State == ColumnState.ProfilePicker ||
                (State == ColumnState.Instrument && Model.ViewStack.Depth == 0);
            if (isFirstScreen)
            {
                _leave();
                return;
            }

            if (State == ColumnState.Main)
            {
                if (IsReady)
                {
                    ToggleReady();
                }
                else if (_session.CollapseColumn(Model))
                {
                    View.SlideDownAndCollapse(Rebuild);
                }

                return;
            }

            if (State == ColumnState.SittingOut)
            {
                _session.OpenInstrumentPicker(Model, canCancel: true);
                return;
            }

            _session.PopView(Model);
        }

        private void ToggleReady()
        {
            if (_session.ToggleReady(Model))
            {
                ApplyReadyVisuals();
            }
        }

        /// <summary>
        /// Shows the card after the player's state changed between ready and not ready.
        /// </summary>
        private void ApplyReadyVisuals()
        {
            if (IsReady)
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

        /// <summary>
        /// Rebuilds the card, then slides it up from where its top edge was before.
        /// </summary>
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

            if (State != ColumnState.Main)
            {
                if (onHeader)
                {
                    CloseFromHeader();
                }

                return;
            }

            if (IsReady)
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

        /// <summary>
        /// Closes whatever screen the card is on: cancels the profile picker, or collapses an overshell card
        /// from any submenu.
        /// </summary>
        private void CloseFromHeader()
        {
            if (State == ColumnState.ProfilePicker)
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
            if (_editingItem != null && selected != _editingItem)
            {
                StopEditing();
            }

            if (fromMouse)
            {
                _session.FocusColumn(Model);
            }
        }

        private void BuildContent()
        {
            _content.Clear();
            _readyItem = null;
            _difficultyItem = null;
            _moveLeftItem = null;
            _moveRightItem = null;

            switch (State)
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

            if (_content.DefaultItem == null && IsReady)
            {
                _content.DefaultItem = _readyItem;
            }

            _content.DefaultItem ??= _difficultyItem;
        }

        private void SetPlayerHeading()
        {
            _content.HeaderProfile = Player.Profile;
            _content.IsHeaderReady = Model.IsReady;
        }

        private void PopView()
        {
            _session.PopView(Model);
        }

        private void OpenInstrumentPicker()
        {
            _session.OpenInstrumentPicker(Model, canCancel: true);
        }

        private void BuildProfilePicker()
        {
            _content.HeaderText = Localize.Key("Menu.DifficultySelect.Band.ChooseProfile");

            bool hasBots = false;
            var profiles = PlayerContainer.Profiles;
            foreach (var profile in profiles)
            {
                if (_session.IsTemporaryProfile(profile))
                {
                    continue;
                }

                if (profile.IsBot)
                {
                    hasBots = true;
                }
                else
                {
                    AddProfileRow(profile);
                }
            }

            if (hasBots)
            {
                string key = nameof(ColumnState.BotPicker);
                var botsRow = _content.Add(CardMenuItem.Button(Localize.Key("Menu.ProfileList.Bots"),
                    () => _session.PushView(Model, ColumnState.BotPicker, key)));

                bool isReturningFromBots = Model.ViewStack.RestoreFocusKey == key;
                bool isCurrentBot = Player != null && Player.Profile.IsBot;
                bool shouldFocusCurrentBot = isCurrentBot && _content.DefaultItem == null;
                if (isReturningFromBots || shouldFocusCurrentBot)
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

            foreach (var profile in PlayerContainer.Profiles)
            {
                if (profile.IsBot && !_session.IsTemporaryProfile(profile))
                {
                    AddProfileRow(profile);
                }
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
            bool isCurrent = Player != null && profile == Player.Profile;

            Action choose = () => _chooseProfile(profile);
            var row = _content.Add(CardMenuItem.Button(profile.Name, choose));
            row.Style = CardRowStyle.Profile;
            row.Height = OvershellColumn.PROFILE_ROW_HEIGHT;
            row.Avatar = profile;

            if (isCurrent)
            {
                row.TextColor = OvershellColumn.READY_COLOR;
                _content.DefaultItem = row;
            }
        }

        private void BuildMain()
        {
            var profile = Player.Profile;

            SetPlayerHeading();

            if (Model.IsCollapsed)
            {
                return;
            }

            if (_session.IsEverywhere)
            {
                AddSettingsEntryRow();
                AddPositionRow();
                AddDropOutRow();
                return;
            }

            if (Model.MissingDevice != MissingDevice.None)
            {
                string warningKey = Model.MissingDevice == MissingDevice.Microphone ? "NoMicrophone" : "NoController";
                string warningText = Localize.Key("Menu.DifficultySelect.Band", warningKey);
                var warning = _content.Add(CardMenuItem.Label(warningText));
                warning.TextColor = WARNING_COLOR;
            }

            AddReadyRow();
            AddInstrumentRow();
            AddDifficultyRow(profile);

            bool hasHarmonyParts = profile.CurrentInstrument == Instrument.Harmony && _session.MaxHarmonyPartCount > 1;
            if (hasHarmonyParts)
            {
                AddHarmonyPartRow(profile);
            }

            AddAdjustmentsRow(profile);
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
        }

        private void AddDifficultyRow(YargProfile profile)
        {
            bool canPickDifficulty = !Model.IsReady && Model.Difficulties.Count > 0;
            string header = Localize.Key("Menu.DifficultySelect.Difficulty");
            string body = profile.CurrentDifficulty.ToLocalizedName();
            var difficulty = AddStateRow(header, body, ColumnState.Difficulty, canPickDifficulty);
            if (canPickDifficulty)
            {
                _difficultyItem = difficulty;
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
            float height = MultiLineHeight(optionCount);
            AddStateRow(header, adjustments, ColumnState.Adjustments, canAdjust, height);
        }

        private void AddDropOutRow()
        {
            var dropOut = _content.Add(CardMenuItem.Button(Localize.Key("Menu.DifficultySelect.Band.DropOut"),
                _leave));
            dropOut.Style = CardRowStyle.Small;
        }

        private void AddPositionRow()
        {
            var row = _content.Add(CardMenuItem.Button(Localize.Key("Menu.DifficultySelect.Band.Position"),
                () => _session.PushView(Model, ColumnState.Position, nameof(ColumnState.Position))));
            if (Model.ViewStack.RestoreFocusKey == nameof(ColumnState.Position))
            {
                _content.DefaultItem = row;
            }
        }

        private void AddSettingsEntryRow()
        {
            var row = _content.Add(CardMenuItem.Button(Localize.Key("Menu.DifficultySelect.Band.Settings"),
                () => _session.PushView(Model, ColumnState.Settings, nameof(ColumnState.Settings)), !Model.IsReady));
            if (Model.ViewStack.RestoreFocusKey == nameof(ColumnState.Settings))
            {
                _content.DefaultItem = row;
            }
        }

        private void BuildPosition()
        {
            SetPlayerHeading();

            _moveLeftItem = _content.Add(CardMenuItem.Button(Localize.Key("Menu.DifficultySelect.Band.MoveLeft"),
                () => MoveColumn(-1), _session.CanMoveColumn(Model, -1)));
            _moveRightItem = _content.Add(CardMenuItem.Button(Localize.Key("Menu.DifficultySelect.Band.MoveRight"),
                () => MoveColumn(1), _session.CanMoveColumn(Model, 1)));

            _content.Add(CardMenuItem.Button(Localize.Key("Menu.DifficultySelect.Done"), PopView));
        }

        private void MoveColumn(int direction)
        {
            if (!_session.MoveColumn(Model, direction))
            {
                return;
            }

            Rebuild();

            var sameWay = direction < 0 ? _moveLeftItem : _moveRightItem;
            var otherWay = direction < 0 ? _moveRightItem : _moveLeftItem;
            bool canMoveSameWayAgain = _session.CanMoveColumn(Model, direction);
            View.TrySelect(canMoveSameWayAgain ? sameWay : otherWay);
        }

        private void AddInstrumentRow()
        {
            var profile = Player.Profile;
            var song = _session.CurrentSong;
            var unblockedInstruments =
                _session.Instruments.Where(instrument => _session.GetInstrumentBlocker(Model, instrument, out _) == null);
            var instruments = CollapseSharedDifficultyInstruments(unblockedInstruments, profile.CurrentInstrument);
            bool showRings = _ringTemplate != null && instruments.Count > 0;

            float height = OvershellColumn.TWO_LINE_ROW_HEIGHT;
            if (showRings)
            {
                height += DifficultyItemRings.RingRowHeight(DifficultyItemRings.INSTRUMENT_RING_SIZE, instruments.Count);
            }

            string displayName = PlayerSelectionRules.GetInstrumentDisplayName(
                profile.CurrentInstrument, profile.GameMode);
            var row = _content.Add(CardMenuItem.Button(Localize.Key("Menu.DifficultySelect.Instrument"),
                displayName, OpenInstrumentPicker, !Model.IsReady));
            row.Height = height;

            if (showRings)
            {
                row.RingTemplate = _ringTemplate;
                row.RingInstruments = instruments;
                row.RingCurrent = profile.CurrentInstrument;
                row.RingSong = song;
            }
        }

        private static List<Instrument> CollapseSharedDifficultyInstruments(IEnumerable<Instrument> instruments,
            Instrument currentInstrument)
        {
            var ringInstruments = new List<Instrument>();
            var seenGroupKeys = new HashSet<int>();

            foreach (var instrument in instruments)
            {
                int groupKey = GetRingGroupKey(instrument);
                bool isFirstInGroup = seenGroupKeys.Add(groupKey);
                if (isFirstInGroup)
                {
                    ringInstruments.Add(instrument);
                    continue;
                }

                if (instrument != currentInstrument)
                {
                    continue;
                }

                // The player's own instrument represents its group, replacing whichever member came first.
                int groupIndex = ringInstruments.FindIndex(item => GetRingGroupKey(item) == groupKey);
                if (groupIndex >= 0)
                {
                    ringInstruments[groupIndex] = currentInstrument;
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

        private void BuildDifficultyPicker()
        {
            SetPlayerHeading();

            var current = Player.Profile.CurrentDifficulty;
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
            var profile = Player.Profile;

            SetPlayerHeading();
            var song = _session.CurrentSong;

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

                if (instrument == profile.CurrentInstrument && Model.ViewStack.Depth > 0)
                {
                    _content.FocusItem = row;
                }
            }

            if (!anyPlayable)
            {
                var label = _content.Add(CardMenuItem.Label(
                    Localize.Key("Menu.DifficultySelect.Band.NoPlayableInstruments")));
                label.WrapText = true;
                label.Height = OvershellColumn.TWO_LINE_ROW_HEIGHT;

                bool isFirstScreen = Model.ViewStack.Depth == 0;
                if (isFirstScreen)
                {
                    AddSettingsEntryRow();
                    AddPositionRow();
                    AddDropOutRow();
                }
            }
        }

        private void BuildAdjustments()
        {
            var profile = Player.Profile;

            SetPlayerHeading();

            AddStateRow(Localize.Key("Menu.DifficultySelect.Modifiers"),
                PlayerSelectionRules.BuildModifierSummary(profile, Model.Modifiers, Model.ExcusableModifiers),
                ColumnState.Modifiers);

            CollectActiveSettingsModes(_activeModesBuffer);
            if (PlayerSelectionRules.HasAccessibilityOptions(_activeModesBuffer, Model.Modifiers))
            {
                AddStateRow(Localize.Key("Menu.DifficultySelect.Accessibility"),
                    PlayerSelectionRules.BuildAccessibilitySummary(profile, Model.Modifiers),
                    ColumnState.Accessibility);
            }

            _content.Add(CardMenuItem.Button(Localize.Key("Menu.DifficultySelect.Done"), PopView));
        }

        private void BuildModifiers()
        {
            var profile = Player.Profile;

            SetPlayerHeading();

            foreach (var modifier in Model.Modifiers)
            {
                if ((modifier & PlayerSelectionRules.ACCESSIBILITY_MODIFIERS) == 0)
                {
                    AddModifierToggle(profile, modifier);
                }
            }

            CollectActiveSettingsModes(_activeModesBuffer);
            if (_activeModesBuffer.Contains(GameMode.ProKeys))
            {
                AddStateRow(Localize.Key("Menu.DifficultySelect.DedicatedOpenLane"),
                    profile.OpenLaneDisplayType.ToLocalizedName(), ColumnState.OpenLane);
            }

            _content.Add(CardMenuItem.Button(Localize.Key("Menu.DifficultySelect.Done"), PopView));
        }

        private void BuildAccessibility()
        {
            var profile = Player.Profile;

            SetPlayerHeading();
            CollectActiveSettingsModes(_activeModesBuffer);

            if (_activeModesBuffer.Any(PlayerSelectionRules.SupportsLeftyFlip))
            {
                _content.Add(CardMenuItem.Toggle(Localize.Key("Menu.DifficultySelect.LeftyFlip"),
                    () => profile.LeftyFlip, on => profile.LeftyFlip = on));
            }

            if (_activeModesBuffer.Any(PlayerSelectionRules.SupportsRangeShifts))
            {
                _content.Add(CardMenuItem.Toggle(Localize.Key("Menu.DifficultySelect.NoRangeShifts"),
                    () => PlayerSelectionRules.HasNoRangeShifts(profile, Model.Modifiers),
                    on => PlayerSelectionRules.SetNoRangeShifts(profile, Model.Modifiers, on)));
            }

            foreach (var modifier in Model.Modifiers)
            {
                bool isAccessibility = (modifier & PlayerSelectionRules.ACCESSIBILITY_MODIFIERS) != 0;
                if (isAccessibility && modifier != Modifier.RangeCompress)
                {
                    AddModifierToggle(profile, modifier);
                }
            }

            _content.Add(CardMenuItem.Button(Localize.Key("Menu.DifficultySelect.Done"), PopView));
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
            var profile = Player.Profile;

            SetPlayerHeading();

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
            SetPlayerHeading();
            _content.Add(CardMenuItem.Button(Localize.Key("Menu.DifficultySelect.Band.SittingOut"),
                OpenInstrumentPicker, !Model.IsLocked));
        }

        private void CollectActiveSettingsModes(List<GameMode> destination)
        {
            destination.Clear();
            destination.Add(Player.Profile.GameMode);
        }

        private void BuildSettings()
        {
            SetPlayerHeading();
            CollectActiveSettingsModes(_activeModesBuffer);
            _settingsRows.AddInputModeRow(Player, Model.ViewStack.RestoreFocusKey);
            _settingsRows.AddAll(Player, _activeModesBuffer, Model.ViewStack.RestoreFocusKey);

            _content.Add(CardMenuItem.Button(Localize.Key("Menu.DifficultySelect.Done"), PopView));
        }

        private void BuildSettingOptions()
        {
            SetPlayerHeading();

            _content.Add(CardMenuItem.Label(Model.ViewStack.SettingTitle)).WrapIfLong = true;

            foreach (var option in Model.ViewStack.SettingOptions)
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

        private CardMenuItem AddStateRow(string header, string body, ColumnState state, bool enabled = true,
            float height = OvershellColumn.TWO_LINE_ROW_HEIGHT)
        {
            string key = state.ToString();
            var row = _content.Add(CardMenuItem.Button(header, body,
                () => _session.PushView(Model, state, key), enabled));
            row.Height = height;
            if (enabled && Model.ViewStack.RestoreFocusKey == key)
            {
                _content.DefaultItem = row;
            }

            return row;
        }

        private static float MultiLineHeight(int lineCount)
        {
            return OvershellColumn.TWO_LINE_ROW_HEIGHT + Mathf.Max(0, lineCount - 1) * MODIFIER_LINE_HEIGHT;
        }
    }
}
