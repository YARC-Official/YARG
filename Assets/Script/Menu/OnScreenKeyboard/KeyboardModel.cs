using System;
using System.Text;

namespace YARG.Menu.OnScreenKeyboard
{
    /// <summary>
    /// What the keyboard reacts to. The keyboard maps menu actions onto these, so one set of rules serves every
    /// instrument with the player's own bindings.
    /// </summary>
    public enum KeyboardKey
    {
        Up,
        Down,
        Left,
        Right,
        Green,
        Red,
        Yellow,
        Blue,
        Orange,
        Start,
        Select,
        /// <summary>Moves the column highlight right, wrapping. Drums have no left/right, so the kick sends this.</summary>
        CycleColumn,
    }

    public enum KeyboardView { Root, Grid, Group }

    public enum KeyboardResult
    {
        /// <summary>The input did nothing (e.g. Up on the top row).</summary>
        None,
        /// <summary>The cursor, view or text changed: redraw.</summary>
        Changed,
        /// <summary>The player closed the keyboard (Red at the root, or Start): keep <see cref="KeyboardModel.Text"/>.</summary>
        Done,
    }

    public enum CaseMode
    {
        /// <summary>Type letters as they are in the layout (lowercase).</summary>
        Lower,
        /// <summary>Capitalize the first letter of the text and every letter after a space.</summary>
        Words,
        Upper,
    }

    /// <summary>
    /// The keyboard's state and rules, free of Unity so they can be tested on their own. The views: the root (Letters /
    /// Clear / Symbols), a 3x3 grid of character groups, and one group's characters side by side. Every view also has
    /// a bottom row (Space / Delete / Shift). Red goes back, and at the root closes the keyboard keeping the text, so
    /// mashing Red never loses a search filter.
    /// </summary>
    public sealed class KeyboardModel
    {
        private const int MIDDLE = 1;
        private const int LAST = KeyboardGrid.SIZE - 1;

        /// <summary>The index of the bottom row (SPACE / DELETE / SHIFT) in every view.</summary>
        public const int BOTTOM_ROW = KeyboardGrid.SIZE;

        private readonly StringBuilder _text;
        private readonly int _maxLength;
        private readonly CaseMode _caseMode;

        private int _gridRow = MIDDLE, _gridColumn = MIDDLE;
        private int _bottomColumn = MIDDLE;
        private int _groupColumn = MIDDLE;
        /// <summary>The root's highlighted cell: Letters to start with, so Green alone starts typing (never clears).</summary>
        private int _rootColumn;
        private bool _shifted;

        public KeyboardModel(string initialText = "", int maxLength = 0, CaseMode caseMode = CaseMode.Lower)
        {
            _text = new StringBuilder(initialText ?? "");
            _maxLength = maxLength;
            _caseMode = caseMode;
            View = KeyboardView.Root;
            Row = MIDDLE;
        }

        public string Text => _text.ToString();
        public KeyboardView View { get; private set; }

        /// <summary>The highlighted row: 0 (top) to 2 are the view's own rows, <see cref="BOTTOM_ROW"/> is the bottom row.</summary>
        public int Row { get; private set; }

        public bool IsOnBottomRow => Row == BOTTOM_ROW;

        /// <summary>
        /// The highlighted column, 0 (Yellow) to 2 (Orange): on the bottom row, its cell; at the root, Letters / Clear /
        /// Numbers &amp; Symbols; in a group, the character; in the grid, the grid's column.
        /// </summary>
        public int Column => IsOnBottomRow ? _bottomColumn : View switch
        {
            KeyboardView.Root => _rootColumn,
            KeyboardView.Group => _groupColumn,
            _ => _gridColumn,
        };

        /// <summary>The root cell highlighted (when not on the bottom row).</summary>
        public RootItem RootSelection => KeyboardLayout.Root[_rootColumn];

        /// <summary>The grid open in the Grid and Group views (letters or symbols); null at the root.</summary>
        public KeyboardGrid Grid { get; private set; }

        /// <summary>The characters listed in the Group view.</summary>
        public string Group => Grid?.Cell(_gridRow, _gridColumn) ?? "";

        public bool IsFull => _maxLength > 0 && _text.Length >= _maxLength;

        /// <summary>SHIFT was chosen on the bottom row: the next letter typed is a capital.</summary>
        public bool ShiftArmed { get; private set; }

        /// <param name="shifted">Type a letter as a capital, whatever the case mode (a held button).</param>
        public KeyboardResult Apply(KeyboardKey input, bool shifted = false)
        {
            _shifted = shifted;
            try { return ApplyInput(input); }
            finally { _shifted = false; }
        }

        /// <summary>
        /// Types the character at <paramref name="index"/> (0-2) of the open group, as if its button had been pressed
        /// then. Used when the decision between a short and a long press comes after the highlight may have moved.
        /// </summary>
        public KeyboardResult Type(int index, bool shifted)
        {
            if (View != KeyboardView.Group) return KeyboardResult.None;
            _shifted = shifted;
            try { return TypeFromGroup(index); }
            finally { _shifted = false; }
        }

