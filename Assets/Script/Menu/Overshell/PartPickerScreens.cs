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
        private readonly OvershellSession _session;
        private readonly CardModel _model;
        private readonly CardView _view;
        private readonly CardController _navigator;

        public PartPickerScreens(OvershellSession session, CardModel model, CardView view, CardController navigator)
        {
            _session = session;
            _model = model;
            _view = view;
            _navigator = navigator;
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

                var row = _view.AddButton(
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
            _navigator.ShowHome(focus: RowId.Ready);
        }

        /// <summary>
        /// Adds a row for each instrument the player can pick. Returns false when there is none, after adding the
        /// explanation label.
        /// </summary>
        public bool BuildInstrumentPicker()
        {
            var profile = _model.Player.Profile;
            bool isFirstScreen = _model.IsAtHome;
            var instruments = _session.Rules.PickableInstruments(_model);

            foreach (var instrument in instruments)
            {
                if (instrument == Instrument.PartyVocals)
                {
                    AddVocalChartChoices(isFirstScreen);
                    continue;
                }

                var row = _view.AddTallButton(
                    key: new RowKey(RowId.Option, instrument),
                    body: InstrumentLabels.GetInstrumentLabelWithTier(_session.CurrentSong, instrument, profile.GameMode),
                    picked: () => PickInstrument(instrument),
                    height: CardView.TWO_LINE_ROW_HEIGHT);
                if (instrument == profile.CurrentInstrument && !isFirstScreen)
                {
                    _view.MarkDefault(row);
                }
            }

            if (instruments.Count > 0)
            {
                return true;
            }

            _view.AddLabel(
                text: PlayerSelectionRules.GetNoPlayableInstrumentsText(_model.Player),
                wrapText: true,
                height: CardView.TWO_LINE_ROW_HEIGHT);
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
                _navigator.ShowResetScreen();
            }
            else
            {
                _navigator.Refresh();
            }
        }

        private void AddVocalChartChoices(bool isFirstScreen)
        {
            var leader = _session.Rules.VocalChartLeader(_model);
            var preferences = new[]
            {
                PartyVocalsChartPreference.Solo,
                PartyVocalsChartPreference.Harmony,
            };

            foreach (var preference in preferences)
            {
                bool selected = preference == leader.Player.Profile.PartyVocalsChartPreference;
                if (leader != _model && !selected)
                {
                    continue;
                }
                bool available = _session.Rules.CanPlayVocalChart(preference);
                var requested = VocalChartSelector.ForPreference(preference);
                var row = _view.AddTallButton(
                    key: new RowKey(RowId.Option, preference),
                    body: InstrumentLabels.GetVocalChartLabel(_session.CurrentSong, requested, available),
                    picked: () => PickVocalChart(preference),
                    enabled: available,
                    height: CardView.TWO_LINE_ROW_HEIGHT);
                bool isCurrentChoice =
                    selected && _model.Player.Profile.CurrentInstrument == Instrument.PartyVocals && !isFirstScreen;
                if (isCurrentChoice)
                {
                    _view.MarkDefault(row);
                }
            }
        }
    }
}
