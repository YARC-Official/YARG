using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using YARG.Core;
using YARG.Core.Game;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    internal enum CardScreen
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
    /// Every reachable combination of <see cref="CardPhase"/> and <see cref="CardReadiness"/>. Only a playing card
    /// can be collapsed or ready.
    /// </summary>
    internal enum CardState
    {
        Joining,
        PickingInstrument,
        SittingOut,
        PlayingOpen,
        PlayingCollapsed,
        PlayingReady,
    }

    /// <summary>
    /// A card's state; the join device is only set while <see cref="CardState.Joining"/>.
    /// </summary>
    internal readonly struct CardStage
    {
        public readonly CardState State;
        public readonly InputDevice JoinDevice;

        public CardStage(CardState state, InputDevice joinDevice = null)
        {
            State = state;
            JoinDevice = joinDevice;
        }
    }

    /// <summary>
    /// Per-card state: the player's phase in joining the band, readiness, the screens opened on top of the
    /// phase's home screen, and song option caches. Readiness only varies while Playing (see
    /// <see cref="CardState"/>); every other phase reads as Open. <see cref="IsCollapsed"/> means collapsed on
    /// Main; <see cref="IsExpanded"/> is its negation, so a joining or sub-screen card counts as expanded.
    /// </summary>
    internal sealed class CardModel
    {
        private readonly struct ScreenEntry
        {
            public readonly CardScreen Screen;
            public readonly RowKey? OpenedFrom;

            public ScreenEntry(CardScreen screen, RowKey? openedFrom)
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

        public CardPhase Phase => _stage.State switch
        {
            CardState.Joining           => CardPhase.Joining,
            CardState.PickingInstrument => CardPhase.PickingInstrument,
            CardState.SittingOut        => CardPhase.SittingOut,
            _                           => CardPhase.Playing,
        };

        /// <summary>Decided only by <see cref="OvershellSession"/>.</summary>
        public CardReadiness Readiness => _stage.State switch
        {
            CardState.PlayingCollapsed => CardReadiness.Collapsed,
            CardState.PlayingReady     => CardReadiness.Ready,
            _                          => CardReadiness.Open,
        };
        public List<Modifier> Modifiers { get; } = new();
        public Modifier ExcusableModifiers { get; set; }
        public List<Difficulty> Difficulties { get; } = new();

        public CardScreen Home => Phase switch
        {
            CardPhase.Joining           => CardScreen.ProfilePicker,
            CardPhase.PickingInstrument => CardScreen.Instrument,
            CardPhase.SittingOut        => CardScreen.SittingOut,
            _                           => CardScreen.Main,
        };

        public CardScreen Screen => IsAtHome ? Home : _opened[^1].Screen;
        public bool IsAtHome => _opened.Count == 0;

        public bool IsJoining => Phase == CardPhase.Joining;
        public bool HasChosenInstrument => Phase == CardPhase.Playing;
        public bool IsReady => Readiness == CardReadiness.Ready;
        public bool IsCollapsed => Screen == CardScreen.Main && Readiness != CardReadiness.Open;
        public bool IsExpanded => !IsCollapsed;
        public bool IsOnMicrophonesScreen => Screen == CardScreen.Microphones;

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
                    CardPhase.Joining => false,
                    CardPhase.Playing => !IsReady,
                    _                 => true,
                };
                return IsAtHome && phaseLeavesAtTopLevel;
            }
        }

        public CardModel(YargPlayer player)
        {
            Player = player;
            _stage = new CardStage(CardState.PlayingOpen);
        }

        public CardModel(YargPlayer player, InputDevice joinDevice)
        {
            BeginJoin(player, joinDevice);
        }

        public void BeginJoin(YargPlayer player, InputDevice joinDevice)
        {
            Player = player;
            _stage = new CardStage(CardState.Joining, joinDevice);
            Modifiers.Clear();
            Difficulties.Clear();
            ExcusableModifiers = default;
            ReturnHome();
        }

        public void Reset(CardReadiness readiness, CardPhase phase)
        {
            _stage = new CardStage(ToState(phase, readiness));
            ReturnHome();
        }

        /// <summary>Opens a collapsed card's main screen again (it stays not ready).</summary>
        public void Expand()
        {
            if (Readiness == CardReadiness.Collapsed)
            {
                SetReadiness(CardReadiness.Open);
            }
        }

        /// <summary>Folds an everywhere-mode card back to its collapsed playing state.</summary>
        public void Collapse()
        {
            Reset(CardReadiness.Collapsed, CardPhase.Playing);
        }

        /// <summary>Takes back the card's readiness without announcing a band status change.</summary>
        public void ClearReady()
        {
            if (IsReady)
            {
                SetReadiness(CardReadiness.Open);
            }
        }

        public bool ToggleReady(bool canReady)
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

        public void SetReadiness(CardReadiness readiness)
        {
            Debug.Assert(Phase == CardPhase.Playing || readiness == CardReadiness.Open);
            if (Phase == CardPhase.Playing)
            {
                _stage = new CardStage(ToState(CardPhase.Playing, readiness));
            }
        }

        private static CardState ToState(CardPhase phase, CardReadiness readiness) => phase switch
        {
            CardPhase.Joining           => CardState.Joining,
            CardPhase.PickingInstrument => CardState.PickingInstrument,
            CardPhase.SittingOut        => CardState.SittingOut,
            _ => readiness switch
            {
                CardReadiness.Collapsed => CardState.PlayingCollapsed,
                CardReadiness.Ready     => CardState.PlayingReady,
                _                       => CardState.PlayingOpen,
            },
        };

        public void ReturnHome() => _opened.Clear();

        public void Push(CardScreen screen, RowKey? openedFrom)
        {
            _opened.Add(new ScreenEntry(screen, openedFrom));
        }

        public bool Pop(out RowKey? openedFrom)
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
