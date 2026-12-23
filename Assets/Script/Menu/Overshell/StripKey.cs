using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// One key press delivered to the strip or a card: which action it means, which player pressed
    /// it (null for keyboard/mouse), and whether it is a held repeat.
    /// </summary>
    internal readonly struct StripKey
    {
        public readonly KeyAction Kind;
        public readonly YargPlayer Player;
        public readonly bool IsHeldRepeat;

        public StripKey(KeyAction kind, YargPlayer player, bool isHeldRepeat)
        {
            Kind = kind;
            Player = player;
            IsHeldRepeat = isHeldRepeat;
        }
    }

    internal enum KeyAction
    {
        Up,
        Down,
        Left,
        Right,
        Confirm,
        Back,
        Start,
        Other,
    }
}
