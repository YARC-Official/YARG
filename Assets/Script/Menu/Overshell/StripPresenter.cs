using System;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core.Game;
using YARG.Menu.DifficultySelect;
using YARG.Menu.MusicLibrary;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// The view surface the session publishes to: seat arrangements, card rebuilds/removals, focus, the
    /// footer, meter levels, and the song-start slide. The host wires session events to these methods.
    /// </summary>
    internal interface IStripView
    {
        void ShowSeats(SeatArrangement arrangement);
        void RebuildCard(CardState card);
        void RemoveCard(CardState card);
        void SetFocus();
        void SetFooterVisible(bool visible);
        void SetMeterLevels(MeterLevel[] levels);
        void BeginSongSlideOut();
        void CancelSongSlideOut();
        void ShutdownViews();
    }

    /// <summary>
    /// Owns the band strip's card views, empty join slots, and seat-shift animations, and refits them when the
    /// strip is resized.
    /// </summary>
    internal sealed class StripPresenter : MonoBehaviour, IStripView
    {
        internal const float SLIDE_DISTANCE = 900f;
        internal const float SLIDE_SECONDS = 0.3f;

        private const int OPEN_CARD_SORTING_ORDER = 107;
        private const float SETTLE_TOLERANCE = 0.5f;

        [SerializeField]
        private CardPresenter _cardPrefab;
        [SerializeField]
        private JoinSlot _joinSlotTemplate;

        private readonly Dictionary<CardState, CardHandler> _cardsByModel = new();
        private readonly Dictionary<RowKind, Stack<GameObject>> _rowPools = new();

        private Transform _rowPoolRoot;
        private readonly List<CardPresenter> _dismissingViews = new();

        private JoinSlots _joinSlots;

        private StripSession _session;
        private SeatArrangement? _lastArrangement;
        private InputRouter _inputRouter;
        private Canvas _canvas;
        private int _baseSortingOrder;
        private DifficultyRing _ringTemplate;
        private RectTransform _footerBackground;
        private Tween _slideOut;
        private bool _needsRefit;

        public event Action SlideOutFinished;

        public event Action<int> JoinSlotClicked;

        public bool HasCards => _cardsByModel.Count > 0;

        internal DifficultyRing RingTemplate => _ringTemplate;

        private void Awake()
        {
            var poolRoot = new GameObject("OvershellRowPool");
            poolRoot.transform.SetParent(transform);
            _rowPoolRoot = poolRoot.transform;
            _canvas = GetComponent<Canvas>();
            Debug.Assert(_canvas != null, "StripPresenter needs a Canvas on its prefab.");
            _baseSortingOrder = _canvas.sortingOrder;
        }

        private void OnDestroy()
        {
            if (_inputRouter != null)
            {
                _inputRouter.ControlActivity -= OnControlActivity;
                _inputRouter.HoldChanged -= OnControlHoldChanged;
            }

            SetActivityFeedback(active: false);
            _inputRouter = null;
        }

        private void OnEnable()
        {
            _needsRefit = true;
            UpdateActivityFeedback();
            ProfileBorderColors.Changed += OnBorderColorsChanged;
        }

        private void OnDisable()
        {
            SetActivityFeedback(active: false);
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

        public void Bind(StripSession session, InputRouter inputRouter, RectTransform footerBackground)
        {
            _session = session;
            _footerBackground = footerBackground;
            _joinSlots = new JoinSlots(
                parent: transform,
                template: _joinSlotTemplate,
                session: session,
                destroyNow: DestroyNow,
                onJoinClicked: seatIndex => JoinSlotClicked?.Invoke(seatIndex));
            _inputRouter = inputRouter;
            _inputRouter.ControlActivity += OnControlActivity;
            _inputRouter.HoldChanged += OnControlHoldChanged;
        }

        public void Show(DifficultyRing ringTemplate)
        {
            _ringTemplate = ringTemplate;
            gameObject.SetActive(true);
        }

        public void SetVisible(bool visible) => gameObject.SetActive(visible);

        public void ShutdownViews()
        {
            _joinSlots?.Clear();

            foreach (var card in _cardsByModel.Values)
            {
                card.Rebuilt -= OnCardRebuilt;
                DestroyNow(card.View.gameObject);
            }

            foreach (var view in _dismissingViews)
            {
                DestroyNow(view.gameObject);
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
                card.RefreshMicrophoneActivity();
            }
        }

        private void OnRowActionRequested(RowAction action) => _session.HandleRowAction(action);

        private void OnControlActivity(CardState model)
        {
            CardOf(model)?.View.Pulse();
        }

        private void OnControlHoldChanged(CardState model, bool isHeld) =>
            CardOf(model)?.View.SetControlHeld(isHeld: isHeld);

        private void UpdateActivityFeedback()
        {
            bool sessionShowing = _session != null && _session.IsShowingCards;
            bool visible = sessionShowing && gameObject.activeInHierarchy;
            SetActivityFeedback(active: visible);
        }

        private void SetActivityFeedback(bool active)
        {
            if (_session == null)
            {
                return;
            }

            _session.SetAmbientMetering(active);
            _inputRouter?.SetListening(active);
        }

        public CardHandler CardOf(CardState model)
        {
            if (model != null && _cardsByModel.TryGetValue(model, out var card))
            {
                return card;
            }

            return null;
        }

        public GameObject RentRowView(RowKind kind, GameObject template, Transform parent)
        {
            if (!IsPooled(kind))
            {
                return Instantiate(template, parent);
            }

            var pool = PoolFor(kind);
            var view = pool.Count > 0 ? pool.Pop() : Instantiate(template, parent);
            view.transform.SetParent(parent);
            view.SetActive(true);
            return view;
        }

        public void ReturnRowView(GameObject view, RowKind kind)
        {
            if (!IsPooled(kind))
            {
                Destroy(view);
                return;
            }

            view.transform.DOKill();
            if (view.TryGetComponent<DifficultyItem>(out var item))
            {
                item.SetBodyColor(null);
            }

            if (view.TryGetComponent<LayoutElement>(out var layout))
            {
                layout.preferredHeight = -1f;
            }

            var pool = PoolFor(kind);
            if (pool.Count >= PoolCap(kind))
            {
                Destroy(view);
                return;
            }

            view.SetActive(false);
            view.transform.SetParent(_rowPoolRoot);
            pool.Push(view);
        }

        private static bool IsPooled(RowKind kind) =>
            kind is not (RowKind.Instrument or RowKind.SmallButton);

        private static int PoolCap(RowKind kind) => kind switch
        {
            RowKind.Button      => 192,
            RowKind.ReadyButton => 32,
            RowKind.Meter       => 224,
            _                   => 256,
        };

        private Stack<GameObject> PoolFor(RowKind kind)
        {
            if (!_rowPools.TryGetValue(kind, out var pool))
            {
                pool = new Stack<GameObject>();
                _rowPools[kind] = pool;
            }

            return pool;
        }

        public void ShowSeats(SeatArrangement arrangement)
        {
            _lastArrangement = arrangement;
            var change = arrangement.Change;
            UpdateActivityFeedback();
            if (change != SeatChange.Opened)
            {
                _session.ResyncMicrophones();
            }

            bool removedAnyCard = RemoveUnseatedCards(arrangement);
            var frames = SeatLayout.Measure(arrangement, ((RectTransform) transform).rect.width);
            var arrivedCards = CreateMissingCards(frames: frames, arrangement: arrangement);
            var newSlots = _joinSlots.Assign(
                change: change,
                frames: frames);
            _joinSlots.UpdatePrompts();
            UpdateCardFocus();

            if (change != SeatChange.Opened || removedAnyCard)
            {
                ShiftToSeats(
                    arrangement: arrangement,
                    newSlots: newSlots,
                    frames: frames);
            }

            RaiseArrivedCards(
                arrivedCards: arrivedCards,
                change: change);
            UpdateSortingOrder();
        }

        public void BeginSongSlideOut()
        {
            _slideOut?.Kill();
            _slideOut = SlideOut().OnComplete(() =>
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

        public void RebuildCard(CardState card) => CardOf(card)?.RefreshAfterExternalChange();

        internal void ResetCard(CardState card) => CardOf(card)?.ShowNewScreen();

        public void RemoveCard(CardState card)
        {
            var handler = CardOf(card);
            if (handler == null)
            {
                return;
            }

            _cardsByModel.Remove(card);
            handler.Rebuilt -= OnCardRebuilt;
            handler.View.transform.DOKill();
            var view = handler.View;
            _dismissingViews.Add(view);
            view.DismissAndDestroy(() => OnViewDismissed(view));
        }

        public void SetFocus() => UpdateCardFocus();

        public void SetFooterVisible(bool visible)
        {
            if (_footerBackground != null)
            {
                _footerBackground.gameObject.SetActive(visible);
            }
        }

        public void SetMeterLevels(MeterLevel[] levels)
        {
            foreach (var level in levels)
            {
                foreach (var handler in _cardsByModel.Values)
                {
                    handler.View.SetMeterLevel(level.Mic, level.Level);
                }
            }
        }

        private Tween SlideOut()
        {
            UpdateActivityFeedback();
            var slide = DOTween.Sequence()
                .AppendInterval(SLIDE_SECONDS)
                .SetUpdate(true)
                .SetLink(gameObject);
            foreach (var card in _cardsByModel.Values)
            {
                slide.Insert(0f, card.View.SlideOut());
            }

            foreach (var slot in _joinSlots.All)
            {
                slide.Insert(0f, CardMotion.SlideOffScreen(slot.Card));
            }

            return slide;
        }

        private List<CardHandler> CreateMissingCards(List<SeatFrame> frames, SeatArrangement arrangement)
        {
            var arrived = new List<CardHandler>();
            foreach (var assignment in arrangement.Assignments)
            {
                if (_cardsByModel.ContainsKey(assignment.Card))
                {
                    continue;
                }

                var card = CreateCard(
                    seatIndex: assignment.SeatIndex,
                    model: assignment.Card,
                    frame: frames[assignment.SeatIndex]);
                arrived.Add(card);
            }

            return arrived;
        }

        private CardHandler CreateCard(int seatIndex, CardState model, SeatFrame frame)
        {
            CreateCardPresenter(seatIndex, model, frame);
            return _cardsByModel[model];
        }

        public CardPresenter CreateCardPresenter(int seatIndex, CardState model, SeatFrame frame)
        {
            var view = Instantiate(_cardPrefab, transform);
            var root = (RectTransform) view.transform;
            var replacedSlot = _joinSlots.FindInSeat(seatIndex);
            if (replacedSlot != null)
            {
                root.anchoredPosition = replacedSlot.Root.anchoredPosition;
                root.sizeDelta = replacedSlot.Root.sizeDelta;
                _joinSlots.DestroySlot(replacedSlot);
            }
            else
            {
                frame.PlaceOn(root);
            }

            var card = new CardHandler(
                session: _session,
                model: model,
                view: view,
                stripPresenter: this);
            view.RowActionRequested += OnRowActionRequested;
            card.ShowNewScreen();
            card.Rebuilt += OnCardRebuilt;
            _cardsByModel[model] = card;
            return view;
        }

        private void OnBorderColorsChanged()
        {
            if (_session != null)
            {
                UpdateCardFocus();
            }
        }

        private void UpdateCardFocus()
        {
            var highlighted = PlayerContainer.HasConnectedKeyboardProfile() ? null : _session.FocusedCard;
            foreach (var card in _cardsByModel.Values)
            {
                var model = card.Model;
                bool focused = _session.IsEverywhere || model == highlighted;

                Color playerColor = model.IsJoining
                    ? ProfileBorderColors.DefaultColor
                    : ProfileBorderColors.ForProfile(model.Player.Profile.Id);

                card.View.SetBorder(
                    playerColor: playerColor,
                    focused: focused);
            }
        }

        private bool RemoveUnseatedCards(SeatArrangement arrangement)
        {
            var seated = new HashSet<CardState>();
            foreach (var assignment in arrangement.Assignments)
            {
                seated.Add(assignment.Card);
            }
            var unseated = new List<CardState>();
            foreach (var card in _cardsByModel.Values)
            {
                if (!seated.Contains(card.Model))
                {
                    unseated.Add(card.Model);
                }
            }

            foreach (var card in unseated)
            {
                RemoveCard(card);
            }

            return unseated.Count > 0;
        }

        private void OnViewDismissed(CardPresenter view)
        {
            _dismissingViews.Remove(view);
            UpdateSortingOrder();
        }

        private void ShiftToSeats(
            SeatArrangement arrangement,
            List<JoinSlot> newSlots,
            List<SeatFrame> frames)
        {
            var timing = arrangement.Timing;
            for (int seatIndex = 0; seatIndex < frames.Count; seatIndex++)
            {
                var seatRoot = SeatRoot(seatIndex);
                Shift(seatRoot, frames[seatIndex], timing.ShiftDelay);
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

        private void Refit()
        {
            if (_lastArrangement == null)
            {
                return;
            }

            var frames = SeatLayout.Measure(_lastArrangement.Value, ((RectTransform) transform).rect.width);
            for (int i = 0; i < frames.Count; i++)
            {
                var root = SeatRoot(i);
                root.DOKill();
                frames[i].PlaceOn(root);
            }

            foreach (var card in _cardsByModel.Values)
            {
                card.FitRows();
            }
        }

        private RectTransform SeatRoot(int seatIndex)
        {
            CardState model = null;
            if (_lastArrangement.HasValue)
            {
                foreach (var assignment in _lastArrangement.Value.Assignments)
                {
                    if (assignment.SeatIndex == seatIndex)
                    {
                        model = assignment.Card;
                    }
                }
            }
            if (model != null)
            {
                return (RectTransform) _cardsByModel[model].View.transform;
            }

            var joinSlot = _joinSlots.FindInSeat(seatIndex);
            Debug.Assert(joinSlot != null, "Every empty seat must have a join slot before the strip shifts.");
            return joinSlot.Root;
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

        private void OnCardRebuilt() => UpdateSortingOrder();

        private void RaiseArrivedCards(List<CardHandler> arrivedCards, SeatChange change)
        {
            foreach (var card in arrivedCards)
            {
                if (change == SeatChange.Joined)
                {
                    float cardHeight = _joinSlotTemplate.Card.rect.height;
                    card.View.AnimateFromTopEdge(cardHeight);
                }
                else
                {
                    bool arrivesFromBelowScreen = !_session.IsEverywhere || change == SeatChange.Added;
                    if (arrivesFromBelowScreen)
                    {
                        card.View.RiseFromBelowScreen();
                    }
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
