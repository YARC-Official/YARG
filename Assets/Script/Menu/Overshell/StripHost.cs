using System;
using System.Collections.Generic;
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

        private readonly List<RawButtonEvent> _pendingFrameButtons = new();

        internal StripSession Session => _session;

        internal StripPresenter Presenter => _strip;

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
            _strip.Bind(_session, _inputRouter, _footerBackground);
            _strip.JoinSlotClicked += _session.ClickSeatJoin;
            _session.BandStatusChanged += OnBandStatusChanged;
            _session.SeatingChanged += _strip.ShowSeats;
            _session.CardContentChanged += _strip.RebuildCard;
            _session.CardReset += _strip.ResetCard;
            _session.FocusChanged += _strip.SetFocus;
            _session.Microphones.LevelsChanged += _strip.SetMeterLevels;
            _session.RegisterHandlerLookup(_strip.CardOf);
            _strip.SlideOutFinished += OnStripSlidOut;
            _inputRouter.DeviceJoinPressed += _session.EnqueueDeviceJoin;
            _inputRouter.CardKeyRequested += OnCardKeyRequested;
            _inputRouter.MenuKeyRequested += OnMenuKeyRequested;
        }

        private void OnDestroy()
        {
            SetHelpBarOffset(false);
            if (_inputRouter != null)
            {
                _inputRouter.DeviceJoinPressed -= _session.EnqueueDeviceJoin;
            }
            _session.BandStatusChanged -= OnBandStatusChanged;
            _session.SeatingChanged -= _strip.ShowSeats;
            _session.CardContentChanged -= _strip.RebuildCard;
            _session.CardReset -= _strip.ResetCard;
            _session.FocusChanged -= _strip.SetFocus;
            _session.Microphones.LevelsChanged -= _strip.SetMeterLevels;
            _strip.SlideOutFinished -= OnStripSlidOut;
            _strip.JoinSlotClicked -= _session.ClickSeatJoin;
            _inputRouter.CardKeyRequested -= OnCardKeyRequested;
            _inputRouter.MenuKeyRequested -= OnMenuKeyRequested;
            ClearSongStart();
            Unsubscribe();
            _session.Dispose();
        }

        private void Update()
        {
            var frame = new RawInputFrame(
                deltaSeconds: Time.unscaledDeltaTime,
                buttonEvents: _pendingFrameButtons.ToArray());
            _pendingFrameButtons.Clear();
            _inputRouter.Tick(frame, _session.GetInputInfo());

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
            _strip.ShutdownViews();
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
            _strip.SetFooterVisible(stripVisible);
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
            MicrophoneWatcher.MicrophonesChanged += _session.HandleMicDevicesChanged;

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
            MicrophoneWatcher.MicrophonesChanged -= _session.HandleMicDevicesChanged;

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
            if (_session.IsSongStarting)
            {
                return;
            }

            var key = MapKey(context.Action);
            if (key.HasValue)
            {
                _pendingFrameButtons.Add(new RawButtonEvent(
                    player: context.Player,
                    action: key.Value,
                    isPressed: true,
                    isRepeat: context.IsRepeat));
            }
        }

        private void OnCardKeyRequested(CardState card, KeyAction key, bool isRepeat) =>
            _session.DispatchKey(card, key, isRepeat);

        private void OnMenuKeyRequested(RawButtonEvent buttonEvent)
        {
            if (buttonEvent.Action == KeyAction.Back)
            {
                ExitMenuIfPlayerAllowed(buttonEvent.Player);
            }

            MoveFocusForMouseInput(buttonEvent);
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
                card.HandleKey(KeyAction.Start);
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

        private void ExitMenuIfPlayerAllowed(YargPlayer player)
        {
            bool playerCanControlMenus = player == null || player.Profile.CanControlMenus;
            if (playerCanControlMenus)
            {
                _open?.ExitMenu?.Invoke();
            }
        }

        private void MoveFocusForMouseInput(RawButtonEvent buttonEvent)
        {
            bool mouseMovedFocus = buttonEvent.Action is KeyAction.Left or KeyAction.Right &&
                buttonEvent.Player == null && _strip.HasCards;
            if (mouseMovedFocus)
            {
                _session.MoveFocus(buttonEvent.Action == KeyAction.Left ? -1 : 1);
            }
        }

        private static KeyAction? MapKey(MenuAction action) => action switch
        {
            MenuAction.Up    => (KeyAction?) KeyAction.Up,
            MenuAction.Down  => (KeyAction?) KeyAction.Down,
            MenuAction.Left  => (KeyAction?) KeyAction.Left,
            MenuAction.Right => (KeyAction?) KeyAction.Right,
            MenuAction.Green => (KeyAction?) KeyAction.Confirm,
            MenuAction.Red   => (KeyAction?) KeyAction.Back,
            _                => null,
        };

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
            var key = MapKey(context.Action);
            return key.HasValue && card.HandleKey(key.Value, context.IsRepeat);
        }

        private void StartSong()
        {
            if (_session.IsSongStarting)
            {
                return;
            }

            _session.BeginSongStart();
            var inputBlocker = Navigator.Instance.PushInputBlocker();
            _songStart = new SongStart(inputBlocker);
            _strip.BeginSongSlideOut();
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
            _strip.CancelSongSlideOut();
            _songStart.InputBlocker.Dispose();
            _songStart = null;
        }

        /// <summary>A song start in flight: menu input stays blocked while the strip slides out.</summary>
        private sealed class SongStart
        {
            public readonly IDisposable InputBlocker;

            public SongStart(IDisposable inputBlocker)
            {
                InputBlocker = inputBlocker;
            }
        }
    }
}
