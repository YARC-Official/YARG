using System;
using System.Collections.Generic;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using YARG.Core.Game;
using YARG.Localization;
using YARG.Menu.MusicLibrary;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Owns the band strip's card views, empty join slots, inline profile picker, and seat-shift animations.
    /// </summary>
    internal sealed class OvershellStrip
    {
        internal const float SLIDE_DISTANCE = 900f;
        internal const float SLIDE_SECONDS = 0.3f;

        private const float MAX_CARD_WIDTH = 460f;
        private const float CARD_SPACING = 8f;
        private const int OPEN_CARD_SORTING_ORDER = 107;
        private const float SETTLE_TOLERANCE = 0.5f;

        private sealed class JoinSlot
        {
            public readonly RectTransform Root;
            public readonly RectTransform Card;
            public readonly TextMeshProUGUI Label;
            public int Seat;

            public JoinSlot(RectTransform root, RectTransform card, TextMeshProUGUI label, int seat)
            {
                Root = root;
                Card = card;
                Label = label;
                Seat = seat;
            }
        }

        private sealed class ProfilePicker
        {
            public readonly CardController Card;
            public readonly JoinSlot Slot;

            public ProfilePicker(CardController card, JoinSlot slot)
            {
                Card = card;
                Slot = slot;
            }
        }

        private readonly OvershellSession _session;
        private readonly RectTransform _strip;
        private readonly CardView _cardPrefab;
        private readonly RectTransform _joinCard;
        private readonly Canvas _canvas;
        private readonly int _baseSortingOrder;
        private readonly Dictionary<CardModel, CardController> _cardsByModel = new();
        private readonly List<JoinSlot> _joinSlots = new();
        private readonly List<CardView> _dismissingViews = new();
        private readonly Dictionary<RectTransform, Sequence> _shifts = new();

        private ProfilePicker _picker;
        private DifficultyRing _ringTemplate;
        private float _fittedStripHeight;
        private float _fittedStripWidth;

        public bool HasCards => _cardsByModel.Count > 0;
        private float MaxCardHeight => _strip.rect.height;
        private RectTransform JoinSlotTemplate => (RectTransform) _joinCard.parent;

        private float CardWidth
        {
            get
            {
                int seatCount = _session.Seats.Count;
                float available = _strip.rect.width - CARD_SPACING * (seatCount - 1);
                return Mathf.Min(MAX_CARD_WIDTH, available / seatCount);
            }
        }

        public OvershellStrip(OvershellSession session, RectTransform strip, CardView cardPrefab, RectTransform joinCard)
        {
            _session = session;
            _strip = strip;
            _cardPrefab = cardPrefab;
            _joinCard = joinCard;
            if (strip.TryGetComponent(out _canvas))
            {
                _baseSortingOrder = _canvas.sortingOrder;
            }
        }

        public void Show(DifficultyRing ringTemplate)
        {
            _ringTemplate = ringTemplate;
            _strip.gameObject.SetActive(true);
        }

        public void SetVisible(bool visible) => _strip.gameObject.SetActive(visible);

        public void Clear()
        {
            foreach (var shift in _shifts.Values)
            {
                shift.Kill();
            }

            _shifts.Clear();
            while (_joinSlots.Count > 0)
            {
                DestroyJoinSlot(_joinSlots[0]);
            }

            foreach (var card in _cardsByModel.Values)
            {
                UnityEngine.Object.Destroy(card.View.gameObject);
            }

            _cardsByModel.Clear();
            if (_picker != null)
            {
                UnityEngine.Object.Destroy(_picker.Card.View.gameObject);
                _picker = null;
            }

            _strip.gameObject.SetActive(false);
        }

        public CardController CardOf(CardModel model)
        {
            return model != null && _cardsByModel.TryGetValue(model, out var card) ? card : null;
        }

        public void Sync(SeatingChange change)
        {
            if (_picker != null && _session.ProfilePickerCard == null)
            {
                _picker.Card.View.DismissAndDestroy();
                _picker = null;
            }

            var arrivedCards = CreateMissingCards();
            var newSlots = AssignJoinSlots();
            FitCardsToStrip();
            UpdateJoinSlotLabels();
            UpdateCardFocus();
            bool removedAnyCard = RemoveUnseatedCards();

            if (change != SeatingChange.None || removedAnyCard)
            {
                ShiftToSeats(change, removedAnyCard, newSlots);
                RefreshProfilePickers();
            }

            RaiseArrivedCards(arrivedCards, change);
        }

        public void Tick()
        {
            if (!Mathf.Approximately(_strip.rect.width, _fittedStripWidth))
            {
                SnapToSeats();
            }

            float stripHeight = _strip.rect.height;
            if (!Mathf.Approximately(stripHeight, _fittedStripHeight))
            {
                _fittedStripHeight = stripHeight;
                foreach (var card in _cardsByModel.Values)
                {
                    card.FitRows();
                }

                _picker?.Card.FitRows();
            }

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
            float width = CardWidth;
            for (int i = 0; i < seats.Count; i++)
            {
                var model = seats[i];
                if (model == null || _cardsByModel.ContainsKey(model))
                {
                    continue;
                }

                var view = UnityEngine.Object.Instantiate(_cardPrefab, _strip);
                var root = (RectTransform) view.transform;
                var replacedSlot = _joinSlots.Find(slot => slot.Seat == i);
                if (replacedSlot != null)
                {
                    root.anchoredPosition = replacedSlot.Root.anchoredPosition;
                    root.sizeDelta = replacedSlot.Root.sizeDelta;
                    DestroyJoinSlot(replacedSlot);
                }
                else
                {
                    Place(root, i, width);
                }

                var card = new CardController(_session, model, view, () => MaxCardHeight, _ringTemplate);
                _cardsByModel[model] = card;
                view.SetWidth(width);
                card.Rebuild();
                arrived.Add(card);
            }

            return arrived;
        }

        private List<JoinSlot> AssignJoinSlots()
        {
            var seats = _session.Seats;
            var displaced = new Queue<JoinSlot>(
                _joinSlots.FindAll(slot => slot.Seat >= seats.Count || seats[slot.Seat] != null));
            var newSlots = new List<JoinSlot>();
            float width = CardWidth;

            for (int i = 0; i < seats.Count; i++)
            {
                if (seats[i] != null || _joinSlots.Exists(slot => slot.Seat == i))
                {
                    continue;
                }

                if (displaced.Count > 0)
                {
                    displaced.Dequeue().Seat = i;
                    continue;
                }

                var created = CreateJoinSlot(i);
                Place(created.Root, i, width);
                newSlots.Add(created);
            }

            while (displaced.Count > 0)
            {
                DestroyJoinSlot(displaced.Dequeue());
            }

            return newSlots;
        }

        private void FitCardsToStrip()
        {
            _fittedStripWidth = _strip.rect.width;
            float width = CardWidth;
            _picker?.Card.View.SetWidth(width);
            foreach (var card in _cardsByModel.Values)
            {
                card.View.SetWidth(width);
            }
        }

        private void UpdateJoinSlotLabels()
        {
            string joinText = _session.IsFull
                ? Localize.KeyFormat("Menu.DifficultySelect.Band.Full", OvershellSession.MAX_PLAYERS)
                : Localize.Key("Menu.DifficultySelect.Band.JoinPrompt");

            foreach (var slot in _joinSlots)
            {
                slot.Label.text = joinText;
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
                StopShift((RectTransform) card.View.transform);
                card.View.DismissAndDestroy();
                _dismissingViews.Add(card.View);
            }

            return unseated.Count > 0;
        }

        private void ShiftToSeats(SeatingChange change, bool removedAnyCard, List<JoinSlot> newSlots)
        {
            float shiftDelay = removedAnyCard || change is SeatingChange.Joined or SeatingChange.Left
                ? SLIDE_SECONDS
                : 0f;
            float? riseDelay = removedAnyCard ? SLIDE_SECONDS : change switch
            {
                SeatingChange.Joined         => SLIDE_SECONDS * 2f,
                SeatingChange.Left           => SLIDE_SECONDS,
                SeatingChange.ProfileChanged => SLIDE_SECONDS,
                _                            => null,
            };

            float width = CardWidth;
            for (int i = 0; i < _session.Seats.Count; i++)
            {
                Shift(SeatRoot(i), i, width, shiftDelay);
            }

            if (riseDelay is not { } delay)
            {
                return;
            }

            foreach (var slot in newSlots)
            {
                slot.Card.anchoredPosition = new Vector2(0f, -SLIDE_DISTANCE);
                slot.Card.DOAnchorPosY(0f, SLIDE_SECONDS)
                    .SetDelay(delay)
                    .SetEase(Ease.OutCubic)
                    .SetUpdate(true)
                    .SetLink(slot.Card.gameObject);
            }
        }

        private void SnapToSeats()
        {
            foreach (var shift in _shifts.Values)
            {
                shift.Kill();
            }

            _shifts.Clear();
            float width = CardWidth;
            for (int i = 0; i < _session.Seats.Count; i++)
            {
                Place(SeatRoot(i), i, width);
            }

            FitCardsToStrip();
        }

        private RectTransform SeatRoot(int seat)
        {
            var model = _session.Seats[seat];
            return model == null
                ? _joinSlots.Find(slot => slot.Seat == seat).Root
                : (RectTransform) _cardsByModel[model].View.transform;
        }

        private float SeatX(int seat, float width)
        {
            float centerOffset = seat - (_session.Seats.Count - 1) / 2f;
            return centerOffset * (width + CARD_SPACING);
        }

        private void Place(RectTransform root, int seat, float width)
        {
            root.anchoredPosition = new Vector2(SeatX(seat, width), root.anchoredPosition.y);
            root.sizeDelta = new Vector2(width, root.sizeDelta.y);
        }

        private void Shift(RectTransform root, int seat, float width, float delaySeconds)
        {
            StopShift(root);

            float x = SeatX(seat, width);
            bool moves = Mathf.Abs(root.anchoredPosition.x - x) >= SETTLE_TOLERANCE;
            bool resizes = Mathf.Abs(root.sizeDelta.x - width) >= SETTLE_TOLERANCE;
            if (!moves && !resizes)
            {
                Place(root, seat, width);
                return;
            }

            _shifts[root] = DOTween.Sequence()
                .SetDelay(delaySeconds)
                .Join(root.DOAnchorPosX(x, SLIDE_SECONDS).SetEase(Ease.OutCubic))
                .Join(root.DOSizeDelta(new Vector2(width, root.sizeDelta.y), SLIDE_SECONDS).SetEase(Ease.OutCubic))
                .SetUpdate(true)
                .SetLink(root.gameObject);
        }

        private void RefreshProfilePickers()
        {
            _picker?.Card.Rebuild();
            foreach (var card in _cardsByModel.Values)
            {
                if (card.Model.Screen is CardScreen.ProfilePicker or CardScreen.BotPicker)
                {
                    card.Rebuild();
                }
            }
        }

        private void RaiseArrivedCards(List<CardController> arrivedCards, SeatingChange change)
        {
            if (change == SeatingChange.Joined)
            {
                foreach (var card in arrivedCards)
                {
                    RiseFromJoinCard(card.View);
                }

                return;
            }

            if (change != SeatingChange.Added && _session.IsEverywhere)
            {
                return;
            }

            foreach (var card in arrivedCards)
            {
                card.View.RiseFrom(-SLIDE_DISTANCE);
            }
        }

        private void RiseFromJoinCard(CardView view)
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(view.Card);
            view.RiseFrom(_joinCard.rect.height - view.Card.rect.height);
        }

        private JoinSlot CreateJoinSlot(int seat)
        {
            var root = UnityEngine.Object.Instantiate(JoinSlotTemplate, _strip);
            var card = (RectTransform) root.GetChild(0);
            var slot = new JoinSlot(root, card, root.GetComponentInChildren<TextMeshProUGUI>(true), seat);
            card.GetComponent<Button>().onClick.AddListener(() => OnJoinSlotClicked(slot));
            root.gameObject.SetActive(true);
            _joinSlots.Add(slot);
            return slot;
        }

        private void DestroyJoinSlot(JoinSlot slot)
        {
            _joinSlots.Remove(slot);
            StopShift(slot.Root);
            UnityEngine.Object.Destroy(slot.Root.gameObject);
        }

        private void OnJoinSlotClicked(JoinSlot slot)
        {
            if (!_joinSlots.Contains(slot))
            {
                return;
            }

            if (!_session.TryStartJoinWithoutDevice(slot.Seat, out bool needsProfilePicker) && needsProfilePicker)
            {
                var view = UnityEngine.Object.Instantiate(_cardPrefab, slot.Root);
                var rect = (RectTransform) view.transform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = Vector2.zero;
                rect.offsetMax = Vector2.zero;

                var card = new CardController(_session, _session.ProfilePickerCard, view, () => MaxCardHeight,
                    chooseProfile: ChooseProfileForPickerSlot, leave: _session.CloseProfilePicker);
                view.SetWidth(CardWidth);
                card.Rebuild();
                _picker = new ProfilePicker(card, slot);
                RiseFromJoinCard(view);
            }
        }

        private void ChooseProfileForPickerSlot(YargProfile profile)
        {
            if (_picker == null || !_joinSlots.Contains(_picker.Slot))
            {
                _session.CloseProfilePicker();
                return;
            }

            _session.TryJoinWithChosenProfile(_picker.Slot.Seat, profile);
        }

        private void UpdateSortingOrder()
        {
            if (_canvas == null)
            {
                return;
            }

            _dismissingViews.RemoveAll(view => view == null);
            bool anyCardOpen = _picker != null || _dismissingViews.Count > 0;
            if (!anyCardOpen)
            {
                foreach (var card in _cardsByModel.Values)
                {
                    if (card.Model.IsExpanded || card.View.IsCollapsing)
                    {
                        anyCardOpen = true;
                        break;
                    }
                }
            }

            _canvas.sortingOrder = _session.IsEverywhere && anyCardOpen ? OPEN_CARD_SORTING_ORDER : _baseSortingOrder;
        }

        private void StopShift(RectTransform root)
        {
            if (_shifts.Remove(root, out var running))
            {
                running.Kill();
            }
        }
    }
}
