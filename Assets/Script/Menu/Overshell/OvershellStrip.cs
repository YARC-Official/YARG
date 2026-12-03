using System;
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
    /// Owns the band strip's card views, empty join slots, inline profile picker, and seat-shift animations.
    /// </summary>
    internal sealed class OvershellStrip
    {
        internal const float SLIDE_DISTANCE = 900f;
        internal const float SLIDE_SECONDS = 0.3f;

        private const float MAX_CARD_WIDTH = 460f;
        private const int OPEN_CARD_SORTING_ORDER = 107;
        private const float SETTLE_TOLERANCE = 0.5f;

        private sealed class JoinSlotClickRelay : MonoBehaviour, IPointerClickHandler
        {
            public event Action<PointerEventData> Clicked;
            public void OnPointerClick(PointerEventData eventData) => Clicked?.Invoke(eventData);
        }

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

        private readonly struct CardSnapshot
        {
            public readonly float Position;
            public readonly float Width;

            public CardSnapshot(float position, float width)
            {
                Position = position;
                Width = width;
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
        private readonly Dictionary<RectTransform, CardSnapshot> _snapshots = new();
        private readonly Dictionary<RectTransform, Tween> _shifts = new();
        private readonly Dictionary<RectTransform, Tween> _resizes = new();

        private ProfilePicker _picker;
        private DifficultyRing _ringTemplate;
        private float _fittedStripHeight;
        private float _fittedStripWidth;

        public bool HasCards => _cardsByModel.Count > 0;
        private float MaxCardHeight => _strip.rect.height;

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

        public void SetVisible(bool visible) => _strip.gameObject.SetActive(visible);

        public void Clear()
        {
            KillAllAnimations();
            ResizeJoinSlots(0);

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

            bool isLayoutChange = change != SeatingChange.None;
            if (isLayoutChange)
            {
                _snapshots.Clear();
                foreach (var card in _cardsByModel.Values)
                {
                    CaptureSnapshot(card.View.Card);
                }

                foreach (var slot in _joinSlots)
                {
                    CaptureSnapshot(slot.Card);
                }
            }

            var arrivedCards = CreateMissingCards();
            MatchJoinSlotsToEmptySeats();
            OrderStripToSeats();
            FitWidthsToStrip();
            UpdateJoinSlotLabels();
            UpdateCardFocus();
            bool removedAnyCard = RemoveUnseatedCards();

            if (isLayoutChange || removedAnyCard)
            {
                ShiftCards(change, removedAnyCard);
                RefreshProfilePickers();
            }

            RaiseArrivedCards(arrivedCards, change);
        }

        public void Tick()
        {
            if (!Mathf.Approximately(_strip.rect.width, _fittedStripWidth))
            {
                CompleteAllAnimations();
                FitWidthsToStrip();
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

        private void CaptureSnapshot(RectTransform card)
        {
            _snapshots[card] = new CardSnapshot(card.parent.localPosition.x + card.anchoredPosition.x, card.sizeDelta.x);
        }

        private List<CardController> CreateMissingCards()
        {
            var arrived = new List<CardController>();
            var seats = _session.Seats;
            for (int i = 0; i < seats.Count; i++)
            {
                var model = seats[i];
                if (model == null || _cardsByModel.ContainsKey(model))
                {
                    continue;
                }

                var view = UnityEngine.Object.Instantiate(_cardPrefab, _strip);
                var card = new CardController(_session, model, view, () => MaxCardHeight, _ringTemplate);
                _cardsByModel[model] = card;

                var replacedSlot = _joinSlots.Find(slot => slot.SiblingIndex == i);
                if (replacedSlot != null)
                {
                    card.View.transform.SetSiblingIndex(i);
                    if (_snapshots.Remove(replacedSlot.Card, out var snapshot))
                    {
                        _snapshots[card.View.Card] = snapshot;
                    }

                    DestroyJoinSlot(replacedSlot);
                }

                card.Rebuild();
                arrived.Add(card);
            }

            return arrived;
        }

        private void MatchJoinSlotsToEmptySeats()
        {
            var emptyIndices = new List<int>();
            var seats = _session.Seats;
            for (int i = 0; i < seats.Count; i++)
            {
                if (seats[i] == null)
                {
                    emptyIndices.Add(i);
                }
            }

            ResizeJoinSlots(emptyIndices.Count);
            var displaced = new Queue<JoinSlot>(_joinSlots.FindAll(slot => !emptyIndices.Contains(slot.SiblingIndex)));
            var ordered = new List<JoinSlot>(emptyIndices.Count);
            foreach (int seatIndex in emptyIndices)
            {
                ordered.Add(_joinSlots.Find(slot => slot.SiblingIndex == seatIndex) ?? displaced.Dequeue());
            }

            _joinSlots.Clear();
            _joinSlots.AddRange(ordered);
        }

        private void OrderStripToSeats()
        {
            var slots = new Queue<JoinSlot>(_joinSlots);
            var seats = _session.Seats;
            for (int i = 0; i < seats.Count; i++)
            {
                var model = seats[i];
                var viewTransform = model == null
                    ? slots.Dequeue().Layout.transform
                    : _cardsByModel[model].View.transform;
                viewTransform.SetSiblingIndex(i);
            }
        }

        private void FitWidthsToStrip()
        {
            _fittedStripWidth = _strip.rect.width;
            int seatCount = _session.Seats.Count;
            float spacing = _layout != null ? _layout.spacing : 0f;
            float cardWidth = Mathf.Min(MAX_CARD_WIDTH, (_fittedStripWidth - spacing * (seatCount - 1)) / seatCount);

            foreach (var slot in _joinSlots)
            {
                if (!Mathf.Approximately(slot.Layout.preferredWidth, cardWidth))
                {
                    slot.Layout.preferredWidth = cardWidth;
                    slot.Card.sizeDelta = new Vector2(cardWidth, slot.Card.sizeDelta.y);
                }
            }

            _picker?.Card.View.SetWidth(cardWidth);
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
                KillCardAnimations(card.View.Card);
                card.View.DismissAndDestroy();
                _dismissingViews.Add(card.View);
            }

            return unseated.Count > 0;
        }

        private void ShiftCards(SeatingChange change, bool removedAnyCard)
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

            LayoutRebuilder.ForceRebuildLayoutImmediate(_strip);
            foreach (var card in _cardsByModel.Values)
            {
                ShiftCard(card.View.Card, shiftDelay);
            }

            foreach (var slot in _joinSlots)
            {
                if (_snapshots.ContainsKey(slot.Card))
                {
                    ShiftCard(slot.Card, shiftDelay);
                }
                else if (riseDelay is { } delay)
                {
                    slot.Card.DOKill();
                    slot.Card.anchoredPosition = new Vector2(0f, -SLIDE_DISTANCE);
                    slot.Card.DOAnchorPosY(0f, SLIDE_SECONDS)
                        .SetDelay(delay)
                        .SetEase(Ease.OutCubic)
                        .SetUpdate(true)
                        .SetLink(slot.Card.gameObject);
                }
            }
        }

        private void ShiftCard(RectTransform card, float delaySeconds)
        {
            if (_shifts.Remove(card, out var running))
            {
                running.Kill();
            }

            float offset = 0f;
            if (_snapshots.TryGetValue(card, out var snapshot))
            {
                ResizeCard(card, snapshot.Width, delaySeconds);
                offset = snapshot.Position - card.parent.localPosition.x;
            }

            float y = card.anchoredPosition.y;
            if (Mathf.Abs(offset) < SETTLE_TOLERANCE)
            {
                card.anchoredPosition = new Vector2(0f, y);
                return;
            }

            card.anchoredPosition = new Vector2(offset, y);
            _shifts[card] = card.DOAnchorPosX(0f, SLIDE_SECONDS)
                .SetDelay(delaySeconds)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true)
                .SetLink(card.gameObject);
        }

        private void ResizeCard(RectTransform card, float fromWidth, float delaySeconds)
        {
            if (_resizes.Remove(card, out var running))
            {
                running.Kill();
            }

            float toWidth = card.sizeDelta.x;
            if (Mathf.Abs(toWidth - fromWidth) < SETTLE_TOLERANCE)
            {
                return;
            }

            card.sizeDelta = new Vector2(fromWidth, card.sizeDelta.y);
            _resizes[card] = DOTween.To(
                    () => card.sizeDelta.x,
                    width => card.sizeDelta = new Vector2(width, card.sizeDelta.y),
                    toWidth,
                    SLIDE_SECONDS)
                .SetDelay(delaySeconds)
                .SetEase(Ease.OutCubic)
                .SetUpdate(true)
                .SetLink(card.gameObject);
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

        private void ResizeJoinSlots(int count)
        {
            while (_joinSlots.Count > count)
            {
                DestroyJoinSlot(_joinSlots[_joinSlots.Count - 1]);
            }

            while (_joinSlots.Count < count)
            {
                var layout = UnityEngine.Object.Instantiate(_joinSlotTemplate, _strip);
                layout.preferredWidth = -1f;

                var card = (RectTransform) layout.transform.GetChild(0);
                card.anchoredPosition = Vector2.zero;
                foreach (var graphic in card.GetComponentsInChildren<Graphic>())
                {
                    graphic.raycastTarget = true;
                }

                var label = layout.GetComponentInChildren<TextMeshProUGUI>(true);
                var slot = new JoinSlot(layout, card, label);
                var relay = card.gameObject.AddComponent<JoinSlotClickRelay>();
                relay.Clicked += eventData => OnJoinSlotClicked(slot, eventData);
                layout.gameObject.SetActive(true);
                _joinSlots.Add(slot);
            }
        }

        private void DestroyJoinSlot(JoinSlot slot)
        {
            _joinSlots.Remove(slot);
            KillCardAnimations(slot.Card);

            var slotObject = slot.Layout.gameObject;
            slotObject.SetActive(false);
            slotObject.transform.SetParent(null, false);
            UnityEngine.Object.Destroy(slotObject);
        }

        private void OnJoinSlotClicked(JoinSlot slot, PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || !_joinSlots.Contains(slot))
            {
                return;
            }

            if (!_session.TryStartJoinWithoutDevice(slot.SiblingIndex, out bool needsProfilePicker) && needsProfilePicker)
            {
                var view = UnityEngine.Object.Instantiate(_cardPrefab, slot.Layout.transform);
                var rect = (RectTransform) view.transform;
                rect.anchorMin = Vector2.zero;
                rect.anchorMax = Vector2.one;
                rect.offsetMin = Vector2.zero;
                rect.offsetMax = Vector2.zero;

                var card = new CardController(_session, _session.ProfilePickerCard, view, () => MaxCardHeight,
                    chooseProfile: ChooseProfileForPickerSlot, leave: _session.CloseProfilePicker);
                view.SetWidth(slot.Layout.preferredWidth);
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

            _session.TryJoinWithChosenProfile(_picker.Slot.SiblingIndex, profile);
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

        private void KillCardAnimations(RectTransform card)
        {
            _shifts.Remove(card);
            if (_resizes.Remove(card, out var resize))
            {
                resize.Kill();
            }

            card.DOKill();
        }

        private void KillAllAnimations()
        {
            foreach (var shift in _shifts.Values)
            {
                shift.Kill();
            }

            foreach (var resize in _resizes.Values)
            {
                resize.Kill();
            }

            _shifts.Clear();
            _resizes.Clear();
        }

        private void CompleteAllAnimations()
        {
            foreach (var shift in _shifts.Values)
            {
                if (shift.IsActive())
                {
                    shift.Complete();
                }
            }

            foreach (var resize in _resizes.Values)
            {
                if (resize.IsActive())
                {
                    resize.Complete();
                }
            }

            _shifts.Clear();
            _resizes.Clear();
        }
    }
}
