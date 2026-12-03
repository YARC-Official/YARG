using System;
using System.Collections.Generic;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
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
        private LayoutElement _joinSlot;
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

        private void Awake() => EnsureInitialized();
        private void OnEnable() => Subscribe();

        private void OnDisable()
        {
            ClearSongStart();
            Unsubscribe();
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
            _startSong = startSong;
            _exitMenu = exitMenu;

            ShowStrip(ringTemplate);
            ShowFooter();
            _session.OpenForSong(songs, currentSong, isCareer);

            _scheme = CreateBandScheme();
            _ = Navigator.Instance.PushScheme(_scheme);
            Subscribe();
        }

        public void OpenEverywhere(Func<bool> canEngage)
        {
            ShowStrip(ringTemplate: null);
            HideFooter();
            _session.OpenEverywhere(canEngage);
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

        private void EnsureInitialized()
        {
            if (_strip != null)
            {
                return;
            }

            _joinSlot.gameObject.SetActive(false);
            _joinSlot.transform.SetParent(transform, false);
            _strip = new OvershellStrip(_session, _overshellStrip, _columnPrefab, _joinSlot, _joinCard);
            _session.SeatingChanged += OnSeatingChanged;
        }

        private void ShowStrip(DifficultyRing ringTemplate)
        {
            EnsureInitialized();
            _joinSlot.gameObject.SetActive(false);
            _strip.Show(ringTemplate);
        }

        private void ShowFooter()
        {
            _footer.gameObject.SetActive(true);
            if (_footerBackground == null)
            {
                return;
            }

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
            if (_footerBackground != null)
            {
                _footerBackground.gameObject.SetActive(false);
            }
        }

        private void Subscribe()
        {
            if (!_session.IsOpen)
            {
                return;
            }

            InputManager.AddUnclaimedDeviceHandler(OnUnclaimedDevicePressed);
            PlayerContainer.PlayerAdded -= OnPlayerAdded;
            PlayerContainer.PlayerAdded += OnPlayerAdded;
            PlayerContainer.PlayerRemoved -= OnPlayerRemoved;
            PlayerContainer.PlayerRemoved += OnPlayerRemoved;

            var navigator = Navigator.Instance;
            if (navigator == null)
            {
                return;
            }

            if (_session.IsEverywhere)
            {
                navigator.AddInputInterceptor(InterceptEverywhereInput);
            }
            else
            {
                navigator.NavigationEvent -= OnNavigationEvent;
                navigator.NavigationEvent += OnNavigationEvent;
            }
        }

        private void Unsubscribe()
        {
            InputManager.RemoveUnclaimedDeviceHandler(OnUnclaimedDevicePressed);
            PlayerContainer.PlayerAdded -= OnPlayerAdded;
            PlayerContainer.PlayerRemoved -= OnPlayerRemoved;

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
                new NavigationScheme.Entry(MenuAction.Up, "Menu.Common.Up", OnSchemeAction),
                new NavigationScheme.Entry(MenuAction.Down, "Menu.Common.Down", OnSchemeAction),
                new NavigationScheme.Entry(MenuAction.Green, "Menu.Common.Confirm", OnSchemeAction),
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", OnSchemeAction),
            }, allowsMusicPlayer: false)
            {
                AllowsRestrictedPlayers = true,
            };
        }

        private void OnSchemeAction(NavigationContext context)
        {
            if (context.Action is MenuAction.Green or MenuAction.Red && _session.IsStartingSong)
            {
                return;
            }

            var card = _strip.CardOf(_session.CardFor(context.Player));
            if (context.Action == MenuAction.Green)
            {
                if (card != null && !card.Expand())
                {
                    card.Confirm();
                }

                return;
            }

            if (context.Action == MenuAction.Red)
            {
                if (card != null && !card.Model.IsAtTopLevel)
                {
                    card.Back();
                    return;
                }

                if (context.Player == null || context.Player.Profile.CanControlMenus)
                {
                    _exitMenu?.Invoke();
                }

                return;
            }

            if (card != null)
            {
                DispatchCardAction(card, context);
            }
        }

        private void OnNavigationEvent(NavigationContext context)
        {
            int direction = context.Action switch
            {
                MenuAction.Left  => -1,
                MenuAction.Right => 1,
                _                => 0,
            };

            if (direction == 0)
            {
                return;
            }

            if (!_session.IsStartingSong)
            {
                var card = _strip.CardOf(_session.CardFor(context.Player));
                if (card != null && card.AdjustSelection(direction))
                {
                    return;
                }
            }

            if (context.Player == null && _strip.HasCards)
            {
                _session.MoveFocus(direction);
            }
        }

        private bool InterceptEverywhereInput(NavigationContext context)
        {
            if (_session.IsHidden || !_session.CanEngage)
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

        private static void DispatchCardAction(CardController card, NavigationContext context)
        {
            switch (context.Action)
            {
                case MenuAction.Up:
                    card.NavigateVertical(-1, context.IsRepeat);
                    break;
                case MenuAction.Down:
                    card.NavigateVertical(1, context.IsRepeat);
                    break;
                case MenuAction.Green:
                    card.Confirm();
                    break;
                case MenuAction.Red:
                    card.Back();
                    break;
                case MenuAction.Left:
                    card.AdjustSelection(-1);
                    break;
                case MenuAction.Right:
                    card.AdjustSelection(1);
                    break;
            }
        }

        private bool OnUnclaimedDevicePressed(InputDevice device)
        {
            _session.QueuePendingJoin(device);
            return false;
        }

        private void OnPlayerAdded(YargPlayer player) => _session.AddExternalPlayer(player);
        private void OnPlayerRemoved(YargPlayer player) => _session.RemoveExternalPlayer(player);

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
