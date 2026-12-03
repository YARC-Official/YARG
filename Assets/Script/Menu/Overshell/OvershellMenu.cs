using System;
using System.Collections.Generic;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using YARG.Core.Input;
using YARG.Core.Song;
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
        internal const float JOIN_STRIP_HEIGHT = 72f;

        [Header("Band Strip")]
        [SerializeField]
        private RectTransform _overshellStrip;
        [SerializeField]
        private CardView _columnPrefab;
        [SerializeField]
        private RectTransform _joinCard;

        [Header("Footer")]
        [SerializeField]
        private TextMeshProUGUI _footer;
        [SerializeField]
        private RectTransform _footerBackground;

        private readonly OvershellSession _session = new();

        private OvershellStrip _strip;
        private Action _startSong;
        private Action _exitMenu;
        private IDisposable _startInputBlocker;
        private Tween _startDelay;
        private NavigationScheme _scheme;

        public bool IsOpen => _session.IsOpen;
        public bool IsEverywhere => _session.IsEverywhere;

        private void Awake()
        {
            _strip = new OvershellStrip(_session, _overshellStrip, _columnPrefab, _joinCard);
            _session.SeatingChanged += OnSeatingChanged;
        }

        private void OnDestroy()
        {
            _session.SeatingChanged -= OnSeatingChanged;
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
            _strip.Tick();
        }

        public void Open(List<SongEntry> songs, SongEntry currentSong, bool isCareer, DifficultyRing ringTemplate,
            Action startSong, Action exitMenu)
        {
            Close();
            _startSong = startSong;
            _exitMenu = exitMenu;

            _strip.Show(ringTemplate);
            ShowFooter();
            _session.OpenForSong(songs, currentSong, isCareer);

            _scheme = CreateBandScheme();
            _ = Navigator.Instance.PushScheme(_scheme);
            Subscribe();
        }

        public void OpenEverywhere()
        {
            _strip.Show(ringTemplate: null);
            HideFooter();
            _session.OpenEverywhere();
            Subscribe();
        }

        public void SetHidden(bool hidden)
        {
            if (_session.SetHidden(hidden))
            {
                _strip.SetVisible(!hidden);
            }
        }

        public void Close()
        {
            if (!_session.IsOpen)
            {
                return;
            }

            bool wasEverywhere = _session.IsEverywhere;
            ClearSongStart();
            Unsubscribe();

            _session.Close();
            _strip.Clear();
            HideFooter();

            if (!wasEverywhere)
            {
                Navigator.Instance.PopScheme();
            }
        }

        private void ShowFooter()
        {
            _footer.gameObject.SetActive(true);
            _footerBackground.gameObject.SetActive(true);
            if (HelpBar.Instance != null)
            {
                var helpBar = (RectTransform) HelpBar.Instance.transform;
                _footerBackground.sizeDelta = new Vector2(_footerBackground.sizeDelta.x, helpBar.rect.height);
            }
        }

        private void HideFooter()
        {
            _footer.gameObject.SetActive(false);
            _footerBackground.gameObject.SetActive(false);
        }

        private void Subscribe()
        {
            InputManager.AddUnclaimedDeviceHandler(OnUnclaimedDevicePressed);
            PlayerContainer.PlayerAdded += _session.AddExternalPlayer;
            PlayerContainer.PlayerRemoved += _session.RemoveExternalPlayer;

            if (_session.IsEverywhere)
            {
                Navigator.Instance.AddInputInterceptor(InterceptEverywhereInput);
            }
            else
            {
                Navigator.Instance.NavigationEvent += OnNavigationEvent;
            }
        }

        private void Unsubscribe()
        {
            InputManager.RemoveUnclaimedDeviceHandler(OnUnclaimedDevicePressed);
            PlayerContainer.PlayerAdded -= _session.AddExternalPlayer;
            PlayerContainer.PlayerRemoved -= _session.RemoveExternalPlayer;

            var navigator = Navigator.Instance;
            if (navigator == null)
            {
                return;
            }

            navigator.NavigationEvent -= OnNavigationEvent;
            navigator.RemoveInputInterceptor(InterceptEverywhereInput);
        }

        private void OnSeatingChanged(SeatingChange change)
        {
            _strip.Sync(change);

            var status = _session.GetStatus();
            _footer.text = status.IsNobodyPlaying
                ? Localize.Key("Menu.DifficultySelect.Band.NobodyPlaying")
                : string.Empty;

            if (_scheme != null && _scheme.SetActionDisabled(MenuAction.Green, status.IsGreenDisabled) &&
                HelpBar.Instance != null)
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
            }, allowsMusicPlayer: false)
            {
                AllowsRestrictedPlayers = true,
            };
        }

        private void OnNavigationEvent(NavigationContext context)
        {
            if (context.Action is MenuAction.Left or MenuAction.Right)
            {
                RouteBandInput(context);
            }
        }

        private void RouteBandInput(NavigationContext context)
        {
            if (_session.IsStartingSong)
            {
                return;
            }

            var card = _strip.CardOf(_session.CardFor(context.Player));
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

            var card = _strip.CardOf(_session.FindCard(context.Player));
            if (card == null)
            {
                return BlocksMenuExit(context.Action);
            }

            if (context.Action == MenuAction.Start)
            {
                if (!card.Model.IsJoining)
                {
                    if (card.Model.IsExpanded)
                    {
                        card.Back();
                    }
                    else
                    {
                        card.Expand();
                    }
                }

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
            _session.QueuePendingJoin(device);
            return false;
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
