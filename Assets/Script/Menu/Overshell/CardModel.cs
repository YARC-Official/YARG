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
        NeedsMicrophone,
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
    /// The device a joining player arrived with and any profile created just for the join, which is removed again
    /// if the join is cancelled.
    /// </summary>
    internal readonly struct PendingJoin
    {
        public readonly InputDevice Device;
        public readonly YargProfile CreatedProfile;

        public PendingJoin(InputDevice device, YargProfile createdProfile)
        {
            Device = device;
            CreatedProfile = createdProfile;
        }
    }

    /// <summary>
    /// Every reachable combination of <see cref="CardPhase"/> and <see cref="CardReadiness"/>. Only a playing card
    /// can be collapsed or ready.
    /// </summary>
    internal enum CardState
    {
        Joining,
        NeedsMicrophone,
        PickingInstrument,
        SittingOut,
        PlayingOpen,
        PlayingCollapsed,
        PlayingReady,
    }

    /// <summary>
    /// A card's state; the pending join is only set while <see cref="CardState.Joining"/>.
    /// </summary>
    internal readonly struct CardStage
    {
        public readonly CardState State;
        public readonly PendingJoin Join;

        public CardStage(CardState state, PendingJoin join = default)
        {
            State = state;
            Join = join;
        }
    }

    /// <summary>
    /// What a card was playing before it picked Vocals, so it can go back if mic setup is cancelled.
    /// </summary>
    internal readonly struct VocalsFallback
    {
        public readonly GameMode Mode;
        public readonly Instrument Instrument;

        public VocalsFallback(GameMode mode, Instrument instrument)
        {
            Mode = mode;
            Instrument = instrument;
        }
    }

    /// <summary>
    /// Per-card state: the player's phase in joining the band, readiness, the screens opened on top of the
    /// phase's home screen, and song option caches.
    /// </summary>
    internal sealed class CardModel
    {
        private readonly struct ScreenEntry
        {
            public readonly CardScreen Screen;
            public readonly string FocusKey;

            public ScreenEntry(CardScreen screen, string focusKey)
            {
                Screen = screen;
                FocusKey = focusKey;
            }
        }

        /// <summary>
        /// The phase's home screen at index 0 and the current screen last. Each entry's focus key is the row
        /// to focus again when the screen above it is closed.
        /// </summary>
        private readonly List<ScreenEntry> _screens = new();

        private CardStage _stage;

        public YargPlayer Player { get; private set; }
        public PendingJoin Join => _stage.Join;

        public CardPhase Phase => _stage.State switch
        {
            CardState.Joining           => CardPhase.Joining,
            CardState.NeedsMicrophone   => CardPhase.NeedsMicrophone,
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

        private VocalsFallback? _modeBeforeVocals;

        private ScreenEntry Current => _screens[^1];

        public CardScreen Screen => Current.Screen;
        public bool IsAtHome => _screens.Count == 1;
        public string RestoreFocusKey => Current.FocusKey;

        public bool IsJoining => Phase == CardPhase.Joining;
        public bool HasChosenInstrument => Phase == CardPhase.Playing;
        public bool IsReady => Readiness == CardReadiness.Ready;
        public bool IsCollapsed => Screen == CardScreen.Main && Readiness != CardReadiness.Open;
        public bool IsExpanded => !IsCollapsed;

        public bool IsAtTopLevel => IsAtHome && Phase switch
        {
            CardPhase.Joining => false,
            CardPhase.Playing => !IsReady,
            _                 => true,
        };

        public CardModel(YargPlayer player)
        {
            Player = player;
            _stage = new CardStage(CardState.PlayingOpen);
            ReturnHome();
        }

        public CardModel(YargPlayer player, PendingJoin join)
        {
            BeginJoin(player, join);
        }

        public void BeginJoin(YargPlayer player, PendingJoin join)
        {
            Player = player;
            _stage = new CardStage(CardState.Joining, join);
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

        public void RememberModeBeforeVocals(GameMode mode)
        {
            var profile = Player.Profile;
            if (mode == GameMode.Vocals && profile.GameMode != GameMode.Vocals)
            {
                _modeBeforeVocals = new VocalsFallback(profile.GameMode, profile.CurrentInstrument);
            }
            else if (mode != GameMode.Vocals)
            {
                _modeBeforeVocals = null;
            }
        }

        public VocalsFallback? TakeModeBeforeVocals()
        {
            var fallback = _modeBeforeVocals;
            _modeBeforeVocals = null;
            return fallback;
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
            CardPhase.NeedsMicrophone   => CardState.NeedsMicrophone,
            CardPhase.PickingInstrument => CardState.PickingInstrument,
            CardPhase.SittingOut        => CardState.SittingOut,
            _ => readiness switch
            {
                CardReadiness.Collapsed => CardState.PlayingCollapsed,
                CardReadiness.Ready     => CardState.PlayingReady,
                _                       => CardState.PlayingOpen,
            },
        };

        public void ReturnHome()
        {
            _screens.Clear();
            var home = Phase switch
            {
                CardPhase.Joining           => CardScreen.ProfilePicker,
                CardPhase.NeedsMicrophone   => CardScreen.Microphones,
                CardPhase.PickingInstrument => CardScreen.Instrument,
                CardPhase.SittingOut        => CardScreen.SittingOut,
                _                           => CardScreen.Main,
            };
            _screens.Add(new ScreenEntry(home, focusKey: null));
        }

        public void Push(CardScreen screen, string focusKey)
        {
            _screens[^1] = new ScreenEntry(Current.Screen, focusKey);
            _screens.Add(new ScreenEntry(screen, focusKey: null));
        }

        public bool Pop()
        {
            if (IsAtHome)
            {
                return false;
            }

            _screens.RemoveAt(_screens.Count - 1);
            return true;
        }
    }
}
