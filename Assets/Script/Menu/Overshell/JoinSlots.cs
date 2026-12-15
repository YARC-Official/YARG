using System;
using System.Collections.Generic;
using DG.Tweening;
using UnityEngine;
using YARG.Localization;
using Object = UnityEngine.Object;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Owns the strip's empty-seat join slots: creating them for empty seats, reusing displaced ones when seats
    /// move, dismissing the ones a card now occupies, and showing the join prompt or spare-seat add tab.
    /// </summary>
    internal sealed class JoinSlots
    {
        private readonly Transform _parent;
        private readonly JoinSlot _template;
        private readonly StripSession _session;
        private readonly Action<GameObject> _destroyNow;
        private readonly Action<int> _onJoinClicked;

        private readonly List<JoinSlot> _slots = new();
        private readonly List<JoinSlot> _dismissing = new();

        public JoinSlots(Transform parent, JoinSlot template, StripSession session,
            Action<GameObject> destroyNow, Action<int> onJoinClicked)
        {
            _parent = parent;
            _template = template;
            _session = session;
            _destroyNow = destroyNow;
            _onJoinClicked = onJoinClicked;
        }

        public IReadOnlyList<JoinSlot> All => _slots;

        public JoinSlot FindInSeat(int seat)
        {
            foreach (var slot in _slots)
            {
                if (slot.Seat == seat)
                {
                    return slot;
                }
            }

            return null;
        }

        public List<JoinSlot> Assign(SeatChange change, IReadOnlyList<SeatFrame> frames)
        {
            var seats = _session.Seats;
            var displaced = new Queue<JoinSlot>(_slots.FindAll(IsDisplaced));
            var created = new List<JoinSlot>();

            for (int seatIndex = 0; seatIndex < seats.Count; seatIndex++)
            {
                if (seats[seatIndex] != null)
                {
                    continue;
                }

                if (FindInSeat(seatIndex) != null)
                {
                    continue;
                }

                bool canReuseDisplacedSlot = change == SeatChange.Moved && displaced.Count > 0;
                if (canReuseDisplacedSlot)
                {
                    displaced.Dequeue().Seat = seatIndex;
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

        public void UpdatePrompts()
        {
            string joinText;
            if (_session.IsFull)
            {
                joinText = Localize.KeyFormat(
                    key: "Menu.DifficultySelect.Band.Full",
                    f1: StripSession.MAX_PLAYERS);
            }
            else
            {
                joinText = Localize.Key(
                    key: "Menu.DifficultySelect.Band.JoinPrompt");
            }

            foreach (var slot in _slots)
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

        public void Clear()
        {
            while (_slots.Count > 0)
            {
                DestroySlot(_slots[0]);
            }

            foreach (var slot in _dismissing)
            {
                _destroyNow(slot.gameObject);
            }

            _dismissing.Clear();
        }

        public void DestroySlot(JoinSlot slot)
        {
            _slots.Remove(slot);
            slot.Clicked -= HandleSlotClicked;
            _destroyNow(slot.gameObject);
        }

        private JoinSlot CreateSlot(int seat)
        {
            var slot = Object.Instantiate(_template, _parent);
            slot.Seat = seat;
            slot.Clicked += HandleSlotClicked;
            slot.gameObject.SetActive(true);
            _slots.Add(slot);
            return slot;
        }

        private void DismissSlot(JoinSlot slot)
        {
            _slots.Remove(slot);
            _dismissing.Add(slot);
            slot.Clicked -= HandleSlotClicked;
            CardMotion.SlideOffScreen(slot.Card)
                .SetLink(slot.gameObject)
                .OnComplete(() =>
                {
                    _dismissing.Remove(slot);
                    Object.Destroy(slot.gameObject);
                });
        }

        private void HandleSlotClicked(int seatIndex) => _onJoinClicked?.Invoke(seatIndex);

        private bool IsDisplaced(JoinSlot slot)
        {
            var seats = _session.Seats;
            if (slot.Seat >= seats.Count)
            {
                return true;
            }

            return seats[slot.Seat] != null;
        }
    }
}
