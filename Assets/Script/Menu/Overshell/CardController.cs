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
using YARG.Scores;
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
        internal static readonly Color WARNING_COLOR = new Color32(0xFB, 0x44, 0x3F, 0xFF);
        private static readonly Color IGNORE_COLOR = new Color32(0xFF, 0x8C, 0x1A, 0xFF);

        private readonly OvershellSession _session;
        private readonly DifficultyRing _ringTemplate;
        private readonly MicrophonesScreen _microphones;

        private CardScreen _builtScreen;
        private CardRow _editingItem;

        public CardModel Model { get; }
        public CardView View { get; }

        public event Action Rebuilt;

        public CardController(OvershellSession session, CardModel model, CardView view,
            DifficultyRing ringTemplate)
        {
            _session = session;
            _ringTemplate = ringTemplate;
            _microphones = new MicrophonesScreen(session, model, view, FitRows);
            Model = model;
            View = view;

            view.Clicked += OnClicked;
            view.SelectionChanged += OnSelectionChanged;
        }

        public void Rebuild()
        {
            var screen = Model.Screen;
            bool isSameScreen = _builtScreen == screen;
            int? selectedIndex = View.SelectedIndex;

            _editingItem = null;

            string headerText = screen switch
            {
                CardScreen.ProfilePicker => Localize.Key("Menu.DifficultySelect.Band.ChooseProfile"),
                CardScreen.BotPicker     => Localize.Key("Menu.ProfileList.Bots"),
                _                        => null,
            };

            var headerProfile = headerText == null ? Model.Player.Profile : null;
            View.BeginContent(
                headerText: headerText,
                headerProfile: headerProfile,
                isHeaderReady: headerProfile != null && Model.IsReady);
            UpdateMicrophoneListening(screen);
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
            Rebuilt?.Invoke();
        }

        public void FitRows() => View.Fit(Model.IsCollapsed);

        public void TickMicrophones()
        {
            if (_builtScreen == CardScreen.Microphones)
            {
                _microphones.UpdateMeters();
            }

            UpdateMicrophoneActivity();
        }

        private void UpdateMicrophoneActivity()
        {
            float level = 0f;
            if (_session.IsShowingCards && !Model.IsJoining)
            {
                level = _session.Microphones.LevelOfPlayer(Model.Player);
            }

            View.SetMicLevel(level);
        }

        private void UpdateMicrophoneListening(CardScreen screen)
        {
            if (screen == CardScreen.Microphones)
            {
                _session.StartMicrophoneListening(Model);
            }
            else
            {
                _session.StopMicrophoneListening(Model);
            }
        }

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
                    OpenInstrumentPicker();
                    break;
                case CardScreen.Microphones:
                    BackFromMicrophones();
                    break;
                default:
                    PopScreen();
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
            if (!_session.IsEverywhere || !Model.IsExpanded || Model.IsJoining)
            {
                return;
            }

            Model.Reset(CardReadiness.Collapsed, CardPhase.Playing);
            StopEditing();
            View.SlideDownAndCollapse(Rebuild);
        }

        private void PushScreen(CardScreen screen, string focusKey)
        {
            Model.Push(screen, focusKey);
            ShowChangedScreen();
        }

        private void PopScreen()
        {
            if (Model.Pop())
            {
                ShowChangedScreen();
            }
        }

        private void ShowChangedScreen()
        {
            if (Model.Readiness == CardReadiness.Collapsed)
            {
                Model.Readiness = CardReadiness.Open;
            }

            RebuildFromCurrentTop();
            _session.NotifyBandStatusChanged();
        }

        private void OpenInstrumentPicker()
        {
            if (_session.IsLocked(Model))
            {
                return;
            }

            if (Model.IsReady)
            {
                Model.Readiness = CardReadiness.Open;
            }

            PushScreen(CardScreen.Instrument, nameof(CardScreen.Instrument));
        }

        private void ChooseProfile(YargProfile profile)
        {
            if (!_session.ChooseProfile(Model, profile))
            {
                return;
            }

            RebuildFromCurrentTop();
        }

        private void ToggleReady()
        {
            if (!_session.ToggleReady(Model))
            {
                Rebuild();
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
            View.AnimateFromTopEdge(topEdge);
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

            if (Expand())
            {
                return;
            }

            if (_session.IsEverywhere && onHeader)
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

            if (_builtScreen == CardScreen.Microphones)
            {
                _microphones.OnSelectionChanged(selected);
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
                case CardScreen.Highway:
                    BuildHighway();
                    break;
                case CardScreen.Microphones:
                    BuildMicrophones();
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

            ReadyBlocker? blocker = null;
            if (!_session.IsEverywhere)
            {
                blocker = Model.IsReady ? null : _session.GetReadyBlocker(Model);
                AddSongRows(blocker);
            }

            AddBandRows(blocker);
        }

        private void BuildSittingOut()
        {
            View.AddButton(
                body: Localize.Key("Menu.DifficultySelect.Band.SittingOut"),
                picked: OpenInstrumentPicker,
                enabled: !_session.IsLocked(Model));
        }

        private void BuildProfilePicker()
        {
            var device = Model.Join.Device;

            if (device != null)
            {
                View.AddLabel(device.displayName);
            }

            foreach (var profile in _session.ChoosableProfilesFor(Model)
                .Where(profile => !profile.IsBot)
                .OrderByDescending(profile => profile.LastUsed)
                .ThenBy(profile => profile.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                AddProfileRow(profile);
            }

            int botCount = _session.ChoosableProfilesFor(Model).Count(profile => profile.IsBot);
            if (botCount > 0)
            {
                AddBotsRow(botCount);
            }

            if (device != null)
            {
                AddIgnoreDeviceRow();
            }

            AddDropOutRow();
        }

        private void AddBotsRow(int botCount)
        {
            string available = Localize.KeyFormat("Menu.DifficultySelect.Band.BotsAvailable", botCount);
            var botsRow = AddScreenRow(
                header: Localize.Key("Menu.ProfileList.Bots"),
                body: available,
                screen: CardScreen.BotPicker);
            if (Model.Player.Profile.IsBot)
            {
                View.MarkDefault(botsRow);
            }
        }

        private void AddIgnoreDeviceRow()
        {
            string label = Localize.Key("Menu.DifficultySelect.Band.IgnoreDevice");
            var row = View.AddButton(
                body: label,
                picked: IgnoreDevice,
                style: CardRowStyle.Small);
            row.Item.SetAccentColors(
                textColor: IGNORE_COLOR,
                selectedTextColor: Color.white);
        }

        private void IgnoreDevice()
        {
            _session.IgnoreDevice(Model);

            string notice = Localize.Key("Menu.DifficultySelect.Band.DeviceIgnored");
            ToastManager.ToastInformation(notice);
        }

        private void BuildBotPicker()
        {
            foreach (var profile in _session.ChoosableProfilesFor(Model)
                .Where(profile => profile.IsBot)
                .OrderBy(profile => profile.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                AddProfileRow(profile);
            }

            View.AddButton(
                body: Localize.Key("Menu.Common.Cancel"),
                picked: PopScreen,
                style: CardRowStyle.Small);
        }

        private void AddProfileRow(YargProfile profile)
        {
            var row = View.AddProfileButton(profile, () => ChooseProfile(profile));
            if (profile == Model.Player.Profile)
            {
                View.MarkDefault(row);
            }
        }

        private void AddSongRows(ReadyBlocker? blocker)
        {
            var profile = Model.Player.Profile;
            if (blocker.HasValue && blocker.Value.Place == ReadyBlockerPlace.TopLabel)
            {
                View.AddLabel(blocker.Value.Text, textColor: WARNING_COLOR, wrapText: true);
            }
            else if (!blocker.HasValue)
            {
                AddMissingMicrophonesWarning();
                string readyKey = Model.IsReady ? "Unready" : "Ready";
                var readyRow = View.AddButton(
                    body: Localize.Key("Menu.DifficultySelect.Band", readyKey),
                    picked: ToggleReady,
                    style: CardRowStyle.Ready,
                    focusKey: READY_KEY);
                View.MarkDefault(readyRow);
            }

            var instruments = GetPickableInstruments();
            if (instruments.Count > 0)
            {
                AddInstrumentRow(profile, instruments, blocker);

                AddScreenRow(
                    header: Localize.Key("Menu.DifficultySelect.Difficulty"),
                    body: profile.CurrentDifficulty.ToLocalizedName(),
                    screen: CardScreen.Difficulty,
                    enabled: !Model.IsReady && Model.Difficulties.Count > 0);
            }

            string adjustments = PlayerSelectionRules.BuildCardAdjustmentsSummary(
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

        private void AddMissingMicrophonesWarning()
        {
            var player = Model.Player;
            var devices = player.DeviceInfo;
            if (player.Profile.GameMode != GameMode.Vocals || player.Profile.IsBot || player.IsReplay ||
                devices.UnresolvedMicrophones.Count == 0)
            {
                return;
            }

            View.AddLabel(Localize.KeyFormat("Menu.DifficultySelect.WarningMissingBoundMicrophones",
                devices.Microphones.Count, devices.Microphones.Count + devices.UnresolvedMicrophones.Count,
                string.Join(", ", devices.UnresolvedMicrophones.Select(mic => mic.Name))), textColor: WARNING_COLOR);
        }

        private void AddBandRows(ReadyBlocker? blocker)
        {
            AddMicrophonesRow(blocker);

            string settingsKey = nameof(CardScreen.Settings);
            View.AddButton(
                body: Localize.Key("Menu.DifficultySelect.Band.Settings"),
                picked: () => PushScreen(CardScreen.Settings, settingsKey),
                enabled: !Model.IsReady,
                focusKey: settingsKey);

            AddDropOutRow();
        }

        private void AddDropOutRow()
        {
            View.AddButton(
                body: Localize.Key("Menu.DifficultySelect.Band.DropOut"),
                picked: () => _session.Disconnect(Model),
                style: CardRowStyle.Small);
        }

        private List<Instrument> GetPickableInstruments()
        {
            return _session.Instruments
                .Where(instrument => _session.CanPickInstrument(Model, instrument))
                .ToList();
        }

        private readonly struct BlockerRowBody
        {
            public readonly string Body;
            public readonly Color? BodyColor;
            public readonly bool WrapIfLong;

            public BlockerRowBody(string body, Color? bodyColor, bool wrapIfLong)
            {
                Body = body;
                BodyColor = bodyColor;
                WrapIfLong = wrapIfLong;
            }
        }

        private static BlockerRowBody GetBlockerRowBody(string normalBody, ReadyBlocker? blocker,
            ReadyBlockerPlace place)
        {
            if (blocker.HasValue && blocker.Value.Place == place)
            {
                return new BlockerRowBody(
                    body: blocker.Value.Text,
                    bodyColor: WARNING_COLOR,
                    wrapIfLong: true);
            }

            return new BlockerRowBody(
                body: normalBody,
                bodyColor: null,
                wrapIfLong: false);
        }

        private void AddInstrumentRow(YargProfile profile, List<Instrument> instruments, ReadyBlocker? blocker)
        {
            SortInstrumentsByNativeFirst(instruments, profile.GameMode);

            bool showRings = _ringTemplate != null;
            float height = CardView.TWO_LINE_ROW_HEIGHT;
            if (showRings)
            {
                height += DifficultyItemRings.RingRowHeight(DifficultyItemRings.INSTRUMENT_RING_SIZE, instruments.Count);
            }

            var selected = profile.CurrentInstrument;
            string displayName = PlayerSelectionRules.GetInstrumentDisplayName(selected, profile.GameMode);
            if (selected == Instrument.PartyVocals)
            {
                var leader = _session.VocalChartLeader(Model);
                var requested = VocalChartSelector.ForPreference(leader.Player.Profile.PartyVocalsChartPreference);
                var resolved = VocalChartSelector.TryResolve(_session.CurrentSong, requested, out var effective);
                selected = (resolved ? effective : requested).ToSourceInstrument();
                int index = instruments.IndexOf(Instrument.PartyVocals);
                if (index >= 0) instruments[index] = selected;
                displayName = (resolved ? effective : requested).ToLocalizedName();
                if (resolved && effective != requested)
                    displayName += " " + Localize.Key("Menu.DifficultySelect.ChartFallback");
                if (leader != Model)
                    displayName += " " + Localize.KeyFormat("Menu.DifficultySelect.ChartFollowing", leader.Player.Profile.Name);
            }

            var rowBody = GetBlockerRowBody(
                normalBody: displayName,
                blocker: blocker,
                place: ReadyBlockerPlace.InstrumentRow);

            var row = View.AddButton(
                body: rowBody.Body,
                picked: OpenInstrumentPicker,
                enabled: !Model.IsReady,
                style: CardRowStyle.Instrument,
                height: height,
                wrapIfLong: rowBody.WrapIfLong,
                header: Localize.Key("Menu.DifficultySelect.Instrument"),
                bodyColor: rowBody.BodyColor);
            if (showRings)
            {
                row.Item.GetComponent<DifficultyItemRings>()
                    .ShowInstrumentTiers(_ringTemplate, instruments, selected, _session.CurrentSong);
            }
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

            Rebuild();
            bool movedLeft = direction < 0;
            string sameWay = movedLeft ? MOVE_LEFT_KEY : MOVE_RIGHT_KEY;
            string otherWay = movedLeft ? MOVE_RIGHT_KEY : MOVE_LEFT_KEY;
            View.Select(_session.CanMoveCard(Model, direction) ? sameWay : otherWay);
        }

        private void BuildDifficultyPicker()
        {
            var profile = Model.Player.Profile;
            var current = profile.CurrentDifficulty;
            foreach (var difficulty in EnumExtensions<Difficulty>.Values)
            {
                if (!Model.Difficulties.Contains(difficulty))
                {
                    continue;
                }

                var row = View.AddButton(
                    body: difficulty.ToLocalizedName(),
                    picked: () => ConfirmDifficulty(difficulty));
                View.ReserveHighScoreBadgeSpace(row);

                if (_session.CurrentSong != null)
                {
                    var highScore = ScoreContainer.GetPreferredHighScoreForDifficulty(
                        _session.CurrentSong.Hash, profile.Id, profile.CurrentInstrument, difficulty);
                    if (highScore != null)
                    {
                        View.AddHighScoreBadge(row, new ViewType.ScoreInfo(highScore));
                    }
                }

                if (difficulty == current)
                {
                    View.MarkCurrent(row);
                }
            }
        }

        private void ConfirmDifficulty(Difficulty difficulty)
        {
            var profile = Model.Player.Profile;
            profile.CurrentDifficulty = difficulty;
            profile.DifficultyFallback = difficulty;
            Model.ReturnHome();
            ShowChangedScreen();
            View.Select(READY_KEY);
        }

        private void BuildInstrumentPicker()
        {
            var profile = Model.Player.Profile;
            bool isFirstScreen = Model.IsAtHome;
            bool anyPlayable = false;

            var instruments = new List<Instrument>(_session.Instruments);

            SortInstrumentsByNativeFirst(instruments, profile.GameMode);

            foreach (var instrument in instruments)
            {
                if (!_session.CanPickInstrument(Model, instrument))
                {
                    continue;
                }

                anyPlayable = true;
                if (instrument == Instrument.PartyVocals)
                {
                    AddVocalChartChoices(isFirstScreen);
                    continue;
                }

                var row = View.AddButton(
                    body: PlayerSelectionRules.GetInstrumentLabelWithTier(_session.CurrentSong, instrument, profile.GameMode),
                    picked: () => PickInstrument(instrument),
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
                text: PlayerSelectionRules.GetNoPlayableInstrumentsText(Model.Player),
                wrapText: true,
                height: CardView.TWO_LINE_ROW_HEIGHT);
            if (isFirstScreen)
            {
                AddBandRows(blocker: null);
            }
        }

        private static void SortInstrumentsByNativeFirst(List<Instrument> instruments, GameMode currentMode)
        {
            // Sort the instruments so that native instruments come first, then non-native instruments.
            // Keep the current ordering, but additionally move native instruments to the front of the list, so that 6-fret instruments are prioritized in 6-fret mode.
            instruments.Sort((a, b) =>
            {
                if (a.ToNativeGameMode() == currentMode && b.ToNativeGameMode() != currentMode)
                {
                    return -1;
                }

                if (a.ToNativeGameMode() != currentMode && b.ToNativeGameMode() == currentMode)
                {
                    return 1;
                }

                return 0;
            });
        }

        private void PickInstrument(Instrument instrument)
        {
            _session.PickInstrument(Model, instrument);
            RebuildFromCurrentTop();
        }

        private void PickVocalChart(PartyVocalsChartPreference preference)
        {
            bool picked = _session.PickInstrument(Model, Instrument.PartyVocals, preference);
            if (picked && Model.Player.IsMissingMicrophone)
            {
                PushScreen(CardScreen.Microphones, nameof(CardScreen.Microphones));
                return;
            }

            Rebuild();
        }

        private void AddVocalChartChoices(bool isFirstScreen)
        {
            var leader = _session.VocalChartLeader(Model);
            foreach (var preference in new[] { PartyVocalsChartPreference.Solo, PartyVocalsChartPreference.Harmony })
            {
                bool selected = preference == leader.Player.Profile.PartyVocalsChartPreference;
                if (leader != Model && !selected) continue;
                bool available = _session.CanPlayVocalChart(preference);
                var requested = VocalChartSelector.ForPreference(preference);
                var row = View.AddButton(
                    body: PlayerSelectionRules.GetVocalChartLabel(_session.CurrentSong, requested, available),
                    picked: () => PickVocalChart(preference),
                    enabled: available,
                    height: CardView.TWO_LINE_ROW_HEIGHT);
                if (selected && Model.Player.Profile.CurrentInstrument == Instrument.PartyVocals && !isFirstScreen)
                    View.MarkDefault(row);
            }
        }

        private void AddMicrophonesRow(ReadyBlocker? blocker)
        {
            var player = Model.Player;
            if (player.Profile.GameMode != GameMode.Vocals || player.Profile.IsBot || player.IsReplay)
            {
                return;
            }

            var rowBody = GetBlockerRowBody(
                normalBody: MicrophonesScreen.Summarize(player),
                blocker: blocker,
                place: ReadyBlockerPlace.MicrophonesRow);

            var row = AddScreenRow(
                header: Localize.Key("Menu.DifficultySelect.Band.Microphones"),
                body: rowBody.Body,
                screen: CardScreen.Microphones,
                enabled: !Model.IsReady,
                bodyColor: rowBody.BodyColor,
                wrapIfLong: rowBody.WrapIfLong);
            if (player.IsMissingMicrophone)
            {
                View.MarkDefault(row);
            }
        }

        private void BuildMicrophones()
        {
            bool isOpening = _builtScreen != CardScreen.Microphones;
            if (isOpening)
            {
                _microphones.ForgetRemoval();
            }

            _microphones.Build(done: LeaveMicrophones);
        }

        private void BackFromMicrophones()
        {
            bool cancelledRemoval = _microphones.CancelRemoval();
            if (!cancelledRemoval)
            {
                LeaveMicrophones();
            }
        }

        private void LeaveMicrophones()
        {
            _session.FinishMicrophoneSetup(Model);
            Model.Pop();
            ShowChangedScreen();
        }

        private void BuildAdjustments()
        {
            var profile = Model.Player.Profile;
            AddScreenRow(
                header: Localize.Key("Menu.DifficultySelect.Modifiers"),
                body: PlayerSelectionRules.BuildModifierSummary(profile, Model.Modifiers, Model.ExcusableModifiers),
                screen: CardScreen.Modifiers);

            if (PlayerSelectionRules.HasCardAccessibilityOptions(profile, Model.Modifiers))
            {
                AddScreenRow(
                    header: Localize.Key("Menu.DifficultySelect.Accessibility"),
                    body: PlayerSelectionRules.BuildCardAccessibilitySummary(profile, Model.Modifiers),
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
                        PopScreen();
                    },
                    wrapIfLong: true);

                if (displayType == profile.OpenLaneDisplayType)
                {
                    View.MarkCurrent(row);
                }
            }
        }

        private void BuildSettings()
        {
            var profile = Model.Player.Profile;
            var available = CollectAvailableSettings(profile);

            AddSettingRow(CardScreen.InputMode);
            bool hasHighway = profile.GameMode != GameMode.Vocals;
            if (hasHighway)
            {
                string summary = SummarizeHighway(profile, available);
                AddScreenRow(
                    header: Localize.Key("Menu.DifficultySelect.Band.Highway"),
                    body: summary,
                    screen: CardScreen.Highway,
                    wrapIfLong: true);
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
            View.AddButton(
                body: Localize.Key("Menu.DifficultySelect.Band.Position"),
                picked: () => PushScreen(CardScreen.Position, positionKey),
                focusKey: positionKey);

            AddDoneRow();
        }

        private void BuildHighway()
        {
            var profile = Model.Player.Profile;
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
                View.AddToggle(
                    label: Localize.Key("Menu.DifficultySelect.LeftyFlip"),
                    isOn: () => profile.LeftyFlip,
                    toggled: on => profile.LeftyFlip = on);
            }

            AddDoneRow();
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
            View.AddStepper(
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
            View.AddStepper(
                header: GetSettingLabel("BorderColor"),
                value: () => ProfileBorderColors.GetLabel(ProfileBorderColors.GetChoice(profile.Id)),
                stepped: direction => ProfileBorderColors.StepChoice(
                    profileId: profile.Id,
                    direction: direction));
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
            var row = View.AddButton(
                body: GetCurrentSettingLabel(setting),
                picked: () => PushScreen(setting, key),
                height: CardView.TWO_LINE_ROW_HEIGHT,
                wrapIfLong: true,
                focusKey: key,
                header: GetSettingLabel(key));
            row.Item.AllowTinyText();
        }

        private string GetCurrentSettingLabel(CardScreen setting)
        {
            var profile = Model.Player.Profile;
            if (setting == CardScreen.InputMode)
            {
                return profile.GameMode.ToLocalizedName();
            }

            var binding = GetPresetBinding(setting, profile);
            return binding.Container.GetBasePresetById(binding.Current)?.Name ?? string.Empty;
        }

        private void BuildSettingOptions(CardScreen setting)
        {
            View.AddLabel(
                text: GetSettingLabel(setting.ToString()),
                wrapText: true);

            if (setting == CardScreen.InputMode)
            {
                BuildInputModeOptions();
                return;
            }

            var binding = GetPresetBinding(setting, Model.Player.Profile);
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
            var player = Model.Player;
            bool canGetMicrophone = _session.CanGetMicrophone(Model);
            foreach (var mode in ProfileSettingsCatalog.GAME_MODES)
            {
                bool isCurrent = mode == player.Profile.GameMode;
                if (!player.Profile.IsBot && !isCurrent && !PlayerSelectionRules.IsModePlayable(player, mode, canGetMicrophone))
                {
                    continue;
                }

                var row = View.AddButton(
                    body: mode.ToLocalizedName(),
                    picked: () => PickInputMode(mode));
                if (isCurrent)
                {
                    View.MarkCurrent(row);
                }
            }
        }

        private void PickInputMode(GameMode mode)
        {
            _session.ChangeInputMode(Model, mode);
            Model.Pop();
            if (Model.Player.IsMissingMicrophone)
            {
                PushScreen(CardScreen.Microphones, nameof(CardScreen.Microphones));
            }
            else
            {
                ShowChangedScreen();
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

                AddOptionRow(
                    label: preset.Name,
                    isCurrent: preset.Id == current,
                    pick: () => pick(preset.Id));
            }
        }

        private void AddOptionRow(string label, bool isCurrent, Action pick)
        {
            var row = View.AddButton(
                body: label,
                picked: () =>
                {
                    pick();
                    PopScreen();
                },
                wrapIfLong: true);
            if (isCurrent)
            {
                View.MarkCurrent(row);
            }
        }

        private void AddDoneRow()
        {
            View.AddButton(
                body: Localize.Key("Menu.DifficultySelect.Done"),
                picked: PopScreen);
        }

        private CardRow AddScreenRow(string header, string body, CardScreen screen, bool enabled = true,
            float height = CardView.TWO_LINE_ROW_HEIGHT, Color? bodyColor = null, bool wrapIfLong = false)
        {
            string key = screen.ToString();
            return View.AddButton(
                body: body,
                picked: () => PushScreen(screen, key),
                enabled: enabled,
                height: height,
                wrapIfLong: wrapIfLong,
                focusKey: enabled ? key : null,
                header: header,
                bodyColor: bodyColor);
        }

        private static string GetSettingLabel(string key) => Localize.Key(SETTING_LABEL_PREFIX, key, "Title");
    }
}
