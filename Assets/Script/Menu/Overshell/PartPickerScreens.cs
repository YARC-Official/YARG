using System.Collections.Generic;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Extensions;
using YARG.Core.Game;
using YARG.Helpers.Extensions;
using YARG.Localization;
using YARG.Menu.DifficultySelect;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Builds the screens where a player picks their part: the instrument (or vocal chart) and the difficulty.
    /// </summary>
    internal sealed class PartPickerScreens
    {
        private readonly StripSession _session;
        private readonly CardState _model;
        private readonly CardPresenter _view;
        private readonly CardRowFactory _rowFactory;
        private readonly CardActions _actions;

        public PartPickerScreens(StripSession session, CardState model, CardPresenter view,
            CardRowFactory rowFactory, CardActions actions)
        {
            _session = session;
            _model = model;
            _view = view;
            _rowFactory = rowFactory;
            _actions = actions;
        }

        public void BuildDifficultyPicker()
        {
            var current = _model.Player.Profile.CurrentDifficulty;
            foreach (var difficulty in EnumExtensions<Difficulty>.Values)
            {
                if (!_model.Difficulties.Contains(difficulty))
                {
                    continue;
                }

                var row = _rowFactory.AddButton(
                    key: new RowKey(RowId.Option, difficulty),
                    body: difficulty.ToLocalizedName(),
                    picked: () => ConfirmDifficulty(difficulty));

                if (difficulty == current)
                {
                    _view.MarkCurrent(row);
                }
            }
        }

        private void ConfirmDifficulty(Difficulty difficulty)
        {
            _session.SetDifficulty(_model, difficulty);
            _actions.ShowHome(RowId.Ready);
        }

        /// <summary>
        /// Adds a row for each instrument the player can pick. Returns false when there is none, after adding the
        /// explanation label.
        /// </summary>
        public bool BuildInstrumentPicker()
        {
            var profile = _model.Player.Profile;
            bool isFirstScreen = _model.IsAtHome;
            var instruments = _session.InstrumentRules.PickerOptions(_session.InfoFor(_model));

            foreach (var instrument in instruments)
            {
                if (instrument == Instrument.PartyVocals)
                {
                    AddVocalChartChoices(isFirstScreen);
                    continue;
                }

                var row = _rowFactory.AddTallButton(
                    key: new RowKey(RowId.Option, instrument),
                    body: InstrumentLabels.GetInstrumentLabelWithTier(_session.CurrentSong, instrument, profile.GameMode),
                    picked: () => PickInstrument(instrument),
                    height: CardPresenter.TWO_LINE_ROW_HEIGHT);
                if (instrument == profile.CurrentInstrument && !isFirstScreen)
                {
                    _view.MarkDefault(row);
                }
            }

            if (instruments.Count > 0)
            {
                return true;
            }

            _rowFactory.AddLabel(
                text: PlayerSelectionRules.GetNoPlayableInstrumentsText(_model.Player),
                wrapText: true,
                height: CardPresenter.TWO_LINE_ROW_HEIGHT);
            return false;
        }

        private void PickInstrument(Instrument instrument)
        {
            ShowPickResult(_session.PickInstrument(_model, instrument));
        }

        private void PickVocalChart(PartyVocalsChartPreference preference)
        {
            ShowPickResult(_session.PickInstrument(_model, Instrument.PartyVocals, preference));
        }

        private void ShowPickResult(bool picked)
        {
            if (picked)
            {
                _actions.ShowResetScreen();
            }
            else
            {
                _actions.Refresh();
            }
        }

        private void AddVocalChartChoices(bool isFirstScreen)
        {
            var vocalLeader = _session.InstrumentRules.VocalLeaderFor(_session.InfoFor(_model));
            var preferences = new[]
            {
                PartyVocalsChartPreference.Solo,
                PartyVocalsChartPreference.Harmony,
            };

            foreach (var preference in preferences)
            {
                bool isLeadersPreference = preference == vocalLeader.Player.Profile.PartyVocalsChartPreference;
                if (vocalLeader != _model && !isLeadersPreference)
                {
                    continue;
                }
                bool available = _session.InstrumentRules.CanPlayVocalChart(preference);
                var requestedChart = VocalChartSelector.ForPreference(preference);
                var row = _rowFactory.AddTallButton(
                    key: new RowKey(RowId.Option, preference),
                    body: InstrumentLabels.GetVocalChartLabel(_session.CurrentSong, requestedChart, available),
                    picked: () => PickVocalChart(preference),
                    enabled: available,
                    height: CardPresenter.TWO_LINE_ROW_HEIGHT);
                bool isCurrentChoice =
                    isLeadersPreference && _model.Player.Profile.CurrentInstrument == Instrument.PartyVocals &&
                    !isFirstScreen;
                if (isCurrentChoice)
                {
                    _view.MarkDefault(row);
                }
            }
        }
    }
}
