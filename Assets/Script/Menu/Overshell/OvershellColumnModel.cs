using System;
using System.Collections.Generic;
using YARG.Core;
using YARG.Core.Game;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Screen or submenu a player's band column shows.
    /// </summary>
    internal enum ColumnState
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
    /// A selectable choice in a band column's generic setting-options submenu.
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
    /// Input device a column needs before it can ready up.
    /// </summary>
    internal enum MissingDevice
    {
        None,
        Microphone,
        Controller,
    }

    /// <summary>
    /// Whether a column's main screen is open, folded down by the player, or folded because the player is ready.
    /// </summary>
    internal enum ColumnReadiness
    {
        Open,
        Collapsed,
        Ready,
    }

    /// <summary>
    /// One player's column in the overshell: who it belongs to, its ready state, and its screen history. Back
    /// returns to the previous screen and re-selects the row that opened the submenu. A new column shows the
    /// profile picker until the session gives it a first screen. Only <see cref="OvershellSession"/> changes it.
    /// </summary>
    internal sealed class OvershellColumnModel
    {
        private readonly struct ColumnView
        {
            public readonly ColumnState State;
            public readonly string FocusKey;
            public readonly string SettingTitle;
            public readonly List<SettingOption> SettingOptions;

            public ColumnView(ColumnState state, string focusKey, string settingTitle,
                List<SettingOption> settingOptions)
            {
                State = state;
                FocusKey = focusKey;
                SettingTitle = settingTitle;
                SettingOptions = settingOptions;
            }
        }

        private readonly Stack<ColumnView> _history = new();
        private ColumnView _view;

        public YargPlayer Player { get; set; }

        public ColumnReadiness Readiness { get; set; }
        public bool IsLocked { get; set; }
        public MissingDevice MissingDevice { get; set; }

        public List<Modifier> Modifiers { get; } = new();
        public Modifier ExcusableModifiers { get; set; }
        public List<Difficulty> Difficulties { get; } = new();

        public ColumnState State => _view.State;
        public int Depth => _history.Count;
        public string SettingTitle => _view.SettingTitle;
        public List<SettingOption> SettingOptions => _view.SettingOptions;
        public string RestoreFocusKey => _view.FocusKey;

        public bool IsJoining => State == ColumnState.ProfilePicker && Depth == 0;
        public bool IsReady => Readiness == ColumnReadiness.Ready;
        public bool IsCollapsed => State == ColumnState.Main && Readiness != ColumnReadiness.Open;
        public bool IsExpanded => !IsCollapsed;

        public bool IsAtTopLevel => State switch
        {
            ColumnState.Main       => !IsReady,
            ColumnState.SittingOut => true,
            ColumnState.Instrument => Depth == 0,
            _                      => false,
        };

        public bool HasChosenInstrument => State switch
        {
            ColumnState.ProfilePicker => false,
            ColumnState.BotPicker     => false,
            ColumnState.SittingOut    => false,
            ColumnState.Instrument    => Depth > 0 && _history.Peek().State == ColumnState.Main,
            _                         => true,
        };

        public event Action RebuildRequested;

        public void RequestRebuild() => RebuildRequested?.Invoke();

        public void ResetReadiness(ColumnReadiness readiness)
        {
            Readiness = readiness;
            MissingDevice = MissingDevice.None;
            IsLocked = false;
        }

        public void Unready()
        {
            if (IsReady)
            {
                Readiness = ColumnReadiness.Open;
            }
        }

        public bool TryExpand()
        {
            bool canExpand = State == ColumnState.Main && Readiness == ColumnReadiness.Collapsed;
            if (!canExpand)
            {
                return false;
            }

            Readiness = ColumnReadiness.Open;
            return true;
        }

        public bool TryCollapse()
        {
            bool canCollapse = State == ColumnState.Main && Readiness == ColumnReadiness.Open;
            if (!canCollapse)
            {
                return false;
            }

            Readiness = ColumnReadiness.Collapsed;
            return true;
        }

        public void ClearManualCollapse()
        {
            if (Readiness == ColumnReadiness.Collapsed)
            {
                Readiness = ColumnReadiness.Open;
            }
        }

        internal void SetRoot(ColumnState state)
        {
            _history.Clear();
            _view = new ColumnView(state, focusKey: null, settingTitle: null, settingOptions: null);
        }

        internal void Push(ColumnState state, string focusKey, string settingTitle,
            List<SettingOption> settingOptions)
        {
            var previous = new ColumnView(_view.State, focusKey, _view.SettingTitle, _view.SettingOptions);
            _history.Push(previous);
            _view = new ColumnView(state, focusKey: null, settingTitle, settingOptions);
        }

        internal bool Pop()
        {
            if (_history.Count == 0)
            {
                return false;
            }

            _view = _history.Pop();
            return true;
        }
    }
}
