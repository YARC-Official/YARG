using System.Collections.Generic;
using UnityEngine;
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
        private const float JOIN_RISE_DELAY_SECONDS = StripAnimator.SLIDE_SECONDS * 2f;

        private static readonly ShiftTiming JOIN_SHIFT = new(StripAnimator.SLIDE_SECONDS, JOIN_RISE_DELAY_SECONDS);
        private static readonly ShiftTiming LEAVE_SHIFT = new(StripAnimator.SLIDE_SECONDS, StripAnimator.SLIDE_SECONDS);
        private static readonly ShiftTiming PROFILE_CHANGE_SHIFT = new(0f, StripAnimator.SLIDE_SECONDS);
        private static readonly ShiftTiming IMMEDIATE_SHIFT = new(0f, null);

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

        private readonly OvershellSession _session;
        private readonly RectTransform _strip;
        private readonly OvershellColumn _columnPrefab;
        private readonly RectTransform _joinCard;
        private readonly HorizontalLayoutGroup _layout;
        private readonly Canvas _canvas;
        private readonly int _sortingOrder;
        private readonly Dictionary<OvershellColumnModel, CardController> _cardsByModel = new();
        private readonly StripAnimator _animator = new();
        private readonly List<OvershellColumn> _dismissingViews = new();
        private readonly JoinSlotStrip _joinSlots;

        private CardController _profilesInUseCard;
        private LayoutElement _profilesInUseSlot;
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
            _joinCard = joinCard;
            _layout = strip.GetComponent<HorizontalLayoutGroup>();
            if (strip.TryGetComponent(out _canvas))
            {
                _sortingOrder = _canvas.sortingOrder;
            }

            _joinSlots = new JoinSlotStrip(strip, joinSlotTemplate, _animator, JoinWithoutDevice);
        }

        /// <summary>
        /// Shows the strip, giving cards created from now on <paramref name="ringTemplate"/> for their difficulty rings.
        /// </summary>
        public void Show(DifficultyRing ringTemplate)
        {
            _ringTemplate = ringTemplate;
            _strip.gameObject.SetActive(true);
        }

        public void SetVisible(bool visible)
        {
            _strip.gameObject.SetActive(visible);
        }

        /// <summary>
        /// Stops every animation, destroys every card and join slot, and hides the strip.
        /// </summary>
        public void Clear()
        {
            _animator.KillAll();
            _joinSlots.SetCount(0);

            foreach (var card in _cardsByModel.Values)
            {
                Object.Destroy(card.View.gameObject);
            }

            _cardsByModel.Clear();
            if (_profilesInUseCard != null)
            {
                Object.Destroy(_profilesInUseCard.View.gameObject);
            }

            _profilesInUseCard = null;
            _profilesInUseSlot = null;

            _strip.gameObject.SetActive(false);
        }

        /// <summary>
        /// Returns the card of a seated column, or null.
        /// </summary>
        public CardController CardOf(OvershellColumnModel model)
        {
            if (model == null || !_cardsByModel.TryGetValue(model, out var card))
            {
                return null;
            }

            return card;
        }

        /// <summary>
        /// Follows the session: dismisses a profile picker the session closed, records where cards are, seats cards
        /// for new columns, removes cards for columns that left, then slides everything to the new layout.
        /// </summary>
        public void Sync(ColumnsChange change)
        {
            DismissClosedProfilePicker();

            bool isLayoutChange = change != ColumnsChange.None;
            if (isLayoutChange)
            {
                CaptureCardPositions();
            }

            var arrivedCards = CreateCardsForNewColumns();
            SyncJoinSlotsToSeats();
            OrderStripToSeats();
            ApplyColumnWidths();
            bool removedAnyCard = RemoveUnseatedCards();
            if (isLayoutChange || removedAnyCard)
            {
                var timing = ShiftTimingFor(change, removedAnyCard);
                ShiftCards(timing);
                RefreshProfilePickers();
            }

            RaiseArrivedCards(arrivedCards, change);
        }

        /// <summary>
        /// Refits cards when the strip is resized and raises the strip above menus while an overshell card is open.
        /// </summary>
        public void Refit()
        {
            RefitOnStripResize();
            RefitOnBandResize();
            UpdateSortingOrder();
        }

        /// <summary>
        /// Slides every card and join slot down off screen.
        /// </summary>
        public void SlideOut()
        {
            foreach (var card in _cardsByModel.Values)
            {
                card.View.SlideOut();
            }

            _joinSlots.SlideOut();
        }

        private static ShiftTiming ShiftTimingFor(ColumnsChange change, bool removedAnyCard)
        {
            if (removedAnyCard)
            {
                return LEAVE_SHIFT;
            }

            return change switch
            {
                ColumnsChange.Joined         => JOIN_SHIFT,
                ColumnsChange.Left           => LEAVE_SHIFT,
                ColumnsChange.ProfileChanged => PROFILE_CHANGE_SHIFT,
                _                            => IMMEDIATE_SHIFT,
            };
        }

        /// <summary>
        /// Slides the cards created by this sync up into place: joins rise out of their join slot, and players
        /// seated from outside (or on opening the difficulty select band) rise from below the screen.
        /// </summary>
        private void RaiseArrivedCards(List<CardController> arrivedCards, ColumnsChange change)
        {
            bool isJoin = change == ColumnsChange.Joined;
            bool risesFromBelow = change == ColumnsChange.Added || !_session.IsEverywhere;
            foreach (var card in arrivedCards)
            {
                if (isJoin)
                {
                    LayoutRebuilder.ForceRebuildLayoutImmediate(card.View.Card);
                    card.View.RiseFrom(_joinCard.rect.height - card.View.Card.rect.height);
                }
                else if (risesFromBelow)
                {
                    card.View.RiseFrom(-StripAnimator.SLIDE_DISTANCE);
                }
            }
        }

        /// <summary>
        /// Slides away the cards whose columns the session no longer seats. Runs after widths are applied so the
        /// remaining cards shift to their final positions. Returns true if any card was removed.
        /// </summary>
        private bool RemoveUnseatedCards()
        {
            var unseatedCards = new List<CardController>();
            foreach (var card in _cardsByModel.Values)
            {
                if (!IsSeated(card.Model))
                {
                    unseatedCards.Add(card);
                }
            }

            foreach (var card in unseatedCards)
            {
                RemoveCard(card);
            }

            return unseatedCards.Count > 0;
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
            _fittedStripWidth = _strip.rect.width;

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
            if (Mathf.Approximately(_strip.rect.width, _fittedStripWidth))
            {
                return;
            }

            _animator.CompleteAll();
            ApplyColumnWidths();
        }

        /// <summary>
        /// Creates and seats a card for every column that has none yet, and returns the new cards.
        /// </summary>
        private List<CardController> CreateCardsForNewColumns()
        {
            var arrivedCards = new List<CardController>();
            var slots = _session.Slots;
            for (int slotIndex = 0; slotIndex < slots.Count; slotIndex++)
            {
                var model = slots[slotIndex];
                bool needsCard = model != null && !_cardsByModel.ContainsKey(model);
                if (!needsCard)
                {
                    continue;
                }

                var card = CreateCard(model);
                TakeJoinSlotPlace(card, slotIndex);
                card.Rebuild();
                arrivedCards.Add(card);
            }

            return arrivedCards;
        }

        private void SyncJoinSlotsToSeats()
        {
            var emptySeats = new List<int>();
            var slots = _session.Slots;
            for (int slotIndex = 0; slotIndex < slots.Count; slotIndex++)
            {
                if (slots[slotIndex] == null)
                {
                    emptySeats.Add(slotIndex);
                }
            }

            _joinSlots.SetCount(emptySeats.Count);
            _joinSlots.MatchToSeats(emptySeats);
        }

        /// <summary>
        /// Puts the cards and join slots in the strip in seat order.
        /// </summary>
        private void OrderStripToSeats()
        {
            int joinSlotIndex = 0;
            foreach (var model in _session.Slots)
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

        private void JoinWithoutDevice(LayoutElement slot)
        {
            if (!_joinSlots.Contains(slot))
            {
                return;
            }

            int slotIndex = slot.transform.GetSiblingIndex();
            bool joined = _session.TryStartJoinWithoutDevice(slotIndex, out bool needsProfilePicker);
            if (!joined && needsProfilePicker)
            {
                ShowProfilesInUse(slot);
            }
        }

        private void ChooseProfileForPendingSlot(YargProfile profile)
        {
            if (!_joinSlots.Contains(_profilesInUseSlot))
            {
                _session.CloseProfilePicker();
                return;
            }

            int slotIndex = _profilesInUseSlot.transform.GetSiblingIndex();
            _session.TryJoinWithChosenProfile(slotIndex, profile);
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
            var view = Object.Instantiate(_columnPrefab, slot.transform);
            var rect = (RectTransform) view.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = Vector2.zero;
            rect.offsetMax = Vector2.zero;

            var card = new CardController(_session, _session.ProfilePickerColumn, view, () => MaxCardHeight,
                chooseProfile: ChooseProfileForPendingSlot, leave: _session.CloseProfilePicker);
            view.SetWidth(slot.preferredWidth);
            card.Rebuild();

            _profilesInUseCard = card;
            _profilesInUseSlot = slot;

            LayoutRebuilder.ForceRebuildLayoutImmediate(view.Card);
            view.RiseFrom(_joinCard.rect.height - view.Card.rect.height);
        }

        /// <summary>
        /// Slides away the in-use profile picker card once the session has closed its picker. Runs before join
        /// slots are destroyed, since the card sits inside one.
        /// </summary>
        private void DismissClosedProfilePicker()
        {
            bool isPickerClosed = _profilesInUseCard != null && _session.ProfilePickerColumn == null;
            if (!isPickerClosed)
            {
                return;
            }

            _profilesInUseCard.View.DismissAndDestroy();
            _profilesInUseCard = null;
            _profilesInUseSlot = null;
        }

        private CardController CreateCard(OvershellColumnModel model)
        {
            var view = Object.Instantiate(_columnPrefab, _strip);
            var card = new CardController(_session, model, view, () => MaxCardHeight, _ringTemplate);
            _cardsByModel[model] = card;
            return card;
        }

        /// <summary>
        /// Puts a new card where the join slot for its seat was, so it slides from that slot's position. Runs before
        /// the join slots are matched to the new seats, while the strip still shows the old layout.
        /// </summary>
        private void TakeJoinSlotPlace(CardController card, int slotIndex)
        {
            var replacedSlot = _joinSlots.FindAtSiblingIndex(slotIndex);
            if (replacedSlot == null)
            {
                return;
            }

            card.View.transform.SetSiblingIndex(slotIndex);
            _animator.RemapSnapshot(_joinSlots.CardOf(replacedSlot), card.View.Card);
            _joinSlots.Destroy(replacedSlot);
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
            if (_canvas == null)
            {
                return;
            }

            bool isCardOpen = _profilesInUseCard != null || AnyCardOpenOrClosing();
            bool shouldRaiseAboveMenus = _session.IsEverywhere && isCardOpen;
            _canvas.sortingOrder = shouldRaiseAboveMenus ? OPEN_CARD_SORTING_ORDER : _sortingOrder;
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

        private float GetColumnWidth(int slotCount)
        {
            float spacing = _layout != null ? _layout.spacing : 0f;
            float available = _strip.rect.width - spacing * (slotCount - 1);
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
        }

        private void ShiftCards(ShiftTiming timing)
        {
            LayoutRebuilder.ForceRebuildLayoutImmediate(_strip);

            foreach (var card in _cardsByModel.Values)
            {
                _animator.Shift(card.View.Card, timing.ShiftDelaySeconds);
            }

            _joinSlots.Shift(timing.ShiftDelaySeconds, timing.RiseDelaySeconds);
        }
    }
}
