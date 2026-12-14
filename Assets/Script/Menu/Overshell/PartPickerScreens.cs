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
        private readonly ICardNavigator _navigator;

        public PartPickerScreens(OvershellSession session, CardModel model, CardView view, ICardNavigator navigator)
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
            var profile = _model.Player.Profile;
            profile.CurrentDifficulty = difficulty;
            profile.DifficultyFallback = difficulty;
            _model.ReturnHome();
            _navigator.ShowChangedScreen();
            _view.Select(CardScreenRows.READY_KEY);
        }

        /// <summary>
        /// Adds a row for each instrument the player can pick. Returns false when there is none, after adding the
        /// explanation label.
        /// </summary>
        public bool BuildInstrumentPicker()
        {
            var profile = _model.Player.Profile;
            bool isFirstScreen = _model.IsAtHome;
            bool anyPlayable = false;

            var instruments = new List<Instrument>(_session.Instruments);

            SortInstrumentsByNativeFirst(instruments, profile.GameMode);

            foreach (var instrument in instruments)
            {
                if (!_session.Rules.CanPickInstrument(_model, instrument))
                {
                    continue;
                }

                anyPlayable = true;
                if (instrument == Instrument.PartyVocals)
                {
                    AddVocalChartChoices(isFirstScreen);
                    continue;
                }

                var row = _view.AddTallButton(
                    body: InstrumentLabels.GetInstrumentLabelWithTier(_session.CurrentSong, instrument, profile.GameMode),
                    picked: () => PickInstrument(instrument),
                    height: CardView.TWO_LINE_ROW_HEIGHT);
                if (instrument == profile.CurrentInstrument && !isFirstScreen)
                {
                    _view.MarkDefault(row);
                }
            }

            if (anyPlayable)
            {
                return true;
            }

            _view.AddLabel(
                text: PlayerSelectionRules.GetNoPlayableInstrumentsText(_model.Player),
                wrapText: true,
                height: CardView.TWO_LINE_ROW_HEIGHT);
            return false;
        }

        internal static void SortInstrumentsByNativeFirst(List<Instrument> instruments, GameMode currentMode)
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
            _session.PickInstrument(_model, instrument);
            _navigator.RebuildFromCurrentTop();
        }

        private void PickVocalChart(PartyVocalsChartPreference preference)
        {
            bool picked = _session.PickInstrument(_model, Instrument.PartyVocals, preference);
            if (picked && _model.Player.IsMissingMicrophone)
            {
                _navigator.PushScreen(CardScreen.Microphones, nameof(CardScreen.Microphones));
                return;
            }

            _navigator.Rebuild();
        }

        private void AddVocalChartChoices(bool isFirstScreen)
        {
            var leader = _session.Rules.VocalChartLeader(_model);
            foreach (var preference in new[] { PartyVocalsChartPreference.Solo, PartyVocalsChartPreference.Harmony })
            {
                bool selected = preference == leader.Player.Profile.PartyVocalsChartPreference;
                if (leader != _model && !selected) continue;
                bool available = _session.Rules.CanPlayVocalChart(preference);
                var requested = VocalChartSelector.ForPreference(preference);
                var row = _view.AddTallButton(
                    body: InstrumentLabels.GetVocalChartLabel(_session.CurrentSong, requested, available),
                    picked: () => PickVocalChart(preference),
                    enabled: available,
                    height: CardView.TWO_LINE_ROW_HEIGHT);
                if (selected && _model.Player.Profile.CurrentInstrument == Instrument.PartyVocals && !isFirstScreen)
                    _view.MarkDefault(row);
            }
        }
    }
}
