using YARG.Core.Game;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// The bound read view of one card for a single decision or build: the card's live state plus the
    /// session's data version and seat-move availability at that moment. Rules read through this instead
    /// of holding live cards; a stale version means the outside data changed underneath the reader.
    /// </summary>
    internal sealed class CardInfo
    {
        public CardInfo(CardState card, int dataVersion, bool canMoveLeft, bool canMoveRight)
        {
            Card = card;
            DataVersion = dataVersion;
            CanMoveLeft = canMoveLeft;
            CanMoveRight = canMoveRight;
        }

        public CardState Card { get; }

        public int DataVersion { get; }

        public bool CanMoveLeft { get; }

        public bool CanMoveRight { get; }

        public YargPlayer Player => Card.Player;

        public YargProfile Profile => Card.Player.Profile;

        public Phase Phase => Card.Phase;

        public Screen Screen => Card.Screen;

        public bool IsAtHome => Card.IsAtHome;

        public bool IsJoining => Card.IsJoining;

        public bool HasChosenInstrument => Card.HasChosenInstrument;

        public bool IsReady => Card.IsReady;

        public bool IsCollapsed => Card.IsCollapsed;

        public bool IsExpanded => Card.IsExpanded;

        public bool IsOnMicrophonesScreen => Card.IsOnMicrophonesScreen;

        public bool UsesMicrophones => Card.UsesMicrophones;

        public static CardInfo For(CardState card) => new(card, dataVersion: 0, canMoveLeft: false, canMoveRight: false);
    }
}
