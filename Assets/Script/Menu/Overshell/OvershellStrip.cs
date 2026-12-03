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
    /// The band strip's views: one card per seated column, a join slot per empty seat, and the in-use profile
    /// picker. Follows <see cref="OvershellSession"/> and slides cards when players join, leave, or move.
    /// </summary>
    internal sealed class OvershellStrip
    {
        private const float MAX_COLUMN_WIDTH = 460f;
        private const int OPEN_CARD_SORTING_ORDER = 107;

        /// <summary>
        /// One empty "press to join" seat: the layout slot that holds the seat, and the card inside it that
        /// slides and shows the join prompt.
        /// </summary>
        private sealed class JoinSlot
        {
            public readonly LayoutElement Slot;
            public readonly RectTransform Card;
            public readonly TextMeshProUGUI Label;

            public JoinSlot(LayoutElement slot, RectTransform card, TextMeshProUGUI label)
            {
                Slot = slot;
                Card = card;
                Label = label;
            }

            public int SiblingIndex => Slot.transform.GetSiblingIndex();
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
        private readonly OvershellColumn _columnPrefab;
        private readonly LayoutElement _joinSlotTemplate;
        private readonly RectTransform _joinCard;
        private readonly HorizontalLayoutGroup _layout;
        private readonly Canvas _canvas;
        private readonly int _sortingOrder;
        private readonly Dictionary<OvershellColumnModel, CardController> _cardsByModel = new();
        private readonly List<JoinSlot> _joinSlots = new();
        private readonly List<OvershellColumn> _dismissingViews = new();
        private readonly StripAnimator _animator = new();

        private ProfilePicker _picker;
        private DifficultyRing _ringTemplate;
        private float _fittedBandHeight;
        private float _fittedStripWidth;

        private float MaxCardHeight => _strip.rect.height;

        public bool HasCards => _cardsByModel.Count > 0;

        public OvershellStrip(OvershellSession session, RectTransform strip, OvershellColumn columnPrefab,
            LayoutElement joinSlotTemplate, RectTransform joinCard)
        {
            _session = session;
            _strip = strip;
            _columnPrefab = columnPrefab;
            _joinSlotTemplate = joinSlotTemplate;
            _joinCard = joinCard;
            _layout = strip.GetComponent<HorizontalLayoutGroup>();
            if (strip.TryGetComponent(out _canvas))
            {
                _sortingOrder = _canvas.sortingOrder;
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

        public CardController CardOf(OvershellColumnModel model)
        {
            if (model == null)
            {
                return null;
            }

            _cardsByModel.TryGetValue(model, out var card);
            return card;
        }

        public void Sync(ColumnsChange change)
        {
            DismissClosedProfilePicker();

            bool isLayoutChange = change != ColumnsChange.None;
            if (isLayoutChange)
            {
                CaptureSnapshots();
            }

            var arrivedCards = CreateCardsForNewColumns();
            MatchJoinSlotsToEmptySeats();
            OrderStripToSeats();
            ApplyColumnWidths();
            bool removedAnyCard = RemoveUnseatedCards();

            bool needsShift = isLayoutChange || removedAnyCard;
            if (needsShift)
            {
                var timing = ShiftTimingFor(change, removedAnyCard);
                ShiftCards(timing);
                RefreshProfilePickers();
            }

            RaiseArrivedCards(arrivedCards, change);
        }

        public void Refit()
        {
            RefitOnStripResize();
            RefitOnBandResize();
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
                slot.Card.DOAnchorPosY(-StripAnimator.SLIDE_DISTANCE, StripAnimator.SLIDE_SECONDS)
                    .SetEase(Ease.InCubic)
                    .SetUpdate(true)
                    .SetLink(slot.Card.gameObject);
            }
        }

        private static ShiftTiming ShiftTimingFor(ColumnsChange change, bool removedAnyCard)
        {
            const float SLIDE = StripAnimator.SLIDE_SECONDS;
            if (removedAnyCard)
            {
                return new ShiftTiming(SLIDE, SLIDE);
            }

            return change switch
            {
                ColumnsChange.Joined         => new ShiftTiming(SLIDE, SLIDE * 2f),
                ColumnsChange.Left           => new ShiftTiming(SLIDE, SLIDE),
                ColumnsChange.ProfileChanged => new ShiftTiming(0f, SLIDE),
                _                            => new ShiftTiming(0f, null),
            };
        }

        private void DismissClosedProfilePicker()
        {
            bool isPickerClosed = _picker != null && _session.ProfilePickerColumn == null;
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

        private List<CardController> CreateCardsForNewColumns()
        {
            var arrivedCards = new List<CardController>();
            var seats = _session.Slots;
            for (int seat = 0; seat < seats.Count; seat++)
            {
                var model = seats[seat];
                if (model == null)
                {
                    continue;
                }

                if (_cardsByModel.ContainsKey(model))
                {
                    continue;
                }

                var view = Object.Instantiate(_columnPrefab, _strip);
                var card = new CardController(_session, model, view, () => MaxCardHeight, _ringTemplate);
                _cardsByModel[model] = card;
                TakeJoinSlotPlace(card, seat);
                card.Rebuild();
                arrivedCards.Add(card);
            }

            return arrivedCards;
        }

        private void TakeJoinSlotPlace(CardController card, int seat)
        {
            var replacedSlot = _joinSlots.Find(slot => slot.SiblingIndex == seat);
            if (replacedSlot == null)
            {
                return;
            }

            card.View.transform.SetSiblingIndex(seat);
            _animator.RemapSnapshot(replacedSlot.Card, card.View.Card);
            DestroyJoinSlot(replacedSlot);
        }

        private void MatchJoinSlotsToEmptySeats()
        {
            var emptySeats = new List<int>();
            var seats = _session.Slots;
            for (int seat = 0; seat < seats.Count; seat++)
            {
                if (seats[seat] == null)
                {
                    emptySeats.Add(seat);
                }
            }

            ResizeJoinSlots(emptySeats.Count);

            var matched = new JoinSlot[emptySeats.Count];
            var unmatched = new Queue<JoinSlot>();
            foreach (var slot in _joinSlots)
            {
                int seat = emptySeats.IndexOf(slot.SiblingIndex);
                if (seat >= 0)
                {
                    matched[seat] = slot;
                }
                else
                {
                    unmatched.Enqueue(slot);
                }
            }

            _joinSlots.Clear();
            foreach (var slot in matched)
            {
                _joinSlots.Add(slot ?? unmatched.Dequeue());
            }
        }

        private void OrderStripToSeats()
        {
            int joinSlotIndex = 0;
            foreach (var model in _session.Slots)
            {
                if (model == null)
                {
                    _joinSlots[joinSlotIndex].Slot.transform.SetAsLastSibling();
                    joinSlotIndex++;
                    continue;
                }

                if (_cardsByModel.TryGetValue(model, out var card))
                {
                    card.View.transform.SetAsLastSibling();
                }
            }
        }

        private void ApplyColumnWidths()
        {
            _fittedStripWidth = _strip.rect.width;
            float width = ColumnWidth();

            string joinText = Localize.Key("Menu.DifficultySelect.Band.JoinPrompt");
            if (_session.IsFull)
            {
                joinText = Localize.KeyFormat("Menu.DifficultySelect.Band.Full", OvershellSession.MAX_PLAYERS);
            }

            foreach (var slot in _joinSlots)
            {
                if (!Mathf.Approximately(slot.Slot.preferredWidth, width))
                {
                    slot.Slot.preferredWidth = width;
                    slot.Card.sizeDelta = new Vector2(width, slot.Card.sizeDelta.y);
                }

                slot.Label.text = joinText;
            }

            if (_picker != null)
            {
                _picker.Card.View.SetWidth(width);
            }

            bool hasKeyboard = PlayerContainer.HasConnectedKeyboardProfile();
            var focusedColumn = _session.FocusedColumn;
            foreach (var model in _session.Slots)
            {
                var card = CardOf(model);
                if (card == null)
                {
                    continue;
                }

                bool isFocusedColumn = model == focusedColumn && !hasKeyboard;
                bool isFocused = _session.IsEverywhere || isFocusedColumn;
                card.View.SetWidth(width);
                card.View.SetFocused(isFocused);
            }
        }

        private float ColumnWidth()
        {
            int seatCount = _session.Slots.Count;
            float spacing = _layout != null ? _layout.spacing : 0f;
            float available = _strip.rect.width - spacing * (seatCount - 1);
            return Mathf.Min(MAX_COLUMN_WIDTH, available / seatCount);
        }

        private bool RemoveUnseatedCards()
        {
            var seated = new HashSet<OvershellColumnModel>(_session.Slots);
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
                var state = card.Model.State;
                bool isProfilePicker = state == ColumnState.ProfilePicker || state == ColumnState.BotPicker;
                if (isProfilePicker)
                {
                    card.Rebuild();
                }
            }
        }

        private void RaiseArrivedCards(List<CardController> arrivedCards, ColumnsChange change)
        {
            bool isJoin = change == ColumnsChange.Joined;
            bool risesFromBelow = change == ColumnsChange.Added || !_session.IsEverywhere;
            foreach (var card in arrivedCards)
            {
                if (isJoin)
                {
                    RiseFromJoinCard(card.View);
                }
                else if (risesFromBelow)
                {
                    card.View.RiseFrom(-StripAnimator.SLIDE_DISTANCE);
                }
            }
        }

        private void RiseFromJoinCard(OvershellColumn view)
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(view.Card);
            float offset = _joinCard.rect.height - view.Card.rect.height;
            view.RiseFrom(offset);
        }

        private void ResizeJoinSlots(int count)
        {
            while (_joinSlots.Count > count)
            {
                var last = _joinSlots[_joinSlots.Count - 1];
                DestroyJoinSlot(last);
            }

            while (_joinSlots.Count < count)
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

            var slotObject = slot.Slot.gameObject;
            slotObject.SetActive(false);
            slotObject.transform.SetParent(null, false);
            Object.Destroy(slotObject);
        }

        private void OnJoinSlotClicked(JoinSlot slot, PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }

            if (!_joinSlots.Contains(slot))
            {
                return;
            }

            bool joined = _session.TryStartJoinWithoutDevice(slot.SiblingIndex, out bool needsProfilePicker);
            bool showsPicker = !joined && needsProfilePicker;
            if (showsPicker)
            {
                ShowProfilePicker(slot);
            }
        }

        private void ShowProfilePicker(JoinSlot slot)
        {
            var view = Object.Instantiate(_columnPrefab, slot.Slot.transform);
            var rect = (RectTransform) view.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            var card = new CardController(_session, _session.ProfilePickerColumn, view, () => MaxCardHeight,
                chooseProfile: ChooseProfileForPickerSlot, leave: _session.CloseProfilePicker);
            view.SetWidth(slot.Slot.preferredWidth);
            card.Rebuild();
            _picker = new ProfilePicker(card, slot);

            RiseFromJoinCard(view);
        }

        private void ChooseProfileForPickerSlot(YargProfile profile)
        {
            var slot = _picker?.Slot;
            if (!_joinSlots.Contains(slot))
            {
                _session.CloseProfilePicker();
                return;
            }

            _session.TryJoinWithChosenProfile(slot.SiblingIndex, profile);
        }

        private void RefitOnStripResize()
        {
            if (Mathf.Approximately(_strip.rect.width, _fittedStripWidth))
            {
                return;
            }

            _animator.CompleteAll();
            ApplyColumnWidths();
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

            bool isCardOpen = _picker != null || AnyCardOpenOrClosing();
            bool raisesAboveMenus = _session.IsEverywhere && isCardOpen;
            _canvas.sortingOrder = raisesAboveMenus ? OPEN_CARD_SORTING_ORDER : _sortingOrder;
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
                if (card.Model.IsExpanded)
                {
                    return true;
                }

                if (card.View.IsCollapsing)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
