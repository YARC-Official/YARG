using System;
using UnityEngine;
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

        private CardScreen _builtScreen;
        private CardRow _editingItem;

        public CardModel Model { get; }
        public CardView View { get; }

        public event Action Rebuilt;

        public CardController(OvershellSession session, CardModel model, CardView view,
            DifficultyRing ringTemplate)
        {
            _session = session;
            _microphones = new MicrophonesScreen(session, model, view, FitRows);
            _rows = new CardScreenRows(view, this);
            _adjustments = new AdjustmentScreens(model, view, _rows);
            _settings = new SettingsScreens(session, model, view, _rows, this);
            _partPickers = new PartPickerScreens(session, model, view, this);
            _mainRows = new MainScreenRows(session, model, view, _rows, _partPickers, ringTemplate, this);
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

            Model.Expand();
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

            Model.Collapse();
            StopEditing();
            View.SlideDownAndCollapse(Rebuild);
        }

        void ICardNavigator.PushScreen(CardScreen screen, string focusKey) => PushScreen(screen, focusKey);

        void ICardNavigator.PopScreen() => PopScreen();

        void ICardNavigator.ShowChangedScreen() => ShowChangedScreen();

        void ICardNavigator.RebuildFromCurrentTop() => RebuildFromCurrentTop();

        void IMainScreenActions.ToggleReady() => ToggleReady();

        void IMainScreenActions.OpenInstrumentPicker() => OpenInstrumentPicker();

        void IMainScreenActions.ChooseProfile(YargProfile profile) => ChooseProfile(profile);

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
            Model.Expand();
            RebuildFromCurrentTop();
            _session.NotifyBandStatusChanged();
        }

        private void OpenInstrumentPicker()
        {
            if (_session.Rules.IsLocked(Model))
            {
                return;
            }

            Model.ClearReady();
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
