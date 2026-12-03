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
    /// Hosts the band strip: opens and closes it, routes controller input to each card, and starts the song once
    /// everyone is ready. Who is in the band lives in <see cref="OvershellSession"/>, the card and join slot
    /// views in <see cref="OvershellStrip"/>, and what each card shows in its <see cref="CardController"/>.
    /// The strip is set up on Awake or on the first Open, whichever comes first, because a host on the same
    /// GameObject can open the overshell from its own OnEnable before this component's Awake runs.
    /// On difficulty select the strip listens to its own pushed navigation scheme; everywhere else it intercepts
    /// menu input so players can work their cards without the menu behind reacting.
    /// </summary>
    public sealed class OvershellMenu : MonoBehaviour
    {
        internal const float JOIN_STRIP_HEIGHT = 72f;

        [Header("Band Strip")]
        [SerializeField]
        private RectTransform _overshellStrip;
        [SerializeField]
        private OvershellColumn _columnPrefab;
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

        private void Awake()
        {
            EnsureInitialized();
        }

        private void OnEnable()
        {
            Subscribe();
        }

        private void OnDisable()
        {
            CancelSongStart();
            Unsubscribe();
        }

        private void OnDestroy()
        {
            _session.ColumnsChanged -= OnSessionColumnsChanged;
            CancelSongStart();
            Unsubscribe();
        }

        private void Update()
        {
            if (!_session.IsOpen)
            {
                return;
            }

            _session.StartPendingJoins();
            _strip.Refit();
        }

        public void Open(List<SongEntry> songs, SongEntry currentSong, bool isCareer, DifficultyRing ringTemplate,
            Action startSong, Action exitMenu)
        {
            _startSong = startSong;
            _exitMenu = exitMenu;

            ShowStrip(ringTemplate);
            ShowFooter();
            _session.Open(songs, currentSong, isCareer, isEverywhere: false, canEngage: null);

            _scheme = CreateBandScheme();
            _ = Navigator.Instance.PushScheme(_scheme);

            Subscribe();
        }

        public void OpenEverywhere(Func<bool> canEngage)
        {
            ShowStrip(ringTemplate: null);
            HideFooter();
            _session.Open(songs: null, currentSong: null, isCareer: false, isEverywhere: true,
                canEngage: canEngage);

            Subscribe();
        }

        public void SetHidden(bool hidden)
        {
            if (!_session.SetHidden(hidden))
            {
                return;
            }

            bool visible = !hidden;
            _strip.SetVisible(visible);
        }

        public void Close()
        {
            if (!_session.IsOpen)
            {
                return;
            }

            bool wasEverywhere = _session.IsEverywhere;
            CancelSongStart();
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
            _session.ColumnsChanged += OnSessionColumnsChanged;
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

            if (HelpBar.Instance == null)
            {
                return;
            }

            var helpBar = (RectTransform) HelpBar.Instance.transform;
            _footerBackground.sizeDelta = new Vector2(_footerBackground.sizeDelta.x, helpBar.rect.height);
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

        private void OnSessionColumnsChanged(ColumnsChange change)
        {
            _strip.Sync(change);

            var status = _session.GetStatus();
            UpdateStatus(status);
            if (status.IsEveryoneReady)
            {
                StartSong();
            }
        }

        private void UpdateStatus(BandStatus status)
        {
            _footer.text = status.IsNobodyPlaying
                ? Localize.Key("Menu.DifficultySelect.Band.NobodyPlaying")
                : string.Empty;

            if (_scheme == null)
            {
                return;
            }

            bool greenStateChanged = _scheme.SetActionDisabled(MenuAction.Green, status.IsGreenDisabled);
            if (!greenStateChanged)
            {
                return;
            }

            if (HelpBar.Instance != null)
            {
                HelpBar.Instance.RefreshDisabledActions(_scheme);
            }
        }

        private NavigationScheme CreateBandScheme()
        {
            return new NavigationScheme(new()
            {
                new NavigationScheme.Entry(MenuAction.Up, "Menu.Common.Up", OnUp),
                new NavigationScheme.Entry(MenuAction.Down, "Menu.Common.Down", OnDown),
                new NavigationScheme.Entry(MenuAction.Green, "Menu.Common.Confirm", OnConfirm),
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", OnBack),
            }, allowsMusicPlayer: false)
            {
                AllowsRestrictedPlayers = true,
            };
        }

        private void OnUp(NavigationContext context)
        {
            CardForPlayerOrFocus(context.Player)?.NavigateVertical(-1, context.IsRepeat);
        }

        private void OnDown(NavigationContext context)
        {
            CardForPlayerOrFocus(context.Player)?.NavigateVertical(1, context.IsRepeat);
        }

        private void OnConfirm(NavigationContext context)
        {
            if (_session.IsStartingSong)
            {
                return;
            }

            var card = CardForPlayerOrFocus(context.Player);
            if (card == null)
            {
                return;
            }

            if (!card.Expand())
            {
                card.Confirm();
            }
        }

        private void OnBack(NavigationContext context)
        {
            if (_session.IsStartingSong)
            {
                return;
            }

            var card = CardForPlayerOrFocus(context.Player);
            bool isInsideCard = card != null && !card.Model.IsAtTopLevel;
            if (isInsideCard)
            {
                card.Back();
                return;
            }

            if (CanControlMenus(context.Player))
            {
                _exitMenu?.Invoke();
            }
        }

        private static bool CanControlMenus(YargPlayer player)
        {
            return player == null || player.Profile.CanControlMenus;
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
                var card = CardForPlayerOrFocus(context.Player);
                if (card != null && card.AdjustSelection(direction))
                {
                    return;
                }
            }

            bool isSharedInput = context.Player == null;
            if (isSharedInput && _strip.HasCards)
            {
                _session.MoveFocus(direction);
            }
        }

        private bool InterceptEverywhereInput(NavigationContext context)
        {
            bool canUseStrip = !_session.IsHidden && _session.CanEngage;
            if (!canUseStrip)
            {
                return false;
            }

            var column = _session.FindColumn(context.Player);
            var card = _strip.CardOf(column);
            if (card == null)
            {
                return BlocksMenuExit(context.Action);
            }

            if (context.Action == MenuAction.Start)
            {
                ToggleEverywhereCard(card);
                return true;
            }

            if (card.Model.IsExpanded)
            {
                DispatchExpandedCardAction(card, context);
                return true;
            }

            bool opensWithGreen = !context.Player.Profile.CanControlMenus && context.Action == MenuAction.Green;
            if (opensWithGreen)
            {
                card.Expand();
                return true;
            }

            return BlocksMenuExit(context.Action);
        }

        private bool BlocksMenuExit(MenuAction action)
        {
            bool isMenuExit = action is MenuAction.Green or MenuAction.Red;
            return isMenuExit && _session.AnyEverywhereColumnOpen();
        }

        private static void ToggleEverywhereCard(CardController card)
        {
            if (card.Model.IsJoining)
            {
                return;
            }

            if (card.Model.IsExpanded)
            {
                card.Back();
            }
            else
            {
                card.Expand();
            }
        }

        private static void DispatchExpandedCardAction(CardController card, NavigationContext context)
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

        private CardController CardForPlayerOrFocus(YargPlayer player)
        {
            var column = _session.ColumnFor(player);
            return _strip.CardOf(column);
        }

        private bool OnUnclaimedDevicePressed(InputDevice device)
        {
            _session.QueuePendingJoin(device);
            return false;
        }

        private void OnPlayerAdded(YargPlayer player)
        {
            _session.AddExternalPlayer(player);
        }

        private void OnPlayerRemoved(YargPlayer player)
        {
            _session.RemoveExternalPlayer(player);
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

            _startDelay = DOVirtual.DelayedCall(StripAnimator.SLIDE_SECONDS, OnStartDelayElapsed)
                .SetUpdate(true)
                .SetLink(gameObject);
        }

        private void OnStartDelayElapsed()
        {
            _startDelay = null;
            CancelSongStart();
            _startSong();
        }

        private void CancelSongStart()
        {
            _startDelay?.Kill();
            _startDelay = null;

            _startInputBlocker?.Dispose();
            _startInputBlocker = null;
        }
    }
}
