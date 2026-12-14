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

        public IEnumerable<CardState> OthersOnScreen(CardState except, Screen screen)
        {
            foreach (var seat in _seats)
            {
                if (seat != null && seat != except && seat.Screen == screen)
                {
                    yield return seat;
                }
            }
        }

        public IEnumerable<CardState> Joining => OthersJoining(except: null);

        public IEnumerable<CardState> OthersJoining(CardState except)
        {
            foreach (var seat in _seats)
            {
                if (seat != null && seat != except && seat.IsJoining)
                {
                    yield return seat;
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

        /// <summary>Seats the new cards, putting each player back in their saved seat when it is free.</summary>
        public void SeatAll(List<CardState> cards)
        {
            _seats.Clear();
            Resize(System.Math.Max(MIN_SEATS, cards.Count + 1));

            TryRestoreSavedSeats(cards);
            PlaceRemainingCards(cards);
            Focused = NearestCard(0, 1);
        }

        private void TryRestoreSavedSeats(List<CardState> cards)
        {
            foreach (var card in cards)
            {
                bool savedSeatIsFree = _savedSeats.TryGetValue(card.Player, out int savedSeatIndex) &&
                    IsEmptySeat(savedSeatIndex);
                if (savedSeatIsFree)
                {
                    _seats[savedSeatIndex] = card;
                }
            }
        }

        private void PlaceRemainingCards(List<CardState> cards)
        {
            foreach (var card in cards)
            {
                if (!_seats.Contains(card))
                {
                    _seats[_seats.IndexOf(null)] = card;
                }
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
            if (index < 0)
            {
                return;
            }

            _seats[index] = null;
            if (card == Focused)
            {
                Focused = NearestCard(index + 1, 1) ?? NearestCard(index - 1, -1);
            }
        }

        public bool Focus(CardState card)
        {
            if (card == Focused || !_seats.Contains(card))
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

        public bool CanMove(CardState card, int direction)
        {
            int currentSeatIndex = _seats.IndexOf(card);
            if (currentSeatIndex < 0)
            {
                return false;
            }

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
            foreach (var seat in _seats)
            {
                if (seat != null)
                {
                    players.Add(seat.Player);
                }
            }

            return players;
        }

        /// <summary>
        /// Keeps one spare seat (none while someone is joining, at least MIN_SEATS in total)
        /// and remembers every player's seat.
        /// </summary>
        public void Settle()
        {
            bool anyCardJoining = false;
            foreach (var seat in _seats)
            {
                anyCardJoining |= seat != null && seat.IsJoining;
            }

            int spareSeatCount = anyCardJoining ? 0 : 1;
            Resize(System.Math.Max(MIN_SEATS, OccupiedCount + spareSeatCount));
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
                int lastEmpty = _seats.LastIndexOf(null);
                if (lastEmpty < 0)
                {
                    break;
                }

                _seats.RemoveAt(lastEmpty);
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
}
