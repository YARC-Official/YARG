using System;
using System.Collections.Generic;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using YARG.Core.Game;
using YARG.Core.Input;
using YARG.Core.Song;
using YARG.Input;
using YARG.Input.Bindings;
using YARG.Localization;
using YARG.Menu.Filters;
using YARG.Menu.MusicLibrary;
using YARG.Menu.Navigation;
using YARG.Menu.Persistent;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Coordinates the band strip: takes controller input, tells each card what to do, manages the join slots,
    /// and slides cards when players join, leave, or move. Who is in the band lives in
    /// <see cref="OvershellSession"/>; what each card shows is decided by its <see cref="CardController"/>.
    /// </summary>
    public sealed class OvershellMenu : MonoBehaviour
    {
        private const float MAX_COLUMN_WIDTH = 460f;
        internal const float JOIN_STRIP_HEIGHT = 72f;
        private const int OPEN_CARD_SORTING_ORDER = 107;
        private const float JOIN_RISE_DELAY_SECONDS = StripAnimator.SLIDE_SECONDS * 2f;

        private static readonly ShiftTiming DEFAULT_SHIFT = new(0f, StripAnimator.SLIDE_SECONDS);
        private static readonly ShiftTiming JOIN_SHIFT = new(StripAnimator.SLIDE_SECONDS, JOIN_RISE_DELAY_SECONDS);
        private static readonly ShiftTiming LEAVE_SHIFT = new(StripAnimator.SLIDE_SECONDS, StripAnimator.SLIDE_SECONDS);
        private static readonly ShiftTiming EXTERNAL_ADD_SHIFT = new(0f, null);

        /// <summary>
        /// When cards start sliding to their new slots, and when new join slots rise, after a layout change.
        /// </summary>
        private readonly struct ShiftTiming
        {
            public readonly float ShiftDelaySeconds;
            public readonly float? RiseDelaySeconds;

            public ShiftTiming(float shiftDelaySeconds, float? riseDelaySeconds)
            {
                ShiftDelaySeconds = shiftDelaySeconds;
                RiseDelaySeconds = riseDelaySeconds;
            }
        }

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
        private readonly Dictionary<OvershellColumnModel, CardController> _cardsByModel = new();
        private readonly StripAnimator _animator = new();
        private readonly List<OvershellColumnModel> _cancelJoinBuffer = new();
        private readonly List<int> _emptySeatBuffer = new();
        private readonly List<CardController> _unseatedCardBuffer = new();
        private readonly List<OvershellColumn> _dismissingViews = new();

        private JoinSlotStrip _joinSlots;
        private CardController _profilesInUseCard;
        private LayoutElement _profilesInUseSlot;
        private HorizontalLayoutGroup _bandLayout;
        private Action _startSong;
        private Action _exitMenu;
        private IDisposable _startInputBlocker;
        private Tween _startDelay;
        private Canvas _bandCanvas;
        private int _bandSortingOrder;
        private float _fittedBandHeight;
        private float _fittedStripWidth;
        private bool _isLayoutCaptured;
        private ShiftTiming _nextShift = DEFAULT_SHIFT;
        private NavigationScheme _scheme;
        private DifficultyRing _ringTemplate;

        private float MaxCardHeight => _overshellStrip.rect.height;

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
            _session.ColumnsChanging -= CaptureCardPositions;
            CancelStartDelay();
            Unsubscribe();
        }

        private void Update()
        {
            if (!_session.IsOpen)
            {
                return;
            }

            while (_session.TryStartPendingJoin(out var joined))
            {
                FinishJoin(joined.Column, joined.ReplacedSlotIndex);
            }

            if (_session.IsStartPending)
            {
                _session.ConsumeStartPending();
                StartSong();
            }

            RefitOnStripResize();
            RefitOnBandResize();
            UpdateSortingOrder();
        }

        /// <summary>
        /// Sets up the strip once. A host on the same GameObject can open the overshell from its own OnEnable,
        /// which may run before this component's Awake.
        /// </summary>
        private void EnsureInitialized()
        {
            if (_joinSlots != null)
            {
                return;
            }

            _bandLayout = _overshellStrip.GetComponent<HorizontalLayoutGroup>();
            if (_overshellStrip.TryGetComponent(out _bandCanvas))
            {
                _bandSortingOrder = _bandCanvas.sortingOrder;
            }

            _joinSlot.gameObject.SetActive(false);
            _joinSlot.transform.SetParent(transform, false);

            _joinSlots = new JoinSlotStrip(_overshellStrip, _joinSlot, _animator, JoinWithoutDevice);
            _session.ColumnsChanged += OnSessionColumnsChanged;
            _session.ColumnsChanging += CaptureCardPositions;
        }

        /// <summary>
        /// Opens the band strip on the difficulty select menu. <paramref name="startSong"/> runs once every player
        /// is ready and the cards have slid away, and <paramref name="exitMenu"/> runs when a player backs out of
        /// the menu.
        /// </summary>
        public void Open(List<SongEntry> songs, SongEntry currentSong, bool isCareer, DifficultyRing ringTemplate,
            Action startSong, Action exitMenu)
        {
            _ringTemplate = ringTemplate;
            _startSong = startSong;
            _exitMenu = exitMenu;

            OpenSession(songs, currentSong, isCareer, isEverywhere: false, canEngage: null);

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
            OpenSession(songs: null, currentSong: null, isCareer: false, isEverywhere: true, canEngage: canEngage);
            Subscribe();
        }

        /// <summary>
        /// Hides or shows the everywhere strip, cancelling joins and closing the profile picker when hidden.
        /// </summary>
        public void SetHidden(bool hidden)
        {
            _cancelJoinBuffer.Clear();
            if (!_session.SetHidden(hidden, _cancelJoinBuffer))
            {
                return;
            }

            foreach (var model in _cancelJoinBuffer)
            {
                _session.CancelJoin(model);
            }

            if (hidden)
            {
                CloseProfilesInUse();
            }

            _overshellStrip.gameObject.SetActive(!hidden);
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

            _animator.KillAll();
            _isLayoutCaptured = false;
            _nextShift = DEFAULT_SHIFT;
            _joinSlots.SetCount(0);

            foreach (var card in _cardsByModel.Values)
            {
                Destroy(card.View.gameObject);
            }

            _cardsByModel.Clear();
            if (_profilesInUseCard != null)
            {
                Destroy(_profilesInUseCard.View.gameObject);
            }

            _session.ClosePendingProfilePicker();
            _profilesInUseCard = null;
            _profilesInUseSlot = null;

            _overshellStrip.gameObject.SetActive(false);
            _footer.gameObject.SetActive(false);
            ShowFooterBackground(false);

            if (!wasEverywhere)
            {
                Navigator.Instance.PopScheme();
            }
        }

        private void OpenSession(List<SongEntry> songs, SongEntry currentSong, bool isCareer, bool isEverywhere,
            Func<bool> canEngage)
        {
            EnsureInitialized();

            _joinSlot.gameObject.SetActive(false);
            _overshellStrip.gameObject.SetActive(true);
            _footer.gameObject.SetActive(!isEverywhere);
            ShowFooterBackground(!isEverywhere);

            _session.Open(songs, currentSong, isCareer, isEverywhere, canEngage,
                isDialogShowing: () => DialogManager.Instance.IsDialogShowing,
                onSaveRequested: SaveProfiles,
                onInstrumentChanged: FiltersMenu.ResetIntensityFiltersForProfile);
        }

        private static void SaveProfiles(bool saveBindings)
        {
            PlayerContainer.SaveProfiles();
            if (saveBindings)
            {
                BindingsContainer.SaveBindings();
            }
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

        private void OnSessionColumnsChanged()
        {
            if (!_session.IsOpen)
            {
                return;
            }

            SyncCardsWithSession();
            ApplyColumnWidths();
            UpdateStatus();
            bool removedAnyCard = RemoveUnseatedCards();
            ShiftChangedLayout(removedAnyCard);
        }

        /// <summary>
        /// Slides cards from where <see cref="CaptureCardPositions"/> recorded them to their new slots, once per
        /// join, leave, profile change, or move, and refreshes the profile pickers that list who is taken.
        /// </summary>
        private void ShiftChangedLayout(bool removedAnyCard)
        {
            bool hasLayoutChange = _isLayoutCaptured || removedAnyCard;
            if (!hasLayoutChange)
            {
                return;
            }

            var timing = removedAnyCard ? LEAVE_SHIFT : _nextShift;
            _isLayoutCaptured = false;
            _nextShift = DEFAULT_SHIFT;

            ShiftCards(timing);
            RefreshProfilePickers();
        }

        /// <summary>
        /// Slides away the cards whose columns the session no longer seats. Runs after widths are applied so the
        /// remaining cards shift to their final positions. Returns true if any card was removed.
        /// </summary>
        private bool RemoveUnseatedCards()
        {
            _unseatedCardBuffer.Clear();
            foreach (var card in _cardsByModel.Values)
            {
                if (!IsSeated(card.Model))
                {
                    _unseatedCardBuffer.Add(card);
                }
            }

            foreach (var card in _unseatedCardBuffer)
            {
                RemoveCard(card);
            }

            return _unseatedCardBuffer.Count > 0;
        }

        private bool IsSeated(OvershellColumnModel model)
        {
            foreach (var seated in _session.Slots)
            {
                if (seated == model)
                {
                    return true;
                }
            }

            return false;
        }

        private void ApplyColumnWidths()
        {
            _fittedStripWidth = _overshellStrip.rect.width;

            float width = GetColumnWidth(_session.Slots.Count);
            string joinText = _session.IsFull
                ? Localize.KeyFormat("Menu.DifficultySelect.Band.Full", OvershellSession.MAX_PLAYERS)
                : Localize.Key("Menu.DifficultySelect.Band.JoinPrompt");
            _joinSlots.UpdateCards(width, joinText);
            ApplyColumnWidthsAndFocus(width);
        }

        /// <summary>
        /// Refits column widths when the strip's width changes, such as when the window is resized.
        /// Running slides and resizes are finished first so they don't overwrite the new widths.
        /// </summary>
        private void RefitOnStripResize()
        {
            if (Mathf.Approximately(_overshellStrip.rect.width, _fittedStripWidth))
            {
                return;
            }

            _animator.CompleteAll();
            _isLayoutCaptured = false;
            ApplyColumnWidths();
        }

        private void SyncCardsWithSession()
        {
            _emptySeatBuffer.Clear();
            var slots = _session.Slots;
            for (int slotIndex = 0; slotIndex < slots.Count; slotIndex++)
            {
                var model = slots[slotIndex];
                if (model == null)
                {
                    _emptySeatBuffer.Add(slotIndex);
                    continue;
                }

                bool hasCard = _cardsByModel.ContainsKey(model);
                if (hasCard)
                {
                    continue;
                }

                var card = CreateCard(model);
                if (!_session.IsEverywhere)
                {
                    card.View.RiseFrom(-StripAnimator.SLIDE_DISTANCE);
                }

                card.Rebuild();
            }

            _joinSlots.SetCount(_emptySeatBuffer.Count);
            _joinSlots.MatchToSeats(_emptySeatBuffer);

            int joinSlotIndex = 0;
            foreach (var model in slots)
            {
                if (model == null)
                {
                    _joinSlots.MoveToEnd(joinSlotIndex++);
                    continue;
                }

                if (_cardsByModel.TryGetValue(model, out var card))
                {
                    card.View.transform.SetAsLastSibling();
                }
            }
        }

        private void ApplyColumnWidthsAndFocus(float width)
        {
            if (_profilesInUseCard != null)
            {
                _profilesInUseCard.View.SetWidth(width);
            }

            bool hasKeyboard = PlayerContainer.HasConnectedKeyboardProfile();
            int columnIndex = 0;
            foreach (var model in _session.Slots)
            {
                var card = CardOf(model);
                if (card == null)
                {
                    continue;
                }

                bool isFocusedColumn = columnIndex == _session.FocusIndex && !hasKeyboard;
                bool isFocused = _session.IsEverywhere || isFocusedColumn;
                card.View.SetWidth(width);
                card.View.SetFocused(isFocused);
                columnIndex++;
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
            if (isSharedNavigation && _cardsByModel.Count > 0)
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

            var card = CardOf(_session.FindColumn(context.Player));
            if (card == null)
            {
                return IsMenuExitAction(context.Action) && _session.AnyEverywhereColumnOpen();
            }

            if (context.Action == MenuAction.Start)
            {
                return HandleEverywhereStart(card);
            }

            if (!card.IsExpanded)
            {
                bool openWithGreen = !context.Player.Profile.CanControlMenus && context.Action == MenuAction.Green;
                if (openWithGreen)
                {
                    card.Expand();
                    return true;
                }

                return IsMenuExitAction(context.Action) && _session.AnyEverywhereColumnOpen();
            }

            DispatchEverywhereAction(card, context);
            return true;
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
            return CardOf(_session.ColumnFor(player));
        }

        private CardController CardOf(OvershellColumnModel model)
        {
            if (model == null || !_cardsByModel.TryGetValue(model, out var card))
            {
                return null;
            }

            return card;
        }

        private bool OnUnclaimedDevicePressed(InputDevice device)
        {
            return _session.QueuePendingJoin(device);
        }

        private void JoinWithoutDevice(LayoutElement slot)
        {
            if (!_joinSlots.Contains(slot))
            {
                return;
            }

            int slotIndex = slot.transform.GetSiblingIndex();
            if (!_session.TryStartJoinWithoutDevice(slotIndex, out var model, out bool needsProfilePicker,
                    out int replacedSlotIndex))
            {
                if (needsProfilePicker)
                {
                    ShowProfilesInUse(slot);
                }

                return;
            }

            FinishJoin(model, replacedSlotIndex);
        }

        private void FinishJoin(OvershellColumnModel model, int replacedSlotIndex)
        {
            _nextShift = JOIN_SHIFT;
            var card = SeatCard(model, replacedSlotIndex);

            LayoutRebuilder.ForceRebuildLayoutImmediate(card.View.Card);
            card.View.RiseFrom(_joinCard.rect.height - card.View.Card.rect.height);
        }

        private void ChooseProfileForPendingSlot(YargProfile profile)
        {
            var slot = _profilesInUseSlot;
            CloseProfilesInUse();
            if (!_joinSlots.Contains(slot))
            {
                return;
            }

            int slotIndex = slot.transform.GetSiblingIndex();
            if (!_session.TryJoinWithChosenProfile(slotIndex, profile, out var model, out int replacedSlotIndex))
            {
                return;
            }

            FinishJoin(model, replacedSlotIndex);
        }

        private void RefreshProfilePickers()
        {
            if (_profilesInUseCard != null)
            {
                _profilesInUseCard.Rebuild();
            }

            foreach (var card in _cardsByModel.Values)
            {
                bool isProfilePicker = card.State == ColumnState.ProfilePicker || card.State == ColumnState.BotPicker;
                if (isProfilePicker)
                {
                    card.Rebuild();
                }
            }
        }

        private void ShowProfilesInUse(LayoutElement slot)
        {
            var view = Instantiate(_columnPrefab, slot.transform);
            var rect = (RectTransform) view.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            var card = new CardController(_session, new OvershellColumnModel(), view, () => MaxCardHeight,
                chooseProfile: ChooseProfileForPendingSlot, leave: CloseProfilesInUse);
            view.SetWidth(slot.preferredWidth);
            card.ShowProfilesInUse();

            _profilesInUseCard = card;
            _profilesInUseSlot = slot;

            LayoutRebuilder.ForceRebuildLayoutImmediate(view.Card);
            view.RiseFrom(_joinCard.rect.height - view.Card.rect.height);
        }

        private void CloseProfilesInUse()
        {
            if (_profilesInUseCard != null)
            {
                _profilesInUseCard.View.DismissAndDestroy();
            }

            _session.ClosePendingProfilePicker();
            _profilesInUseCard = null;
            _profilesInUseSlot = null;
        }

        private void OnPlayerAdded(YargPlayer player)
        {
            bool isAlreadySeated = _session.FindColumn(player) != null;
            if (_session.IsSuppressingPlayerEvents || isAlreadySeated)
            {
                return;
            }

            _nextShift = EXTERNAL_ADD_SHIFT;
            var model = _session.AddExternalPlayer(player, out int replacedSlotIndex);
            var card = SeatCard(model, replacedSlotIndex);
            card.View.RiseFrom(-StripAnimator.SLIDE_DISTANCE);
        }

        private void OnPlayerRemoved(YargPlayer player)
        {
            _session.RemoveExternalPlayer(player);
        }

        private CardController CreateCard(OvershellColumnModel model)
        {
            var view = Instantiate(_columnPrefab, _overshellStrip);
            var card = new CardController(_session, model, view, () => MaxCardHeight, _ringTemplate);
            _cardsByModel[model] = card;
            return card;
        }

        /// <summary>
        /// Creates the card for a column the session just seated, puts it where the join slot it replaced was,
        /// shows it, and lets the session settle the slots around it.
        /// </summary>
        private CardController SeatCard(OvershellColumnModel model, int replacedSlotIndex)
        {
            var card = CreateCard(model);
            var replacedSlot = replacedSlotIndex >= 0 ? _joinSlots.FindAtSiblingIndex(replacedSlotIndex) : null;
            if (replacedSlot != null)
            {
                card.View.transform.SetSiblingIndex(replacedSlotIndex);
                _animator.RemapSnapshot(_joinSlots.CardOf(replacedSlot), card.View.Card);
                _joinSlots.Destroy(replacedSlot);
            }

            card.Rebuild();
            _session.SyncColumnsAndSlots();
            return card;
        }

        private void RemoveCard(CardController card)
        {
            _cardsByModel.Remove(card.Model);
            _animator.Kill(card.View.Card);
            card.View.DismissAndDestroy();
            _dismissingViews.Add(card.View);
        }

        private void RefitOnBandResize()
        {
            float height = MaxCardHeight;
            if (Mathf.Approximately(height, _fittedBandHeight))
            {
                return;
            }

            _fittedBandHeight = height;
            foreach (var card in _cardsByModel.Values)
            {
                card.FitRows();
            }

            if (_profilesInUseCard != null)
            {
                _profilesInUseCard.FitRows();
            }
        }

        private void UpdateSortingOrder()
        {
            if (_bandCanvas == null)
            {
                return;
            }

            bool isCardOpen = _profilesInUseCard != null || AnyCardOpenOrClosing();
            bool shouldRaiseAboveMenus = _session.IsEverywhere && isCardOpen;
            _bandCanvas.sortingOrder = shouldRaiseAboveMenus ? OPEN_CARD_SORTING_ORDER : _bandSortingOrder;
        }

        private bool AnyCardOpenOrClosing()
        {
            _dismissingViews.RemoveAll(view => view == null);
            if (_dismissingViews.Count > 0)
            {
                return true;
            }

            foreach (var card in _cardsByModel.Values)
            {
                if (card.IsExpanded || card.View.IsCollapsing)
                {
                    return true;
                }
            }

            return false;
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

        private float GetColumnWidth(int slotCount)
        {
            float spacing = _bandLayout != null ? _bandLayout.spacing : 0f;
            float available = _overshellStrip.rect.width - spacing * (slotCount - 1);
            return Mathf.Min(MAX_COLUMN_WIDTH, available / slotCount);
        }

        private void CaptureCardPositions()
        {
            _animator.ClearSnapshots();
            foreach (var card in _cardsByModel.Values)
            {
                _animator.Capture(card.View.Card);
            }

            _joinSlots.CapturePositions();
            _isLayoutCaptured = true;
        }

        private void ShiftCards(ShiftTiming timing)
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(_overshellStrip);

            foreach (var card in _cardsByModel.Values)
            {
                _animator.Shift(card.View.Card, timing.ShiftDelaySeconds);
            }

            _joinSlots.Shift(timing.ShiftDelaySeconds, timing.RiseDelaySeconds);
        }

        private void StartSong()
        {
            if (_session.IsStartingSong)
            {
                return;
            }

            _session.MarkStartingSong();
            _startInputBlocker = Navigator.Instance.PushInputBlocker();
            foreach (var card in _cardsByModel.Values)
            {
                card.View.SlideOut();
            }

            _joinSlots.SlideOut();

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
