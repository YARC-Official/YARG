using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Game;
using YARG.Helpers.Extensions;
using YARG.Localization;
using YARG.Menu.DifficultySelect;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Persistent;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Builds the rows of the card's main, profile, bot, position and instrument screens.
    /// </summary>
    internal sealed class MainScreenRows
    {
        private const float MODIFIER_LINE_HEIGHT = 34f;
        private static readonly Color IGNORE_COLOR = new Color32(0xFF, 0x8C, 0x1A, 0xFF);

        private readonly StripSession _session;
        private readonly CardState _model;
        private readonly CardPresenter _view;
        private readonly CardRowFactory _rowFactory;
        private readonly CardScreenRows _rows;
        private readonly PartPickerScreens _partPickers;
        private readonly DifficultyRing _ringTemplate;
        private readonly CardActions _actions;

        public MainScreenRows(StripSession session, CardState model, CardPresenter view,
            CardRowFactory rowFactory, CardScreenRows rows, PartPickerScreens partPickers,
            DifficultyRing ringTemplate, CardActions actions)
        {
            _session = session;
            _model = model;
            _view = view;
            _rowFactory = rowFactory;
            _rows = rows;
            _partPickers = partPickers;
            _ringTemplate = ringTemplate;
            _actions = actions;
        }

        public void BuildMain()
        {
            if (_model.IsCollapsed)
            {
                return;
            }

            ReadyBlocker? blocker = null;
            if (!_session.IsEverywhere)
            {
                blocker = _model.IsReady ? null : _session.ReadyRules.ReadyBlockerFor(_session.InfoFor(_model));
                AddSongRows(blocker);
            }

            AddBandRows(blocker);
        }

        public void BuildSittingOut()
        {
            _rowFactory.AddButton(
                key: RowId.SittingOut,
                body: Localize.Key("Menu.DifficultySelect.Band.SittingOut"),
                picked: _actions.OpenInstrumentPicker,
                enabled: !_session.InstrumentRules.IsLocked(_session.InfoFor(_model)));
        }

        public void BuildProfilePicker()
        {
            var device = _model.JoinDevice;

            if (device != null)
            {
                _rowFactory.AddLabel(device.displayName);
            }

            var choosable = _session.ProfileRules.ChoosableProfiles(_session.InfoFor(_model));
            foreach (var profile in choosable
                .Where(profile => !profile.IsBot)
                .OrderByDescending(profile => profile.LastUsed)
                .ThenBy(profile => profile.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                AddProfileRow(profile);
            }

            int botCount = choosable.Count(profile => profile.IsBot);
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
                screen: Screen.BotPicker);
            if (_model.Player.Profile.IsBot)
            {
                _view.MarkDefault(botsRow);
            }
        }

        private void AddIgnoreDeviceRow()
        {
            string label = Localize.Key("Menu.DifficultySelect.Band.IgnoreDevice");
            var row = _rowFactory.AddSmallButton(
                key: RowId.IgnoreDevice,
                body: label,
                picked: IgnoreDevice);
            row.Item.SetAccentColors(
                textColor: IGNORE_COLOR,
                selectedTextColor: Color.white);
        }

        private void IgnoreDevice()
        {
            _session.IgnoreDevice(_model);

            string notice = Localize.Key("Menu.DifficultySelect.Band.DeviceIgnored");
            ToastManager.ToastInformation(notice);
        }

        public void BuildBotPicker()
        {
            foreach (var profile in _session.ProfileRules.ChoosableProfiles(_session.InfoFor(_model))
                .Where(profile => profile.IsBot)
                .OrderBy(profile => profile.Name, StringComparer.CurrentCultureIgnoreCase))
            {
                AddProfileRow(profile);
            }

            _rowFactory.AddSmallButton(
                key: RowId.Cancel,
                body: Localize.Key("Menu.Common.Cancel"),
                picked: _actions.CloseScreen);
        }

        private void AddProfileRow(YargProfile profile)
        {
            var row = _rowFactory.AddProfileButton(profile, () => _actions.ChooseProfile(profile));
            if (profile == _model.Player.Profile)
            {
                _view.MarkDefault(row);
            }
        }

        private void AddSongRows(ReadyBlocker? blocker)
        {
            var profile = _model.Player.Profile;
            bool blockerBelongsOnTopLabel =
                blocker.HasValue && blocker.Value.Place == ReadyBlockerPlace.TopLabel;
            if (blockerBelongsOnTopLabel)
            {
                _rowFactory.AddLabel(blocker.Value.Text, textColor: CardHandler.WARNING_COLOR, wrapText: true);
            }
            else if (!blocker.HasValue)
            {
                AddMissingMicrophonesWarning();
                string readyKey = _model.IsReady ? "Unready" : "Ready";
                var readyRow = _rowFactory.AddReadyButton(
                    body: Localize.Key("Menu.DifficultySelect.Band", readyKey),
                    picked: _actions.ToggleReady);
                _view.MarkDefault(readyRow);
            }

            var instruments = _session.InstrumentRules.PickerOptions(_session.InfoFor(_model));
            if (_session.InstrumentRules.HasPickableInstrument(_session.InfoFor(_model)))
            {
                AddInstrumentRow(profile, instruments, blocker);

                _rows.AddScreenRow(
                    header: Localize.Key("Menu.DifficultySelect.Difficulty"),
                    body: RowBody.Plain(profile.CurrentDifficulty.ToLocalizedName()),
                    screen: Screen.Difficulty,
                    enabled: !_model.IsReady && _model.Difficulties.Count > 0);
            }

            string adjustments = PlayerSelectionRules.BuildCardAdjustmentsSummary(
                profile: profile,
                possibleModifiers: _model.Modifiers,
                excusableModifiers: _model.ExcusableModifiers,
                optionCount: out int optionCount);
            int extraLines = Mathf.Max(0, optionCount - 1);
            _rows.AddScreenRow(
                header: Localize.Key("Menu.DifficultySelect.Adjustments"),
                body: RowBody.Plain(adjustments),
                screen: Screen.Adjustments,
                enabled: !_model.IsReady,
                height: CardPresenter.TWO_LINE_ROW_HEIGHT + extraLines * MODIFIER_LINE_HEIGHT);
        }

        private void AddMissingMicrophonesWarning()
        {
            var devices = _model.Player.DeviceInfo;
            if (!_model.UsesMicrophones || devices.UnresolvedMicrophones.Count == 0)
            {
                return;
            }

            int boundCount = devices.Microphones.Count;
            int totalCount = boundCount + devices.UnresolvedMicrophones.Count;
            var missingNames = devices.UnresolvedMicrophones.Select(mic => mic.Name);
            string missingList = string.Join(", ", missingNames);
            string warning = Localize.KeyFormat(
                key: "Menu.DifficultySelect.WarningMissingBoundMicrophones",
                f1: boundCount,
                f2: totalCount,
                f3: missingList);
            _rowFactory.AddLabel(
                text: warning,
                textColor: CardHandler.WARNING_COLOR);
        }

        private void AddBandRows(ReadyBlocker? blocker)
        {
            AddMicrophonesRow(blocker);

            var settingsKey = RowKey.LinkTo(Screen.Settings);
            _rowFactory.AddButton(
                key: settingsKey,
                body: Localize.Key("Menu.DifficultySelect.Band.Settings"),
                picked: () => _actions.PushScreen(Screen.Settings, settingsKey),
                enabled: !_model.IsReady);

            AddDropOutRow();
        }

        private void AddDropOutRow()
        {
            _rowFactory.AddSmallButton(
                key: RowId.DropOut,
                body: Localize.Key("Menu.DifficultySelect.Band.DropOut"),
                picked: () => _session.Disconnect(_model));
        }

        private static RowBody GetBlockerRowBody(string normalBody, ReadyBlocker? blocker,
            ReadyBlockerPlace place)
        {
            if (blocker.HasValue && blocker.Value.Place == place)
            {
                return new RowBody(
                    text: blocker.Value.Text,
                    color: CardHandler.WARNING_COLOR,
                    wrapIfLong: true);
            }

            return RowBody.Plain(normalBody);
        }

        private RowBody InstrumentRowBody(ReadyBlocker? blocker, out Instrument selectedInstrument)
        {
            var profile = _model.Player.Profile;
            var currentInstrument = profile.CurrentInstrument;
            string displayName = InstrumentLabels.GetInstrumentDisplayName(currentInstrument, profile.GameMode);

            if (currentInstrument == Instrument.PartyVocals)
            {
                var vocalLeader = _session.InstrumentRules.VocalLeaderFor(_session.InfoFor(_model));
                var requestedChart =
                    VocalChartSelector.ForPreference(vocalLeader.Player.Profile.PartyVocalsChartPreference);
                bool chartWasResolved =
                    VocalChartSelector.TryResolve(_session.CurrentSong, requestedChart, out var effectiveChart);
                var displayChart = chartWasResolved ? effectiveChart : requestedChart;

                currentInstrument = displayChart.ToSourceInstrument();
                displayName = displayChart.ToLocalizedName();

                if (chartWasResolved && effectiveChart != requestedChart)
                {
                    displayName += " " + Localize.Key("Menu.DifficultySelect.ChartFallback");
                }

                if (vocalLeader != _model)
                {
                    displayName += " " +
                        Localize.KeyFormat(
                            "Menu.DifficultySelect.ChartFollowing",
                            vocalLeader.Player.Profile.Name);
                }
            }

            selectedInstrument = currentInstrument;
            return GetBlockerRowBody(
                normalBody: displayName,
                blocker: blocker,
                place: ReadyBlockerPlace.InstrumentRow);
        }

        private void AddInstrumentRow(YargProfile profile, List<Instrument> instruments, ReadyBlocker? blocker)
        {
            bool showRings = _ringTemplate != null;
            float height = CardPresenter.TWO_LINE_ROW_HEIGHT;
            if (showRings)
            {
                height += DifficultyItemRings.RingRowHeight(DifficultyItemRings.INSTRUMENT_RING_SIZE, instruments.Count);
            }

            var rowBody = InstrumentRowBody(
                blocker: blocker,
                selectedInstrument: out var selected);

            var instrumentsShownInRings = instruments;
            if (profile.CurrentInstrument == Instrument.PartyVocals)
            {
                instrumentsShownInRings = new List<Instrument>(instruments);
                int partyVocalsRingIndex = instrumentsShownInRings.IndexOf(Instrument.PartyVocals);

                if (partyVocalsRingIndex >= 0)
                {
                    instrumentsShownInRings[partyVocalsRingIndex] = selected;
                }
            }

            var row = _rowFactory.AddInstrumentButton(
                key: RowKey.LinkTo(Screen.Instrument),
                body: rowBody.Text,
                picked: _actions.OpenInstrumentPicker,
                enabled: !_model.IsReady,
                height: height,
                wrapIfLong: rowBody.WrapIfLong,
                header: Localize.Key("Menu.DifficultySelect.Instrument"),
                bodyColor: rowBody.Color);
            if (showRings)
            {
                var itemRings = row.Item.GetComponent<DifficultyItemRings>();
                Debug.Assert(itemRings != null, "Instrument rows need DifficultyItemRings on the instrument prefab.");
                itemRings.ShowInstrumentTiers(
                    _ringTemplate,
                    instrumentsShownInRings,
                    selected,
                    _session.CurrentSong);
            }
        }

        public void BuildPosition()
        {
            _rowFactory.AddButton(
                key: RowId.MoveLeft,
                body: Localize.Key("Menu.DifficultySelect.Band.MoveLeft"),
                picked: () => MoveCard(-1),
                enabled: _session.CanMoveCard(_model, -1));
            _rowFactory.AddButton(
                key: RowId.MoveRight,
                body: Localize.Key("Menu.DifficultySelect.Band.MoveRight"),
                picked: () => MoveCard(1),
                enabled: _session.CanMoveCard(_model, 1));
            _rows.AddDoneRow();
        }

        private void MoveCard(int direction)
        {
            if (!_session.MoveCard(_model, direction))
            {
                return;
            }

            _actions.Refresh();
            bool movedLeft = direction < 0;
            var sameWay = movedLeft ? RowId.MoveLeft : RowId.MoveRight;
            var otherWay = movedLeft ? RowId.MoveRight : RowId.MoveLeft;
            _view.Select(_session.CanMoveCard(_model, direction) ? sameWay : otherWay);
        }

        public void BuildInstrumentPicker()
        {
            bool isFirstScreen = _model.IsAtHome;
            bool anyPlayable = _partPickers.BuildInstrumentPicker();
            if (!anyPlayable && isFirstScreen)
            {
                AddBandRows(blocker: null);
            }
        }

        private void AddMicrophonesRow(ReadyBlocker? blocker)
        {
            var player = _model.Player;
            if (!_model.UsesMicrophones)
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
                screen: Screen.Microphones,
                enabled: !_model.IsReady);
            if (player.IsMissingMicrophone)
            {
                _view.MarkDefault(row);
            }
        }
    }
}
