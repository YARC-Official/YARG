using System;
using System.Collections.Generic;
using System.Linq;
using YARG.Core.Input;
using YARG.Localization;

namespace YARG.Menu.Navigation
{
    public class NavigationScheme
    {
        public readonly struct Entry
        {
            public static readonly Entry NavigateUp = new(MenuAction.Up, "Menu.Common.Up", context =>
            {
                NavigationGroup.CurrentNavigationGroup.SelectPrevious(context.IsRepeat);
            });

            public static readonly Entry NavigateDown = new(MenuAction.Down, "Menu.Common.Down", context =>
            {
                NavigationGroup.CurrentNavigationGroup.SelectNext(context.IsRepeat);
            });

            public static readonly Entry NavigateSelect = new(MenuAction.Green, "Menu.Common.Confirm", () =>
            {
                NavigationGroup.CurrentNavigationGroup.ConfirmSelection();
            });

            public readonly MenuAction Action;
            public readonly string     LocalizationKey;
            public readonly bool       Hide;
            public readonly bool       ShowHeldState;

            private readonly Action<NavigationContext> _handler;
            private readonly Action<NavigationContext> _onHoldHandler;
            private readonly Action<NavigationContext> _onHoldOffHandler;

            public readonly float HoldSeconds;
            public bool HasHoldHandler => _onHoldHandler != null && HoldSeconds > 0f;

            /// <summary>
            /// Optional: the button bar lays the label out at least as wide as this one, so a button whose
            /// label changes (e.g. between two states) keeps its width and the buttons beside it stay put.
            /// </summary>
            public readonly string WidthLocalizationKey;

            public string DisplayName => Localize.Key(LocalizationKey);

            public Entry(MenuAction action,
                string localizationKey,
                Action handler,
                Action onHoldOffHandler = null,
                Action onHoldHandler = null,
                float holdSeconds = 0,
                bool hide = false,
                bool showHeldState = false)
            {
                Action = action;
                LocalizationKey = localizationKey;
                _handler = _ => handler?.Invoke();
                _onHoldOffHandler = _ => onHoldOffHandler?.Invoke();
                _onHoldHandler = _ => onHoldHandler?.Invoke();
                HoldSeconds = holdSeconds;
                Hide = hide;
                ShowHeldState = showHeldState;
                WidthLocalizationKey = null;
            }

            public Entry(MenuAction action,
                string localizationKey,
                Action<NavigationContext> handler,
                Action<NavigationContext> onHoldOffHandler = null,
                Action<NavigationContext> onHoldHandler = null,
                float holdSeconds = 0,
                bool hide = false,
                bool showHeldState = false)
            {
                Action = action;
                LocalizationKey = localizationKey;
                _handler = handler;
                _onHoldOffHandler = onHoldOffHandler;
                _onHoldHandler = onHoldHandler;
                HoldSeconds = holdSeconds;
                Hide = hide;
                ShowHeldState = showHeldState;
                WidthLocalizationKey = null;
            }

            private Entry(Entry other, string widthLocalizationKey)
            {
                Action = other.Action;
                LocalizationKey = other.LocalizationKey;
                _handler = other._handler;
                _onHoldOffHandler = other._onHoldOffHandler;
                _onHoldHandler = other._onHoldHandler;
                HoldSeconds = other.HoldSeconds;
                Hide = other.Hide;
                ShowHeldState = other.ShowHeldState;
                WidthLocalizationKey = widthLocalizationKey;
            }

            /// <summary>This entry, laid out at least as wide as the label of <paramref name="localizationKey"/>.</summary>
            public Entry WithWidthOf(string localizationKey) => new(this, localizationKey);

            public void Invoke() => Invoke(new(Action, null));

            public void Invoke(NavigationContext context)
            {
                _handler?.Invoke(context);
            }

            public void InvokeHoldOffHandler() => InvokeHoldOffHandler(new(Action, null));

            public void InvokeHoldOffHandler(NavigationContext context)
            {
                _onHoldOffHandler?.Invoke(context);
            }

            public void InvokeHoldHandler() => InvokeHoldHandler(new(Action, null));

            public void InvokeHoldHandler(NavigationContext context)
            {
                _onHoldHandler?.Invoke(context);
            }
        }

        public static readonly NavigationScheme Empty = new(new(), null);
        public static readonly NavigationScheme EmptyWithoutMusicPlayer = new(new(), false);
        public static readonly NavigationScheme EmptyWithMusicPlayer = new(new(), true);

        private readonly List<Entry> _entries;
        public IReadOnlyList<Entry> Entries => _entries;

        /// <summary>
        /// Whether or not the music player is allowed.
        /// Null means to preserve the existing state of the music player.
        /// </summary>
        public bool? AllowsMusicPlayer { get; }

        public Action PopCallback;

        public bool SuppressHelpBar;

        /// <summary>
        /// Whether players whose profile can't control menus may still send input to this scheme.
        /// Set this for schemes that route each player's input to their own UI, like the band overshell.
        /// </summary>
        public bool AllowsRestrictedPlayers;

        /// <summary>
        /// When set, the help bar displays its combined directional icon vertically while this
        /// action is held. This is useful for modifier chords that remap up/down navigation.
        /// </summary>
        public MenuAction? VerticalDirectionsModifier;

        private readonly HashSet<MenuAction> _disabledActions = new();

        public bool IsActionDisabled(MenuAction action) => _disabledActions.Contains(action);

        public bool SetActionDisabled(MenuAction action, bool disabled)
        {
            return disabled ? _disabledActions.Add(action) : _disabledActions.Remove(action);
        }

        public NavigationScheme(List<Entry> entries, bool? allowsMusicPlayer, Action popCallback = null)
        {
            _entries = entries;

            AllowsMusicPlayer = allowsMusicPlayer;
            PopCallback = popCallback;
        }

        public NavigationScheme(List<Entry> entries, bool? allowsMusicPlayer, bool suppressHelpBar)
        {
            _entries = entries;

            AllowsMusicPlayer = allowsMusicPlayer;
            PopCallback = null;
            SuppressHelpBar = suppressHelpBar;
        }

        public void InvokeFuncs(NavigationContext context)
        {
            // Index loops, because handlers can call ReplaceEntry, which would invalidate a foreach enumerator.
            for (int i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                if (entry.Action == context.Action)
                {
                    entry.Invoke(context);
                }
            }
        }

        public void InvokeHoldOffFuncs(NavigationContext context)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                if (entry.Action == context.Action)
                {
                    entry.InvokeHoldOffHandler(context);
                }
            }
        }

        public void InvokeHoldFuncs(NavigationContext context)
        {
            for (int i = 0; i < _entries.Count; i++)
            {
                var entry = _entries[i];
                if (entry.Action == context.Action && entry.HasHoldHandler)
                {
                    entry.InvokeHoldHandler(context);
                }
            }
        }

        public void ReplaceEntry(Entry entry)
        {
            int index = _entries.FindIndex(e => e.Action == entry.Action);
            if (index >= 0)
            {
                _entries[index] = entry;
            }
        }

        public bool TryGetHoldSeconds(MenuAction action, out float holdSeconds)
        {
            holdSeconds = float.MaxValue;
            bool found = false;

            foreach (var entry in _entries.Where(i => i.Action == action && i.HasHoldHandler))
            {
                holdSeconds = Math.Min(holdSeconds, entry.HoldSeconds);
                found = true;
            }

            return found;
        }
    }
}
