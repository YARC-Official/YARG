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
        Detecting,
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
        InputMode,
        EnginePreset,
        NoteTheme,
        HighwayPreset,
        Microphones,
    }

    internal enum CardPhase
    {
        Detecting,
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

        private readonly Stack<ScreenEntry> _history = new();
        private ScreenEntry _current;

        public YargPlayer Player { get; private set; }
        public PendingJoin Join { get; private set; }
        public CopyCheck CopyCheck { get; private set; }
        public CardPhase Phase { get; private set; }
        public CardReadiness Readiness { get; set; }
        public List<Modifier> Modifiers { get; } = new();
        public Modifier ExcusableModifiers { get; set; }
        public List<Difficulty> Difficulties { get; } = new();
        public VocalsFallback? ModeBeforeVocals { get; set; }

        public CardScreen Screen => _current.Screen;
        public bool IsAtHome => _history.Count == 0;
        public string RestoreFocusKey => _current.FocusKey;

        public bool IsJoining => Phase is CardPhase.Detecting or CardPhase.Joining;
        public bool HasChosenInstrument => Phase == CardPhase.Playing;
        public bool IsReady => Readiness == CardReadiness.Ready;
        public bool IsCollapsed => Screen == CardScreen.Main && Readiness != CardReadiness.Open;
        public bool IsExpanded => !IsCollapsed;

        public bool IsAtTopLevel => IsAtHome && Phase switch
        {
            CardPhase.Detecting or CardPhase.Joining => false,
            CardPhase.Playing                        => !IsReady,
            _                                        => true,
        };

        public CardModel(YargPlayer player)
        {
            Player = player;
            Phase = CardPhase.Playing;
            ReturnHome();
        }

        public CardModel(YargPlayer player, PendingJoin join)
        {
            BeginJoin(player, join);
        }

        public void BeginJoin(YargPlayer player, PendingJoin join)
        {
            Player = player;
            Join = join;
            Readiness = CardReadiness.Open;
            Phase = CopyCheck == null ? CardPhase.Joining : CardPhase.Detecting;
            ReturnHome();
        }

        public void BeginCopyCheck(CopyCheck check)
        {
            CopyCheck = check;
            Phase = CardPhase.Detecting;
            ReturnHome();
        }

        public void EndCopyCheck()
        {
            CopyCheck = null;
            Phase = CardPhase.Joining;
            ReturnHome();
        }

        public void Reset(CardReadiness readiness, CardPhase phase)
        {
            Readiness = readiness;
            Phase = phase;
            Join = default;
            CopyCheck = null;
            ReturnHome();
        }

        public void ReturnHome()
        {
            _history.Clear();
            var home = Phase switch
            {
                CardPhase.Detecting         => CardScreen.Detecting,
                CardPhase.Joining           => CardScreen.ProfilePicker,
                CardPhase.NeedsMicrophone   => CardScreen.Microphones,
                CardPhase.PickingInstrument => CardScreen.Instrument,
                CardPhase.SittingOut        => CardScreen.SittingOut,
                _                           => CardScreen.Main,
            };
            _current = new ScreenEntry(home, focusKey: null);
        }

        public void Push(CardScreen screen, string focusKey)
        {
            _history.Push(new ScreenEntry(_current.Screen, focusKey));
            _current = new ScreenEntry(screen, focusKey: null);
        }

        public bool Pop()
        {
            if (_history.Count == 0)
            {
                return false;
            }

            _current = _history.Pop();
            return true;
        }
    }
}