        private KeyboardResult ApplyInput(KeyboardKey input)
        {
            switch (input)
            {
                case KeyboardKey.Start:
                    return KeyboardResult.Done;
                case KeyboardKey.Select:
                    return Backspace();
                case KeyboardKey.Up:
                    return MoveRow(-1);
                case KeyboardKey.Down:
                    return MoveRow(+1);
            }

            if (IsOnBottomRow && input != KeyboardKey.Red) return ApplyBottom(input);

            switch (View)
            {
                case KeyboardView.Root: return ApplyRoot(input);
                case KeyboardView.Grid: return ApplyGrid(input);
                case KeyboardView.Group: return ApplyGroup(input);
                default: throw new InvalidOperationException(View.ToString());
            }
        }

        /// <summary>The root: one row of three; a fret opens its cell at once, Green the highlighted one.</summary>
        private KeyboardResult ApplyRoot(KeyboardKey input)
        {
            switch (input)
            {
                case KeyboardKey.Green: return ActivateRoot(_rootColumn);
                case KeyboardKey.Yellow: return ActivateRoot(0);
                case KeyboardKey.Blue: return ActivateRoot(1);
                case KeyboardKey.Orange: return ActivateRoot(2);
                case KeyboardKey.Left: return SetRootColumn(Math.Max(0, _rootColumn - 1));
                case KeyboardKey.Right: return SetRootColumn(Math.Min(LAST, _rootColumn + 1));
                case KeyboardKey.CycleColumn: return SetRootColumn((_rootColumn + 1) % KeyboardGrid.SIZE);
                case KeyboardKey.Red: return KeyboardResult.Done;
                default: return KeyboardResult.None;
            }
        }

        private KeyboardResult ActivateRoot(int column)
        {
            _rootColumn = column;
            switch (KeyboardLayout.Root[column])
            {
                case RootItem.Letters: return OpenGrid(KeyboardLayout.Letters);
                case RootItem.Symbols: return OpenGrid(KeyboardLayout.Symbols);
                default:
                    if (_text.Length == 0) return KeyboardResult.None;
                    _text.Clear();
                    return KeyboardResult.Changed;
            }
        }

        private KeyboardResult ApplyGrid(KeyboardKey input)
        {
            switch (input)
            {
                case KeyboardKey.Left: return SetGridColumn(Math.Max(0, _gridColumn - 1));
                case KeyboardKey.Right: return SetGridColumn(Math.Min(LAST, _gridColumn + 1));
                case KeyboardKey.CycleColumn: return SetGridColumn((_gridColumn + 1) % KeyboardGrid.SIZE);
                case KeyboardKey.Green: return OpenGroup(_gridColumn);
                case KeyboardKey.Yellow: return OpenGroup(0);
                case KeyboardKey.Blue: return OpenGroup(1);
                case KeyboardKey.Orange: return OpenGroup(2);
                case KeyboardKey.Red:
                    // Back to the root on the grid's own cell, so Red then Green re-enters it (never Clear by accident).
                    _rootColumn = Grid == KeyboardLayout.Symbols ? 2 : 0;
                    Row = MIDDLE;
                    Grid = null;
                    View = KeyboardView.Root;
                    return KeyboardResult.Changed;
                default:
                    return KeyboardResult.None;
            }
        }

        private KeyboardResult ApplyGroup(KeyboardKey input)
        {
            switch (input)
            {
                case KeyboardKey.Left: return SetGroupColumn(Math.Max(0, _groupColumn - 1));
                case KeyboardKey.Right: return SetGroupColumn(Math.Min(GroupLast, _groupColumn + 1));
                case KeyboardKey.CycleColumn: return SetGroupColumn((_groupColumn + 1) % (GroupLast + 1));
                case KeyboardKey.Green: return TypeFromGroup(_groupColumn);
                case KeyboardKey.Yellow: return TypeFromGroup(0);
                case KeyboardKey.Blue: return TypeFromGroup(1);
                case KeyboardKey.Orange: return TypeFromGroup(2);
                case KeyboardKey.Red:
                    View = KeyboardView.Grid;
                    Row = _gridRow;
                    return KeyboardResult.Changed;
                default:
                    return KeyboardResult.None;
            }
        }

        /// <summary>The bottom row, in any view. Its actions leave the view and cursor where they are.</summary>
        private KeyboardResult ApplyBottom(KeyboardKey input)
        {
            switch (input)
            {
                case KeyboardKey.Green: return ActivateBottom(_bottomColumn);
                case KeyboardKey.Yellow: return ActivateBottom(0);
                case KeyboardKey.Blue: return ActivateBottom(1);
                case KeyboardKey.Orange: return ActivateBottom(2);
                case KeyboardKey.Left: return SetBottomColumn(Math.Max(0, _bottomColumn - 1));
                case KeyboardKey.Right: return SetBottomColumn(Math.Min(LAST, _bottomColumn + 1));
                case KeyboardKey.CycleColumn: return SetBottomColumn((_bottomColumn + 1) % KeyboardGrid.SIZE);
                default: return KeyboardResult.None;
            }
        }

