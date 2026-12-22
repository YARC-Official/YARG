using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine.InputSystem;
using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Game;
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
        SatOut,
    }

    internal enum CardMotion
    {
        None,
        FromTopEdge,
        SlideDownThenShow,
    }

    /// <summary>
    /// How a card's view should redraw after the card changed: whether it now shows a different
    /// screen (which resets selection, stepper editing and scroll), which row to select if any, and
    /// which motion plays.
    /// </summary>
    internal readonly struct CardUpdate
    {
        public readonly bool NewScreen;
        public readonly RowKey? SelectRow;
        public readonly CardMotion Motion;

        private CardUpdate(bool newScreen, RowKey? selectRow, CardMotion motion)
        {
            NewScreen = newScreen;
            SelectRow = selectRow;
            Motion = motion;
        }

        public static CardUpdate Refresh(RowKey? selectRow = null) => new(
            newScreen: false,
            selectRow: selectRow,
            motion: CardMotion.None);

        public static CardUpdate RefreshFromTop() => new(
            newScreen: false,
            selectRow: null,
            motion: CardMotion.FromTopEdge);

        public static CardUpdate NewScreenFromTop(RowKey? selectRow) => new(
            newScreen: true,
            selectRow: selectRow,
            motion: CardMotion.FromTopEdge);

        public static CardUpdate SlideDownThenRefresh() => new(
            newScreen: false,
            selectRow: null,
            motion: CardMotion.SlideDownThenShow);

        public static CardUpdate SlideDownThenNewScreen() => new(
            newScreen: true,
            selectRow: null,
            motion: CardMotion.SlideDownThenShow);
    }

    /// <summary>
    /// How a card starts or restarts: its phase and readiness, the options it collected (null keeps
    /// the ones it has).
    /// </summary>
    internal readonly struct CardStart
    {
        public readonly CardPhase Phase;
        public readonly CardReadiness Readiness;
        public readonly CardOptions Options;

        private CardStart(CardPhase phase, CardReadiness readiness, CardOptions options)
        {
            Phase = phase;
            Readiness = readiness;
            Options = options;
        }

        public static CardStart Collapsed() => new(
            phase: CardPhase.Playing,
            readiness: CardReadiness.Collapsed,
            options: null);

        public static CardStart Locked() => new(
            phase: CardPhase.SittingOut,
            readiness: CardReadiness.Open,
            options: null);

        public static CardStart Playing(CardOptions options) => new(
            phase: CardPhase.Playing,
            readiness: CardReadiness.Open,
            options: options);

        public static CardStart PickingInstrument() => new(
            phase: CardPhase.PickingInstrument,
            readiness: CardReadiness.Open,
            options: null);
    }

    /// <summary>
    /// One seated player's card: its phase and readiness (only a playing card can be collapsed or
    /// ready), the screens opened on top of its phase's home screen, the pending mic removal
    /// question, its collected options, and every card action. It announces each change with how
    /// its view should redraw; selection and stepper editing belong to the view. Band-wide
    /// operations go through its band.
    /// </summary>
    internal sealed class Card
    {
        internal static readonly UnityEngine.Color WARNING_COLOR = new UnityEngine.Color32(0xFB, 0x44, 0x3F, 0xFF);
        internal static readonly UnityEngine.Color SITTING_OUT_COLOR = new UnityEngine.Color32(0xFF, 0x9F, 0x1A, 0xFF);

        private enum Stage
        {
            Joining,
            PickingInstrument,
            SittingOut,
            PlayingOpen,
            PlayingCollapsed,
            PlayingReady,
            PlayingSatOut,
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
        private Stage _stage;
        private InputDevice _joinDevice;
        private MicDevice _pendingMicRemoval;
        private YargProfile _pendingProfileTake;

        public Card(Band band, YargPlayer player, InputDevice joinDevice)
        {
            Band = band;
            Player = player;
            _joinDevice = joinDevice;
            _stage = joinDevice != null ? Stage.Joining : Stage.PlayingOpen;
        }

        public event Action<Card, CardUpdate> Changed;

        public Band Band { get; }
        public YargPlayer Player { get; private set; }
        public InputDevice JoinDevice => _joinDevice;
        public CardOptions Options { get; private set; } = new();
        public RowKey? OpenerRow => IsAtHome ? null : _opened[^1].OpenedFrom;

        public MicDevice PendingMicRemoval =>
            Player.DeviceInfo.Microphones.Contains(_pendingMicRemoval) ? _pendingMicRemoval : null;

        public YargProfile PendingProfileTake =>
            _pendingProfileTake != null && Band.TakingDisruptsHolder(this, _pendingProfileTake)
                ? _pendingProfileTake
                : null;

        public CardPhase Phase => _stage switch
        {
            Stage.Joining => CardPhase.Joining,
            Stage.PickingInstrument => CardPhase.PickingInstrument,
            Stage.SittingOut => CardPhase.SittingOut,
            _ => CardPhase.Playing,
        };

        public CardReadiness Readiness => _stage switch
        {
            Stage.PlayingCollapsed => CardReadiness.Collapsed,
            Stage.PlayingReady => CardReadiness.Ready,
            Stage.PlayingSatOut => CardReadiness.SatOut,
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
        public bool IsSatOut => Readiness == CardReadiness.SatOut;
        public bool IsCollapsed => Screen == ScreenId.Main && Readiness != CardReadiness.Open;
        public bool IsExpanded => !IsCollapsed;
        public bool IsPickingProfile => Screen is ScreenId.ProfilePicker or ScreenId.BotPicker;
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
                    CardPhase.Playing => !IsReady && !IsSatOut,
                    _ => true,
                };
                return IsAtHome && phaseLeavesAtTopLevel;
            }
        }

        public void Start(CardStart start)
        {
            _stage = StageFor(start.Phase, start.Readiness);
            if (start.Options != null)
            {
                Options = start.Options;
            }

            _pendingMicRemoval = null;
            _pendingProfileTake = null;
            _opened.Clear();
        }

        public void AttachToProfile(YargPlayer player, InputDevice joinDevice)
        {
            Player = player;
            _joinDevice = joinDevice;
            _stage = Stage.Joining;
            Options = new CardOptions();
            _pendingMicRemoval = null;
            _pendingProfileTake = null;
            _opened.Clear();
        }

        public void ReplaceOptions(CardOptions options) => Options = options;

        public bool TryToggleReady(bool canReady)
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

        public bool TrySitOut(bool canSitOut)
        {
            bool isOpen = Phase == CardPhase.Playing && Readiness == CardReadiness.Open;
            if (!canSitOut || !isOpen)
            {
                return false;
            }

            SetReadiness(CardReadiness.SatOut);
            return true;
        }

        public void ClearReady()
        {
            if (IsReady)
            {
                SetReadiness(CardReadiness.Open);
            }
        }

        public void Pick(RowPick pick, int stepDirection, bool toggleOn)
        {
            switch (pick.Kind)
            {
                case RowPickKind.Profile:
                    PickProfile(pick.Profile);
                    break;
                case RowPickKind.GuestProfile:
                    PickGuestProfile();
                    break;
                case RowPickKind.IgnoreDevice:
                    IgnoreDevice();
                    break;
                case RowPickKind.DropOut:
                    Band.DropOut(this);
                    break;
                case RowPickKind.OpenScreen:
                    OpenScreen(pick.Screen);
                    break;
                case RowPickKind.Done:
                    Done();
                    break;
                case RowPickKind.Ready:
                    ToggleReady();
                    break;
                case RowPickKind.SitOut:
                    SitOut();
                    break;
                case RowPickKind.Instrument:
                    PickInstrument(pick.Instrument, chart: null);
                    break;
                case RowPickKind.VocalChart:
                    PickInstrument(Instrument.PartyVocals, chart: pick.Chart);
                    break;
                case RowPickKind.Difficulty:
                    PickDifficulty(pick.Difficulty);
                    break;
                case RowPickKind.Modifier:
                    ToggleModifier(pick.Modifier, toggleOn);
                    break;
                case RowPickKind.Setting:
                    ToggleSetting(pick.Setting, toggleOn);
                    break;
                case RowPickKind.OpenLane:
                    PickOpenLane(pick.OpenLane);
                    break;
                case RowPickKind.MoveSeat:
                    MoveSeat(stepDirection != 0 ? stepDirection : pick.Direction);
                    break;
                case RowPickKind.Mode:
                    PickMode(pick.Mode);
                    break;
                case RowPickKind.Preset:
                    PickPreset(pick.Screen, pick.Preset);
                    break;
                case RowPickKind.Stepper:
                    StepStepper(pick.Stepper, stepDirection);
                    break;
                case RowPickKind.Mic:
                    PickMic(pick.Mic);
                    break;
            }
        }

        public void Back()
        {
            switch (Screen)
            {
                case ScreenId.ProfilePicker when PendingProfileTake != null:
                    CancelProfileTake();
                    break;
                case ScreenId.BotPicker when PendingProfileTake != null:
                    CancelProfileTake();
                    break;
                case ScreenId.ProfilePicker when IsAtHome:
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

        public bool Expand()
        {
            if (Screen != ScreenId.Main || Readiness != CardReadiness.Collapsed)
            {
                return false;
            }

            SetReadiness(CardReadiness.Open);
            Publish(CardUpdate.RefreshFromTop());
            return true;
        }

        public void Collapse()
        {
            if (!Band.IsEverywhere || !IsExpanded || IsJoining)
            {
                return;
            }

            _stage = Stage.PlayingCollapsed;
            _pendingMicRemoval = null;
            _pendingProfileTake = null;
            _opened.Clear();
            Band.PublishCardsChanged();
            Publish(CardUpdate.SlideDownThenNewScreen());
        }

        public void ClickCard(bool onHeader)
        {
            if (!Band.CanClickCards)
            {
                return;
            }

            if (Screen != ScreenId.Main)
            {
                ClickSubScreen(onHeader);
                return;
            }

            if (IsReady)
            {
                ToggleReady();
                return;
            }

            if (IsSatOut)
            {
                StopSittingOut();
                return;
            }

            if (Expand())
            {
                return;
            }

            if (Band.IsEverywhere && onHeader)
            {
                Back();
            }
        }

        public void HoverRow(RowKey? row, bool fromMouse)
        {
            CancelProfileTakeUnlessOn(row);
            var pending = PendingMicRemoval;
            if (IsOnMicrophonesScreen && pending != null)
            {
                var pendingRow = new RowKey(RowId.Microphone, pending);
                bool hoveredPendingRow = row.HasValue && row.Value.Equals(pendingRow);
                if (!hoveredPendingRow)
                {
                    _pendingMicRemoval = null;
                    Refresh();
                }
            }

            if (fromMouse)
            {
                Band.Seating.Focus(this);
            }
        }

        public void ShowScreen(ScreenId screen, RowKey? openerRow)
        {
            _opened.Add(new ScreenEntry(screen, openedFrom: openerRow));
            ShowNavigatedScreen(selectRow: null);
        }

        public void PopScreen()
        {
            var openedFrom = OpenerRow;
            if (!IsAtHome)
            {
                _opened.RemoveAt(_opened.Count - 1);
            }

            ShowNavigatedScreen(openedFrom);
        }

        public void ResetScreen()
        {
            Publish(CardUpdate.NewScreenFromTop(selectRow: null));
            Band.PublishCardsChanged();
        }

        public void Refresh() => Publish(CardUpdate.Refresh());

        private void Publish(CardUpdate update) => Changed?.Invoke(this, update);

        private void SetReadiness(CardReadiness readiness)
        {
            if (Phase == CardPhase.Playing)
            {
                _stage = StageFor(CardPhase.Playing, readiness);
            }
        }

        private void ClickSubScreen(bool onHeader)
        {
            if (!onHeader)
            {
                return;
            }

            if (Screen == ScreenId.ProfilePicker && IsAtHome)
            {
                Band.DropOut(this);
            }
            else if (IsJoining)
            {
                Back();
            }
            else
            {
                Collapse();
            }
        }

        private void PickGuestProfile()
        {
            _pendingProfileTake = null;
            bool keepsGuest = !IsJoining && Band.Game.IsGuestProfile(Player.Profile);
            if (keepsGuest)
            {
                ReturnHome();
                return;
            }

            Band.PickGuestProfile(this);
            Publish(CardUpdate.NewScreenFromTop(selectRow: null));
        }

        private void PickProfile(YargProfile target)
        {
            bool needsConfirming = Band.TakingDisruptsHolder(this, target) && PendingProfileTake != target;
            if (needsConfirming)
            {
                _pendingProfileTake = target;
                Refresh();
                return;
            }

            _pendingProfileTake = null;
            bool keepsProfile = !IsJoining && target == Player.Profile;
            if (keepsProfile)
            {
                ReturnHome();
                return;
            }

            var result = Band.PickProfile(this, target);
            if (result != ProfilePickResult.Failed)
            {
                Publish(CardUpdate.NewScreenFromTop(selectRow: null));
            }
        }

        private void ReturnHome()
        {
            _opened.Clear();
            ShowNavigatedScreen(selectRow: null);
        }

        private void CancelProfileTake()
        {
            _pendingProfileTake = null;
            Refresh();
        }

        private void CancelProfileTakeUnlessOn(RowKey? row)
        {
            var pending = PendingProfileTake;
            if (pending == null)
            {
                return;
            }

            bool onPendingRow = row.HasValue && row.Value.Equals(new RowKey(RowId.Profile, pending));
            if (!onPendingRow)
            {
                CancelProfileTake();
            }
        }

        private void IgnoreDevice()
        {
            Band.IgnoreDevice(this);
            Band.Game.ShowToast(Band.Game.Text("Menu.DifficultySelect.Band.DeviceIgnored"));
        }

        private void OpenScreen(ScreenId screen)
        {
            if (screen == ScreenId.Instrument)
            {
                OpenInstrumentPicker();
                return;
            }

            ShowScreen(screen, openerRow: RowKey.LinkTo(screen));
        }

        private void ToggleReady()
        {
            if (!Band.ToggleReady(this))
            {
                Refresh();
                return;
            }

            Publish(IsReady ? CardUpdate.SlideDownThenRefresh() : CardUpdate.RefreshFromTop());
        }

        private void SitOut()
        {
            if (!Band.SitOut(this))
            {
                Refresh();
                return;
            }

            Publish(CardUpdate.SlideDownThenRefresh());
        }

        private void StopSittingOut()
        {
            SetReadiness(CardReadiness.Open);
            Band.UnreadyBlockedVocalistsIfSongMode(changed: this);
            Band.PublishCardsChanged();
            Publish(CardUpdate.RefreshFromTop());
        }

        private void PickInstrument(Instrument instrument, PartyVocalsChartPreference? chart)
        {
            bool picked = Band.PickInstrument(card: this, instrument, chart: chart);
            Publish(picked ? CardUpdate.NewScreenFromTop(selectRow: null) : CardUpdate.Refresh());
        }

        private void PickDifficulty(Difficulty difficulty)
        {
            Band.SetDifficulty(this, difficulty);
            _opened.Clear();
            ShowNavigatedScreen(RowId.Ready);
        }

        private void ToggleModifier(Modifier modifier, bool on)
        {
            var possible = Options.Modifiers;
            Band.EditProfile(
                card: this,
                edit: profile => SetModifier(
                    game: Band.Game,
                    profile: profile,
                    possible: possible,
                    modifier: modifier,
                    on: on));
            Refresh();
        }

        private static void SetModifier(Game game, YargProfile profile, IReadOnlyList<Modifier> possible,
            Modifier modifier, bool on)
        {
            if (modifier == Modifier.RangeCompress)
            {
                game.SetNoRangeShifts(profile, possible, on);
            }
            else if (on)
            {
                profile.AddSingleModifier(modifier);
            }
            else
            {
                profile.RemoveModifiers(modifier);
            }
        }

        private void ToggleSetting(ProfileSetting setting, bool on)
        {
            Band.EditProfile(card: this, edit: profile => SetSetting(profile, setting, on));
            Refresh();
        }

        private static void SetSetting(YargProfile profile, ProfileSetting setting, bool on)
        {
            switch (setting)
            {
                case ProfileSetting.MenuControl:
                    profile.CanControlMenus = on;
                    break;
                case ProfileSetting.LeftyFlip:
                    profile.LeftyFlip = on;
                    break;
            }
        }

        private void PickOpenLane(OpenLaneDisplayType openLane)
        {
            Band.EditProfile(card: this, edit: profile => profile.OpenLaneDisplayType = openLane);
            PopScreen();
        }

        private void MoveSeat(int direction)
        {
            if (!Band.MoveSeat(this, direction))
            {
                return;
            }

            bool movedLeft = direction < 0;
            var sameWay = movedLeft ? RowId.MoveLeft : RowId.MoveRight;
            var otherWay = movedLeft ? RowId.MoveRight : RowId.MoveLeft;
            bool canKeepMoving = Band.Seating.CanMove(this, direction);
            Publish(CardUpdate.Refresh(canKeepMoving ? sameWay : otherWay));
        }

        private void PickMode(GameMode mode)
        {
            Band.ChangeInputMode(this, mode);
            PopScreen();
        }

        private void PickPreset(ScreenId presetScreen, Guid preset)
        {
            Band.EditProfile(card: this, edit: profile => SetPreset(presetScreen, profile, preset));
            PopScreen();
        }

        private static void SetPreset(ScreenId presetScreen, YargProfile profile, Guid preset)
        {
            switch (presetScreen)
            {
                case ScreenId.EnginePreset:
                    profile.EnginePreset = preset;
                    break;
                case ScreenId.NoteTheme:
                    profile.ThemePreset = preset;
                    break;
                case ScreenId.HighwayPreset:
                    profile.HighwayPreset = preset;
                    break;
                default:
                    throw new ArgumentOutOfRangeException(nameof(presetScreen), presetScreen, null);
            }
        }

        private void StepStepper(StepperKind stepper, int direction)
        {
            switch (stepper)
            {
                case StepperKind.BorderColor:
                    Band.Game.StepBorderColor(Player.Profile.Id, direction);
                    break;
                case StepperKind.NoteSpeed:
                    StepNoteSpeed(direction);
                    break;
                case StepperKind.TrackLength:
                    StepTrackLength(direction);
                    break;
            }

            Refresh();
        }

        private void StepNoteSpeed(int direction)
        {
            Band.EditProfile(
                card: this,
                edit: profile => profile.NoteSpeed = SteppedValue(
                    current: profile.NoteSpeed,
                    direction: direction,
                    step: ProfileSettingsCatalog.NOTE_SPEED_STEP,
                    min: ProfileSettingsCatalog.NOTE_SPEED_MIN,
                    max: ProfileSettingsCatalog.NOTE_SPEED_MAX));
        }

        private void StepTrackLength(int direction)
        {
            Band.EditProfile(
                card: this,
                edit: profile => profile.HighwayLength = SteppedValue(
                    current: profile.HighwayLength,
                    direction: direction,
                    step: ProfileSettingsCatalog.HIGHWAY_LENGTH_STEP,
                    min: ProfileSettingsCatalog.HIGHWAY_LENGTH_STEP_MIN,
                    max: ProfileSettingsCatalog.HIGHWAY_LENGTH_MAX));
        }

        private static float SteppedValue(float current, int direction, float step, float min, float max)
        {
            float next = (float) Math.Round(current + direction * step, digits: 3);
            return Math.Clamp(next, min, max);
        }

        private void PickMic(MicDevice mic)
        {
            bool confirmingRemoval = PendingMicRemoval == mic;
            if (confirmingRemoval)
            {
                _pendingMicRemoval = null;
                Band.RemoveMicrophone(this, mic);
            }
            else
            {
                _pendingMicRemoval = mic;
            }

            Refresh();
        }

        private void BackFromMain()
        {
            if (IsReady)
            {
                ToggleReady();
            }
            else if (IsSatOut)
            {
                StopSittingOut();
            }
            else
            {
                Collapse();
            }
        }

        private void BackFromMicrophones()
        {
            if (PendingMicRemoval != null)
            {
                _pendingMicRemoval = null;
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

        private void FinishMicSetupAndPop()
        {
            Band.FinishMicSetup(this);
            PopScreen();
        }

        private void OpenInstrumentPicker()
        {
            if (Band.IsInstrumentLocked(this))
            {
                return;
            }

            ClearReady();
            ShowScreen(screen: ScreenId.Instrument, openerRow: RowKey.LinkTo(ScreenId.Instrument));
        }

        private void ShowNavigatedScreen(RowKey? selectRow)
        {
            bool isFolded = Readiness is CardReadiness.Collapsed or CardReadiness.SatOut;
            if (isFolded)
            {
                SetReadiness(CardReadiness.Open);
            }

            Publish(CardUpdate.NewScreenFromTop(selectRow));
            Band.PublishCardsChanged();
        }

        private static Stage StageFor(CardPhase phase, CardReadiness readiness) => phase switch
        {
            CardPhase.Joining => Stage.Joining,
            CardPhase.PickingInstrument => Stage.PickingInstrument,
            CardPhase.SittingOut => Stage.SittingOut,
            _ => readiness switch
            {
                CardReadiness.Collapsed => Stage.PlayingCollapsed,
                CardReadiness.Ready => Stage.PlayingReady,
                CardReadiness.SatOut => Stage.PlayingSatOut,
                _ => Stage.PlayingOpen,
            },
        };
    }
}
