using System;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using YARG.Core.Input;
using YARG.Core.Song;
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
    /// </summary>
    public sealed class OvershellMenu : MonoBehaviour
    {
        internal const float JOIN_STRIP_HEIGHT = 54f;

        [Header("Band Strip")]
        [SerializeField]
        private OvershellStrip _strip;

        [Header("Footer")]
        [SerializeField]
        private RectTransform _footerBackground;

        private Canvas _canvas;

        private readonly OvershellSession _session = new();

        private Action _startSong;
        private Action _exitMenu;
        private IDisposable _startInputBlocker;
        private Tween _startDelay;
        private NavigationScheme _scheme;

        public bool IsOpen => _session.IsOpen;
        public bool IsEverywhere => _session.IsEverywhere;

        /// <summary>Strip height in screen pixels (its canvas may be scaled).</summary>
        public float StripHeightPixels => _footerBackground.rect.height * (_canvas != null ? _canvas.scaleFactor : 1f);

        private void Awake()
        {
            _footerBackground.sizeDelta = new Vector2(_footerBackground.sizeDelta.x, JOIN_STRIP_HEIGHT);
            _canvas = _footerBackground.GetComponentInParent<Canvas>();
            _strip.Initialize(_session);
            _session.BandStatusChanged += OnBandStatusChanged;
        }

        private void OnEnable()
        {
            InputSystem.onEvent += OnInputEvent;
        }

        private void OnDisable()
        {
            InputSystem.onEvent -= OnInputEvent;
        }

        private void OnDestroy()
        {
            SetHelpBarOffset(false);
            _session.BandStatusChanged -= OnBandStatusChanged;
            ClearSongStart();
            Unsubscribe();
        }

        private void Update()
        {
            if (!_session.IsOpen)
            {
                return;
            }

            _session.StartPendingJoins();
            _session.ResolveDetectingCards();
            _session.TickMicrophones();
            _strip.TickMicrophones();
        }

        public void Open(List<SongEntry> songs, SongEntry currentSong, bool isCareer, DifficultyRing ringTemplate,
            Action startSong, Action exitMenu)
        {
            Close();
            _startSong = startSong;
            _exitMenu = exitMenu;

            _scheme = CreateBandScheme();
            _ = Navigator.Instance.PushScheme(_scheme);

            _strip.Show(ringTemplate);
            SetHelpBarOffset(true);
            _session.OpenForSong(songs, currentSong, isCareer);
            Subscribe();
        }

        public void OpenEverywhere()
        {
            _strip.Show(ringTemplate: null);
            SetHelpBarOffset(true);
            _session.OpenEverywhere();
            Subscribe();
        }

        public void SetHidden(bool hidden)
        {
            if (_session.SetHidden(hidden))
            {
                _strip.SetVisible(!hidden);
                SetHelpBarOffset(!hidden);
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

            if (_scheme != null)
            {
                Navigator.Instance.PopScheme();
                _scheme = null;
            }
        }

        private void SetHelpBarOffset(bool stripVisible)
        {
            _footerBackground.gameObject.SetActive(stripVisible);
            if (HelpBar.Instance != null)
            {
                HelpBar.Instance.SetBottomOffsetPixels(stripVisible ? StripHeightPixels : 0f);
            }

            OvershellInset.SetStripVisible(stripVisible);
        }

        private void Subscribe()
        {
            InputManager.AddUnclaimedDeviceHandler(OnUnclaimedDevicePressed);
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
            InputManager.RemoveUnclaimedDeviceHandler(OnUnclaimedDevicePressed);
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
            if (_session.IsEverywhere)
            {
                return;
            }

            var status = _session.GetStatus();

            bool greenChanged = _scheme.SetActionDisabled(MenuAction.Green, status.IsGreenDisabled);
            if (greenChanged && HelpBar.Instance != null)
            {
                HelpBar.Instance.RefreshDisabledActions(_scheme);
            }

            if (status.IsEveryoneReady)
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

            var card = CanControlOvershell(context.Player) ? _strip.CardOf(_session.CardFor(context.Player)) : null;
            bool exitsMenu = context.Action == MenuAction.Red && (card == null || card.Model.IsAtTopLevel);
            if (exitsMenu)
            {
                if (context.Player == null || context.Player.Profile.CanControlMenus)
                {
                    _exitMenu?.Invoke();
                }

                return;
            }

            if (card != null && DispatchCardAction(card, context))
            {
                return;
            }

            bool movesFocus = context.Action is MenuAction.Left or MenuAction.Right &&
                context.Player == null && _strip.HasCards;
            if (movesFocus)
            {
                _session.MoveFocus(context.Action == MenuAction.Left ? -1 : 1);
            }
        }

        private bool InterceptEverywhereInput(NavigationContext context)
        {
            if (_session.IsHidden || DialogManager.Instance.IsDialogShowing)
            {
                return false;
            }

            var card = CanControlOvershell(context.Player) ? _strip.CardOf(_session.FindCard(context.Player)) : null;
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

            if (!context.Player.Profile.CanControlMenus && context.Action == MenuAction.Green)
            {
                card.Expand();
                return true;
            }

            return BlocksMenuExit(context.Action);
        }

        private static bool CanControlOvershell(YargPlayer player) => player == null || player.Profile.CanControlOvershell;

        private bool BlocksMenuExit(MenuAction action)
        {
            return action is MenuAction.Green or MenuAction.Red && _session.AnyEverywhereCardOpen();
        }

        private static bool DispatchCardAction(CardController card, NavigationContext context)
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

        private bool OnUnclaimedDevicePressed(InputDevice device)
        {
            var joinableDevice = MidiPortHelper.GetJoinableDevice(device);
            if (joinableDevice != null)
            {
                _session.QueuePendingJoin(joinableDevice);
            }

            return false;
        }

        private void OnInputEvent(InputEventPtr eventPtr, InputDevice device)
        {
            if (eventPtr.GetFirstButtonPressOrNull() != null)
            {
                _session.RecordPress(device, eventPtr.time);
            }
        }

        private void StartSong()
        {
            if (_session.IsStartingSong)
            {
                return;
            }

            _session.MarkStartingSong();
            _startInputBlocker = Navigator.Instance.PushInputBlocker();
            _strip.SlideOut();

            _startDelay = DOVirtual.DelayedCall(OvershellStrip.SLIDE_SECONDS, OnStartDelayElapsed)
                .SetUpdate(true)
                .SetLink(gameObject);
        }

        private void OnStartDelayElapsed()
        {
            _startDelay = null;
            ClearSongStart();
            _startSong();
        }

        private void ClearSongStart()
        {
            _startDelay?.Kill();
            _startDelay = null;
            _startInputBlocker?.Dispose();
            _startInputBlocker = null;
        }
    }
}
