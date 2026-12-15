using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using YARG.Core;
using YARG.Core.Game;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    internal enum Screen
    {
        ProfilePicker,
        BotPicker,
        Main,
        Difficulty,
        Instrument,
        Adjustments,
        Modifiers,
        Accessibility,
        OpenLane,
        SittingOut,
        Position,
        Settings,
        Highway,
        InputMode,
        EnginePreset,
        NoteTheme,
        HighwayPreset,
        Microphones,
    }

    internal enum Phase
    {
        Joining,
        PickingInstrument,
        SittingOut,
        Playing,
    }

    internal enum Readiness
    {
        Open,
        Collapsed,
        Ready,
    }

    /// <summary>
    /// Every reachable combination of <see cref="Phase"/> and <see cref="Readiness"/>. Only a playing card
    /// can be collapsed or ready.
    /// </summary>
    internal enum Stage
    {
        Joining,
        PickingInstrument,
        SittingOut,
        PlayingOpen,
        PlayingCollapsed,
        PlayingReady,
    }

    /// <summary>
    /// A card's state; the join device is only set while <see cref="Stage.Joining"/>.
    /// </summary>
    internal readonly struct CardStage
    {
        public readonly Stage State;
        public readonly InputDevice JoinDevice;

        public CardStage(Stage state, InputDevice joinDevice = null)
        {
            State = state;
            JoinDevice = joinDevice;
        }
    }

    /// <summary>
    /// Per-card state: the player's phase in joining the band, readiness, the screens opened on top of the
    /// phase's home screen, and song option caches. Readiness only varies while Playing (see
    /// <see cref="Stage"/>); every other phase reads as Open. <see cref="IsCollapsed"/> means collapsed on
    /// Main; <see cref="IsExpanded"/> is its negation, so a joining or sub-screen card counts as expanded.
    /// </summary>
    /// <summary>One pushed screen on a card's stack: which screen, and the row that opened it.</summary>
    internal readonly struct ScreenFrame
    {
        public readonly Screen Kind;
        public readonly RowKey? OpenerRowId;

        public ScreenFrame(Screen kind, RowKey? openerRowId)
        {
            Kind = kind;
            OpenerRowId = openerRowId;
        }
    }

    internal sealed class CardState
    {
        private readonly struct ScreenEntry
        {
            public readonly Screen Screen;
            public readonly RowKey? OpenedFrom;

            public ScreenEntry(Screen screen, RowKey? openedFrom)
            {
                Screen = screen;
                OpenedFrom = openedFrom;
            }
        }

        /// <summary>
        /// The screens opened on top of the phase's home screen, the current one last. Each entry remembers the
        /// row that opened it, so that row is focused again when the screen is closed.
        /// </summary>
        private readonly List<ScreenEntry> _opened = new();

        private CardStage _stage;

        public YargPlayer Player { get; private set; }
        public InputDevice JoinDevice => _stage.JoinDevice;

        public Phase Phase => _stage.State switch
        {
            Stage.Joining           => Phase.Joining,
            Stage.PickingInstrument => Phase.PickingInstrument,
            Stage.SittingOut        => Phase.SittingOut,
            _                           => Phase.Playing,
        };

        /// <summary>Decided only by <see cref="StripSession"/>.</summary>
        public Readiness Readiness => _stage.State switch
        {
            Stage.PlayingCollapsed => Readiness.Collapsed,
            Stage.PlayingReady     => Readiness.Ready,
            _                          => Readiness.Open,
        };
        public CollectedOptions Options { get; private set; } = new CollectedOptions();

        public List<Modifier> Modifiers => Options.Modifiers;

        public Modifier ExcusableModifiers
        {
            get => Options.ExcusableModifiers;
            set => Options.ExcusableModifiers = value;
        }

        public List<Difficulty> Difficulties => Options.Difficulties;

        public int OptionsVersion => Options.Version;

        /// <summary>The row the card's view currently has selected, mirrored in on every rebuild.</summary>
        public RowKey? Selection { get; private set; }

        /// <summary>The stepper row being edited in place, mirrored in on every rebuild.</summary>
        public RowKey? EditingStepper { get; private set; }

        /// <summary>The mic (held device or saved binding) whose removal the next pick will confirm.</summary>
        public object PendingMicRemoval { get; private set; }

        public Screen Home => Phase switch
        {
            Phase.Joining           => Screen.ProfilePicker,
            Phase.PickingInstrument => Screen.Instrument,
            Phase.SittingOut        => Screen.SittingOut,
            _                           => Screen.Main,
        };

        public Screen Screen => IsAtHome ? Home : _opened[^1].Screen;

        public Screen TopScreen => Screen;

        public IReadOnlyList<ScreenFrame> ScreenStack
        {
            get
            {
                var frames = new List<ScreenFrame>(_opened.Count);
                foreach (var entry in _opened)
                {
                    frames.Add(new ScreenFrame(
                        kind: entry.Screen,
                        openerRowId: entry.OpenedFrom));
                }

                return frames;
            }
        }

        public bool IsAtHome => _opened.Count == 0;

        public bool IsJoining => Phase == Phase.Joining;
        public bool HasChosenInstrument => Phase == Phase.Playing;
        public bool IsReady => Readiness == Readiness.Ready;
        public bool IsCollapsed => Screen == Screen.Main && Readiness != Readiness.Open;
        public bool IsExpanded => !IsCollapsed;
        public bool IsOnMicrophonesScreen => Screen == Screen.Microphones;

        public bool IsControllerlessClickJoin => IsJoining && JoinDevice == null && !Player.Profile.IsBot &&
            !Player.DeviceInfo.HasControllerAssigned;

        public bool UsesMicrophones => Player.Profile.GameMode == GameMode.Vocals && !Player.Profile.IsBot &&
            !Player.IsReplay;

        public bool IsAtTopLevel
        {
            get
            {
                bool phaseLeavesAtTopLevel = Phase switch
                {
                    Phase.Joining => false,
                    Phase.Playing => !IsReady,
                    _                 => true,
                };
                return IsAtHome && phaseLeavesAtTopLevel;
            }
        }

        public CardState(YargPlayer player)
        {
            Player = player;
            _stage = new CardStage(Stage.PlayingOpen);
        }

        public CardState(YargPlayer player, InputDevice joinDevice)
        {
            BeginJoin(player, joinDevice);
        }

        public void BeginJoin(YargPlayer player, InputDevice joinDevice)
        {
            Player = player;
            _stage = new CardStage(Stage.Joining, joinDevice);
            ReplaceOptions(new CollectedOptions());
            ClearTransientRows();
            GoHome();
        }

        public void Reset(Readiness readiness, Phase phase)
        {
            _stage = new CardStage(ToState(phase, readiness));
            ClearTransientRows();
            GoHome();
        }

        public void ReplaceOptions(CollectedOptions options)
        {
            options.Version = Options.Version + 1;
            Options = options;
        }

        public void SetSelection(RowKey? selection) => Selection = selection;

        public void SetEditingStepper(RowKey? rowKey) => EditingStepper = rowKey;

        public void RequestMicRemoval(object mic) => PendingMicRemoval = mic;

        public void ClearMicRemoval() => PendingMicRemoval = null;

        private void ClearTransientRows()
        {
            Selection = null;
            EditingStepper = null;
            PendingMicRemoval = null;
        }

        /// <summary>Opens a collapsed card's main screen again (it stays not ready).</summary>
        public void Expand()
        {
            if (Readiness == Readiness.Collapsed)
            {
                SetReadiness(Readiness.Open);
            }
        }

        /// <summary>Folds an everywhere-mode card back to its collapsed playing state.</summary>
        public void Collapse()
        {
            Reset(Readiness.Collapsed, Phase.Playing);
        }

        /// <summary>Takes back the card's readiness without announcing a band status change.</summary>
        public void ClearReady()
        {
            if (IsReady)
            {
                SetReadiness(Readiness.Open);
            }
        }

        public bool ToggleReady(bool canReady)
        {
            if (IsReady)
            {
                SetReadiness(Readiness.Open);
                return true;
            }

            if (!canReady)
            {
                return false;
            }

            SetReadiness(Readiness.Ready);
            return true;
        }

        public void SetReadiness(Readiness readiness)
        {
            Debug.Assert(Phase == Phase.Playing || readiness == Readiness.Open);
            if (Phase == Phase.Playing)
            {
                _stage = new CardStage(ToState(Phase.Playing, readiness));
            }
        }

        private static Stage ToState(Phase phase, Readiness readiness) => phase switch
        {
            Phase.Joining           => Stage.Joining,
            Phase.PickingInstrument => Stage.PickingInstrument,
            Phase.SittingOut        => Stage.SittingOut,
            _ => readiness switch
            {
                Readiness.Collapsed => Stage.PlayingCollapsed,
                Readiness.Ready     => Stage.PlayingReady,
                _                       => Stage.PlayingOpen,
            },
        };

        public void GoHome() => _opened.Clear();

        public void PushScreen(Screen screen, RowKey? openedFrom)
        {
            _opened.Add(new ScreenEntry(screen, openedFrom));
        }

        public bool PopScreen(out RowKey? openedFrom)
        {
            if (IsAtHome)
            {
                openedFrom = null;
                return false;
            }

            openedFrom = _opened[^1].OpenedFrom;
            _opened.RemoveAt(_opened.Count - 1);
            return true;
        }
    }
}
