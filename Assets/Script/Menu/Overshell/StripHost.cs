using System;
using DG.Tweening;
using UnityEngine;
using UnityEngine.InputSystem;
using YARG.Core.Input;
using YARG.Helpers;
using YARG.Input;
using YARG.Localization;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Hosts the band strip: manages Unity lifecycle, input routing, footer status, and song-start transition.
    /// Input routing has two modes that share card dispatch: song mode routes through a
    /// <see cref="NavigationScheme"/> (<see cref="RouteBandInput"/>), where Red at a card's top level exits the
    /// menu; everywhere mode intercepts menu input (<see cref="InterceptEverywhereInput"/>), where an expanded
    /// card consumes input and other actions are blocked from exiting while a controller card is open. The two
    /// entry points stay separate because the Navigator contracts differ (void scheme handler vs bool
    /// interceptor); their shared steps are extracted into the helpers below them.
    /// </summary>
    public sealed class StripHost : MonoBehaviour
    {
        internal const float JOIN_STRIP_HEIGHT = 54f;

        [Header("Band Strip")]
        [SerializeField]
        private StripPresenter _strip;

        [Header("Footer")]
        [SerializeField]
        private RectTransform _footerBackground;

        private Canvas _canvas;

        private readonly StripSession _session = new();

        private InputRouter _inputRouter;

        private readonly struct OpenMenu
        {
            public readonly NavigationScheme Scheme;
            public readonly Action StartSong;
            public readonly Action ExitMenu;

            public OpenMenu(NavigationScheme scheme, Action startSong, Action exitMenu)
            {
                Scheme = scheme;
                StartSong = startSong;
                ExitMenu = exitMenu;
            }
        }

        private OpenMenu? _open;
        private SongStart _songStart;

        public bool IsEverywhere => _session.IsEverywhere;

        /// <summary>Whether the strip (and its footer) currently takes space at the bottom of the screen.</summary>
        public bool IsStripVisible => _footerBackground.gameObject.activeSelf;

        /// <summary>Strip height in screen pixels (its canvas may be scaled).</summary>
        public float StripHeightPixels => _footerBackground.rect.height * CanvasScaleFactor(_canvas);

        internal static float CanvasScaleFactor(Canvas canvas) =>
            canvas != null ? canvas.scaleFactor : 1f;

        private void Awake()
        {
            _inputRouter = new InputRouter(_session);
            _footerBackground.sizeDelta = new Vector2(_footerBackground.sizeDelta.x, JOIN_STRIP_HEIGHT);
            _canvas = _footerBackground.GetComponentInParent<Canvas>();
            _strip.Initialize(_session, _inputRouter);
            _session.BandStatusChanged += OnBandStatusChanged;
            _inputRouter.DeviceJoinPressed += _session.EnqueueDeviceJoin;
        }

        private void OnDestroy()
        {
            SetHelpBarOffset(false);
            if (_inputRouter != null)
            {
                _inputRouter.DeviceJoinPressed -= _session.EnqueueDeviceJoin;
            }
            _session.BandStatusChanged -= OnBandStatusChanged;
            ClearSongStart();
            Unsubscribe();
            _session.Close();
        }

        private void Update()
        {
            if (!_session.IsOpen)
            {
                return;
            }

            _session.Tick(Time.unscaledDeltaTime);
            _strip.TickMicrophones();
        }

        public void OpenSong(SongChoice song, DifficultyRing ringTemplate, Action startSong, Action exitMenu)
        {
            Close();
            var scheme = CreateBandScheme();
            _open = new OpenMenu(scheme, startSong, exitMenu);
            _ = Navigator.Instance.PushScheme(scheme);

            _strip.Show(ringTemplate);
            SetHelpBarOffset(true);
            _session.OpenSong(song);
            Subscribe();
        }

        public void OpenMenuStrip()
        {
            Close();
            _strip.Show(ringTemplate: null);
            SetHelpBarOffset(true);
            _session.OpenMenuStrip();
            Subscribe();
        }

        public void Hide()
        {
            if (_session.Hide())
            {
                _strip.SetVisible(false);
                SetHelpBarOffset(stripVisible: false);
            }
        }

        public void Unhide()
        {
            if (_session.Unhide())
            {
                _strip.SetVisible(true);
                SetHelpBarOffset(stripVisible: true);
            }
        }

        public void Close()
        {
            if (!_session.IsOpen)
            {
                return;
            }

            ClearSongStart();
            Unsubscribe();

            _session.Close();
            _strip.Clear();
            SetHelpBarOffset(false);

            if (_open != null)
            {
                Navigator.Instance.PopScheme();
                _open = null;
            }
        }

        private void SetHelpBarOffset(bool stripVisible)
        {
            bool visibilityChanged = stripVisible != IsStripVisible;
            _footerBackground.gameObject.SetActive(stripVisible);
            if (HelpBar.Instance != null)
            {
                HelpBar.Instance.SetBottomOffsetPixels(stripVisible ? StripHeightPixels : 0f);
            }

            if (visibilityChanged)
            {
                OvershellInset.ApplyAll();
            }
        }

        private void Subscribe()
        {
            InputManager.AddUnclaimedDeviceHandler(_inputRouter.HandleUnclaimedDevice);
            PlayerContainer.PlayerAdded += _session.AddExternalPlayer;
            PlayerContainer.PlayerRemoved += _session.RemoveExternalPlayer;
            MicrophoneWatcher.MicrophonesChanged += _session.OnConnectedMicrophonesChanged;

            if (_session.IsEverywhere)
            {
                Navigator.Instance.AddInputInterceptor(InterceptEverywhereInput);
            }
        }

        private void Unsubscribe()
        {
            InputManager.RemoveUnclaimedDeviceHandler(_inputRouter.HandleUnclaimedDevice);
            PlayerContainer.PlayerAdded -= _session.AddExternalPlayer;
            PlayerContainer.PlayerRemoved -= _session.RemoveExternalPlayer;
            MicrophoneWatcher.MicrophonesChanged -= _session.OnConnectedMicrophonesChanged;

            var navigator = Navigator.Instance;
            if (navigator != null)
            {
                navigator.RemoveInputInterceptor(InterceptEverywhereInput);
            }
        }

        private void OnBandStatusChanged()
        {
            if (_session.IsEverywhere || !_open.HasValue)
            {
                return;
            }

            var ready = _session.ReadyRules;

            var scheme = _open.Value.Scheme;
            bool greenChanged = scheme.SetActionDisabled(MenuAction.Green, !ready.ConfirmEnabled());
            if (greenChanged && HelpBar.Instance != null)
            {
                HelpBar.Instance.RefreshDisabledActions(scheme);
            }

            if (ready.CanStart())
            {
                StartSong();
            }
        }

        private NavigationScheme CreateBandScheme()
        {
            return new NavigationScheme(new()
            {
                new NavigationScheme.Entry(MenuAction.Up, "Menu.Common.Up", RouteBandInput),
                new NavigationScheme.Entry(MenuAction.Down, "Menu.Common.Down", RouteBandInput),
                new NavigationScheme.Entry(MenuAction.Green, "Menu.Common.Confirm", RouteBandInput),
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", RouteBandInput),
                new NavigationScheme.Entry(MenuAction.Left, "Menu.Common.Left", RouteBandInput, hide: true),
                new NavigationScheme.Entry(MenuAction.Right, "Menu.Common.Right", RouteBandInput, hide: true),
            }, allowsMusicPlayer: false)
            {
                AllowsRestrictedPlayers = true,
            };
        }

        private void RouteBandInput(NavigationContext context)
        {
            if (_session.IsStartingSong)
            {
                return;
            }

            var card = ResolveCard(context.Player);
            if (IsMenuExitInput(context: context, card: card))
            {
                ExitMenuIfPlayerAllowed(context);
                return;
            }

            if (card != null && DispatchCardAction(card, context))
            {
                return;
            }

            MoveFocusForMouseInput(context);
        }

        private bool InterceptEverywhereInput(NavigationContext context)
        {
            if (_session.IsHidden || DialogManager.Instance.IsDialogShowing)
            {
                return false;
            }

            var card = ResolveCard(context.Player);
            if (card == null)
            {
                return BlocksMenuExit(context.Action);
            }

            if (context.Action == MenuAction.Start)
            {
                card.ToggleExpanded();
                return true;
            }

            if (card.Model.IsExpanded)
            {
                DispatchCardAction(card, context);
                return true;
            }

            if (ShouldExpandForRestrictedPlayer(context))
            {
                card.Expand();
                return true;
            }

            return BlocksMenuExit(context.Action);
        }

        private bool IsMenuExitInput(NavigationContext context, CardHandler card)
        {
            return context.Action == MenuAction.Red && (card == null || card.Model.IsAtTopLevel);
        }

        private void ExitMenuIfPlayerAllowed(NavigationContext context)
        {
            bool playerCanControlMenus = context.Player == null || context.Player.Profile.CanControlMenus;
            if (playerCanControlMenus)
            {
                _open?.ExitMenu?.Invoke();
            }
        }

        private void MoveFocusForMouseInput(NavigationContext context)
        {
            bool mouseMovedFocus = context.Action is MenuAction.Left or MenuAction.Right &&
                context.Player == null && _strip.HasCards;
            if (mouseMovedFocus)
            {
                _session.MoveFocus(context.Action == MenuAction.Left ? -1 : 1);
            }
        }

        private bool ShouldExpandForRestrictedPlayer(NavigationContext context)
        {
            bool playerCannotControlMenus = !context.Player.Profile.CanControlMenus;
            return playerCannotControlMenus && context.Action == MenuAction.Green;
        }

        private CardHandler ResolveCard(YargPlayer player)
        {
            bool canControl = player == null || player.Profile.CanControlOvershell;
            return canControl ? _strip.CardOf(_session.CardFor(player)) : null;
        }

        private bool BlocksMenuExit(MenuAction action)
        {
            bool actionCanExitMenu = action is MenuAction.Green or MenuAction.Red;
            return actionCanExitMenu && _session.InstrumentRules.AnyControllerCardOpen();
        }

        private static bool DispatchCardAction(CardHandler card, NavigationContext context)
        {
            switch (context.Action)
            {
                case MenuAction.Up:
                    card.NavigateVertical(-1, context.IsRepeat);
                    return true;
                case MenuAction.Down:
                    card.NavigateVertical(1, context.IsRepeat);
                    return true;
                case MenuAction.Green:
                    card.Confirm();
                    return true;
                case MenuAction.Red:
                    card.Back();
                    return true;
                case MenuAction.Left:
                    return card.AdjustSelection(-1);
                case MenuAction.Right:
                    return card.AdjustSelection(1);
                default:
                    return false;
            }
        }

        private void StartSong()
        {
            if (_session.IsStartingSong)
            {
                return;
            }

            _session.BeginSongStart();
            var inputBlocker = Navigator.Instance.PushInputBlocker();
            var slide = _strip.SlideOut().OnComplete(OnStripSlidOut);
            _songStart = new SongStart(inputBlocker, slide);
        }

        private void OnStripSlidOut()
        {
            _songStart.InputBlocker.Dispose();
            _songStart = null;
            _session.CompleteSongStart();
            _open?.StartSong();
        }

        private void ClearSongStart()
        {
            if (_songStart == null)
            {
                return;
            }

            _session.CancelSongStart();
            _songStart.Slide.Kill();
            _songStart.InputBlocker.Dispose();
            _songStart = null;
        }

        /// <summary>A song start in flight: menu input stays blocked while the strip slides out.</summary>
        private sealed class SongStart
        {
            public readonly IDisposable InputBlocker;
            public readonly Tween Slide;

            public SongStart(IDisposable inputBlocker, Tween slide)
            {
                InputBlocker = inputBlocker;
                Slide = slide;
            }
        }
    }
}
