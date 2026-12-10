using System.Collections.Generic;
using System.Linq;
using DG.Tweening;
using UnityEngine;
using YARG.Core.Game;
using YARG.Localization;
using YARG.Menu.MusicLibrary;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Owns the band strip's card views, empty join slots, and seat-shift animations, and refits them when the
    /// strip is resized.
    /// </summary>
    internal sealed class OvershellStrip : MonoBehaviour
    {
        internal const float SLIDE_DISTANCE = 900f;
        internal const float SLIDE_SECONDS = 0.3f;

        private const float MAX_CARD_WIDTH = 460f;
        private const float ADD_TAB_WIDTH = 72f;
        private const float CARD_SPACING = 8f;
        private const int OPEN_CARD_SORTING_ORDER = 107;
        private const float SETTLE_TOLERANCE = 0.5f;

        [SerializeField]
        private CardView _cardPrefab;
        [SerializeField]
        private JoinSlot _joinSlotTemplate;

        private readonly Dictionary<CardModel, CardController> _cardsByModel = new();
        private readonly List<JoinSlot> _joinSlots = new();
        private readonly List<CardView> _dismissingViews = new();

        private OvershellSession _session;
        private Canvas _canvas;
        private int _baseSortingOrder;
        private DifficultyRing _ringTemplate;
        private bool _needsRefit;

        public bool HasCards => _cardsByModel.Count > 0;

        private float CardWidth
        {
            get
            {
                int seatCount = _session.Seats.Count;
                int spareCount = Enumerable.Range(0, seatCount).Count(_session.IsSpareSeat);
                float available = ((RectTransform) transform).rect.width - CARD_SPACING * (seatCount - 1) -
                    ADD_TAB_WIDTH * spareCount;
                return Mathf.Min(MAX_CARD_WIDTH, available / (seatCount - spareCount));
            }
        }

        private void Awake()
        {
            _canvas = GetComponent<Canvas>();
            _baseSortingOrder = _canvas.sortingOrder;
        }

        private void OnDestroy()
        {
            _session.CardChanged -= OnCardChanged;
            _session.SeatingChanged -= Sync;
            foreach (var card in _cardsByModel.Values)
            {
                _session.StopMicrophoneListening(card.Model);
            }
        }

        private void OnEnable() => _needsRefit = true;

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

        public void Initialize(OvershellSession session)
        {
            _session = session;
            _session.CardChanged += OnCardChanged;
            _session.SeatingChanged += Sync;
        }

        public void Show(DifficultyRing ringTemplate)
        {
            _ringTemplate = ringTemplate;
            gameObject.SetActive(true);
        }

        public void SetVisible(bool visible) => gameObject.SetActive(visible);

        public void Clear()
        {
            while (_joinSlots.Count > 0)
            {
                DestroyJoinSlot(_joinSlots[0]);
            }

            foreach (var card in _cardsByModel.Values)
            {
                card.Rebuilt -= OnCardRebuilt;
                _session.StopMicrophoneListening(card.Model);
                Destroy(card.View.gameObject);
            }

            _cardsByModel.Clear();
            _dismissingViews.Clear();
            _canvas.sortingOrder = _baseSortingOrder;
            gameObject.SetActive(false);
        }

        public void TickMicrophones()
        {
            foreach (var card in _cardsByModel.Values)
            {
                card.TickMicrophones();
            }
        }

        public CardController CardOf(CardModel model)
        {
            return model != null && _cardsByModel.TryGetValue(model, out var card) ? card : null;
        }

        private void Sync(SeatingChange change)
        {
            var arrivedCards = CreateMissingCards();
            var newSlots = AssignJoinSlots(change);
            UpdateJoinSlotPrompts();
            UpdateCardFocus();
            bool removedAnyCard = RemoveUnseatedCards();

            if (change != SeatingChange.None || removedAnyCard)
            {
                ShiftToSeats(change, removedAnyCard, newSlots);
            }

            RaiseArrivedCards(arrivedCards, change);
            UpdateSortingOrder();
        }

        public void SlideOut()
        {
            foreach (var card in _cardsByModel.Values)
            {
                card.View.SlideOut();
            }

            foreach (var slot in _joinSlots)
            {
                slot.Card.DOAnchorPosY(-SLIDE_DISTANCE, SLIDE_SECONDS)
                    .SetEase(Ease.InCubic)
                    .SetUpdate(true)
                    .SetLink(slot.Card.gameObject);
            }
        }

        private List<CardController> CreateMissingCards()
        {
            var arrived = new List<CardController>();
            var seats = _session.Seats;
            float cardWidth = CardWidth;
            for (int i = 0; i < seats.Count; i++)
            {
                var model = seats[i];
                if (model == null || _cardsByModel.ContainsKey(model))
                {
                    continue;
                }

                var view = Instantiate(_cardPrefab, transform);
                var root = (RectTransform) view.transform;
                var replacedSlot = FindJoinSlot(i);
                if (replacedSlot != null && !replacedSlot.IsAddTab)
                {
                    root.anchoredPosition = replacedSlot.Root.anchoredPosition;
                    root.sizeDelta = replacedSlot.Root.sizeDelta;
                }
                else
                {
                    // An add tab is too narrow for a card's contents, so the card starts at its full seat size
                    Place(root, i, cardWidth);
                }

                if (replacedSlot != null)
                {
                    DestroyJoinSlot(replacedSlot);
                }

                var card = new CardController(_session, model, view, _ringTemplate);
                card.Rebuilt += OnCardRebuilt;
                _cardsByModel[model] = card;
                card.Rebuild();
                arrived.Add(card);
            }

            return arrived;
        }

        private List<JoinSlot> AssignJoinSlots(SeatingChange change)
        {
            var seats = _session.Seats;
            var displaced = new Queue<JoinSlot>(
                _joinSlots.FindAll(slot => slot.Seat >= seats.Count || seats[slot.Seat] != null));
            var newSlots = new List<JoinSlot>();
            float cardWidth = CardWidth;

            for (int i = 0; i < seats.Count; i++)
            {
                if (seats[i] != null || FindJoinSlot(i) != null)
                {
                    continue;
                }

                if (change == SeatingChange.Moved && displaced.Count > 0)
                {
                    displaced.Dequeue().Seat = i;
                    continue;
                }

                var created = CreateJoinSlot(i);
                Place(created.Root, i, cardWidth);
                newSlots.Add(created);
            }

            while (displaced.Count > 0)
            {
                DismissJoinSlot(displaced.Dequeue());
            }

            return newSlots;
        }

        private void UpdateJoinSlotPrompts()
        {
            string joinText = _session.IsFull
                ? Localize.KeyFormat("Menu.DifficultySelect.Band.Full", OvershellSession.MAX_PLAYERS)
                : Localize.Key("Menu.DifficultySelect.Band.JoinPrompt");

            foreach (var slot in _joinSlots)
            {
                if (_session.IsSpareSeat(slot.Seat))
                {
                    slot.ShowAddTab();
                }
                else
                {
                    slot.ShowPrompt(joinText);
                }
            }
        }

        private void UpdateCardFocus()
        {
            var highlighted = PlayerContainer.HasConnectedKeyboardProfile() ? null : _session.FocusedCard;
            foreach (var card in _cardsByModel.Values)
            {
                card.View.SetFocused(_session.IsEverywhere || card.Model == highlighted);
            }
        }

        private bool RemoveUnseatedCards()
        {
            var seated = new HashSet<CardModel>(_session.Seats);
            var unseated = new List<CardController>();
            foreach (var card in _cardsByModel.Values)
            {
                if (!seated.Contains(card.Model))
                {
                    unseated.Add(card);
                }
            }

            foreach (var card in unseated)
            {
                _cardsByModel.Remove(card.Model);
                card.Rebuilt -= OnCardRebuilt;
                _session.StopMicrophoneListening(card.Model);
                card.View.transform.DOKill();
                var view = card.View;
                _dismissingViews.Add(view);
                view.DismissAndDestroy(() =>
                {
                    _dismissingViews.Remove(view);
                    UpdateSortingOrder();
                });
            }

            return unseated.Count > 0;
        }

        private void ShiftToSeats(SeatingChange change, bool removedAnyCard, List<JoinSlot> newSlots)
        {
            float shiftDelay = removedAnyCard || change is SeatingChange.Joined or SeatingChange.Left
                ? SLIDE_SECONDS
                : 0f;
            float cardWidth = CardWidth;
            for (int i = 0; i < _session.Seats.Count; i++)
            {
                Shift(SeatRoot(i), i, cardWidth, shiftDelay);
            }

            float? riseDelay = removedAnyCard ? SLIDE_SECONDS : change switch
            {
                SeatingChange.Joined         => SLIDE_SECONDS * 2f,
                SeatingChange.Left           => SLIDE_SECONDS,
                SeatingChange.ProfileChanged => SLIDE_SECONDS,
                _                            => null,
            };
            if (!riseDelay.HasValue)
            {
                return;
            }

            foreach (var slot in newSlots)
            {
                slot.Card.anchoredPosition = new Vector2(0f, -SLIDE_DISTANCE);
                slot.Card.DOAnchorPosY(0f, SLIDE_SECONDS)
                    .SetDelay(riseDelay.Value)
                    .SetEase(Ease.OutCubic)
                    .SetUpdate(true)
                    .SetLink(slot.Card.gameObject);
            }
        }

        private void Refit()
        {
            float cardWidth = CardWidth;
            for (int i = 0; i < _session.Seats.Count; i++)
            {
                var root = SeatRoot(i);
                root.DOKill();
                Place(root, i, cardWidth);
            }

            foreach (var card in _cardsByModel.Values)
            {
                card.FitRows();
            }
        }

        private RectTransform SeatRoot(int seat)
        {
            var model = _session.Seats[seat];
            return model == null
                ? FindJoinSlot(seat).Root
                : (RectTransform) _cardsByModel[model].View.transform;
        }

        private float SeatWidth(int seat, float cardWidth)
        {
            return _session.IsSpareSeat(seat) ? ADD_TAB_WIDTH : cardWidth;
        }

        private float SeatX(int seat, float cardWidth)
        {
            float stripWidth = CARD_SPACING * (_session.Seats.Count - 1);
            float seatLeft = CARD_SPACING * seat;
            for (int i = 0; i < _session.Seats.Count; i++)
            {
                float seatWidth = SeatWidth(i, cardWidth);
                stripWidth += seatWidth;
                if (i < seat)
                {
                    seatLeft += seatWidth;
                }
            }

            return seatLeft + SeatWidth(seat, cardWidth) / 2f - stripWidth / 2f;
        }

        private void Place(RectTransform root, int seat, float cardWidth)
        {
            root.anchoredPosition = new Vector2(SeatX(seat, cardWidth), root.anchoredPosition.y);
            root.sizeDelta = new Vector2(SeatWidth(seat, cardWidth), root.sizeDelta.y);
        }

        private void Shift(RectTransform root, int seat, float cardWidth, float delaySeconds)
        {
            root.DOKill();

            float x = SeatX(seat, cardWidth);
            float width = SeatWidth(seat, cardWidth);
            bool moves = Mathf.Abs(root.anchoredPosition.x - x) >= SETTLE_TOLERANCE;
            bool resizes = Mathf.Abs(root.sizeDelta.x - width) >= SETTLE_TOLERANCE;
            if (!moves && !resizes)
            {
                Place(root, seat, cardWidth);
                return;
            }

            DOTween.Sequence()
                .SetTarget(root)
                .SetDelay(delaySeconds)
                .Join(root.DOAnchorPosX(x, SLIDE_SECONDS).SetEase(Ease.OutCubic))
                .Join(root.DOSizeDelta(new Vector2(width, root.sizeDelta.y), SLIDE_SECONDS).SetEase(Ease.OutCubic))
                .SetUpdate(true)
                .SetLink(root.gameObject);
        }

        private void OnCardChanged(CardModel model)
        {
            if (_cardsByModel.TryGetValue(model, out var card))
            {
                card.Rebuild();
            }
        }

        private void OnCardRebuilt() => UpdateSortingOrder();

        private void RaiseArrivedCards(List<CardController> arrivedCards, SeatingChange change)
        {
            foreach (var card in arrivedCards)
            {
                if (change == SeatingChange.Joined)
                {
                    card.View.AnimateFromTopEdge(_joinSlotTemplate.Card.rect.height);
                }
                else if (!_session.IsEverywhere || change == SeatingChange.Added)
                {
                    card.View.RiseFromBelowScreen();
                }
            }
        }

        private JoinSlot CreateJoinSlot(int seat)
        {
            var slot = Instantiate(_joinSlotTemplate, transform);
            slot.Seat = seat;
            slot.Clicked += _session.JoinAtSeat;
            slot.gameObject.SetActive(true);
            _joinSlots.Add(slot);
            return slot;
        }

        private void DestroyJoinSlot(JoinSlot slot)
        {
            _joinSlots.Remove(slot);
            Destroy(slot.gameObject);
        }

        private void DismissJoinSlot(JoinSlot slot)
        {
            _joinSlots.Remove(slot);
            slot.Clicked -= _session.JoinAtSeat;
            slot.Card.DOKill();
            slot.Card.DOAnchorPosY(-SLIDE_DISTANCE, SLIDE_SECONDS)
                .SetEase(Ease.InCubic)
                .SetUpdate(true)
                .SetLink(slot.gameObject)
                .OnComplete(() => Destroy(slot.gameObject));
        }

        private JoinSlot FindJoinSlot(int seat)
        {
            foreach (var slot in _joinSlots)
            {
                if (slot.Seat == seat)
                {
                    return slot;
                }
            }

            return null;
        }

        private void UpdateSortingOrder()
        {
            if (!_session.IsEverywhere)
            {
                return;
            }

            _dismissingViews.RemoveAll(view => view == null);
            bool anyCardOpen = _dismissingViews.Count > 0 || IsAnyCardOpen();
            _canvas.sortingOrder = anyCardOpen ? OPEN_CARD_SORTING_ORDER : _baseSortingOrder;
        }

        private bool IsAnyCardOpen()
        {
            foreach (var card in _cardsByModel.Values)
            {
                if (card.Model.IsExpanded || card.View.IsCollapsing)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
