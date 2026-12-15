namespace YARG.Menu.Overshell
{
    /// <summary>
    /// One seat in the strip: its index and the card sitting in it (null when empty — a join slot
    /// shows there, or an add tab when the seat is spare). Mutated only by Band.
    /// </summary>
    internal sealed class Seat
    {
        public readonly int Index;
        public readonly Card Card;

        public Seat(int index, Card card)
        {
            Index = index;
            Card = card;
        }
    }
}
