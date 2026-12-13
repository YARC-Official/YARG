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
    /// Runs one band card: populates <see cref="CardView"/> for the active screen and handles player actions.
    /// </summary>
    internal sealed class CardController : ICardNavigator
    {
        private const float MODIFIER_LINE_HEIGHT = 34f;
        private const string MOVE_LEFT_KEY = "MoveLeft";
        private const string MOVE_RIGHT_KEY = "MoveRight";
        internal static readonly Color WARNING_COLOR = new Color32(0xFB, 0x44, 0x3F, 0xFF);
        private static readonly Color IGNORE_COLOR = new Color32(0xFF, 0x8C, 0x1A, 0xFF);

        private readonly OvershellSession _session;
        private readonly DifficultyRing _ringTemplate;
        private readonly MicrophonesScreen _microphones;
        private readonly CardScreenRows _rows;
        private readonly AdjustmentScreens _adjustments;
        private readonly SettingsScreens _settings;
        private readonly PartPickerScreens _partPickers;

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
            _rows = new CardScreenRows(view, this);
            _adjustments = new AdjustmentScreens(model, view, _rows);
            _settings = new SettingsScreens(session, model, view, _rows, this);
            _partPickers = new PartPickerScreens(session, model, view, this);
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

            _session.ExpandCard(Model);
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

            _session.CollapseCard(Model);
            StopEditing();
            View.SlideDownAndCollapse(Rebuild);
        }

        void ICardNavigator.PushScreen(CardScreen screen, string focusKey) => PushScreen(screen, focusKey);

        void ICardNavigator.PopScreen() => PopScreen();

        void ICardNavigator.ShowChangedScreen() => ShowChangedScreen();

        void ICardNavigator.RebuildFromCurrentTop() => RebuildFromCurrentTop();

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
            _session.ExpandCard(Model);
            RebuildFromCurrentTop();
            _session.NotifyBandStatusChanged();
        }

        private void OpenInstrumentPicker()
        {
            if (_session.IsLocked(Model))
            {
                return;
            }

            _session.ClearReady(Model);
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
            View.Select(CardScreenRows.READY_KEY);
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
                    _partPickers.BuildDifficultyPicker();
                    break;
                case CardScreen.Instrument:
                    BuildInstrumentPicker();
                    break;
                case CardScreen.Adjustments:
                    _adjustments.BuildAdjustments();
                    break;
                case CardScreen.Modifiers:
                    _adjustments.BuildModifiers();
                    break;
                case CardScreen.Accessibility:
                    _adjustments.BuildAccessibility();
                    break;
                case CardScreen.OpenLane:
                    _adjustments.BuildOpenLane();
                    break;
                case CardScreen.SittingOut:
                    BuildSittingOut();
                    break;
                case CardScreen.Position:
                    BuildPosition();
                    break;
                case CardScreen.Settings:
                    _settings.BuildSettings();
                    break;
                case CardScreen.Highway:
                    _settings.BuildHighway();
                    break;
                case CardScreen.Microphones:
                    BuildMicrophones();
                    break;
                case CardScreen.InputMode:
                case CardScreen.EnginePreset:
                case CardScreen.NoteTheme:
                case CardScreen.HighwayPreset:
                    _settings.BuildSettingOptions(screen);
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
            var botsRow = _rows.AddScreenRow(
                header: Localize.Key("Menu.ProfileList.Bots"),
                body: RowBody.Plain(available),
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
                    focusKey: CardScreenRows.READY_KEY);
                View.MarkDefault(readyRow);
            }

            var instruments = GetPickableInstruments();
            if (instruments.Count > 0)
            {
                AddInstrumentRow(profile, instruments, blocker);

                _rows.AddScreenRow(
                    header: Localize.Key("Menu.DifficultySelect.Difficulty"),
                    body: RowBody.Plain(profile.CurrentDifficulty.ToLocalizedName()),
                    screen: CardScreen.Difficulty,
                    enabled: !Model.IsReady && Model.Difficulties.Count > 0);
            }

            string adjustments = PlayerSelectionRules.BuildCardAdjustmentsSummary(
                profile: profile,
                possibleModifiers: Model.Modifiers,
                excusableModifiers: Model.ExcusableModifiers,
                optionCount: out int optionCount);
            int extraLines = Mathf.Max(0, optionCount - 1);
            _rows.AddScreenRow(
                header: Localize.Key("Menu.DifficultySelect.Adjustments"),
                body: RowBody.Plain(adjustments),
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

        private static RowBody GetBlockerRowBody(string normalBody, ReadyBlocker? blocker,
            ReadyBlockerPlace place)
        {
            if (blocker.HasValue && blocker.Value.Place == place)
            {
                return new RowBody(
                    text: blocker.Value.Text,
                    color: WARNING_COLOR,
                    wrapIfLong: true);
            }

            return RowBody.Plain(normalBody);
        }

        private void AddInstrumentRow(YargProfile profile, List<Instrument> instruments, ReadyBlocker? blocker)
        {
            PartPickerScreens.SortInstrumentsByNativeFirst(instruments, profile.GameMode);

            bool showRings = _ringTemplate != null;
            float height = CardView.TWO_LINE_ROW_HEIGHT;
            if (showRings)
            {
                height += DifficultyItemRings.RingRowHeight(DifficultyItemRings.INSTRUMENT_RING_SIZE, instruments.Count);
            }

            var selected = profile.CurrentInstrument;
            string displayName = InstrumentLabels.GetInstrumentDisplayName(selected, profile.GameMode);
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
                body: rowBody.Text,
                picked: OpenInstrumentPicker,
                enabled: !Model.IsReady,
                style: CardRowStyle.Instrument,
                height: height,
                wrapIfLong: rowBody.WrapIfLong,
                header: Localize.Key("Menu.DifficultySelect.Instrument"),
                bodyColor: rowBody.Color);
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
            _rows.AddDoneRow();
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

        private void BuildInstrumentPicker()
        {
            bool isFirstScreen = Model.IsAtHome;
            bool anyPlayable = _partPickers.BuildInstrumentPicker();
            if (!anyPlayable && isFirstScreen)
            {
                AddBandRows(blocker: null);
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

            var row = _rows.AddScreenRow(
                header: Localize.Key("Menu.DifficultySelect.Band.Microphones"),
                body: rowBody,
                screen: CardScreen.Microphones,
                enabled: !Model.IsReady);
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

    }
}
