using System.Collections.Generic;

namespace YARG.Menu.OnScreenKeyboard
{
    /// <summary>
    /// A 3x3 grid of cells. Rows are the strum bar's up / middle / down and columns are the Yellow / Blue / Orange
    /// frets, so a guitar player can pick any cell without leaving the frets.
    /// </summary>
    public sealed class KeyboardGrid
    {
        public const int SIZE = 3;

        private readonly string[,] _cells;

        public KeyboardGrid(string[,] cells)
        {
            _cells = cells;
        }

        public string Cell(int row, int column) => _cells[row, column] ?? string.Empty;
    }

    public static class KeyboardLayout
    {
        // Lowercase; the model applies case when typing. The last cell has room for one more character, and an
        // apostrophe is the most common non-letter in song titles. Space is on the bottom row, so no grid repeats it.
        public static readonly KeyboardGrid Letters = new(new[,]
        {
            { "abc", "def", "ghi" },
            { "jkl", "mno", "pqr" },
            { "stu", "vwx", "yz'" },
        });

        // Digits first, then the symbols that turn up in song titles, artist and charter names.
        public static readonly KeyboardGrid Symbols = new(new[,]
        {
            { "123", "456", "789" },
            { "0.,", "'-&", "!?:" },
            { "()/", "+#@", "_$*" },
        });

        public static readonly IReadOnlyList<RootItem> Root = new[]
        {
            RootItem.Letters, RootItem.Clear, RootItem.Symbols
        };
    }

    public enum RootItem
    {
        Letters,
        Clear,
        Symbols,
    }

    public enum BottomKey
    {
        Space,
        Delete,
        Shift,
    }
}
