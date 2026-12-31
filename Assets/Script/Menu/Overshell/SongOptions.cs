using System;
using System.Collections.Generic;
using YARG.Menu.DifficultySelect;

namespace YARG.Menu.Overshell
{
    internal sealed class SongOptions
    {
        private IReadOnlyList<SongOptionRow> _rows;
        private int _selectedIndex;
        private bool _isEditing;

        public event Action<Card, bool> OwnerChanged;

        public Card Owner { get; private set; }
        public bool IsTaken => Owner != null;

        private SongOptionRow SelectedRow => _rows[_selectedIndex];

        public void SetRows(IReadOnlyList<SongOptionRow> rows) => _rows = rows;

        public void Toggle(Card card)
        {
            if (card == Owner)
            {
                Release();
                return;
            }

            if (IsTaken)
            {
                return;
            }

            Owner = card;
            Focus(rowIndex: 0, editing: false);
            OwnerChanged?.Invoke(card, true);
        }

        public void Release()
        {
            if (!IsTaken)
            {
                return;
            }

            SelectedRow.ShowFocus(selected: false, editing: false);
            _selectedIndex = 0;
            _isEditing = false;
            var previousOwner = Owner;
            Owner = null;
            OwnerChanged?.Invoke(previousOwner, false);
        }

        public void Press(StripKey key)
        {
            switch (key.Kind)
            {
                case KeyAction.Up:
                    Move(direction: -1, isRepeat: key.IsHeldRepeat);
                    break;
                case KeyAction.Down:
                    Move(direction: 1, isRepeat: key.IsHeldRepeat);
                    break;
                case KeyAction.Confirm:
                    Focus(rowIndex: _selectedIndex, editing: !_isEditing);
                    break;
                case KeyAction.Back:
                    GoBack();
                    break;
            }
        }

        private void Move(int direction, bool isRepeat)
        {
            if (_isEditing)
            {
                SelectedRow.Step(-direction);
                return;
            }

            int target = Math.Max(_selectedIndex + direction, 0);
            if (target < _rows.Count)
            {
                Focus(rowIndex: target, editing: false);
            }
            else if (!isRepeat)
            {
                Release();
            }
        }

        private void GoBack()
        {
            if (_isEditing)
            {
                Focus(rowIndex: _selectedIndex, editing: false);
            }
            else
            {
                Release();
            }
        }

        private void Focus(int rowIndex, bool editing)
        {
            SelectedRow.ShowFocus(selected: false, editing: false);
            _selectedIndex = rowIndex;
            _isEditing = editing;
            SelectedRow.ShowFocus(selected: true, editing: editing);
        }
    }
}
