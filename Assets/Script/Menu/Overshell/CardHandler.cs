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
    /// Runs one band card: populates <see cref="CardPresenter"/> for the active screen and handles player actions.
    /// </summary>
    internal sealed class CardHandler : CardActions
    {
        internal static readonly Color WARNING_COLOR = new Color32(0xFB, 0x44, 0x3F, 0xFF);

        private readonly StripSession _session;
        private readonly ScreenBuilder _screenBuilder;

        public CardState Model { get; }
        public CardPresenter View { get; }

        public event Action Rebuilt;

        public CardHandler(StripSession session, CardState model, CardPresenter view,
            DifficultyRing ringTemplate)
        {
            _session = session;
            _screenBuilder = new ScreenBuilder(
                session, model, view, ringTemplate, this, FitRows, LeaveMicrophones);
            Model = model;
            View = view;

            view.Clicked += OnClicked;
            view.SelectionChanged += OnSelectionChanged;
        }

        public void Refresh()
        {
            var focus = Model.Selection ?? View.SelectedRow?.Key;
            var editing = Model.EditingStepper ?? View.EditingRow?.Key;
            Rebuild(RowRestore.SameScreen(focus, editing));
        }

        public void ShowNewScreen(RowKey? focus = null)
        {
            _session.SyncMicrophoneListening();
            Model.ClearMicRemoval();
            Rebuild(RowRestore.NewScreen(focus));
        }

        public bool ReactsTo(BandChange change, CardState source)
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
                BandChange.Seats                => Model.Screen == Screen.Position,
                _                               => throw new ArgumentOutOfRangeException(nameof(change), change, null),
            };
        }

        private bool IsVocalistOrPicking(YargProfile profile)
        {
            bool vocalist = Model.HasChosenInstrument && profile.GameMode == GameMode.Vocals;
            return vocalist || Model.Screen == Screen.Instrument;
        }

        private void Rebuild(RowRestore restore)
        {
            var screen = Model.Screen;
            string headerText = screen switch
            {
                Screen.ProfilePicker => Localize.Key("Menu.DifficultySelect.Band.ChooseProfile"),
                Screen.BotPicker     => Localize.Key("Menu.ProfileList.Bots"),
                _                        => null,
            };

            var headerProfile = headerText == null ? Model.Player.Profile : null;
            View.BeginContent(
                headerText: headerText,
                headerProfile: headerProfile,
                isHeaderReady: headerProfile != null && Model.IsReady);
            BuildScreen(screen);
            View.EndContent(restore);
            Model.SetSelection(View.SelectedRow?.Key);
            Model.SetEditingStepper(View.EditingRow?.Key);

            FitRows();
            Rebuilt?.Invoke();
        }

        public void FitRows() => View.Fit(Model.IsCollapsed);

        public void TickMicrophones()
        {
            if (Model.IsOnMicrophonesScreen)
            {
                _screenBuilder.UpdateMicrophoneMeters();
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
            if (Model.Screen != Screen.Main || Model.Readiness != Readiness.Collapsed)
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

            Model.SetEditingStepper(View.EditingRow?.Key);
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
                Model.SetEditingStepper(null);
                return;
            }

            switch (Model.Screen)
            {
                case Screen.ProfilePicker:
                case Screen.Instrument when Model.IsAtHome:
                    _session.Disconnect(Model);
                    break;
                case Screen.Main:
                    BackFromMain();
                    break;
                case Screen.SittingOut:
                    OpenInstrumentPicker();
                    break;
                case Screen.Microphones:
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
            Model.SetEditingStepper(null);
            View.SlideDownAndCollapse(() => ShowNewScreen());
        }

        public void ShowHome(RowKey focus)
        {
            Model.GoHome();
            ShowNavigatedScreen(focus);
        }

        public void PushScreen(Screen screen, RowKey openedFrom)
        {
            Model.PushScreen(screen, openedFrom);
            ShowNavigatedScreen(focus: null);
        }

        public void CloseScreen()
        {
            Model.PopScreen(out var openedFrom);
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
            if (_session.InstrumentRules.IsLocked(_session.InfoFor(Model)))
            {
                return;
            }

            Model.ClearReady();
            PushScreen(Screen.Instrument, RowKey.LinkTo(Screen.Instrument));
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

            bool cardIsOnMainScreen = Model.Screen == Screen.Main;
            if (!cardIsOnMainScreen)
            {
                if (!clickedHeader)
                {
                    return;
                }

                if (Model.Screen == Screen.ProfilePicker)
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
            Model.SetSelection(selected?.Key);
            if (Model.IsOnMicrophonesScreen)
            {
                _screenBuilder.OnMicrophoneSelectionChanged(selected);
            }

            if (fromMouse)
            {
                _session.FocusCard(Model);
            }
        }

        private void BuildScreen(Screen screen) => _screenBuilder.BuildScreen(screen);

        private void BackFromMicrophones()
        {
            bool cancelledRemoval = _screenBuilder.CancelMicrophoneRemoval();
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
