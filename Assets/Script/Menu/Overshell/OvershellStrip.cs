using System;
using System.Collections.Generic;
using UnityEngine;
using YARG.Core.Game;
using YARG.Core.Input;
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

        [Header("Hold Start")]
        [SerializeField]
        private HelpBarButton _holdStartButton;

        private Canvas _canvas;
        private Band _band;
        private Game _game;
        private StripInput _input;
        private MicMetering _metering;
        private DeviceActivity _activity;
        private JoinQueue _joinQueue;
        private readonly List<StripKey> _pendingSongKeys = new();
        private OpenSongActions? _openSong;
        private IDisposable _songStartBlocker;

        public bool IsEverywhere => _band != null && _band.IsEverywhere;

        internal event Action CardsChanged;

        internal Sprite GetProfileAvatar(YargProfile profile) => _game.AvatarSpriteFor(profile);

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
            _game = new Game();
            _input = new StripInput();
            var rules = new OptionRules(_game);
            _band = new Band(_game, rules);
            _metering = new MicMetering(_band, _game);
            _activity = new DeviceActivity(_band);
            var rows = new ScreenRows(_game, _band);
            _joinQueue = new JoinQueue(_game, _band);

            _footerBackground.sizeDelta = new Vector2(x: _footerBackground.sizeDelta.x, y: JOIN_STRIP_HEIGHT);
            _canvas = _footerBackground.GetComponentInParent<Canvas>();
            _strip.Bind(
                band: _band,
                game: _game,
                metering: _metering,
                activity: _activity,
                rows: rows,
                footerBackground: _footerBackground);
            UpdateHoldStartButton();
            _strip.JoinClicked += HandleJoinSlotClicked;
            _strip.SlideOutFinished += OnStripSlidOut;
            _metering.MicTaken += _band.SaveTakenMicrophone;
            _metering.ListeningChanged += _band.RefreshMicrophoneListeners;
            _band.CardsChanged += OnBandCardsChanged;
            PlayerContainer.PlayerOrderChanged += _band.SyncSeatsToPlayerOrder;
        }

        private void OnDestroy()
        {
            _game.SetHelpBarLift(0f);
            Unsubscribe();
            ClearSongStart();
            _input.Remove();
            _metering.MicTaken -= _band.SaveTakenMicrophone;
            _metering.ListeningChanged -= _band.RefreshMicrophoneListeners;
            _band.CardsChanged -= OnBandCardsChanged;
            PlayerContainer.PlayerOrderChanged -= _band.SyncSeatsToPlayerOrder;
            _strip.JoinClicked -= HandleJoinSlotClicked;
            _strip.SlideOutFinished -= OnStripSlidOut;
            _band.DisposeAllCards();
            _metering.StopAll();
            _game.ReleaseAvatars();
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

            _joinQueue.Drain();
            if (_band.IsOpen)
            {
                _metering.UpdateMetering(Time.unscaledDeltaTime);
            }
        }

        public void OpenSong(SongChoice songs, DifficultyRing ringTemplate, Action startSong, Action exitMenu)
        {
            CloseStrip();
            _openSong = new OpenSongActions(startSong, exitMenu);
            _input.InstallSongNavigation(HandleSongKey, HandleHoldStart);
            _strip.Show(ringTemplate);
            SetHelpBarOffset(stripVisible: true);
            BindHoldStartButton();
            _band.Open(songs, ringTemplateAvailable: ringTemplate != null);
            UpdateHoldStartButton();
            _strip.RehearseCardBuild();
            Subscribe();
            SetActivityFeedback(true);
        }

        public void OpenMenuStrip()
        {
            CloseStrip();
            _input.InstallMenuInterceptor(HandleMenuKey);
            _strip.Show(ringTemplate: null);
            SetHelpBarOffset(stripVisible: true);
            _band.Open(songs: SongChoice.NONE, ringTemplateAvailable: false);
            _strip.RehearseCardBuild();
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
            _input.Remove();
            SetHelpBarOffset(stripVisible: false);
            SetActivityFeedback(false);
            _openSong = null;
            UpdateHoldStartButton();
        }

        internal void HandleSongKey(StripKey key)
        {
            if (_band.IsSongStarting)
            {
                return;
            }

            _pendingSongKeys.Add(key);
        }

        public void HandleJoinSlotClicked(int seatIndex) => _band.ClickJoinSeat(seatIndex);

        public void CheckSongStart()
        {
            if (_band.IsEverywhere || !_openSong.HasValue)
            {
                return;
            }

            _input.SetConfirmEnabled(_band.CanStartAll);
            if (_band.CanStart)
            {
                StartSong();
            }
        }

        public void CancelSongStart() => ClearSongStart();

        private void BindHoldStartButton()
        {
            _holdStartButton.SetInfoFromSchemeEntry(new NavigationScheme.Entry(
                action: MenuAction.Green,
                localizationKey: "Menu.DifficultySelect.Band.HoldStartAll",
                handler: null,
                onHoldHandler: context => HandleHoldStart(context.Player),
                holdSeconds: StripInput.GREEN_HOLD_SECONDS));
            _holdStartButton.SetDefaultButtonState(HelpBarButton.ButtonState.HOVER);
        }

        private void UpdateHoldStartButton()
        {
            bool isSettingUpSong = _openSong.HasValue && !_band.IsSongStarting;
            bool canHold = isSettingUpSong && _band.CanStartAll;
            bool couldHold = !_holdStartButton.IsDisabledState;

            if (canHold && !couldHold)
            {
                _holdStartButton.EnableButton();
            }
            else if (!canHold && couldHold)
            {
                _holdStartButton.DisableButton();
            }

            _holdStartButton.gameObject.SetActive(isSettingUpSong);
        }

        private void HandleHoldStart(YargPlayer player)
        {
            if (CanControlMenus(player) && _band.CanStartAll)
            {
                StartSong();
            }
        }

        private void OnBandCardsChanged()
        {
            _metering.SyncListening();
            UpdateHoldStartButton();
            CheckSongStart();
            CardsChanged?.Invoke();
        }

        private void SetHelpBarOffset(bool stripVisible)
        {
            bool visibilityChanged = stripVisible != IsStripVisible;
            _strip.SetFooterVisible(stripVisible);
            if (visibilityChanged)
            {
                _game.SetHelpBarLift(stripVisible ? StripHeightPixels : 0f);
            }
        }

        private void Subscribe()
        {
            InputManager.AddUnclaimedDeviceHandler(HandleUnclaimedDevice);
            PlayerContainer.PlayerAdded += _band.AddExternalPlayer;
            PlayerContainer.PlayerRemoved += _band.RemoveExternalPlayer;
            InputManager.DeviceAdded += OnControllersChanged;
            InputManager.DeviceRemoved += OnControllersChanged;
            MicrophoneWatcher.MicrophonesChanged += _band.RefreshMicrophones;
            PlayerDeviceInfo.MicrophonesAttached += OnMicrophonesAttached;
        }

        private void Unsubscribe()
        {
            InputManager.RemoveUnclaimedDeviceHandler(HandleUnclaimedDevice);
            PlayerContainer.PlayerAdded -= _band.AddExternalPlayer;
            PlayerContainer.PlayerRemoved -= _band.RemoveExternalPlayer;
            InputManager.DeviceAdded -= OnControllersChanged;
            InputManager.DeviceRemoved -= OnControllersChanged;
            MicrophoneWatcher.MicrophonesChanged -= _band.RefreshMicrophones;
            PlayerDeviceInfo.MicrophonesAttached -= OnMicrophonesAttached;
        }

        private void OnControllersChanged(UnityEngine.InputSystem.InputDevice device) => _band.RefreshControllers();

        private void OnMicrophonesAttached(PlayerDeviceInfo deviceInfo) => _band.RefreshMicrophones();

        private bool HandleUnclaimedDevice(UnityEngine.InputSystem.InputDevice device)
        {
            var joinableDevice = _game.JoinableDevice(device);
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
            if (isMenuExit || card == null)
            {
                ExitMenuOnBack(key);
                return;
            }

            _strip.Press(card, key: key);
        }

        private void ExitMenuOnBack(StripKey key)
        {
            if (key.Kind == KeyAction.Back)
            {
                ExitMenuIfPlayerAllowed(key.Player);
            }
        }

        private bool HandleMenuKey(StripKey key)
        {
            if (_band.IsHidden || _game.DialogShowing)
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
                _strip.Press(card, key: key);
                return true;
            }

            if (card.IsExpanded)
            {
                _strip.Press(card, key: key);
                return true;
            }

            return BlocksMenuExit(key.Kind);
        }

        private Card ResolveMenuCard(YargPlayer player)
        {
            bool canControl = player == null || player.Profile.CanControlOvershell;
            return canControl ? _band.CardFor(player) : null;
        }

        private bool BlocksMenuExit(KeyAction kind)
        {
            bool actionCanExitMenu = kind is KeyAction.Confirm or KeyAction.Back;
            return actionCanExitMenu && _band.AnyControllerCardOpen();
        }

        private void ExitMenuIfPlayerAllowed(YargPlayer player)
        {
            if (CanControlMenus(player))
            {
                _openSong?.ExitMenu?.Invoke();
            }
        }

        private static bool CanControlMenus(YargPlayer player) =>
            player == null || player.Profile.CanControlMenus;

        private void StartSong()
        {
            if (_band.IsSongStarting)
            {
                return;
            }

            _band.BeginSongStart();
            UpdateHoldStartButton();
            _songStartBlocker = _input.BlockInput();
            _strip.BeginSongSlideOut();
        }

        private void OnStripSlidOut()
        {
            _songStartBlocker?.Dispose();
            _songStartBlocker = null;
            if (!_band.IsAnyonePlaying)
            {
                CancelSongStart();
                _band.RefreshControllers();
                return;
            }

            _band.FinalizeSongStart();
            try
            {
                _openSong?.StartSong?.Invoke();
            }
            catch (Exception ex)
            {
                Debug.LogException(ex);
                CancelSongStart();
            }
        }

        private void ClearSongStart()
        {
            _band.CancelSongStart();
            UpdateHoldStartButton();
            _strip.CancelSongSlideOut();
            _songStartBlocker?.Dispose();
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
