using System;
using System.Collections.Generic;
using UnityEngine;
using YARG.Input;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Hosts the band strip: Unity lifecycle, input routing, footer status, and the song-start
    /// transition. Song mode routes through a navigation scheme, where Back at a card's top level
    /// exits the setup screen; menu-strip mode intercepts menu input, where an expanded card
    /// consumes input and other actions are blocked from exiting while a controller card is open.
    /// Both modes share the band's card dispatch.
    /// </summary>
    public sealed class OvershellStrip : MonoBehaviour
    {
        public const float JOIN_STRIP_HEIGHT = 54f;

        [Header("Band Strip")]
        [SerializeField]
        private StripView _strip;

        [Header("Footer")]
        [SerializeField]
        private RectTransform _footerBackground;

        private Canvas _canvas;
        private Band _band;
        private BandOutside _outside;
        private MicMetering _metering;
        private DeviceActivity _activity;
        private JoinQueue _joinQueue;
        private readonly List<StripKey> _pendingSongKeys = new();
        private OpenSongActions? _openSong;
        private IDisposable _songStartBlocker;

        internal StripMode Mode => _band != null ? _band.State : StripMode.Closed;
        internal Band Band => _band;
        public bool IsEverywhere => _band != null && _band.IsEverywhere;

        /// <summary>Whether the strip (and its footer) currently takes space at the bottom of the screen.</summary>
        public bool IsStripVisible => _footerBackground.gameObject.activeSelf;

        /// <summary>Strip height in screen pixels (its canvas may be scaled).</summary>
        public float StripHeightPixels => _footerBackground.rect.height * CanvasScaleFactor(_canvas);

        public static float CanvasScaleFactor(Canvas canvas) =>
            canvas != null ? canvas.scaleFactor : 1f;

        private readonly struct OpenSongActions
        {
            public readonly Action StartSong;
            public readonly Action ExitMenu;

            public OpenSongActions(Action startSong, Action exitMenu)
            {
                StartSong = startSong;
                ExitMenu = exitMenu;
            }
        }

        private void Awake()
        {
            _outside = new BandOutside();
            var rules = new OptionRules(_outside);
            _band = new Band(
                outside: _outside,
                rules: rules);
            _metering = new MicMetering(
                band: _band,
                outside: _outside);
            _activity = new DeviceActivity(_band);
            var rows = new ScreenRows(
                outside: _outside,
                band: _band);
            _joinQueue = new JoinQueue(
                outside: _outside,
                band: _band);

            _footerBackground.sizeDelta = new Vector2(
                x: _footerBackground.sizeDelta.x,
                y: JOIN_STRIP_HEIGHT);
            _canvas = _footerBackground.GetComponentInParent<Canvas>();
            _strip.AttachFooter(_footerBackground);
            _strip.Bind(
                band: _band,
                outside: _outside,
                metering: _metering,
                activity: _activity,
                rows: rows);
            _strip.JoinClicked += HandleJoinSlotClicked;
            _strip.SlideOutFinished += OnStripSlidOut;
            _metering.TapHeard += _band.ClaimTappedMic;
            _metering.ListeningChanged += _band.NotifyMicrophoneListenersChanged;
            _band.CardsChanged += OnBandCardsChanged;
        }

        private void OnDestroy()
        {
            _outside.SetHelpBarLift(0f);
            Unsubscribe();
            ClearSongStart();
            _outside.RemoveNavigationContracts();
            _metering.TapHeard -= _band.ClaimTappedMic;
            _metering.ListeningChanged -= _band.NotifyMicrophoneListenersChanged;
            _band.CardsChanged -= OnBandCardsChanged;
            _strip.JoinClicked -= HandleJoinSlotClicked;
            _strip.SlideOutFinished -= OnStripSlidOut;
            _band.DisposeAllCards();
            _metering.StopAll();
            SetActivityFeedback(false);
        }

        private void Update()
        {
            if (_pendingSongKeys.Count > 0)
            {
                var pending = _pendingSongKeys.ToArray();
                _pendingSongKeys.Clear();
                foreach (var key in pending)
                {
                    RouteSongKey(key);
                }
            }

            _joinQueue.Drain(() => _band.CanAcceptJoins);
            if (_band.IsOpen)
            {
                _metering.UpdateMetering(Time.unscaledDeltaTime);
            }
        }

        public void OpenSong(SongChoice songs, DifficultyRing ringTemplate, Action startSong, Action exitMenu)
        {
            CloseStrip();
            _openSong = new OpenSongActions(
                startSong: startSong,
                exitMenu: exitMenu);
            _outside.InstallSongNavigation(HandleSongKey);
            _strip.Show(ringTemplate);
            _band.RingTemplateAvailable = ringTemplate != null;
            SetHelpBarOffset(stripVisible: true);
            _band.Open(songs);
            Subscribe();
            SetActivityFeedback(true);
        }

        public void OpenMenuStrip()
        {
            CloseStrip();
            _outside.InstallMenuKeyInterceptor(HandleMenuKeyInput);
            _strip.Show(ringTemplate: null);
            _band.RingTemplateAvailable = false;
            SetHelpBarOffset(stripVisible: true);
            _band.Open(SongChoice.NONE);
            Subscribe();
            SetActivityFeedback(true);
        }

        public void Hide()
        {
            if (!_band.Hide())
            {
                return;
            }

            _joinQueue.Clear();
            _pendingSongKeys.Clear();
            _strip.SetVisible(false);
            SetHelpBarOffset(stripVisible: false);
            SetActivityFeedback(false);
        }

        public void Unhide()
        {
            if (!_band.Unhide())
            {
                return;
            }

            _strip.SetVisible(true);
            SetHelpBarOffset(stripVisible: true);
            SetActivityFeedback(true);
        }

        public void CloseStrip()
        {
            _pendingSongKeys.Clear();
            if (!_band.IsOpen)
            {
                return;
            }

            ClearSongStart();
            Unsubscribe();
            _joinQueue.Clear();
            _band.Close();
            _strip.ShutdownViews();
            _outside.RemoveNavigationContracts();
            SetHelpBarOffset(stripVisible: false);
            SetActivityFeedback(false);
            _openSong = null;
        }

        internal void HandleSongKey(StripKey key)
        {
            if (_band.IsSongStarting)
            {
                return;
            }

            _pendingSongKeys.Add(key);
        }

        internal bool HandleMenuKey(StripKey key) => HandleMenuKeyInput(key);

        public void HandleJoinSlotClicked(int seatIndex) => _band.ClickJoinSeat(seatIndex);

        public void CheckSongStart()
        {
            if (_band.IsEverywhere || !_openSong.HasValue)
            {
                return;
            }

            _outside.SetConfirmEnabled(_band.ConfirmEnabled);
            if (_band.CanStart)
            {
                StartSong();
            }
        }

        public void CancelSongStart() => ClearSongStart();

        private void OnBandCardsChanged()
        {
            _metering.SyncListening();
            CheckSongStart();
        }

        private void SetHelpBarOffset(bool stripVisible)
        {
            bool visibilityChanged = stripVisible != IsStripVisible;
            _strip.SetFooterVisible(visible: stripVisible);
            if (visibilityChanged)
            {
                _outside.SetHelpBarLift(stripVisible ? StripHeightPixels : 0f);
            }
        }

        private void Subscribe()
        {
            InputManager.AddUnclaimedDeviceHandler(HandleUnclaimedDevice);
            PlayerContainer.PlayerAdded += _band.AddExternalPlayer;
            PlayerContainer.PlayerRemoved += _band.RemoveExternalPlayer;
            MicrophoneWatcher.MicrophonesChanged += _band.HandleMicDevicesChanged;
        }

        private void Unsubscribe()
        {
            InputManager.RemoveUnclaimedDeviceHandler(HandleUnclaimedDevice);
            PlayerContainer.PlayerAdded -= _band.AddExternalPlayer;
            PlayerContainer.PlayerRemoved -= _band.RemoveExternalPlayer;
            MicrophoneWatcher.MicrophonesChanged -= _band.HandleMicDevicesChanged;
        }

        private bool HandleUnclaimedDevice(UnityEngine.InputSystem.InputDevice device)
        {
            var joinableDevice = _outside.JoinableDevice(device);
            if (joinableDevice != null)
            {
                _joinQueue.EnqueueDevice(joinableDevice);
            }

            return false;
        }

        private void RouteSongKey(StripKey key)
        {
            if (!_band.IsOpen || _band.IsSongStarting)
            {
                return;
            }

            var entryCard = _band.CardFor(key.Player);
            bool canControl = key.Player == null ||
                entryCard == null ||
                entryCard.Player.Profile.CanControlOvershell;
            var card = canControl ? entryCard : null;
            bool isMenuExit = key.Kind == KeyAction.Back &&
                (card == null || (entryCard != null && entryCard.IsAtTopLevel));
            if (isMenuExit)
            {
                OnMenuKey(key);
            }
            else if (card != null)
            {
                card.HandleKey(key);
            }
            else
            {
                OnMenuKey(key);
            }
        }

        private void OnMenuKey(StripKey key)
        {
            if (key.Kind == KeyAction.Back)
            {
                ExitMenuIfPlayerAllowed(key.Player);
            }

            MoveFocusForMouseInput(key);
        }

        private bool HandleMenuKeyInput(StripKey key)
        {
            if (_band.IsHidden || _outside.DialogShowing)
            {
                return false;
            }

            var card = ResolveMenuCard(key.Player);
            if (card == null)
            {
                return BlocksMenuExit(key.Kind);
            }

            if (key.Kind == KeyAction.Start)
            {
                card.HandleKey(key);
                return true;
            }

            if (card.IsExpanded)
            {
                return card.HandleKey(key);
            }

            if (ShouldExpandForRestrictedPlayer(key))
            {
                card.Expand();
                return true;
            }

            return BlocksMenuExit(key.Kind);
        }

        private Card ResolveMenuCard(YargPlayer player)
        {
            bool canControl = player == null || player.Profile.CanControlOvershell;
            return canControl ? _band.CardFor(player) : null;
        }

        private bool ShouldExpandForRestrictedPlayer(StripKey key) =>
            key.Player != null &&
            !key.Player.Profile.CanControlMenus &&
            key.Kind == KeyAction.Confirm;

        private bool BlocksMenuExit(KeyAction kind)
        {
            bool actionCanExitMenu = kind is KeyAction.Confirm or KeyAction.Back;
            return actionCanExitMenu && _band.AnyControllerCardOpen();
        }

        private void ExitMenuIfPlayerAllowed(YargPlayer player)
        {
            bool playerCanControlMenus = player == null || player.Profile.CanControlMenus;
            if (playerCanControlMenus)
            {
                _openSong?.ExitMenu?.Invoke();
            }
        }

        private void MoveFocusForMouseInput(StripKey key)
        {
            bool mouseMovedFocus = key.Kind is KeyAction.Left or KeyAction.Right &&
                key.Player == null && _strip.HasCards;
            if (mouseMovedFocus)
            {
                _band.MoveFocusBy(key.Kind == KeyAction.Left ? -1 : 1);
            }
        }

        private void StartSong()
        {
            if (_band.IsSongStarting)
            {
                return;
            }

            _band.BeginSongStart();
            _songStartBlocker = _outside.PushStartInputBlocker();
            _strip.BeginSongSlideOut();
        }

        private void OnStripSlidOut()
        {
            _songStartBlocker?.Dispose();
            _songStartBlocker = null;
            _band.FinalizeSongStart();
            _openSong?.StartSong?.Invoke();
        }

        private void ClearSongStart()
        {
            if (_songStartBlocker == null)
            {
                return;
            }

            _band.CancelSongStart();
            _strip.CancelSongSlideOut();
            _songStartBlocker.Dispose();
            _songStartBlocker = null;
        }

        private void SetActivityFeedback(bool stripVisible)
        {
            bool active = stripVisible &&
                _band.IsShowingCards &&
                _strip.gameObject.activeInHierarchy;
            _metering.SetStripShowingCards(active);
            _activity.SetListening(active);
        }
    }
}
