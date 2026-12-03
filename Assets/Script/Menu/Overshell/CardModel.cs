using System;
using System.Collections.Generic;
using YARG.Core;
using YARG.Core.Game;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Screen or submenu a player's band card shows.
    /// </summary>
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
        /// <summary>Lists the player's overshell settings.</summary>
        Settings,
        /// <summary>Generic picker submenu showing selectable values for a single chosen setting.</summary>
        SettingOptions,
    }

    /// <summary>
    /// A selectable choice in a band card's generic setting-options submenu.
    /// </summary>
    internal readonly struct SettingOption
    {
        public readonly string Label;
        public readonly bool IsCurrent;
        public readonly Action Pick;

        public SettingOption(string label, bool isCurrent, Action pick)
        {
            Label = label;
            IsCurrent = isCurrent;
            Pick = pick;
        }
    }

    /// <summary>
    /// Input device a card needs before it can ready up.
    /// </summary>
    internal enum MissingDevice
    {
        None,
        Microphone,
        Controller,
    }

    /// <summary>
    /// Whether a card's main screen is open, folded down by the player, or folded because the player is ready.
    /// </summary>
    internal enum CardReadiness
    {
        Open,
        Collapsed,
        Ready,
    }

    /// <summary>
    /// One player's card in the overshell: who it belongs to, its ready state, and its screen history. Back
    /// returns to the previous screen and re-selects the row that opened the submenu. A new card shows the
    /// profile picker until the session gives it a first screen. Only <see cref="OvershellSession"/> changes it.
    /// </summary>
    internal sealed class CardModel
    {
        private readonly struct ScreenEntry
        {
            public readonly CardScreen Screen;
            public readonly string FocusKey;
            public readonly string SettingTitle;
            public readonly List<SettingOption> SettingOptions;

            public ScreenEntry(CardScreen screen, string focusKey, string settingTitle,
                List<SettingOption> settingOptions)
            {
                Screen = screen;
                FocusKey = focusKey;
                SettingTitle = settingTitle;
                SettingOptions = settingOptions;
            }
        }

        private readonly Stack<ScreenEntry> _history = new();
        private ScreenEntry _current;

        public YargPlayer Player { get; set; }

        public CardReadiness Readiness { get; set; }
        public bool IsLocked { get; set; }
        public MissingDevice MissingDevice { get; set; }

        public List<Modifier> Modifiers { get; } = new();
        public Modifier ExcusableModifiers { get; set; }
        public List<Difficulty> Difficulties { get; } = new();

        public CardScreen Screen => _current.Screen;
        public int Depth => _history.Count;
        public string SettingTitle => _current.SettingTitle;
        public List<SettingOption> SettingOptions => _current.SettingOptions;
        public string RestoreFocusKey => _current.FocusKey;

        public bool IsJoining => Screen == CardScreen.ProfilePicker && Depth == 0;
        public bool IsReady => Readiness == CardReadiness.Ready;
        public bool IsCollapsed => Screen == CardScreen.Main && Readiness != CardReadiness.Open;
        public bool IsExpanded => !IsCollapsed;

        public bool IsAtTopLevel => Screen switch
        {
            CardScreen.Main       => !IsReady,
            CardScreen.SittingOut => true,
            CardScreen.Instrument => Depth == 0,
            _                      => false,
        };

        public bool HasChosenInstrument => Screen switch
        {
            CardScreen.ProfilePicker => false,
            CardScreen.BotPicker     => false,
            CardScreen.SittingOut    => false,
            CardScreen.Instrument    => Depth > 0 && _history.Peek().Screen == CardScreen.Main,
            _                         => true,
        };

        public event Action RebuildRequested;

        public void RequestRebuild() => RebuildRequested?.Invoke();

        public void ResetReadiness(CardReadiness readiness)
        {
            Readiness = readiness;
            MissingDevice = MissingDevice.None;
            IsLocked = false;
        }

        public void Unready()
        {
            if (IsReady)
            {
                Readiness = CardReadiness.Open;
            }
        }

        public bool TryExpand()
        {
            bool canExpand = Screen == CardScreen.Main && Readiness == CardReadiness.Collapsed;
            if (!canExpand)
            {
                return false;
            }

            Readiness = CardReadiness.Open;
            return true;
        }

        public bool TryCollapse()
        {
            bool canCollapse = Screen == CardScreen.Main && Readiness == CardReadiness.Open;
            if (!canCollapse)
            {
                return false;
            }

            Readiness = CardReadiness.Collapsed;
            return true;
        }

        public void ClearManualCollapse()
        {
            if (Readiness == CardReadiness.Collapsed)
            {
                Readiness = CardReadiness.Open;
            }
        }

        internal void SetRoot(CardScreen screen)
        {
            _history.Clear();
            _current = new ScreenEntry(screen, focusKey: null, settingTitle: null, settingOptions: null);
        }

        internal void Push(CardScreen screen, string focusKey, string settingTitle,
            List<SettingOption> settingOptions)
        {
            var previous = new ScreenEntry(_current.Screen, focusKey, _current.SettingTitle, _current.SettingOptions);
            _history.Push(previous);
            _current = new ScreenEntry(screen, focusKey: null, settingTitle, settingOptions);
        }

        internal bool Pop()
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
