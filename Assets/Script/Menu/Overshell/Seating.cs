using System;
using System.Collections.Generic;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// Owns where each band column sits: the ordered slots (a null slot is an empty join slot), which column has
    /// focus, and the seats players return to the next time the band opens. The focused column is null only while
    /// no column is seated.
    /// </summary>
    internal sealed class Seating
    {
        private const int MIN_SLOTS = 4;

        private static readonly Dictionary<YargPlayer, int> _savedSeats = new();

        private readonly List<OvershellColumnModel> _slots = new();

        public IReadOnlyList<OvershellColumnModel> Slots => _slots;
        public OvershellColumnModel FocusedColumn { get; private set; }

        public int OccupiedCount
        {
            get
            {
                int count = 0;
                foreach (var slot in _slots)
                {
                    if (slot != null)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        public void SeatColumns(IReadOnlyList<OvershellColumnModel> columns)
        {
            _slots.Clear();
            int slotCount = Math.Max(MIN_SLOTS, columns.Count + 1);
            ResizeJoinSlots(slotCount);

            foreach (var column in columns)
            {
                bool hasSavedSeat = _savedSeats.TryGetValue(column.Player, out int savedSlotIndex);
                bool hasFreeSavedSeat = hasSavedSeat && IsEmptySlot(savedSlotIndex);
                if (hasFreeSavedSeat)
                {
                    _slots[savedSlotIndex] = column;
                }
            }

            foreach (var column in columns)
            {
                if (!_slots.Contains(column))
                {
                    _slots[_slots.IndexOf(null)] = column;
                }
            }

            FocusedColumn = NearestColumn(0, 1);
        }

        public void Clear()
        {
            _slots.Clear();
            FocusedColumn = null;
        }

        public void Settle(bool keepEmptyJoinSlot)
        {
            int joinSlotCount = keepEmptyJoinSlot ? 1 : 0;
            int slotCount = Math.Max(MIN_SLOTS, OccupiedCount + joinSlotCount);
            ResizeJoinSlots(slotCount);

            _savedSeats.Clear();
            for (int slotIndex = 0; slotIndex < _slots.Count; slotIndex++)
            {
                var column = _slots[slotIndex];
                if (column != null)
                {
                    _savedSeats[column.Player] = slotIndex;
                }
            }
        }

        public void ForgetSeat(YargPlayer player)
        {
            _savedSeats.Remove(player);
        }

        public bool IsEmptySlot(int slotIndex)
        {
            return IsSlotInRange(slotIndex) && _slots[slotIndex] == null;
        }

        public OvershellColumnModel Find(YargPlayer player)
        {
            foreach (var column in _slots)
            {
                if (column?.Player == player)
                {
                    return column;
                }
            }

            return null;
        }

        public bool Focus(OvershellColumnModel column)
        {
            bool isFocused = column == FocusedColumn;
            bool isSeated = _slots.Contains(column);
            if (isFocused || !isSeated)
            {
                return false;
            }

            FocusedColumn = column;
            return true;
        }

        public bool MoveFocus(int direction)
        {
            int focusedSlotIndex = _slots.IndexOf(FocusedColumn);
            var next = NearestColumn(focusedSlotIndex + direction, direction);
            if (next == null)
            {
                return false;
            }

            FocusedColumn = next;
            return true;
        }

        public bool CanMove(OvershellColumnModel column, int direction)
        {
            int slotIndex = _slots.IndexOf(column);
            if (slotIndex < 0)
            {
                return false;
            }

            return IsSlotInRange(slotIndex + direction);
        }

        public void Move(OvershellColumnModel column, int direction)
        {
            int fromSlotIndex = _slots.IndexOf(column);
            int toSlotIndex = fromSlotIndex + direction;
            (_slots[fromSlotIndex], _slots[toSlotIndex]) = (_slots[toSlotIndex], _slots[fromSlotIndex]);
        }

        public void Insert(OvershellColumnModel column, int targetSlotIndex)
        {
            FocusedColumn ??= column;

            if (IsEmptySlot(targetSlotIndex))
            {
                _slots[targetSlotIndex] = column;
                return;
            }

            int firstEmptySlotIndex = _slots.IndexOf(null);
            if (firstEmptySlotIndex >= 0)
            {
                _slots[firstEmptySlotIndex] = column;
                return;
            }

            _slots.Add(column);
        }

        public void Remove(OvershellColumnModel column)
        {
            int slotIndex = _slots.IndexOf(column);
            if (slotIndex < 0)
            {
                return;
            }

            if (column == FocusedColumn)
            {
                FocusedColumn = NearestColumn(slotIndex + 1, 1) ?? NearestColumn(slotIndex - 1, -1);
            }

            int remainingColumnCount = OccupiedCount - 1;
            if (remainingColumnCount < MIN_SLOTS)
            {
                _slots[slotIndex] = null;
            }
            else
            {
                _slots.RemoveAt(slotIndex);
            }
        }

        private bool IsSlotInRange(int slotIndex)
        {
            return slotIndex >= 0 && slotIndex < _slots.Count;
        }

        private OvershellColumnModel NearestColumn(int startSlotIndex, int step)
        {
            for (int slotIndex = startSlotIndex; IsSlotInRange(slotIndex); slotIndex += step)
            {
                if (_slots[slotIndex] != null)
                {
                    return _slots[slotIndex];
                }
            }

            return null;
        }

        private void ResizeJoinSlots(int slotCount)
        {
            while (_slots.Count > slotCount)
            {
                int lastEmptySlotIndex = _slots.LastIndexOf(null);
                if (lastEmptySlotIndex < 0)
                {
                    break;
                }

                _slots.RemoveAt(lastEmptySlotIndex);
            }

            while (_slots.Count < slotCount)
            {
                _slots.Add(null);
            }
        }
    }
}
