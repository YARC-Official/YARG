using System.Collections.Generic;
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
        private CardActivityInput _activityInput;
        private Canvas _canvas;
        private int _baseSortingOrder;
        private DifficultyRing _ringTemplate;
        private bool _needsRefit;

        public bool HasCards => _cardsByModel.Count > 0;

        private void Awake()
        {
            _canvas = GetComponent<Canvas>();
            _baseSortingOrder = _canvas.sortingOrder;
        }

        private void OnDestroy()
        {
            _session.CardChanged -= OnCardChanged;
            _session.SeatingChanged -= Sync;
            if (_activityInput != null)
            {
                _activityInput.ControlActivity -= OnControlActivity;
                _activityInput.HoldChanged -= OnControlHoldChanged;
                _activityInput.StopListening();
                _activityInput = null;
            }

            _session.Microphones.SetAmbientMetering(false);
            foreach (var card in _cardsByModel.Values)
            {
                _session.StopMicrophoneListening(card.Model);
            }
        }

        private void OnEnable()
        {
            _needsRefit = true;
            UpdateActivityFeedback();
            ProfileBorderColors.Changed += OnBorderColorsChanged;
        }

        private void OnDisable()
        {
            UpdateActivityFeedback();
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

        public void Initialize(OvershellSession session)
        {
            _session = session;
            _session.CardChanged += OnCardChanged;
            _session.SeatingChanged += Sync;
            _activityInput = new CardActivityInput(session);
            _activityInput.ControlActivity += OnControlActivity;
            _activityInput.HoldChanged += OnControlHoldChanged;
        }

        public void Show(DifficultyRing ringTemplate)
        {
            _ringTemplate = ringTemplate;
            gameObject.SetActive(true);
            UpdateActivityFeedback();
        }

        public void SetVisible(bool visible)
        {
            gameObject.SetActive(visible);
            UpdateActivityFeedback();
        }

        public void Clear()
        {
            UpdateActivityFeedback();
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

        private void OnControlActivity(CardModel model)
        {
            if (_cardsByModel.TryGetValue(model, out var card))
            {
                card.View.Activity?.Pulse();
            }
        }

        private void OnControlHoldChanged(CardModel model, bool isHeld)
        {
            if (_cardsByModel.TryGetValue(model, out var card))
            {
                card.View.Activity?.SetControlHeld(isHeld);
            }
        }

        private void UpdateActivityFeedback()
        {
            bool visible = _session != null && _session.IsOpen && !_session.IsHidden &&
                !_session.IsStartingSong && gameObject.activeInHierarchy;
            if (_activityInput != null)
            {
                if (visible)
                {
                    _activityInput.StartListening();
                }
                else
                {
                    _activityInput.StopListening();
                }
            }

            if (_session != null)
            {
                _session.Microphones.SetAmbientMetering(visible);
            }
        }

        public CardController CardOf(CardModel model)
        {
            if (model == null)
            {
                return null;
            }

            if (_cardsByModel.TryGetValue(model, out var card))
            {
                return card;
            }

            return null;
        }

        private void Sync(SeatingChange change)
        {
            UpdateActivityFeedback();
            if (change != SeatingChange.None)
            {
                _session.Microphones.Sync();
            }

            var frames = MeasureSeats();
            var arrivedCards = CreateMissingCards(frames: frames);
            var newSlots = AssignJoinSlots(
                change: change,
                frames: frames);
            UpdateJoinSlotPrompts();
            UpdateCardFocus();

            bool removedAnyCard = RemoveUnseatedCards();

            if (change != SeatingChange.None || removedAnyCard)
            {
                ShiftToSeats(
                    change: change,
                    removedAnyCard: removedAnyCard,
                    newSlots: newSlots,
                    frames: frames);
            }

            RaiseArrivedCards(
                arrivedCards: arrivedCards,
                change: change);
            UpdateSortingOrder();
        }

        public void SlideOut()
        {
            UpdateActivityFeedback();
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

        private List<CardController> CreateMissingCards(List<SeatFrame> frames)
        {
            var arrived = new List<CardController>();
            var seats = _session.Seats;
            for (int i = 0; i < seats.Count; i++)
            {
                var model = seats[i];
                if (model == null)
                {
                    continue;
                }

                if (_cardsByModel.ContainsKey(model))
                {
                    continue;
                }

                var view = Instantiate(_cardPrefab, transform);
                var root = (RectTransform) view.transform;
                var replacedSlot = FindJoinSlot(i);
                if (replacedSlot != null)
                {
                    root.anchoredPosition = replacedSlot.Root.anchoredPosition;
                    root.sizeDelta = replacedSlot.Root.sizeDelta;
                    DestroyJoinSlot(replacedSlot);
                }
                else
                {
                    Place(root, frames[i]);
                }

                var card = new CardController(
                    session: _session,
                    model: model,
                    view: view,
                    ringTemplate: _ringTemplate);
                card.Rebuilt += OnCardRebuilt;
                _cardsByModel[model] = card;
                card.Rebuild();
                arrived.Add(card);
            }

            return arrived;
        }

        private List<JoinSlot> AssignJoinSlots(SeatingChange change, List<SeatFrame> frames)
        {
            var seats = _session.Seats;
            var displaced = new Queue<JoinSlot>(_joinSlots.FindAll(IsDisplaced));
            var newSlots = new List<JoinSlot>();

            for (int i = 0; i < seats.Count; i++)
            {
                if (seats[i] != null)
                {
                    continue;
                }

                if (FindJoinSlot(i) != null)
                {
                    continue;
                }

                if (change == SeatingChange.Moved && displaced.Count > 0)
                {
                    displaced.Dequeue().Seat = i;
                    continue;
                }

                var created = CreateJoinSlot(i);
                Place(created.Root, frames[i]);
                newSlots.Add(created);
            }

            while (displaced.Count > 0)
            {
                DismissJoinSlot(displaced.Dequeue());
            }

            return newSlots;
        }

        private bool IsDisplaced(JoinSlot slot)
        {
            var seats = _session.Seats;
            if (slot.Seat >= seats.Count)
            {
                return true;
            }

            return seats[slot.Seat] != null;
        }

        private void UpdateJoinSlotPrompts()
        {
            string joinText;
            if (_session.IsFull)
            {
                joinText = Localize.KeyFormat(
                    key: "Menu.DifficultySelect.Band.Full",
                    f1: OvershellSession.MAX_PLAYERS);
            }
            else
            {
                joinText = Localize.Key(
                    key: "Menu.DifficultySelect.Band.JoinPrompt");
            }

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

        private void OnBorderColorsChanged()
        {
            if (_session != null)
            {
                UpdateCardFocus();
            }
        }

        private static Color GetPlayerColor(CardModel card)
        {
            return card.IsJoining
                ? ProfileBorderColors.DefaultColor
                : ProfileBorderColors.ForProfile(card.Player.Profile.Id);
        }

        private void UpdateCardFocus()
        {
            var highlighted = PlayerContainer.HasConnectedKeyboardProfile() ? null : _session.FocusedCard;
            foreach (var seat in _session.Seats)
            {
                if (seat == null || !_cardsByModel.TryGetValue(seat, out var card))
                {
                    continue;
                }

                card.View.SetBorder(
                    playerColor: GetPlayerColor(card.Model),
                    focused: _session.IsEverywhere || card.Model == highlighted);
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
                view.DismissAndDestroy(() => OnViewDismissed(view));
            }

            return unseated.Count > 0;
        }

        private void OnViewDismissed(CardView view)
        {
            _dismissingViews.Remove(view);
            UpdateSortingOrder();
        }

        private void ShiftToSeats(
            SeatingChange change,
            bool removedAnyCard,
            List<JoinSlot> newSlots,
            List<SeatFrame> frames)
        {
            bool delayShift = removedAnyCard || change == SeatingChange.Left;
            float shiftDelay = delayShift ? SLIDE_SECONDS : 0f;
            for (int i = 0; i < frames.Count; i++)
            {
                var root = SeatRoot(i);
                Shift(root, frames[i], shiftDelay);
            }

            float? riseDelay = RiseDelay(
                change: change,
                removedAnyCard: removedAnyCard);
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

        private static float? RiseDelay(SeatingChange change, bool removedAnyCard)
        {
            if (removedAnyCard)
            {
                return SLIDE_SECONDS;
            }

            return change switch
            {
                SeatingChange.Joined         => SLIDE_SECONDS * 2f,
                SeatingChange.Left           => SLIDE_SECONDS,
                SeatingChange.ProfileChanged => SLIDE_SECONDS,
                _                            => null,
            };
        }

        private void Refit()
        {
            var frames = MeasureSeats();
            for (int i = 0; i < frames.Count; i++)
            {
                var root = SeatRoot(i);
                root.DOKill();
                Place(root, frames[i]);
            }

            foreach (var card in _cardsByModel.Values)
            {
                card.FitRows();
            }
        }

        private RectTransform SeatRoot(int seat)
        {
            var model = _session.Seats[seat];
            if (model == null)
            {
                return FindJoinSlot(seat).Root;
            }

            return (RectTransform) _cardsByModel[model].View.transform;
        }

        private List<SeatFrame> MeasureSeats()
        {
            var seats = _session.Seats;
            int spareSeat = -1;
            for (int i = 0; i < seats.Count; i++)
            {
                if (_session.IsSpareSeat(i))
                {
                    spareSeat = i;
                    break;
                }
            }

            bool hasSpare = spareSeat >= 0;
            float tabWidth = hasSpare ? ADD_TAB_WIDTH : 0f;
            int cardCount = seats.Count - (hasSpare ? 1 : 0);
            float stripWidth = ((RectTransform) transform).rect.width;
            float gaps = CARD_SPACING * (seats.Count - 1);
            float spaceForCards = stripWidth - gaps - tabWidth;
            float cardWidth = Mathf.Min(MAX_CARD_WIDTH, spaceForCards / cardCount);
            float usedWidth = cardWidth * cardCount + tabWidth + gaps;

            var frames = new List<SeatFrame>(seats.Count);
            float left = -usedWidth / 2f;
            for (int i = 0; i < seats.Count; i++)
            {
                float width = i == spareSeat ? ADD_TAB_WIDTH : cardWidth;
                float centerX = left + width / 2f;
                frames.Add(new SeatFrame(centerX, width));
                left += width + CARD_SPACING;
            }

            return frames;
        }

        private static void Place(RectTransform root, SeatFrame frame)
        {
            root.anchoredPosition = new Vector2(frame.X, root.anchoredPosition.y);
            root.sizeDelta = new Vector2(frame.Width, root.sizeDelta.y);
        }

        private static void Shift(RectTransform root, SeatFrame frame, float delaySeconds)
        {
            root.DOKill();

            bool moves = Mathf.Abs(root.anchoredPosition.x - frame.X) >= SETTLE_TOLERANCE;
            bool resizes = Mathf.Abs(root.sizeDelta.x - frame.Width) >= SETTLE_TOLERANCE;
            if (!moves && !resizes)
            {
                Place(root, frame);
                return;
            }

            var size = new Vector2(frame.Width, root.sizeDelta.y);
            var moveTween = root.DOAnchorPosX(frame.X, SLIDE_SECONDS).SetEase(Ease.OutCubic);
            var resizeTween = root.DOSizeDelta(size, SLIDE_SECONDS).SetEase(Ease.OutCubic);
            DOTween.Sequence()
                .SetTarget(root)
                .Insert(delaySeconds, moveTween)
                .Insert(delaySeconds, resizeTween)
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
                    float cardHeight = _joinSlotTemplate.Card.rect.height;
                    card.View.AnimateFromTopEdge(cardHeight);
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

        private readonly struct SeatFrame
        {
            public readonly float X;
            public readonly float Width;

            public SeatFrame(float x, float width)
            {
                X = x;
                Width = width;
            }
        }
    }
}