        private KeyboardResult ActivateBottom(int column)
        {
            switch ((BottomKey) column)
            {
                case BottomKey.Space:
                    if (IsFull) return KeyboardResult.None;
                    _text.Append(' ');
                    return KeyboardResult.Changed;
                case BottomKey.Delete:
                    return Backspace();
                default:
                    ShiftArmed = !ShiftArmed;
                    return KeyboardResult.Changed;
            }
        }

        private KeyboardResult OpenGrid(KeyboardGrid grid)
        {
            Grid = grid;
            View = KeyboardView.Grid;
            Row = _gridRow = MIDDLE;
            _gridColumn = MIDDLE;
            return KeyboardResult.Changed;
        }

        private KeyboardResult OpenGroup(int column)
        {
            if (Grid.Cell(Row, column).Length == 0) return KeyboardResult.None;
            _gridRow = Row;
            _gridColumn = column;
            View = KeyboardView.Group;
            Row = MIDDLE; // a group's characters are one row, side by side
            _groupColumn = MIDDLE;
            return KeyboardResult.Changed;
        }

        /// <summary>Types one character, then returns to the grid with the cursor in the middle, ready for the next.</summary>
        private KeyboardResult TypeFromGroup(int index)
        {
            string group = Group;
            if (index < 0 || index >= group.Length) return KeyboardResult.None;
            if (!IsFull)
            {
                char c = group[index];
                _text.Append(ApplyCase(c));
                if (char.IsLetter(c)) ShiftArmed = false;
            }

            View = KeyboardView.Grid;
            Row = _gridRow = MIDDLE;
            _gridColumn = MIDDLE;
            return KeyboardResult.Changed;
        }

        private char ApplyCase(char c)
        {
            if (!char.IsLetter(c)) return c;
            if (_shifted || ShiftArmed) return char.ToUpperInvariant(c);
            switch (_caseMode)
            {
                case CaseMode.Upper:
                    return char.ToUpperInvariant(c);
                case CaseMode.Words:
                    bool wordStart = _text.Length == 0 || _text[_text.Length - 1] == ' ';
                    return wordStart ? char.ToUpperInvariant(c) : char.ToLowerInvariant(c);
                default:
                    return char.ToLowerInvariant(c);
            }
        }

        private KeyboardResult Backspace()
        {
            if (_text.Length == 0) return KeyboardResult.None;
            _text.Length--;
            return KeyboardResult.Changed;
        }

        private KeyboardResult MoveRow(int delta)
        {
            int row;
            if (View != KeyboardView.Grid)
                row = delta > 0 ? BOTTOM_ROW : MIDDLE; // the root's or the group's one row, and the bottom row
            else
                row = Math.Max(0, Math.Min(BOTTOM_ROW, Row + delta));
            if (row == Row) return KeyboardResult.None;

            // The column carries over between the grid or group and the bottom row: they share the three color columns.
            if (row == BOTTOM_ROW)
            {
                _bottomColumn = View switch
                {
                    KeyboardView.Grid => _gridColumn,
                    KeyboardView.Group => _groupColumn,
                    _ => _rootColumn,
                };
            }
            else if (IsOnBottomRow)
            {
                if (View == KeyboardView.Grid) _gridColumn = _bottomColumn;
                else if (View == KeyboardView.Group) _groupColumn = Math.Min(_bottomColumn, GroupLast); // "yz" has no third
                else _rootColumn = _bottomColumn;
            }

            Row = row;
            return KeyboardResult.Changed;
        }

        private KeyboardResult SetRootColumn(int column)
        {
            if (column == _rootColumn) return KeyboardResult.None;
            _rootColumn = column;
            return KeyboardResult.Changed;
        }

        /// <summary>The group's last character: a group can be shorter than three ("yz").</summary>
        private int GroupLast => Math.Max(0, Group.Length - 1);

        private KeyboardResult SetGroupColumn(int column)
        {
            if (column == _groupColumn) return KeyboardResult.None;
            _groupColumn = column;
            return KeyboardResult.Changed;
        }

        private KeyboardResult SetGridColumn(int column)
        {
            if (column == _gridColumn) return KeyboardResult.None;
            _gridColumn = column;
            return KeyboardResult.Changed;
        }

        private KeyboardResult SetBottomColumn(int column)
        {
            if (column == _bottomColumn) return KeyboardResult.None;
            _bottomColumn = column;
            return KeyboardResult.Changed;
        }
    }
}
