using System;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using YARG.Menu.MusicLibrary;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// The strip's view surface: seat arrangements, card views, join slots, seat-shift animations,
    /// row pools, and the song-start slide. Bound to the band by the host; subscribes the band's
    /// events and renders what they say changed.
    /// </summary>
    internal sealed class StripView : MonoBehaviour
    {
        internal const float SLIDE_DISTANCE = 900f;
        internal const float SLIDE_SECONDS = 0.3f;

        private const int OPEN_CARD_SORTING_ORDER = 107;
        private const float SETTLE_TOLERANCE = 0.5f;
        private const float MAX_CARD_WIDTH = 460f;
        private const float ADD_TAB_WIDTH = 72f;
        private const float CARD_SPACING = 8f;

        [SerializeField]
        private CardView _cardPrefab;
        [SerializeField]
        private JoinSlotView _joinSlotTemplate;

        private readonly Dictionary<Card, CardView> _cardsByModel = new();
        private readonly List<CardView> _dismissingViews = new();
        private readonly List<CardView> _arrivedViews = new();
        private readonly List<JoinSlotView> _slots = new();
        private readonly List<JoinSlotView> _dismissingSlots = new();

        private Band _band;
        private BandOutside _outside;
        private MicMetering _metering;
        private DeviceActivity _activity;
        private ScreenRows _screenRows;
        private RowPools _pools;
        private RectTransform _footerBackground;
        private Canvas _canvas;
        private int _baseSortingOrder;
        private DifficultyRing _ringTemplate;
        private Tween _slideOut;
        private bool _needsRefit;
        private bool _bound;

        public event Action SlideOutFinished;
        public event Action<int> JoinClicked;

        public bool HasCards => _cardsByModel.Count > 0;
        internal DifficultyRing RingTemplate => _ringTemplate;

        private void Awake()
        {
            var poolRoot = new GameObject("OvershellRowPool");
            poolRoot.transform.SetParent(transform);
            _pools = new RowPools(poolRoot);
            _canvas = GetComponent<Canvas>();
            Debug.Assert(_canvas != null, "StripView needs a Canvas on its prefab.");
            _baseSortingOrder = _canvas.sortingOrder;
        }

        private void OnDestroy()
        {
            UnsubscribeBand();
            if (_activity != null)
            {
                _activity.ButtonPressed -= OnControlActivity;
                _activity.ButtonHeld -= OnControlHeld;
                _activity.HeldCleared -= OnControlHeldCleared;
            }
        }

        private void OnEnable()
        {
            _needsRefit = true;
            ProfileBorderColors.Changed += OnBorderColorsChanged;
        }

        private void OnDisable()
        {
            ProfileBorderColors.Changed -= OnBorderColorsChanged;
        }

        private void OnRectTransformDimensionsChange() => _needsRefit = true;

        private void Update()
        {
            if (!_needsRefit)
            {
                return;
            }

            _needsRefit = false;
            Refit();
        }

        internal void AttachFooter(RectTransform footerBackground) => _footerBackground = footerBackground;

        public void Bind(Band band, BandOutside outside, MicMetering metering, DeviceActivity activity,
            ScreenRows rows)
        {
            _band = band;
            _outside = outside;
            _metering = metering;
            _activity = activity;
            _screenRows = rows;
            SubscribeBand();
            _activity.ButtonPressed += OnControlActivity;
            _activity.ButtonHeld += OnControlHeld;
            _activity.HeldCleared += OnControlHeldCleared;
        }

        public void Show(DifficultyRing ringTemplate)
        {
            if (!_bound)
            {
                SubscribeBand();
            }

            _ringTemplate = ringTemplate;
            gameObject.SetActive(true);
        }

        private void SubscribeBand()
        {
            _bound = true;
            _band.CardAdded += OnCardAdded;
            _band.CardRemoved += OnCardRemoved;
            _band.SeatingChanged += OnSeatingChanged;
            _band.CardsChanged += OnCardsChanged;
            _band.FocusChanged += UpdateCardFocus;
        }

        public void SetVisible(bool visible) => gameObject.SetActive(visible);

        public void SetFooterVisible(bool visible)
        {
            if (_footerBackground != null)
            {
                _footerBackground.gameObject.SetActive(visible);
            }
        }

        public void ShutdownViews()
        {
            UnsubscribeBand();
            ClearJoinSlots();
            foreach (var view in _cardsByModel.Values)
            {
                view.DisposeView();
                DestroyNow(view.gameObject);
            }

            foreach (var view in _dismissingViews)
            {
                DestroyNow(view.gameObject);
            }

            _cardsByModel.Clear();
            _dismissingViews.Clear();
            _arrivedViews.Clear();
            _pools?.DisposeAllPools();
            if (_canvas != null)
            {
                _canvas.sortingOrder = _baseSortingOrder;
            }

            gameObject.SetActive(false);
        }

        public CardView CardViewOf(Card card)
        {
            if (card != null && _cardsByModel.TryGetValue(
                key: card,
                value: out var view))
            {
                return view;
            }

            return null;
        }

        public void BeginSongSlideOut()
        {
            _slideOut?.Kill();
            _slideOut = SongSlideOut().OnComplete(() =>
            {
                _slideOut = null;
                SlideOutFinished?.Invoke();
            });
        }

        public void CancelSongSlideOut()
        {
            _slideOut?.Kill();
            _slideOut = null;
        }

        private void UnsubscribeBand()
        {
            if (!_bound || _band == null)
            {
                return;
            }

            _band.CardAdded -= OnCardAdded;
            _band.CardRemoved -= OnCardRemoved;
            _band.SeatingChanged -= OnSeatingChanged;
            _band.CardsChanged -= OnCardsChanged;
            _band.FocusChanged -= UpdateCardFocus;
            _bound = false;
        }

        private void OnCardsChanged() => UpdateSortingOrder();

        private void OnCardChangedSorting(Card card, bool newScreen) => UpdateSortingOrder();

        private void OnControlActivity(Card card) => CardViewOf(card)?.Punch();

        private void OnControlHeld(Card card) => CardViewOf(card)?.SetControlHeld(isHeld: true);

        private void OnControlHeldCleared(Card card) => CardViewOf(card)?.SetControlHeld(isHeld: false);

        private void OnBorderColorsChanged()
        {
            if (_band != null)
            {
                UpdateCardFocus();
            }
        }

        private void OnCardAdded(Card card)
        {
            var view = CreateCardView(card);
            if (view != null)
            {
                _arrivedViews.Add(view);
            }
        }

        private void OnCardRemoved(Card card) => RemoveCardView(card);

        private void OnSeatingChanged(SeatChange change, bool hadRemoval) =>
            ShowSeats(
                change: change,
                hadRemoval: hadRemoval);

        private CardView CreateCardView(Card card)
        {
            int seatIndex = SeatIndexOf(card);
            var frames = MeasureSeats(
                seats: _band.Seats,
                stripWidth: ((RectTransform) transform).rect.width);
            var view = Instantiate(_cardPrefab, transform);
            var root = (RectTransform) view.transform;
            var replacedSlot = FindSlotInSeat(seatIndex);
            if (replacedSlot != null)
            {
                root.anchoredPosition = replacedSlot.Root.anchoredPosition;
                root.sizeDelta = replacedSlot.Root.sizeDelta;
                DestroySlotNow(replacedSlot);
            }
            else if (seatIndex >= 0 && seatIndex < frames.Count)
            {
                frames[seatIndex].PlaceOn(root);
            }

            view.BindCard(
                card: card,
                metering: _metering,
                pools: _pools,
                rows: _screenRows,
                ringTemplate: _ringTemplate);
            _cardsByModel[card] = view;
            card.Changed += OnCardChangedSorting;
            card.Refresh();
            return view;
        }

        private void RemoveCardView(Card card)
        {
            var view = CardViewOf(card);
            if (view == null)
            {
                return;
            }

            _cardsByModel.Remove(card);
            card.Changed -= OnCardChangedSorting;
            view.DisposeView();
            view.transform.DOKill();
            _dismissingViews.Add(view);
            view.DismissAndDestroy(() => OnViewDismissed(view));
        }

        private void OnViewDismissed(CardView view)
        {
            _dismissingViews.Remove(view);
            UpdateSortingOrder();
        }

        private void ShowSeats(SeatChange change, bool hadRemoval)
        {
            if (change != SeatChange.Opened)
            {
                _metering.SyncListening();
            }

            bool removedAnyCard = RemoveUnseatedCards();
            var frames = MeasureSeats(
                seats: _band.Seats,
                stripWidth: ((RectTransform) transform).rect.width);
            var newSlots = AssignJoinSlots(
                change: change,
                frames: frames);
            UpdateJoinSlotPrompts();
            UpdateCardFocus();
            if (change != SeatChange.Opened || removedAnyCard)
            {
                ShiftToSeats(
                    newSlots: newSlots,
                    frames: frames,
                    timing: ComputeTiming(
                        change: change,
                        hadRemoval: hadRemoval));
            }

            RaiseArrivedCards(
                arrived: _arrivedViews,
                change: change);
            _arrivedViews.Clear();
            UpdateSortingOrder();
        }

        private bool RemoveUnseatedCards()
        {
            var seated = new HashSet<Card>(_band.CardsInSeatOrder);
            var unseated = new List<Card>();
            foreach (var card in _cardsByModel.Keys)
            {
                if (!seated.Contains(card))
                {
                    unseated.Add(card);
                }
            }

            foreach (var card in unseated)
            {
                RemoveCardView(card);
            }

            return unseated.Count > 0;
        }

        private void UpdateCardFocus()
        {
            bool keyboardConnected = _outside.KeyboardPlayerConnected;
            foreach (var card in _cardsByModel.Keys)
            {
                var view = _cardsByModel[card];
                view.SetFocused(
                    focused: card == _band.FocusedCard,
                    keyboardSuppressesFocus: keyboardConnected);
            }
        }

        private void UpdateSortingOrder()
        {
            if (_band == null || !_band.IsEverywhere)
            {
                return;
            }

            _dismissingViews.RemoveAll(view => view == null);
            bool anyCardOpen = _dismissingViews.Count > 0 || IsAnyCardOpen();
            _canvas.sortingOrder = anyCardOpen ? OPEN_CARD_SORTING_ORDER : _baseSortingOrder;
        }

        private bool IsAnyCardOpen()
        {
            foreach (var entry in _cardsByModel)
            {
                if (entry.Key.IsExpanded || entry.Value.IsCollapsing)
                {
                    return true;
                }
            }

            return false;
        }

        private void RaiseArrivedCards(List<CardView> arrived, SeatChange change)
        {
            foreach (var view in arrived)
            {
                if (change == SeatChange.Joined)
                {
                    float cardHeight = _joinSlotTemplate.Card.rect.height;
                    view.AnimateFromTopEdge(cardHeight);
                }
                else
                {
                    bool arrivesFromBelowScreen = !_band.IsEverywhere || change == SeatChange.Added;
                    if (arrivesFromBelowScreen)
                    {
                        view.RiseFromBelowScreen();
                    }
                }
            }
        }

        private void ShiftToSeats(List<JoinSlotView> newSlots, List<SeatFrame> frames, SeatTiming timing)
        {
            for (int seatIndex = 0; seatIndex < frames.Count; seatIndex++)
            {
                var seatRoot = SeatRoot(seatIndex);
                Shift(
                    root: seatRoot,
                    frame: frames[seatIndex],
                    delaySeconds: timing.ShiftDelay);
            }

            if (!timing.SlotRiseDelay.HasValue)
            {
                return;
            }

            foreach (var slot in newSlots)
            {
                slot.Card.anchoredPosition = new Vector2(0f, -SLIDE_DISTANCE);
                slot.Card.DOAnchorPosY(0f, SLIDE_SECONDS)
                    .SetDelay(timing.SlotRiseDelay.Value)
                    .SetEase(Ease.OutCubic)
                    .SetUpdate(true)
                    .SetLink(slot.Card.gameObject);
            }
        }

        private static SeatTiming ComputeTiming(SeatChange change, bool hadRemoval)
        {
            float shiftDelay =
                hadRemoval || change == SeatChange.Left ? SLIDE_SECONDS : 0f;
            float? slotRiseDelay = hadRemoval
                ? SLIDE_SECONDS
                : change switch
                {
                    SeatChange.Joined => SLIDE_SECONDS * 2f,
                    SeatChange.Left => SLIDE_SECONDS,
                    SeatChange.ProfileChanged => SLIDE_SECONDS,
                    _ => null,
                };
            return new SeatTiming(
                shiftDelay: shiftDelay,
                slotRiseDelay: slotRiseDelay);
        }

        private void Refit()
        {
            if (_band == null)
            {
                return;
            }

            var frames = MeasureSeats(
                seats: _band.Seats,
                stripWidth: ((RectTransform) transform).rect.width);
            for (int i = 0; i < frames.Count; i++)
            {
                var root = SeatRoot(i);
                if (root == null)
                {
                    continue;
                }

                root.DOKill();
                frames[i].PlaceOn(root);
            }

            foreach (var entry in _cardsByModel)
            {
                entry.Value.FitCard(collapsed: entry.Key.IsCollapsed);
            }
        }

        private RectTransform SeatRoot(int seatIndex)
        {
            foreach (var seat in _band.Seats)
            {
                if (seat.Index == seatIndex && seat.Card != null &&
                    _cardsByModel.TryGetValue(
                        key: seat.Card,
                        value: out var view))
                {
                    return (RectTransform) view.transform;
                }
            }

            var joinSlot = FindSlotInSeat(seatIndex);
            Debug.Assert(joinSlot != null, "Every empty seat must have a join slot before the strip shifts.");
            return joinSlot?.Root;
        }

        private int SeatIndexOf(Card card)
        {
            foreach (var seat in _band.Seats)
            {
                if (seat.Card == card)
                {
                    return seat.Index;
                }
            }

            return -1;
        }

        private static void Shift(RectTransform root, SeatFrame frame, float delaySeconds)
        {
            root.DOKill();
            bool cardNeedsToMove = Mathf.Abs(root.anchoredPosition.x - frame.CenterX) >= SETTLE_TOLERANCE;
            bool cardNeedsResize = Mathf.Abs(root.sizeDelta.x - frame.Width) >= SETTLE_TOLERANCE;
            if (!cardNeedsToMove && !cardNeedsResize)
            {
                frame.PlaceOn(root);
                return;
            }

            var size = new Vector2(frame.Width, root.sizeDelta.y);
            var moveTween = root.DOAnchorPosX(frame.CenterX, SLIDE_SECONDS).SetEase(Ease.OutCubic);
            var resizeTween = root.DOSizeDelta(size, SLIDE_SECONDS).SetEase(Ease.OutCubic);
            DOTween.Sequence()
                .SetTarget(root)
                .Insert(delaySeconds, moveTween)
                .Insert(delaySeconds, resizeTween)
                .SetUpdate(true)
                .SetLink(root.gameObject);
        }

        private Tween SongSlideOut()
        {
            var slide = DOTween.Sequence()
                .AppendInterval(SLIDE_SECONDS)
                .SetUpdate(true)
                .SetLink(gameObject);
            foreach (var view in _cardsByModel.Values)
            {
                slide.Insert(0f, view.SlideOut());
            }

            foreach (var slot in _slots)
            {
                slide.Insert(0f, SlideOffScreen(slot.Card));
            }

            return slide;
        }

        private static Tween SlideOffScreen(RectTransform card)
        {
            card.DOKill();
            return card.DOAnchorPosY(-SLIDE_DISTANCE, SLIDE_SECONDS)
                .SetEase(Ease.InCubic)
                .SetUpdate(true);
        }

        private List<SeatFrame> MeasureSeats(IReadOnlyList<Seat> seats, float stripWidth)
        {
            int seatCount = seats.Count;
            var isSpare = new bool[seatCount];
            int spareCount = 0;
            for (int i = 0; i < seatCount; i++)
            {
                isSpare[i] = _band.IsSpareSeat(i);
                if (isSpare[i])
                {
                    spareCount++;
                }
            }

            int cardCount = seatCount - spareCount;
            Debug.Assert(cardCount > 0, "StripView seat layout needs at least one non-spare seat.");
            float gaps = CARD_SPACING * (seatCount - 1);
            float spaceForCards = stripWidth - gaps - ADD_TAB_WIDTH * spareCount;
            float cardWidth = Mathf.Min(MAX_CARD_WIDTH, spaceForCards / cardCount);
            float usedWidth = cardWidth * cardCount + ADD_TAB_WIDTH * spareCount + gaps;
            var frames = new List<SeatFrame>(seatCount);
            float left = -usedWidth / 2f;
            for (int i = 0; i < seatCount; i++)
            {
                float width = isSpare[i] ? ADD_TAB_WIDTH : cardWidth;
                float centerX = left + width / 2f;
                frames.Add(new SeatFrame(centerX, width));
                left += width + CARD_SPACING;
            }

            return frames;
        }

        private JoinSlotView FindSlotInSeat(int seat)
        {
            foreach (var slot in _slots)
            {
                if (slot.SeatIndex == seat)
                {
                    return slot;
                }
            }

            return null;
        }

        private List<JoinSlotView> AssignJoinSlots(SeatChange change, List<SeatFrame> frames)
        {
            var seats = _band.Seats;
            var displaced = new Queue<JoinSlotView>(_slots.FindAll(IsDisplacedSlot));
            var created = new List<JoinSlotView>();
            for (int seatIndex = 0; seatIndex < seats.Count; seatIndex++)
            {
                if (seats[seatIndex].Card != null || FindSlotInSeat(seatIndex) != null)
                {
                    continue;
                }

                if (change == SeatChange.Moved && displaced.Count > 0)
                {
                    displaced.Dequeue().SeatIndex = seatIndex;
                    continue;
                }

                var slot = CreateSlot(seatIndex);
                frames[seatIndex].PlaceOn(slot.Root);
                created.Add(slot);
            }

            while (displaced.Count > 0)
            {
                DismissSlot(displaced.Dequeue());
            }

            return created;
        }

        private bool IsDisplacedSlot(JoinSlotView slot)
        {
            var seats = _band.Seats;
            if (slot.SeatIndex >= seats.Count)
            {
                return true;
            }

            return seats[slot.SeatIndex].Card != null;
        }

        private JoinSlotView CreateSlot(int seat)
        {
            var slot = Instantiate(_joinSlotTemplate, transform);
            slot.SeatIndex = seat;
            slot.JoinClicked += OnJoinSlotClicked;
            slot.gameObject.SetActive(true);
            _slots.Add(slot);
            return slot;
        }

        private void OnJoinSlotClicked(int seatIndex) => JoinClicked?.Invoke(seatIndex);

        private void DestroySlotNow(JoinSlotView slot)
        {
            _slots.Remove(slot);
            slot.JoinClicked -= OnJoinSlotClicked;
            Destroy(slot.gameObject);
        }

        private void DismissSlot(JoinSlotView slot)
        {
            _slots.Remove(slot);
            _dismissingSlots.Add(slot);
            slot.JoinClicked -= OnJoinSlotClicked;
            SlideOffScreen(slot.Card)
                .SetLink(slot.gameObject)
                .OnComplete(() =>
                {
                    _dismissingSlots.Remove(slot);
                    Destroy(slot.gameObject);
                });
        }

        private void ClearJoinSlots()
        {
            while (_slots.Count > 0)
            {
                DestroySlotNow(_slots[0]);
            }

            foreach (var slot in _dismissingSlots)
            {
                DestroyNow(slot.gameObject);
            }

            _dismissingSlots.Clear();
        }

        private void UpdateJoinSlotPrompts()
        {
            string joinText = _band.IsFull
                ? _outside.Text(
                    key: "Menu.DifficultySelect.Band.Full",
                    args: new object[] { Band.MAX_PLAYERS })
                : _outside.Text("Menu.DifficultySelect.Band.JoinPrompt");
            foreach (var slot in _slots)
            {
                if (_band.IsSpareSeat(slot.SeatIndex))
                {
                    slot.ShowAddTab();
                }
                else
                {
                    slot.ShowPrompt(joinText);
                }
            }
        }

        private static void DestroyNow(GameObject target)
        {
            target.transform.DOKill();
            foreach (var child in target.GetComponentsInChildren<RectTransform>(true))
            {
                child.DOKill();
            }

            Destroy(target);
        }

        private readonly struct SeatFrame
        {
            public readonly float CenterX;
            public readonly float Width;

            public SeatFrame(float centerX, float width)
            {
                CenterX = centerX;
                Width = width;
            }

            public void PlaceOn(RectTransform root)
            {
                root.anchoredPosition = new Vector2(CenterX, root.anchoredPosition.y);
                root.sizeDelta = new Vector2(Width, root.sizeDelta.y);
            }
        }

        private readonly struct SeatTiming
        {
            public readonly float ShiftDelay;
            public readonly float? SlotRiseDelay;

            public SeatTiming(float shiftDelay, float? slotRiseDelay)
            {
                ShiftDelay = shiftDelay;
                SlotRiseDelay = slotRiseDelay;
            }
        }
    }
}
