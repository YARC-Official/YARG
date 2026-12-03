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

        /// <summary>
        /// True while the band strip is showing, on the difficulty select menu or everywhere.
        /// </summary>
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
            CancelStartDelay();
            Unsubscribe();
        }

        private void OnDestroy()
        {
            _session.ColumnsChanged -= OnSessionColumnsChanged;
            CancelStartDelay();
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

        /// <summary>
        /// Sets up the strip once. A host on the same GameObject can open the overshell from its own OnEnable,
        /// which may run before this component's Awake.
        /// </summary>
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

        /// <summary>
        /// Opens the band strip on the difficulty select menu. <paramref name="startSong"/> runs once every player
        /// is ready and the cards have slid away, and <paramref name="exitMenu"/> runs when a player backs out of
        /// the menu.
        /// </summary>
        public void Open(List<SongEntry> songs, SongEntry currentSong, bool isCareer, DifficultyRing ringTemplate,
            Action startSong, Action exitMenu)
        {
            _startSong = startSong;
            _exitMenu = exitMenu;

            OpenSession(songs, currentSong, isCareer, ringTemplate, isEverywhere: false, canEngage: null);

            _scheme = CreateBandScheme();
            _ = Navigator.Instance.PushScheme(_scheme);

            Subscribe();
        }

        /// <summary>
        /// Opens the collapsed band strip on a regular menu. <paramref name="canEngage"/> says whether players can
        /// open their cards right now.
        /// </summary>
        public void OpenEverywhere(Func<bool> canEngage)
        {
            OpenSession(songs: null, currentSong: null, isCareer: false, ringTemplate: null, isEverywhere: true,
                canEngage: canEngage);
            Subscribe();
        }

        /// <summary>
        /// Hides or shows the everywhere strip, cancelling joins and closing the profile picker when hidden.
        /// </summary>
        public void SetHidden(bool hidden)
        {
            if (!_session.SetHidden(hidden))
            {
                return;
            }

            _strip.SetVisible(!hidden);
        }

        /// <summary>
        /// Closes the strip, destroys every card, and stops listening for players.
        /// </summary>
        public void Close()
        {
            if (!_session.IsOpen)
            {
                return;
            }

            bool wasEverywhere = _session.IsEverywhere;
            CancelStartDelay();
            Unsubscribe();

            _session.Close();
            _strip.Clear();
            _footer.gameObject.SetActive(false);
            ShowFooterBackground(false);

            if (!wasEverywhere)
            {
                Navigator.Instance.PopScheme();
            }
        }

        private void OpenSession(List<SongEntry> songs, SongEntry currentSong, bool isCareer,
            DifficultyRing ringTemplate, bool isEverywhere, Func<bool> canEngage)
        {
            EnsureInitialized();

            _joinSlot.gameObject.SetActive(false);
            _strip.Show(ringTemplate);
            _footer.gameObject.SetActive(!isEverywhere);
            ShowFooterBackground(!isEverywhere);

            _session.Open(songs, currentSong, isCareer, isEverywhere, canEngage);
        }

        /// <summary>
        /// Attaches the player listeners and the input route for the open mode: the everywhere strip intercepts
        /// menu input, while difficulty select listens to its own pushed scheme. Safe to call more than once.
        /// </summary>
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

        /// <summary>
        /// The one place the menu follows the session: syncs the strip, updates the footer and Confirm prompt, and
        /// starts the song once everyone is ready.
        /// </summary>
        private void OnSessionColumnsChanged(ColumnsChange change)
        {
            _strip.Sync(change);
            UpdateStatus();
            if (_session.IsEveryoneReady)
            {
                StartSong();
            }
        }

        private void UpdateStatus()
        {
            _footer.text = _session.IsNobodyPlaying
                ? Localize.Key("Menu.DifficultySelect.Band.NobodyPlaying")
                : string.Empty;

            bool greenStateChanged = _scheme != null
                && _scheme.SetActionDisabled(MenuAction.Green, _session.IsGreenDisabled);
            if (greenStateChanged && HelpBar.Instance != null)
            {
                HelpBar.Instance.RefreshDisabledActions(_scheme);
            }
        }

        private NavigationScheme CreateBandScheme()
        {
            return new NavigationScheme(new()
            {
                new NavigationScheme.Entry(MenuAction.Up, "Menu.Common.Up",
                    ctx => CardForPlayerOrFocus(ctx.Player)?.NavigateVertical(-1, ctx.IsRepeat)),
                new NavigationScheme.Entry(MenuAction.Down, "Menu.Common.Down",
                    ctx => CardForPlayerOrFocus(ctx.Player)?.NavigateVertical(1, ctx.IsRepeat)),
                new NavigationScheme.Entry(MenuAction.Green, "Menu.Common.Confirm", OnConfirm),
                new NavigationScheme.Entry(MenuAction.Red, "Menu.Common.Back", OnBack),
            }, allowsMusicPlayer: false)
            {
                AllowsRestrictedPlayers = true,
            };
        }

        private void OnConfirm(NavigationContext context)
        {
            if (_session.IsStartingSong)
            {
                return;
            }

            var card = CardForPlayerOrFocus(context.Player);
            if (card != null && !card.Expand())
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
            bool isAtTopLevel = card == null || card.IsAtTopLevel;
            if (!isAtTopLevel)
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

            bool isSharedNavigation = context.Player == null;
            if (isSharedNavigation && _strip.HasCards)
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

            var card = _strip.CardOf(_session.FindColumn(context.Player));
            if (card == null)
            {
                return BlocksMenuExit(context.Action);
            }

            if (context.Action == MenuAction.Start)
            {
                return HandleEverywhereStart(card);
            }

            if (!card.IsExpanded)
            {
                return HandleCollapsedEverywhereCard(card, context);
            }

            DispatchEverywhereAction(card, context);
            return true;
        }

        /// <summary>
        /// Opens a collapsed card with Green for a player who can't control menus. Otherwise the input only stops
        /// the menu behind from confirming or backing out while a column is open.
        /// </summary>
        private bool HandleCollapsedEverywhereCard(CardController card, NavigationContext context)
        {
            bool openWithGreen = !context.Player.Profile.CanControlMenus && context.Action == MenuAction.Green;
            if (!openWithGreen)
            {
                return BlocksMenuExit(context.Action);
            }

            card.Expand();
            return true;
        }

        /// <summary>
        /// True when the input is a Green or Red press the menu behind the strip must not get, because a
        /// controller player has a column open.
        /// </summary>
        private bool BlocksMenuExit(MenuAction action)
        {
            return IsMenuExitAction(action) && _session.AnyEverywhereColumnOpen();
        }

        private bool HandleEverywhereStart(CardController card)
        {
            if (card.IsJoining)
            {
                return true;
            }

            if (card.IsExpanded)
            {
                card.Back();
            }
            else
            {
                card.Expand();
            }

            return true;
        }

        private static void DispatchEverywhereAction(CardController card, NavigationContext context)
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

        private static bool IsMenuExitAction(MenuAction action)
        {
            return action is MenuAction.Green or MenuAction.Red;
        }

        private CardController CardForPlayerOrFocus(YargPlayer player)
        {
            return _strip.CardOf(_session.ColumnFor(player));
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

        private void ShowFooterBackground(bool show)
        {
            if (_footerBackground == null)
            {
                return;
            }

            _footerBackground.gameObject.SetActive(show);

            if (!show || HelpBar.Instance == null)
            {
                return;
            }

            var helpBar = (RectTransform) HelpBar.Instance.transform;
            _footerBackground.sizeDelta = new Vector2(_footerBackground.sizeDelta.x, helpBar.rect.height);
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

            _startDelay = DOVirtual.DelayedCall(StripAnimator.SLIDE_SECONDS, () =>
                {
                    _startDelay = null;
                    ReleaseStartInputBlocker();
                    _startSong();
                })
                .SetUpdate(true)
                .SetLink(gameObject);
        }

        private void CancelStartDelay()
        {
            _startDelay?.Kill();
            _startDelay = null;
            ReleaseStartInputBlocker();
        }

        private void ReleaseStartInputBlocker()
        {
            _startInputBlocker?.Dispose();
            _startInputBlocker = null;
        }
    }
}
