using System;
using Cysharp.Threading.Tasks;
using YARG.Core.Input;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// How menu input reaches the strip. Song mode installs its own navigation scheme (pushed once
    /// no dialog is open) whose actions arrive as strip keys; menu-strip mode installs an
    /// interceptor that sees every menu action first and may consume it. Also toggles the song
    /// scheme's Confirm action and blocks all input while the song starts.
    /// </summary>
    internal sealed class StripInput
    {
        internal const float GREEN_HOLD_SECONDS = 1f;

        private NavigationScheme _songScheme;
        private Func<NavigationContext, bool> _menuInterceptor;

        public void InstallSongNavigation(Action<StripKey> onKey, Action<YargPlayer> onHoldStart)
        {
            Remove();
            var greenHoldEntry = new NavigationScheme.Entry(
                action: MenuAction.Green,
                localizationKey: "Menu.Common.Confirm",
                handler: null,
                onHoldHandler: context => onHoldStart(context.Player),
                holdSeconds: GREEN_HOLD_SECONDS,
                hide: true);
            _songScheme = new NavigationScheme(new()
            {
                SongEntry(MenuAction.Up, "Menu.Common.Up", onKey),
                SongEntry(MenuAction.Down, "Menu.Common.Down", onKey),
                SongEntry(MenuAction.Green, "Menu.Common.Confirm", onKey),
                greenHoldEntry,
                SongEntry(MenuAction.Red, "Menu.Common.Back", onKey),
                SongEntry(MenuAction.Left, "Menu.Common.Left", onKey, hide: true),
                SongEntry(MenuAction.Right, "Menu.Common.Right", onKey, hide: true),
            }, allowsMusicPlayer: false)
            {
                AllowsRestrictedPlayers = true,
            };
            PushWhenNoDialog(_songScheme).Forget();
        }

        public void InstallMenuInterceptor(Func<StripKey, bool> onKey)
        {
            Remove();
            _menuInterceptor = context =>
            {
                var key = KeyFor(context);
                return key.HasValue && onKey(key.Value);
            };
            Navigator.Instance.AddInputInterceptor(_menuInterceptor);
        }

        public void SetConfirmEnabled(bool enabled)
        {
            if (_songScheme == null)
            {
                return;
            }

            bool confirmChanged = _songScheme.SetActionDisabled(action: MenuAction.Green, disabled: !enabled);
            if (confirmChanged && HelpBar.Instance != null)
            {
                HelpBar.Instance.RefreshDisabledActions(_songScheme);
            }
        }

        public IDisposable BlockInput() => Navigator.Instance.PushInputBlocker();

        public void Remove()
        {
            var navigator = Navigator.Instance;
            if (navigator != null && _menuInterceptor != null)
            {
                navigator.RemoveInputInterceptor(_menuInterceptor);
            }

            if (navigator != null && _songScheme != null)
            {
                navigator.RemoveScheme(_songScheme);
            }

            _menuInterceptor = null;
            _songScheme = null;
        }

        private static NavigationScheme.Entry SongEntry(MenuAction action, string localizationKey,
            Action<StripKey> onKey, bool hide = false) =>
            new(
                action: action,
                localizationKey: localizationKey,
                handler: context => InvokeKey(context, onKey),
                hide: hide);

        private static void InvokeKey(NavigationContext context, Action<StripKey> onKey)
        {
            var key = KeyFor(context);
            if (key.HasValue)
            {
                onKey(key.Value);
            }
        }

        private async UniTaskVoid PushWhenNoDialog(NavigationScheme scheme)
        {
            while (ReferenceEquals(_songScheme, scheme) && IsDialogShowing())
            {
                await UniTask.Yield();
            }

            if (ReferenceEquals(_songScheme, scheme))
            {
                Navigator.Instance.PushSchemeImmediate(scheme);
            }
        }

        private static bool IsDialogShowing() =>
            DialogManager.Instance != null && DialogManager.Instance.IsDialogShowing;

        private static StripKey? KeyFor(NavigationContext context)
        {
            KeyAction? action = context.Action switch
            {
                MenuAction.Up => KeyAction.Up,
                MenuAction.Down => KeyAction.Down,
                MenuAction.Left => KeyAction.Left,
                MenuAction.Right => KeyAction.Right,
                MenuAction.Green => KeyAction.Confirm,
                MenuAction.Red => KeyAction.Back,
                MenuAction.Start => KeyAction.Start,
                _ => null,
            };
            if (!action.HasValue)
            {
                return null;
            }

            return new StripKey(kind: action.Value, context.Player, isHeldRepeat: context.IsRepeat);
        }
    }
}
