using System.Collections.Generic;
using DG.Tweening;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using YARG.Core.Game;
using YARG.Localization;
using YARG.Menu.MusicLibrary;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// The band strip's views: one card per seated player, a join slot per empty seat, and the in-use profile
    /// picker. Follows <see cref="OvershellSession"/> and slides cards when players join, leave, or move.
    /// Each seat's card or join slot sits at the strip child index equal to its seat index; cards that are
    /// sliding away sit after them so they never shift a seat's index.
    /// </summary>
    internal sealed class OvershellStrip
    {
        private const float MAX_CARD_WIDTH = 460f;
        private const int OPEN_CARD_SORTING_ORDER = 107;

        /// <summary>
        /// One empty "press to join" seat: the layout slot that holds the seat, and the card inside it that
        /// slides and shows the join prompt.
        /// </summary>
        private sealed class JoinSlot
        {
            public readonly LayoutElement Layout;
            public readonly RectTransform Card;
            public readonly TextMeshProUGUI Label;

            public JoinSlot(LayoutElement layout, RectTransform card, TextMeshProUGUI label)
            {
                Layout = layout;
                Card = card;
                Label = label;
            }

            public int SiblingIndex => Layout.transform.GetSiblingIndex();
        }

        /// <summary>
        /// The in-use profile picker card, shown inside the join slot that was clicked.
        /// </summary>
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

        /// <summary>
        /// When cards start sliding to their new places, and when new join slots rise, after a layout change.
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

        private readonly OvershellSession _session;
        private readonly RectTransform _strip;
        private readonly CardView _cardPrefab;
        private readonly LayoutElement _joinSlotTemplate;
        private readonly RectTransform _joinCard;
        private readonly HorizontalLayoutGroup _layout;
        private readonly Canvas _canvas;
        private readonly int _baseSortingOrder;
        private readonly Dictionary<CardModel, CardController> _cardsByModel = new();
        private readonly List<JoinSlot> _joinSlots = new();
        private readonly List<CardView> _dismissingViews = new();
        private readonly StripAnimator _animator = new();

        private ProfilePicker _picker;
        private DifficultyRing _ringTemplate;
        private float _fittedStripHeight;
        private float _fittedStripWidth;

        private float MaxCardHeight => _strip.rect.height;

        public bool HasCards => _cardsByModel.Count > 0;

        public OvershellStrip(OvershellSession session, RectTransform strip, CardView cardPrefab,
            LayoutElement joinSlotTemplate, RectTransform joinCard)
        {
            _session = session;
            _strip = strip;
            _cardPrefab = cardPrefab;
            _joinSlotTemplate = joinSlotTemplate;
            _joinCard = joinCard;
            _layout = strip.GetComponent<HorizontalLayoutGroup>();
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

        public void SetVisible(bool visible)
        {
            _strip.gameObject.SetActive(visible);
        }

        public void Clear()
        {
            _animator.KillAll();
            ResizeJoinSlots(0);

            foreach (var card in _cardsByModel.Values)
            {
                Object.Destroy(card.View.gameObject);
            }

            _cardsByModel.Clear();
            if (_picker != null)
            {
                Object.Destroy(_picker.Card.View.gameObject);
                _picker = null;
            }

            _strip.gameObject.SetActive(false);
        }

        public CardController CardOf(CardModel model)
        {
            if (model == null)
            {
                return null;
            }

            _cardsByModel.TryGetValue(model, out var card);
            return card;
        }

        public void Sync(SeatingChange change)
        {
            DismissClosedProfilePicker();

            bool isLayoutChange = change != SeatingChange.None;
            if (isLayoutChange)
            {
                CaptureSnapshots();
            }

            var arrivedCards = CreateMissingCards();
            MatchJoinSlotsToEmptySeats();
            OrderStripToSeats();
            FitWidthsToStrip();
            UpdateJoinSlotLabels();
            UpdateCardFocus();
            bool removedAnyCard = RemoveUnseatedCards();

            bool seatingChanged = isLayoutChange || removedAnyCard;
            if (seatingChanged)
            {
                var timing = ShiftTimingFor(change, removedAnyCard);
                ShiftCards(timing);
                RefreshProfilePickers();
            }

            RaiseArrivedCards(arrivedCards, change);
        }

        public void Tick()
        {
            RefitWidthIfChanged();
            RefitHeightIfChanged();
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
                SlideOutJoinSlot(slot);
            }
        }

        private void DismissClosedProfilePicker()
        {
            bool isPickerClosed = _picker != null && _session.ProfilePickerCard == null;
            if (!isPickerClosed)
            {
                return;
            }

            _picker.Card.View.DismissAndDestroy();
            _picker = null;
        }

        private void CaptureSnapshots()
        {
            _animator.ClearSnapshots();
            foreach (var card in _cardsByModel.Values)
            {
                _animator.Capture(card.View.Card);
            }

            foreach (var slot in _joinSlots)
            {
                _animator.Capture(slot.Card);
            }
        }

        private List<CardController> CreateMissingCards()
        {
            var arrivedCards = new List<CardController>();
            var seats = _session.Seats;
            for (int seatIndex = 0; seatIndex < seats.Count; seatIndex++)
            {
                var model = seats[seatIndex];
                if (model == null || _cardsByModel.ContainsKey(model))
                {
                    continue;
                }

                var view = Object.Instantiate(_cardPrefab, _strip);
                var card = new CardController(_session, model, view, () => MaxCardHeight, _ringTemplate);
                _cardsByModel[model] = card;
                ReplaceJoinSlotAt(card, seatIndex);
                card.Rebuild();
                arrivedCards.Add(card);
            }

            return arrivedCards;
        }

        private void ReplaceJoinSlotAt(CardController card, int seatIndex)
        {
            var replacedSlot = _joinSlots.Find(slot => slot.SiblingIndex == seatIndex);
            if (replacedSlot == null)
            {
                return;
            }

            card.View.transform.SetSiblingIndex(seatIndex);
            _animator.RemapSnapshot(replacedSlot.Card, card.View.Card);
            DestroyJoinSlot(replacedSlot);
        }

        private void MatchJoinSlotsToEmptySeats()
        {
            var emptySeatIndices = FindEmptySeatIndices();
            ResizeJoinSlots(emptySeatIndices.Count);
            KeepJoinSlotsOnTheirSeats(emptySeatIndices);
        }

        private List<int> FindEmptySeatIndices()
        {
            var emptySeatIndices = new List<int>();
            var seats = _session.Seats;
            for (int seatIndex = 0; seatIndex < seats.Count; seatIndex++)
            {
                if (seats[seatIndex] == null)
                {
                    emptySeatIndices.Add(seatIndex);
                }
            }

            return emptySeatIndices;
        }

        private void KeepJoinSlotsOnTheirSeats(List<int> emptySeatIndices)
        {
            var displacedSlots = new Queue<JoinSlot>(
                _joinSlots.FindAll(slot => !emptySeatIndices.Contains(slot.SiblingIndex)));

            var slotsInSeatOrder = new List<JoinSlot>(emptySeatIndices.Count);
            foreach (int seatIndex in emptySeatIndices)
            {
                var slotAlreadyHere = _joinSlots.Find(slot => slot.SiblingIndex == seatIndex);
                slotsInSeatOrder.Add(slotAlreadyHere ?? displacedSlots.Dequeue());
            }

            _joinSlots.Clear();
            _joinSlots.AddRange(slotsInSeatOrder);
        }

        private void OrderStripToSeats()
        {
            var joinSlotsInSeatOrder = new Queue<JoinSlot>(_joinSlots);
            var seats = _session.Seats;
            for (int seatIndex = 0; seatIndex < seats.Count; seatIndex++)
            {
                var model = seats[seatIndex];
                var seatView = model == null
                    ? joinSlotsInSeatOrder.Dequeue().Layout.transform
                    : _cardsByModel[model].View.transform;
                seatView.SetSiblingIndex(seatIndex);
            }
        }

        private void FitWidthsToStrip()
        {
            _fittedStripWidth = _strip.rect.width;
            float cardWidth = CardWidth();

            ApplyJoinSlotWidths(cardWidth);
            if (_picker != null)
            {
                _picker.Card.View.SetWidth(cardWidth);
            }

            ApplyCardWidths(cardWidth);
        }

        private void ApplyJoinSlotWidths(float cardWidth)
        {
            foreach (var slot in _joinSlots)
            {
                if (!Mathf.Approximately(slot.Layout.preferredWidth, cardWidth))
                {
                    slot.Layout.preferredWidth = cardWidth;
                    slot.Card.sizeDelta = new Vector2(cardWidth, slot.Card.sizeDelta.y);
                }
            }
        }

        private void ApplyCardWidths(float cardWidth)
        {
            foreach (var card in _cardsByModel.Values)
            {
                card.View.SetWidth(cardWidth);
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
            var highlightedModel = PlayerContainer.HasConnectedKeyboardProfile() ? null : _session.FocusedCard;
            foreach (var card in _cardsByModel.Values)
            {
                card.View.SetFocused(_session.IsEverywhere || card.Model == highlightedModel);
            }
        }

        private float CardWidth()
        {
            int seatCount = _session.Seats.Count;
            float spacing = _layout != null ? _layout.spacing : 0f;
            float availableWidth = _strip.rect.width - spacing * (seatCount - 1);
            return Mathf.Min(MAX_CARD_WIDTH, availableWidth / seatCount);
        }

        private bool RemoveUnseatedCards()
        {
            var seated = new HashSet<CardModel>(_session.Seats);
            var unseatedCards = new List<CardController>();
            foreach (var card in _cardsByModel.Values)
            {
                if (!seated.Contains(card.Model))
                {
                    unseatedCards.Add(card);
                }
            }

            foreach (var card in unseatedCards)
            {
                _cardsByModel.Remove(card.Model);
                _animator.Kill(card.View.Card);
                card.View.DismissAndDestroy();
                _dismissingViews.Add(card.View);
            }

            return unseatedCards.Count > 0;
        }

        private static ShiftTiming ShiftTimingFor(SeatingChange change, bool removedAnyCard)
        {
            const float SLIDE = StripAnimator.SLIDE_SECONDS;
            if (removedAnyCard)
            {
                return new ShiftTiming(SLIDE, SLIDE);
            }

            return change switch
            {
                SeatingChange.Joined         => new ShiftTiming(SLIDE, SLIDE * 2f),
                SeatingChange.Left           => new ShiftTiming(SLIDE, SLIDE),
                SeatingChange.ProfileChanged => new ShiftTiming(0f, SLIDE),
                _                            => new ShiftTiming(0f, null),
            };
        }

        private void ShiftCards(ShiftTiming timing)
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(_strip);

            foreach (var card in _cardsByModel.Values)
            {
                _animator.Shift(card.View.Card, timing.ShiftDelaySeconds);
            }

            foreach (var slot in _joinSlots)
            {
                _animator.ShiftOrRise(slot.Card, timing.ShiftDelaySeconds, timing.RiseDelaySeconds);
            }
        }

        private void RefreshProfilePickers()
        {
            if (_picker != null)
            {
                _picker.Card.Rebuild();
            }

            foreach (var card in _cardsByModel.Values)
            {
                var screen = card.Model.Screen;
                bool isProfilePicker = screen == CardScreen.ProfilePicker || screen == CardScreen.BotPicker;
                if (isProfilePicker)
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

            bool appearsInPlace = change != SeatingChange.Added && _session.IsEverywhere;
            if (appearsInPlace)
            {
                return;
            }

            foreach (var card in arrivedCards)
            {
                card.View.RiseFrom(-StripAnimator.SLIDE_DISTANCE);
            }
        }

        private void RiseFromJoinCard(CardView view)
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(view.Card);
            float offset = _joinCard.rect.height - view.Card.rect.height;
            view.RiseFrom(offset);
        }

        private static void SlideOutJoinSlot(JoinSlot slot)
        {
            slot.Card.DOAnchorPosY(-StripAnimator.SLIDE_DISTANCE, StripAnimator.SLIDE_SECONDS)
                .SetEase(Ease.InCubic)
                .SetUpdate(true)
                .SetLink(slot.Card.gameObject);
        }

        private void ResizeJoinSlots(int joinSlotCount)
        {
            while (_joinSlots.Count > joinSlotCount)
            {
                DestroyJoinSlot(_joinSlots[_joinSlots.Count - 1]);
            }

            while (_joinSlots.Count < joinSlotCount)
            {
                CreateJoinSlot();
            }
        }

        private void CreateJoinSlot()
        {
            var layout = Object.Instantiate(_joinSlotTemplate, _strip);
            layout.preferredWidth = -1f;

            var card = (RectTransform) layout.transform.GetChild(0);
            card.anchoredPosition = Vector2.zero;
            foreach (var graphic in card.GetComponentsInChildren<Graphic>())
            {
                graphic.raycastTarget = true;
            }

            var label = layout.GetComponentInChildren<TextMeshProUGUI>(true);
            var slot = new JoinSlot(layout, card, label);
            var relay = card.gameObject.AddComponent<PointerClickRelay>();
            relay.Clicked += eventData => OnJoinSlotClicked(slot, eventData);
            layout.gameObject.SetActive(true);

            _joinSlots.Add(slot);
        }

        private void DestroyJoinSlot(JoinSlot slot)
        {
            _joinSlots.Remove(slot);
            _animator.Kill(slot.Card);

            var slotObject = slot.Layout.gameObject;
            slotObject.SetActive(false);
            slotObject.transform.SetParent(null, false);
            Object.Destroy(slotObject);
        }

        private void OnJoinSlotClicked(JoinSlot slot, PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || !_joinSlots.Contains(slot))
            {
                return;
            }

            bool joined = _session.TryStartJoinWithoutDevice(slot.SiblingIndex, out bool needsProfilePicker);
            if (!joined && needsProfilePicker)
            {
                ShowProfilePicker(slot);
            }
        }

        private void ShowProfilePicker(JoinSlot slot)
        {
            var view = Object.Instantiate(_cardPrefab, slot.Layout.transform);
            StretchToFillParent((RectTransform) view.transform);

            var card = new CardController(_session, _session.ProfilePickerCard, view, () => MaxCardHeight,
                chooseProfile: ChooseProfileForPickerSlot, leave: _session.CloseProfilePicker);
            view.SetWidth(slot.Layout.preferredWidth);
            card.Rebuild();
            _picker = new ProfilePicker(card, slot);

            RiseFromJoinCard(view);
        }

        private static void StretchToFillParent(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;
        }

        private void ChooseProfileForPickerSlot(YargProfile profile)
        {
            bool isPickerSeatStillEmpty = _picker != null && _joinSlots.Contains(_picker.Slot);
            if (!isPickerSeatStillEmpty)
            {
                _session.CloseProfilePicker();
                return;
            }

            _session.TryJoinWithChosenProfile(_picker.Slot.SiblingIndex, profile);
        }

        private void RefitWidthIfChanged()
        {
            if (Mathf.Approximately(_strip.rect.width, _fittedStripWidth))
            {
                return;
            }

            _animator.CompleteAll();
            FitWidthsToStrip();
        }

        private void RefitHeightIfChanged()
        {
            float stripHeight = _strip.rect.height;
            if (Mathf.Approximately(stripHeight, _fittedStripHeight))
            {
                return;
            }

            _fittedStripHeight = stripHeight;
            foreach (var card in _cardsByModel.Values)
            {
                card.FitRows();
            }

            if (_picker != null)
            {
                _picker.Card.FitRows();
            }
        }

        private void UpdateSortingOrder()
        {
            if (_canvas == null)
            {
                return;
            }

            bool isCardOpen = _picker != null || IsAnyCardDismissing() || IsAnyCardExpandedOrCollapsing();
            bool raisesAboveMenus = _session.IsEverywhere && isCardOpen;
            _canvas.sortingOrder = raisesAboveMenus ? OPEN_CARD_SORTING_ORDER : _baseSortingOrder;
        }

        private bool IsAnyCardDismissing()
        {
            _dismissingViews.RemoveAll(view => view == null);
            return _dismissingViews.Count > 0;
        }

        private bool IsAnyCardExpandedOrCollapsing()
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
