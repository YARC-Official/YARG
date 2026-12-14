using System;
using UnityEngine;
using YARG.Core;
using YARG.Core.Game;
using YARG.Localization;
using YARG.Menu.MusicLibrary;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Runs one band card: populates <see cref="CardView"/> for the active screen and handles player actions.
    /// </summary>
    internal sealed class CardController : IMainScreenActions
    {
        internal static readonly Color WARNING_COLOR = new Color32(0xFB, 0x44, 0x3F, 0xFF);

        private readonly OvershellSession _session;
        private readonly MicrophonesScreen _microphones;
        private readonly CardScreenRows _rows;
        private readonly AdjustmentScreens _adjustments;
        private readonly SettingsScreens _settings;
        private readonly PartPickerScreens _partPickers;
        private readonly MainScreenRows _mainRows;

        public CardModel Model { get; }
        public CardView View { get; }

        public event Action Rebuilt;

        public CardController(OvershellSession session, CardModel model, CardView view,
            DifficultyRing ringTemplate)
        {
            _session = session;
            _microphones = new MicrophonesScreen(session, model, view, FitRows);
            _rows = new CardScreenRows(view, this);
            _adjustments = new AdjustmentScreens(session, model, view, _rows);
            _settings = new SettingsScreens(session, model, view, _rows, this);
            _partPickers = new PartPickerScreens(session, model, view, this);
            _mainRows = new MainScreenRows(session, model, view, _rows, _partPickers, ringTemplate, this);
            Model = model;
            View = view;

            view.Clicked += OnClicked;
            view.SelectionChanged += OnSelectionChanged;
        }

        public void Refresh() => Rebuild(View.KeepSelection);

        public void ShowNewScreen(RowKey? focus = null)
        {
            _session.UpdateMicrophoneListening(Model);
            _microphones.ForgetRemoval();
            Rebuild(RowRestore.NewScreen(focus));
        }

        public bool ReactsTo(BandChange change, CardModel source)
        {
            if (Model == source)
            {
                return false;
            }

            var profile = Model.Player.Profile;
            return change switch
            {
                BandChange.Microphones          => profile.GameMode == GameMode.Vocals || Model.Screen == CardScreen.Microphones,
                BandChange.MicrophoneListeners  => Model.Screen == CardScreen.Microphones,
                BandChange.Vocals               => IsVocalistOrPicking(profile),
                BandChange.Profiles             => Model.IsJoining,
                BandChange.Seats                => Model.Screen == CardScreen.Position,
                _                               => false,
            };
        }

        private bool IsVocalistOrPicking(YargProfile profile)
        {
            bool vocalist = Model.HasChosenInstrument && profile.GameMode == GameMode.Vocals;
            return vocalist || Model.Screen == CardScreen.Instrument;
        }

        private void Rebuild(RowRestore restore)
        {
            var screen = Model.Screen;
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
            BuildScreen(screen);
            View.EndContent(restore);

            FitRows();
            Rebuilt?.Invoke();
        }

        public void FitRows() => View.Fit(Model.IsCollapsed);

        public void TickMicrophones()
        {
            if (Model.Screen == CardScreen.Microphones)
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

        public bool Expand()
        {
            if (Model.Screen != CardScreen.Main || Model.Readiness != CardReadiness.Collapsed)
            {
                return false;
            }

            Model.Expand();
            RefreshFromTop();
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

            if (!View.StopEditing())
            {
                View.BeginEditing(selected);
            }
        }

        public void NavigateVertical(int direction, bool isRepeat)
        {
            var editing = View.EditingRow;
            if (editing != null)
            {
                editing.Step(-direction);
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

            selected.Step(direction);
            return true;
        }

        public void Back()
        {
            if (View.StopEditing())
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
                    CloseScreen();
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

            Model.Collapse();
            _session.UpdateMicrophoneListening(Model);
            View.StopEditing();
            View.SlideDownAndCollapse(() => ShowNewScreen());
        }

        void ICardNavigator.PushScreen(CardScreen screen, RowKey openedFrom) => PushScreen(screen, openedFrom);

        void ICardNavigator.CloseScreen() => CloseScreen();

        void ICardNavigator.ShowHome(RowKey focus)
        {
            Model.ReturnHome();
            ShowNavigatedScreen(focus);
        }

        void ICardNavigator.ShowResetScreen() => ShowResetScreen();

        void IMainScreenActions.ToggleReady() => ToggleReady();

        void IMainScreenActions.OpenInstrumentPicker() => OpenInstrumentPicker();

        void IMainScreenActions.ChooseProfile(YargProfile profile) => ChooseProfile(profile);

        private void PushScreen(CardScreen screen, RowKey openedFrom)
        {
            Model.Push(screen, openedFrom);
            ShowNavigatedScreen(focus: null);
        }

        private void CloseScreen()
        {
            Model.Pop(out var openedFrom);
            ShowNavigatedScreen(openedFrom);
        }

        private void ShowNavigatedScreen(RowKey? focus)
        {
            Model.Expand();
            float topEdge = View.TopEdge;
            ShowNewScreen(focus);
            View.AnimateFromTopEdge(topEdge);
            _session.NotifyBandStatusChanged();
        }

        private void ShowResetScreen()
        {
            float topEdge = View.TopEdge;
            ShowNewScreen();
            View.AnimateFromTopEdge(topEdge);
        }

        private void RefreshFromTop()
        {
            float topEdge = View.TopEdge;
            Refresh();
            View.AnimateFromTopEdge(topEdge);
        }

        private void OpenInstrumentPicker()
        {
            if (_session.Rules.IsLocked(Model))
            {
                return;
            }

            Model.ClearReady();
            PushScreen(CardScreen.Instrument, RowKey.LinkTo(CardScreen.Instrument));
        }

        private void ChooseProfile(YargProfile profile)
        {
            if (_session.ChooseProfile(Model, profile))
            {
                ShowResetScreen();
            }
        }

        private void ToggleReady()
        {
            if (!_session.ToggleReady(Model))
            {
                Refresh();
                return;
            }

            if (Model.IsReady)
            {
                View.SlideDownAndCollapse(Refresh);
                return;
            }

            RefreshFromTop();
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
            if (Model.Screen == CardScreen.Microphones)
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
                    _mainRows.BuildProfilePicker();
                    break;
                case CardScreen.BotPicker:
                    _mainRows.BuildBotPicker();
                    break;
                case CardScreen.Main:
                    _mainRows.BuildMain();
                    break;
                case CardScreen.Difficulty:
                    _partPickers.BuildDifficultyPicker();
                    break;
                case CardScreen.Instrument:
                    _mainRows.BuildInstrumentPicker();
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
                    _mainRows.BuildSittingOut();
                    break;
                case CardScreen.Position:
                    _mainRows.BuildPosition();
                    break;
                case CardScreen.Settings:
                    _settings.BuildSettings();
                    break;
                case CardScreen.Highway:
                    _settings.BuildHighway();
                    break;
                case CardScreen.Microphones:
                    _microphones.Build(done: LeaveMicrophones);
                    break;
                case CardScreen.InputMode:
                    _settings.BuildInputModeOptions();
                    break;
                case CardScreen.EnginePreset:
                case CardScreen.NoteTheme:
                case CardScreen.HighwayPreset:
                    _settings.BuildPresetOptions(screen);
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(screen), screen, null);
            }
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
            CloseScreen();
        }
    }
}
