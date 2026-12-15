using System;
using System.Collections.Generic;
using YARG.Player;

namespace YARG.Menu.Overshell
{
    /// <summary>
    /// The band's seat row: which card sits in which seat, the spare empty seats at the end,
    /// and each player's last seat so reopening the Overshell puts them back where they were.
    /// </summary>
    internal sealed class Seating
    {
        public const int MIN_SEATS = 4;

        // Static so a player keeps their seat when the Overshell is rebuilt for a new scene.
        private static readonly Dictionary<YargPlayer, int> _savedSeats = new();

        private readonly List<CardState> _seats = new();

        public IReadOnlyList<CardState> All => _seats;

        public CardState Focused { get; private set; }

        public int Count => _seats.Count;

        public CardState this[int seatIndex] => _seats[seatIndex];

        public int OccupiedCount
        {
            get
            {
                int count = 0;
                foreach (var seat in _seats)
                {
                    if (seat != null)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        // Lets callers foreach the seats without boxing an enumerator.
        public List<CardState>.Enumerator GetEnumerator() => _seats.GetEnumerator();

        public CardState Find(System.Predicate<CardState> match) => _seats.Find(match);

        public int IndexOf(CardState card) => _seats.IndexOf(card);

        public bool Contains(CardState card) => _seats.Contains(card);

        public void Clear()
        {
            _seats.Clear();
            Focused = null;
        }

        public bool IsEmptySeat(int seatIndex) => seatIndex >= 0 && seatIndex < _seats.Count && _seats[seatIndex] == null;

        public bool IsSpareSeat(int seatIndex) => _seats.Count > MIN_SEATS && IsEmptySeat(seatIndex);

        public IEnumerable<CardState> Joining
        {
            get
            {
                foreach (var seat in _seats)
                {
                    if (seat != null && seat.IsJoining)
                    {
                        yield return seat;
                    }
                }
            }
        }

        public List<CardState> CollapseExpanded()
        {
            var collapsed = new List<CardState>();
            foreach (var seat in _seats)
            {
                if (seat != null && !seat.IsJoining && seat.IsExpanded)
                {
                    seat.Collapse();
                    collapsed.Add(seat);
                }
            }

            return collapsed;
        }

        public CardState NearestCard(int startIndex, int step)
        {
            for (int i = startIndex; i >= 0 && i < _seats.Count; i += step)
            {
                if (_seats[i] != null)
                {
                    return _seats[i];
                }
            }

            return null;
        }

        public List<CardState> OccupiedCards()
        {
            var cards = new List<CardState>(OccupiedCount);
            foreach (var seat in _seats)
            {
                if (seat != null)
                {
                    cards.Add(seat);
                }
            }

            return cards;
        }

        public static CardState NearestOccupiedSeat(SeatArrangement seats, int fromSeatIndex, int direction)
        {
            int seatIndex = fromSeatIndex + direction;
            while (seatIndex >= 0 && seatIndex < seats.SeatCount)
            {
                foreach (var assignment in seats.Assignments)
                {
                    if (assignment.SeatIndex == seatIndex)
                    {
                        return assignment.Card;
                    }
                }

                seatIndex += direction;
            }

            return null;
        }

        public static bool CanMoveSeat(SeatArrangement seats, int seatIndex, int direction)
        {
            int destinationSeatIndex = seatIndex + direction;
            if (destinationSeatIndex < 0 || destinationSeatIndex >= seats.SeatCount)
            {
                return false;
            }

            foreach (var spareSeat in seats.SpareSeats)
            {
                if (spareSeat == destinationSeatIndex)
                {
                    return false;
                }
            }

            return true;
        }

        /// <summary>Seats the new cards, putting each player back in their saved seat when it is free.</summary>
        public void SeatAll(List<CardState> cards)
        {
            _seats.Clear();
            Resize(Math.Max(MIN_SEATS, cards.Count + 1));

            var cardsWithoutSavedSeat = RestoreSavedSeats(cards);
            PlaceRemainingCards(
                remainingCards: cardsWithoutSavedSeat);
            Focused = NearestCard(0, 1);
        }

        private List<CardState> RestoreSavedSeats(List<CardState> cards)
        {
            var cardsWithoutSavedSeat = new List<CardState>();
            foreach (var card in cards)
            {
                bool hasFreeSavedSeat =
                    _savedSeats.TryGetValue(
                        key: card.Player,
                        value: out int savedSeatIndex) &&
                    IsEmptySeat(
                        seatIndex: savedSeatIndex);
                if (hasFreeSavedSeat)
                {
                    _seats[savedSeatIndex] = card;
                }
                else
                {
                    cardsWithoutSavedSeat.Add(card);
                }
            }

            return cardsWithoutSavedSeat;
        }

        private void PlaceRemainingCards(List<CardState> remainingCards)
        {
            var emptySeats = new Queue<int>();
            for (int seatIndex = 0; seatIndex < _seats.Count; seatIndex++)
            {
                if (_seats[seatIndex] == null)
                {
                    emptySeats.Enqueue(seatIndex);
                }
            }

            foreach (var card in remainingCards)
            {
                _seats[emptySeats.Dequeue()] = card;
            }
        }

        public void Sit(int seatIndex, CardState card)
        {
            Focused ??= card;
            _seats[seatIndex] = card;
        }

        /// <summary>Seats a card in the first empty seat, adding a seat when none is empty.</summary>
        public void Add(CardState card)
        {
            Focused ??= card;
            int empty = _seats.IndexOf(null);
            if (empty >= 0)
            {
                _seats[empty] = card;
            }
            else
            {
                _seats.Add(card);
            }
        }

        /// <summary>Empties the card's seat, moving focus to the nearest seated card when it had focus.</summary>
        public void Remove(CardState card)
        {
            int index = _seats.IndexOf(card);

            _seats[index] = null;
            if (card == Focused)
            {
                Focused = NearestCard(index + 1, 1) ?? NearestCard(index - 1, -1);
            }
        }

        public bool Focus(CardState card)
        {
            if (card == Focused)
            {
                return false;
            }

            Focused = card;
            return true;
        }

        public bool MoveFocus(int direction)
        {
            var next = NearestCard(_seats.IndexOf(Focused) + direction, direction);
            if (next == null)
            {
                return false;
            }

            Focused = next;
            return true;
        }

        public static void Forget(YargPlayer player) => _savedSeats.Remove(player);

        public SeatArrangement ArrangeSeats(SeatArrangementInput input)
        {
            bool anyJoining = false;
            foreach (var entry in input.Entries)
            {
                anyJoining |= entry.Card.IsJoining;
            }

            int seatCount = Math.Max(MIN_SEATS, input.Entries.Length + (anyJoining ? 0 : 1));
            var seats = new CardState[seatCount];
            var cardsWithoutRememberedSeat = PlaceRememberedSeats(
                entries: input.Entries,
                seats: seats);
            FillEmptySeats(
                seats: seats,
                cardsWaitingForASeat: cardsWithoutRememberedSeat);

            var assignments = new List<SeatAssignment>(input.Entries.Length);
            var emptySeats = new List<int>();
            CardState focusCard = null;
            for (int seatIndex = 0; seatIndex < seatCount; seatIndex++)
            {
                var card = seats[seatIndex];
                if (card == null)
                {
                    emptySeats.Add(seatIndex);
                    continue;
                }

                assignments.Add(new SeatAssignment(card, seatIndex));
                if (card == input.FocusCard)
                {
                    focusCard = card;
                }
            }

            var emptySeatIndices = emptySeats.ToArray();
            var spareSeatIndices = seatCount > MIN_SEATS ? emptySeats.ToArray() : new int[0];
            return new SeatArrangement(
                assignments: assignments.ToArray(),
                emptySeats: emptySeatIndices,
                spareSeats: spareSeatIndices,
                seatCount: seatCount,
                focusCard: focusCard,
                timing: ComputeTiming(
                    change: input.Change,
                    hadRemoval: input.HadRemoval),
                change: input.Change);
        }

        private static List<CardState> PlaceRememberedSeats(SeatEntry[] entries, CardState[] seats)
        {
            var cardsWithoutRememberedSeat = new List<CardState>();
            foreach (var entry in entries)
            {
                if (entry.RememberedSeatIndex is int rememberedSeat)
                {
                    seats[rememberedSeat] = entry.Card;
                }
                else
                {
                    cardsWithoutRememberedSeat.Add(entry.Card);
                }
            }

            return cardsWithoutRememberedSeat;
        }

        private static void FillEmptySeats(CardState[] seats, List<CardState> cardsWaitingForASeat)
        {
            var waitingCards = new Queue<CardState>(cardsWaitingForASeat);
            for (int seatIndex = 0; seatIndex < seats.Length; seatIndex++)
            {
                if (seats[seatIndex] == null && waitingCards.Count > 0)
                {
                    seats[seatIndex] = waitingCards.Dequeue();
                }
            }
        }

        public SeatTiming ComputeTiming(SeatChange change, bool hadRemoval)
        {
            float shiftDelay =
                hadRemoval || change == SeatChange.Left ? StripPresenter.SLIDE_SECONDS : 0f;
            float? slotRiseDelay = hadRemoval
                ? StripPresenter.SLIDE_SECONDS
                : change switch
                {
                    SeatChange.Joined         => StripPresenter.SLIDE_SECONDS * 2f,
                    SeatChange.Left           => StripPresenter.SLIDE_SECONDS,
                    SeatChange.ProfileChanged => StripPresenter.SLIDE_SECONDS,
                    _                         => null,
                };
            bool movedReusesSlots = change == SeatChange.Moved;
            return new SeatTiming(
                shiftDelay: shiftDelay,
                slotRiseDelay: slotRiseDelay,
                movedReusesSlots: movedReusesSlots);
        }

        public bool CanMove(CardState card, int direction)
        {
            int currentSeatIndex = _seats.IndexOf(card);
            int destinationSeatIndex = currentSeatIndex + direction;
            bool destinationIsInsideSeatRow =
                destinationSeatIndex >= 0 && destinationSeatIndex < _seats.Count;
            return destinationIsInsideSeatRow && !IsSpareSeat(destinationSeatIndex);
        }

        public bool TryMove(CardState card, int direction)
        {
            if (!CanMove(card, direction))
            {
                return false;
            }

            int currentSeatIndex = _seats.IndexOf(card);
            int destinationSeatIndex = currentSeatIndex + direction;
            (_seats[currentSeatIndex], _seats[destinationSeatIndex]) =
                (_seats[destinationSeatIndex], _seats[currentSeatIndex]);
            return true;
        }

        public void AddAll(List<CardState> cards)
        {
            foreach (var card in cards)
            {
                Add(card);
            }
        }

        public List<YargPlayer> PlayersInSeatOrder()
        {
            var players = new List<YargPlayer>(OccupiedCount);
            foreach (var card in OccupiedCards())
            {
                players.Add(card.Player);
            }

            return players;
        }

        /// <summary>
        /// Keeps one spare seat (none while someone is joining, at least MIN_SEATS in total)
        /// and remembers every player's seat.
        /// </summary>
        public void Settle()
        {
            bool anyCardJoining = _seats.Exists(seat => seat != null && seat.IsJoining);

            int spareSeatCount = anyCardJoining ? 0 : 1;
            Resize(Math.Max(MIN_SEATS, OccupiedCount + spareSeatCount));
            SaveCurrentSeatIndices();
        }

        private void SaveCurrentSeatIndices()
        {
            _savedSeats.Clear();
            for (int seatIndex = 0; seatIndex < _seats.Count; seatIndex++)
            {
                if (_seats[seatIndex] != null)
                {
                    _savedSeats[_seats[seatIndex].Player] = seatIndex;
                }
            }
        }

        private void Resize(int seatCount)
        {
            while (_seats.Count > seatCount)
            {
                _seats.RemoveAt(_seats.LastIndexOf(null));
            }

            while (_seats.Count < seatCount)
            {
                _seats.Add(null);
            }

            MoveSparesToEnd();
        }

        private void MoveSparesToEnd()
        {
            if (_seats.Count <= MIN_SEATS)
            {
                return;
            }

            int spareCount = _seats.RemoveAll(card => card == null);
            for (int i = 0; i < spareCount; i++)
            {
                _seats.Add(null);
            }
        }
    }

    /// <summary>
    /// How a seat change animates: how long seats wait before shifting, how long new join slots wait
    /// before rising (null when they appear in place), and whether displaced slots are reused.
    /// </summary>
    internal readonly struct SeatTiming
    {
        public readonly float ShiftDelay;
        public readonly float? SlotRiseDelay;
        public readonly bool MovedReusesSlots;

        public SeatTiming(float shiftDelay, float? slotRiseDelay, bool movedReusesSlots)
        {
            ShiftDelay = shiftDelay;
            SlotRiseDelay = slotRiseDelay;
            MovedReusesSlots = movedReusesSlots;
        }
    }

    internal readonly struct SeatEntry
    {
        public readonly CardState Card;
        public readonly int? RememberedSeatIndex;

        public SeatEntry(CardState card, int? rememberedSeatIndex)
        {
            Card = card;
            RememberedSeatIndex = rememberedSeatIndex;
        }
    }

    internal readonly struct SeatArrangementInput
    {
        public readonly SeatEntry[] Entries;
        public readonly SeatChange Change;
        public readonly CardState FocusCard;
        public readonly bool HadRemoval;

        public SeatArrangementInput(SeatEntry[] entries, SeatChange change, CardState focusCard,
            bool hadRemoval)
        {
            Entries = entries;
            Change = change;
            FocusCard = focusCard;
            HadRemoval = hadRemoval;
        }
    }

    internal readonly struct SeatAssignment
    {
        public readonly CardState Card;
        public readonly int SeatIndex;

        public SeatAssignment(CardState card, int seatIndex)
        {
            Card = card;
            SeatIndex = seatIndex;
        }
    }

    /// <summary>
    /// Where every card sits after a seat change: assignments, the empty and spare seats, the seat
    /// count, focus, and how the change animates.
    /// </summary>
    internal readonly struct SeatArrangement
    {
        public readonly SeatAssignment[] Assignments;
        public readonly int[] EmptySeats;
        public readonly int[] SpareSeats;
        public readonly int SeatCount;
        public readonly CardState FocusCard;
        public readonly SeatTiming Timing;
        public readonly SeatChange Change;

        public SeatArrangement(SeatAssignment[] assignments, int[] emptySeats, int[] spareSeats,
            int seatCount, CardState focusCard, SeatTiming timing, SeatChange change)
        {
            Assignments = assignments;
            EmptySeats = emptySeats;
            SpareSeats = spareSeats;
            SeatCount = seatCount;
            FocusCard = focusCard;
            Timing = timing;
            Change = change;
        }
    }
}
