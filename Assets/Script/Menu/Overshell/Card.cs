using System;
using System.Collections.Generic;
using UnityEngine.InputSystem;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Game;
using YARG.Menu.DifficultySelect;
using YARG.Menu.ProfileList;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    internal enum CardPhase
    {
        Joining,
        PickingInstrument,
        SittingOut,
        Playing,
    }

    internal enum CardReadiness
    {
        Open,
        Collapsed,
        Ready,
    }

    /// <summary>
    /// One seated player's card: its phase and readiness (only a playing card can be collapsed or
    /// ready), the screens opened on top of its phase home, selection/editing mirrors, and every
    /// card-local action. The card reaches its view only through `CardDisplay`; band-wide
    /// operations go through its Band.
    /// </summary>
    internal sealed class Card
    {
        internal static readonly UnityEngine.Color WARNING_COLOR = new UnityEngine.Color32(0xFB, 0x44, 0x3F, 0xFF);

        private enum Stage
        {
            Joining,
            PickingInstrument,
            SittingOut,
            PlayingOpen,
            PlayingCollapsed,
            PlayingReady,
        }

        private readonly struct CardStage
        {
            public readonly Stage State;
            public readonly InputDevice JoinDevice;

            public CardStage(Stage state, InputDevice joinDevice = null)
            {
                State = state;
                JoinDevice = joinDevice;
            }
        }

        private readonly struct ScreenEntry
        {
            public readonly ScreenId Screen;
            public readonly RowKey? OpenedFrom;

            public ScreenEntry(ScreenId screen, RowKey? openedFrom)
            {
                Screen = screen;
                OpenedFrom = openedFrom;
            }
        }

        private readonly List<ScreenEntry> _opened = new();
        private CardStage _stage;
        private CardOptions _options = new();
        private RowKey? _selection;
        private RowKey? _editingStepper;
        private object _pendingMicRemoval;
        private bool _lockedSittingOut;

        public Card(Band band, SongChoice songs, YargPlayer player, InputDevice joinDevice)
        {
            Band = band;
            Songs = songs;
            Player = player;
            _stage = joinDevice != null
                ? new CardStage(Stage.Joining, joinDevice)
                : new CardStage(Stage.PlayingOpen);
        }

        public Band Band { get; }
        public SongChoice Songs { get; }
        public YargPlayer Player { get; private set; }
        public CardDisplay Display { get; private set; }
        public InputDevice JoinDevice => _stage.JoinDevice;
        public bool IsLockedSittingOut => _lockedSittingOut;
        public CardOptions Options => _options;
        public RowKey? Selection => _selection;
        public RowKey? OpenerRow => _opened.Count > 0 ? _opened[^1].OpenedFrom : null;
        public RowKey? EditingStepper => _editingStepper;
        public object PendingMicRemoval => _pendingMicRemoval;
        public event Action<Card, bool> Changed;

        public CardPhase Phase => _stage.State switch
        {
            Stage.Joining => CardPhase.Joining,
            Stage.PickingInstrument => CardPhase.PickingInstrument,
            Stage.SittingOut => CardPhase.SittingOut,
            _ => CardPhase.Playing,
        };

        public CardReadiness Readiness => _stage.State switch
        {
            Stage.PlayingCollapsed => CardReadiness.Collapsed,
            Stage.PlayingReady => CardReadiness.Ready,
            _ => CardReadiness.Open,
        };

        public ScreenId HomeScreen => Phase switch
        {
            CardPhase.Joining => ScreenId.ProfilePicker,
            CardPhase.PickingInstrument => ScreenId.Instrument,
            CardPhase.SittingOut => ScreenId.SittingOut,
            _ => ScreenId.Main,
        };

        public ScreenId Screen => IsAtHome ? HomeScreen : _opened[^1].Screen;
        public bool IsAtHome => _opened.Count == 0;
        public bool IsJoining => Phase == CardPhase.Joining;
        public bool HasChosenInstrument => Phase == CardPhase.Playing;
        public bool IsReady => Readiness == CardReadiness.Ready;
        public bool IsCollapsed => Screen == ScreenId.Main && Readiness != CardReadiness.Open;
        public bool IsExpanded => !IsCollapsed;
        public bool IsOnMicrophonesScreen => Screen == ScreenId.Microphones;

        public bool IsControllerlessClickJoin =>
            IsJoining && JoinDevice == null && !Player.Profile.IsBot &&
            !Player.DeviceInfo.HasControllerAssigned;

        public bool UsesMicrophones =>
            Player.Profile.GameMode == GameMode.Vocals && !Player.Profile.IsBot && !Player.IsReplay;

        public bool IsAtTopLevel
        {
            get
            {
                bool phaseLeavesAtTopLevel = Phase switch
                {
                    CardPhase.Joining => false,
                    CardPhase.Playing => !IsReady,
                    _ => true,
                };
                return IsAtHome && phaseLeavesAtTopLevel;
            }
        }

        public void AttachDisplay(CardDisplay display) => Display = display;

        public void ClearPendingMicRemoval() => _pendingMicRemoval = null;

        public void AttachToProfile(YargPlayer player, InputDevice joinDevice)
        {
            Player = player;
            _stage = new CardStage(Stage.Joining, joinDevice);
            ReplaceOptions(new CardOptions());
            ClearTransientRows();
            GoHome();
        }

        public void ApplyStart(CardPhase phase, CardReadiness readiness, CardOptions options, bool lockedSittingOut)
        {
            _stage = new CardStage(ToState(
                phase: phase,
                readiness: readiness));
            _lockedSittingOut = lockedSittingOut;
            if (options != null)
            {
                ReplaceOptions(options);
            }

            ClearTransientRows();
            GoHome();
        }

        public void ReplaceOptions(CardOptions options)
        {
            options.Version = _options.Version + 1;
            _options = options;
        }

        internal void SetReadiness(CardReadiness readiness)
        {
            if (Phase == CardPhase.Playing)
            {
                _stage = new CardStage(ToState(
                    phase: CardPhase.Playing,
                    readiness: readiness));
            }
        }

        internal void ClearReady()
        {
            if (IsReady)
            {
                SetReadiness(CardReadiness.Open);
            }
        }

        internal bool TryToggleReady(bool canReady)
        {
            if (IsReady)
            {
                SetReadiness(CardReadiness.Open);
                return true;
            }

            if (!canReady)
            {
                return false;
            }

            SetReadiness(CardReadiness.Ready);
            return true;
        }

        internal void ResetScreen()
        {
            ShowResetScreen();
            Band.SyncMicrophoneListening();
        }

        public bool HandleKey(StripKey key)
        {
            switch (key.Kind)
            {
                case KeyAction.Up:
                    NavigateVertical(direction: -1, isRepeat: key.IsHeldRepeat);
                    return true;
                case KeyAction.Down:
                    NavigateVertical(direction: 1, isRepeat: key.IsHeldRepeat);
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

        public void HandleRowPick(ShownRow row, int stepDirection, bool toggleOn = false)
        {
            switch (row.Pick)
            {
                case PickKind.PickProfile:
                case PickKind.PickBot:
                    ChooseProfile(row.TargetProfile);
                    break;
                case PickKind.IgnoreDevice:
                    IgnoreDevice();
                    break;
                case PickKind.DropOut:
                    Band.DropOut(this);
                    break;
                case PickKind.PushScreen:
                    PushScreenAction(row);
                    break;
                case PickKind.PopDone:
                    Done();
                    break;
                case PickKind.ToggleReady:
                    ToggleReady();
                    break;
                case PickKind.PickInstrument:
                    ShowPickResult(Band.ApplyInstrumentPick(
                        card: this,
                        instrument: row.TargetInstrument.Value));
                    break;
                case PickKind.PickVocalChart:
                    ShowPickResult(Band.ApplyInstrumentPick(
                        card: this,
                        instrument: Instrument.PartyVocals,
                        chart: row.TargetChart));
                    break;
                case PickKind.PickDifficulty:
                    Band.SetDifficulty(
                        card: this,
                        difficulty: row.TargetDifficulty.Value);
                    ShowHome(RowId.Ready);
                    break;
                case PickKind.ToggleModifier:
                    ToggleModifier(
                        modifier: row.TargetModifier.Value,
                        toggleOn: toggleOn);
                    break;
                case PickKind.ToggleSetting:
                    ToggleSetting(
                        settingKey: row.SettingKey,
                        toggleOn: toggleOn);
                    break;
                case PickKind.PickOpenLane:
                    Band.EditProfile(
                        card: this,
                        edit: profile => profile.OpenLaneDisplayType = row.TargetOpenLane.Value);
                    PopScreen();
                    break;
                case PickKind.MoveSeat:
                    MoveSeat(stepDirection != 0 ? stepDirection : row.BuiltDirection);
                    break;
                case PickKind.PickMode:
                    Band.ChangeInputMode(
                        card: this,
                        mode: row.TargetMode.Value);
                    PopScreen();
                    break;
                case PickKind.PickPreset:
                    Band.EditProfile(
                        card: this,
                        edit: profile => ScreenRows.ApplyPreset(
                            setting: Screen,
                            target: profile,
                            presetId: row.TargetPreset.Value));
                    PopScreen();
                    break;
                case PickKind.StepperStep:
                    StepStepper(
                        stepper: row.StepperKind.Value,
                        direction: stepDirection);
                    break;
                case PickKind.RemoveMic:
                    PickMicRow(row.TargetMic);
                    break;
            }
        }

        public void HandleRowHover(ShownRow row, bool fromMouse)
        {
            _selection = row?.Key;
            if (IsOnMicrophonesScreen && _pendingMicRemoval != null && row != null)
            {
                var pendingKey = new RowKey(RowId.Microphone, _pendingMicRemoval);
                if (row.Key is not RowKey selectedKey || !selectedKey.Equals(pendingKey))
                {
                    ClearPendingMicRemoval();
                    Refresh();
                }
            }

            if (fromMouse)
            {
                Band.FocusCard(this);
            }
        }

        public void HandleHeaderClicked(bool clickedHeader)
        {
            if (!Band.CanClickCards)
            {
                return;
            }

            if (Screen != ScreenId.Main)
            {
                HandleSubScreenHeaderClicked(clickedHeader);
                return;
            }

            if (IsReady)
            {
                ToggleReady();
                return;
            }

            if (TryExpand())
            {
                return;
            }

            if (Band.IsEverywhere && clickedHeader)
            {
                Back();
            }
        }

        public void ShowScreen(ScreenId screen, RowKey? openerRow)
        {
            _opened.Add(new ScreenEntry(
                screen: screen,
                openedFrom: openerRow));
            ShowNavigatedScreen(focus: null);
        }

        public void PopScreen()
        {
            RowKey? openedFrom = null;
            if (!IsAtHome)
            {
                openedFrom = _opened[^1].OpenedFrom;
                _opened.RemoveAt(_opened.Count - 1);
            }

            ShowNavigatedScreen(openedFrom);
        }

        public void FinishMicSetupAndPop()
        {
            Band.FinishMicSetup(this);
            PopScreen();
        }

        public void ResetToHome()
        {
            GoHome();
            ShowResetScreen();
        }

        public void ToggleReady()
        {
            if (!Band.ToggleReady(this))
            {
                Refresh();
                return;
            }

            if (IsReady)
            {
                Display?.SlideDownAndCollapse(Refresh);
                return;
            }

            RefreshFromTop();
        }

        public void Unready()
        {
            if (IsReady)
            {
                ClearReady();
                RefreshFromTop();
            }
        }

        public void Expand() => TryExpand();

        public void Collapse()
        {
            if (!Band.IsEverywhere || !IsExpanded || IsJoining)
            {
                return;
            }

            _stage = new CardStage(Stage.PlayingCollapsed);
            ClearTransientRows();
            GoHome();
            Band.SyncMicrophoneListening();
            Display?.StopEditing();
            _editingStepper = null;
            Display?.SlideDownAndCollapse(() => ShowFreshScreen());
        }

        public void DropOut() => Band.DropOut(this);

        public ProfilePickResult PickProfile(YargProfile target)
        {
            var result = Band.PickProfile(
                picker: this,
                target: target);
            if (result != ProfilePickResult.Failed)
            {
                ShowResetScreen();
            }

            return result;
        }

        public void Refresh()
        {
            var focus = _selection ?? Display?.SelectedRowKey;
            var editing = _editingStepper ?? Display?.EditingRowKey;
            Rebuild(
                newScreen: false,
                focus: focus,
                editing: editing);
        }

        internal void ShowFreshScreen() => Rebuild(
            newScreen: true,
            focus: null,
            editing: null);

        private void HandleSubScreenHeaderClicked(bool clickedHeader)
        {
            if (!clickedHeader)
            {
                return;
            }

            if (Screen == ScreenId.ProfilePicker)
            {
                Band.DropOut(this);
            }
            else
            {
                Collapse();
            }
        }

        private void PushScreenAction(ShownRow row)
        {
            if (row.TargetScreen == ScreenId.Instrument)
            {
                OpenInstrumentPicker();
                return;
            }

            ShowScreen(
                screen: row.TargetScreen.Value,
                openerRow: row.Key);
        }

        private void IgnoreDevice()
        {
            Band.IgnoreDevice(this);
            Band.Outside.ShowToast(Band.Outside.Text("Menu.DifficultySelect.Band.DeviceIgnored"));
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

        private void ToggleModifier(Modifier modifier, bool toggleOn)
        {
            if (modifier == Modifier.RangeCompress)
            {
                Band.EditProfile(
                    card: this,
                    edit: target => Band.Outside.SetNoRangeShifts(
                        profile: target,
                        possible: Options.Modifiers,
                        on: toggleOn));
            }
            else
            {
                Band.EditProfile(
                    card: this,
                    edit: target => SetModifier(
                        profile: target,
                        modifier: modifier,
                        on: toggleOn));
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

        private void ToggleSetting(string settingKey, bool toggleOn)
        {
            Band.EditProfile(
                card: this,
                edit: profile =>
                {
                    switch (settingKey)
                    {
                        case "MenuControl":
                            profile.CanControlMenus = toggleOn;
                            break;
                        case "LeftyFlip":
                            profile.LeftyFlip = toggleOn;
                            break;
                    }
                });
            Refresh();
        }

        private void MoveSeat(int direction)
        {
            if (!Band.MoveSeat(
                card: this,
                direction: direction))
            {
                return;
            }

            Refresh();
            bool movedLeft = direction < 0;
            var sameWay = movedLeft ? RowId.MoveLeft : RowId.MoveRight;
            var otherWay = movedLeft ? RowId.MoveRight : RowId.MoveLeft;
            Display?.SelectRow((RowKey) (Band.CanMoveSeat(this, direction) ? sameWay : otherWay));
        }

        private void StepStepper(StepperKind stepper, int direction)
        {
            var profile = Player.Profile;
            switch (stepper)
            {
                case StepperKind.BorderColor:
                    Band.Outside.StepBorderColor(
                        profileId: profile.Id,
                        direction: direction);
                    break;
                case StepperKind.NoteSpeed:
                    Band.EditProfile(
                        card: this,
                        edit: target => target.NoteSpeed = SteppedValue(
                            current: target.NoteSpeed,
                            direction: direction,
                            step: ProfileSettingsCatalog.NOTE_SPEED_STEP,
                            min: ProfileSettingsCatalog.NOTE_SPEED_MIN,
                            max: ProfileSettingsCatalog.NOTE_SPEED_MAX));
                    break;
                case StepperKind.TrackLength:
                    Band.EditProfile(
                        card: this,
                        edit: target => target.HighwayLength = SteppedValue(
                            current: target.HighwayLength,
                            direction: direction,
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
            if (Equals(_pendingMicRemoval, mic))
            {
                ClearPendingMicRemoval();
                if (mic is MicDevice device)
                {
                    Band.RemoveMicrophone(
                        card: this,
                        device: device);
                }
                else if (mic is SerializedMic saved)
                {
                    Band.RemoveMissingMicrophone(
                        card: this,
                        saved: saved);
                }

                Refresh();
                return;
            }

            _pendingMicRemoval = mic;
            Refresh();
        }

        private bool TryExpand()
        {
            if (Screen != ScreenId.Main || Readiness != CardReadiness.Collapsed)
            {
                return false;
            }

            SetReadiness(CardReadiness.Open);
            RefreshFromTop();
            return true;
        }

        public void ToggleExpanded()
        {
            if (IsJoining)
            {
                return;
            }

            if (IsExpanded)
            {
                Back();
            }
            else
            {
                Expand();
            }
        }

        private void Confirm()
        {
            if (TryExpand())
            {
                return;
            }

            if (Display == null)
            {
                return;
            }

            if (!Display.SelectedIsStepper)
            {
                Display.ConfirmSelected();
                return;
            }

            if (!Display.StopEditing())
            {
                Display.BeginEditingSelected();
            }

            _editingStepper = Display.EditingRowKey;
        }

        private void NavigateVertical(int direction, bool isRepeat)
        {
            if (Display == null)
            {
                return;
            }

            if (Display.EditingRowKey.HasValue)
            {
                Display.StepSelectedStepper(-direction);
                return;
            }

            if (direction < 0)
            {
                Display.SelectPrevious(isRepeat: isRepeat);
            }
            else
            {
                Display.SelectNext(isRepeat: isRepeat);
            }
        }

        private bool AdjustSelection(int direction)
        {
            if (Display == null || !Display.SelectedIsStepper)
            {
                return false;
            }

            Display.StepSelectedStepper(direction);
            return true;
        }

        private void Back()
        {
            if (Display != null && Display.StopEditing())
            {
                _editingStepper = null;
                return;
            }

            switch (Screen)
            {
                case ScreenId.ProfilePicker:
                    Band.DropOut(this);
                    break;
                case ScreenId.Instrument when IsAtHome:
                    Band.DropOut(this);
                    break;
                case ScreenId.Main:
                    BackFromMain();
                    break;
                case ScreenId.SittingOut:
                    OpenInstrumentPicker();
                    break;
                case ScreenId.Microphones:
                    BackFromMicrophones();
                    break;
                default:
                    PopScreen();
                    break;
            }
        }

        private void BackFromMain()
        {
            if (IsReady)
            {
                ToggleReady();
            }
            else
            {
                Collapse();
            }
        }

        private void ShowHome(RowKey focus)
        {
            GoHome();
            ShowNavigatedScreen(focus);
        }

        private void ShowNavigatedScreen(RowKey? focus)
        {
            if (Readiness == CardReadiness.Collapsed)
            {
                SetReadiness(CardReadiness.Open);
            }

            AnimateFromTopEdgeAfter(() => Rebuild(
                newScreen: true,
                focus: focus,
                editing: null));
            Band.PublishCardsChanged();
        }

        private void ShowResetScreen() => AnimateFromTopEdgeAfter(ShowFreshScreen);

        private void RefreshFromTop() => AnimateFromTopEdgeAfter(Refresh);

        private void AnimateFromTopEdgeAfter(Action rebuild)
        {
            float topEdge = Display?.TopEdge ?? 0f;
            rebuild();
            Display?.AnimateFromTopEdge(topEdge);
        }

        private void OpenInstrumentPicker()
        {
            if (Band.IsInstrumentLocked(this))
            {
                return;
            }

            ClearReady();
            ShowScreen(
                screen: ScreenId.Instrument,
                openerRow: RowKey.LinkTo(ScreenId.Instrument));
        }

        private void ChooseProfile(YargProfile profile) => PickProfile(profile);

        private void BackFromMicrophones()
        {
            if (_pendingMicRemoval != null)
            {
                ClearPendingMicRemoval();
                Refresh();
                return;
            }

            FinishMicSetupAndPop();
        }

        private void Done()
        {
            if (IsOnMicrophonesScreen)
            {
                FinishMicSetupAndPop();
                return;
            }

            PopScreen();
        }

        private void Rebuild(bool newScreen, RowKey? focus, RowKey? editing)
        {
            _selection = focus;
            _editingStepper = editing;
            Changed?.Invoke(this, newScreen);
            if (Display != null)
            {
                _selection = Display.SelectedRowKey;
                _editingStepper = Display.EditingRowKey;
            }
        }

        private void ClearTransientRows()
        {
            _selection = null;
            _editingStepper = null;
            _pendingMicRemoval = null;
        }

        private void GoHome() => _opened.Clear();

        private static Stage ToState(CardPhase phase, CardReadiness readiness) => phase switch
        {
            CardPhase.Joining => Stage.Joining,
            CardPhase.PickingInstrument => Stage.PickingInstrument,
            CardPhase.SittingOut => Stage.SittingOut,
            _ => readiness switch
            {
                CardReadiness.Collapsed => Stage.PlayingCollapsed,
                CardReadiness.Ready => Stage.PlayingReady,
                _ => Stage.PlayingOpen,
            },
        };
    }
}
