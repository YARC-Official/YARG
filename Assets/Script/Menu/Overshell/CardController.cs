using System;
using System.Collections.Generic;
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
    internal sealed class CardController : CardActions
    {
        internal static readonly Color WARNING_COLOR = new Color32(0xFB, 0x44, 0x3F, 0xFF);

        private readonly OvershellSession _session;
        private readonly MicrophonesScreen _microphones;
        private readonly CardScreenRows _rows;
        private readonly AdjustmentScreens _adjustments;
        private readonly SettingsScreens _settings;
        private readonly PartPickerScreens _partPickers;
        private readonly MainScreenRows _mainRows;
        private readonly Dictionary<CardScreen, Action> _screenBuilders;

        public CardModel Model { get; }
        public CardView View { get; }

        public event Action Rebuilt;

        public CardController(OvershellSession session, CardModel model, CardView view,
            DifficultyRing ringTemplate)
        {
            _session = session;
            _microphones = new MicrophonesScreen(session, model, view, view.RowFactory, FitRows);
            _rows = new CardScreenRows(view, view.RowFactory, this);
            _adjustments = new AdjustmentScreens(session, model, view.RowFactory, _rows);
            _settings = new SettingsScreens(session, model, view, view.RowFactory, _rows, this);
            _partPickers = new PartPickerScreens(session, model, view, view.RowFactory, this);
            _mainRows = new MainScreenRows(
                session, model, view, view.RowFactory, _rows, _partPickers, ringTemplate, this);
            _screenBuilders = CreateScreenBuilders();
            Model = model;
            View = view;

            view.Clicked += OnClicked;
            view.SelectionChanged += OnSelectionChanged;
        }

        public void Refresh() => Rebuild(View.KeepSelection);

        public void ShowNewScreen(RowKey? focus = null)
        {
            _session.SyncMicrophoneListening();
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
                BandChange.Microphones          => profile.GameMode == GameMode.Vocals || Model.IsOnMicrophonesScreen,
                BandChange.MicrophoneListeners  => Model.IsOnMicrophonesScreen,
                BandChange.Vocals               => IsVocalistOrPicking(profile),
                BandChange.Profiles             => Model.IsJoining,
                BandChange.Seats                => Model.Screen == CardScreen.Position,
                _                               => throw new ArgumentOutOfRangeException(nameof(change), change, null),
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
            if (Model.IsOnMicrophonesScreen)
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

        private static bool IsStepperSelected(CardRow selected) =>
            selected != null && selected.IsStepper;

        public void Confirm()
        {
            if (Expand())
            {
                return;
            }

            var selected = View.SelectedRow;
            if (!IsStepperSelected(selected))
            {
                View.ConfirmSelection();
                return;
            }

            if (!View.StopEditing() && selected is ItemCardRow itemRow)
            {
                View.BeginEditing(itemRow);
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
            if (!IsStepperSelected(selected))
            {
                return false;
            }

            if (selected is ItemCardRow itemRow)
            {
                itemRow.Step(direction);
            }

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
            _session.SyncMicrophoneListening();
            View.StopEditing();
            View.SlideDownAndCollapse(() => ShowNewScreen());
        }

        public void ShowHome(RowKey focus)
        {
            Model.ReturnHome();
            ShowNavigatedScreen(focus);
        }

        public void PushScreen(CardScreen screen, RowKey openedFrom)
        {
            Model.Push(screen, openedFrom);
            ShowNavigatedScreen(focus: null);
        }

        public void CloseScreen()
        {
            Model.Pop(out var openedFrom);
            ShowNavigatedScreen(openedFrom);
        }

        private void ShowNavigatedScreen(RowKey? focus)
        {
            Model.Expand();
            AnimateFromTopEdgeAfter(() => ShowNewScreen(focus));
            _session.NotifyBandStatusChanged();
        }

        public void ShowResetScreen()
        {
            AnimateFromTopEdgeAfter(() => ShowNewScreen());
        }

        private void RefreshFromTop()
        {
            AnimateFromTopEdgeAfter(Refresh);
        }

        private void AnimateFromTopEdgeAfter(Action rebuild)
        {
            float topEdge = View.TopEdge;
            rebuild();
            View.AnimateFromTopEdge(topEdge);
        }

        public void OpenInstrumentPicker()
        {
            if (_session.Rules.IsLocked(Model))
            {
                return;
            }

            Model.ClearReady();
            PushScreen(CardScreen.Instrument, RowKey.LinkTo(CardScreen.Instrument));
        }

        public void ChooseProfile(YargProfile profile)
        {
            if (_session.ChooseProfile(Model, profile))
            {
                ShowResetScreen();
            }
        }

        public void ToggleReady()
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

        private void OnClicked(bool clickedHeader)
        {
            if (!_session.CanClickCards)
            {
                return;
            }

            bool cardIsOnMainScreen = Model.Screen == CardScreen.Main;
            if (!cardIsOnMainScreen)
            {
                if (!clickedHeader)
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

            if (_session.IsEverywhere && clickedHeader)
            {
                Back();
            }
        }

        private void OnSelectionChanged(CardRow selected, bool fromMouse)
        {
            if (Model.IsOnMicrophonesScreen)
            {
                _microphones.OnSelectionChanged(selected);
            }

            if (fromMouse)
            {
                _session.FocusCard(Model);
            }
        }

        private Dictionary<CardScreen, Action> CreateScreenBuilders()
        {
            return new Dictionary<CardScreen, Action>
            {
                { CardScreen.ProfilePicker, _mainRows.BuildProfilePicker },
                { CardScreen.BotPicker, _mainRows.BuildBotPicker },
                { CardScreen.Main, _mainRows.BuildMain },
                { CardScreen.Difficulty, _partPickers.BuildDifficultyPicker },
                { CardScreen.Instrument, () => _mainRows.BuildInstrumentPicker() },
                { CardScreen.Adjustments, _adjustments.BuildAdjustments },
                { CardScreen.Modifiers, _adjustments.BuildModifiers },
                { CardScreen.Accessibility, _adjustments.BuildAccessibility },
                { CardScreen.OpenLane, _adjustments.BuildOpenLane },
                { CardScreen.SittingOut, _mainRows.BuildSittingOut },
                { CardScreen.Position, _mainRows.BuildPosition },
                { CardScreen.Settings, _settings.BuildSettings },
                { CardScreen.Highway, _settings.BuildHighway },
                { CardScreen.Microphones, () => _microphones.Build(done: LeaveMicrophones) },
                { CardScreen.InputMode, _settings.BuildInputModeOptions },
                { CardScreen.EnginePreset, () => _settings.BuildPresetOptions(CardScreen.EnginePreset) },
                { CardScreen.NoteTheme, () => _settings.BuildPresetOptions(CardScreen.NoteTheme) },
                { CardScreen.HighwayPreset, () => _settings.BuildPresetOptions(CardScreen.HighwayPreset) },
            };
        }

        private void BuildScreen(CardScreen screen)
        {
            if (!_screenBuilders.TryGetValue(screen, out var buildScreen))
            {
                throw new ArgumentOutOfRangeException(nameof(screen), screen, null);
            }

            buildScreen();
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
