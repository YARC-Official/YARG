using System;
using UnityEngine;
using YARG.Core;
using YARG.Core.Game;
using YARG.Core.Audio;
using YARG.Localization;
using YARG.Input;
using YARG.Menu.DifficultySelect;
using YARG.Menu.ProfileList;
using YARG.Menu.Persistent;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    internal enum KeyAction
    {
        Up,
        Down,
        Left,
        Right,
        Confirm,
        Back,
        Start,
    }

    /// <summary>
    /// Runs one band card: populates <see cref="CardPresenter"/> for the active screen and handles player actions.
    /// </summary>
    internal sealed class CardHandler
    {
        internal static readonly Color WARNING_COLOR = new Color32(0xFB, 0x44, 0x3F, 0xFF);

        private readonly StripSession _session;
        private readonly ScreenBuilder _screenBuilder;

        public CardState Model { get; }
        public CardPresenter View { get; }

        public event Action Rebuilt;

        public CardHandler(StripSession session, CardState model, CardPresenter view,
            StripPresenter stripPresenter)
        {
            _session = session;
            _screenBuilder = new ScreenBuilder(session, model, stripPresenter.RingTemplate);
            Model = model;
            View = view;

            view.Bind(model, stripPresenter);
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

        public void RefreshAfterExternalChange() => Refresh();

        public ScreenContent RebuildScreen() => _screenBuilder.Build(_session.InfoFor(Model));

        private void Rebuild(RowRestore restore)
        {
            var content = RebuildScreen();
            View.ShowContent(content, restore);
            Model.SetSelection(View.SelectedRow?.Key);
            Model.SetEditingStepper(View.EditingRow?.Key);

            FitRows();
            Rebuilt?.Invoke();
        }

        public bool HandleKey(KeyAction key, bool isRepeat = false)
        {
            switch (key)
            {
                case KeyAction.Up:
                    NavigateVertical(direction: -1, isRepeat: isRepeat);
                    return true;
                case KeyAction.Down:
                    NavigateVertical(direction: 1, isRepeat: isRepeat);
                    return true;
                case KeyAction.Left:
                    return AdjustSelection(direction: -1);
                case KeyAction.Right:
                    return AdjustSelection(direction: 1);
                case KeyAction.Confirm:
                    Confirm();
                    return true;
                case KeyAction.Back:
                    Back();
                    return true;
                case KeyAction.Start:
                    ToggleExpanded();
                    return true;
                default:
                    return false;
            }
        }

        public void HandleRowAction(RowAction action)
        {
            switch (action.Kind)
            {
                case RowActionKind.PickProfile:
                case RowActionKind.PickBot:
                    ChooseProfile(action.TargetProfile);
                    break;
                case RowActionKind.IgnoreDevice:
                    IgnoreDevice();
                    break;
                case RowActionKind.DropOut:
                    _session.Disconnect(Model);
                    break;
                case RowActionKind.PushScreen:
                    PushScreenAction(action);
                    break;
                case RowActionKind.PopDone:
                case RowActionKind.CancelRow:
                    CloseScreen();
                    break;
                case RowActionKind.Back:
                    Back();
                    break;
                case RowActionKind.ToggleReady:
                    ToggleReady();
                    break;
                case RowActionKind.ExpandCard:
                    Expand();
                    break;
                case RowActionKind.PickInstrument:
                    ShowPickResult(_session.PickInstrument(Model, action.TargetInstrument.Value));
                    break;
                case RowActionKind.PickVocalChart:
                    ShowPickResult(_session.PickInstrument(
                        Model, Instrument.PartyVocals, action.TargetChart));
                    break;
                case RowActionKind.PickDifficulty:
                    _session.SetDifficulty(Model, action.TargetDifficulty.Value);
                    ShowHome(RowId.Ready);
                    break;
                case RowActionKind.ToggleModifier:
                    ToggleModifier(action);
                    break;
                case RowActionKind.ToggleSetting:
                    ToggleSetting(action);
                    break;
                case RowActionKind.PickOpenLane:
                    PickOpenLane(action);
                    break;
                case RowActionKind.MoveSeat:
                    MoveSeat(action.Direction);
                    break;
                case RowActionKind.PickMode:
                    _session.ChangeInputMode(Model, action.TargetMode.Value);
                    CloseScreen();
                    break;
                case RowActionKind.PickPreset:
                    _session.EditProfile(Model, profile =>
                        ScreenBuilder.ApplyPreset(Model.Screen, profile, action.TargetPreset.Value));
                    CloseScreen();
                    break;
                case RowActionKind.StepperStep:
                    StepStepper(action);
                    break;
                case RowActionKind.RemoveMic:
                    PickMicRow(action.TargetMic);
                    break;
                default:
                    break;
            }
        }

        private void PushScreenAction(RowAction action)
        {
            if (action.TargetScreen == Screen.Instrument)
            {
                OpenInstrumentPicker();
                return;
            }

            PushScreen(action.TargetScreen.Value, action.Row.Value);
        }

        private void IgnoreDevice()
        {
            _session.IgnoreDevice(Model);
            ToastManager.ToastInformation(
                Localize.Key("Menu.DifficultySelect.Band.DeviceIgnored"));
        }

        private void ShowPickResult(bool picked)
        {
            if (picked)
            {
                ShowResetScreen();
            }
            else
            {
                Refresh();
            }
        }

        private void ToggleModifier(RowAction action)
        {
            var modifier = action.TargetModifier.Value;
            var profile = Model.Player.Profile;
            if (modifier == Modifier.RangeCompress)
            {
                _session.EditProfile(Model, target =>
                    PlayerSelectionRules.SetNoRangeShifts(target, Model.Modifiers, action.ToggleOn));
            }
            else
            {
                _session.EditProfile(Model, target => SetModifier(target, modifier, action.ToggleOn));
            }

            Refresh();
        }

        private static void SetModifier(YargProfile profile, Modifier modifier, bool on)
        {
            if (on)
            {
                profile.AddSingleModifier(modifier);
            }
            else
            {
                profile.RemoveModifiers(modifier);
            }
        }

        private void ToggleSetting(RowAction action)
        {
            string settingKey = (string) action.Row.Value.Item;
            _session.EditProfile(Model, profile =>
            {
                switch (settingKey)
                {
                    case "MenuControl":
                        profile.CanControlMenus = action.ToggleOn;
                        break;
                    case "LeftyFlip":
                        profile.LeftyFlip = action.ToggleOn;
                        break;
                }
            });
            Refresh();
        }

        private void PickOpenLane(RowAction action)
        {
            var displayType = (OpenLaneDisplayType) action.Row.Value.Item;
            _session.EditProfile(Model, target => target.OpenLaneDisplayType = displayType);
            CloseScreen();
        }

        private void MoveSeat(int direction)
        {
            if (!_session.MoveCard(Model, direction))
            {
                return;
            }

            Refresh();
            bool movedLeft = direction < 0;
            var sameWay = movedLeft ? RowId.MoveLeft : RowId.MoveRight;
            var otherWay = movedLeft ? RowId.MoveRight : RowId.MoveLeft;
            View.Select(_session.CanMoveCard(Model, direction) ? sameWay : otherWay);
        }

        private void StepStepper(RowAction action)
        {
            var profile = Model.Player.Profile;
            switch (action.TargetStepper)
            {
                case StepperKind.BorderHue:
                    ProfileBorderColors.StepChoice(
                        profileId: profile.Id,
                        direction: action.Direction);
                    break;
                case StepperKind.NoteSpeed:
                    _session.EditProfile(Model, target => target.NoteSpeed = SteppedValue(
                        current: target.NoteSpeed,
                        direction: action.Direction,
                        step: ProfileSettingsCatalog.NOTE_SPEED_STEP,
                        min: ProfileSettingsCatalog.NOTE_SPEED_MIN,
                        max: ProfileSettingsCatalog.NOTE_SPEED_MAX));
                    break;
                case StepperKind.TrackLength:
                    _session.EditProfile(Model, target => target.HighwayLength = SteppedValue(
                        current: target.HighwayLength,
                        direction: action.Direction,
                        step: ProfileSettingsCatalog.HIGHWAY_LENGTH_STEP,
                        min: ProfileSettingsCatalog.HIGHWAY_LENGTH_STEP_MIN,
                        max: ProfileSettingsCatalog.HIGHWAY_LENGTH_MAX));
                    break;
            }

            Refresh();
        }

        private static float SteppedValue(float current, int direction, float step, float min, float max)
        {
            float next = (float) Math.Round(current + direction * step, digits: 3);
            return Math.Clamp(next, min, max);
        }

        private void PickMicRow(object mic)
        {
            if (Model.PendingMicRemoval == mic)
            {
                Model.ClearMicRemoval();
                if (mic is MicDevice device)
                {
                    _session.RemoveMicrophone(Model, device);
                }
                else if (mic is SerializedMic saved)
                {
                    _session.RemoveMissingMicrophone(Model, saved);
                }

                Refresh();
                return;
            }

            Model.RequestMicRemoval(mic);
            Refresh();
        }

        public void FitRows() => View.Fit(Model.IsCollapsed);

        public void RefreshMicrophoneActivity()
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
            if (Model.IsOnMicrophonesScreen && Model.PendingMicRemoval != null && selected != null)
            {
                var pendingKey = new RowKey(RowId.Microphone, Model.PendingMicRemoval);
                if (selected.Key is not RowKey selectedKey || !selectedKey.Equals(pendingKey))
                {
                    Model.ClearMicRemoval();
                    Refresh();
                }
            }

            if (fromMouse)
            {
                _session.FocusCard(Model);
            }
        }

        private void BackFromMicrophones()
        {
            if (Model.PendingMicRemoval != null)
            {
                Model.ClearMicRemoval();
                Refresh();
                return;
            }

            LeaveMicrophones();
        }

        private void LeaveMicrophones()
        {
            _session.FinishMicrophoneSetup(Model);
            CloseScreen();
        }
    }
}
