using System;
using System.Collections.Generic;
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
    /// Where a card is in joining the band; the pending join is only set while <see cref="CardPhase.Joining"/>.
    /// </summary>
    internal readonly struct CardStage
    {
        public readonly CardPhase Phase;
        public readonly PendingJoin Join;

        public CardStage(CardPhase phase, PendingJoin join)
        {
            Phase = phase;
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
        public CardPhase Phase => _stage.Phase;

        /// <summary>Decided only by <see cref="OvershellSession"/>.</summary>
        public CardReadiness Readiness { get; private set; }
        public List<Modifier> Modifiers { get; } = new();
        public Modifier ExcusableModifiers { get; set; }
        public List<Difficulty> Difficulties { get; } = new();
        public VocalsFallback? ModeBeforeVocals { get; set; }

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
            _stage = new CardStage(CardPhase.Playing, default);
            ReturnHome();
        }

        public CardModel(YargPlayer player, PendingJoin join)
        {
            BeginJoin(player, join);
        }

        public void BeginJoin(YargPlayer player, PendingJoin join)
        {
            Player = player;
            Readiness = CardReadiness.Open;
            _stage = new CardStage(CardPhase.Joining, join);
            ReturnHome();
        }

        public void Reset(CardReadiness readiness, CardPhase phase)
        {
            Readiness = readiness;
            _stage = new CardStage(phase, default);
            ReturnHome();
        }

        public void SetReadiness(CardReadiness readiness)
        {
            Readiness = readiness;
        }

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
