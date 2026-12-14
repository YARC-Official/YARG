using System;
using YARG.Menu.DifficultySelect;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Builds the rows of one card's current screen. The per-screen-cluster builders stay as its
    /// internals; the card handler depends only on this entry point and asks it for the screen's rows.
    /// </summary>
    internal sealed class ScreenBuilder
    {
        private readonly MicrophonesScreen _microphones;
        private readonly AdjustmentScreens _adjustments;
        private readonly SettingsScreens _settings;
        private readonly PartPickerScreens _partPickers;
        private readonly MainScreenRows _mainRows;
        private readonly Action _leaveMicrophones;

        public ScreenBuilder(StripSession session, CardState model, CardPresenter view,
            DifficultyRing ringTemplate, CardActions actions, Action fitRows, Action leaveMicrophones)
        {
            _microphones = new MicrophonesScreen(session, model, view, view.RowFactory, fitRows);
            var rows = new CardScreenRows(view, view.RowFactory, actions);
            _adjustments = new AdjustmentScreens(session, model, view.RowFactory, rows);
            _settings = new SettingsScreens(session, model, view, view.RowFactory, rows, actions);
            _partPickers = new PartPickerScreens(session, model, view, view.RowFactory, actions);
            _mainRows = new MainScreenRows(
                session, model, view, view.RowFactory, rows, _partPickers, ringTemplate, actions);
            _leaveMicrophones = leaveMicrophones;
        }

        public void BuildScreen(Screen screen)
        {
            switch (screen)
            {
                case Screen.ProfilePicker:
                    _mainRows.BuildProfilePicker();
                    break;
                case Screen.BotPicker:
                    _mainRows.BuildBotPicker();
                    break;
                case Screen.Main:
                    _mainRows.BuildMain();
                    break;
                case Screen.Difficulty:
                    _partPickers.BuildDifficultyPicker();
                    break;
                case Screen.Instrument:
                    _mainRows.BuildInstrumentPicker();
                    break;
                case Screen.Adjustments:
                    _adjustments.BuildAdjustments();
                    break;
                case Screen.Modifiers:
                    _adjustments.BuildModifiers();
                    break;
                case Screen.Accessibility:
                    _adjustments.BuildAccessibility();
                    break;
                case Screen.OpenLane:
                    _adjustments.BuildOpenLane();
                    break;
                case Screen.SittingOut:
                    _mainRows.BuildSittingOut();
                    break;
                case Screen.Position:
                    _mainRows.BuildPosition();
                    break;
                case Screen.Settings:
                    _settings.BuildSettings();
                    break;
                case Screen.Highway:
                    _settings.BuildHighway();
                    break;
                case Screen.Microphones:
                    _microphones.Build(done: _leaveMicrophones);
                    break;
                case Screen.InputMode:
                    _settings.BuildInputModeOptions();
                    break;
                case Screen.EnginePreset:
                    _settings.BuildPresetOptions(Screen.EnginePreset);
                    break;
                case Screen.NoteTheme:
                    _settings.BuildPresetOptions(Screen.NoteTheme);
                    break;
                case Screen.HighwayPreset:
                    _settings.BuildPresetOptions(Screen.HighwayPreset);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(screen), screen, null);
            }
        }

        public void UpdateMicrophoneMeters() => _microphones.UpdateMeters();

        public bool CancelMicrophoneRemoval() => _microphones.CancelRemoval();

        public void OnMicrophoneSelectionChanged(CardRow selected) =>
            _microphones.OnSelectionChanged(selected);
    }
}
